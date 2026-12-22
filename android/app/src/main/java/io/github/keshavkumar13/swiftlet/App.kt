package io.github.keshavkumar13.swiftlet

import android.app.Application
import android.content.Context
import android.content.SharedPreferences
import android.os.Handler
import android.os.Looper
import androidx.appcompat.app.AppCompatDelegate
import androidx.preference.PreferenceManager
import java.io.BufferedReader
import java.io.InputStreamReader
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

class App : Application() {
    override fun onCreate() {
        super.onCreate()
        instance = this
        PreferenceManager.setDefaultValues(this, R.xml.prefs, false)
        Prefs.applyTheme()
        Store.load(this)
        AdBlock.start(this)
    }

    companion object {
        lateinit var instance: App
            private set
    }
}

/** Background work and getting back to the screen. */
object Work {
    val io: ExecutorService = Executors.newFixedThreadPool(4)
    /** One thread for saving files, so they're written in the order they changed (a newer save can't be overtaken). */
    private val diskThread: ExecutorService = Executors.newSingleThreadExecutor()
    fun disk(block: () -> Unit) { diskThread.execute { try { block() } catch (_: Throwable) { } } }
    private val main = Handler(Looper.getMainLooper())
    fun bg(block: () -> Unit) { io.execute { try { block() } catch (_: Throwable) { } } }
    fun ui(block: () -> Unit) { main.post(block) }
    fun uiDelayed(ms: Long, block: () -> Unit) { main.postDelayed(block, ms) }
}

/** Settings (the Settings screen writes the same keys). */
object Prefs {
    private val p: SharedPreferences get() = PreferenceManager.getDefaultSharedPreferences(App.instance)

    fun str(key: String, def: String) = p.getString(key, def) ?: def
    fun bool(key: String, def: Boolean) = p.getBoolean(key, def)
    fun int(key: String, def: Int) = try { p.getInt(key, def) } catch (_: Exception) { def }
    fun long(key: String, def: Long) = try { p.getLong(key, def) } catch (_: Exception) { def }
    fun put(key: String, value: Any) {
        val e = p.edit()
        when (value) {
            is String -> e.putString(key, value)
            is Boolean -> e.putBoolean(key, value)
            is Int -> e.putInt(key, value)
            is Long -> e.putLong(key, value)
        }
        e.apply()
    }

    val engine get() = str("search_engine", "google")
    val homePage get() = str("home_page", "").trim()
    val barBottom get() = bool("bar_bottom", false)
    val restoreTabs get() = bool("restore_tabs", true)
    val adBlock get() = bool("adblock", true)
    val blockThirdParty get() = bool("block_third_party", false)
    val darkPages get() = bool("dark_pages", true)
    val textZoom get() = int("text_zoom", 100)
    val desktopDefault get() = bool("desktop_default", false)
    val pullRefresh get() = bool("pull_refresh", true)
    val pip get() = bool("pip", true)
    val translateButton get() = bool("translate_button", true)
    val translateAlways get() = bool("translate_always", false)
    val chatButton get() = bool("chat_button", true)
    val autoUpdate get() = bool("auto_update", true)

    /** Sites removed from the New tab shortcuts. */
    var ntHidden: Set<String>
        get() = p.getStringSet("nt_hidden", emptySet()) ?: emptySet()
        set(v) = p.edit().putStringSet("nt_hidden", HashSet(v)).apply()

    var adAllowSites: Set<String>
        get() = p.getStringSet("adblock_allow", emptySet()) ?: emptySet()
        set(v) = p.edit().putStringSet("adblock_allow", HashSet(v)).apply()

    fun applyTheme() {
        AppCompatDelegate.setDefaultNightMode(
            when (str("theme", "system")) {
                "light" -> AppCompatDelegate.MODE_NIGHT_NO
                "dark" -> AppCompatDelegate.MODE_NIGHT_YES
                else -> AppCompatDelegate.MODE_NIGHT_FOLLOW_SYSTEM
            }
        )
    }

    fun searchUrl(q: String): String {
        val e = java.net.URLEncoder.encode(q, "UTF-8")
        return when (engine) {
            "bing" -> "https://www.bing.com/search?q=$e"
            "ddg" -> "https://duckduckgo.com/?q=$e"
            "brave" -> "https://search.brave.com/search?q=$e"
            "ecosia" -> "https://www.ecosia.org/search?q=$e"
            "yahoo" -> "https://search.yahoo.com/search?p=$e"
            else -> "https://www.google.com/search?q=$e"
        }
    }

    val engineName: String
        get() = when (engine) {
            "bing" -> "Bing"; "ddg" -> "DuckDuckGo"; "brave" -> "Brave"; "ecosia" -> "Ecosia"; "yahoo" -> "Yahoo"
            else -> "Google"
        }
}

/** Small HTTP helper (runs on a background thread). */
object Net {
    const val UA = "Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36"

    class Response(val code: Int, val body: String)

    fun request(
        url: String, method: String = "GET", body: String? = null, contentType: String? = null,
        headers: Map<String, String> = emptyMap(), timeoutMs: Int = 20000
    ): Response {
        val c = URL(url).openConnection() as HttpURLConnection
        try {
            c.requestMethod = method
            c.connectTimeout = timeoutMs
            c.readTimeout = timeoutMs
            c.setRequestProperty("User-Agent", UA)
            for ((k, v) in headers) c.setRequestProperty(k, v)
            if (body != null) {
                c.doOutput = true
                if (contentType != null) c.setRequestProperty("Content-Type", contentType)
                c.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
            }
            val code = c.responseCode
            val stream = if (code in 200..399) c.inputStream else c.errorStream
            val text = stream?.let { s -> BufferedReader(InputStreamReader(s, Charsets.UTF_8)).use { it.readText() } } ?: ""
            return Response(code, text)
        } finally {
            c.disconnect()
        }
    }

    fun get(url: String, timeoutMs: Int = 20000) = request(url, timeoutMs = timeoutMs)
}

fun Context.dp(v: Int): Int = (v * resources.displayMetrics.density + 0.5f).toInt()
