from pathlib import Path
import unittest

ROOT=Path(__file__).resolve().parents[1]
WINDOW=(ROOT/"windows/NativeBrowser/BrowserWindow.cs").read_text()
SIZING=(ROOT/"windows/NativeBrowser/TabStripSizing.cs").read_text()
EDITOR=(ROOT/"windows/NativeBrowser/CustomizationEditor.cs").read_text()

class AdaptiveTabsContract(unittest.TestCase):
    def test_adaptive_layout(self):
        self.assertIn("TabStripSizing.Width(viewport,stripCards.Count,preferred,tabStrip.Spacing)",WINDOW)
        self.assertIn("scroller.SizeChanged+=(_,_)=>QueueTabStripLayout(true)",WINDOW)
        self.assertIn("if(countChanged||selectionChanged||appearanceChanged)QueueTabStripLayout(true)",WINDOW)
        self.assertIn("Math.Clamp(Math.Floor(available/count),MinimumWidth,preferred)",SIZING)
        self.assertNotIn('((Grid)item.Card.Child).Width=Ui("tab_style")',WINDOW)
    def test_overflow(self):
        self.assertIn("HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden",WINDOW)
        self.assertIn("PointerWheelChangedEvent",WINDOW)
        self.assertIn("TabStripSizing.RevealOffset",WINDOW)
        self.assertIn("Grid.SetColumn(stripAdd,2)",WINDOW)
        self.assertNotIn("tabStrip.Children.Add(stripAdd)",WINDOW)
        self.assertIn("stripAdd.Visibility=UiOn",EDITOR)

if __name__=="__main__":
    unittest.main()
