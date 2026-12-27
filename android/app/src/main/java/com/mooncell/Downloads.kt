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
import java.io.InputStream
import org.json.JSONObject
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/** WebView downloads use the selected named profile’s cookie header, never the default cookie jar. */
object Downloads {
    private val worker=Executors.newFixedThreadPool(2)
    private val jobs=ConcurrentHashMap<Long,AtomicInteger>()
    private val privateId=AtomicLong(-1)
    private val privateRecords=ConcurrentHashMap<Long,JSONObject>()
    fun active()=jobs.isNotEmpty()
    fun count()=jobs.size
    fun cancel(id:Long){jobs[id]?.set(2)}
    fun pause(id:Long){jobs[id]?.compareAndSet(0,1)}
    fun pauseAll(){jobs.values.forEach{it.compareAndSet(0,1)}}
    private fun service(activity:MainActivity){
        runCatching{ContextCompat.startForegroundService(activity,Intent(activity,DownloadService::class.java))}
            .onSuccess{activity.requestDownloadNotifications()}
            .onFailure{activity.toast("Background service unavailable; keep the browser open")}
    }
    private fun clearResume(profile:Long,id:Long){NativeCore.call("download_resume_clear","profile" to profile,"id" to id)}
    fun clearPrivate(){privateRecords.clear()}
    fun list(profile:Long, privateMode:Boolean):List<JSONObject> =
        if(privateMode) privateRecords.values.sortedBy{it.optLong("id")} else NativeCore.list("downloads","profile" to profile)
    private data class WebResponse(val uri:String,val statusCode:Int,val headers:Map<String,String>,val body:InputStream,val authenticated:Boolean)
    fun startUrl(activity:MainActivity,profile:Long,privateMode:Boolean,url:String,agent:String?,disposition:String?,mime:String?,cookie:String?,finished:()->Unit){
        worker.execute{
            var connection:HttpURLConnection?=null
            try{
                val target=URL(url);require(target.protocol in listOf("http","https")&&target.userInfo==null)
                val c=(target.openConnection() as HttpURLConnection).apply{
                    instanceFollowRedirects=false;connectTimeout=15000;readTimeout=30000
                    setRequestProperty("Accept-Encoding","identity")
                    agent?.let{setRequestProperty("User-Agent",it)}
                    cookie?.takeIf{it.isNotBlank()}?.let{setRequestProperty("Cookie",it)}
                };connection=c
                val status=c.responseCode;require(status in 200..299){"Download returned HTTP $status; redirected or POST downloads may require opening the direct URL"}
                val headers=c.headerFields.filterKeys{it!=null}.mapValues{it.value.joinToString(",")}.toMutableMap()
                if(headers.keys.none{it.equals("content-disposition",true)})disposition?.let{headers["content-disposition"]=it}
                if(headers.keys.none{it.equals("content-type",true)})mime?.let{headers["content-type"]=it}
                val body=object:java.io.FilterInputStream(c.inputStream){override fun close(){try{super.close()}finally{c.disconnect()}}}
                connection=null
                activity.runOnUiThread{start(activity,profile,privateMode,WebResponse(url,status,headers,body,!cookie.isNullOrBlank()),finished)}
            }catch(e:Exception){connection?.disconnect();activity.runOnUiThread{activity.toast(e.message?:"Download failed")}}
        }
    }
    private fun start(activity:MainActivity, profile:Long, privateMode:Boolean,response:WebResponse,finished:()->Unit){
        val body=response.body
        val header:(String)->String?={name->response.headers.entries.firstOrNull{it.key.equals(name,true)}?.value}
        val filename=URLUtil.guessFileName(response.uri,header("content-disposition"),header("content-type"))
            .replace(Regex("[^\\p{L}\\p{N} ._()\\-]"),"_").trim('.',' ').take(128).ifBlank{"download"}
        val folder=File(activity.filesDir,"downloads/profile-$profile").apply{mkdirs()}
        val file=try{File.createTempFile("download-", ".part", folder)}catch(e:Exception){body.close();activity.toast(e.message?:"Cannot save");return}
        val target=File(folder,"${file.nameWithoutExtension}-$filename")
        val expected=header("content-length")?.toLongOrNull()?.coerceAtLeast(0)?:0
        val id=try{if(privateMode)privateId.getAndDecrement() else (NativeCore.call("download_add","profile" to profile,"name" to filename,"path" to target.absolutePath,"total" to expected) as Number).toLong()}
        catch(e:Exception){body.close();file.delete();activity.toast(e.message?:"Cannot record download");return}
        val validator=header("etag")
        val resumable=!privateMode && !response.authenticated && response.statusCode==200 && expected>0 && response.uri.startsWith("https://",true) &&
            validator!=null && validator.startsWith("\"") && validator.endsWith("\"") &&
            header("accept-ranges")?.equals("bytes",true)==true &&
            (header("content-encoding")==null||header("content-encoding")?.equals("identity",true)==true)
        if(resumable)runCatching{NativeCore.call("download_resume_set","profile" to profile,"id" to id,"url" to response.uri,"etag" to validator!!,"partial" to file.absolutePath)}
        val canResume=resumable && runCatching{NativeCore.call("download_resume_get","profile" to profile,"id" to id) is JSONObject}.getOrDefault(false)
        val cancel=AtomicInteger(0);jobs[id]=cancel;service(activity)
        fun update(state:String,received:Long){
            if(privateMode) privateRecords[id]=JSONObject().put("id",id).put("name",filename).put("path",target.absolutePath).put("status",state).put("received",received).put("total",expected)
            else NativeCore.call("download_update","profile" to profile,"id" to id,"status" to state,"received" to received,"total" to expected)
        }
        worker.execute {
            var received=0L;var last=0L
            try{
                update("In progress",received)
                body.use{input->file.outputStream().use{output->
                    val buffer=ByteArray(64*1024)
                    while(cancel.get()==0){val n=input.read(buffer);if(n<0)break;output.write(buffer,0,n);received+=n
                        if(received-last>=1024*1024){update("In progress",received);last=received}
                    }
                }}
                if(cancel.get()==2){file.delete();if(!privateMode)clearResume(profile,id);update("Cancelled",received)}
                else if(cancel.get()==1 || (canResume && received!=expected)){
                    if(!canResume)file.delete()
                    update(if(canResume)"Paused" else "Interrupted",received)
                }else if(!file.renameTo(target)){if(!canResume)file.delete();update("Failed",received)}
                else {if(!privateMode)clearResume(profile,id);update("Completed",received)}
            }catch(e:Exception){if(!canResume || cancel.get()==2){file.delete();if(!privateMode)runCatching{clearResume(profile,id)}}
                runCatching{update(if(cancel.get()==2)"Cancelled" else if(canResume)"Paused" else "Failed",received)}}
            finally{jobs.remove(id);activity.runOnUiThread{finished()}}
        }
    }
    // Anonymous HTTPS range requests only. Never append without the original strong validator.
    fun resume(activity:MainActivity,profile:Long,id:Long,finished:()->Unit){
        val info=NativeCore.call("download_resume_get","profile" to profile,"id" to id) as? JSONObject ?: error("No resumable transfer")
        val root=File(activity.filesDir,"downloads/profile-$profile").canonicalFile
        val partial=File(info.getString("partial")).canonicalFile
        val target=File(info.getString("path")).canonicalFile
        require(partial.path.startsWith(root.path+File.separator)&&target.path.startsWith(root.path+File.separator)&&partial.isFile)
        val total=info.getLong("total");val offset=partial.length();require(offset in 0..total)
        val etag=info.getString("etag");val url=URL(info.getString("url"));require(url.protocol=="https"&&url.userInfo==null)
        val flag=AtomicInteger(0);if(jobs.putIfAbsent(id,flag)!=null)return
        service(activity)
        worker.execute{
            var received=offset;var connection:HttpURLConnection?=null
            fun update(state:String){NativeCore.call("download_update","profile" to profile,"id" to id,"status" to state,"received" to received,"total" to total)}
            try{
                update("In progress")
                if(offset<total){
                    val c=(url.openConnection() as HttpURLConnection).apply{
                        instanceFollowRedirects=false;connectTimeout=15000;readTimeout=15000
                        setRequestProperty("Range","bytes=$offset-");setRequestProperty("If-Range",etag);setRequestProperty("Accept-Encoding","identity")
                    };connection=c
                    require(c.responseCode==206 && c.getHeaderField("ETag")==etag &&
                        c.getHeaderField("Content-Range")=="bytes $offset-${total-1}/$total"&&
                        (c.getHeaderField("Content-Encoding")==null||c.getHeaderField("Content-Encoding").equals("identity",true))){"Server cannot safely resume; restart from website"}
                    c.inputStream.use{input->FileOutputStream(partial,true).use{output->
                        val buffer=ByteArray(64*1024);var last=received
                        while(flag.get()==0&&received<total){val n=input.read(buffer,0,minOf(buffer.size.toLong(),total-received).toInt());if(n<0)break;output.write(buffer,0,n);received+=n;if(received-last>=1024*1024){update("In progress");last=received}}
                    }}
                }
                if(flag.get()==2){partial.delete();clearResume(profile,id);update("Cancelled")}
                else if(flag.get()==0&&received==total&&partial.renameTo(target)){clearResume(profile,id);update("Completed")}
                else update("Paused")
            }catch(e:Exception){runCatching{if(flag.get()==2){partial.delete();clearResume(profile,id);update("Cancelled")}else update("Paused")};activity.runOnUiThread{activity.toast(e.message?:"Resume failed")}}
            finally{connection?.disconnect();jobs.remove(id);activity.runOnUiThread{finished()}}
        }
    }
    fun remove(activity:MainActivity,profile:Long,id:Long){
        require(!jobs.containsKey(id))
        val info=NativeCore.call("download_resume_get","profile" to profile,"id" to id) as? JSONObject
        if(info!=null){val root=File(activity.filesDir,"downloads/profile-$profile").canonicalFile;val file=File(info.getString("partial")).canonicalFile;if(file.path.startsWith(root.path+File.separator))file.delete()}
        NativeCore.call("download_remove","profile" to profile,"id" to id)
    }
    fun share(activity:MainActivity,path:String){
        val file=File(path).canonicalFile
        val root=File(activity.filesDir,"downloads").canonicalFile
        require(file.isFile && file.path.startsWith(root.path+File.separator)){"File not found"}
        val uri=FileProvider.getUriForFile(activity,"${activity.packageName}.downloads",file)
        val intent=Intent(Intent.ACTION_SEND).setType("application/octet-stream").putExtra(Intent.EXTRA_STREAM,uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
        activity.startActivity(Intent.createChooser(intent,"Share or save download"))
    }
}
