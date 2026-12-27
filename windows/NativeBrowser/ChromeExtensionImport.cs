using System.Text.Json;
using System.Text.RegularExpressions;
namespace NativeBrowser;

// Import a user's own locally installed Chrome extension as an unpacked extension.
// No Chrome credentials, cookies, signing keys or Chrome profile data are copied.
internal static class ChromeExtensionImport
{
    internal sealed record Candidate(string Profile,string Id,string Name,string Version,string Folder);
    private static bool Regular(string path)=>!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);
    internal static JsonDocument ReadManifest(string folder){
        var file=Path.Combine(folder,"manifest.json");
        if(!Regular(folder)||!File.Exists(file)||!Regular(file)||new FileInfo(file).Length>1024*1024)
            throw new InvalidOperationException("Missing or invalid extension manifest.");
        return JsonDocument.Parse(File.ReadAllText(file));
    }
    internal static IReadOnlyList<Candidate> Discover(string chromeRoot){
        var result=new List<Candidate>();
        if(!Directory.Exists(chromeRoot)||!Regular(chromeRoot))return result;
        foreach(var profile in Directory.EnumerateDirectories(chromeRoot).Take(100)){
            var label=Path.GetFileName(profile);
            if(label!="Default"&&!Regex.IsMatch(label,@"^Profile [0-9]+$"))continue;
            try{
                var root=Path.Combine(profile,"Extensions");
                if(!Regular(profile)||!Directory.Exists(root)||!Regular(root))continue;
                foreach(var extension in Directory.EnumerateDirectories(root).Take(500)){
                    var id=Path.GetFileName(extension);
                    if(!Regex.IsMatch(id,@"^[a-p]{32}$")||!Regular(extension))continue;
                    foreach(var folder in Directory.EnumerateDirectories(extension).OrderByDescending(VersionKey).Take(20)){
                        try{
                            using var manifest=ReadManifest(folder);
                            var version=manifest.RootElement.GetProperty("version").GetString()??"";
                            var name=manifest.RootElement.GetProperty("name").GetString()??id;
                            if(name.StartsWith("__MSG_",StringComparison.OrdinalIgnoreCase))name=id;
                            result.Add(new(label,id,name,version,folder));break;
                        }catch{}
                    }
                }
            }catch{}
        }
        return result.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private static Version VersionKey(string path)=>Version.TryParse(Path.GetFileName(path).Split('_')[0],out var v)?v:new Version(0,0);
    internal static string Copy(string source,string managedRoot){
        using var manifest=ReadManifest(source);
        Directory.CreateDirectory(managedRoot);
        var target=Path.Combine(managedRoot,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(target);
        int count=0;long total=0;
        void CopyDirectory(string from,string to,int depth){
            if(depth>32||!Regular(from))throw new InvalidOperationException("Invalid extension directory.");
            foreach(var item in Directory.EnumerateFileSystemEntries(from)){
                var name=Path.GetFileName(item);
                if(depth==0&&name=="_metadata")continue; // Chrome-generated store metadata, not extension assets.
                if(++count>5000||!Regular(item))throw new InvalidOperationException("Extension contains too many entries or a symbolic link.");
                var destination=Path.Combine(to,name);
                if(Directory.Exists(item)){Directory.CreateDirectory(destination);CopyDirectory(item,destination,depth+1);}
                else{
                    var length=new FileInfo(item).Length;
                    if(length>100L*1024*1024-total)throw new InvalidOperationException("Extension exceeds 100 MiB.");
                    total+=length;
                    File.Copy(item,destination);
                }
            }
        }
        try{CopyDirectory(source,target,0);return target;}
        catch{try{Directory.Delete(target,true);}catch{}throw;}
    }
}
