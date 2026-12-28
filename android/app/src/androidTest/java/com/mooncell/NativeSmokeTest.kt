package com.mooncell

import android.content.Intent
import android.net.Uri
import androidx.test.core.app.ActivityScenario
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.net.ServerSocket
import java.net.InetAddress
import kotlin.concurrent.thread

@RunWith(AndroidJUnit4::class)
class NativeSmokeTest {
    @Test fun downloadRangeBatchesAreContiguous(){
        val total=10L*1024*1024+31
        val batch=RangeTransfer.batch(17,total)
        assertEquals(4,batch.size)
        assertEquals(2,RangeTransfer.batch(0,total,2).size)
        assertEquals(1,RangeTransfer.batch(0,total,1).size)
        assertEquals(17L,batch.first().first)
        assertTrue(batch.zipWithNext().all{(a,b)->a.last+1==b.first})
        val tail=RangeTransfer.batch(batch.last().last+1,total)
        assertEquals(total-1,tail.last().last)
        assertTrue(RangeTransfer.batch(total,total).isEmpty())
        assertEquals(Long.MAX_VALUE-2..Long.MAX_VALUE-1,RangeTransfer.batch(Long.MAX_VALUE-2,Long.MAX_VALUE).single())
    }
    @Test fun downloadsFollowRedirectsWithDestinationCookies(){
        val server=ServerSocket(0,16,InetAddress.getByName("127.0.0.1"))
        val base="http://127.0.0.1:${server.localPort}"
        val requests=java.util.concurrent.CopyOnWriteArrayList<String>()
        val worker=thread(isDaemon=true){
            while(!server.isClosed)try{
                server.accept().use{socket->
                    socket.soTimeout=2000
                    val reader=socket.getInputStream().bufferedReader()
                    val headers=mutableListOf<String>()
                    while(true){val line=reader.readLine()?:break;if(line.isEmpty())break;headers.add(line)}
                    requests.add(headers.joinToString(" "))
                    val response=when{
                        headers.firstOrNull()?.contains("/start ")==true->"HTTP/1.1 302 Found\r\nLocation: /file\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                        headers.firstOrNull()?.contains("/bad ")==true->"HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                        else->"HTTP/1.1 200 OK\r\nContent-Length: 4\r\nConnection: close\r\n\r\nmoon"
                    }
                    socket.getOutputStream().apply{write(response.toByteArray());flush()}
                }
            }catch(_:Exception){}
        }
        try{
            val destinations=mutableListOf<String>()
            val result=Downloads.openDownload("$base/start",null,{url->destinations.add(url);if(url.endsWith("/start"))"one=1" else "two=2"},{false})
            try{assertTrue(result.authenticated);assertEquals("moon",result.connection.inputStream.use{it.readBytes().decodeToString()})}
            finally{result.connection.disconnect()}
            assertEquals(listOf("$base/start","$base/file"),destinations)
            assertTrue(requests[0].contains("one=1"));assertFalse(requests[1].contains("one=1"));assertTrue(requests[1].contains("two=2"))
            assertTrue(runCatching{Downloads.openDownload("$base/bad",null,{null},{false})}.isFailure)
            val metadata=Downloads.probe("$base/file");assertEquals(4L,metadata.size);assertEquals("$base/file",metadata.url);assertTrue(requests.last().startsWith("HEAD /file "));assertFalse(requests.last().contains("Cookie:",ignoreCase=true))
            assertTrue(runCatching{Downloads.openDownload("$base/file",null,{null},{true})}.isFailure)
        }finally{server.close();worker.join(3000)}
    }
    @Test fun webViewNavigationAndRustCore(){
        val server=ServerSocket(0,16,InetAddress.getByName("127.0.0.1"))
        val url="http://127.0.0.1:${server.localPort}/native-smoke"
        val body="<html><head><title>Native browser smoke</title></head><body>Android WebView</body></html>".toByteArray()
        val worker=thread(isDaemon=true){
            while(!server.isClosed)try{
                server.accept().use{socket->
                    socket.soTimeout=2000
                    val reader=socket.getInputStream().bufferedReader()
                    while(!reader.readLine().isNullOrEmpty()){}
                    socket.getOutputStream().apply{
                        write("HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: ${body.size}\r\nConnection: close\r\n\r\n".toByteArray())
                        write(body);flush()
                    }
                }
            }catch(_:Exception){}
        }
        try{
            val intent=Intent(ApplicationProvider.getApplicationContext<android.content.Context>(),MainActivity::class.java).apply{action=Intent.ACTION_VIEW;data=Uri.parse(url)}
            ActivityScenario.launch<MainActivity>(intent).use{
                val until=System.currentTimeMillis()+45000
                var loaded=false
                while(System.currentTimeMillis()<until){
                    loaded=runCatching{NativeCore.list("tabs","profile" to 1L).any{tab->tab.optString("url")==url&&tab.optString("title")=="Native browser smoke"}}.getOrDefault(false)
                    if(loaded)break
                    Thread.sleep(300)
                }
                assertTrue("Android WebView should load the local fixture and persist its title via Rust",loaded)
                val profile=(NativeCore.call("create_profile","name" to "Smoke "+System.nanoTime()) as Number).toLong()
                try{
                    NativeCore.call("bookmark","profile" to 1L,"url" to url,"title" to "Smoke")
                    assertTrue(NativeCore.list("bookmarks","profile" to profile).isEmpty())
                    val rules=NativeCore.call("filter_set","profile" to profile,"rules" to "||example.org/ad/\$image\nexample.org##.ad") as org.json.JSONObject
                    assertEquals(1,rules.getJSONArray("network").length())
                    assertEquals(1,rules.getJSONArray("cosmetic").length())
                    NativeCore.call("engine_configure","profile" to profile,"rules" to "||ads.example.com^\$third-party")
                    try{assertEquals(true,NativeCore.call("engine_check","profile" to profile,"url" to "https://ads.example.com/a.js","source" to "https://example.org/","type" to "script","method" to "GET"))}
                    finally{NativeCore.call("engine_clear","profile" to profile)}
                    NativeCore.call("filter_subscription_set","profile" to profile,"url" to "https://example.org/list.txt","body" to "||track.example.org^")
                    assertTrue((NativeCore.call("filter_bundle","profile" to profile) as String).contains("track.example.org"))
                    val password="smoke-backup-test-2026"
                    val sections=org.json.JSONArray(listOf("bookmarks","tabs","settings","filters"))
                    val originalIds=NativeCore.list("profiles").map{it.getLong("id")}.toSet()
                    val backup=NativeCore.call("export_workspace","password" to password,"sections" to sections) as String
                    val preview=NativeCore.call("preview_workspace","password" to password,"backup" to backup) as org.json.JSONObject
                    assertEquals(originalIds.size,preview.getJSONArray("profiles").length())
                    NativeCore.call("restore_workspace","password" to password,"backup" to backup,"sections" to sections)
                    val copies=NativeCore.list("profiles").filter{it.getLong("id") !in originalIds}
                    try{assertEquals(originalIds.size,copies.size);assertTrue(copies.any{NativeCore.list("bookmarks","profile" to it.getLong("id")).any{b->b.getString("url")==url}})}
                    finally{copies.forEach{NativeCore.call("delete_profile","profile" to it.getLong("id"))};val active=(NativeCore.call("active_tab","profile" to 1L) as Number).toLong();if(active>0)NativeCore.call("select_tab","profile" to 1L,"id" to active)}
                }finally{NativeCore.call("delete_profile","profile" to profile)}
            }
        }finally{server.close();worker.join(3000)}
    }
}
