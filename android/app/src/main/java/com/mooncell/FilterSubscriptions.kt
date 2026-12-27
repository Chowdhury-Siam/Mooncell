package com.mooncell
import java.net.URL
import java.net.HttpURLConnection
import java.io.ByteArrayOutputStream

internal object FilterSubscriptions {
    fun download(address:String):String{
        val url=URL(address)
        require(address.length<=2048&&url.protocol=="https"&&url.host.isNotBlank()&&url.userInfo==null&&url.ref==null){"Use a valid HTTPS filter URL"}
        val connection=(url.openConnection() as HttpURLConnection).apply{
            instanceFollowRedirects=false;connectTimeout=12000;readTimeout=20000
            setRequestProperty("Accept","text/plain, */*");setRequestProperty("Cookie","")
        }
        try{
            require(connection.responseCode==200){"Filter server HTTP ${connection.responseCode}"}
            require(connection.contentLengthLong<=2*1024*1024){"Filter exceeds 2 MiB"}
            return connection.inputStream.use{input->
                val buffer=ByteArray(16384);val output=ByteArrayOutputStream()
                while(true){val n=input.read(buffer);if(n<0)break;require(output.size()+n<=2*1024*1024){"Filter exceeds 2 MiB"};output.write(buffer,0,n)}
                output.toString("UTF-8")
            }
        }finally{connection.disconnect()}
    }
}
