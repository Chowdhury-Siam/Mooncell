package com.mooncell

import android.content.Context
import android.graphics.Bitmap
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class ProfileRestoreCacheTest {
    @Test fun profilePreviewAndAutoplayAreScoped(){
        val ctx=ApplicationProvider.getApplicationContext<Context>()
        val profile=Long.MAX_VALUE-2
        val other=profile-1
        val tab=Long.MAX_VALUE-3
        val url="https://example.org/test"
        val bitmap=Bitmap.createBitmap(16,16,Bitmap.Config.ARGB_8888)
        try{
            ProfilePreview.write(ctx,profile,tab,url,bitmap)
            assertNotNull(ProfilePreview.read(ctx,profile,tab,url))
            assertNull(ProfilePreview.read(ctx,profile,tab,"https://example.org/other"))
            assertNull(ProfilePreview.read(ctx,other,tab,url))
            ProfilePreview.remove(ctx,profile,tab)
            assertNull(ProfilePreview.read(ctx,profile,tab,url))

            AutoplayChoices.put(ctx,profile,url,true)
            assertEquals(true,AutoplayChoices.get(ctx,profile,"https://example.org/elsewhere"))
            assertNull(AutoplayChoices.get(ctx,other,url))
            assertNull(AutoplayChoices.get(ctx,profile,"http://example.org/test"))
            assertNull(AutoplayChoices.get(ctx,profile,"https://example.org:8443/test"))
            AutoplayChoices.put(ctx,profile,url,false)
            assertEquals(false,AutoplayChoices.get(ctx,profile,url))
            AutoplayChoices.clear(ctx,profile)
            assertNull(AutoplayChoices.get(ctx,profile,url))
        }finally{
            bitmap.recycle();ProfilePreview.remove(ctx,profile,tab)
            AutoplayChoices.clear(ctx,profile)
        }
    }
}
