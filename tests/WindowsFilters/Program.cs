using System.Text.Json;
using System.IO.Compression;
using NativeBrowser;
using var doc=JsonDocument.Parse("""
{
 "blocks":["ads.example"],"allows":["ok.ads.example"],
 "network":[
 {"host":"example.org","path":"/ads/","end":false,"separator":false,"include":["image"],"exclude":[],"allow":false},
 {"host":"example.org","path":"/ads/ok.png","end":true,"separator":false,"include":[],"exclude":[],"allow":true},
 {"host":"example.org","path":"/pixel","end":false,"separator":true,"include":[],"exclude":[],"allow":false}
 ],
 "cosmetic":[
 {"selector":".ad","include":[],"exclude":[],"allow":false},
 {"selector":".promo","include":["example.org"],"exclude":["shop.example.org"],"allow":false},
 {"selector":".ad","include":["news.example.org"],"exclude":[],"allow":true}
 ]
}
""");
var filter=new ContentFilters(doc.RootElement);
void Check(bool result,string label){if(!result)throw new Exception(label);Console.WriteLine("PASS "+label);}
bool Block(string uri,string type="Image")=>filter.Blocks(new Uri(uri),type);
Check(Block("https://sub.ads.example/"),"subdomain");
Check(!Block("https://ok.ads.example/"),"domain exception");
Check(!Block("https://ads.example.evil/"),"domain boundary");
Check(Block("https://example.org/ads/a.png"),"path");
Check(!Block("https://example.org/ads/a.png","Script"),"type");
Check(!Block("https://example.org/ads/ok.png"),"path exception");
Check(!Block("https://example.org/pixels"),"separator boundary");
Check(Block("https://example.org/pixel?q=x"),"separator match");
Check(filter.Select("shop.example.org").SequenceEqual(new[]{".ad"}),"cosmetic exclusion");
Check(filter.Select("news.example.org").SequenceEqual(new[]{".promo"}),"cosmetic exception");
Check(filter.Select("example.org").ToHashSet().SetEquals(new[]{".ad",".promo"}),"cosmetic scope");

var fixture=Path.Combine(Path.GetTempPath(),"mooncell-import-"+Guid.NewGuid().ToString("N"));
try{
    var root=Path.Combine(fixture,"Chrome");
    var folder=Path.Combine(root,"Default","Extensions",new string('a',32),"1.0_0");
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(folder,"manifest.json"),"""{"name":"Example extension","version":"1.0","manifest_version":3}""");
    Directory.CreateDirectory(Path.Combine(folder,"_metadata"));
    File.WriteAllText(Path.Combine(folder,"_metadata","verified_contents.json"),"metadata");
    Directory.CreateDirectory(Path.Combine(folder,"_locales"));
    File.WriteAllText(Path.Combine(folder,"main.js"),"// fixture");
    var candidates=ChromeExtensionImport.Discover(root);
    Check(candidates.Count==1&&candidates[0].Name=="Example extension","Chrome local extension discovery");
    var copy=ChromeExtensionImport.Copy(candidates[0].Folder,Path.Combine(fixture,"managed"));
    Check(File.Exists(Path.Combine(copy,"main.js"))&&Directory.Exists(Path.Combine(copy,"_locales"))&&!Directory.Exists(Path.Combine(copy,"_metadata")),"unpacked managed copy");
    Check(File.Exists(Path.Combine(folder,"_metadata","verified_contents.json")),"Chrome original unchanged");
    Check(ChromeExtensionImport.StoreUrl(null)==ChromeExtensionImport.StoreHome,"store home");
    Check(ChromeExtensionImport.StoreUrl("https://chromewebstore.google.com/detail/example").EndsWith("/detail/example"),"store item handoff");
    void Reject(Action action,string label){bool rejected=false;try{action();}catch(InvalidOperationException){rejected=true;}catch(IOException){rejected=true;}Check(rejected,label);}
    Reject(()=>ChromeExtensionImport.StoreUrl("https://chromewebstore.google.com.evil.example/"),"reject fake store host");
    Reject(()=>ChromeExtensionImport.StoreUrl("https://user@chromewebstore.google.com/"),"reject store userinfo");
    Reject(()=>ChromeExtensionImport.StoreUrl("file:///test"),"reject non-HTTPS store URL");
    var zipPath=Path.Combine(fixture,"package.zip");
    void Zip(string archive,params (string Name,string Data)[] files){
        using var zip=ZipFile.Open(archive,ZipArchiveMode.Create);
        foreach(var file in files){using var writer=new StreamWriter(zip.CreateEntry(file.Name).Open());writer.Write(file.Data);}
    }
    var manifest=File.ReadAllText(Path.Combine(folder,"manifest.json"));
    Zip(zipPath,("extension/manifest.json",manifest),("extension/main.js","// fixture"));
    var fromZip=ChromeExtensionImport.ExtractZip(zipPath,Path.Combine(fixture,"managed"));
    Check(File.Exists(Path.Combine(fromZip,"main.js")),"ZIP wrapper directory install");
    var rootZip=Path.Combine(fixture,"root.zip");
    Zip(rootZip,("manifest.json",manifest));
    Check(File.Exists(Path.Combine(ChromeExtensionImport.ExtractZip(rootZip,Path.Combine(fixture,"managed")),"manifest.json")),"ZIP root manifest");
    var malicious=Path.Combine(fixture,"traversal.zip");
    Zip(malicious,("../escape.js","bad"),("manifest.json",manifest));
    Reject(()=>ChromeExtensionImport.ExtractZip(malicious,Path.Combine(fixture,"managed")),"ZIP traversal rejected");
    Check(!File.Exists(Path.Combine(fixture,"managed","escape.js")),"no escaped file");
    var duplicate=Path.Combine(fixture,"duplicate.zip");
    Zip(duplicate,("manifest.json",manifest),("manifest.json",manifest));
    Reject(()=>ChromeExtensionImport.ExtractZip(duplicate,Path.Combine(fixture,"managed")),"duplicate ZIP path rejected");
    var invalid=Path.Combine(fixture,"invalid.zip");
    Zip(invalid,("manifest.json",manifest),("C:/evil.js","bad"));
    Reject(()=>ChromeExtensionImport.ExtractZip(invalid,Path.Combine(fixture,"managed")),"absolute ZIP path rejected");
    var missing=Path.Combine(fixture,"missing.zip");
    Zip(missing,("main.js","// no manifest"));
    Reject(()=>ChromeExtensionImport.ExtractZip(missing,Path.Combine(fixture,"managed")),"missing manifest rejected");
    Check(!Directory.EnumerateDirectories(Path.Combine(fixture,"managed"),"stage-*").Any(),"staging cleaned on success and failure");

}finally{Directory.Delete(fixture,true);}

// Simulate restricted desktop WinRT subscriptions and getters without a GUI session.
var appearanceErrors=0;var optionalCleanup=0;
void AppearanceFailure(Exception error){
    Check(error.HResult==unchecked((int)0x80070490),"unavailable desktop setting HRESULT");
    appearanceErrors++;
}
void Unavailable()=>throw new System.Runtime.InteropServices.COMException("Unavailable",unchecked((int)0x80070490));
var accentSubscribed=OptionalAppearance.Try(()=>{},AppearanceFailure);
var contrastSubscribed=OptionalAppearance.Try(Unavailable,AppearanceFailure);
Check(accentSubscribed&&!contrastSubscribed,"independent appearance subscriptions");
if(accentSubscribed)Check(OptionalAppearance.Try(()=>optionalCleanup++,AppearanceFailure),"successful event cleanup");
if(contrastSubscribed)OptionalAppearance.Try(()=>optionalCleanup++,AppearanceFailure);
Check(optionalCleanup==1,"skip unregistered event cleanup");
var fallback=OptionalAppearance.Read<bool>(()=>{Unavailable();return false;},()=>true,AppearanceFailure);
Check(fallback,"contrast fallback is used after provider failure");
var primary=OptionalAppearance.Read(()=>42,()=>0,AppearanceFailure);
Check(primary==42&&appearanceErrors==2,"working provider preserved");
Check(!OptionalAppearance.Try(Unavailable,AppearanceFailure),"event unsubscribe failure does not escape");

// Range batches must always be contiguous, bounded and honor a recovered offset.
var downloadFixture=Path.Combine(Path.GetTempPath(),"mooncell-download-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(downloadFixture);
try{
    string original=Path.Combine(downloadFixture,"sample.txt");File.WriteAllText(original,"original");
    string stage=Path.Combine(downloadFixture,"staged.part");File.WriteAllText(stage,"new");
    var result=DownloadFolder.Publish(stage,"sample.txt",downloadFixture);
    Check(Path.GetFileName(result)=="sample (1).txt"&&File.ReadAllText(original)=="original"&&File.ReadAllText(result)=="new","public downloads avoid collisions");
    DownloadFolder.DeleteCompletedFile(result);
    Check(!File.Exists(result)&&File.ReadAllText(original)=="original","permanent delete removes only the selected file");
    DownloadFolder.DeleteCompletedFile(result);
    bool refusedDirectory=false;
    try{DownloadFolder.DeleteCompletedFile(downloadFixture);}catch(IOException){refusedDirectory=true;}
    Check(refusedDirectory&&Directory.Exists(downloadFixture),"permanent delete refuses directories");
    Check(DownloadFolder.SafeName("CON.txt")=="_CON.txt","reserved Windows filename");
}finally{Directory.Delete(downloadFixture,true);}
var planned=DownloadRanges.Batch(17,10L*1024*1024+31);
Check(planned.Count==4&&planned[0].Start==17&&planned.Zip(planned.Skip(1)).All(pair=>pair.First.End+1==pair.Second.Start),"bounded contiguous range batch");
long completed=planned[^1].End+1;
var tail=DownloadRanges.Batch(completed,10L*1024*1024+31);
Check(tail[0].Start==completed&&tail[^1].End==10L*1024*1024+30,"resume tail exact size");
Check(DownloadRanges.Batch(100,100).Count==0,"already complete");
Check(DownloadRanges.Batch(0,10L*1024*1024,2).Count==2,"configured two connections");
Check(DownloadRanges.Batch(0,10L*1024*1024,1).Count==1,"single connection cap");
Check(DownloadRanges.Batch(long.MaxValue-2,long.MaxValue).Single()==(long.MaxValue-2,long.MaxValue-1),"range overflow safe");
Check(DownloadRanges.Strong("\"v1\"")&&!DownloadRanges.Strong("W/\"v1\"")&&!DownloadRanges.Strong(null),"strong validator required");

// Profile drag geometry: switch at midpoint, maintain a stable ID sequence,
 // handle rapid moves and return to the original slot without corrupting IDs.
var profileOrder=new List<long>{1,2,3,4};
Check(ProfileDragOrder.Slot(40,82,4)==0&&ProfileDragOrder.Slot(41,82,4)==1,"profile midpoint threshold");
Check(ProfileDragOrder.Slot(-50,82,4)==0&&ProfileDragOrder.Slot(999,82,4)==3,"profile drag bounds");
Check(ProfileDragOrder.Move(profileOrder,1,3)&&profileOrder.SequenceEqual(new long[]{2,3,4,1}),"profile drag across multiple slots");
Check(ProfileDragOrder.Move(profileOrder,1,0)&&profileOrder.SequenceEqual(new long[]{1,2,3,4}),"profile drag back to origin");
Check(!ProfileDragOrder.Move(profileOrder,999,2)&&!ProfileDragOrder.Move(profileOrder,1,-1),"profile drag rejects invalid slots");

var updateDigest = "sha256:" + new string('a', 64);
string updateJson = JsonSerializer.Serialize(new {
    tag_name="v0.8.30", draft=false, prerelease=false, body="New release",
    assets=new[]{new { name="Mooncell-0.8.30-Windows-x64-Setup.exe",
        browser_download_url="https://github.com/Chowdhury-Siam/Mooncell/releases/download/v0.8.30/Mooncell-0.8.30-Windows-x64-Setup.exe",
        size=123456L, digest=updateDigest, state="uploaded" }}
});
AppUpdates.Release? ParseUpdate(string json, string version="0.8.25"){
    using var parsed=JsonDocument.Parse(json);
    return AppUpdates.Parse(parsed.RootElement,version);
}
bool RejectUpdate(string json){
    try{ParseUpdate(json);return false;}catch(InvalidDataException){return true;}
}
Check(AppUpdates.ValidRange(new System.Net.Http.Headers.ContentRangeHeaderValue(20,99,100),20,100),"valid resumed update range");
Check(!AppUpdates.ValidRange(new System.Net.Http.Headers.ContentRangeHeaderValue(21,99,100),20,100),"reject wrong resume offset");
Check(!AppUpdates.ValidRange(new System.Net.Http.Headers.ContentRangeHeaderValue(20,98,99),20,100),"reject wrong update size");
Check(!AppUpdates.ValidRange(null,20,100),"reject missing range");
Check(AppUpdates.Newer("0.10.0","0.9.99"),"numeric update version ordering");
Check(ParseUpdate(updateJson)?.Version=="0.8.30","official Windows stable installer selected");
Check(ParseUpdate(updateJson,"0.8.30")==null&&ParseUpdate(updateJson,"0.9.0")==null,"no equal-version update or downgrade");
Check(RejectUpdate(updateJson.Replace("github.com/Chowdhury-Siam","example.org/Chowdhury-Siam")),"reject external update URL");
Check(RejectUpdate(updateJson.Replace(updateDigest,"")),"reject undigested update");
Check(RejectUpdate(updateJson.Replace("\"prerelease\":false","\"prerelease\":true")),"reject prerelease");
Check(RejectUpdate(updateJson.Replace("Windows-x64-Setup.exe","Windows-x64.zip")),"reject portable ZIP as updater");


// Hold the matcher on a synthetic request to prove the caller is not blocked.
// The fixture never touches the actual browser database or native DLL.
BlockingWorker.Configure(777,"fixture");
Check(Core.Configured.Wait(TimeSpan.FromSeconds(5)),"filter worker ready");
var pendingFilter=BlockingWorker.CheckAsync(777,"fixture","https://blocked.example/a","https://site.example/","script","GET");
Check(!pendingFilter.IsCompleted,"filter request returns an asynchronous operation");
Check(Core.MatcherEntered.Wait(TimeSpan.FromSeconds(5)),"worker received request");
Check(await pendingFilter==null,"slow filter uses bounded fallback");
Core.ReleaseMatcher.Set();
await Task.Delay(100);
bool? decision=null;
for(int attempt=0;attempt<10&&!decision.HasValue;attempt++)
    decision=await BlockingWorker.CheckAsync(777,"fixture","https://blocked.example/a","https://site.example/","script","GET");
Check(decision==true,"filter worker recovers and preserves block result");
decision=null;
for(int attempt=0;attempt<10&&!decision.HasValue;attempt++)
    decision=await BlockingWorker.CheckAsync(778,"fixture","https://blocked.example/a","https://site.example/","script","GET");
Check(decision==false,"filter worker maintains separate profile identity");
BlockingWorker.Clear(777);BlockingWorker.Clear(778);


// Reorder using global IDs, including tabs hidden by a profile filter.
var workspaceOrder=new List<long>{10,20,30,40,50};
Check(ProfileDragOrder.Move(workspaceOrder,10,workspaceOrder.IndexOf(40))&&workspaceOrder.SequenceEqual(new long[]{20,30,40,10,50}),"filtered tab drag retains every hidden tab");
Check(ProfileDragOrder.Move(workspaceOrder,50,workspaceOrder.IndexOf(20))&&workspaceOrder.SequenceEqual(new long[]{50,20,30,40,10}),"cross-profile tab moves to first slot");
Check(!ProfileDragOrder.Move(workspaceOrder,50,workspaceOrder.IndexOf(50)),"drag to own slot has no write");

// Tab width follows the available viewport, never the full window width.
Check(TabStripSizing.Width(380,5,162,5)==72,"five tabs fit narrow desktop strip");
Check(TabStripSizing.Width(500,2,162,5)==162,"two tabs retain preferred size");
Check(TabStripSizing.Width(500,4,162,5)==121,"four tabs fit without scrolling");
Check(TabStripSizing.Width(500,5,162,5)==96,"five tabs shrink further");
Check(TabStripSizing.Width(500,30,162,5)==64,"overflow retains minimum clickable width");
Check(TabStripSizing.Width(500,3,118,5)==118,"compact preference preserved");
Check(TabStripSizing.RevealOffset(0,300,600,450,82)==232,"reveal offscreen selected tab");
Check(TabStripSizing.RevealOffset(160,300,600,0,82)==0,"reveal tab to the left");
Check(TabStripSizing.RevealOffset(0,300,600,90,82)==0,"visible tab stays in place");

Check(DesktopLayout.BodyWidth(640,720)==544,"narrow dialog uses available width");
Check(DesktopLayout.BodyWidth(1440,720)==720,"wide dialog remains bounded");
Check(DesktopLayout.BodyHeight(500,680)==324,"reserve space for title and footer");
Check(DesktopLayout.Columns(544,2,220,6)==2,"two-column menu in screenshot-size window");
Check(DesktopLayout.Columns(320,2,220,6)==1,"single-column menu in narrow window");
Check(DesktopLayout.Columns(320,4,160,10)==1,"prevent clipped tab cards");
Check(DesktopLayout.Columns(720,4,160,10)==4,"four preview columns when possible");
