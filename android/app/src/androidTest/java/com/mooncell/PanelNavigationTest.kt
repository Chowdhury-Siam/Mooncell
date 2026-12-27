package com.mooncell

import android.accessibilityservice.AccessibilityServiceInfo
import android.graphics.Rect
import android.os.SystemClock
import android.view.MotionEvent
import android.view.accessibility.AccessibilityNodeInfo
import androidx.test.core.app.ActivityScenario
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith

/** Regression: full-screen panels must render, not a blank surface. */
@RunWith(AndroidJUnit4::class)
class PanelNavigationTest {
    @Test fun profilesAndSettingsRemainReachable(){
        val ctx=ApplicationProvider.getApplicationContext<android.content.Context>()
        val automation=InstrumentationRegistry.getInstrumentation().uiAutomation
        val info=automation.serviceInfo
        info.flags=info.flags or AccessibilityServiceInfo.FLAG_RETRIEVE_INTERACTIVE_WINDOWS
        automation.serviceInfo=info
        fun locate(label:String):Rect?{
            fun find(node:AccessibilityNodeInfo):Rect?{
                if(node.isVisibleToUser&&(node.text?.toString()==label||node.contentDescription?.toString()==label))return Rect().apply{node.getBoundsInScreen(this)}
                for(i in 0 until node.childCount)node.getChild(i)?.let{find(it)?.let{return it}}
                return null
            }
            return automation.windows.asSequence().mapNotNull{it.root}.filter{it.packageName?.toString()==ctx.packageName}.mapNotNull{find(it)}.firstOrNull()
        }
        fun await(label:String):Rect{
            val deadline=SystemClock.uptimeMillis()+15000
            while(SystemClock.uptimeMillis()<deadline){
                runCatching{locate(label)}.getOrNull()?.let{return it}
                SystemClock.sleep(150)
            }
            throw AssertionError("Missing visible control: "+label)
        }
        fun tap(label:String){
            val rect=await(label);val start=SystemClock.uptimeMillis()
            for(action in listOf(MotionEvent.ACTION_DOWN,MotionEvent.ACTION_UP)){
                val event=MotionEvent.obtain(start,SystemClock.uptimeMillis(),action,rect.exactCenterX(),rect.exactCenterY(),0)
                event.source=android.view.InputDevice.SOURCE_TOUCHSCREEN
                try{assertTrue(automation.injectInputEvent(event,true))}finally{event.recycle()}
            }
        }
        NativeCore.path=ctx.filesDir.resolve("browser.sqlite").absolutePath
        val name=NativeCore.list("profiles").first{it.getLong("id")==1L}.getString("name")
        val fixture=(NativeCore.call("new_tab","profile" to 1L,"url" to "about:blank","activate" to true) as Number).toLong()
        try{
            ActivityScenario.launch(MainActivity::class.java).use{
                tap(name)
                await("Your profiles")
                await("New profile name")
                tap("Close page")
                tap("Browser menu")
                tap("Settings")
                await("Search engine")
                await("Appearance")
                tap("Appearance")
                await("Theme")
                tap("Back")
                await("Search engine")
                tap("Close page")
                await("Browser menu")
            }
        }finally{NativeCore.call("close_tab","profile" to 1L,"id" to fixture)}
    }
}
