"""Works out the next release and sends it to the Microsoft Store. Used by .github/workflows/release.yml.

  release.py plan patch|minor|major --latest v0.3.0 --out DIR   next version and its notes (version.txt, notes.txt)
  release.py check-pr EVENT.json                                does this pull request say what's new for users?
  release.py check                                              can the Store take a submission right now?
  release.py submit --version 0.4.0 --msix FILE --shots DIR --notes FILE [--dry-run]

plan reads the merged pull requests from GitHub (GH_REPO, GH_TOKEN). check and submit read STORE_TENANT_ID,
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
NOTES_LIMIT = 1500
PR_LIMIT = 600
CAPTION_LIMIT = 200
GITHUB = "https://api.github.com"
API = "https://manage.devcenter.microsoft.com"
LOGIN = "https://login.microsoftonline.com"
BLOCK_SIZE = 4 * 1024 * 1024


class ReleaseError(Exception):
    """Something the person releasing has to know about. Shown without a traceback."""


# ---------- Requests ----------

def send(method, url, body=None, headers=None, wait=time.sleep):
    attempts = 4 if method in ("GET", "PUT") else 1  # A repeated POST could create or commit twice.
    for attempt in range(1, attempts + 1):
        try:
            request = urllib.request.Request(url, data=body, method=method, headers=headers or {})
            with urllib.request.urlopen(request, timeout=120) as response:
                return response.read()
        except urllib.error.HTTPError as e:
            detail = f"HTTP {e.code}: {e.read().decode('utf-8', 'replace')[:1000]}"
            retry = e.code == 429 or e.code >= 500
        except (urllib.error.URLError, TimeoutError, ConnectionError) as e:
            detail, retry = str(e), True
        if not retry or attempt == attempts:
            # Without the query: an upload address carries its own key there.
            raise ReleaseError(f"{method} {url.split('?')[0]} failed. {detail}")
        wait(5 * attempt)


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


def pull_request(number):
    headers = {"Accept": "application/vnd.github+json"}
    if os.environ.get("GH_TOKEN"):
        headers["Authorization"] = f"Bearer {os.environ['GH_TOKEN']}"
    url = f"{GITHUB}/repos/{os.environ['GH_REPO']}/pulls/{number}"
    return json.loads(send("GET", url, headers=headers))


def notes_since(tag, read=pull_request):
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

    def blocking_draft(self):
        """The id of a leftover draft of ours that can be replaced, or None. Raises if someone else's work is there."""
        pending = self._call("GET").get("pendingApplicationSubmission")
        if not pending:
            return None
        submission = self._call("GET", f"/submissions/{pending['id']}")
        if submission.get("status") not in ("PendingCommit", "CommitFailed"):
            raise ReleaseError(f"The Store is still working on the previous submission ({submission.get('status')}). "
                               "Wait until it's published and run the release again.")
        if not submission.get("fileUploadUrl"):  # Only submissions made through the API have one.
            raise ReleaseError("There's an update started by hand in Partner Center. Submit it or delete it there first.")
        return pending["id"]

    def create(self):
        draft = self.blocking_draft()
        if draft:
            print(f"Deleting the unfinished submission {draft} from an earlier run.")
            self.delete(draft)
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

    def commit(self, submission_id):
        self._call("POST", f"/submissions/{submission_id}/commit")
        # From here on the Store has it, so a network problem is not a failed release.
        for _ in range(60):
            self._wait(15)
            try:
                reply = self._call("GET", f"/submissions/{submission_id}/status")
            except ReleaseError as e:
                print(f"Couldn't read the status, trying again. {e}")
                continue
            if reply["status"] == "CommitFailed":
                errors = (reply.get("statusDetails") or {}).get("errors") or []
                raise ReleaseError("The Store refused the submission: "
                                   + ("; ".join(f"{e.get('code')}: {e.get('details')}" for e in errors) or "no reason given"))
            if reply["status"] != "CommitStarted":
                return reply["status"]
        return "CommitStarted"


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

    files = {f"AutoEqualizer-{version}.msix": Path(msix)}
    packages = submission["applicationPackages"]
    minimums = {key: packages[-1].get(key, "None") if packages else "None" for key in ("minimumDirectXVersion", "minimumSystemRam")}
    for package in packages:
        package["fileStatus"] = "PendingDelete"
    packages.append({"fileName": f"AutoEqualizer-{version}.msix", "fileStatus": "PendingUpload", **minimums})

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
    """Sends the update and returns its status. A dry run does everything up to sending it, then deletes it: None."""
    submission = store.create()
    try:
        files = replace_content(submission, version, msix, shots, notes)
        store.save(submission)
        store.upload(submission["fileUploadUrl"], make_zip(files))
    finally:
        if dry_run:
            store.delete(submission["id"])
    return None if dry_run else store.commit(submission["id"])


# ---------- Command line ----------

def store_from_env():
    try:
        return Store(*(os.environ[f"STORE_{name}"] for name in ("TENANT_ID", "CLIENT_ID", "CLIENT_SECRET")))
    except KeyError as e:
        raise ReleaseError(f"{e.args[0]} isn't set.") from None


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    plan = commands.add_parser("plan")
    plan.add_argument("bump", choices=["patch", "minor", "major"])
    plan.add_argument("--latest", required=True)
    plan.add_argument("--out", required=True, type=Path)
    plan.add_argument("--dry-run", action="store_true", help="don't stop when there are no new notes")
    commands.add_parser("check-pr").add_argument("event", type=Path)
    commands.add_parser("check")
    send = commands.add_parser("submit")
    for name in ("--version", "--msix", "--shots", "--notes"):
        send.add_argument(name, required=True)
    send.add_argument("--dry-run", action="store_true", help="prepare it in the Store and delete it instead of sending it")
    args = parser.parse_args(argv)

    if args.command == "plan":
        version = next_version(args.latest, args.bump)
        notes = format_notes(notes_since(args.latest))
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
            body = json.loads(args.event.read_text(encoding="utf-8"))["pull_request"]["body"]
            print("\n".join(f"- {note}" for note in check_pr(body)) or "Nothing that users will notice.")
    elif args.command == "check":
        store_from_env().blocking_draft()
        print("The Store is ready for a new submission.")
    else:
        shots = load_shots(args.shots, Path(__file__).parent / "screenshots.json")
        status = submit(store_from_env(), args.version, args.msix, shots, Path(args.notes).read_text(encoding="utf-8"), args.dry_run)
        print("The Store took it. Nothing was sent and its draft is deleted." if args.dry_run else f"Sent to the Store. Status: {status}.")


if __name__ == "__main__":
    try:
        main()
    except ReleaseError as error:
        print(f"::error::{error}" if os.environ.get("GITHUB_ACTIONS") else f"Error: {error}", file=sys.stderr)
        sys.exit(1)
