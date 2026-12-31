package com.mooncell

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import java.io.File
import java.io.InputStream

/** Only completed regular downloads are published. Partial and private data stay internal. */
internal object DownloadDestination {
    data class Published(val name:String,val path:String)
    fun publish(context:Context,file:File,name:String,type:String,stopped:()->Boolean):Published {
        check(!stopped())
        if(Build.VERSION.SDK_INT>=29){
            val resolver=context.contentResolver
            val values=ContentValues().apply{
                put(MediaStore.Downloads.DISPLAY_NAME,name)
                put(MediaStore.Downloads.MIME_TYPE,type.substringBefore(';').ifBlank{"application/octet-stream"})
                put(MediaStore.Downloads.RELATIVE_PATH,Environment.DIRECTORY_DOWNLOADS+"/")
                put(MediaStore.Downloads.IS_PENDING,1)
            }
            val uri=resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI,values)?:error("Cannot create file in Downloads")
            try{
                resolver.openOutputStream(uri,"w")?.use{out->
                    file.inputStream().use{input->
                        val buffer=ByteArray(256*1024)
                        while(true){check(!stopped());val n=input.read(buffer);if(n<0)break;out.write(buffer,0,n)}
                    }
                }?:error("Cannot write to Downloads")
                check(!stopped())
                val actual=resolver.query(uri,arrayOf(MediaStore.Downloads.DISPLAY_NAME),null,null,null)?.use{if(it.moveToFirst())it.getString(0) else name}?:name
                check(resolver.update(uri,ContentValues().apply{put(MediaStore.Downloads.IS_PENDING,0)},null,null)==1){"Cannot finish file in Downloads"}
                return Published(actual,uri.toString())
            }catch(e:Exception){runCatching{resolver.delete(uri,null,null)};throw e}
        }
        @Suppress("DEPRECATION")
        val root=Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
        check(root.isDirectory||root.mkdirs()){"Cannot access Downloads"}
        val base=File(name).nameWithoutExtension;val ext=File(name).extension.let{if(it.isEmpty())"" else ".$it"}
        var index=0
        var target:File
        do{check(index<10000){"No available filename in Downloads"};target=File(root,if(index==0)name else "$base ($index)$ext");index++}while(target.exists()||!target.createNewFile())
        try{
            file.inputStream().use{input->target.outputStream().use{out->
                val buffer=ByteArray(256*1024)
                while(true){check(!stopped());val n=input.read(buffer);if(n<0)break;out.write(buffer,0,n)}
            }}
            check(!stopped());return Published(target.name,target.absolutePath)
        }catch(e:Exception){target.delete();throw e}
    }
    fun contentUri(path:String):Uri? {
        if(!path.startsWith("content://media/"))return null
        val uri=Uri.parse(path)
        return uri.takeIf{it.authority=="media"&&it.pathSegments.size==3&&it.pathSegments[1]=="downloads"&&it.pathSegments[2].toLongOrNull()!=null}
    }
    /** Permanently delete the exact owned download, never recurse or delete by filename search. */
    fun delete(context:Context,path:String,privateMode:Boolean=false){
        val uri=contentUri(path)
        if(uri!=null){
            require(!privateMode){"Unexpected private download location"}
            val resolver=context.contentResolver
            val removed=resolver.delete(uri,null,null)
            if(removed==0){
                val absent=resolver.query(uri,arrayOf(MediaStore.Downloads._ID),null,null,null)?.use{!it.moveToFirst()}?:false
                check(absent){"Could not delete file from Downloads"}
            }
            return
        }
        val requested=File(path)
        require(requested.isAbsolute){"Download location unavailable"}
        val file=requested.canonicalFile
        val root=File(context.filesDir,if(privateMode)"downloads/private-sessions" else "downloads").canonicalFile
        @Suppress("DEPRECATION")
        val public=Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS).canonicalFile
        val privateRoot=File(context.filesDir,"downloads/private-sessions").canonicalFile
        require((file.path.startsWith(root.path+File.separator)&&
            (privateMode||!file.path.startsWith(privateRoot.path+File.separator)))||
            (!privateMode&&file.parentFile==public)){"File is outside the download location"}
        require(!java.nio.file.Files.isSymbolicLink(requested.toPath())){"Cannot delete symbolic links"}
        try{
            val attrs=java.nio.file.Files.readAttributes(file.toPath(),java.nio.file.attribute.BasicFileAttributes::class.java,java.nio.file.LinkOption.NOFOLLOW_LINKS)
            require(attrs.isRegularFile){"Only individual downloaded files can be deleted"}
            java.nio.file.Files.deleteIfExists(file.toPath())
        }catch(_:java.nio.file.NoSuchFileException){/* Already deleted externally. */}
    }
    fun input(context:Context,path:String):InputStream {
        val uri=contentUri(path)
        if(uri!=null)return context.contentResolver.openInputStream(uri)?:error("Download not found")
        return Downloads.completedFile(context,path).inputStream()
    }
}
