package com.mooncell

import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.net.Uri
import org.json.JSONObject
import org.json.JSONArray
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit

/** Immutable per-profile rules; the Rust matcher is owned by one bounded worker. */
internal object WebBlocking {
    private data class Rules(val blocks:Set<String>,val allows:Set<String>,val network:List<JSONObject>,val advanced:String?,val exceptions:Set<String>,val cosmetics:List<JSONObject>)
    private val rules=ConcurrentHashMap<Long,Rules>()
    private val worker=ThreadPoolExecutor(1,1,0,TimeUnit.MILLISECONDS,ArrayBlockingQueue(128))
    private val compiled=LinkedHashMap<Long,Rules>(4,0.75f,true)
    private fun strings(a:JSONArray?)=if(a==null)emptySet()else (0 until a.length()).map{a.getString(it)}.toSet()
    fun configure(p:Long,enabled:Boolean,data:JSONObject,advanced:String?,exceptions:String){
        if(!enabled){remove(p);return}
        val a=data.optJSONArray("network")
        val c=data.optJSONArray("cosmetic")
        val next=Rules(strings(data.optJSONArray("blocks")),strings(data.optJSONArray("allows")),if(a==null)emptyList()else (0 until a.length()).map{a.getJSONObject(it)},advanced,exceptions.lines().filter{it.isNotBlank()}.toSet(),if(c==null)emptyList()else (0 until c.length()).map{c.getJSONObject(it)})
        rules[p]=next
        if(advanced!=null)runCatching{worker.execute{if(rules[p]===next)runCatching{prepare(p,next)}}}
    }
    fun remove(p:Long){
        rules.remove(p);runCatching{worker.execute{if(!rules.containsKey(p)){compiled.remove(p);NativeCore.call("engine_clear","profile" to p)}}}
    }
    private fun hostMatch(h:String,domain:String)=h==domain||h.endsWith("."+domain)
    private fun hostIn(host:String,domains:Set<String>):Boolean{
        var h=host
        while(h.isNotEmpty()){if(h in domains)return true;h=h.substringAfter('.',"")}
        return false
    }
    private fun prepare(p:Long,r:Rules){
        if(compiled[p]?.advanced==r.advanced&&compiled.containsKey(p)){compiled[p]=r;return}
        NativeCore.call("engine_configure","profile" to p,"rules" to r.advanced.orEmpty())
        if(compiled.size>=4&&!compiled.containsKey(p)){val first=compiled.keys.first();compiled.remove(first);NativeCore.call("engine_clear","profile" to first)}
        compiled[p]=r
    }
    fun exempt(p:Long,url:String):Boolean=rules[p]?.let{hostIn(Uri.parse(url).host?.lowercase()?.trimEnd('.').orEmpty(),it.exceptions)}?:false
    fun blocked(p:Long,source:String,request:WebResourceRequest):Boolean{
        val r=rules[p]?:return false
        if(request.url.scheme !in listOf("http","https"))return false
        val page=if(request.isForMainFrame)request.url.toString() else source
        if(exempt(p,page))return false
        val host=request.url.host?.lowercase()?.trimEnd('.')?:return false
        val path=request.url.encodedPath.orEmpty()+request.url.encodedQuery?.let{"?$it"}.orEmpty()
        val accept=request.requestHeaders.entries.firstOrNull{it.key.equals("Accept",true)}?.value.orEmpty()
        val destination=request.requestHeaders.entries.firstOrNull{it.key.equals("Sec-Fetch-Dest",true)}?.value.orEmpty()
        val type=when{
            request.isForMainFrame->"document"
            destination=="iframe"||destination=="frame"->"subdocument"
            destination in setOf("script","image","font","media","object")->destination
            destination=="style"->"stylesheet"
            accept.startsWith("image/")->"image"
            path.substringBefore('?').endsWith(".js")->"script"
            accept.contains("text/css")||path.substringBefore('?').endsWith(".css")->"stylesheet"
            accept.startsWith("video/")||accept.startsWith("audio/")->"media"
            path.substringBefore('?').endsWith(".woff2")->"font"
            accept.contains("application/json")->"xmlhttprequest"
            else->"other"
        }
        fun match(n:JSONObject):Boolean{
            if(!hostMatch(host,n.getString("host")))return false
            val prefix=n.optString("path")
            if(!path.startsWith(prefix))return false
            if(n.optBoolean("end")&&path!=prefix)return false
            if(prefix.isNotEmpty()&&n.optBoolean("separator")&&path.length>prefix.length&&path[prefix.length].let{it.isLetterOrDigit()||it in "_-.%"})return false
            val include=strings(n.optJSONArray("include"));return (include.isEmpty()||type in include)&&type !in strings(n.optJSONArray("exclude"))
        }
        val fallback=!(hostIn(host,r.allows)||r.network.any{it.optBoolean("allow")&&match(it)})&&(hostIn(host,r.blocks)||r.network.any{!it.optBoolean("allow")&&match(it)})
        if(r.advanced==null||!page.startsWith("http"))return fallback
        return runCatching{
            val future=worker.submit<Boolean>{
                if(rules[p]!==r)return@submit fallback;prepare(p,r)
                (NativeCore.call("engine_check","profile" to p,"url" to request.url.toString(),"source" to page,"type" to type,"method" to request.method) as? Boolean)?:fallback
            }
            try{future.get(250,TimeUnit.MILLISECONDS)}catch(e:Exception){future.cancel(false);worker.remove(future as Runnable);throw e}
        }.getOrDefault(fallback)
    }

    fun cosmetic(p:Long,view:WebView,url:String,valid:()->Boolean){
        val r=rules[p]?:return
        if(!url.startsWith("http")||exempt(p,url))return
        val host=Uri.parse(url).host?.lowercase()?.trimEnd('.')?:return
        val collect="""(()=>{let c=new Set(),i=new Set(),n=0;for(const e of document.querySelectorAll('[id],[class]')){if(e.id&&i.size<2048)i.add(e.id);for(const v of e.classList){if(c.size>=2048)break;c.add(v)}if(++n>=4000)break}return {host:location.hostname,classes:[...c],ids:[...i]}})()"""
        view.evaluateJavascript(collect){raw->
            if(!valid()||rules[p]!==r)return@evaluateJavascript
            val data=runCatching{JSONObject(raw)}.getOrNull()?:return@evaluateJavascript
            if(data.optString("host").lowercase().trimEnd('.')!=host)return@evaluateJavascript
            runCatching{worker.execute{
                if(rules[p]!==r)return@execute
                val selectors=runCatching{
                    if(r.advanced!=null){prepare(p,r);NativeCore.call("engine_cosmetic","profile" to p,"url" to url,"classes" to data.getJSONArray("classes"),"ids" to data.getJSONArray("ids")) as JSONArray}
                    else{
                        val blocks=linkedSetOf<String>();val allows=linkedSetOf<String>()
                        for(rule in r.cosmetics){
                            val include=strings(rule.optJSONArray("include"));val exclude=strings(rule.optJSONArray("exclude"))
                            if((include.isEmpty()||hostIn(host,include))&&!hostIn(host,exclude)){
                                (if(rule.optBoolean("allow"))allows else blocks).add(rule.getString("selector"))
                            }
                        }
                        JSONArray((blocks-allows).take(2048))
                    }
                }.getOrNull()?:return@execute
                view.post{
                    if(valid()&&rules[p]===r){
                        val script="""(function(host,rules){if(location.hostname.toLowerCase().replace(/\.$/,'')!==host)return;try{const old=window.__mooncellSheet;if(old)document.adoptedStyleSheets=document.adoptedStyleSheets.filter(s=>s!==old);const sheet=new CSSStyleSheet();for(const s of rules){try{sheet.insertRule(s+' {display:none!important}',sheet.cssRules.length)}catch{}}document.adoptedStyleSheets=[...document.adoptedStyleSheets,sheet];window.__mooncellSheet=sheet}catch{}})("""+JSONObject.quote(host)+","+selectors.toString()+");"
                        view.evaluateJavascript(script,null)
                    }
                }
            }}
        }
    }
}
