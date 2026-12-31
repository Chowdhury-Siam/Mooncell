package com.mooncell

import android.os.Build
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

@RunWith(AndroidJUnit4::class)
class DownloadDestinationTest {
    @Test fun publicDownloadIsReadableAndDoesNotOverwrite(){
        assumeTrue(Build.VERSION.SDK_INT>=29)
        val context=InstrumentationRegistry.getInstrumentation().targetContext
        val source=File.createTempFile("mooncell-test",".part",context.cacheDir).apply{writeText("fixture")}
        val targets=mutableListOf<android.net.Uri>()
        try{
            val name="Mooncell-test-${System.nanoTime()}.txt"
            val first=DownloadDestination.publish(context,source,name,"text/plain"){false}
            targets.add(requireNotNull(DownloadDestination.contentUri(first.path)))
            val second=DownloadDestination.publish(context,source,name,"text/plain"){false}
            targets.add(requireNotNull(DownloadDestination.contentUri(second.path)))
            assertNotEquals(first.path,second.path)
            assertNotEquals(first.name,second.name)
            assertEquals("fixture",DownloadDestination.input(context,first.path).bufferedReader().use{it.readText()})
            assertEquals("fixture",DownloadDestination.input(context,second.path).bufferedReader().use{it.readText()})
        }finally{targets.forEach{context.contentResolver.delete(it,null,null)};source.delete()}
    }
    @Test fun onlyMediaStoreDownloadsUrisAccepted(){
        assertNull(DownloadDestination.contentUri("content://evil/downloads/42"))
        assertNull(DownloadDestination.contentUri("content://media/external/images/42"))
        assertNotNull(DownloadDestination.contentUri("content://media/external_primary/downloads/42"))
    }
}
