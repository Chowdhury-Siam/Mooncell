import importlib.util
from pathlib import Path
import unittest
from unittest.mock import Mock, patch
from urllib.error import HTTPError

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location("release_plan", ROOT / "scripts/release_plan.py")
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


class ReleasePlanTests(unittest.TestCase):
    def test_version_matches_packages(self):
        self.assertEqual(mod.read_tag(), "v" + mod.tomllib.loads((ROOT / "core/Cargo.toml").read_text())["package"]["version"])

    def test_main_and_matching_tag(self):
        for ref in ("refs/heads/main", "refs/tags/v0.8.9"):
            self.assertTrue(mod.plan("v0.8.9", ref, "abc", "push", lambda _: False, lambda _: None))
        self.assertTrue(mod.plan("v0.8.9", "refs/tags/v0.8.9", "abc", "push", lambda _: False, lambda _: "abc"))

    def test_existing_release_never_replaced(self):
        lookup = Mock(side_effect=AssertionError("must skip tag lookup"))
        self.assertFalse(mod.plan("v0.8.9", "refs/heads/main", "abc", "push", lambda _: True, lookup))
        lookup.assert_not_called()

    def test_wrong_ref_or_commit_rejected(self):
        for ref, event, commit in (
            ("refs/heads/main", "pull_request", None),
            ("refs/heads/dev", "push", None),
            ("refs/tags/v0.8.8", "push", None),
            ("refs/heads/main", "push", "different"),
        ):
            with self.assertRaises(ValueError):
                mod.plan("v0.8.9", ref, "abc", event, lambda _: False, lambda _: commit)

    @patch.dict(mod.os.environ, {"GITHUB_API_URL": "https://api.github.com", "GITHUB_REPOSITORY": "test/repo", "GH_TOKEN": "fake-token"})
    def test_release_lookup_distinguishes_404_from_failures(self):
        with patch.object(mod, "urlopen", side_effect=HTTPError("https://api.github.com", 404, "missing", None, None)):
            self.assertFalse(mod.release_exists("v0.8.9"))
        with patch.object(mod, "urlopen", side_effect=HTTPError("https://api.github.com", 403, "denied", None, None)):
            with self.assertRaises(HTTPError):
                mod.release_exists("v0.8.9")
        with patch.object(mod, "urlopen") as call:
            call.return_value.__enter__.return_value.status = 200
            self.assertTrue(mod.release_exists("v0.8.9"))



class SigningTests(unittest.TestCase):
    def test_signer_pin(self):
        spec = importlib.util.spec_from_file_location("verify_android_signer", ROOT / "scripts/verify_android_signer.py")
        signer = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(signer)
        expected = "ab" * 32
        report = "Signer #1 certificate SHA-256 digest: " + expected + "\n"
        self.assertEqual(signer.verify(report, ":".join(["AB"] * 32)), expected)
        for wrong in ("", "cd" * 32, "abc"):
            with self.assertRaises(ValueError):
                signer.verify(report, wrong)
        with self.assertRaises(ValueError):
            signer.verify(report + report.replace("#1", "#2"), expected)
        with self.assertRaises(ValueError):
            signer.verify("No certificate", expected)

    def test_stable_release_never_publishes_debug_apk(self):
        workflow = (ROOT / ".github/workflows/build.yml").read_text()
        publish = workflow.split("      - name: Prepare release files", 1)[1]
        self.assertNotIn("Mooncell-Android-arm64-debug", publish)
        self.assertIn("signing-sha256.txt", publish)
        self.assertIn("exit 1", publish)
        self.assertIn("apksigner\" verify --print-certs", workflow)
        self.assertIn("vars.ANDROID_SIGNING_CERT_SHA256", workflow)


if __name__ == "__main__":
    unittest.main()
