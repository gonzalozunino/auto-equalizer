"""Run with: python -m unittest discover store/tests"""
import contextlib
import io
import json
import re
import sys
import tempfile
import threading
import unittest
import zipfile
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parents[1]))
import release  # noqa: E402

NOTES = "- New overlay.\n- Faster start."


class FakeStore:
    """A small copy of Microsoft's API: remembers every call and what was uploaded."""

    def __init__(self):
        self.calls, self.blocks, self.zip = [], {}, None
        self.pending = None
        self.price = "Free"
        self.statuses = ["CommitStarted", "PreProcessing"]
        self.fail_once = set()
        self.token_error = False
        fake = self

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *args): pass

            def handle_any(self):
                body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
                code, reply = fake.answer(self.command, self.path, body, self.headers)
                data = b"" if reply is None else json.dumps(reply).encode()
                self.send_response(code)
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            do_GET = do_POST = do_PUT = do_DELETE = handle_any

        self.server = HTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self.server.server_port}"
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def close(self):
        self.server.shutdown()
        self.server.server_close()

    def live(self, id="new", status="PendingCommit"):
        return {
            "id": id, "status": status, "fileUploadUrl": f"{self.url}/blob?sig=a+b%2Fc", "pricing": {"priceId": self.price},
            "targetPublishMode": "Manual", "notesForCertification": "keep me",
            "applicationPackages": [{"id": "1", "fileName": "old.msix", "fileStatus": "Uploaded", "minimumDirectXVersion": "None", "minimumSystemRam": "Memory2GB"}],
            "listings": {"en-us": {"baseListing": {"description": "keep me too", "releaseNotes": "old", "images": [
                {"id": "7", "fileName": "tile.png", "fileStatus": "Uploaded", "imageType": "Icon"},
                {"id": "8", "fileName": "1.png", "fileStatus": "Uploaded", "imageType": "Screenshot"}]}}},
        }

    def answer(self, method, path, body, headers):
        app = f"/v1.0/my/applications/{release.STORE_ID}"
        short = path.replace(app, "")
        self.calls.append(f"{method} {short}")
        if short in self.fail_once:
            self.fail_once.remove(short)
            return 503, {"message": "busy"}
        if path == "/tenant/oauth2/token":
            return (401, {"error": "invalid_client"}) if self.token_error else (200, {"access_token": "t"})
        if path.startswith("/blob"):
            assert "sig=a%2Bb%2Fc" in path, path
            if "comp=blocklist" in path:
                self.zip = b"".join(self.blocks[i] for i in re.findall("<Latest>(.*?)</Latest>", body.decode()))
            else:
                from urllib.parse import parse_qs, urlparse
                self.blocks[parse_qs(urlparse(path).query)["blockid"][0]] = body
            return 201, None
        assert headers["Authorization"] == "Bearer t"
        if method == "POST" and not headers.get("Content-Type", "").startswith("application/json"):
            return 400, {"message": "Only JSON content is accepted"}  # What the real one answers.
        if (method, short) == ("GET", ""):
            return 200, {"pendingApplicationSubmission": {"id": self.pending["id"]} if self.pending else None}
        if (method, short) == ("GET", "/submissions/old"):
            return 200, self.pending
        if (method, short) == ("DELETE", "/submissions/old"):
            self.pending = None
            return 204, None
        if (method, short) == ("POST", "/submissions"):
            return (409, {"message": "pending"}) if self.pending else (201, self.live())
        if (method, short) == ("PUT", "/submissions/new"):
            self.saved = json.loads(body)
            return 200, self.saved
        if (method, short) == ("POST", "/submissions/new/commit"):
            return 202, {"status": "CommitStarted"}
        if (method, short) == ("GET", "/submissions/new/status"):
            status = self.statuses.pop(0)
            return 200, {"status": status, "statusDetails": {"errors": [{"code": "InvalidArchive", "details": "bad zip"}]}}
        return 404, {"message": short}


class SubmitTests(unittest.TestCase):
    def setUp(self):
        self.fake = FakeStore()
        self.addCleanup(self.fake.close)
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.dir = Path(folder.name)
        self.msix = self.dir / "AutoEqualizer.msix"
        self.msix.write_bytes(b"package" * 1_000_000)  # More than one upload block.
        (self.dir / "1-main.png").write_bytes(b"png")
        self.shots = [(self.dir / "1-main.png", "Main window")]
        self.output = contextlib.redirect_stdout(io.StringIO())
        self.output.__enter__()
        self.addCleanup(self.output.__exit__, None, None, None)

    def store(self):
        return release.Store("tenant", "client", "secret", api=self.fake.url, login=self.fake.url, wait=lambda _: None)

    def submit(self, draft=False):
        return release.submit(self.store(), "0.4.0", self.msix, self.shots, NOTES, draft)

    def test_sends_package_screenshots_and_notes(self):
        self.assertEqual(self.submit(), "PreProcessing")
        saved = self.fake.saved
        self.assertEqual([(p["fileName"], p["fileStatus"]) for p in saved["applicationPackages"]],
                         [("old.msix", "PendingDelete"), ("AutoEqualizer-0.4.0.msix", "PendingUpload")])
        self.assertEqual(saved["applicationPackages"][1]["minimumSystemRam"], "Memory2GB")
        base = saved["listings"]["en-us"]["baseListing"]
        self.assertEqual(base["releaseNotes"], NOTES)
        self.assertEqual([(i["fileName"], i["fileStatus"]) for i in base["images"]],
                         [("tile.png", "Uploaded"), ("1.png", "PendingDelete"), ("screenshots-0.4.0/1-main.png", "PendingUpload")])
        self.assertEqual(base["images"][2]["description"], "Main window")
        self.assertEqual(saved["targetPublishMode"], "Immediate")

    def test_leaves_the_rest_of_the_listing_alone(self):
        self.submit()
        self.assertEqual(self.fake.saved["notesForCertification"], "keep me")
        self.assertEqual(self.fake.saved["listings"]["en-us"]["baseListing"]["description"], "keep me too")

    def test_zip_matches_the_names_in_the_submission(self):
        self.submit()
        self.assertGreater(len(self.fake.blocks), 1)
        with zipfile.ZipFile(io.BytesIO(self.fake.zip)) as archive:
            self.assertEqual(archive.namelist(), ["AutoEqualizer-0.4.0.msix", "screenshots-0.4.0/1-main.png"])
            self.assertEqual(archive.read("AutoEqualizer-0.4.0.msix"), self.msix.read_bytes())

    def test_draft_is_never_committed(self):
        self.assertEqual(self.submit(draft=True), "Draft")
        self.assertIsNotNone(self.fake.zip)
        self.assertNotIn("POST /submissions/new/commit", self.fake.calls)

    def test_replaces_its_own_unfinished_draft(self):
        self.fake.pending = self.fake.live("old")
        self.submit()
        self.assertIn("DELETE /submissions/old", self.fake.calls)

    def test_stops_at_a_draft_started_by_hand(self):
        self.fake.pending = {**self.fake.live("old"), "fileUploadUrl": None}
        with self.assertRaisesRegex(release.ReleaseError, "by hand"):
            self.submit()
        self.assertFalse([c for c in self.fake.calls if c.startswith(("DELETE", "PUT", "POST /sub"))])

    def test_stops_while_the_previous_version_is_in_certification(self):
        self.fake.pending = self.fake.live("old", "Certification")
        with self.assertRaisesRegex(release.ReleaseError, "Certification"):
            self.submit()
        self.assertNotIn("DELETE /submissions/old", self.fake.calls)

    def test_stops_if_the_price_is_not_free(self):
        self.fake.price = "Base"
        with self.assertRaisesRegex(release.ReleaseError, "price"):
            self.submit()
        self.assertNotIn("PUT /submissions/new", self.fake.calls)

    def test_reports_why_the_store_refused(self):
        self.fake.statuses = ["CommitFailed"]
        with self.assertRaisesRegex(release.ReleaseError, "InvalidArchive: bad zip"):
            self.submit()

    def test_a_status_error_after_the_commit_is_not_a_failure(self):
        self.fake.fail_once = {"/submissions/new/status"}
        self.assertEqual(self.submit(), "PreProcessing")
        self.assertEqual(self.fake.calls.count("POST /submissions/new/commit"), 1)

    def test_an_unanswered_create_is_not_repeated(self):
        self.fake.fail_once = {"/submissions"}
        with self.assertRaises(release.ReleaseError):
            self.submit()
        self.assertEqual(self.fake.calls.count("POST /submissions"), 1)

    def test_bad_credential(self):
        self.fake.token_error = True
        with self.assertRaisesRegex(release.ReleaseError, "credential"):
            self.store()


class PlanTests(unittest.TestCase):
    def test_versions(self):
        for bump, expected in (("patch", "0.3.1"), ("minor", "0.4.0"), ("major", "1.0.0")):
            self.assertEqual(release.next_version("v0.3.0", bump), expected)
        with self.assertRaises(release.ReleaseError):
            release.next_version("v0.3.0-beta", "patch")

    def test_only_new_bullets(self):
        self.assertEqual(release.new_notes("# Title\nintro\n- C\n- Bug fixes.\n- A\n- Bug fixes.\n", "- A\n- Bug fixes.\n"), "- C\n- Bug fixes.")

    def test_needs_notes(self):
        with self.assertRaisesRegex(release.ReleaseError, "Nothing new"):
            release.new_notes("- A\n", "- A\n")
        self.assertIn("No notes", release.new_notes("", "", required=False))

    def test_notes_limit(self):
        with self.assertRaisesRegex(release.ReleaseError, "1500"):
            release.new_notes("- " + "x" * 1500, "")


class ScreenshotListTests(unittest.TestCase):
    def test_a_missing_screenshot_stops_the_release(self):
        spec = Path(release.__file__).parent / "screenshots.json"
        with tempfile.TemporaryDirectory() as folder, self.assertRaisesRegex(release.ReleaseError, "1-main.png"):
            release.load_shots(folder, spec)

    def test_the_list_in_the_repo_is_valid(self):
        spec = Path(release.__file__).parent / "screenshots.json"
        with tempfile.TemporaryDirectory() as folder:
            for entry in json.loads(spec.read_text(encoding="utf-8")):
                (Path(folder) / entry["file"]).write_bytes(b"")
            self.assertGreaterEqual(len(release.load_shots(folder, spec)), 4)


if __name__ == "__main__":
    unittest.main()
