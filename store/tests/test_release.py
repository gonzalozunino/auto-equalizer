"""Run with: python -m unittest discover store/tests"""
import contextlib
import io
import json
import os
import re
import sys
import tempfile
import threading
import unittest
import zipfile
from unittest import mock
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
        self.version = "0.3.0"
        self.lose_commit = 0  # The error it answers a commit with.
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
            "applicationPackages": [{"id": "1", "fileName": "old.msix", "version": f"{self.version}.0", "fileStatus": "Uploaded", "minimumDirectXVersion": "None", "minimumSystemRam": "Memory2GB"}],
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
            return 200, {"pendingApplicationSubmission": {"id": self.pending["id"]} if self.pending else None,
                         "lastPublishedApplicationSubmission": {"id": "live"}}
        if (method, short) == ("GET", "/submissions/live"):
            return 200, self.live("live", "Published")
        if (method, short) == ("GET", "/submissions/old"):
            return 200, self.pending
        if (method, short) == ("DELETE", "/submissions/new"):
            return 204, None
        if (method, short) == ("DELETE", "/submissions/old"):
            self.pending = None
            return 204, None
        if (method, short) == ("POST", "/submissions"):
            return (409, {"message": "pending"}) if self.pending else (201, self.live())
        if (method, short) == ("PUT", "/submissions/new"):
            self.saved = json.loads(body)
            return 200, self.saved
        if (method, short) == ("POST", "/submissions/new/commit"):
            return (self.lose_commit, {"message": "no"}) if self.lose_commit else (202, {"status": "CommitStarted"})
        if (method, short) == ("GET", "/submissions/new/status"):
            if not self.statuses:
                return 400, {"message": "no idea"}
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

    def submit(self, dry_run=False):
        return release.submit(self.store(), "0.4.0", self.msix, self.shots, NOTES, dry_run)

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

    def test_a_dry_run_uploads_and_then_deletes_its_draft(self):
        self.assertIsNone(self.submit(dry_run=True))
        self.assertIsNotNone(self.fake.zip)
        self.assertEqual(self.fake.calls[-1], "DELETE /submissions/new")
        self.assertNotIn("POST /submissions/new/commit", self.fake.calls)

    def test_a_failed_dry_run_deletes_its_draft_too(self):
        self.fake.price = "Base"
        with self.assertRaisesRegex(release.ReleaseError, "price"):
            self.submit(dry_run=True)
        self.assertEqual(self.fake.calls[-1], "DELETE /submissions/new")

    def test_never_touches_a_draft_that_was_already_there(self):
        for upload in (None, "https://made-by-the-api"):
            for dry_run in (True, False):
                self.fake.pending = {**self.fake.live("old"), "fileUploadUrl": upload}
                self.fake.calls.clear()
                with self.assertRaisesRegex(release.ReleaseError, "already has a draft"):
                    self.submit(dry_run)
                self.assertEqual({c.split()[0] for c in self.fake.calls if "token" not in c}, {"GET"})

    def test_a_refused_update_is_explained_and_left_alone(self):
        self.fake.pending = self.fake.live("old", "CertificationFailed")
        with self.assertRaisesRegex(release.ReleaseError, "CertificationFailed"):
            self.submit()
        self.assertIsNotNone(self.fake.pending)

    def test_a_version_the_store_has_is_not_sent_twice(self):
        self.fake.version = "0.4.0"
        self.assertIn("not sent again", self.submit())
        self.fake.version = "0.3.0"
        self.fake.pending = self.fake.live("old", "Certification")
        self.fake.pending["applicationPackages"].append({"fileName": "AutoEqualizer-0.4.0.msix", "fileStatus": "Uploaded"})
        self.assertIn("not sent again", self.submit())
        self.assertNotIn("POST /submissions", self.fake.calls)

    def run_command(self, *args):
        """The real command line, as the workflow calls it. Returns its error and what it told the next steps."""
        notes, outputs = self.dir / "notes.txt", self.dir / "outputs"
        notes.write_text(NOTES)
        outputs.write_text("")
        store = self.store()
        env = {"STORE_TENANT_ID": "tenant", "STORE_CLIENT_ID": "client", "STORE_CLIENT_SECRET": "secret", "GITHUB_OUTPUT": str(outputs)}
        with mock.patch.dict(os.environ, env), mock.patch.object(release, "load_shots", lambda *_: self.shots), \
                mock.patch.object(release, "Store", lambda *_: store):
            try:
                release.main(["submit", "--version", "0.4.0", "--msix", str(self.msix), "--shots", "x", "--notes", str(notes), *args])
                return None, outputs.read_text()
            except release.ReleaseError as e:
                return e, outputs.read_text()

    def test_a_refused_commit_is_undone(self):
        self.fake.statuses = ["CommitStarted", "CommitFailed"]
        error, outputs = self.run_command()
        self.assertRegex(str(error), "refused")
        self.assertIn("DELETE /submissions/new", self.fake.calls)
        self.assertEqual(outputs, "refused=true\n")  # The hidden GitHub release can go.

    def test_every_other_failure_stops_the_release_and_keeps_everything(self):
        self.assertEqual(len(release.FAILED), 6)
        for status in release.FAILED[1:]:
            with self.subTest(status):
                self.fake.calls.clear()
                self.fake.statuses = ["CommitStarted", status]
                error, outputs = self.run_command()
                self.assertIsNotNone(error, "It would publish on GitHub")
                self.assertIn(status, str(error))
                self.assertNotIn("DELETE /submissions/new", self.fake.calls)
                self.assertEqual(outputs, "")

    def test_an_unknown_status_is_not_taken_as_accepted(self):
        self.fake.statuses = ["CommitStarted", "SomethingNew"]
        error, outputs = self.run_command()
        self.assertIn("SomethingNew", str(error))
        self.assertNotIn("DELETE /submissions/new", self.fake.calls)
        self.assertEqual(outputs, "")

    def test_every_good_status_is_a_success(self):
        for status in ("PreProcessing", "Certification", "PendingPublication", "Release", "Publishing", "Published"):
            self.fake.statuses = ["CommitStarted", status]
            self.assertEqual(self.submit(), status)

    def test_a_lost_answer_to_the_commit_is_settled_by_the_status(self):
        self.fake.lose_commit = 504
        self.assertEqual(self.submit(), "PreProcessing")
        self.assertNotIn("DELETE /submissions/new", self.fake.calls)

    def test_a_rejected_commit_is_undone(self):
        self.fake.lose_commit = 409
        self.fake.statuses = ["PendingCommit"] * 10
        error, outputs = self.run_command()
        self.assertIn("409", str(error))
        self.assertEqual(self.fake.calls[-1], "DELETE /submissions/new")
        self.assertEqual(outputs, "refused=true\n")

    def test_stale_pending_commit_does_not_allow_cleanup(self):
        self.fake.lose_commit = 409
        self.fake.statuses = ["PendingCommit"]
        error, outputs = self.run_command()
        self.assertIsInstance(error, release.InStore)
        self.assertNotIn("DELETE /submissions/new", self.fake.calls)
        self.assertEqual(outputs, "")

    def test_an_unconfirmed_commit_is_kept(self):
        for answer, status in ((504, "PendingCommit"), (0, "PendingCommit"), (0, "CommitStarted")):
            with self.subTest(answer=answer, status=status):
                self.fake.calls.clear()
                self.fake.lose_commit = answer
                self.fake.statuses = [status] * 60
                error, outputs = self.run_command()
                self.assertIsInstance(error, release.InStore)
                self.assertNotIn("DELETE /submissions/new", self.fake.calls)
                self.assertEqual(outputs, "")

    def test_when_nobody_knows_nothing_is_undone(self):
        self.fake.lose_commit = 504
        self.fake.statuses = []  # Every status request fails.
        with self.assertRaises(release.InStore):
            self.submit()
        self.assertNotIn("DELETE /submissions/new", self.fake.calls)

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
        self.assertEqual(self.fake.calls[-1], "DELETE /submissions/new")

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

    def test_notes_that_do_not_fit_leave_out_the_oldest(self):
        with contextlib.redirect_stdout(io.StringIO()) as said:
            self.assertEqual(release.format_notes(["new", "x" * 1500]), "- new")
        self.assertIn("Left out", said.getvalue())


class FakeGitHub:
    def __init__(self, *tags):
        self.releases = [{"id": n, "tag_name": tag} for n, tag in enumerate(tags)]
        self.published, self.deleted = [], []

    def hidden_releases(self): return self.releases

    def publish(self, hidden): self.published.append(hidden["tag_name"])

    def delete(self, hidden): self.deleted.append(hidden["tag_name"])


class ResumeTests(unittest.TestCase):
    """What the next run does with a release that a failed one left hidden."""

    def setUp(self):
        self.fake = FakeStore()
        self.addCleanup(self.fake.close)
        self.github = FakeGitHub("v0.4.0")

    def resume(self, credentials=True, dry_run=False):
        store = release.Store("tenant", "client", "secret", api=self.fake.url, login=self.fake.url, wait=lambda _: None) if credentials else None
        with contextlib.redirect_stdout(io.StringIO()):
            with mock.patch.dict(os.environ, {name: "" for name in release.SECRETS}):  # How GitHub passes missing ones.
                return release.resume(self.github, store, dry_run)

    def in_the_store(self, status):
        self.fake.pending = self.fake.live("old", status)
        self.fake.pending["applicationPackages"].append({"fileName": "AutoEqualizer-0.4.0.msix", "fileStatus": "Uploaded"})

    def assertUntouched(self):
        self.assertEqual((self.github.published, self.github.deleted), ([], []))
        self.assertFalse([c for c in self.fake.calls if c.startswith("DELETE")])

    def test_publishes_what_the_store_already_has(self):
        self.in_the_store("Certification")
        self.assertEqual(self.resume(), "v0.4.0")
        self.assertEqual((self.github.published, self.github.deleted), (["v0.4.0"], []))

    def test_starts_over_if_the_store_does_not_have_it(self):
        self.assertIsNone(self.resume())
        self.assertEqual((self.github.published, self.github.deleted), ([], ["v0.4.0"]))

    def test_without_credentials_it_stops_and_keeps_the_hidden_release(self):
        with self.assertRaisesRegex(release.ReleaseError, "STORE_CLIENT_SECRET.*run the release again"):
            self.resume(credentials=False)
        self.assertUntouched()

    def test_finishes_once_the_credentials_are_back(self):
        self.fake.version = "0.4.0"  # Live by now.
        with self.assertRaises(release.ReleaseError):
            self.resume(credentials=False)
        self.assertEqual(self.resume(), "v0.4.0")
        self.assertEqual((self.github.published, self.github.deleted), (["v0.4.0"], []))

    def test_one_missing_secret_is_enough_to_stop(self):
        env = {name: "x" for name in release.SECRETS} | {"STORE_TENANT_ID": ""}
        with mock.patch.dict(os.environ, env), mock.patch.object(release, "GitHub", lambda: self.github):
            with self.assertRaisesRegex(release.ReleaseError, "without STORE_TENANT_ID there"):
                release.main(["resume"])
        self.assertUntouched()

    def test_a_failed_update_deleted_in_partner_center_starts_over(self):
        self.in_the_store("CertificationFailed")
        with self.assertRaises(release.InStore):
            self.resume()
        self.fake.pending = None
        self.assertIsNone(self.resume())
        self.assertEqual(self.github.deleted, ["v0.4.0"])

    def test_without_credentials_and_nothing_halfway_it_goes_on(self):
        self.github = FakeGitHub()
        self.assertIsNone(self.resume(credentials=False))

    def test_a_failed_or_unconfirmed_update_keeps_the_hidden_release(self):
        for status in ("PendingCommit", "CommitStarted", "SomethingNew", *release.FAILED):
            with self.subTest(status):
                self.in_the_store(status)
                with self.assertRaisesRegex(release.ReleaseError, status):
                    self.resume()
                self.assertUntouched()

    def test_a_dry_run_changes_nothing(self):
        for status in (None, "Certification", "PendingCommit", "CertificationFailed"):
            self.in_the_store(status) if status else None
            self.assertIsNone(self.resume(dry_run=True))
        self.assertIsNone(self.resume(credentials=False, dry_run=True))
        self.assertUntouched()

    def test_only_its_own_hidden_releases_count(self):
        def made(tag, draft, login): return {"id": 1, "tag_name": tag, "draft": draft, "author": {"login": login}}
        bot = "github-actions[bot]"
        github = release.GitHub.__new__(release.GitHub)
        github._call = lambda *_: [made("v0.4.0", True, bot), made("v0.3.0", False, bot), made("v0.5.0", True, "someone"), made("test", True, bot)]
        self.assertEqual([r["tag_name"] for r in github.hidden_releases()], ["v0.4.0"])


class SectionTests(unittest.TestCase):
    def test_bullets(self):
        body = "Intro\r\n- not this\r\n\r\n## What's new\r\n<!-- - nor this -->\r\n- One.\r\n* Two.\r\n\r\n## Testing\r\n- nor this\r\n"
        self.assertEqual(release.section(body), ["One.", "Two."])
        self.assertEqual(release.section("### What\u2019s New:\n- One."), ["One."])

    def test_none(self):
        for text in ("None", "none.", "- None", "None\n\nGenerated with a tool"):
            self.assertEqual(release.section(f"## What's new\n\n{text}"), [], text)

    def test_missing(self):
        template = (Path(release.__file__).parents[1] / ".github/pull_request_template.md").read_text(encoding="utf-8")
        for body in (None, "", "Fixes things", "## What's new\n", "## What's new in the code\n- x", template):
            self.assertIsNone(release.section(body), body)
            with self.assertRaisesRegex(release.ReleaseError, "needs a"):
                release.check_pr(body)

    def test_too_long(self):
        with self.assertRaisesRegex(release.ReleaseError, "too long"):
            release.check_pr("## What's new\n- " + "x" * 601)


class NotesTests(unittest.TestCase):
    """Against a real repository with one commit for each way a change can arrive."""

    def setUp(self):
        folder = tempfile.TemporaryDirectory(ignore_cleanup_errors=True)
        self.addCleanup(folder.cleanup)
        self.addCleanup(os.chdir, os.getcwd())
        os.chdir(folder.name)
        release.git("init", "-q", "-b", "main")
        for key, value in (("user.name", "t"), ("user.email", "t@example.com"), ("commit.gpgsign", "false")):
            release.git("config", key, value)
        self.commit("Start", "src/start")
        release.git("tag", "v1.0.0")
        self.prs = {}

    def commit(self, message, path):
        Path(path).parent.mkdir(exist_ok=True)
        Path(path).write_text(message)
        release.git("add", ".")
        release.git("commit", "-qm", message)

    def pr(self, number, body, who="OWNER"):
        self.prs[str(number)] = {"body": body, "author_association": who}

    def notes(self):
        with contextlib.redirect_stdout(io.StringIO()):
            return release.notes_since("v1.0.0", self.prs.__getitem__)

    def test_takes_them_from_merged_pull_requests_newest_first(self):
        self.commit("Internal name (#1)", "src/a")
        self.commit("Another (#2)", "src/b")
        self.pr(1, "## What's new\n- First.")
        self.pr(2, "## What's new\n- Second.\n- Third.")
        self.assertEqual(self.notes(), ["Second.", "Third.", "First."])

    def test_internal_changes_stay_out(self):
        self.commit("Tests (#1)", "tests/a")  # Not even looked up.
        self.commit("Engine nobody uses yet (#2)", "src/a")
        self.pr(2, "## What's new\nNone")
        self.assertEqual(self.notes(), [])

    def test_without_a_section_the_title_is_used(self):
        self.commit("Bigger labels (#1)", "src/a")
        self.pr(1, "No section")
        self.commit("Fix the crash on start\n\nDetails.", "src/b")
        self.assertEqual(self.notes(), ["Fix the crash on start", "Bigger labels"])

    def test_merge_commits(self):
        release.git("checkout", "-qb", "work")
        self.commit("Step one", "src/a")
        self.commit("Step two", "src/b")
        release.git("checkout", "-q", "main")
        release.git("merge", "-q", "--no-ff", "work", "-m", "Merge pull request #7 from someone/work", "-m", "Overlay opacity")
        self.pr(7, None)
        self.assertEqual(self.notes(), ["Overlay opacity"])

    def test_an_outsiders_description_is_not_published(self):
        self.commit("Fix a typo (#1)", "src/a")
        self.pr(1, "## What's new\n- Buy my thing.", "CONTRIBUTOR")
        self.assertEqual(self.notes(), ["Fix a typo"])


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
