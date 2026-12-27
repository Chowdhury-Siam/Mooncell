using System.Net.Http;
using System.Text;
namespace NativeBrowser;
internal static class FilterSubscriptions
{
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(30)};
    internal static async Task<string> Download(string address){
        if(address.Length>2048||!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.Scheme!="https"||uri.UserInfo.Length!=0||uri.Fragment.Length!=0)
            throw new InvalidOperationException("Use a valid HTTPS filter-list URL.");
        using var request=new HttpRequestMessage(HttpMethod.Get,uri);
        using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead);
        if((int)response.StatusCode!=200)throw new InvalidOperationException("Filter server HTTP "+(int)response.StatusCode);
        const int limit=2*1024*1024;
        if(response.Content.Headers.ContentLength>limit)throw new InvalidOperationException("Filter list exceeds 2 MiB.");
        using var input=await response.Content.ReadAsStreamAsync();using var output=new MemoryStream();using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var buffer=new byte[16384];int n;
        while((n=await input.ReadAsync(buffer.AsMemory(),timeout.Token))>0){if(output.Length+n>limit)throw new InvalidOperationException("Filter list exceeds 2 MiB.");output.Write(buffer,0,n);}
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
