package com.mooncell

import android.webkit.WebView
import androidx.webkit.ProfileStore
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import androidx.test.core.app.ApplicationProvider
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class WebProfileTest {
    @Test fun namedProfileCookieIsolation(){
        val context=ApplicationProvider.getApplicationContext<android.content.Context>()
        InstrumentationRegistry.getInstrumentation().runOnMainSync{
            assertTrue("CI requires a multiprofile-capable system WebView",WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE))
            val a=WebView(context);val b=WebView(context)
            val suffix=System.nanoTime().toString()
            val an="mooncell-test-A-"+suffix;val bn="mooncell-test-B-"+suffix
            try{
                WebViewCompat.setProfile(a,an);WebViewCompat.setProfile(b,bn)
                val ac=WebViewCompat.getProfile(a).cookieManager
                val bc=WebViewCompat.getProfile(b).cookieManager
                val url="https://example.org/"
                ac.setCookie(url,"owner=A; Path=/")
                bc.setCookie(url,"owner=B; Path=/")
                assertTrue(ac.getCookie(url).contains("owner=A"))
                assertFalse(ac.getCookie(url).contains("owner=B"))
                assertTrue(bc.getCookie(url).contains("owner=B"))
                assertFalse(bc.getCookie(url).contains("owner=A"))
                assertEquals(an,WebViewCompat.getProfile(a).name)
                assertEquals(bn,WebViewCompat.getProfile(b).name)
            }finally{
                a.destroy();b.destroy()
                runCatching{ProfileStore.getInstance().deleteProfile(an)}
                runCatching{ProfileStore.getInstance().deleteProfile(bn)}
            }
        }
    }
}
