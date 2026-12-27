package com.mooncell

import android.content.Context
import android.net.Uri
import java.util.Locale

/** Remember only explicit audible autoplay decisions. Never persist private choices. */
internal object AutoplayChoices {
    private fun preferences(c:Context,p:Long)=c.getSharedPreferences("autoplay-profile-$p",Context.MODE_PRIVATE)
    private fun origin(url:String):String?=runCatching{
        val uri=Uri.parse(url); val scheme=uri.scheme?.lowercase(Locale.ROOT)
        val host=uri.host?.lowercase(Locale.ROOT)
        if(scheme !in listOf("http","https")||host.isNullOrBlank())return@runCatching null
        "$scheme://$host:"+if(uri.port>=0)uri.port else if(scheme=="https")443 else 80
    }.getOrNull()
    fun get(c:Context,p:Long,url:String):Boolean? {
        val key=origin(url)?:return null;val prefs=preferences(c,p)
        return if(prefs.contains(key))prefs.getBoolean(key,false)else null
    }
    fun put(c:Context,p:Long,url:String,allow:Boolean){origin(url)?.let{preferences(c,p).edit().putBoolean(it,allow).apply()}}
    fun exportPortable(c:Context,p:Long)=org.json.JSONArray().apply{
        preferences(c,p).all.forEach{(key,value)->if(value is Boolean&&origin(key)!=null)put(org.json.JSONArray().put(key).put(value))}
    }
    fun restorePortable(c:Context,p:Long,records:org.json.JSONArray){
        val edit=preferences(c,p).edit()
        for(i in 0 until records.length()){val r=records.getJSONArray(i);val key=r.getString(0);require(origin(key)==key){"Invalid site preference"};edit.putBoolean(key,r.getBoolean(1))}
        check(edit.commit()){"Cannot restore site preferences"}
    }
    fun clear(c:Context,p:Long){preferences(c,p).edit().clear().apply()}
}
