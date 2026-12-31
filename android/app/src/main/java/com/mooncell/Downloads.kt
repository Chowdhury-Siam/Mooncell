package com.mooncell

import android.content.Intent
import android.net.Uri
import android.webkit.URLUtil
import androidx.core.content.FileProvider
import androidx.core.content.ContextCompat
import java.net.HttpURLConnection
import java.net.URL
import java.io.FileOutputStream
import java.util.concurrent.atomic.AtomicInteger
import org.json.JSONObject
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/** WebView downloads use the selected named profile’s cookie header, never the default cookie jar. */
object Downloads {
    private val worker=Executors.newFixedThreadPool(2)
    private val jobs=ConcurrentHashMap<Long,AtomicInteger>()
    private val running=ConcurrentHashMap.newKeySet<Long>()
    fun isRunning(id:Long)=running.contains(id)
    fun queuedCount()=jobs.size-running.size
    fun pauseProfile(ids:Collection<Long>){ids.forEach{pause(it)}}
    fun cancelProfile(ids:Collection<Long>){ids.forEach{cancel(it)}}
    private val privateId=AtomicLong(-1)
    private val privateRecords=ConcurrentHashMap<Long,JSONObject>()
    fun active()=jobs.isNotEmpty()
    fun count()=jobs.size
    fun cancel(id:Long){jobs[id]?.set(2)}
    fun pause(id:Long){if(running.contains(id))jobs[id]?.compareAndSet(0,1)}
    fun pauseAll(){jobs.values.forEach{it.compareAndSet(0,1)}}
    private fun service(activity:MainActivity){
        runCatching{ContextCompat.startForegroundService(activity,Intent(activity,DownloadService::class.java))}
            .onSuccess{activity.requestDownloadNotifications()}
            .onFailure{activity.toast("Background service unavailable; keep the browser open")}
    }
    private fun clearResume(profile:Long,id:Long){NativeCore.call("download_resume_clear","profile" to profile,"id" to id)}
    private val privateEpoch=AtomicLong(0)
    private val privateStartup=java.util.concurrent.atomic.AtomicBoolean(false)
    private fun privateRoot(activity:MainActivity)=File(activity.filesDir,"downloads/private-sessions")
    fun cleanupPrivateStartup(activity:MainActivity){if(privateStartup.compareAndSet(false,true))privateRoot(activity).deleteRecursively()}
    fun clearPrivate(activity:MainActivity){
        val epoch=synchronized(privateRecords){
            val old=privateEpoch.getAndIncrement()
            jobs.forEach{(id,flag)->if(id<0)flag.set(2)}
            privateRecords.clear()
            old
        }
        File(privateRoot(activity),epoch.toString()).deleteRecursively()
    }
    fun list(profile:Long, privateMode:Boolean):List<JSONObject> =
        if(privateMode) privateRecords.values.sortedBy{it.optLong("id")} else NativeCore.list("downloads","profile" to profile)
    fun safeName(name:String)=name.replace(Regex("[^\\p{L}\\p{N} ._()\\-]"),"_").trim('.',' ').take(128).ifBlank{"download"}
    fun fileName(url:String,disposition:String?,mime:String?)=safeName(URLUtil.guessFileName(url,disposition,mime))
    fun validLink(input:String):Boolean=runCatching{val url=URL(input);input.length<=65536&&url.protocol in listOf("http","https")&&url.userInfo==null&&url.host.isNotBlank()}.getOrDefault(false)
    fun host(input:String)=runCatching{URL(input).host}.getOrDefault("").ifBlank{"Unknown host"}
    data class Options(val connections:Int=4,val limitKiB:Long=0)
    private fun options(profile:Long):Options{
        val settings=NativeCore.call("settings","profile" to profile) as JSONObject
        return Options(settings.optString("download_connections","4").toIntOrNull()?.coerceIn(1,4)?:4,settings.optString("download_limit_kib","0").toLongOrNull()?.coerceIn(0,102400)?:0)
    }
    data class Probe(val url:String,val size:Long,val mime:String,val server:String,val name:String)
    // Only an explicit public-link preview uses HEAD. No cookies or body are fetched.
    fun probe(input:String):Probe{
        require(validLink(input)){"Enter a valid HTTP(S) file URL"}
        var url=URL(input)
        repeat(11){hop->
            val c=(url.openConnection() as HttpURLConnection).apply{requestMethod="HEAD";instanceFollowRedirects=false;connectTimeout=10000;readTimeout=10000;setRequestProperty("Accept-Encoding","identity")}
            try{
                val status=c.responseCode
                if(status in listOf(301,302,303,307,308)){
                    require(hop<10){"Too many redirects"}
                    val next=URL(url,c.getHeaderField("Location")?:error("Missing redirect"))
                    require(validLink(next.toString())&&!(url.protocol=="https"&&next.protocol!="https")){"Unsafe redirect"}
                    url=next
                }else{
                    require(status in 200..299){"Size check returned HTTP $status"}
                    return Probe(url.toString(),c.getHeaderField("Content-Length")?.toLongOrNull()?.coerceAtLeast(0)?:0,c.contentType.orEmpty(),c.getHeaderField("Server").orEmpty().take(300),fileName(url.toString(),c.getHeaderField("Content-Disposition"),c.contentType))
                }
            }finally{c.disconnect()}
        }
        error("Too many redirects")
    }
    private fun bufferSize(capKiB:Long)=if(capKiB>0)minOf(64L*1024,capKiB*1024).toInt().coerceAtLeast(1024) else 64*1024
    private class RateGate(private val capKiB:Long){
        private val start=android.os.SystemClock.elapsedRealtime();private var count=0L
        fun pace(bytes:Int,stopped:()->Boolean){
            if(capKiB<=0)return
            count+=bytes
            while(!stopped()){
                val remaining=(count.toDouble()*1000/(capKiB*1024)).toLong()-(android.os.SystemClock.elapsedRealtime()-start)
                if(remaining<=0)return
                Thread.sleep(minOf(remaining,100L))
            }
        }
    }

    // Follow ordinary HTTP redirects, obtaining cookies for each destination
    // from this profile only. Never forward the original Cookie header blindly.
    internal data class DownloadResponse(val connection:HttpURLConnection,val authenticated:Boolean)
    internal fun openDownload(url:String,agent:String?,cookies:(String)->String?,cancel:()->Boolean):DownloadResponse{
        var target=URL(url);var authenticated=false
        repeat(11){hop->
            check(!cancel()){"Download cancelled"}
            require(target.protocol in listOf("http","https")&&target.userInfo==null){"Unsupported download URL"}
            val c=(target.openConnection() as HttpURLConnection).apply{
                instanceFollowRedirects=false;connectTimeout=15000;readTimeout=30000
                setRequestProperty("Accept-Encoding","identity")
                agent?.takeIf{it.isNotBlank()}?.let{setRequestProperty("User-Agent",it)}
                cookies(target.toString())?.takeIf{it.isNotBlank()}?.let{setRequestProperty("Cookie",it);authenticated=true}
            }
            try{
                val status=c.responseCode
                if(status in listOf(301,302,303,307,308)){
                    require(hop<10){"Too many download redirects"}
                    val location=c.getHeaderField("Location")?:error("Missing redirect location")
                    val next=URL(target,location)
                    require(next.protocol in listOf("http","https")&&next.userInfo==null&&!(target.protocol=="https"&&next.protocol!="https")){"Unsafe download redirect"}
                    target=next;c.disconnect()
                }else{
                    require(status in 200..299&&status!=206){"Download returned HTTP $status"}
                    return DownloadResponse(c,authenticated)
                }
            }catch(e:Exception){c.disconnect();throw e}
        }
        error("Too many download redirects")
    }

    fun startUrl(activity:MainActivity,profile:Long,privateMode:Boolean,url:String,agent:String?,disposition:String?,mime:String?,cookies:(String)->String?,suggestedName:String?=null,totalHint:Long=0,finished:()->Unit){
        if(!privateMode&&!activity.ensureDownloadFolder{startUrl(activity,profile,privateMode,url,agent,disposition,mime,cookies,suggestedName,totalHint,finished)})return
        var partial:File?=null;var registered:Long?=null
        try{
            require(validLink(url)){"Enter a valid HTTP(S) file URL"}
            val opts=options(profile);val connections=if(privateMode||opts.limitKiB>0)1 else opts.connections
            val epoch=privateEpoch.get()
            val folder=(if(privateMode)File(privateRoot(activity),epoch.toString()) else File(activity.filesDir,"downloads/profile-$profile")).apply{mkdirs()}
            val file=File.createTempFile("download-", ".part", folder);partial=file
            var name=suggestedName?.let{safeName(it)}?:fileName(url,disposition,mime)
            var finalUrl="";var type=mime.orEmpty();var serverName=""
            var target=File(folder,"${file.nameWithoutExtension}-$name")
            val id=if(privateMode)privateId.getAndDecrement() else (NativeCore.call("download_add","profile" to profile,"name" to name,"path" to target.absolutePath,"total" to totalHint.coerceAtLeast(0),"source" to url,"mime" to type,"connections" to connections,"limit_kib" to opts.limitKiB) as Number).toLong()
            val flag=AtomicInteger(0);jobs[id]=flag;registered=id
            var expected=totalHint.coerceAtLeast(0)
            fun update(state:String,received:Long){
                if(privateMode){synchronized(privateRecords){if(epoch!=privateEpoch.get())return;privateRecords[id]=JSONObject().put("id",id).put("name",name).put("path",target.absolutePath).put("status",state).put("received",received).put("total",expected).put("source",url).put("final_url",finalUrl).put("mime",type).put("server",serverName).put("connections",connections).put("limit_kib",opts.limitKiB)}}
                else NativeCore.call("download_update","profile" to profile,"id" to id,"status" to state,"received" to received,"total" to expected)
            }
            update("Queued",0)
            service(activity)
            worker.execute{
                var connection:HttpURLConnection?=null;var received=0L;var canResume=false
                try{
                    if(flag.get()!=0){file.delete();update(if(flag.get()==2)"Cancelled" else "Interrupted",0);return@execute}
                    running.add(id);update("In progress",0)
                    val opened=openDownload(url,agent,cookies){flag.get()!=0}
                    val c=opened.connection;connection=c
                    name=suggestedName?.let{safeName(it)}?:fileName(c.url.toString(),c.getHeaderField("Content-Disposition")?:disposition,c.contentType?:mime)
                    finalUrl=c.url.toString();type=c.contentType?:type;serverName=c.getHeaderField("Server").orEmpty().take(300)
                    if(!privateMode)NativeCore.call("download_details_set","profile" to profile,"id" to id,"final_url" to finalUrl,"mime" to type,"server" to serverName)
                    target=File(folder,"${file.nameWithoutExtension}-$name")
                    expected=c.getHeaderField("Content-Length")?.toLongOrNull()?.coerceAtLeast(0)?:0L
                    if(!privateMode)NativeCore.call("download_metadata","profile" to profile,"id" to id,"name" to name,"path" to target.absolutePath)
                    val validator=c.getHeaderField("ETag")
                    val resumable=!privateMode&&!opened.authenticated&&c.responseCode==200&&expected>0&&c.url.protocol=="https"&&validator!=null&&validator.startsWith('"')&&validator.endsWith('"')&&c.getHeaderField("Accept-Ranges")?.equals("bytes",true)==true&&(c.contentEncoding==null||c.contentEncoding.equals("identity",true))
                    if(resumable){
                        canResume=runCatching{NativeCore.call("download_resume_set","profile" to profile,"id" to id,"url" to c.url.toString(),"etag" to validator!!,"partial" to file.absolutePath);true}.getOrDefault(false)
                    }
                    update("In progress",0)
                    var accelerated=false
                    var rangeUpdate=android.os.SystemClock.elapsedRealtime()
                    if(canResume&&connections>1&&RangeTransfer.eligible(expected)&&flag.get()==0){
                        try{
                            file.outputStream().use{output->
                                RangeTransfer.download(c.url,validator!!,expected,0,output,connections,{flag.get()!=0}){position->received=position;val now=android.os.SystemClock.elapsedRealtime();if(now-rangeUpdate>=750){update("In progress",received);rangeUpdate=now}}
                            }
                            accelerated=received==expected||flag.get()!=0
                        }catch(e:Exception){
                            // A rejected initial batch falls back to the original full response.
                            // Preserve any validated contiguous prefix for resume instead of appending unverified bytes.
                            received=file.length()
                            if(received>0){
                                c.disconnect();connection=null
                                if(flag.get()==0){received=resumeStream(c.url,validator!!,expected,file,received,opts.limitKiB,{flag.get()!=0}){received=it;update("In progress",it)}}
                                accelerated=true
                            }
                        }
                    }
                    if(!accelerated&&flag.get()==0)try{c.inputStream.use{input->file.outputStream().use{output->
                        val buffer=ByteArray(bufferSize(opts.limitKiB));var lastAt=android.os.SystemClock.elapsedRealtime();val gate=RateGate(opts.limitKiB)
                        while(flag.get()==0){
                            val n=input.read(buffer);if(n<0)break
                            if(expected>0&&n>expected-received)throw java.io.IOException("Server sent too much data")
                            output.write(buffer,0,n);received+=n;gate.pace(n){flag.get()!=0}
                            val now=android.os.SystemClock.elapsedRealtime()
                            if(now-lastAt>=750){update("In progress",received);lastAt=now}
                        }
                    }}
                    if(canResume&&flag.get()==0&&received<expected){c.disconnect();connection=null;received=resumeStream(c.url,validator!!,expected,file,received,opts.limitKiB,{flag.get()!=0}){received=it;update("In progress",it)}}
                    }catch(e:java.io.IOException){
                        if(!canResume||flag.get()!=0)throw e
                        c.disconnect();connection=null;received=resumeStream(c.url,validator!!,expected,file,file.length(),opts.limitKiB,{flag.get()!=0}){received=it;update("In progress",it)}
                    }
                    if(flag.get()==2){file.delete();if(!privateMode)clearResume(profile,id);update("Cancelled",received)}
                    else if(flag.get()==1||(expected>0&&received!=expected)){
                        if(!canResume)file.delete()
                        update(if(canResume)"Paused" else "Interrupted",received)
                    }else{
                        if(privateMode)check(file.renameTo(target)){"Cannot finalize downloaded file"}
                        else {
                            finalizeRegular(activity,profile,id,file,target,name,type){flag.get()!=0}
                        }
                        if(expected==0L)expected=received
                        update("Completed",received)
                    }
                }catch(e:Exception){
                    if(!canResume||flag.get()==2){file.delete();if(!privateMode)runCatching{clearResume(profile,id)}}
                    runCatching{update(if(flag.get()==2)"Cancelled" else if(canResume)"Paused" else "Failed",received)}
                    if(flag.get()==0)activity.runOnUiThread{activity.toast(e.message?:"Download failed")}
                }finally{
                    connection?.disconnect();if(privateMode&&epoch!=privateEpoch.get()){file.delete();target.delete();privateRecords.remove(id);folder.deleteRecursively()};running.remove(id);jobs.remove(id);activity.runOnUiThread{finished()}
                }
            }
        }catch(e:Exception){partial?.delete();registered?.let{id->jobs.remove(id);running.remove(id);if(!privateMode)runCatching{NativeCore.call("download_update","profile" to profile,"id" to id,"status" to "Failed","received" to 0L,"total" to 0L)}};activity.toast(e.message?:"Cannot start download")}
    }
    private fun finalizeRegular(activity:MainActivity,profile:Long,id:Long,file:File,target:File,name:String,type:String,stopped:()->Boolean){
        val published=try{DownloadDestination.publish(activity,file,name,type,stopped)}catch(e:Exception){
            if(stopped())throw e
            // A full disk or revoked storage permission must not destroy a completed transfer.
            check(file.renameTo(target)){"Cannot retain completed file"}
            NativeCore.call("download_metadata","profile" to profile,"id" to id,"name" to name,"path" to target.absolutePath)
            clearResume(profile,id)
            activity.runOnUiThread{activity.toast("Could not save to Downloads. File kept in Mooncell; use Save.")}
            return
        }
        NativeCore.call("download_metadata","profile" to profile,"id" to id,"name" to published.name,"path" to published.path)
        file.delete();clearResume(profile,id)
    }
    private fun resumeStream(url:URL,etag:String,total:Long,file:File,start:Long,cap:Long,stopped:()->Boolean,progress:(Long)->Unit):Long{
        var received=start
        val gate=RateGate(cap)
        repeat(3){attempt->
            if(received==total||stopped())return received
            val c=(url.openConnection() as HttpURLConnection).apply{
                instanceFollowRedirects=false;connectTimeout=15000;readTimeout=30000
                setRequestProperty("Range","bytes=$received-");setRequestProperty("If-Range",etag);setRequestProperty("Accept-Encoding","identity")
            }
            try{
                require(c.responseCode==206&&c.getHeaderField("ETag")==etag&&c.getHeaderField("Content-Range")=="bytes $received-${total-1}/$total"&&(c.contentEncoding==null||c.contentEncoding.equals("identity",true))){"Server cannot safely resume; restart from website"}
                c.inputStream.use{input->FileOutputStream(file,true).use{output->
                    val buffer=ByteArray(bufferSize(cap));var last=android.os.SystemClock.elapsedRealtime()
                    while(!stopped()&&received<total){
                        val n=input.read(buffer,0,minOf(buffer.size.toLong(),total-received).toInt());if(n<0)throw java.io.EOFException("Incomplete download")
                        output.write(buffer,0,n);received+=n;gate.pace(n,stopped)
                        val now=android.os.SystemClock.elapsedRealtime()
                        if(now-last>=750){progress(received);last=now}
                    }
                }}
                progress(received);return received
            }catch(e:java.io.IOException){progress(received);if(attempt==2||stopped())throw e;Thread.sleep(500L*(attempt+1))}
            finally{c.disconnect()}
        }
        return received
    }
    // Anonymous HTTPS range requests only. Never append without the original strong validator.
    fun resume(activity:MainActivity,profile:Long,id:Long,finished:()->Unit){
        if(!activity.ensureDownloadFolder{resume(activity,profile,id,finished)})return
        val info=NativeCore.call("download_resume_get","profile" to profile,"id" to id) as? JSONObject ?: error("No resumable transfer")
        val root=File(activity.filesDir,"downloads/profile-$profile").canonicalFile
        val partial=File(info.getString("partial")).canonicalFile
        val target=File(info.getString("path")).canonicalFile
        require(partial.path.startsWith(root.path+File.separator)&&target.path.startsWith(root.path+File.separator)&&partial.isFile)
        val total=info.getLong("total");val offset=partial.length();require(offset in 0..total)
        val etag=info.getString("etag");val url=URL(info.getString("url"));require(url.protocol=="https"&&url.userInfo==null)
        val opts=options(profile);val connections=if(opts.limitKiB>0)1 else opts.connections
        val flag=AtomicInteger(0);if(jobs.putIfAbsent(id,flag)!=null)return
        try{NativeCore.call("download_limits_set","profile" to profile,"id" to id,"connections" to connections,"limit_kib" to opts.limitKiB);NativeCore.call("download_update","profile" to profile,"id" to id,"status" to "Queued","received" to offset,"total" to total)}catch(e:Exception){jobs.remove(id);throw e}
        service(activity)
        worker.execute{
            var received=offset;var connection:HttpURLConnection?=null
            fun update(state:String){NativeCore.call("download_update","profile" to profile,"id" to id,"status" to state,"received" to received,"total" to total)}
            try{
                if(flag.get()!=0){if(flag.get()==2){partial.delete();clearResume(profile,id);update("Cancelled")}else update("Paused");return@execute}
                running.add(id);update("In progress")
                var parallel=false
                var rangeUpdate=android.os.SystemClock.elapsedRealtime()
                if(offset<total&&connections>1&&RangeTransfer.eligible(total-offset)&&flag.get()==0){
                    try{
                        FileOutputStream(partial,true).use{output->RangeTransfer.download(url,etag,total,offset,output,connections,{flag.get()!=0}){position->received=position;val now=android.os.SystemClock.elapsedRealtime();if(now-rangeUpdate>=750){update("In progress");rangeUpdate=now}}}
                        parallel=received==total||flag.get()!=0
                    }catch(e:Exception){received=partial.length();if(flag.get()!=0)parallel=true}
                }
                if(!parallel&&received<total&&flag.get()==0){
                    received=resumeStream(url,etag,total,partial,received,opts.limitKiB,{flag.get()!=0}){received=it;update("In progress")}

                }
                if(flag.get()==2){partial.delete();clearResume(profile,id);update("Cancelled")}
                else if(flag.get()==0&&received==total){
                    finalizeRegular(activity,profile,id,partial,target,info.optString("name",target.name.substringAfter('-')),info.optString("mime")){flag.get()!=0}
                    update("Completed")
                }
                else update("Paused")
            }catch(e:Exception){runCatching{if(flag.get()==2){partial.delete();clearResume(profile,id);update("Cancelled")}else update("Paused")};activity.runOnUiThread{activity.toast(e.message?:"Resume failed")}}
            finally{connection?.disconnect();running.remove(id);jobs.remove(id);activity.runOnUiThread{finished()}}
        }
    }
    fun remove(activity:MainActivity,profile:Long,id:Long){
        require(!jobs.containsKey(id))
        val info=NativeCore.call("download_resume_get","profile" to profile,"id" to id) as? JSONObject
        if(info!=null){val root=File(activity.filesDir,"downloads/profile-$profile").canonicalFile;val file=File(info.getString("partial")).canonicalFile;if(file.path.startsWith(root.path+File.separator))file.delete()}
        NativeCore.call("download_remove","profile" to profile,"id" to id)
    }
    fun deleteCompleted(activity:MainActivity,profile:Long,privateMode:Boolean,id:Long,path:String){
        require(!jobs.containsKey(id)){"Wait for the download to finish"}
        if(privateMode){
            val record=privateRecords[id]?:error("Download is no longer available")
            require(id<0&&record.optString("status")=="Completed"&&record.optString("path")==path){"Download location changed"}
            DownloadDestination.delete(activity,path,true)
            privateRecords.remove(id,record)
        }else{
            require(id>0)
            val confirmed=NativeCore.call("download_completed_path","profile" to profile,"id" to id,"path" to path) as String
            DownloadDestination.delete(activity,confirmed)
            check(NativeCore.call("download_remove_completed","profile" to profile,"id" to id,"path" to confirmed)==true){"File deleted; download record changed. Refresh the list."}
        }
    }
    fun completedFile(activity:android.content.Context,path:String):File{
        val file=File(path).canonicalFile
        val root=File(activity.filesDir,"downloads").canonicalFile
        @Suppress("DEPRECATION")
        val public=android.os.Environment.getExternalStoragePublicDirectory(android.os.Environment.DIRECTORY_DOWNLOADS).canonicalFile
        require(file.isFile && (file.path.startsWith(root.path+File.separator)||(android.os.Build.VERSION.SDK_INT<29&&file.parentFile==public))){"File not found"}
        return file
    }
    private fun mime(file:File)=android.webkit.MimeTypeMap.getSingleton().getMimeTypeFromExtension(file.extension.lowercase())?:"application/octet-stream"
    fun open(activity:MainActivity,path:String){
        val uri=DownloadDestination.contentUri(path)?:FileProvider.getUriForFile(activity,"${activity.packageName}.downloads",completedFile(activity,path))
        val type=activity.contentResolver.getType(uri)?:mime(File(path))
        val intent=Intent(Intent.ACTION_VIEW).setDataAndType(uri,type).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        activity.startActivity(Intent.createChooser(intent,"Open download"))
    }
    fun share(activity:MainActivity,path:String){
        val uri=DownloadDestination.contentUri(path)?:FileProvider.getUriForFile(activity,"${activity.packageName}.downloads",completedFile(activity,path))
        val type=activity.contentResolver.getType(uri)?:mime(File(path))
        val intent=Intent(Intent.ACTION_SEND).setType(type).putExtra(Intent.EXTRA_STREAM,uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        intent.clipData=android.content.ClipData.newRawUri("Download",uri)
        activity.startActivity(Intent.createChooser(intent,"Share download"))
    }
}
