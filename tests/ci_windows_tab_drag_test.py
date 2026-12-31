from pathlib import Path
import unittest

ROOT=Path(__file__).resolve().parents[1]
BROWSER=(ROOT/'windows/NativeBrowser/BrowserWindow.cs').read_text()
DRAG=(ROOT/'windows/NativeBrowser/TabDrag.cs').read_text()

class WindowsTabDragContract(unittest.TestCase):
    def test_overview_owns_scroll(self):
        overview=BROWSER.split('private async Task TabOverview(){',1)[1].split('private async Task AddTab(bool',1)[0]
        self.assertIn('VerticalScrollMode=ScrollMode.Enabled',overview)
        self.assertIn('grid.AddHandler(UIElement.PointerWheelChangedEvent',overview)
        self.assertIn('viewport.ScrollableHeight',overview)
        self.assertIn('host.VerticalScrollMode=ScrollMode.Disabled',overview)
        self.assertIn('Grid.SetRow(viewport,2)',overview)
        self.assertIn('root.SizeChanged-=fitOuter',overview)
    def test_both_views_use_one_order(self):
        self.assertIn('WireTabDrag(open,close,box,viewport',BROWSER)
        self.assertIn('WireTabDrag(open,close,card,viewport',BROWSER)
        self.assertIn('rows=WorkspaceTabs();',BROWSER)
        self.assertIn('if(!from.Private)Core.Call("reorder_tabs",("ids",order.ToArray()))',DRAG)
        self.assertIn('source.Private==target.Private',DRAG)
        self.assertIn('source.Pinned==target.Pinned',DRAG)
        self.assertNotIn('SwitchProfile(',DRAG)
        self.assertNotIn('Dispose(',DRAG)
    def test_drag_lifecycle(self):
        self.assertIn('handle.ReleasePointerCapture',DRAG)
        self.assertIn('card.CapturePointer',DRAG)
        self.assertIn('PointerCanceled',DRAG)
        self.assertIn('PointerCaptureLost',DRAG)
        self.assertIn('timer.Stop()',DRAG)
        self.assertIn('viewport.ScrollableWidth',DRAG)
        self.assertIn('viewport.ScrollableHeight',DRAG)
