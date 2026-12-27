using System.Text.Json;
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
