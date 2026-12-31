package com.mooncell

import java.io.OutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.Executors
import java.util.concurrent.Callable

/** Parallel public HTTPS ranges, committed in order so the existing durable resume
 * record always refers to a contiguous prefix. Never forwards cookies or redirects. */
internal object RangeTransfer {
    private val pool=Executors.newFixedThreadPool(4)
    private const val CHUNK=2L*1024*1024
    fun eligible(total:Long)=total>=8L*1024*1024
    internal fun batch(offset:Long,total:Long,connections:Int=4):List<LongRange>{
        require(offset in 0..total)
        var position=offset
        return buildList{
            while(position<total&&size<connections.coerceIn(1,4)){val size=minOf(CHUNK,total-position);add(position..(position+size-1));position+=size}
        }
    }
    private fun fetch(url:URL,etag:String,total:Long,start:Long,end:Long,stopped:()->Boolean):ByteArray{
        check(!stopped())
        val c=(url.openConnection() as HttpURLConnection).apply{
            instanceFollowRedirects=false;connectTimeout=15000;readTimeout=30000
            setRequestProperty("Range","bytes=$start-$end");setRequestProperty("If-Range",etag);setRequestProperty("Accept-Encoding","identity")
        }
        try{
            require(c.responseCode==206&&c.getHeaderField("ETag")==etag&&c.getHeaderField("Content-Range")=="bytes $start-$end/$total"&&
                (c.contentEncoding==null||c.contentEncoding.equals("identity",true))){"Server does not support validated parallel ranges"}
            val bytes=ByteArray((end-start+1).toInt());var position=0
            c.inputStream.use{input->
                while(position<bytes.size){check(!stopped()&&!Thread.currentThread().isInterrupted);val n=input.read(bytes,position,bytes.size-position);check(n>0){"Incomplete range"};position+=n}
                check(input.read()==-1){"Oversized range response"}
            }
            return bytes
        }finally{c.disconnect()}
    }
    fun download(url:URL,etag:String,total:Long,offset:Long,output:OutputStream,connections:Int,stopped:()->Boolean,committed:(Long)->Unit){
        require(url.protocol=="https"&&url.userInfo==null&&etag.startsWith('"')&&etag.endsWith('"')&&offset in 0..total)
        var position=offset;var scheduled=offset
        val pending=java.util.ArrayDeque<java.util.concurrent.Future<ByteArray>>()
        fun schedule(){
            if(scheduled>=total||stopped())return
            val start=scheduled;val end=start+minOf(CHUNK,total-start)-1;scheduled=end+1
            pending.addLast(pool.submit(Callable{fetch(url,etag,total,start,end,stopped)}))
        }
        try{
            repeat(connections.coerceIn(1,4)){schedule()}
            while(pending.isNotEmpty()&&!stopped()){
                val bytes=pending.first.get()
                if(stopped())break
                output.write(bytes);position+=bytes.size;pending.removeFirst()
                schedule();committed(position)
            }
        }finally{pending.forEach{if(!it.isDone)it.cancel(true)}}
    }
}
