package io.github.keshavkumar13.swiftlet

import android.app.DownloadManager
import android.content.ActivityNotFoundException
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.util.Base64
import android.webkit.CookieManager
import android.webkit.MimeTypeMap
import android.webkit.URLUtil
import android.widget.Toast
import java.io.File

/** Downloads: web files go through Android's download manager; files made by the page (blob:/data:) are saved directly. */
object Downloads {

    /** Starts a download. Returns the file name shown to the person. */
    fun enqueue(ctx: Context, url: String, userAgent: String?, contentDisposition: String?, mime: String?, referer: String?, cookies: CookieManager?): String {
        val name = URLUtil.guessFileName(url, contentDisposition, mime)
        val dm = ctx.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager
        val req = DownloadManager.Request(Uri.parse(url))
        if (!mime.isNullOrEmpty()) req.setMimeType(mime)
        if (!userAgent.isNullOrEmpty()) req.addRequestHeader("User-Agent", userAgent)
        val cookie = try { (cookies ?: CookieManager.getInstance()).getCookie(url) } catch (_: Exception) { null }
        if (!cookie.isNullOrEmpty()) req.addRequestHeader("Cookie", cookie)
        if (!referer.isNullOrEmpty() && referer.startsWith("http")) req.addRequestHeader("Referer", referer)
        req.setTitle(name)
        req.setDescription(Store.hostOf(url) ?: "")
        req.setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
        req.setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, name)
        val id = dm.enqueue(req)
        Store.addDownload(DownloadRec(id, name, url, System.currentTimeMillis(), null, mime))
        return name
    }

    /** "data:image/png;base64,...." → saved in Downloads. */
    fun saveDataUrl(ctx: Context, dataUrl: String, suggestedName: String?, sourceUrl: String): String? {
        val comma = dataUrl.indexOf(',')
        if (!dataUrl.startsWith("data:") || comma < 0) return null
        val meta = dataUrl.substring(5, comma)
        val mime = meta.substringBefore(';').ifEmpty { "application/octet-stream" }
        val bytes = if (meta.contains(";base64")) Base64.decode(dataUrl.substring(comma + 1), Base64.DEFAULT)
        else Uri.decode(dataUrl.substring(comma + 1)).toByteArray()
        var name = suggestedName?.takeIf { it.isNotBlank() } ?: "download"
        if (!name.contains('.')) MimeTypeMap.getSingleton().getExtensionFromMimeType(mime)?.let { name += ".$it" }
        return saveBytes(ctx, name, mime, bytes, sourceUrl)
    }

    /** Saves bytes in the public Downloads folder. Returns the file name, or null. */
    fun saveBytes(ctx: Context, name0: String, mime: String, bytes: ByteArray, sourceUrl: String): String? {
        val name = name0.replace(Regex("[\\\\/:*?\"<>|]"), "_")
        return try {
            val uri: Uri
            if (Build.VERSION.SDK_INT >= 29) {
                val values = ContentValues().apply {
                    put(MediaStore.MediaColumns.DISPLAY_NAME, name)
                    put(MediaStore.MediaColumns.MIME_TYPE, mime)
                    put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS)
                }
                uri = ctx.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: return null
                ctx.contentResolver.openOutputStream(uri)?.use { it.write(bytes) }
            } else {
                @Suppress("DEPRECATION")
                val dir = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
                dir.mkdirs()
                var f = File(dir, name)
                var n = 1
                while (f.exists()) { f = File(dir, name.substringBeforeLast('.') + " ($n)." + name.substringAfterLast('.', "bin")); n++ }
                f.writeBytes(bytes)
                uri = Uri.fromFile(f)
            }
            Store.addDownload(DownloadRec(-1, name, sourceUrl, System.currentTimeMillis(), uri.toString(), mime))
            name
        } catch (_: Exception) { null }
    }

    /** Opens a finished download with the right app. */
    fun open(ctx: Context, r: DownloadRec) {
        try {
            val uri: Uri?
            var mime = r.mime
            if (r.id >= 0) {
                val dm = ctx.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager
                uri = dm.getUriForDownloadedFile(r.id)
                if (mime.isNullOrEmpty()) mime = dm.getMimeTypeForDownloadedFile(r.id)
            } else uri = r.uri?.let { Uri.parse(it) }
            if (uri == null || uri.scheme == "file") { showAll(ctx); return }
            val i = Intent(Intent.ACTION_VIEW).setDataAndType(uri, mime ?: "*/*")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            ctx.startActivity(Intent.createChooser(i, r.name).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        } catch (_: ActivityNotFoundException) {
            Toast.makeText(ctx, "No app can open this file", Toast.LENGTH_SHORT).show()
        } catch (_: Exception) {
            showAll(ctx)
        }
    }

    fun showAll(ctx: Context) {
        try { ctx.startActivity(Intent(DownloadManager.ACTION_VIEW_DOWNLOADS).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) } catch (_: Exception) { }
    }

    /** "Downloading 40%", "Done", "Failed" for a download-manager download. */
    fun status(ctx: Context, r: DownloadRec): String {
        if (r.id < 0) return "Saved"
        return try {
            val dm = ctx.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager
            dm.query(DownloadManager.Query().setFilterById(r.id))?.use { c ->
                if (!c.moveToFirst()) "Removed" else {
                val st = c.getInt(c.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS))
                when (st) {
                    DownloadManager.STATUS_SUCCESSFUL -> "Done"
                    DownloadManager.STATUS_FAILED -> "Failed"
                    DownloadManager.STATUS_PAUSED -> "Paused"
                    else -> {
                        val done = c.getLong(c.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR))
                        val total = c.getLong(c.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES))
                        if (total > 0) "Downloading " + (done * 100 / total) + "%" else "Downloading…"
                    }
                }
                }
            } ?: "Removed"
        } catch (_: Exception) { "" }
    }

    /** Page script that reads a blob: URL and hands it to Swiftlet. */
    fun blobScript(url: String, name: String): String =
        "(function(u,n){fetch(u).then(function(r){return r.blob();}).then(function(b){var fr=new FileReader();" +
        "fr.onload=function(){SwiftletAndroid.post(JSON.stringify({cmd:'dl.blob',name:n,mime:b.type,data:fr.result}));};" +
        "fr.readAsDataURL(b);}).catch(function(e){SwiftletAndroid.post(JSON.stringify({cmd:'dl.blob',error:String(e)}));});})(" +
        org.json.JSONObject.quote(url) + "," + org.json.JSONObject.quote(name) + ");"
}
