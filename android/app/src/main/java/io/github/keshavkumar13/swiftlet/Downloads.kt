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
import java.io.OutputStream

/** Downloads: web files go through Android's download manager; files made by the page (blob:/data:) are saved directly. */
object Downloads {

    /**
     * The file's name: the one the site gives (also the "filename*=UTF-8''…" form, which Android's own guess
     * doesn't read), else the end of the address, with the right extension instead of "downloadfile.bin".
     */
    fun fileName(url: String, contentDisposition: String?, mime: String?): String {
        var name: String? = null
        val cd = contentDisposition ?: ""
        if (cd.isNotEmpty()) {
            Regex("filename\\*\\s*=\\s*([^';]*)'[^']*'([^;]+)", RegexOption.IGNORE_CASE).find(cd)?.let { m ->
                name = try {
                    java.net.URLDecoder.decode(m.groupValues[2].trim().trim('"').replace("+", "%2B"), m.groupValues[1].trim().ifEmpty { "UTF-8" })
                } catch (_: Exception) { null }
            }
            if (name.isNullOrBlank()) Regex("filename\\s*=\\s*(\"([^\"]*)\"|([^;]+))", RegexOption.IGNORE_CASE).find(cd)?.let { m ->
                name = m.groupValues[2].ifEmpty { m.groupValues[3] }.trim()
            }
        }
        if (name.isNullOrBlank() && url.startsWith("http", true)) {
            val seg = try { Uri.parse(url).lastPathSegment } catch (_: Exception) { null }
            if (!seg.isNullOrBlank() && seg.contains('.') && !seg.endsWith(".")) name = seg
        }
        if (name.isNullOrBlank()) name = URLUtil.guessFileName(url, contentDisposition, mime)
        return tidyName(name, mime)
    }

    /** A name that's safe as a file name, not too long, with an extension that fits the file type. */
    fun tidyName(raw: String?, mime: String?): String {
        var n = (raw ?: "").substringAfterLast('/').substringAfterLast('\\')
            .replace(Regex("[\\\\/:*?\"<>|\\x00-\\x1f]"), "_").trim().trimStart('.')
        if (n.isEmpty()) n = "download"
        if (n.length > 120) {
            val e = n.substringAfterLast('.', "")
            n = n.take(110) + (if (e.isNotEmpty() && e.length <= 8) ".$e" else "")
        }
        // no extension, or Android's ".bin" guess: take it from the file type
        val ext = n.substringAfterLast('.', "").lowercase()
        if (ext.isEmpty() || ext == "bin") {
            val type = mime?.substringBefore(';')?.trim()?.lowercase()
            val fromType = if (type.isNullOrEmpty() || type == "application/octet-stream") null
                else MimeTypeMap.getSingleton().getExtensionFromMimeType(type)
            if (fromType != null) n = (if (ext == "bin") n.dropLast(4) else n) + "." + fromType
        }
        return n
    }

    /** Starts a download. Returns the file name shown to the person. */
    fun enqueue(ctx: Context, url: String, userAgent: String?, contentDisposition: String?, mime: String?, referer: String?, cookies: CookieManager?): String {
        val name = fileName(url, contentDisposition, mime)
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

    /** Saves bytes in the public Downloads folder (main thread). Returns the file name, or null. */
    fun saveBytes(ctx: Context, name0: String, mime: String, bytes: ByteArray, sourceUrl: String): String? {
        val r = write(ctx, name0, mime) { it.write(bytes) } ?: return null
        Store.addDownload(DownloadRec(-1, r.first, sourceUrl, System.currentTimeMillis(), r.second.toString(), r.third))
        return r.first
    }

    /** Puts a file in the public Downloads folder. Any thread. Returns (name, where it is, its type), or null. */
    private fun write(ctx: Context, name0: String, mime0: String, fill: (OutputStream) -> Unit): Triple<String, Uri, String>? {
        val name = name0.replace(Regex("[\\\\/:*?\"<>|]"), "_").ifBlank { "download" }
        // the type that goes with the extension, so Android doesn't add another one ("photo.png.jpg")
        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substringAfterLast('.', "").lowercase())
            ?: mime0.substringBefore(';').trim().ifEmpty { "application/octet-stream" }
        var made: Uri? = null
        return try {
            val uri: Uri
            if (Build.VERSION.SDK_INT >= 29) {
                val values = ContentValues().apply {
                    put(MediaStore.MediaColumns.DISPLAY_NAME, name)
                    put(MediaStore.MediaColumns.MIME_TYPE, mime)
                    put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS)
                }
                uri = ctx.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: return null
                made = uri
                val out = ctx.contentResolver.openOutputStream(uri) ?: throw java.io.IOException("can't write")
                out.use { fill(it) }
            } else {
                @Suppress("DEPRECATION")
                val dir = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS)
                dir.mkdirs()
                var f = File(dir, name)
                var n = 1
                while (f.exists()) { f = File(dir, name.substringBeforeLast('.') + " ($n)." + name.substringAfterLast('.', "bin")); n++ }
                f.outputStream().use { fill(it) }
                uri = Uri.fromFile(f)
            }
            Triple(name, uri, mime)
        } catch (_: Exception) {
            made?.let { try { ctx.contentResolver.delete(it, null, null) } catch (_: Exception) { } } // no half-written file left behind
            null
        }
    }

    // ------------------------------------------------------------ files made by the page (blob:)
    // They arrive in pieces through the page's bridge and go straight to a temporary file, so big ones
    // (a long video, a large PDF) don't have to fit in memory as one piece of text.

    class BlobJob(val id: String, val name: String, val mime: String, val file: File) {
        val out = file.outputStream().buffered(256 * 1024)
        var size = 0L
    }

    /** The page is about to send a file. Only right after a download was started (not whenever a page likes). */
    fun blobStart(ctx: Context, t: Tab, id: String, name: String, mime: String): Boolean {
        if (System.currentTimeMillis() - t.blobPendingAt > 60000) return false
        t.blobPendingAt = 0
        t.blob?.let { drop(it) }
        return try {
            val dir = File(ctx.cacheDir, "blobs").apply { mkdirs() }
            dir.listFiles()?.forEach { if (System.currentTimeMillis() - it.lastModified() > 3600000) it.delete() } // leftovers
            t.blob = BlobJob(id, name, mime, File(dir, "b" + System.nanoTime()))
            true
        } catch (_: Exception) { false }
    }

    fun blobPart(t: Tab, id: String, base64: String): Boolean {
        val job = t.blob ?: return false
        if (job.id != id) return false
        return try {
            val bytes = Base64.decode(base64, Base64.DEFAULT)
            job.out.write(bytes)
            job.size += bytes.size
            true
        } catch (_: Throwable) {
            t.blob = null
            drop(job)
            false
        }
    }

    /** The last piece came (ok) or reading failed. done(name) runs on the main thread: null = couldn't save. */
    fun blobEnd(ctx: Context, t: Tab, id: String, ok: Boolean, sourceUrl: String, done: (String?) -> Unit) {
        val job = t.blob
        if (job == null || job.id != id) {
            // it failed before it started (the page had already thrown the file away): say so, if a download was asked for
            if (!ok && System.currentTimeMillis() - t.blobPendingAt < 60000) { t.blobPendingAt = 0; Work.ui { done(null) } }
            return
        }
        t.blob = null
        try { job.out.close() } catch (_: Exception) { }
        if (!ok) { job.file.delete(); Work.ui { done(null) }; return }
        Work.bg {
            val r = write(ctx, job.name, job.mime) { out -> job.file.inputStream().use { it.copyTo(out, 256 * 1024) } }
            job.file.delete()
            Work.ui {
                if (r != null) Store.addDownload(DownloadRec(-1, r.first, sourceUrl, System.currentTimeMillis(), r.second.toString(), r.third))
                done(r?.first)
            }
        }
    }

    private fun drop(job: BlobJob) {
        try { job.out.close() } catch (_: Exception) { }
        job.file.delete()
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

    /**
     * Page script that reads a blob: file and hands it to Swiftlet in pieces. It uses the file the page made
     * even if the page already let go of its address (keepBlobsScript), and the name from the link's download="…".
     */
    fun blobScript(url: String, name: String): String = """
(function (u, n) {
  var A = window.SwiftletAndroid; if (!A) return;
  var named = (window.__swBlobNames && window.__swBlobNames[u]) || '';
  try { var a = document.querySelector('a[href="' + u.replace(/["\\]/g, '\\${'$'}&') + '"]'); if (a && a.download) named = a.download; } catch (e) {}
  if (named) n = named;
  var kept = window.__swBlobs && window.__swBlobs[u];
  var got = kept ? Promise.resolve(kept) : fetch(u).then(function (r) { return r.blob(); });
  got.then(function (b) {
    var id = 'b' + Date.now(), CH = 786432, off = 0;
    if (!A.blobStart(id, String(n || ''), String(b.type || ''))) return;
    (function next() {
      if (off >= b.size) { A.blobEnd(id, true); return; }
      var fr = new FileReader();
      fr.onload = function () {
        var s = String(fr.result), c = s.indexOf(',');
        if (!A.blobPart(id, s.substring(c + 1))) return;
        off += CH; setTimeout(next, 0);
      };
      fr.onerror = function () { A.blobEnd(id, false); };
      fr.readAsDataURL(b.slice(off, off + CH));
    })();
  }).catch(function () { A.blobEnd('', false); });
})(""".trimIndent() + org.json.JSONObject.quote(url) + "," + org.json.JSONObject.quote(name) + ");"

    /** Runs as each page starts: keeps files the page makes (blob:) reachable for 20 seconds, even if the page
     *  throws the address away right after starting the download (many sites do). */
    const val keepBlobsScript = """(function () {
  if (window.__swBlobs || typeof URL === 'undefined' || !URL.createObjectURL) return;
  var keep = window.__swBlobs = Object.create(null), make = URL.createObjectURL;
  URL.createObjectURL = function (o) {
    var u = make.apply(this, arguments);
    try { if (o instanceof Blob) { keep[u] = o; setTimeout(function () { delete keep[u]; }, 20000); } } catch (e) {}
    return u;
  };
  // the name in download="…" of a link clicked by the page's script (the link is often removed right away)
  var names = window.__swBlobNames = Object.create(null), click = HTMLAnchorElement.prototype.click;
  HTMLAnchorElement.prototype.click = function () {
    try {
      var h = this.href;
      if (this.download && /^blob:/.test(h)) { names[h] = this.download; setTimeout(function () { delete names[h]; }, 20000); }
    } catch (e) {}
    return click.apply(this, arguments);
  };
})();"""
}
