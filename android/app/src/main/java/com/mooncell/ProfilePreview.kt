package com.mooncell

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.util.AtomicFile
import java.io.File
import java.io.ByteArrayOutputStream
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit

/** Local tab thumbnail with URL provenance: never show a previous site as the destination. */
internal object ProfilePreview {
    fun file(c:Context,p:Long,id:Long)=File(c.cacheDir,"tab-previews/$p/$id.jpg")
    private fun marker(c:Context,p:Long,id:Long)=File(c.cacheDir,"tab-previews/$p/$id.url")
    private val lock=Any()
    private val pending=HashMap<Pair<Long,Long>,Any>()
    private val worker=ThreadPoolExecutor(1,1,0L,TimeUnit.MILLISECONDS,ArrayBlockingQueue(2),
        {r->Thread(r,"Mooncell-thumbnail").apply{isDaemon=true}},ThreadPoolExecutor.AbortPolicy())
    /** Owns and recycles bitmap even when a bounded queue is full. */
    fun schedule(c:Context,p:Long,id:Long,url:String,bitmap:Bitmap,complete:()->Unit){
        if(id<=0||!url.startsWith("http")){bitmap.recycle();return}
        val context=c.applicationContext;val key=p to id;val token=Any()
        synchronized(lock){pending[key]=token}
        try{worker.execute{
            try{
                val bytes=ByteArrayOutputStream().use{out->check(bitmap.compress(Bitmap.CompressFormat.JPEG,72,out));out.toByteArray()}
                val saved=synchronized(lock){
                    if(pending[key]!==token)false else{
                        val m=marker(context,p,id);m.delete();m.parentFile?.mkdirs()
                        val target=AtomicFile(file(context,p,id));val stream=target.startWrite()
                        try{stream.write(bytes);target.finishWrite(stream);m.writeText(url);true}
                        catch(e:Exception){target.failWrite(stream);false}
                    }
                }
                if(saved)complete()
            }catch(_:Exception){}finally{
                bitmap.recycle();synchronized(lock){if(pending[key]===token)pending.remove(key)}
            }
        }}catch(_:java.util.concurrent.RejectedExecutionException){
            bitmap.recycle();synchronized(lock){if(pending[key]===token)pending.remove(key)}
        }
    }
    fun read(c:Context,p:Long,id:Long,url:String):Bitmap?=synchronized(lock){runCatching{
        if(id<=0||!url.startsWith("http")||marker(c,p,id).readText()!=url)return@runCatching null
        BitmapFactory.decodeFile(file(c,p,id).absolutePath)
    }.getOrNull()}
    fun remove(c:Context,p:Long,id:Long){synchronized(lock){pending.remove(p to id);marker(c,p,id).delete();AtomicFile(file(c,p,id)).delete()}}
    fun removeProfile(c:Context,p:Long){synchronized(lock){pending.keys.removeAll{it.first==p};File(c.cacheDir,"tab-previews/$p").deleteRecursively()}}
}
