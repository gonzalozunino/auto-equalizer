"""Works out the next release and sends it to the Microsoft Store. Used by .github/workflows/release.yml.

  release.py plan patch|minor|major --latest v0.3.0 --out DIR   next version and its notes (version.txt, notes.txt)
  release.py check                                              can the Store take a submission right now?
  release.py submit --version 0.4.0 --msix FILE --shots DIR --notes FILE [--draft]

check and submit read STORE_TENANT_ID, STORE_CLIENT_ID and STORE_CLIENT_SECRET. Only the standard library is needed.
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
from collections import Counter
from pathlib import Path

STORE_ID = "9NMLTRLR9CQ0"
LANGUAGE = "en-us"
NOTES_FILE = "store/whats-new.md"
NOTES_LIMIT = 1500
CAPTION_LIMIT = 200
API = "https://manage.devcenter.microsoft.com"
LOGIN = "https://login.microsoftonline.com"
BLOCK_SIZE = 4 * 1024 * 1024


class ReleaseError(Exception):
    """Something the person releasing has to know about. Shown without a traceback."""


# ---------- Version and notes ----------

def next_version(latest, bump):
    match = re.fullmatch(r"v?(\d+)\.(\d+)\.(\d+)", latest)
    if not match:
        raise ReleaseError(f"The latest release, {latest!r}, isn't a version like v0.3.0.")
    major, minor, patch = map(int, match.groups())
    return {"major": f"{major + 1}.0.0", "minor": f"{major}.{minor + 1}.0", "patch": f"{major}.{minor}.{patch + 1}"}[bump]


def bullets(text):
    return [line[2:].strip() for line in text.splitlines() if line.startswith("- ") and line[2:].strip()]


def new_notes(now, before, required=True):
    """Bullets in the file now that weren't there at the last release, in file order. A dry run can go without."""
    old = Counter(bullets(before))
    fresh = []
    for bullet in bullets(now):
        if old[bullet]:
            old[bullet] -= 1
        else:
            fresh.append(bullet)
    if not fresh and not required:
        return "- (No notes yet)"
    if not fresh:
        raise ReleaseError(f"Nothing new to announce: add at least one bullet to {NOTES_FILE} first.")
    notes = "\n".join(f"- {bullet}" for bullet in fresh)
    if len(notes) > NOTES_LIMIT:
        raise ReleaseError(f"The notes are {len(notes)} characters long and the Store takes {NOTES_LIMIT}.")
    return notes


def file_at(tag, path):
    """The file as it was in a release; empty if that release didn't have it."""
    git = lambda *a: subprocess.run(["git", *a], capture_output=True, encoding="utf-8")
    if git("rev-parse", "--verify", f"{tag}^{{commit}}").returncode:
        raise ReleaseError(f"The tag {tag} isn't in this checkout.")
    if not git("ls-tree", "--name-only", tag, "--", path).stdout.strip():
        return ""
    return git("show", f"{tag}:{path}").stdout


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

    def _send(self, method, url, body=None, headers=None):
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
            self._wait(5 * attempt)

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
            self._call("DELETE", f"/submissions/{draft}")
        return self._call("POST", "/submissions")  # A copy of what's live now.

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


def submit(store, version, msix, shots, notes, draft):
    submission = store.create()
    files = replace_content(submission, version, msix, shots, notes)
    store.save(submission)
    store.upload(submission["fileUploadUrl"], make_zip(files))
    if draft:
        return "Draft"
    return store.commit(submission["id"])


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
    commands.add_parser("check")
    send = commands.add_parser("submit")
    for name in ("--version", "--msix", "--shots", "--notes"):
        send.add_argument(name, required=True)
    send.add_argument("--draft", action="store_true", help="leave it as a draft instead of sending it to certification")
    args = parser.parse_args(argv)

    if args.command == "plan":
        version = next_version(args.latest, args.bump)
        notes = new_notes(Path(NOTES_FILE).read_text(encoding="utf-8"), file_at(args.latest, NOTES_FILE),
                          required=not args.dry_run)
        args.out.mkdir(parents=True, exist_ok=True)
        (args.out / "version.txt").write_text(version, encoding="utf-8")
        (args.out / "notes.txt").write_text(notes, encoding="utf-8")
        print(f"{args.latest} -> v{version}\n\n{notes}")
    elif args.command == "check":
        store_from_env().blocking_draft()
        print("The Store is ready for a new submission.")
    else:
        shots = load_shots(args.shots, Path(__file__).parent / "screenshots.json")
        status = submit(store_from_env(), args.version, args.msix, shots, Path(args.notes).read_text(encoding="utf-8"), args.draft)
        print("Saved as a draft in Partner Center. Nothing was sent." if status == "Draft" else f"Sent to the Store. Status: {status}.")


if __name__ == "__main__":
    try:
        main()
    except ReleaseError as error:
        print(f"::error::{error}" if os.environ.get("GITHUB_ACTIONS") else f"Error: {error}", file=sys.stderr)
        sys.exit(1)
