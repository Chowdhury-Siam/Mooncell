package com.mooncell

import android.accessibilityservice.AccessibilityServiceInfo
import android.graphics.Rect
import android.os.Build
import android.os.SystemClock
import android.view.MotionEvent
import android.view.accessibility.AccessibilityNodeInfo
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.test.core.app.ActivityScenario
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test
import org.junit.runner.RunWith

/** Run on the dedicated API 35+ emulator with a docked soft keyboard enabled. */
@RunWith(AndroidJUnit4::class)
class KeyboardLayoutTest {
    private fun <T : Any> await(label: String, block: () -> T?): T {
        val deadline=SystemClock.uptimeMillis()+15000
        while(SystemClock.uptimeMillis()<deadline){
            runCatching{block()}.getOrNull()?.let{return it}
            SystemClock.sleep(150)
        }
        throw AssertionError("Timed out waiting for "+label)
    }

    @Test fun openingAddressEditorSelectsEntireUrl() {
        val ctx=ApplicationProvider.getApplicationContext<android.content.Context>()
        val automation=InstrumentationRegistry.getInstrumentation().uiAutomation
        val info=automation.serviceInfo
        info.flags=info.flags or AccessibilityServiceInfo.FLAG_RETRIEVE_INTERACTIVE_WINDOWS
        automation.serviceInfo=info
        fun node(predicate:(AccessibilityNodeInfo)->Boolean):AccessibilityNodeInfo?{
            fun find(value:AccessibilityNodeInfo):AccessibilityNodeInfo?{
                if(value.isVisibleToUser&&predicate(value))return value
                for(i in 0 until value.childCount)value.getChild(i)?.let{find(it)?.let{return it}}
                return null
            }
            return automation.windows.asSequence().mapNotNull{it.root}.filter{it.packageName?.toString()==ctx.packageName}.mapNotNull{find(it)}.firstOrNull()
        }
        val url="https://127.0.0.1:9/mooncell-address-selection"
        NativeCore.path=ctx.filesDir.resolve("browser.sqlite").absolutePath
        val fixture=(NativeCore.call("new_tab","profile" to 1L,"url" to url,"activate" to true) as Number).toLong()
        try{
            ActivityScenario.launch(MainActivity::class.java).use{
                val input=await("collapsed URL"){node{it.text?.toString()==url}}
                val rect=Rect().apply{input.getBoundsInScreen(this)}
                val start=SystemClock.uptimeMillis()
                for(action in listOf(MotionEvent.ACTION_DOWN,MotionEvent.ACTION_UP)){
                    val event=MotionEvent.obtain(start,SystemClock.uptimeMillis(),action,rect.exactCenterX(),rect.exactCenterY(),0)
                    event.source=android.view.InputDevice.SOURCE_TOUCHSCREEN
                    try{assertTrue(automation.injectInputEvent(event,true))}finally{event.recycle()}
                }
                await("whole address selected"){
                    node{it.isEditable&&it.text?.toString()==url&&it.textSelectionStart==0&&it.textSelectionEnd==url.length}
                }
            }
        }finally{NativeCore.call("close_tab","profile" to 1L,"id" to fixture)}
    }

    @Test fun bottomAddressBarTracksImeWithoutPanning() {
        assumeTrue(Build.VERSION.SDK_INT>=30)
        val ctx=ApplicationProvider.getApplicationContext<android.content.Context>()
        val inst=InstrumentationRegistry.getInstrumentation()
        val automation=inst.uiAutomation
        val info=automation.serviceInfo
        info.flags=info.flags or AccessibilityServiceInfo.FLAG_RETRIEVE_INTERACTIVE_WINDOWS
        automation.serviceInfo=info

        fun bounds(label:String):Rect? {
            fun find(node:AccessibilityNodeInfo):Rect? {
                if(node.isVisibleToUser&&(node.text?.toString()==label||node.contentDescription?.toString()==label)){
                    return Rect().apply{node.getBoundsInScreen(this)}
                }
                for(i in 0 until node.childCount)node.getChild(i)?.let{find(it)?.let{return it}}
                return null
            }
            return automation.windows.asSequence().mapNotNull{it.root}
                .filter{it.packageName?.toString()==ctx.packageName}
                .mapNotNull{find(it)}.firstOrNull()
        }
        NativeCore.path=ctx.filesDir.resolve("browser.sqlite").absolutePath
        NativeCore.call("set_setting","profile" to 1L,"key" to "toolbar","value" to "bottom")
        val fixture=(NativeCore.call("new_tab","profile" to 1L,"url" to "about:blank","activate" to true) as Number).toLong()
        try {
            ActivityScenario.launch(MainActivity::class.java).use { scenario ->
                val input=await("start page address field"){bounds("Search or type URL")}
                val start=SystemClock.uptimeMillis()
                for(action in listOf(MotionEvent.ACTION_DOWN,MotionEvent.ACTION_UP)){
                    val event=MotionEvent.obtain(start,SystemClock.uptimeMillis(),action,input.exactCenterX(),input.exactCenterY(),0)
                    event.source=android.view.InputDevice.SOURCE_TOUCHSCREEN
                    try{assertTrue(automation.injectInputEvent(event,true))}finally{event.recycle()}
                }
                data class Geometry(val imeTop:Int,val statusBottom:Int,val tolerance:Int)
                val geometry=await("visible soft keyboard"){
                    var result:Geometry?=null
                    scenario.onActivity{activity->
                        val insets=ViewCompat.getRootWindowInsets(activity.window.decorView)
                        if(insets?.isVisible(WindowInsetsCompat.Type.ime())==true){
                            val frame=activity.windowManager.currentWindowMetrics.bounds
                            val ime=insets.getInsets(WindowInsetsCompat.Type.ime()).bottom
                            val status=insets.getInsets(WindowInsetsCompat.Type.statusBars()).top
                            if(ime>0)result=Geometry(frame.bottom-ime,frame.top+status,
                                (40*activity.resources.displayMetrics.density).toInt())
                        }
                    }
                    result
                }
                // The Go button's bottom is within the address tray; its gap
                // to the keyboard should contain only normal toolbar padding.
                await("address bar directly above keyboard"){
                    val go=bounds("Go")?:return@await null
                    if(geometry.imeTop-go.bottom in 0..geometry.tolerance)go else null
                }
                val brand=await("visible start-page title"){bounds("Mooncell")}
                assertTrue("Brand overlaps status bar",brand.top>=geometry.statusBottom)
            }
        } finally {
            NativeCore.call("close_tab","profile" to 1L,"id" to fixture)
        }
    }
}
