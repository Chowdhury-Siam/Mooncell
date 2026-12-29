using System.Collections.Concurrent;
using System.Text.Json;

namespace NativeBrowser;

// Keep expensive list compilation and request matching off the WinUI dispatcher.
// Only a single worker owns the Rust thread-local engine cache.
internal static class BlockingWorker
{
    private static readonly BlockingCollection<Action> queue=new(128);
    private static readonly Dictionary<long,string> sources=new();
    private static readonly LinkedList<long> recentlyUsed=new();
    static BlockingWorker(){
        var thread=new Thread(()=>{foreach(var work in queue.GetConsumingEnumerable())try{work();}catch{}}){IsBackground=true,Name="Mooncell filter engine"};
        thread.Start();
    }
    private static void Prepare(long p,string source){
        if(!sources.TryGetValue(p,out var old)||!string.Equals(old,source,StringComparison.Ordinal)){
            Core.Call("engine_configure",("profile",p),("rules",source));
            sources[p]=source;
        }
        recentlyUsed.Remove(p);recentlyUsed.AddLast(p);
        while(recentlyUsed.Count>4){long first=recentlyUsed.First!.Value;recentlyUsed.RemoveFirst();sources.Remove(first);Core.Call("engine_clear",("profile",first));}
    }
    internal static void Configure(long p,string source)=>queue.TryAdd(()=>Prepare(p,source));
    internal static void Clear(long p)=>queue.TryAdd(()=>{sources.Remove(p);recentlyUsed.Remove(p);Core.Call("engine_clear",("profile",p));});
    internal static async Task<bool?> CheckAsync(long p,string source,string url,string page,string kind,string method){
        var completion=new TaskCompletionSource<bool?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!queue.TryAdd(()=>{
            if(completion.Task.IsCompleted)return;
            try{Prepare(p,source);if(completion.Task.IsCompleted)return;var result=Core.Call("engine_check",("profile",p),("url",url),("source",page),("type",kind),("method",method));
                completion.TrySetResult(result.ValueKind is JsonValueKind.True or JsonValueKind.False?result.GetBoolean():null);
            }catch{completion.TrySetResult(null);}
        }))return null;
        // Avoid stalling navigation during the first filter compilation.
        try{return await completion.Task.WaitAsync(TimeSpan.FromMilliseconds(60)).ConfigureAwait(false);}
        catch(TimeoutException){completion.TrySetResult(null);return null;}
    }
    internal static async Task<JsonElement> Cosmetics(long p,string source,string url,JsonElement classes,JsonElement ids){
        var completion=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(!queue.TryAdd(()=>{if(completion.Task.IsCompleted)return;try{Prepare(p,source);if(completion.Task.IsCompleted)return;completion.TrySetResult(Core.Call("engine_cosmetic",("profile",p),("url",url),("classes",classes),("ids",ids)));}catch{completion.TrySetResult(default);}}))return default;
        try{return await completion.Task.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);}
        catch(TimeoutException){completion.TrySetResult(default);return default;}
    }
}
