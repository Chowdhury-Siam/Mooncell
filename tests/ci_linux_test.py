import ast
import json
import unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
class LinuxContract(unittest.TestCase):
    def test_manifest(self):
        m=json.loads((ROOT/"linux/com.mooncell.Mooncell.json").read_text())
        self.assertEqual(m["app-id"],"com.mooncell.Mooncell")
        self.assertEqual(m["command"],"mooncell")
        self.assertNotIn("--filesystem=host",m["finish-args"])
        self.assertIn("--filesystem=xdg-download",m["finish-args"])
    def test_frontend_syntax_and_isolation(self):
        s=(ROOT/"linux/mooncell.py").read_text()
        ast.parse(s)
        for item in ("NetworkSession.new_ephemeral()","NetworkSession.new(str(data)",'if tab["id"]>0:', 'self.core.call("select_tab"', 'self.core.call("export_workspace"'):
            self.assertIn(item,s)
    def test_release_asset(self):
        w=(ROOT/".github/workflows/build.yml").read_text()
        self.assertIn("needs: [core, android, windows, linux]",w)
        self.assertIn("Mooncell-linux-x64.flatpak",w)
        self.assertIn("x86_64-unknown-linux-gnu",w)
        self.assertIn("--smoke-test",w)
    def test_organized_menu(self):
        a=(ROOT/"android/app/src/main/java/com/mooncell/MainActivity.kt").read_text().split("private fun BrowserMenu(",1)[1].split("private fun ProfileSettings(",1)[0]
        w=(ROOT/"windows/NativeBrowser/BrowserWindow.cs").read_text().split("private async Task Menu(bool pageTools)",1)[1].split("private async Task Records(",1)[0]
        for source in (a,w):
            self.assertIn("Page tools",source)
            self.assertNotIn('ChromeRow("Remote backup"',source)
            self.assertNotIn('DialogRow("sync","Remote backup"',source)
        dialog=(ROOT/"windows/NativeBrowser/BrowserWindow.cs").read_text().split("private ContentDialog Dialog(",1)[1].split("private StackPanel Panel()",1)[0]
        self.assertNotIn("dialog.MaxWidth=",dialog)
        self.assertNotIn("dialog.MaxHeight=",dialog)
if __name__=="__main__":unittest.main()
