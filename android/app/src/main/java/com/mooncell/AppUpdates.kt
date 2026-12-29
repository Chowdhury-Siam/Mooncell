package com.mooncell

import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.File
import java.net.HttpURLConnection
import java.net.URI
import java.security.MessageDigest

internal object AppUpdates {
    private const val repo = "Chowdhury-Siam/Mooncell"
    private const val api = "https://api.github.com/repos/$repo/releases/latest"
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

    private fun open(url: String, metadata: Boolean): HttpURLConnection {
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
            try {
                val status = connection.responseCode
                if (status in listOf(301, 302, 303, 307, 308)) {
                    uri = uri.resolve(connection.getHeaderField("Location") ?: error("Missing update redirect"))
                    connection.disconnect()
                } else {
                    require(status == 200) { if (status == 403 || status == 429) "GitHub update check rate limited. Try again later." else "Update server returned HTTP $status" }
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

    suspend fun check(context: Context): Release? = withContext(Dispatchers.IO) {
        require(Build.SUPPORTED_ABIS.contains("arm64-v8a")) { "Automatic updates are available for Android ARM64 only." }
        val connection = open(api, true)
        try {
            val bytes = connection.inputStream.use { input ->
                val out = ByteArrayOutputStream()
                val buffer = ByteArray(16384)
                while (true) {
                    currentCoroutineContext().ensureActive()
                    val n = input.read(buffer)
                    if (n < 0) break
                    require(out.size() + n <= 2 * 1024 * 1024) { "Update metadata too large" }
                    out.write(buffer, 0, n)
                }
                out.toByteArray()
            }
            parse(JSONObject(bytes.toString(Charsets.UTF_8)), currentVersion(context))
        } finally { connection.disconnect() }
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

    suspend fun download(context: Context, release: Release, progress: (Long) -> Unit): File = withContext(Dispatchers.IO) {
        require(newer(release.version, currentVersion(context))) { "This is not a newer version" }
        val directory = File(context.cacheDir, "app-updates").apply { mkdirs() }
        val target = File(directory, "Mooncell-${release.version}-${java.util.UUID.randomUUID()}.apk")
        val partial = File.createTempFile("mooncell-", ".part", directory)
        try {
            val connection = open(release.url, false)
            val hash = MessageDigest.getInstance("SHA-256")
            var count = 0L
            var lastReport = 0L
            try {
                connection.inputStream.use { input ->
                    partial.outputStream().buffered().use { output ->
                        val buffer = ByteArray(65536)
                        while (true) {
                            currentCoroutineContext().ensureActive()
                            val n = input.read(buffer)
                            if (n < 0) break
                            count += n
                            require(count <= release.size) { "Update exceeds expected size" }
                            hash.update(buffer, 0, n)
                            output.write(buffer, 0, n)
                            if (count - lastReport >= 512 * 1024 || count == release.size) {
                                lastReport = count
                                withContext(Dispatchers.Main) { progress(count) }
                            }
                        }
                    }
                }
            } finally { connection.disconnect() }
            require(count == release.size && hex(hash.digest()) == release.digest) { "Update failed SHA-256 or size verification" }
            // PackageManager expects an APK path; the OS installer independently
            // rechecks the package and signer when installing.
            currentCoroutineContext().ensureActive()
            require(partial.renameTo(target)) { "Cannot prepare verified APK" }
            try { verifyPackage(context, target, release) }
            catch (e: Exception) { target.delete(); throw e }
            directory.listFiles()?.filter { it != target && it.extension in setOf("apk", "part") && it.lastModified() < System.currentTimeMillis()-7L*24*60*60*1000 }?.forEach { it.delete() }
            target
        } finally { partial.delete() }
    }

    fun install(context: Context, file: File) {
        require(context.packageManager.canRequestPackageInstalls()) { "Allow Mooncell to install app updates in Android settings first." }
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.updates", file)
        context.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
    }
}

class UpdateFileProvider : FileProvider()
