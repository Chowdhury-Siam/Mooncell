package com.mooncell

import org.json.JSONObject
import org.json.JSONArray

object NativeCore {
    init { System.loadLibrary("browser_core") }
    private external fun invoke(path: String, request: String): String
    lateinit var path: String
    fun call(op: String, vararg values: Pair<String, Any>): Any {
        val request = JSONObject().put("op", op)
        values.forEach { request.put(it.first, it.second) }
        val response = JSONObject(invoke(path, request.toString()))
        check(response.getBoolean("ok")) { response.optString("error") }
        return response.get("value")
    }
    fun list(op: String, vararg values: Pair<String, Any>): List<JSONObject> {
        val result = call(op, *values) as JSONArray
        return List(result.length()) { result.getJSONObject(it) }
    }
}
