using System.Text.Json;
namespace NativeBrowser;

/// <summary>Indexed network and cosmetic rules. Only selected CSS selectors are passed to a page.</summary>
internal sealed class ContentFilters
{
    private sealed record Network(string Path,bool End,bool Separator,string[] Include,string[] Exclude,bool Allow);
    private sealed record Cosmetic(string Selector,string[] Exclude,bool Allow);
    private readonly HashSet<string> blocks,allows;
    private readonly Dictionary<string,List<Network>> network=new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,List<Cosmetic>> cosmetic=new(StringComparer.OrdinalIgnoreCase);
    private static string[] Strings(JsonElement element,string key)=>element.GetProperty(key).EnumerateArray().Select(x=>x.GetString()!).ToArray();
    internal ContentFilters(JsonElement rules){
        blocks=Strings(rules,"blocks").ToHashSet(StringComparer.OrdinalIgnoreCase);
        allows=Strings(rules,"allows").ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(var row in rules.GetProperty("network").EnumerateArray()){
            var host=row.GetProperty("host").GetString()!;
            if(!network.TryGetValue(host,out var list))network[host]=list=[];
            list.Add(new(row.GetProperty("path").GetString()!,row.GetProperty("end").GetBoolean(),row.GetProperty("separator").GetBoolean(),Strings(row,"include"),Strings(row,"exclude"),row.GetProperty("allow").GetBoolean()));
        }
        foreach(var row in rules.GetProperty("cosmetic").EnumerateArray()){
            var include=Strings(row,"include");
            foreach(var host in include.Length==0?new[]{""}:include){
                if(!cosmetic.TryGetValue(host,out var list))cosmetic[host]=list=[];
                list.Add(new(row.GetProperty("selector").GetString()!,Strings(row,"exclude"),row.GetProperty("allow").GetBoolean()));
            }
        }
    }
    private static IEnumerable<string> Domains(string host){
        host=host.TrimEnd('.').ToLowerInvariant();
        while(host.Length>0){yield return host;var i=host.IndexOf('.');if(i<0)break;host=host[(i+1)..];}
    }
    private static bool Boundary(char ch)=>!(char.IsAsciiLetterOrDigit(ch)||ch is '_' or '-' or '.' or '%');
    internal bool Blocks(Uri uri,string context){
        if(uri.Scheme is not ("http" or "https"))return false;
        var domains=Domains(uri.IdnHost).ToArray();
        if(domains.Any(allows.Contains))return false;
        var result=domains.Any(blocks.Contains);
        var type=context.ToLowerInvariant() switch {"xmlhttprequest" or "fetch"=>"xmlhttprequest","beacon" or "ping"=>"ping","texttrack"=>"other",var t=>t};
        var path=uri.PathAndQuery;
        foreach(var host in domains){
            if(!network.TryGetValue(host,out var list))continue;
            foreach(var rule in list){
                if((rule.Include.Length>0&&!rule.Include.Contains(type))||rule.Exclude.Contains(type))continue;
                if(!path.StartsWith(rule.Path,StringComparison.Ordinal)||rule.End&&path!=rule.Path)continue;
                if(rule.Separator&&rule.Path.Length>0&&path.Length>rule.Path.Length&&!Boundary(path[rule.Path.Length]))continue;
                if(rule.Allow)return false;result=true;
            }
        }
        return result;
    }
    internal string[] Select(string host){
        var scopes=Domains(host).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var blocked=new HashSet<string>();var allowed=new HashSet<string>();
        foreach(var domain in scopes.Prepend("")){
            if(!cosmetic.TryGetValue(domain,out var list))continue;
            foreach(var rule in list){
                if(rule.Exclude.Any(scopes.Contains))continue;
                (rule.Allow?allowed:blocked).Add(rule.Selector);
            }
        }
        var output=new List<string>();int size=0;
        foreach(var selector in blocked){
            if(allowed.Contains(selector))continue;
            size+=selector.Length;if(size>256*1024)break;output.Add(selector);
        }
        return output.ToArray();
    }
    internal string Script(Uri uri,string[]? advanced=null){
        var selectors=advanced??(uri.Scheme is "https" or "http"?Select(uri.IdnHost):Array.Empty<string>());
        // No privileged APIs. Recheck the hostname in the renderer to avoid cross-navigation races.
        return "(function(host,rules){if(location.hostname.toLowerCase().replace(/\\.$/,'')!==host)return;try{const old=window.__nbCosmeticSheet;if(old)document.adoptedStyleSheets=document.adoptedStyleSheets.filter(s=>s!==old);if(!rules.length)return;const sheet=new CSSStyleSheet();for(const s of rules){try{sheet.insertRule(s+' {display:none!important}',sheet.cssRules.length)}catch{}}document.adoptedStyleSheets=[...document.adoptedStyleSheets,sheet];window.__nbCosmeticSheet=sheet}catch{}})("+JsonSerializer.Serialize(uri.IdnHost.TrimEnd('.').ToLowerInvariant())+","+JsonSerializer.Serialize(selectors)+");";
    }
}
