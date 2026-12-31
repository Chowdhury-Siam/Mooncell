from pathlib import Path
import unittest

ROOT=Path(__file__).resolve().parents[1]
BROWSER=(ROOT/"windows/NativeBrowser/BrowserWindow.cs").read_text()

class DesktopLayoutContract(unittest.TestCase):
    def test_dialog_fits_window(self):
        dialog=BROWSER.split("private ContentDialog Dialog(",1)[1].split("private async Task Profiles()",1)[0]
        self.assertIn("DesktopLayout.BodyWidth(root.ActualWidth,preferredWidth)",dialog)
        self.assertIn("DesktopLayout.BodyHeight(root.ActualHeight,preferredHeight)",dialog)
        self.assertIn("root.SizeChanged+=resize",dialog)
        self.assertIn("root.SizeChanged-=resize",dialog)
        self.assertNotIn("MaxHeight=500",dialog)
        self.assertNotIn("MinWidth=300",dialog)
    def test_tab_controls_not_part_of_scroll(self):
        overview=BROWSER.split("private async Task TabOverview()",1)[1].split("private async Task AddTab(bool",1)[0]
        self.assertIn("GridUnitType.Star",overview)
        self.assertIn("Grid.SetRow(viewport,2)",overview)
        self.assertIn('d.PrimaryButtonText="New tab"',overview)
        self.assertIn("DesktopLayout.Columns",overview)
        self.assertIn("viewport.SizeChanged",overview)
        self.assertNotIn("MaxHeight=430",overview)
    def test_menu_adapts(self):
        menu=BROWSER.split("private async Task Menu(bool pageTools)",1)[1].split("private async Task Records(",1)[0]
        self.assertIn("DesktopLayout.Columns(width,pageTools?1:2,200,6)",menu)
        self.assertIn("actionGrid.SizeChanged",menu)
        self.assertIn("UiOrder",menu)
        # WinUI Grid.SetRow and SetColumn require FrameworkElement, not UIElement.
        self.assertIn("var rows=new List<Button>();",menu)
        self.assertNotIn("new List<UIElement>()",menu)

if __name__=="__main__":
    unittest.main()
