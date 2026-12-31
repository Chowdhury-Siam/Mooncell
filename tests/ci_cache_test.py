"""Exercise change selection, native binary validation and benchmark comparison."""
import importlib.util
from pathlib import Path
import tempfile
import unittest
import struct
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
from ci_changes import select, changed_paths
from verify_native_binary import verify
from compare_ci import compare
from publish_cache import manifest


class ChangeSelection(unittest.TestCase):
    def test_platforms(self):
        self.assertEqual(select(["android/app/src/main/java/foo.kt"]), (True, False, False))
        self.assertEqual(select(["windows/NativeBrowser/BrowserWindow.cs"]), (False, True, False))
        self.assertEqual(select(["android/app/src/main/assets/blocker/element-picker.js"]), (True, True, False))
        self.assertEqual(select(["core/src/lib.rs"]), (True, True, True))
        self.assertEqual(select([".github/workflows/build.yml"]), (True, True, True))
        self.assertEqual(select(["linux/mooncell.py"]), (False, False, True))
        self.assertEqual(select(["windows/NativeBrowser/Assets/Mooncell.png"]), (False, True, True))
        self.assertEqual(select(["new-build-config"]), (True, True, True))
        self.assertEqual(select(["docs/TESTING.md", "README.md"]), (False, False, False))
        self.assertEqual(select(["README.md"], full=True), (True, True, True))
        self.assertEqual(select(None), (True, True, True))
    def test_missing_base(self):
        self.assertIsNone(changed_paths("push", {"before": "0"*40}, "tip"))


class NativeVerification(unittest.TestCase):
    def test_elf(self):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder) / "core.so"
            data = bytearray(5000)
            data[:6] = b"\x7fELF\x02\x01"
            struct.pack_into("<HH", data, 16, 3, 183)
            p.write_bytes(data)
            verify(p, "aarch64-linux-android")
            with self.assertRaises(AssertionError):
                verify(p, "x86_64-linux-android")
            p.write_bytes(data[:64])
            with self.assertRaises(AssertionError):
                verify(p, "aarch64-linux-android")
    def test_pe(self):
        with tempfile.TemporaryDirectory() as folder:
            p = Path(folder) / "core.dll"
            data = bytearray(5000)
            data[:2] = b"MZ"
            struct.pack_into("<I", data, 60, 128)
            data[128:132] = b"PE\0\0"
            struct.pack_into("<H", data, 132, 0x8664)
            struct.pack_into("<H", data, 150, 0x2000)
            p.write_bytes(data)
            verify(p, "x86_64-pc-windows-msvc")
            with self.assertRaises(AssertionError):
                verify(p, "aarch64-linux-android")


class PublishIntegrity(unittest.TestCase):
    # SDK-generated filenames need not have the exact capitalization used
    # by the PowerShell payload checks on Windows.
    payload = ("Mooncell.exe", "browser_core.dll", "HOSTFXR.DLL", "coreclr.dll",
               "Microsoft.UI.Xaml.dll", "mooncell.pri", "Resources.PRI",
               "vcruntime140.dll", "ASSETS/Mooncell.ico")

    def make_payload(self, root):
        for name in self.payload:
            path = root / name
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(b"unsigned")

    def test_manifest(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            with self.assertRaisesRegex(ValueError, "missing:"):
                manifest(root)
            self.make_payload(root)
            before = manifest(root)
            self.assertIn("mooncell.pri", before)
            self.assertIn("assets/mooncell.ico", before)
            (root / "Mooncell.exe").write_bytes(b"changed")
            self.assertNotEqual(before, manifest(root))

    def test_missing_or_empty_payload(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            self.make_payload(root)
            (root / "mooncell.pri").write_bytes(b"")
            with self.assertRaisesRegex(ValueError, "empty: mooncell.pri"):
                manifest(root)
            (root / "mooncell.pri").unlink()
            with self.assertRaisesRegex(ValueError, "missing: mooncell.pri"):
                manifest(root)

    def test_cache_manifest_write_verify_and_tamper(self):
        import json
        import subprocess
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder) / "publish"
            root.mkdir()
            self.make_payload(root)
            output = Path(folder) / "manifest.json"
            command = [sys.executable, str(ROOT / "scripts/publish_cache.py")]
            subprocess.run(command + ["write", str(root), str(output)], check=True)
            self.assertEqual(json.loads(output.read_text()), manifest(root))
            # Simulate an equivalent restored spelling.
            (root / "mooncell.pri").rename(root / "Mooncell.pri")
            subprocess.run(command + ["verify", str(root), str(output)], check=True)
            (root / "Mooncell.pri").write_bytes(b"modified")
            result = subprocess.run(command + ["verify", str(root), str(output)], capture_output=True)
            self.assertNotEqual(result.returncode, 0)


class Timing(unittest.TestCase):
    def run_data(self, seconds):
        jobs = []
        for name in ("core", "android", "windows"):
            jobs.append(dict(name=name, conclusion="success", startedAt="2026-01-01T00:00:00Z",
                             completedAt=f"2026-01-01T00:00:{seconds:02}Z", steps=[]))
        return dict(headSha="abc", conclusion="success", jobs=jobs)
    def test_comparison(self):
        cold, warm = self.run_data(50), self.run_data(20)
        self.assertEqual(list(compare(cold, warm))[0], ("core", 50, 20))
        warm["conclusion"] = ""
        self.assertEqual(len(list(compare(cold, warm, running_warm=True))), 3)
        warm["headSha"] = "other"
        with self.assertRaises(ValueError):
            list(compare(cold, warm))


if __name__ == "__main__":
    unittest.main()
