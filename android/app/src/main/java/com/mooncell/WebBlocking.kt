package com.mooncell

import android.webkit.WebResourceRequest
import org.json.JSONObject
import org.json.JSONArray
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit

/** Immutable per-profile rules; the Rust matcher is owned by one bounded worker. */
internal object WebBlocking {
    private data class Rules(val blocks:Set<String>,val allows:Set<String>,val network:List<JSONObject>,val advanced:String?)
    private val rules=ConcurrentHashMap<Long,Rules>()
    private val worker=ThreadPoolExecutor(1,1,0,TimeUnit.MILLISECONDS,ArrayBlockingQueue(128))
    private var owner=0L
    private var compiled:Rules?=null
    private fun strings(a:JSONArray?)=if(a==null)emptySet()else (0 until a.length()).map{a.getString(it)}.toSet()
    fun configure(p:Long,enabled:Boolean,data:JSONObject,advanced:String?){
        if(!enabled){rules.remove(p);return}
        val a=data.optJSONArray("network")
        rules[p]=Rules(strings(data.optJSONArray("blocks")),strings(data.optJSONArray("allows")),if(a==null)emptyList()else (0 until a.length()).map{a.getJSONObject(it)},advanced)
    }
    private fun hostMatch(h:String,domain:String)=h==domain||h.endsWith("."+domain)
    private fun hostIn(host:String,domains:Set<String>):Boolean{
        var h=host
        while(h.isNotEmpty()){if(h in domains)return true;h=h.substringAfter('.',"")}
        return false
    }
    fun blocked(p:Long,source:String,request:WebResourceRequest):Boolean{
        val r=rules[p]?:return false
        val host=request.url.host?.lowercase()?:return false
        val path=request.url.encodedPath.orEmpty()+request.url.encodedQuery?.let{"?$it"}.orEmpty()
        val accept=request.requestHeaders.entries.firstOrNull{it.key.equals("Accept",true)}?.value.orEmpty()
        val type=when{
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
        if(r.advanced==null||!source.startsWith("http"))return fallback
        return runCatching{
            worker.submit<Boolean>{
                if(owner!=p||compiled!==r){NativeCore.call("engine_configure","profile" to p,"rules" to r.advanced);owner=p;compiled=r}
                (NativeCore.call("engine_check","profile" to p,"url" to request.url.toString(),"source" to source,"type" to type,"method" to request.method) as? Boolean)?:fallback
            }.get(250,TimeUnit.MILLISECONDS)
        }.getOrDefault(fallback)
    }
}
