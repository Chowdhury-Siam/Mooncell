"""Source-level contracts complement the real worker test in WindowsFilters."""
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
BROWSER=(ROOT/"windows/NativeBrowser/BrowserWindow.cs").read_text()
WORKER=(ROOT/"windows/NativeBrowser/BlockingWorker.cs").read_text()

class WindowsPerformanceContracts(unittest.TestCase):
    def test_async_filter_deferral(self):
        self.assertIn("await BlockingWorker.CheckAsync",BROWSER)
        self.assertIn("var deferral=args.GetDeferral()",BROWSER)
        self.assertIn("finally{deferral.Complete();}",BROWSER)
        self.assertIn("WaitAsync(TimeSpan.FromMilliseconds(60))",WORKER)
        self.assertNotIn(".Task.Wait(",WORKER)
        self.assertIn("latest.Filters.Blocks",BROWSER)
    def test_nonblocking_selection_preview(self):
        select=BROWSER.split("private async Task Select(Tab t",1)[1].split("private void Evict()",1)[0]
        self.assertIn("_=CapturePreview()",select)
        self.assertIn('Core.Call("select_tab"',select)
        self.assertNotIn("if(active!=t)await CapturePreview()",select)
        self.assertIn("if(!StillValid())return",BROWSER)
        self.assertIn("t.PreviewInFlight",BROWSER)
    def test_title_updates_not_full_strip(self):
        self.assertIn("QueuePageTabRefresh(owner,t)",BROWSER)
        self.assertIn("card.Model with{Url=changedTab.Url,Title=changedTab.Title}",BROWSER)
        self.assertIn('Save(t,owner,false)',BROWSER)
        self.assertIn("card.Model==t&&card.Selected==selected",BROWSER)
    def test_profile_policy_work_is_not_repeated(self):
        self.assertIn("await Task.Run(()=>BuildPolicy(owner,prefs))",BROWSER)
        self.assertIn("reuseFilters&&policies.TryGetValue",BROWSER)
        self.assertIn("if(Setting(key)==value)return",BROWSER)
        self.assertIn("if(tab.AppliedSettings.HasValue&&tab.AppliedSettings.Value.Equals(next))return",BROWSER)
        self.assertIn("if(filterText.Text==originalRules)return",BROWSER)

if __name__=="__main__":
    unittest.main()
