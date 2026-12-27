package com.mooncell

import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL

object RemoteBackup {
    fun transfer(profile:Long,endpoint:String,token:String,password:String,upload:Boolean):Any {
        val url=URL(endpoint)
        require(url.protocol=="https"&&url.host.isNotBlank()&&url.userInfo==null&&url.ref==null){"A trusted HTTPS backup endpoint is required"}
        require(token.length>=32&&token.length<4096){"Enter your Worker token"}
        val conn=(url.openConnection() as HttpURLConnection).apply {
            instanceFollowRedirects=false;connectTimeout=15000;readTimeout=30000
            requestMethod=if(upload)"PUT" else "GET"
            setRequestProperty("Authorization","Bearer $token")
            setRequestProperty("Accept","application/json")
        }
        try{
            if(upload){
                val data=(NativeCore.call("export_backup","profile" to profile,"password" to password) as String).toByteArray(Charsets.UTF_8)
                require(data.size<=24*1024*1024){"Snapshot exceeds server limit"}
                conn.doOutput=true;conn.setRequestProperty("Content-Type","application/json");conn.setFixedLengthStreamingMode(data.size)
                conn.outputStream.use{it.write(data)}
            }
            check(conn.responseCode in 200..299){"Remote backup HTTP ${conn.responseCode}"}
            if(upload)return true
            val text=conn.inputStream.use{input->
                val out=ByteArrayOutputStream();val buf=ByteArray(65536)
                while(true){val n=input.read(buf);if(n<0)break;require(out.size()+n<=24*1024*1024){"Remote backup too large"};out.write(buf,0,n)}
                out.toString("UTF-8")
            }
            return NativeCore.call("import_backup","profile" to profile,"password" to password,"backup" to text)
        }finally{conn.disconnect()}
    }
}
