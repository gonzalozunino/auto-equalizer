"""Local release checks. All GitHub calls are fakes."""
import contextlib
import io
import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "store"))
import release

BASH = "C:/Program Files/Git/bin/bash.exe" if sys.platform == "win32" else shutil.which("bash")


class ReleaseTours(unittest.TestCase):
    def setUp(self):
        self.catalog = [dict(Version="0.4.0", Steps=[
            dict(Target="Profile", Icon="A", Title="My Sound", Detail="Calibrate this output.")
        ])]
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        path = Path(folder.name) / "WhatsNew.json"
        path.write_text(json.dumps(self.catalog), encoding="utf-8")
        resource = patch.object(release, "TOURS", str(path))
        resource.start()
        self.addCleanup(resource.stop)

    def test_plan_accepts_both_choices_and_preserves_notes(self):
        for choice, published, latest, bump in [
            ("yes", self.catalog[:-1], "v0.3.0", "minor"),
            ("no", self.catalog, "v0.4.0", "patch"),
        ]:
            with self.subTest(choice=choice), tempfile.TemporaryDirectory() as folder, \
                    patch.object(release, "git", side_effect=[release.TOURS, json.dumps(published)]), \
                    patch.object(release, "GitHub"), patch.object(release, "notes_since", return_value=["Store note."]), \
                    contextlib.redirect_stdout(io.StringIO()):
                release.main(["plan", bump, "--latest", latest, "--tour", choice, "--out", folder, "--dry-run"])
                self.assertIn("Store note.", (Path(folder) / "notes.txt").read_text())

    def test_mismatches_stop_before_notes_or_files(self):
        for choice, latest, bump in [("yes", "v0.4.0", "minor"), ("no", "v0.3.0", "minor"),
                                      ("yes", "v0.3.0", "patch")]:
            with self.subTest(choice=choice), tempfile.TemporaryDirectory() as folder, patch.object(release, "notes_since") as notes:
                with self.assertRaises(release.ReleaseError):
                    release.main(["plan", bump, "--latest", latest, "--tour", choice, "--out", folder, "--dry-run"])
                notes.assert_not_called()
                self.assertFalse(list(Path(folder).iterdir()))

    def test_bad_steps_and_versions(self):
        step = self.catalog[0]["Steps"][0]
        for steps in [[], [dict(step, Title=" ")], [dict(step, Target="Missing")], [dict(step, Icon="")]]:
            with self.assertRaises(release.ReleaseError):
                release.validate_tours([dict(Version="0.5.0", Steps=steps)], "v0.4.0", "0.5.0", "yes")
        with self.assertRaises(release.ReleaseError):
            release.validate_tours(self.catalog * 2, "v0.4.0", "0.5.0", "no")

    def test_history_is_preserved(self):
        self.catalog[0]["Steps"][0]["Title"] = "The old title"
        with patch.object(release, "git", side_effect=[release.TOURS, json.dumps(self.catalog)]), \
                self.assertRaisesRegex(release.ReleaseError, "published tours"), contextlib.redirect_stdout(io.StringIO()):
            release.check_tours("v0.4.0", "0.4.1", "no")


@unittest.skipUnless(BASH and Path(BASH).exists(), "Needs Bash")
class ReleasePrompt(unittest.TestCase):
    def run_fake(self, answer, *args):
        script = """
        gh() {
            echo "fake gh $*" >&2
            case "$1 $2" in
                "run list") if [ -f started ]; then echo 2; else echo 1; fi ;;
                "workflow run") touch started ;;
                "run watch") return 0 ;;
                *) return 1 ;;
            esac
        }
        sleep() { :; }
        source "$0" "$@"
        """
        with tempfile.TemporaryDirectory() as folder:
            return subprocess.run([BASH, "--noprofile", "--norc", "-c", script,
                                   (ROOT / "release.sh").as_posix(), "minor", *args],
                                  cwd=folder, input=answer, capture_output=True, encoding="utf-8", timeout=10)

    def test_answer_and_noninteractive_options(self):
        for answer, flags, expected in [("maybe\ny\n", ["--dry-run"], "yes"), ("N\n", [], "no"),
                                        ("", ["--no-tour", "--dry-run"], "no"), ("", ["--tour"], "yes")]:
            result = self.run_fake(answer, *flags)
            self.assertEqual(result.returncode, 0, result.stderr)
            self.assertEqual("What's New tour" in result.stderr, bool(answer))
            dry = str("--dry-run" in flags).lower()
            self.assertIn(f"--ref main -f bump=minor -f dry_run={dry} -f tour={expected}", result.stderr)

    def test_no_dispatch_on_eof_or_conflicting_flags(self):
        for args in [[], ["--tour", "--no-tour"], ["--unknown"]]:
            result = self.run_fake("", *args)
            self.assertNotEqual(result.returncode, 0)
            self.assertNotIn("fake gh", result.stderr)
