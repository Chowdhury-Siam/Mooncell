package com.mooncell

import kotlin.math.roundToInt

/** Slot geometry independent of UI, database and density. No persistence during a gesture. */
internal object ProfileDragOrder {
    fun slot(top:Float,step:Float,count:Int):Int {
        if(count<=1||step<=0f)return 0
        return (top/step).roundToInt().coerceIn(0,count-1)
    }
    fun move(order:List<Long>,id:Long,target:Int):List<Long>{
        val from=order.indexOf(id)
        if(from<0||target !in order.indices||from==target)return order
        return order.toMutableList().apply{add(target,removeAt(from))}
    }
}
