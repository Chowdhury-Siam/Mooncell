import json
import pathlib
import unittest
import tomllib

ROOT = pathlib.Path(__file__).resolve().parents[1]
FIELDS = json.loads((ROOT / "core/src/customization_schema.json").read_text())
class CustomizationContract(unittest.TestCase):
    def test_schema(self):
        keys = [f["key"] for f in FIELDS]
        self.assertEqual(len(keys), len(set(keys)))
        self.assertGreaterEqual(len(keys), 50)
        for f in FIELDS:
            d = f["default"]
            self.assertIsInstance(d, str)
            if f["kind"] == "number":
                self.assertLessEqual(f["min"], int(d))
                self.assertLessEqual(int(d), f["max"])
            elif f["kind"] == "choice":
                self.assertIn(d, f["choices"])
            elif f["kind"] == "order" and d != "default":
                self.assertTrue(set(f["required"]) <= set(d.split(",")))
                self.assertTrue(set(d.split(",")) <= set(f["choices"]))
    def test_platform_and_backup_wiring(self):
        core = (ROOT / "core/src/lib.rs").read_text()
        backup = (ROOT / "core/src/workspace_backup.rs").read_text()
        for token in ("customization_get", "customization_save", "customization_inherit", "customization_presets", "shortcut_move"):
            self.assertIn(token, core)
        self.assertIn("customization::valid_preference(key,value)", core)
        self.assertIn("valid_setting(key,val)", backup)
        self.assertIn("customization_roundtrip", backup)
        for rel in ("android/app/src/main/java/com/mooncell/Customization.kt", "windows/NativeBrowser/CustomizationEditor.cs"):
            source = (ROOT / rel).read_text()
            self.assertIn("MooncellCustomization/1", source)
            self.assertIn("customization_save", source)
    def test_same_version(self):
        version = tomllib.loads((ROOT / "core/Cargo.toml").read_text())["package"]["version"]
        for rel in ("core/Cargo.lock", "android/app/build.gradle.kts", "windows/NativeBrowser/NativeBrowser.csproj", "windows/installer/NativeBrowser.iss"):
            self.assertIn(version, (ROOT / rel).read_text())
if __name__ == "__main__":
    unittest.main()
