package com.mooncell

import androidx.test.ext.junit.runners.AndroidJUnit4
import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class AppUpdatesTest {
    private fun fixture(): JSONObject = JSONObject()
        .put("tag_name","v0.8.30").put("draft",false).put("prerelease",false).put("body","Release notes")
        .put("assets",JSONArray().put(JSONObject()
            .put("name","Mooncell-Android-arm64-release.apk")
            .put("browser_download_url","https://github.com/Chowdhury-Siam/Mooncell/releases/download/v0.8.30/Mooncell-Android-arm64-release.apk")
            .put("size",123456L).put("state","uploaded").put("digest","sha256:"+"a".repeat(64))))

    @Test fun onlyNewStableVersion(){
        assertTrue(AppUpdates.newer("0.10.0","0.9.99"))
        assertEquals("0.8.30",AppUpdates.parse(fixture(),"0.8.25")?.version)
        assertNull(AppUpdates.parse(fixture(),"0.8.30"))
        assertNull(AppUpdates.parse(fixture(),"0.9.0"))
        assertTrue(runCatching{AppUpdates.parse(fixture().put("prerelease",true),"0.8.25")}.isFailure)
    }
    @Test fun rejectIncompatibleOrUnverifiedAsset(){
        val wrong=fixture()
        wrong.getJSONArray("assets").getJSONObject(0).put("browser_download_url","https://example.org/fake.apk")
        assertTrue(runCatching{AppUpdates.parse(wrong,"0.8.25")}.isFailure)
        val digest=fixture()
        digest.getJSONArray("assets").getJSONObject(0).put("digest","")
        assertTrue(runCatching{AppUpdates.parse(digest,"0.8.25")}.isFailure)
        val wrongName=fixture()
        wrongName.getJSONArray("assets").getJSONObject(0).put("name","Mooncell-Android-arm64-debug.apk")
        assertTrue(runCatching{AppUpdates.parse(wrongName,"0.8.25")}.isFailure)
    }
}
