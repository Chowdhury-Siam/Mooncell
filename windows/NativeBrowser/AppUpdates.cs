using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NativeBrowser;

internal static class AppUpdates
{
    private const string Repo = "Chowdhury-Siam/Mooncell";
    private const string Endpoint = "https://api.github.com/repos/" + Repo + "/releases/latest";
    private const string Manifest = "https://github.com/" + Repo + "/releases/latest/download/Mooncell-update.json";
    private static readonly SemaphoreSlim DownloadLock = new(1,1);
    private const long MaxInstaller = 1024L * 1024 * 1024;
    private static readonly Regex StableVersion = new(@"\A(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\z", RegexOptions.CultureInvariant);
    private static readonly Regex Digest = new(@"\Asha256:[a-fA-F0-9]{64}\z", RegexOptions.CultureInvariant);
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };

    internal sealed record Release(string Version, string Notes, string Url, long Size, string Sha256);
    internal static string CurrentVersion
    {
        get
        {
            var v = typeof(AppUpdates).Assembly.GetName().Version ?? throw new InvalidOperationException("Installed version unavailable");
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    internal static bool Newer(string candidate, string installed)
    {
        if (!StableVersion.IsMatch(candidate) || !StableVersion.IsMatch(installed))
            throw new InvalidDataException("Unsupported release version");
        return Version.Parse(candidate) > Version.Parse(installed);
    }

    internal static Release? Parse(JsonElement json, string installed)
    {
        if (json.GetProperty("draft").GetBoolean() || json.GetProperty("prerelease").GetBoolean())
            throw new InvalidDataException("No stable release available");
        var tag = json.GetProperty("tag_name").GetString() ?? "";
        if (!tag.StartsWith('v')) throw new InvalidDataException("Invalid release tag");
        var version = tag[1..];
        if (!Newer(version, installed)) return null;
        var name = $"Mooncell-{version}-Windows-x64-Setup.exe";
        var assets = json.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == name).ToArray();
        if (assets.Length != 1) throw new InvalidDataException("This release has no unique Windows x64 installer");
        var asset = assets[0];
        var url = asset.GetProperty("browser_download_url").GetString() ?? "";
        if (url != $"https://github.com/{Repo}/releases/download/{tag}/{name}")
            throw new InvalidDataException("Unexpected update download URL");
        var size = asset.GetProperty("size").GetInt64();
        if (size <= 0 || size > MaxInstaller) throw new InvalidDataException("Unexpected update size");
        var digest = asset.TryGetProperty("digest", out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() ?? "" : "";
        if (!Digest.IsMatch(digest) || asset.GetProperty("state").GetString() != "uploaded")
            throw new InvalidDataException("Release has no verified SHA-256 asset digest");
        var notes = json.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.String ? body.GetString() ?? "" : "";
        return new Release(version, notes[..Math.Min(12000, notes.Length)], url, size, digest[7..].ToLowerInvariant());
    }

    private static bool Trusted(Uri uri, bool metadata) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
        (metadata ? uri.Host == "api.github.com" : uri.Host is "github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com");

    private static async Task<HttpResponseMessage> Open(string url, bool metadata, CancellationToken token,long offset=0)
    {
        var uri = new Uri(url);
        for (int redirect = 0; redirect < 6; redirect++)
        {
            if (!Trusted(uri, metadata)) throw new InvalidDataException("Untrusted update server");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Mooncell-Updater");
            request.Headers.Accept.ParseAdd(metadata ? "application/vnd.github+json" : "application/octet-stream");
            request.Headers.AcceptEncoding.ParseAdd("identity");
            if(offset>0)request.Headers.Range=new System.Net.Http.Headers.RangeHeaderValue(offset,null);
            var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                using (response)
                {
                    var location = response.Headers.Location ?? throw new InvalidDataException("Missing update redirect");
                    uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                }
                continue;
            }
            if (response.StatusCode == HttpStatusCode.OK || (offset>0&&response.StatusCode==HttpStatusCode.PartialContent)) return response;
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new HttpRequestException(status is 403 or 429 ? "GitHub update check rate limited. Try again later." : $"Update server returned HTTP {status}");
        }
        throw new InvalidDataException("Too many update redirects");
    }

    private static async Task<Release?> Fetch(string url,bool metadata,CancellationToken token)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response=await Open(url,metadata,timeout.Token).ConfigureAwait(false);
        await using var input=await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var output=new MemoryStream();
        var buffer=new byte[16384];
        int count;
        while((count=await input.ReadAsync(buffer.AsMemory(),timeout.Token).ConfigureAwait(false))>0){
            if(output.Length+count>2*1024*1024)throw new InvalidDataException("Update metadata too large");
            output.Write(buffer,0,count);
        }
        output.Position=0;
        using var json=await JsonDocument.ParseAsync(output,cancellationToken:timeout.Token).ConfigureAwait(false);
        return Parse(json.RootElement,CurrentVersion);
    }

    internal static async Task<Release?> Check(CancellationToken token)
    {
        // Official static manifest avoids anonymous REST rate limits.
        // Older releases can still be checked with the GitHub API.
        try{return await Fetch(Manifest,false,token).ConfigureAwait(false);}
        catch(Exception) when(!token.IsCancellationRequested){}
        for(int attempt=0;;attempt++){
            try{return await Fetch(Endpoint,true,token).ConfigureAwait(false);}
            catch(Exception) when(attempt<1&&!token.IsCancellationRequested){await Task.Delay(800,token).ConfigureAwait(false);}
        }
    }

    internal static bool ValidRange(System.Net.Http.Headers.ContentRangeHeaderValue? range,long offset,long size)
        =>range is not null&&range.Unit=="bytes"&&range.From==offset&&range.To==size-1&&range.Length==size;

    private static long Length(string path)=>File.Exists(path)?new FileInfo(path).Length:0;
    private static async Task<bool> Verified(string path,Release release,CancellationToken token)
    {
        if(Length(path)!=release.Size)return false;
        await using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.Asynchronous|FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(input,token).ConfigureAwait(false)).Equals(release.Sha256,StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task<string> Download(Release release,IProgress<long> progress,CancellationToken token)
    {
        if(!Newer(release.Version,CurrentVersion))throw new InvalidDataException("This is not a newer version");
        await DownloadLock.WaitAsync(token).ConfigureAwait(false);
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(45));
            var ct=timeout.Token;
            var directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"MooncellUpdates");
            Directory.CreateDirectory(directory);
            using var fileLock=new FileStream(Path.Combine(directory,"transfer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var key=$"Mooncell-{release.Version}-{release.Sha256}";
            var partial=Path.Combine(directory,key+".part");
            var target=Path.Combine(directory,key+"-Setup.exe");
            if(File.Exists(target)){
                if(await Verified(target,release,ct).ConfigureAwait(false)){progress.Report(release.Size);return target;}
                File.Delete(target);
            }
            if(Length(partial)>release.Size)File.Delete(partial);
            Exception? failure=null;
            for(int attempt=0;attempt<4&&Length(partial)!=release.Size;attempt++){
                ct.ThrowIfCancellationRequested();
                try{
                    long offset=Length(partial);
                    progress.Report(offset);
                    using var connect=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    connect.CancelAfter(TimeSpan.FromSeconds(45));
                    HttpResponseMessage response;
                    try{response=await Open(release.Url,false,connect.Token,offset).ConfigureAwait(false);}
                    catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new IOException("Update connection timed out");}
                    connect.CancelAfter(System.Threading.Timeout.InfiniteTimeSpan);
                    using(response){
                        if(response.StatusCode==HttpStatusCode.PartialContent){
                            if(!ValidRange(response.Content.Headers.ContentRange,offset,release.Size)){
                                File.Delete(partial);throw new IOException("Invalid update resume range");
                            }
                        }else if(offset>0){File.Delete(partial);offset=0;progress.Report(0);}
                        if(response.Content.Headers.ContentLength is long length&&length!=release.Size-offset)
                            throw new IOException("Update size changed on server");
                        long total=offset,reported=offset;
                        await using(var input=await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                        await using(var output=new FileStream(partial,offset>0?FileMode.Append:FileMode.Create,FileAccess.Write,FileShare.None,65536,FileOptions.Asynchronous|FileOptions.SequentialScan)){
                            var buffer=new byte[65536];
                            while(true){
                                using var idle=CancellationTokenSource.CreateLinkedTokenSource(ct);
                                idle.CancelAfter(TimeSpan.FromSeconds(45));
                                int count;
                                try{count=await input.ReadAsync(buffer.AsMemory(),idle.Token).ConfigureAwait(false);}
                                catch(OperationCanceledException) when(!ct.IsCancellationRequested){throw new IOException("Update transfer stalled");}
                                if(count==0)break;
                                total+=count;
                                if(total>release.Size)throw new IOException("Update exceeds expected size");
                                await output.WriteAsync(buffer.AsMemory(0,count),ct).ConfigureAwait(false);
                                if(total-reported>=256*1024||total==release.Size){reported=total;progress.Report(total);}
                            }
                        }
                        if(total!=release.Size)throw new IOException("Download interrupted");
                    }
                    break;
                }catch(Exception error) when(error is IOException or HttpRequestException){
                    failure=error;
                    if(Length(partial)>release.Size)File.Delete(partial);
                    if(attempt<3)await Task.Delay(TimeSpan.FromSeconds(1<<attempt),ct).ConfigureAwait(false);
                }
            }
            if(Length(partial)!=release.Size)throw new IOException("Update incomplete. Tap Install update to resume.",failure);
            if(!await Verified(partial,release,ct).ConfigureAwait(false)){
                File.Delete(partial);throw new InvalidDataException("Update failed SHA-256 verification. Retry the download.");
            }
            ct.ThrowIfCancellationRequested();
            File.Move(partial,target);
            // Preserve Internet provenance and Windows security checks.
            try{File.WriteAllText(target+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");}
            catch(IOException){}catch(UnauthorizedAccessException){}catch(NotSupportedException){}catch(ArgumentException){}
            try{
                foreach(var file in Directory.EnumerateFiles(directory))
                    if(file!=target&&(Path.GetExtension(file) is ".exe" or ".part")&&File.GetLastWriteTimeUtc(file)<DateTime.UtcNow.AddDays(-7))
                        try{File.Delete(file);}catch(IOException){}catch(UnauthorizedAccessException){}
            }catch(IOException){}catch(UnauthorizedAccessException){}
            progress.Report(release.Size);
            return target;
        }finally{DownloadLock.Release();}
    }

    // Only use automatic in-place setup for the registered installed copy.
    // Portable/extracted copies retain normal interactive setup.
    internal static System.Diagnostics.ProcessStartInfo InstallerStart(string path)
    {
        var info=new System.Diagnostics.ProcessStartInfo(path){UseShellExecute=true};
        if(!OperatingSystem.IsWindows())return info;
        try{
            using var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{65E4C996-32FF-40D0-BC28-57C93A1B7083}_is1");
            var installed=key?.GetValue("InstallLocation") as string;
            if(!string.IsNullOrWhiteSpace(installed)&&Path.TrimEndingDirectorySeparator(Path.GetFullPath(installed)).Equals(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),StringComparison.OrdinalIgnoreCase)){
                info.ArgumentList.Add("/SILENT");info.ArgumentList.Add("/NORESTART");info.ArgumentList.Add("/CLOSEAPPLICATIONS");
                info.ArgumentList.Add("/MOONCELLUPDATE=1");
                info.ArgumentList.Add("/DIR="+Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory));
            }
        }catch(Exception error) when(error is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException){}
        return info;
    }
}
