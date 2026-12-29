package com.mooncell

import android.accessibilityservice.AccessibilityServiceInfo
import android.graphics.Rect
import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import android.view.accessibility.AccessibilityNodeInfo
import androidx.test.core.app.ActivityScenario
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import org.json.JSONArray
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith

/** Device regression: the preview moves before any DB write, then drop persists. */
@RunWith(AndroidJUnit4::class)
class ProfileDragGestureTest {
    @Test fun profileFollowsFingerAndCommitsOnRelease(){
        val context=ApplicationProvider.getApplicationContext<android.content.Context>()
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
            return automation.windows.asSequence().mapNotNull{it.root}.filter{it.packageName?.toString()==context.packageName}.mapNotNull{find(it)}.firstOrNull()
        }
        fun waitFor(message:String,condition:()->Boolean){
            val deadline=SystemClock.uptimeMillis()+12_000
            while(SystemClock.uptimeMillis()<deadline){if(runCatching{condition()}.getOrDefault(false))return;SystemClock.sleep(100)}
            throw AssertionError(message)
        }
        fun bounds(label:String):Rect{waitFor("Missing "+label){locate(label)!=null};return checkNotNull(locate(label))}
        fun send(down:Long,action:Int,x:Float,y:Float){
            val event=MotionEvent.obtain(down,SystemClock.uptimeMillis(),action,x,y,0)
            event.source=InputDevice.SOURCE_TOUCHSCREEN
            try{assertTrue(automation.injectInputEvent(event,true))}finally{event.recycle()}
        }
        NativeCore.path=context.filesDir.resolve("browser.sqlite").absolutePath
        fun order()=NativeCore.list("profiles").map{it.getLong("id")}
        val before=order()
        val suffix=SystemClock.uptimeMillis().toString()
        val firstName="Drag A $suffix";val secondName="Drag B $suffix"
        val first=(NativeCore.call("create_profile","name" to firstName) as Number).toLong()
        val second=(NativeCore.call("create_profile","name" to secondName) as Number).toLong()
        val fixture=listOf(first,second)+before
        try{
            NativeCore.call("reorder_profiles","ids" to JSONArray(fixture))
            ActivityScenario.launch(MainActivity::class.java).use{
                val manage=bounds("Manage profiles")
                val tap=SystemClock.uptimeMillis()
                send(tap,MotionEvent.ACTION_DOWN,manage.exactCenterX(),manage.exactCenterY())
                send(tap,MotionEvent.ACTION_UP,manage.exactCenterX(),manage.exactCenterY())
                val a=bounds("Reorder $firstName")
                val b=bounds("Reorder $secondName")
                val step=b.exactCenterY()-a.exactCenterY()
                assertTrue("Two visible slots required",step>0f)
                val x=a.exactCenterX();val y=a.exactCenterY();val down=SystemClock.uptimeMillis()
                send(down,MotionEvent.ACTION_DOWN,x,y)
                SystemClock.sleep(android.view.ViewConfiguration.getLongPressTimeout().toLong()+250)
                // A quarter slot must follow the finger, without a midpoint swap.
                send(down,MotionEvent.ACTION_MOVE,x,y+step*.25f)
                waitFor("Held card did not visibly follow finger"){(locate("Reorder $firstName")?.exactCenterY()?:y)>y+step*.12f}
                assertEquals(fixture,order())
                // Crossing the midpoint displaces the neighbor but still does not save.
                send(down,MotionEvent.ACTION_MOVE,x,y+step*.8f)
                waitFor("Neighbor did not move into the preceding slot"){(locate("Reorder $secondName")?.exactCenterY()?:b.exactCenterY())<y+step*.45f}
                assertEquals(fixture,order())
                send(down,MotionEvent.ACTION_UP,x,y+step*.8f)
                val reordered=listOf(second,first)+before
                waitFor("Drop did not persist"){order()==reordered}
                // Wait for settling, then cancel a second drag and verify no write.
                SystemClock.sleep(650)
                val top=bounds("Reorder $secondName");val start=SystemClock.uptimeMillis()
                send(start,MotionEvent.ACTION_DOWN,top.exactCenterX(),top.exactCenterY())
                SystemClock.sleep(android.view.ViewConfiguration.getLongPressTimeout().toLong()+250)
                send(start,MotionEvent.ACTION_MOVE,top.exactCenterX(),top.exactCenterY()+step*.8f)
                send(start,MotionEvent.ACTION_CANCEL,top.exactCenterX(),top.exactCenterY()+step*.8f)
                SystemClock.sleep(650)
                assertEquals(reordered,order())
            }
        }finally{
            NativeCore.call("delete_profile","profile" to first)
            NativeCore.call("delete_profile","profile" to second)
            NativeCore.call("reorder_profiles","ids" to JSONArray(before))
        }
    }
}
