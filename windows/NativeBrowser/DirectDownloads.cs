using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace NativeBrowser;

// Public HTTP(S) file downloads only. Browser-authenticated downloads continue to
// use the native WebView2 operation instead of exporting cookies or credentials.
internal static class DirectDownloads
{
    private static readonly SemaphoreSlim Slots=new(2);
    private static readonly SemaphoreSlim RangeSlots=new(4);
    private static readonly HttpClient Client=new(new SocketsHttpHandler{AllowAutoRedirect=false,UseCookies=false,AutomaticDecompression=DecompressionMethods.None}){Timeout=TimeSpan.FromSeconds(30)};
    private sealed class Job(long owner,long id,string target,string partial,Uri link)
    {
        public long Owner=owner,Id=id,Received,Total;
        public string Target=target,Partial=partial;
        public string Name="download.bin";
        public Uri Link=link;
        public string? Etag;
        public int Stop;
        public CancellationTokenSource Cancellation=new();
        public bool Resuming,CanResume;
        public int Connections=4;public long LimitKiB;
        public long Paced;public readonly System.Diagnostics.Stopwatch Watch=new();
    }
    private static readonly ConcurrentDictionary<long,Job> Jobs=new();
    internal static bool Active=>!Jobs.IsEmpty;
    internal static bool ActiveFor(long owner)=>Jobs.Values.Any(j=>j.Owner==owner);
    internal static bool Contains(long id)=>Jobs.ContainsKey(id);
    internal static void Stop(long id,bool cancel){
        if(Jobs.TryGetValue(id,out var job)){
            Interlocked.CompareExchange(ref job.Stop,cancel?2:1,0);
            if(cancel)Interlocked.Exchange(ref job.Stop,2);
            try{job.Cancellation.Cancel();}catch(ObjectDisposedException){}
        }
    }
    internal static void PauseAll(){foreach(var id in Jobs.Keys)Stop(id,false);}
    private static string Root(long owner)=>Path.Combine(Core.Data,"downloads","profile-"+owner);
    private static Uri Link(string input){
        if(input.Length>65536||!Uri.TryCreate(input.Trim(),UriKind.Absolute,out var uri)||(uri.Scheme!="https"&&uri.Scheme!="http")||!string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("Enter a public HTTP or HTTPS file link.");
        return uri;
    }
    internal static bool ValidLink(string input){try{Link(input);return true;}catch{return false;}}
    internal static string Host(string input){try{return Link(input).Host;}catch{return "Unknown host";}}
    internal static string SuggestedName(string input){try{return Name(Link(input));}catch{return "";}}
    private static string Name(Uri uri,string? custom=null){
        string name=string.IsNullOrWhiteSpace(custom)?Uri.UnescapeDataString(uri.Segments.LastOrDefault()??"download"):custom;
        return SafeName(name);
    }
    internal static string SafeName(string name)=>DownloadFolder.SafeName(name);
    private static void Update(Job j,string state)=>Core.Call("download_update",("profile",j.Owner),("id",j.Id),("status",state),("received",j.Received),("total",j.Total));
    private static void ClearResume(Job j)=>Core.Call("download_resume_clear",("profile",j.Owner),("id",j.Id));
    private static void DeletePartial(Job j){try{File.Delete(j.Partial);}catch{}}
    private static void Queue(Job j){
        if(!Jobs.TryAdd(j.Id,j))return;
        try{Update(j,"Queued");}
        catch{Jobs.TryRemove(j.Id,out _);j.Cancellation.Dispose();throw;}
        _=Task.Run(()=>Run(j));
    }
    private static (int Connections,long LimitKiB) Options(long owner){
        var settings=Core.Call("settings",("profile",owner));
        int count=int.TryParse(settings.GetProperty("download_connections").GetString(),out var n)?Math.Clamp(n,1,4):4;
        long cap=long.TryParse(settings.GetProperty("download_limit_kib").GetString(),out var c)?Math.Clamp(c,0,102400):0;
        return (cap>0?1:count,cap);
    }
    internal sealed record ProbeResult(string Url,long Size,string Mime,string Server,string Name);
    internal static async Task<ProbeResult> Probe(string input,CancellationToken token){
        var uri=Link(input);
        for(int hop=0;hop<=10;hop++){
            using var request=new HttpRequestMessage(HttpMethod.Head,uri);
            request.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
            using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                var location=response.Headers.Location??throw new IOException("Missing redirect.");
                var next=Link(new Uri(uri,location).AbsoluteUri);
                if(uri.Scheme=="https"&&next.Scheme!="https")throw new IOException("Unsafe download redirect.");
                uri=next;continue;
            }
            if(!response.IsSuccessStatusCode)throw new IOException("Size check returned HTTP "+(int)response.StatusCode);
            return new(uri.AbsoluteUri,Math.Max(0,response.Content.Headers.ContentLength??0),response.Content.Headers.ContentType?.ToString()??"",response.Headers.Server.ToString(),Name(uri));
        }
        throw new IOException("Too many redirects.");
    }
    internal static void Start(long owner,string input,string? customName=null,long sizeHint=0){
        var uri=Link(input);var name=Name(uri,customName);var root=Root(owner);Directory.CreateDirectory(root);var options=Options(owner);
        var path=Path.Combine(root,Guid.NewGuid().ToString("N")+"-"+name);
        var id=Core.Call("download_add",("profile",owner),("name",name),("path",path),("total",Math.Max(0,sizeHint)),("source",uri.AbsoluteUri),("connections",options.Connections),("limit_kib",options.LimitKiB)).GetInt64();
        Queue(new Job(owner,id,path,path+".part",uri){Name=name,Connections=options.Connections,LimitKiB=options.LimitKiB,Total=Math.Max(0,sizeHint)});
    }
    private static bool IsManaged(long owner,string path)=>Path.GetFullPath(path).StartsWith(Path.GetFullPath(Root(owner))+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
    internal static void Resume(long owner,long id){
        if(Contains(id))return;
        var info=Core.Call("download_resume_get",("profile",owner),("id",id));
        if(info.ValueKind!=JsonValueKind.Object)throw new InvalidOperationException("No resumable transfer.");
        var partial=info.GetProperty("partial").GetString()!;var target=info.GetProperty("path").GetString()!;
        if(!IsManaged(owner,partial)||!IsManaged(owner,target)||partial!=target+".part"||!File.Exists(partial))throw new InvalidOperationException("Partial file is missing.");
        var uri=Link(info.GetProperty("url").GetString()!);var etag=info.GetProperty("etag").GetString()!;
        var total=info.GetProperty("total").GetInt64();var offset=new FileInfo(partial).Length;
        if(uri.Scheme!="https"||!DownloadRanges.Strong(etag)||offset>total||total<=0)throw new InvalidOperationException("Download cannot be resumed safely.");
        var options=Options(owner);Core.Call("download_limits_set",("profile",owner),("id",id),("connections",options.Connections),("limit_kib",options.LimitKiB));
        Queue(new Job(owner,id,target,partial,uri){Name=info.GetProperty("name").GetString()??"download.bin",Total=total,Received=offset,Etag=etag,Resuming=true,CanResume=true,Connections=options.Connections,LimitKiB=options.LimitKiB});
    }
    internal static void Remove(long owner,long id){
        if(Contains(id))throw new InvalidOperationException("Cancel the transfer first.");
        var info=Core.Call("download_resume_get",("profile",owner),("id",id));
        if(info.ValueKind==JsonValueKind.Object){
            var path=info.GetProperty("partial").GetString()!;
            var target=info.GetProperty("path").GetString()!;
            if(IsManaged(owner,path)&&IsManaged(owner,target)&&path==target+".part")try{File.Delete(path);}catch{}
        }
        Core.Call("download_remove",("profile",owner),("id",id));
    }
    private static bool Identity(HttpResponseMessage response)=>response.Content.Headers.ContentEncoding.All(e=>e.Equals("identity",StringComparison.OrdinalIgnoreCase));
    private static async Task<HttpResponseMessage> Open(Job j,CancellationToken token){
        var uri=j.Link;
        for(int hop=0;hop<=10;hop++){
            using var request=new HttpRequestMessage(HttpMethod.Get,uri);
            request.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
            var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            if((int)response.StatusCode is 301 or 302 or 303 or 307 or 308){
                using(response){
                    var location=response.Headers.Location??throw new IOException("Missing redirect location.");
                    var next=Link(new Uri(uri,location).AbsoluteUri);
                    if(uri.Scheme=="https"&&next.Scheme!="https")throw new IOException("Unsafe download redirect.");
                    uri=next;
                }
                continue;
            }
            if(!response.IsSuccessStatusCode||response.StatusCode==HttpStatusCode.PartialContent||!Identity(response)){
                response.Dispose();throw new IOException("Unsupported HTTP response.");
            }
            j.Link=uri;return response;
        }
        throw new IOException("Too many download redirects.");
    }
    // Every range is checked against the exact entity validator and byte boundaries.
    // Commit ordered, bounded chunks to keep a resumable contiguous on-disk prefix.
    private static async Task<byte[]> Range(Job j,long start,long end,CancellationToken token){
        await RangeSlots.WaitAsync(token);
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(45));
            using var request=new HttpRequestMessage(HttpMethod.Get,j.Link);
            request.Headers.Range=new RangeHeaderValue(start,end);
            request.Headers.TryAddWithoutValidation("If-Range",j.Etag);
            request.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
            using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,timeout.Token);
            var range=response.Content.Headers.ContentRange;
            if(response.StatusCode!=HttpStatusCode.PartialContent||response.Headers.ETag?.ToString()!=j.Etag||
                range?.Unit!="bytes"||range.From!=start||range.To!=end||range.Length!=j.Total||!Identity(response))
                throw new IOException("Server did not return a validated range.");
            var bytes=new byte[checked((int)(end-start+1))];
            await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);
            await stream.ReadExactlyAsync(bytes.AsMemory(),timeout.Token);
            var extra=new byte[1];if(await stream.ReadAsync(extra.AsMemory(),timeout.Token)!=0)throw new IOException("Oversized range response.");
            return bytes;
        }finally{RangeSlots.Release();}
    }
    private static async Task Pace(Job j,int bytes,CancellationToken token){
        if(j.LimitKiB<=0)return;
        j.Paced+=bytes;
        double remaining=j.Paced*1000d/(j.LimitKiB*1024)-j.Watch.Elapsed.TotalMilliseconds;
        if(remaining>0)await Task.Delay(TimeSpan.FromMilliseconds(remaining),token);
    }
    private static async Task Ranges(Job j,Stream output,CancellationToken token){
        using var pipeline=CancellationTokenSource.CreateLinkedTokenSource(token);
        var pending=new Queue<Task<byte[]>>();long scheduled=j.Received;
        var watch=System.Diagnostics.Stopwatch.StartNew();
        void Schedule(){
            if(scheduled>=j.Total)return;
            var end=scheduled+Math.Min(DownloadRanges.Chunk,j.Total-scheduled)-1;
            pending.Enqueue(Range(j,scheduled,end,pipeline.Token));scheduled=end+1;
        }
        try{
            for(int i=0;i<j.Connections;i++)Schedule();
            while(pending.Count>0){
                token.ThrowIfCancellationRequested();
                var bytes=await pending.Peek();pending.Dequeue();
                token.ThrowIfCancellationRequested();
                await output.WriteAsync(bytes.AsMemory(),CancellationToken.None);
                j.Received+=bytes.Length;Schedule();
                if(watch.ElapsedMilliseconds>=750){Update(j,"In progress");watch.Restart();}
                await Pace(j,bytes.Length,token);
            }
        }finally{pipeline.Cancel();try{await Task.WhenAll(pending);}catch{}}
    }
    private static async Task ResumeStream(Job j,Stream output,CancellationToken token){
        for(int attempt=0;j.Received<j.Total;attempt++){
            token.ThrowIfCancellationRequested();
            try{
                using var request=new HttpRequestMessage(HttpMethod.Get,j.Link);
                request.Headers.Range=new RangeHeaderValue(j.Received,null);
                request.Headers.TryAddWithoutValidation("If-Range",j.Etag);
                request.Headers.TryAddWithoutValidation("Accept-Encoding","identity");
                using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
                var range=response.Content.Headers.ContentRange;
                if(response.StatusCode!=HttpStatusCode.PartialContent||response.Headers.ETag?.ToString()!=j.Etag||range?.Unit!="bytes"||range.From!=j.Received||range.To!=j.Total-1||range.Length!=j.Total||!Identity(response))
                    throw new InvalidDataException("Server cannot safely resume.");
                await Sequential(j,response,output,token);
                if(j.Received!=j.Total)throw new IOException("Incomplete download.");
            }catch(Exception e) when(attempt<2&&!token.IsCancellationRequested&&(e is IOException or HttpRequestException or OperationCanceledException)&&e is not InvalidDataException){
                await Task.Delay(500*(attempt+1),token);
            }
        }
    }
    private static async Task Sequential(Job j,HttpResponseMessage response,Stream output,CancellationToken token){
        await using var input=await response.Content.ReadAsStreamAsync(token);
        var buffer=new byte[j.LimitKiB>0?(int)Math.Clamp(j.LimitKiB*1024,1024,65536):64*1024];long last=j.Received;var watch=System.Diagnostics.Stopwatch.StartNew();
        while(true){
            using var readTimeout=CancellationTokenSource.CreateLinkedTokenSource(token);readTimeout.CancelAfter(TimeSpan.FromSeconds(30));
            int n=await input.ReadAsync(buffer.AsMemory(),readTimeout.Token);if(n==0)break;
            if(j.Total>0&&n>j.Total-j.Received)throw new IOException("Server sent more data than expected.");
            await output.WriteAsync(buffer.AsMemory(0,n),CancellationToken.None);j.Received+=n;await Pace(j,n,token);
            if(watch.ElapsedMilliseconds>=750){Update(j,"In progress");last=j.Received;watch.Restart();}
        }
    }
    private static async Task Run(Job j){
        bool acquired=false;var token=j.Cancellation.Token;
        try{
            await Slots.WaitAsync(token);acquired=true;j.Watch.Restart();
            Update(j,"In progress");
            if(j.Resuming){
                await using var output=new FileStream(j.Partial,FileMode.Append,FileAccess.Write,FileShare.None,65536,true);
                if(j.Connections>1&&j.Total-j.Received>=8L*1024*1024)
                    try{await Ranges(j,output,token);}catch when(!token.IsCancellationRequested){await ResumeStream(j,output,token);}
                else await ResumeStream(j,output,token);
            }else{
                using var response=await Open(j,token);
                j.Total=response.Content.Headers.ContentLength??0;
                Core.Call("download_details_set",("profile",j.Owner),("id",j.Id),("final_url",j.Link.AbsoluteUri),("mime",response.Content.Headers.ContentType?.ToString()??""),("server",response.Headers.Server.ToString()));
                j.Etag=response.Headers.ETag?.ToString();
                if(j.Link.Scheme=="https"&&j.Total>0&&DownloadRanges.Strong(j.Etag)&&response.Headers.AcceptRanges.Contains("bytes",StringComparer.OrdinalIgnoreCase)){
                    Core.Call("download_resume_set",("profile",j.Owner),("id",j.Id),("url",j.Link.AbsoluteUri),("etag",j.Etag!),("partial",j.Partial));
                    j.CanResume=true;
                }
                Update(j,"In progress");
                await using var output=new FileStream(j.Partial,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
                bool accelerated=false;
                if(j.CanResume&&j.Connections>1&&j.Total>=8L*1024*1024){
                    try{await Ranges(j,output,token);accelerated=true;}
                    catch when(!token.IsCancellationRequested){
                        if(j.Received==0){output.SetLength(0);output.Position=0;}
                        else{response.Dispose();await ResumeStream(j,output,token);accelerated=true;}
                    }
                }
                if(!accelerated){
                    try{await Sequential(j,response,output,token);}
                    catch(Exception e) when(j.CanResume&&!token.IsCancellationRequested&&(e is IOException or HttpRequestException or OperationCanceledException)){response.Dispose();await ResumeStream(j,output,token);}
                    if(j.CanResume&&j.Received<j.Total){response.Dispose();await ResumeStream(j,output,token);}
                }
            }
            token.ThrowIfCancellationRequested();
            if(j.Total>0&&j.Received!=j.Total)throw new IOException("Incomplete download.");
            string published;
            try{published=DownloadFolder.Publish(j.Partial,j.Name);}
            catch(IOException){File.Move(j.Partial,j.Target,false);published=j.Target;}
            catch(UnauthorizedAccessException){File.Move(j.Partial,j.Target,false);published=j.Target;}
            Core.Call("download_metadata",("profile",j.Owner),("id",j.Id),("name",Path.GetFileName(published)),("path",published));
            if(j.Total==0)j.Total=j.Received;ClearResume(j);Update(j,"Completed");
        }catch{
            try{
                if(j.Stop==2){DeletePartial(j);ClearResume(j);Update(j,"Cancelled");}
                else if(j.CanResume&&File.Exists(j.Partial)){j.Received=new FileInfo(j.Partial).Length;Update(j,"Paused");}
                else{DeletePartial(j);ClearResume(j);Update(j,j.Stop==1?"Interrupted":"Failed");}
            }catch{}
        }finally{if(acquired)Slots.Release();Jobs.TryRemove(j.Id,out _);j.Cancellation.Dispose();}
    }
}
