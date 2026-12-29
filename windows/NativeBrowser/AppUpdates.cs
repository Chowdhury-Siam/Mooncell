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

    private static async Task<HttpResponseMessage> Open(string url, bool metadata, CancellationToken token)
    {
        var uri = new Uri(url);
        for (int redirect = 0; redirect < 6; redirect++)
        {
            if (!Trusted(uri, metadata)) throw new InvalidDataException("Untrusted update server");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("Mooncell-Updater");
            request.Headers.Accept.ParseAdd(metadata ? "application/vnd.github+json" : "application/octet-stream");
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
            if (response.StatusCode == HttpStatusCode.OK) return response;
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new HttpRequestException(status is 403 or 429 ? "GitHub update check rate limited. Try again later." : $"Update server returned HTTP {status}");
        }
        throw new InvalidDataException("Too many update redirects");
    }

    internal static async Task<Release?> Check(CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await Open(Endpoint, true, timeout.Token).ConfigureAwait(false);
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (output.Length + count > 2 * 1024 * 1024) throw new InvalidDataException("Update metadata too large");
            output.Write(buffer, 0, count);
        }
        output.Position = 0;
        using var json = await JsonDocument.ParseAsync(output, cancellationToken: timeout.Token).ConfigureAwait(false);
        return Parse(json.RootElement, CurrentVersion);
    }

    internal static async Task<string> Download(Release release, IProgress<long> progress, CancellationToken token)
    {
        if (!Newer(release.Version, CurrentVersion)) throw new InvalidDataException("This is not a newer version");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var directory = Path.Combine(Path.GetTempPath(), "MooncellUpdates");
        Directory.CreateDirectory(directory);
        // Unique staging files avoid collisions across independently opened windows.
        var partial = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
        var target = Path.Combine(directory, $"Mooncell-{release.Version}-{Guid.NewGuid():N}-Setup.exe");
        try
        {
            using var response = await Open(release.Url, false, timeout.Token).ConfigureAwait(false);
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0, reported = 0;
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[65536];
                int count;
                while ((count = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += count;
                    if (total > release.Size) throw new InvalidDataException("Update exceeds expected size");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), timeout.Token).ConfigureAwait(false);
                    if (total - reported >= 512 * 1024 || total == release.Size) { reported = total; progress.Report(total); }
                }
            }
            if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Update failed SHA-256 or size verification");
            timeout.Token.ThrowIfCancellationRequested();
            File.Move(partial, target);
            // Preserve Internet provenance on NTFS for Windows reputation/
            // security checks. This does not bypass the interactive installer.
            try { File.WriteAllText(target + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); }
            catch (IOException) { } catch (UnauthorizedAccessException) { } catch (NotSupportedException) { } catch (ArgumentException) { }
            // Refresh old updater files only, not application or profile data.
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                    if (file != target && (Path.GetExtension(file) is ".exe" or ".part") && File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
                        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            return target;
        }
        finally { try { File.Delete(partial); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
