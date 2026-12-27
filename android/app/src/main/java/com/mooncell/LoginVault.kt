package com.mooncell

import android.content.Context
import android.net.Uri
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.AtomicFile
import android.util.Base64
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.KeyStore
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Local-only per-profile vault. The OS Keystore protects the AES key; credentials never enter SQLite; explicit password-protected portable backups may include them. */
class LoginVault(context:Context,private val profile:Long) {
    private val alias="NativeBrowser.LoginVault.$profile"
    private val file=AtomicFile(File(context.filesDir,"login-vault-$profile.enc"))
    private val store by lazy { KeyStore.getInstance("AndroidKeyStore").apply{load(null)} }
    private fun key(create:Boolean):SecretKey {
        (store.getKey(alias,null) as? SecretKey)?.let{return it}
        check(create){"Login vault key not available"}
        val generator=KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES,"AndroidKeyStore")
        generator.init(KeyGenParameterSpec.Builder(alias,KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).setKeySize(256).build())
        return generator.generateKey()
    }
    @Synchronized private fun read():JSONArray {
        if(!file.baseFile.exists())return JSONArray()
        val envelope=JSONObject(file.readFully().toString(Charsets.UTF_8))
        val cipher=Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE,key(false),GCMParameterSpec(128,Base64.decode(envelope.getString("iv"),Base64.NO_WRAP)))
        cipher.updateAAD(alias.toByteArray())
        val plaintext=cipher.doFinal(Base64.decode(envelope.getString("data"),Base64.NO_WRAP))
        return try{JSONArray(plaintext.toString(Charsets.UTF_8))}finally{plaintext.fill(0)}
    }
    @Synchronized private fun write(records:JSONArray){
        val cipher=Cipher.getInstance("AES/GCM/NoPadding");cipher.init(Cipher.ENCRYPT_MODE,key(true));cipher.updateAAD(alias.toByteArray())
        val plaintext=records.toString().toByteArray(Charsets.UTF_8)
        val encrypted=try{cipher.doFinal(plaintext)}finally{plaintext.fill(0)}
        val envelope=JSONObject().put("iv",Base64.encodeToString(cipher.iv,Base64.NO_WRAP)).put("data",Base64.encodeToString(encrypted,Base64.NO_WRAP))
        val stream=file.startWrite();try{stream.write(envelope.toString().toByteArray());file.finishWrite(stream)}catch(e:Exception){file.failWrite(stream);throw e}
    }
    private fun records()=read().let{a->List(a.length()){a.getJSONObject(it)}}
    @Synchronized fun exportPortable():JSONArray=read()
    @Synchronized fun restorePortable(records:JSONArray){
        for(i in 0 until records.length()){
            val r=records.getJSONObject(i)
            require(r.optString("guid").isNotBlank()&&r.optString("origin").let{it.startsWith("https://")||it.startsWith("http://")}&&r.has("username")){"Invalid saved login"}
        }
        if(records.length()>0)write(records)
    }
    @Synchronized fun labels():List<JSONObject> = records().map{JSONObject().put("guid",it.getString("guid")).put("origin",it.getString("origin")).put("username",it.getString("username"))}
    @Synchronized fun delete(id:String){write(JSONArray(records().filter{it.getString("guid")!=id}))}
    @Synchronized fun clear(){file.delete();if(store.containsAlias(alias))store.deleteEntry(alias)}
}
