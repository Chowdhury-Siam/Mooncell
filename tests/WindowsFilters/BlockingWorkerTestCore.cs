using System.Text.Json;
namespace NativeBrowser;

// Test-only replacement for the P/Invoke boundary; the real worker is linked.
internal static class Core
{
    internal static readonly ManualResetEventSlim Configured=new(false);
    internal static readonly ManualResetEventSlim MatcherEntered=new(false);
    internal static readonly ManualResetEventSlim ReleaseMatcher=new(false);
    private static int first=0;
    internal static JsonElement Call(string op,params (string Key,object Value)[] values)
    {
        if(op=="engine_configure")Configured.Set();
        if(op=="engine_check"){
            if(Interlocked.Increment(ref first)==1){
                MatcherEntered.Set();
                ReleaseMatcher.Wait(TimeSpan.FromSeconds(5));
            }
            var owner=(long)values.Single(v=>v.Key=="profile").Value;
            return JsonSerializer.SerializeToElement(owner==777);
        }
        return JsonSerializer.SerializeToElement(true);
    }
}
