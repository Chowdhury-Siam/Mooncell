package com.mooncell

import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class ProfileDragOrderTest {
    @Test fun midpointAndBounds(){
        assertEquals(0,ProfileDragOrder.slot(38f,78f,4))
        assertEquals(1,ProfileDragOrder.slot(39f,78f,4))
        assertEquals(0,ProfileDragOrder.slot(-100f,78f,4))
        assertEquals(3,ProfileDragOrder.slot(1000f,78f,4))
    }
    @Test fun previewCanMoveAndReturnWithoutChangingCommittedOrder(){
        val saved=listOf(1L,2L,3L,4L)
        val preview=ProfileDragOrder.move(saved,1,3)
        assertEquals(listOf(2L,3L,4L,1L),preview)
        assertEquals(saved,ProfileDragOrder.move(preview,1,0))
        assertEquals(listOf(1L,2L,3L,4L),saved)
        assertSame(saved,ProfileDragOrder.move(saved,99,2))
    }
}
