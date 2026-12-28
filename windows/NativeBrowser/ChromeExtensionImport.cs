using System.Text.Json;
using System.IO.Compression;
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
                            if(name.StartsWith("__MSG_",StringComparison.OrdinalIgnoreCase)&&name.EndsWith("__")&&name.Length>8){
                                try{
                                    var locale=manifest.RootElement.GetProperty("default_locale").GetString()??"";
                                    if(Regex.IsMatch(locale,@"^[a-zA-Z0-9_-]{1,32}$")){
                                        var messages=Path.Combine(folder,"_locales",locale,"messages.json");
                                        if(File.Exists(messages)&&Regular(messages)&&new FileInfo(messages).Length<1024*1024){
                                            using var localized=JsonDocument.Parse(File.ReadAllText(messages));
                                            name=localized.RootElement.GetProperty(name[6..^2]).GetProperty("message").GetString()??id;
                                        }
                                    }
                                }catch{}
                            }
                            if(name.StartsWith("__MSG_",StringComparison.OrdinalIgnoreCase))name=id;
                            result.Add(new(label,id,name,version,folder));break;
                        }catch{}
                    }
                }
            }catch{}
        }
        return result.OrderBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    internal const string StoreHome="https://chromewebstore.google.com/";
    internal static string StoreUrl(string? input){
        if(string.IsNullOrWhiteSpace(input))return StoreHome;
        if(!Uri.TryCreate(input.Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||
            !uri.IsDefaultPort||!string.IsNullOrEmpty(uri.UserInfo)||uri.Host!="chromewebstore.google.com")
            throw new InvalidOperationException("Paste an HTTPS link from chromewebstore.google.com.");
        return uri.AbsoluteUri;
    }
    // Only unpacked ZIPs from trusted developers. Never execute files, follow links,
    // overwrite existing paths, or extract outside the generated staging directory.
    internal static string ExtractZip(string archive,string managedRoot){
        if(new FileInfo(archive).Length>100L*1024*1024)throw new InvalidOperationException("ZIP exceeds 100 MiB.");
        Directory.CreateDirectory(managedRoot);
        var stage=Path.Combine(managedRoot,"stage-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stage);
        try{
            using(var zip=ZipFile.OpenRead(archive)){
                if(zip.Entries.Count>5000)throw new InvalidOperationException("Too many ZIP entries.");
                long total=0;
                foreach(var entry in zip.Entries){
                    var name=entry.FullName.Replace('\\','/');
                    var directory=name.EndsWith('/');
                    var parts=name.TrimEnd('/').Split('/');
                    if(parts.Length>32||parts.Any(part=>part.Length==0||part=="."||part==".."||part.EndsWith('.')||part.EndsWith(' ')||
                        part.Any(ch=>ch<32||"<>:\"|?*".Contains(ch))||Regex.IsMatch(part,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase)))
                        throw new InvalidOperationException("Unsafe ZIP entry name.");
                    var unixType=(entry.ExternalAttributes>>16)&0xF000;
                    if((unixType!=0&&unixType!=0x8000&&unixType!=0x4000)|| (entry.ExternalAttributes&0x400)!=0)
                        throw new InvalidOperationException("Links and special files are not supported.");
                    var target=Path.GetFullPath(Path.Combine(stage,Path.Combine(parts)));
                    if(!target.StartsWith(Path.GetFullPath(stage)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("ZIP entry is outside the extension folder.");
                    if(directory){Directory.CreateDirectory(target);continue;}
                    if(entry.Length>100L*1024*1024-total)throw new InvalidOperationException("Unpacked extension exceeds 100 MiB.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var input=entry.Open();using var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    var buffer=new byte[32768];int read;
                    while((read=input.Read(buffer,0,buffer.Length))>0){
                        total+=read;if(total>100L*1024*1024)throw new InvalidOperationException("Unpacked extension exceeds 100 MiB.");
                        output.Write(buffer,0,read);
                    }
                }
            }
            var source=stage;
            if(!File.Exists(Path.Combine(source,"manifest.json"))){
                var dirs=Directory.GetDirectories(stage);
                if(dirs.Length!=1||Directory.GetFiles(stage).Length!=0)throw new InvalidOperationException("ZIP must contain one unpacked extension folder.");
                source=dirs[0];
            }
            return Copy(source,managedRoot);
        }finally{try{Directory.Delete(stage,true);}catch{}}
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
