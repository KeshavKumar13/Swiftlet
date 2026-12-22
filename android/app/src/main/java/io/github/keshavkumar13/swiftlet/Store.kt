package io.github.keshavkumar13.swiftlet

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.util.LruCache
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

class Bookmark(var title: String, var url: String, val time: Long)
class Visit(var url: String, var title: String, var time: Long, var visits: Int)
class DownloadRec(val id: Long, val name: String, val url: String, val time: Long, val uri: String?, val mime: String?)
class SavedTab(val url: String, val title: String, val private: Boolean)

/**
 * Everything Swiftlet keeps: bookmarks, history, downloads, site permissions, favicons and open tabs.
 * Small JSON files in the app's private folder. Changed on the main thread; saved a moment later
 * (several changes close together are written once), with the files made and written in the background.
 */
object Store {
    private lateinit var dir: File
    val bookmarks = mutableListOf<Bookmark>()     // newest first
    val history = mutableListOf<Visit>()          // most recent first
    val downloads = mutableListOf<DownloadRec>()  // newest first
    /** origin ("https://meet.google.com") → kind ("camera", "microphone", "location") → "allow" / "block" */
    val sitePerms = mutableMapOf<String, MutableMap<String, String>>()
    private const val MAX_HISTORY = 4000

    fun load(ctx: Context) {
        dir = ctx.filesDir
        read("bookmarks.json")?.let { a ->
            for (i in 0 until a.length()) a.optJSONObject(i)?.let {
                bookmarks.add(Bookmark(it.optString("title"), it.optString("url"), it.optLong("time")))
            }
        }
        read("history.json")?.let { a ->
            for (i in 0 until a.length()) a.optJSONObject(i)?.let {
                history.add(Visit(it.optString("url"), it.optString("title"), it.optLong("time"), it.optInt("visits", 1)))
            }
        }
        read("downloads.json")?.let { a ->
            for (i in 0 until a.length()) a.optJSONObject(i)?.let {
                downloads.add(DownloadRec(it.optLong("id"), it.optString("name"), it.optString("url"), it.optLong("time"),
                    it.optString("uri").ifEmpty { null }, it.optString("mime").ifEmpty { null }))
            }
        }
        try {
            val f = File(dir, "siteperms.json")
            if (f.exists()) {
                val o = JSONObject(f.readText())
                for (origin in o.keys()) {
                    val m = mutableMapOf<String, String>()
                    val po = o.optJSONObject(origin) ?: continue
                    for (k in po.keys()) m[k] = po.optString(k)
                    if (m.isNotEmpty()) sitePerms[origin] = m
                }
            }
        } catch (_: Exception) { }
    }

    private fun read(name: String): JSONArray? = try {
        val f = File(dir, name)
        if (f.exists()) JSONArray(f.readText()) else null
    } catch (_: Exception) { null }

    // ------------------------------------------------------------ saving
    // file name → takes a copy of the data now (on the main thread) and returns what makes the file's text
    private val pending = LinkedHashMap<String, () -> (() -> String)>()
    private val main by lazy { Handler(Looper.getMainLooper()) }
    private val flushSoon = Runnable { flush() }

    private fun queue(name: String, snapshot: () -> (() -> String)) {
        pending[name] = snapshot
        main.removeCallbacks(flushSoon)
        main.postDelayed(flushSoon, 800)
    }

    /** Writes everything waiting to be saved (also when Swiftlet goes to the background). */
    fun flush() {
        main.removeCallbacks(flushSoon)
        if (pending.isEmpty()) return
        val jobs = pending.entries.map { Pair(it.key, it.value()) }
        pending.clear()
        Work.disk {
            for ((name, make) in jobs) {
                try {
                    val tmp = File(dir, "$name.tmp")
                    tmp.writeText(make())
                    if (!tmp.renameTo(File(dir, name))) { File(dir, name).delete(); tmp.renameTo(File(dir, name)) }
                } catch (_: Throwable) { }
            }
        }
    }

    // ------------------------------------------------------------ bookmarks
    fun isBookmarked(url: String?) = url != null && bookmarks.any { it.url == url }

    /** Adds the page, or removes it if it's already there. Returns true when added. */
    fun toggleBookmark(title: String, url: String): Boolean {
        val existing = bookmarks.firstOrNull { it.url == url }
        if (existing != null) bookmarks.remove(existing)
        else bookmarks.add(0, Bookmark(title.ifBlank { url }, url, System.currentTimeMillis()))
        saveBookmarks()
        return existing == null
    }

    fun saveBookmarks() = queue("bookmarks.json") {
        val copy = bookmarks.map { Bookmark(it.title, it.url, it.time) }
        val make: () -> String = {
            val a = JSONArray()
            for (b in copy) a.put(JSONObject().put("title", b.title).put("url", b.url).put("time", b.time))
            a.toString()
        }
        make
    }

    // ------------------------------------------------------------ history
    fun addVisit(url: String, title: String) {
        val now = System.currentTimeMillis()
        val i = history.indexOfFirst { it.url == url }
        if (i >= 0) {
            val v = history.removeAt(i)
            v.time = now; v.visits++
            if (title.isNotBlank()) v.title = title
            history.add(0, v)
        } else history.add(0, Visit(url, title, now, 1))
        while (history.size > MAX_HISTORY) history.removeAt(history.size - 1)
        saveHistory()
    }

    fun updateTitle(url: String, title: String) {
        val v = history.firstOrNull { it.url == url } ?: return
        if (title.isBlank() || v.title == title) return
        v.title = title
        saveHistory()
    }

    fun saveHistory() = queue("history.json") {
        val copy = history.map { Visit(it.url, it.title, it.time, it.visits) }
        val make: () -> String = {
            val a = JSONArray()
            for (v in copy) a.put(JSONObject().put("url", v.url).put("title", v.title).put("time", v.time).put("visits", v.visits))
            a.toString()
        }
        make
    }

    /** Most-visited sites for the New tab page (one per site). */
    fun topSites(n: Int): List<Visit> {
        val bySite = LinkedHashMap<String, Visit>()
        for (v in history.sortedByDescending { it.visits }) {
            val host = hostOf(v.url) ?: continue
            if (!bySite.containsKey(host)) bySite[host] = v
            if (bySite.size >= n) break
        }
        return bySite.values.toList()
    }

    // ------------------------------------------------------------ downloads
    fun addDownload(r: DownloadRec) {
        downloads.add(0, r)
        while (downloads.size > 500) downloads.removeAt(downloads.size - 1)
        saveDownloads()
    }

    fun saveDownloads() = queue("downloads.json") {
        val copy = downloads.toList()
        val make: () -> String = {
            val a = JSONArray()
            for (d in copy) a.put(JSONObject().put("id", d.id).put("name", d.name).put("url", d.url).put("time", d.time)
                .put("uri", d.uri ?: "").put("mime", d.mime ?: ""))
            a.toString()
        }
        make
    }

    // ------------------------------------------------------------ site permissions
    fun perm(origin: String, kind: String): String? = sitePerms[origin]?.get(kind)

    fun setPerm(origin: String, kind: String, value: String?) {
        val m = sitePerms.getOrPut(origin) { mutableMapOf() }
        if (value == null) m.remove(kind) else m[kind] = value
        if (m.isEmpty()) sitePerms.remove(origin)
        queue("siteperms.json") {
            val copy = sitePerms.mapValues { HashMap(it.value) }
            val make: () -> String = {
                val o = JSONObject()
                for ((k, v) in copy) o.put(k, JSONObject(v as Map<*, *>))
                o.toString()
            }
            make
        }
    }

    // ------------------------------------------------------------ open tabs
    fun saveSession(tabs: List<SavedTab>, selected: Int) = queue("session.json") {
        val make: () -> String = {
            val a = JSONArray()
            for (t in tabs) a.put(JSONObject().put("url", t.url).put("title", t.title))
            JSONObject().put("tabs", a).put("selected", selected).toString()
        }
        make
    }

    fun readSession(): Pair<List<SavedTab>, Int> {
        return try {
            val f = File(dir, "session.json")
            if (!f.exists()) return Pair(emptyList(), 0)
            val o = JSONObject(f.readText())
            val a = o.optJSONArray("tabs") ?: JSONArray()
            val list = (0 until a.length()).mapNotNull { i ->
                a.optJSONObject(i)?.let { SavedTab(it.optString("url"), it.optString("title"), false) }
            }.filter { it.url.isNotEmpty() }
            Pair(list, o.optInt("selected", 0))
        } catch (_: Exception) { Pair(emptyList(), 0) }
    }

    // ------------------------------------------------------------ favicons
    private val iconCache = LruCache<String, Bitmap>(200)

    fun saveIcon(host: String, bmp: Bitmap) {
        val small = if (bmp.width > 64) Bitmap.createScaledBitmap(bmp, 64, 64 * bmp.height / bmp.width.coerceAtLeast(1), true) else bmp
        // the same icon as last time (every visit to the site sends it): nothing to save
        val old = iconCache.get(host)
        if (old != null && old.width == small.width && old.height == small.height && old.config == small.config &&
            try { old.sameAs(small) } catch (_: Exception) { false }) return
        iconCache.put(host, small)
        Work.disk {
            val d = File(dir, "icons").apply { mkdirs() }
            File(d, safe(host) + ".png").outputStream().use { small.compress(Bitmap.CompressFormat.PNG, 100, it) }
        }
    }

    fun icon(host: String?): Bitmap? {
        if (host == null) return null
        iconCache.get(host)?.let { return it }
        val f = File(File(dir, "icons"), safe(host) + ".png")
        if (!f.exists()) return null
        val b = BitmapFactory.decodeFile(f.path) ?: return null
        iconCache.put(host, b)
        return b
    }

    private fun safe(s: String) = s.replace(Regex("[^a-zA-Z0-9.-]"), "_")

    fun clearHistory() { history.clear(); saveHistory() }
    fun clearDownloads() { downloads.clear(); saveDownloads() }

    fun hostOf(url: String?): String? {
        if (url == null) return null
        return try { Uri.parse(url).host?.removePrefix("www.")?.ifEmpty { null } } catch (_: Exception) { null }
    }

    fun originOf(url: String?): String? {
        if (url == null) return null
        return try {
            val u = Uri.parse(url)
            if (u.scheme != "http" && u.scheme != "https" || u.host.isNullOrEmpty()) null
            else u.scheme + "://" + u.host + (if (u.port != -1) ":" + u.port else "")
        } catch (_: Exception) { null }
    }
}
