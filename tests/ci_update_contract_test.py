"""Release artifact names and update installation wiring must stay in sync."""
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


class UpdaterContract(unittest.TestCase):
    def test_release_asset_names_and_version(self):
        workflow = (ROOT / ".github/workflows/build.yml").read_text()
        installer = (ROOT / "windows/installer/NativeBrowser.iss").read_text()
        android = (ROOT / "android/app/src/main/java/com/mooncell/AppUpdates.kt").read_text()
        windows = (ROOT / "windows/NativeBrowser/AppUpdates.cs").read_text()
        self.assertIn("Mooncell-Android-arm64-release.apk", workflow)
        self.assertIn("Mooncell-Android-arm64-release.apk", android)
        self.assertIn("OutputBaseFilename=Mooncell-{#AppVersion}-Windows-x64-Setup", installer)
        self.assertIn("Mooncell-{version}-Windows-x64-Setup.exe", windows)
        for source in (android, windows):
            self.assertIn("Chowdhury-Siam/Mooncell", source)
            self.assertIn("/releases/latest", source)
            self.assertIn("sha256:", source)
            self.assertIn("prerelease", source)

    def test_narrow_android_provider(self):
        manifest = ET.parse(ROOT / "android/app/src/main/AndroidManifest.xml")
        ns = "{http://schemas.android.com/apk/res/android}"
        self.assertIn("android.permission.REQUEST_INSTALL_PACKAGES",
                      {node.get(ns + "name") for node in manifest.findall("uses-permission")})
        providers = manifest.findall("./application/provider")
        updater = [p for p in providers if p.get(ns + "authorities") == "${applicationId}.updates"]
        self.assertEqual(len(updater), 1)
        self.assertEqual(updater[0].get(ns + "exported"), "false")
        self.assertEqual(updater[0].get(ns + "grantUriPermissions"), "true")
        paths = ET.parse(ROOT / "android/app/src/main/res/xml/update_paths.xml").getroot()
        self.assertEqual([(p.tag, p.get("path")) for p in paths], [("cache-path", "app-updates/")])
        source = (ROOT / "android/app/src/main/java/com/mooncell/AppUpdates.kt").read_text()
        self.assertIn("signers == signingCertificates(candidate)", source)
        self.assertIn("versionCode > installedCode", source)


if __name__ == "__main__":
    unittest.main()
