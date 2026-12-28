"""Works out the next release and sends it to the Microsoft Store. Used by .github/workflows/release.yml.

  release.py plan patch|minor|major --latest v0.3.0 --tour yes|no --out DIR   next version, tour check and notes
  release.py check-pr EVENT.json                                does this pull request say what's new for users?
  release.py resume [--dry-run]                                 finish a release the Store has and GitHub doesn't
  release.py check --version 0.4.0                              can the Store take a submission right now?
  release.py submit --version 0.4.0 --msix FILE --shots DIR --notes FILE [--dry-run]
  release.py publish --version 0.4.0                            make the hidden GitHub release public

plan, resume and publish use GitHub (GH_REPO, GH_TOKEN). resume, check and submit read STORE_TENANT_ID,
STORE_CLIENT_ID and STORE_CLIENT_SECRET. Only the standard library is needed.
API reference: https://learn.microsoft.com/windows/uwp/monetize/manage-app-submissions
"""
import argparse
import base64
import io
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import zipfile
from pathlib import Path

STORE_ID = "9NMLTRLR9CQ0"
LANGUAGE = "en-us"
APP_FOLDER = "src"  # A change outside it never reaches users.
TOURS = "src/AutoEqualizer/WhatsNew.json"
TOUR_TARGETS = ("Song", "Genre", "Menu", "Presets", "Assistant", "Session", "Profile", "Learning", "Why")
NOTES_LIMIT = 1500
PR_LIMIT = 600
CAPTION_LIMIT = 200
GITHUB = "https://api.github.com"
API = "https://manage.devcenter.microsoft.com"
LOGIN = "https://login.microsoftonline.com"
DASHBOARD = f"https://partner.microsoft.com/dashboard/products/{STORE_ID}/overview"
FAILED = ("CommitFailed", "PreProcessingFailed", "CertificationFailed", "ReleaseFailed", "PublishFailed", "Canceled")
ACCEPTED = ("PreProcessing", "Certification", "PendingPublication", "Release", "Publishing", "Published")
SECRETS = ("STORE_TENANT_ID", "STORE_CLIENT_ID", "STORE_CLIENT_SECRET")
BLOCK_SIZE = 4 * 1024 * 1024


class ReleaseError(Exception):
    """Something the person releasing has to know about. Shown without a traceback."""
    refused = False  # Whether a server answered that it won't do it, rather than failing or not answering.


class InStore(ReleaseError):
    """The Store has the update, or may have it, and it isn't on its way to users. Nothing may be published or undone."""

    def __init__(self, version, status):
        what = f"ended as {status}" if status in FAILED else f"isn't confirmed (status: {status or 'unknown'})"
        super().__init__(f"The Store's update to {version} {what}, so nothing was published or deleted. Look at it in {DASHBOARD}. "
                         "Once it moves on there, or you delete it there, run the release again: it finishes this version if the "
                         "Store took it and starts over if it's gone.")


# ---------- Requests ----------

def send(method, url, body=None, headers=None, wait=time.sleep):
    attempts = 4 if method in ("GET", "PUT", "PATCH") else 1  # A repeated POST could create or commit twice.
    for attempt in range(1, attempts + 1):
        try:
            request = urllib.request.Request(url, data=body, method=method, headers=headers or {})
            with urllib.request.urlopen(request, timeout=120) as response:
                return response.read()
        except urllib.error.HTTPError as e:
            detail = f"HTTP {e.code}: {e.read().decode('utf-8', 'replace')[:1000]}"
            retry = e.code == 429 or e.code >= 500
            refused = 400 <= e.code < 500 and e.code != 408
        except (urllib.error.URLError, TimeoutError, ConnectionError) as e:
            detail, retry, refused = str(e), True, False
        if not retry or attempt == attempts:
            # Without the query: an upload address carries its own key there.
            error = ReleaseError(f"{method} {url.split('?')[0]} failed. {detail}")
            error.refused = refused
            raise error
        wait(5 * attempt)


# ---------- GitHub ----------

class GitHub:
    def __init__(self, api=GITHUB, wait=time.sleep):
        self._repo = f"{api}/repos/{os.environ['GH_REPO']}"
        self._headers = {"Accept": "application/vnd.github+json"}
        if os.environ.get("GH_TOKEN"):
            self._headers["Authorization"] = f"Bearer {os.environ['GH_TOKEN']}"
        self._wait = wait

    def _call(self, method, path, body=None):
        data = json.dumps(body).encode() if body is not None else None
        reply = send(method, self._repo + path, data, self._headers, self._wait)
        return json.loads(reply) if reply else None

    def pull_request(self, number):
        return self._call("GET", f"/pulls/{number}")

    def hidden_releases(self):
        """Releases an earlier run prepared and never published. One drafted by a person isn't ours to touch."""
        return [r for r in self._call("GET", "/releases?per_page=100")
                if r["draft"] and r["author"]["login"] == "github-actions[bot]" and re.fullmatch(r"v\d+\.\d+\.\d+", r["tag_name"])]

    def publish(self, release):
        self._call("PATCH", f"/releases/{release['id']}", {"draft": False, "make_latest": "true"})

    def delete(self, release):
        self._call("DELETE", f"/releases/{release['id']}")


def resume(github, store, dry_run):
    """Publishes the release the Store already has, if an earlier run stopped halfway, and returns its tag.
    One that surely never reached the Store is removed: this run makes its own. If there's no telling, it stops.
    The store is None if there are no credentials to ask it with."""
    for hidden in github.hidden_releases():
        tag = hidden["tag_name"]
        try:
            if store is None:
                raise ReleaseError(f"{tag} was left halfway, and without {', '.join(missing_secrets()) or 'the Store credential'} there's no way to "
                                   "know whether the Store has it, so it was kept. Set what's missing in the repository's secrets and run the "
                                   f"release again. If you're sure the Store never got it, delete the draft {tag} in GitHub's releases instead.")
            delivered = store.has(tag[1:])
        except ReleaseError as e:
            if not dry_run:
                raise
            print(f"::warning::A real release would stop here. {e}")
            continue
        if dry_run:
            print(f"{tag} was left halfway. A real release would " + ("publish it on GitHub and stop there." if delivered else "remove it and start over."))
        elif delivered:
            github.publish(hidden)
            return tag
        else:
            github.delete(hidden)
            print(f"Removed the hidden {tag}, left by a run that didn't reach the Store.")
    return None


def publish(github, version):
    for hidden in github.hidden_releases():
        if hidden["tag_name"] == f"v{version}":
            return github.publish(hidden)
    raise ReleaseError(f"There's no hidden release v{version} to publish.")


# ---------- Version and notes ----------

def next_version(latest, bump):
    match = re.fullmatch(r"v?(\d+)\.(\d+)\.(\d+)", latest)
    if not match:
        raise ReleaseError(f"The latest release, {latest!r}, isn't a version like v0.3.0.")
    major, minor, patch = map(int, match.groups())
    return {"major": f"{major + 1}.0.0", "minor": f"{major}.{minor + 1}.0", "patch": f"{major}.{minor}.{patch + 1}"}[bump]


def git(*args):
    result = subprocess.run(["git", *args], capture_output=True, encoding="utf-8")
    if result.returncode:
        raise ReleaseError(f"git {' '.join(args)} failed. {result.stderr.strip()}")
    return result.stdout


def validate_tours(catalog, latest, version, choice):
    """Check the same resource that ships in the executable, including in dry runs."""
    def number(value):
        if not isinstance(value, str) or not re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)", value):
            raise ReleaseError(f"Invalid tour version in {TOURS}. Use major.minor.patch.")
        return tuple(map(int, value.split(".")))

    if not isinstance(catalog, list) or not catalog:
        raise ReleaseError(f"Keep at least one tour for Settings in {TOURS}.")
    previous = None
    for group in catalog:
        if not isinstance(group, dict) or set(group) != {"Version", "Steps"}:
            raise ReleaseError(f"Each tour in {TOURS} needs Version and Steps.")
        current = number(group["Version"])
        if previous is not None and current <= previous:
            raise ReleaseError(f"Use unique versions in ascending order in {TOURS}.")
        previous = current
        if current > number(latest.removeprefix("v")) and group["Version"] != version:
            raise ReleaseError(f"{TOURS} has an unreleased tour for {group['Version']}, but this release is {version}. Check the bump.")
        steps = group["Steps"]
        if not isinstance(steps, list) or not steps:
            raise ReleaseError(f"Add at least one step for {group['Version']} in {TOURS}.")
        for index, step in enumerate(steps, 1):
            if (not isinstance(step, dict) or set(step) != {"Target", "Icon", "Title", "Detail"}
                    or not all(isinstance(v, str) and v.strip() for v in step.values())
                    or step["Target"] not in TOUR_TARGETS or len(step["Icon"]) != 1):
                raise ReleaseError(f"Invalid step {index} for {group['Version']} in {TOURS}. Check Target, Icon, Title and Detail.")

    has_tour = catalog[-1]["Version"] == version
    if choice == "yes" and not has_tour:
        raise ReleaseError(f"Add a {version} group with the new steps to {TOURS} on main or run again with --no-tour.")
    if choice == "no" and has_tour:
        raise ReleaseError(f"{TOURS} includes a {version} tour. Run again with --tour or remove the unreleased group.")
    print(f"New in-app tour for {version}: {len(catalog[-1]['Steps']) if has_tour else 0} steps.")


def check_tours(latest, version, choice):
    try:
        catalog = json.loads(Path(TOURS).read_text(encoding="utf-8"))
        validate_tours(catalog, latest, version, choice)
        if git("ls-tree", "--name-only", latest, "--", TOURS).strip():
            published = json.loads(git("show", f"{latest}:{TOURS}"))
            if catalog[:len(published)] != published or len(catalog) != len(published) + (choice == "yes"):
                raise ReleaseError(f"Keep the published tours from {latest} unchanged in {TOURS}. Append new steps under {version}.")
    except (OSError, ValueError) as error:
        raise ReleaseError(f"Cannot read {TOURS}: {error}") from error


def section(body):
    """The bullets under "What's new" in a pull request's description. [] if it says None; None if it says nothing."""
    text = re.sub(r"<!--.*?(-->|\Z)", "", body or "", flags=re.S)
    match = re.search(r"^#{1,6}[ \t]*What['\u2019]s new[ \t]*:?[ \t]*\r?$(.*?)(?=^#{1,6}[ \t]|\Z)", text, re.S | re.M | re.I)
    if not match:
        return None
    lines = [line.strip() for line in match[1].splitlines() if line.strip()]
    found = [line[2:].strip() for line in lines if re.match(r"[-*] \S", line)]
    if [f.rstrip(".").lower() for f in found or lines[:1]] == ["none"]:
        return []
    return found or None


def changes_app(commit):
    return bool(git("diff", "--name-only", f"{commit}^1", commit, "--", APP_FOLDER).strip())


def notes_since(tag, read):
    """What users will notice since a release, newest first. A change that doesn't say uses its commit's title."""
    notes = []
    for commit in git("log", "--first-parent", "--format=%H", f"{tag}..HEAD").split():
        if not changes_app(commit):
            continue
        subject, _, rest = git("log", "-1", "--format=%B", commit).strip().partition("\n")
        merged = re.match(r"Merge pull request #(\d+)", subject) or re.search(r" \(#(\d+)\)$", subject)
        found = None
        if merged:
            pr = read(merged[1])
            # A description can be edited after merging, so only the repository's own people's is used.
            if pr.get("author_association") in ("OWNER", "MEMBER", "COLLABORATOR"):
                found = section(pr.get("body"))
        if found is None:
            title = (rest.strip().splitlines() or [subject])[0] if subject.startswith("Merge ") else subject
            found = [re.sub(r" \(#\d+\)$", "", title)]
            print(f"{commit[:7]} doesn't say what's new, so its title is used: {found[0]}")
        notes += [note for note in found if note not in notes]
    return notes


def format_notes(notes):
    """As a list that fits in the Store. The oldest are left out if there are too many."""
    lines = [f"- {note}" for note in notes]
    while len("\n".join(lines)) > NOTES_LIMIT:
        print(f"Left out, the Store takes {NOTES_LIMIT} characters: {lines.pop()}")
    return "\n".join(lines)


def check_pr(body):
    found = section(body)
    if found is None:
        raise ReleaseError("This changes the app, so its description needs a \"## What's new\" section: one bullet for each "
                           "thing users will notice, in plain English, or None.")
    if len("\n".join(found)) > PR_LIMIT:
        raise ReleaseError(f"What's new is too long. Keep it under {PR_LIMIT} characters: the Store takes {NOTES_LIMIT} for the whole release.")
    return found


# ---------- Microsoft Store ----------

class Store:
    def __init__(self, tenant, client, secret, api=API, login=LOGIN, wait=time.sleep):
        self._wait = wait
        self._app = f"{api}/v1.0/my/applications/{STORE_ID}"
        form = {"grant_type": "client_credentials", "client_id": client, "client_secret": secret, "resource": API}
        try:
            reply = self._send("POST", f"{login}/{urllib.parse.quote(tenant)}/oauth2/token",
                               urllib.parse.urlencode(form).encode(), {"Content-Type": "application/x-www-form-urlencoded"})
        except ReleaseError as e:
            raise ReleaseError(f"Microsoft didn't accept the Store credential. It may have expired. {e}") from None
        self._auth = {"Authorization": f"Bearer {json.loads(reply)['access_token']}"}

    def _send(self, *args):
        return send(*args, wait=self._wait)

    def _call(self, method, path="", body=None):
        # The type goes on every call: the Store refuses a POST without it even when there's nothing to send.
        headers = {**self._auth, "Content-Type": "application/json; charset=utf-8"}
        data = json.dumps(body).encode() if body is not None else b"" if method == "POST" else None
        reply = self._send(method, self._app + path, data, headers)
        return json.loads(reply) if reply else None

    def _submission(self, which):
        """The submission in progress ("pending") or the live one ("lastPublished"), or None."""
        found = self._call("GET").get(f"{which}ApplicationSubmission")
        return self._call("GET", f"/submissions/{found['id']}") if found else None

    def has(self, version):
        """Whether the Store took this version: it's live, or on its way. InStore if its update is there but failed or isn't confirmed."""
        def holds(submission):
            return any(package.get("fileStatus") != "PendingDelete" and
                       (package.get("version") == f"{version}.0" or package.get("fileName") == package_name(version))
                       for package in (submission or {}).get("applicationPackages") or [])

        pending = self._submission("pending")  # Before the live one: it could go live in between.
        if holds(self._submission("lastPublished")):
            return True
        if not holds(pending):
            return False
        if pending.get("status") not in ACCEPTED:
            raise InStore(version, pending.get("status"))
        return True

    def check_free(self):
        """Raises if there's an update in progress. Never deletes it, whoever started it: there's no way to know
        what it holds or who is waiting for it."""
        pending = self._submission("pending")
        if not pending:
            return
        status = pending.get("status")
        if status in FAILED:
            raise ReleaseError(f"The previous update ended as {status}. See why in {DASHBOARD}, delete it there and run the release again.")
        if status == "PendingCommit":
            raise ReleaseError(f"The Store already has a draft update, and it won't be touched. Submit it or delete it in {DASHBOARD}, "
                               "then run the release again.")
        raise ReleaseError(f"The Store is still working on the previous update ({status}). Wait until it's published and run the release again.")

    def create(self):
        self.check_free()
        return self._call("POST", "/submissions")  # A copy of what's live now.

    def delete(self, submission_id):
        self._call("DELETE", f"/submissions/{submission_id}")

    def save(self, submission):
        self._call("PUT", f"/submissions/{submission['id']}", submission)

    def upload(self, url, data):
        """Sends the ZIP to the address Microsoft gave, in blocks: old storage versions refuse big single uploads."""
        url = url.replace("+", "%2B")
        ids = []
        for start in range(0, len(data), BLOCK_SIZE):
            block = base64.b64encode(f"{len(ids):08d}".encode()).decode()
            self._send("PUT", f"{url}&comp=block&blockid={urllib.parse.quote(block, safe='')}", data[start:start + BLOCK_SIZE])
            ids.append(block)
        listing = "<?xml version='1.0' encoding='utf-8'?><BlockList>" + "".join(f"<Latest>{i}</Latest>" for i in ids) + "</BlockList>"
        self._send("PUT", f"{url}&comp=blocklist", listing.encode(), {"Content-Type": "application/xml"})

    def _status(self, submission_id):
        try:
            return self._call("GET", f"/submissions/{submission_id}/status")
        except ReleaseError as e:
            print(f"Couldn't read the status. {e}")
            return {"status": None}

    def commit(self, submission_id, version):
        """Sends it, and returns its status once the Store accepts it. InStore if the Store has it, or may have it, without
        accepting it. Any other error means the Store refused it."""
        refusal = None
        try:
            self._call("POST", f"/submissions/{submission_id}/commit")
        except ReleaseError as e:
            refusal = e if e.refused else None  # Any other answer can get lost after the Store took it, so the status decides.
        status = None
        for attempt in range(60):
            self._wait(15)
            reply = self._status(submission_id)
            status = reply.get("status") or status
            if status == "CommitFailed":
                errors = (reply.get("statusDetails") or {}).get("errors") or []
                raise ReleaseError("The Store refused the submission: "
                                   + ("; ".join(f"{e.get('code')}: {e.get('details')}" for e in errors) or "no reason given"))
            if status in ACCEPTED:
                return status
            if status in FAILED:
                break
            if refusal and reply.get("status") == "PendingCommit" and attempt >= 3:
                raise refusal
        raise InStore(version, status)


def package_name(version):
    return f"AutoEqualizer-{version}.msix"


def load_shots(folder, spec):
    """The screenshots to publish, as (path, caption). Fails if one is missing rather than shipping an incomplete set."""
    shots = []
    for entry in json.loads(Path(spec).read_text(encoding="utf-8")):
        path = Path(folder) / entry["file"]
        if not path.is_file():
            raise ReleaseError(f"The screenshot {entry['file']} wasn't created.")
        if len(entry["caption"]) > CAPTION_LIMIT:
            raise ReleaseError(f"The caption of {entry['file']} is longer than {CAPTION_LIMIT} characters.")
        shots.append((path, entry["caption"]))
    if not shots:
        raise ReleaseError(f"{spec} lists no screenshots.")
    return shots


def replace_content(submission, version, msix, shots, notes):
    """Changes only the package, the screenshots and What's new. Everything else stays as it is in the Store.
    Returns the files to upload, by their name in the ZIP."""
    price = (submission.get("pricing") or {}).get("priceId")
    if price != "Free":
        raise ReleaseError(f"The Store reports the price as {price!r}, not 'Free'. Stopping so the price isn't changed by mistake.")
    listing = (submission.get("listings") or {}).get(LANGUAGE)
    if not listing:
        raise ReleaseError(f"The Store has no {LANGUAGE} listing.")
    base = listing["baseListing"]
    base["releaseNotes"] = notes

    files = {package_name(version): Path(msix)}
    packages = submission["applicationPackages"]
    minimums = {key: packages[-1].get(key, "None") if packages else "None" for key in ("minimumDirectXVersion", "minimumSystemRam")}
    for package in packages:
        package["fileStatus"] = "PendingDelete"
    packages.append({"fileName": package_name(version), "fileStatus": "PendingUpload", **minimums})

    base.setdefault("images", [])
    for image in base["images"]:
        if image.get("imageType") == "Screenshot":  # The app icon and other art stay.
            image["fileStatus"] = "PendingDelete"
    for path, caption in shots:
        name = f"screenshots-{version}/{path.name}"
        files[name] = path
        base["images"].append({"fileName": name, "fileStatus": "PendingUpload", "description": caption, "imageType": "Screenshot"})
    submission["targetPublishMode"] = "Immediate"  # Goes live by itself once certified.
    return files


def make_zip(files):
    buffer = io.BytesIO()
    with zipfile.ZipFile(buffer, "w", zipfile.ZIP_STORED) as archive:  # MSIX and PNG are already compressed.
        for name, path in files.items():
            archive.write(path, name)
    return buffer.getvalue()


def submit(store, version, msix, shots, notes, dry_run):
    """Sends the update and returns its status. A dry run does everything up to sending it: None.
    Whatever isn't sent is deleted at the end, and only that: the draft this call created."""
    if not dry_run and store.has(version):
        return "already there, not sent again"
    submission = store.create()
    sent = False
    try:
        files = replace_content(submission, version, msix, shots, notes)
        store.save(submission)
        store.upload(submission["fileUploadUrl"], make_zip(files))
        if dry_run:
            return None
        sent = True
        try:
            return store.commit(submission["id"], version)
        except InStore:
            raise
        except ReleaseError:
            sent = False
            raise
    finally:
        if not sent:
            try:
                store.delete(submission["id"])
            except ReleaseError as e:
                print(f"::warning::This run's draft couldn't be deleted. Delete it in {DASHBOARD}. {e}")


# ---------- Command line ----------

def output(name, value):
    """For the next steps of the workflow."""
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as file:
            file.write(f"{name}={value}\n")


def missing_secrets():
    return [name for name in SECRETS if not os.environ.get(name)]  # GitHub passes a missing one as empty.


def store_from_env():
    if missing_secrets():
        raise ReleaseError(f"Not set: {', '.join(missing_secrets())}.")
    return Store(*(os.environ[name] for name in SECRETS))


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    plan = commands.add_parser("plan")
    plan.add_argument("bump", choices=["patch", "minor", "major"])
    plan.add_argument("--latest", required=True)
    plan.add_argument("--tour", required=True, choices=["yes", "no"])
    plan.add_argument("--out", required=True, type=Path)
    plan.add_argument("--dry-run", action="store_true", help="don't stop when there are no new notes")
    commands.add_parser("check-pr").add_argument("event", type=Path)
    commands.add_parser("resume").add_argument("--dry-run", action="store_true", help="only say what it would do")
    commands.add_parser("check").add_argument("--version", required=True)
    commands.add_parser("publish").add_argument("--version", required=True)
    send = commands.add_parser("submit")
    for name in ("--version", "--msix", "--shots", "--notes"):
        send.add_argument(name, required=True)
    send.add_argument("--dry-run", action="store_true", help="prepare it in the Store and delete it instead of sending it")
    args = parser.parse_args(argv)

    if args.command == "plan":
        version = next_version(args.latest, args.bump)
        check_tours(args.latest, version, args.tour)
        notes = format_notes(notes_since(args.latest, GitHub().pull_request))
        if not notes and not args.dry_run:
            raise ReleaseError(f"Nothing that users would notice has changed since {args.latest}, so there's nothing to release.")
        notes = notes or "- (No notes yet)"
        args.out.mkdir(parents=True, exist_ok=True)
        (args.out / "version.txt").write_text(version, encoding="utf-8")
        (args.out / "notes.txt").write_text(notes, encoding="utf-8")
        print(f"{args.latest} -> v{version}\n\n{notes}")
    elif args.command == "check-pr":
        if not changes_app("HEAD"):
            print("It doesn't change the app, so there's nothing to announce.")
        else:
            found = check_pr(json.loads(args.event.read_text(encoding="utf-8"))["pull_request"]["body"])
            print("\n".join(f"- {note}" for note in found) or "Nothing that users will notice.")
            if found and not git("diff", "--name-only", "HEAD^1", "HEAD", "--", "tools/StoreScreenshots", "store/screenshots.json").strip():
                print("::notice::Users will notice this, and the Store screenshots' scenes don't change. Make sure they still show the app at its best.")
    elif args.command == "resume":
        tag = resume(GitHub(), None if missing_secrets() else store_from_env(), args.dry_run)
        if tag:
            output("finished", tag)
            print(f"::notice::The Store already had {tag}, so this run only published it on GitHub. To release something newer, run it again.")
        else:
            print("There's no release to finish.")
    elif args.command == "check":
        store = store_from_env()
        if store.has(args.version):
            print(f"::warning::The Store already has {args.version}. This run will only publish it on GitHub.")
        else:
            store.check_free()
            print("The Store is ready for a new submission.")
    elif args.command == "publish":
        publish(GitHub(), args.version)
        print(f"v{args.version} is public.")
    else:
        shots = load_shots(args.shots, Path(__file__).parent / "screenshots.json")
        store = store_from_env()
        try:
            status = submit(store, args.version, args.msix, shots, Path(args.notes).read_text(encoding="utf-8"), args.dry_run)
        except InStore:
            raise
        except ReleaseError:
            output("refused", "true")
            raise
        print("The Store took it. Nothing was sent and its draft is deleted." if args.dry_run else f"Store: {status}.")


if __name__ == "__main__":
    try:
        main()
    except ReleaseError as error:
        print(f"::error::{error}" if os.environ.get("GITHUB_ACTIONS") else f"Error: {error}", file=sys.stderr)
        sys.exit(1)
