package com.mooncell

import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URI
import java.security.MessageDigest

internal object AppUpdates {
    private const val repo = "Chowdhury-Siam/Mooncell"
    private const val api = "https://api.github.com/repos/$repo/releases/latest"
    private const val manifest = "https://github.com/$repo/releases/latest/download/Mooncell-update.json"
    private val downloadLock = Mutex()
    private const val assetName = "Mooncell-Android-arm64-release.apk"
    private const val maxApk = 512L * 1024 * 1024
    private val versionPattern = Regex("""(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})""")
    private val digestPattern = Regex("sha256:[0-9a-fA-F]{64}")
    data class Release(val version: String, val notes: String, val url: String, val size: Long, val digest: String)

    private fun parts(value: String): List<Int> {
        require(versionPattern.matches(value)) { "Unsupported release version" }
        return value.split('.').map { it.toInt() }
    }

    internal fun newer(candidate: String, installed: String): Boolean {
        val a = parts(candidate)
        val b = parts(installed)
        for (i in 0..2) if (a[i] != b[i]) return a[i] > b[i]
        return false
    }

    internal fun parse(json: JSONObject, installed: String): Release? {
        require(!json.optBoolean("draft", true) && !json.optBoolean("prerelease", true)) { "No stable release available" }
        val tag = json.getString("tag_name")
        require(tag.startsWith("v")) { "Invalid release tag" }
        val version = tag.substring(1)
        if (!newer(version, installed)) return null
        val assets = json.getJSONArray("assets")
        val matches = (0 until assets.length()).map { assets.getJSONObject(it) }
            .filter { it.optString("name") == assetName }
        require(matches.size == 1) { "This release has no unique Android ARM64 installer" }
        val asset = matches.single()
        val url = asset.getString("browser_download_url")
        require(url == "https://github.com/$repo/releases/download/$tag/$assetName") { "Unexpected update download URL" }
        val size = asset.getLong("size")
        require(size in 1L..maxApk) { "Unexpected update size" }
        val digest = asset.optString("digest")
        require(digestPattern.matches(digest) && asset.optString("state") == "uploaded") { "Release has no verified SHA-256 asset digest" }
        return Release(version, json.optString("body").take(12000), url, size, digest.substring(7).lowercase())
    }

    private fun open(url: String, metadata: Boolean, offset:Long=0): HttpURLConnection {
        var uri = URI(url)
        repeat(6) {
            val host = uri.host?.lowercase()
            require(uri.scheme == "https" && uri.userInfo == null && uri.port in listOf(-1, 443) &&
                (if (metadata) host == "api.github.com" else host in setOf("github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com", "github-releases.githubusercontent.com"))) {
                "Untrusted update server"
            }
            val connection = uri.toURL().openConnection() as HttpURLConnection
            connection.instanceFollowRedirects = false
            connection.useCaches = false
            connection.connectTimeout = 15000
            connection.readTimeout = 30000
            connection.setRequestProperty("User-Agent", "Mooncell-Updater")
            connection.setRequestProperty("Accept", if (metadata) "application/vnd.github+json" else "application/octet-stream")
            connection.setRequestProperty("Accept-Encoding","identity")
            if(offset>0)connection.setRequestProperty("Range","bytes=$offset-")
            try {
                val status = connection.responseCode
                if (status in listOf(301, 302, 303, 307, 308)) {
                    uri = uri.resolve(connection.getHeaderField("Location") ?: error("Missing update redirect"))
                    connection.disconnect()
                } else {
                    if(status!=200 && !(offset>0&&status==206)){
                        val message=if(status==403||status==429)"GitHub update server is rate limited. Try again later." else "Update server returned HTTP $status"
                        if(status==408||status==429||status>=500||(!metadata&&status==403))throw IOException(message)
                        error(message)
                    }
                    return connection
                }
            } catch (e: Exception) {
                connection.disconnect()
                throw e
            }
        }
        error("Too many update redirects")
    }

    @Suppress("DEPRECATION")
    private fun installedInfo(context: Context): PackageInfo = context.packageManager.getPackageInfo(
        context.packageName, if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else PackageManager.GET_SIGNATURES
    )

    fun currentVersion(context: Context): String = installedInfo(context).versionName ?: error("Installed version unavailable")

    private suspend fun metadata(url:String,apiRequest:Boolean):JSONObject {
        val connection=open(url,apiRequest)
        try {
            val bytes=connection.inputStream.use { input ->
                val out=ByteArrayOutputStream();val buffer=ByteArray(16384)
                while(true){
                    currentCoroutineContext().ensureActive()
                    val n=input.read(buffer);if(n<0)break
                    require(out.size()+n<=2*1024*1024){"Update metadata too large"}
                    out.write(buffer,0,n)
                }
                out.toByteArray()
            }
            return JSONObject(bytes.toString(Charsets.UTF_8))
        }finally{connection.disconnect()}
    }
    suspend fun check(context: Context): Release? = withContext(Dispatchers.IO) {
        require(Build.SUPPORTED_ABIS.contains("arm64-v8a")) { "Automatic updates are available for Android ARM64 only." }
        val installed=currentVersion(context)
        // Official release asset avoids the anonymous REST API rate limit.
        // Older releases without a manifest still use the existing GitHub API.
        try{return@withContext parse(metadata(manifest,false),installed)}
        catch(e:kotlinx.coroutines.CancellationException){throw e}
        catch(_:Exception){}
        var failure:Exception?=null
        repeat(2){attempt->
            try{return@withContext parse(metadata(api,true),installed)}
            catch(e:kotlinx.coroutines.CancellationException){throw e}
            catch(e:Exception){failure=e;if(attempt==0)delay(800)}
        }
        throw failure?:IOException("Could not check for updates")
    }

    @Suppress("DEPRECATION")
    private fun signingCertificates(info: PackageInfo): Set<String> {
        val signatures = if (Build.VERSION.SDK_INT >= 28) info.signingInfo?.apkContentsSigners else info.signatures
        return signatures.orEmpty().map { sha256(it.toByteArray()) }.toSet()
    }
    private fun sha256(bytes: ByteArray): String = hex(MessageDigest.getInstance("SHA-256").digest(bytes))
    private fun hex(value: ByteArray): String = value.joinToString("") { "%02x".format(it.toInt() and 255) }
    @Suppress("DEPRECATION")
    private fun verifyPackage(context: Context, file: File, release: Release) {
        val flags = if (Build.VERSION.SDK_INT >= 28) PackageManager.GET_SIGNING_CERTIFICATES else PackageManager.GET_SIGNATURES
        val installed = installedInfo(context)
        val candidate = context.packageManager.getPackageArchiveInfo(file.absolutePath, flags)
            ?: error("Downloaded APK could not be read")
        require(candidate.packageName == context.packageName && candidate.versionName == release.version) { "APK identity or version does not match the release" }
        val versionCode = if (Build.VERSION.SDK_INT >= 28) candidate.longVersionCode else candidate.versionCode.toLong()
        val installedCode = if (Build.VERSION.SDK_INT >= 28) installed.longVersionCode else installed.versionCode.toLong()
        require(versionCode > installedCode) { "Update must have a higher Android version code" }
        val signers = signingCertificates(installed)
        require(signers.isNotEmpty() && signers == signingCertificates(candidate)) {
            "This APK uses a different signing key. Your installed Mooncell cannot update in place. Do not uninstall without a verified backup."
        }
    }

    private fun digestFile(file:File):String {
        val hash=MessageDigest.getInstance("SHA-256")
        file.inputStream().buffered().use{input->
            val buffer=ByteArray(65536)
            while(true){val n=input.read(buffer);if(n<0)break;hash.update(buffer,0,n)}
        }
        return hex(hash.digest())
    }

    private fun rangeMatches(value:String?,offset:Long,size:Long):Boolean {
        val match=Regex("""bytes (\d+)-(\d+)/(\d+)""").matchEntire(value.orEmpty())?:return false
        return match.groupValues[1].toLongOrNull()==offset&&match.groupValues[2].toLongOrNull()==size-1&&match.groupValues[3].toLongOrNull()==size
    }

    suspend fun download(context: Context, release: Release, progress: (Long) -> Unit): File = downloadLock.withLock {
        withContext(Dispatchers.IO) {
            require(newer(release.version,currentVersion(context))){"This is not a newer version"}
            val directory=File(context.cacheDir,"app-updates").apply{mkdirs()}
            val key="Mooncell-${release.version}-${release.digest}"
            val target=File(directory,"$key.apk")
            val partial=File(directory,"$key.part")
            suspend fun report(bytes:Long){withContext(Dispatchers.Main){progress(bytes)}}
            if(target.exists()){
                if(target.length()==release.size&&digestFile(target)==release.digest){
                    verifyPackage(context,target,release);report(release.size);return@withContext target
                }
                target.delete()
            }
            if(partial.length()>release.size)partial.delete()
            var failure:IOException?=null
            for(attempt in 0..3){
                currentCoroutineContext().ensureActive()
                if(partial.length()==release.size)break
                try{
                    var offset=partial.length()
                    report(offset)
                    val connection=open(release.url,false,offset)
                    try{
                        if(connection.responseCode==206){
                            if(!rangeMatches(connection.getHeaderField("Content-Range"),offset,release.size)){
                                partial.delete();throw IOException("Update server returned an invalid resume range")
                            }
                        }else if(offset>0){partial.delete();offset=0;report(0)}
                        var count=offset;var lastReport=offset
                        val remaining=release.size-offset
                        val expected=connection.contentLengthLong
                        if(expected>=0&&expected!=remaining)throw IOException("Update size changed on server")
                        connection.inputStream.use{input->
                            java.io.FileOutputStream(partial,offset>0).buffered().use{output->
                                val buffer=ByteArray(65536)
                                while(true){
                                    currentCoroutineContext().ensureActive()
                                    val n=input.read(buffer);if(n<0)break
                                    count+=n
                                    if(count>release.size)throw IOException("Update exceeds expected size")
                                    output.write(buffer,0,n)
                                    if(count-lastReport>=256*1024||count==release.size){lastReport=count;report(count)}
                                }
                            }
                        }
                        if(count!=release.size)throw IOException("Download interrupted; retrying")
                    }finally{connection.disconnect()}
                    break
                }catch(e:IOException){
                    failure=e;if(partial.length()>release.size)partial.delete()
                    if(attempt<3)delay(1000L*(1L shl attempt))
                }
            }
            if(partial.length()!=release.size)throw failure?:IOException("Download incomplete. Tap Install update to resume.")
            if(digestFile(partial)!=release.digest){partial.delete();error("Update failed SHA-256 verification. Tap Install update to retry.")}
            currentCoroutineContext().ensureActive()
            require(partial.renameTo(target)){"Cannot prepare verified APK"}
            try{verifyPackage(context,target,release)}catch(e:Exception){target.delete();throw e}
            directory.listFiles()?.filter{it!=target&&it!=partial&&it.extension in setOf("apk","part")&&it.lastModified()<System.currentTimeMillis()-7L*24*60*60*1000}?.forEach{it.delete()}
            report(release.size)
            target
        }
    }

    fun install(context: Context, file: File) {
        require(context.packageManager.canRequestPackageInstalls()) { "Allow Mooncell to install app updates in Android settings first." }
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.updates", file)
        context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
    }
}

class UpdateFileProvider : FileProvider()
