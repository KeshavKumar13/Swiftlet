package io.github.keshavkumar13.swiftlet

import android.app.Activity
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.net.Uri
import android.webkit.CookieManager
import android.webkit.WebStorage
import android.webkit.WebView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.core.content.pm.ShortcutInfoCompat
import androidx.core.content.pm.ShortcutManagerCompat
import androidx.core.graphics.drawable.IconCompat
import com.google.android.material.checkbox.MaterialCheckBox
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.google.android.material.color.MaterialColors
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import org.json.JSONArray
import org.json.JSONObject

/** Pinned New tab shortcuts (like Chrome's 📌) and shortcuts on the phone's Home screen. */
object Shortcuts {
    /** Pinned sites: (address, name), in the order they were pinned. */
    fun pinned(): List<Pair<String, String>> = try {
        val a = JSONArray(Prefs.str("nt_pinned", "[]"))
        (0 until a.length()).mapNotNull { i -> a.optJSONObject(i)?.let { Pair(it.optString("url"), it.optString("title")) } }
            .filter { it.first.startsWith("http") }
    } catch (_: Exception) { emptyList() }

    private fun save(list: List<Pair<String, String>>) {
        val a = JSONArray()
        list.forEach { a.put(JSONObject().put("url", it.first).put("title", it.second)) }
        Prefs.put("nt_pinned", a.toString())
    }

    fun isPinned(url: String) = pinned().any { Store.hostOf(it.first) == Store.hostOf(url) }

    fun pin(url: String, title: String) {
        val host = Store.hostOf(url)
        val list = pinned().filter { Store.hostOf(it.first) != host }.toMutableList()
        list.add(Pair(url, title.ifBlank { host ?: url }))
        save(list.take(12))
        // a pinned site is shown even if it had been removed before
        Prefs.ntHidden = Prefs.ntHidden.toMutableSet().apply { if (host != null) remove(host) }
    }

    fun unpin(url: String) {
        val host = Store.hostOf(url)
        save(pinned().filter { Store.hostOf(it.first) != host })
    }

    /** Puts a site on the phone's Home screen; it opens in Swiftlet. False if the launcher can't. */
    fun addToHomeScreen(ctx: Context, title: String, url: String, favicon: Bitmap?): Boolean {
        if (!ShortcutManagerCompat.isRequestPinShortcutSupported(ctx)) return false
        val icon = IconCompat.createWithBitmap(launcherIcon(ctx, title, favicon))
        val info = ShortcutInfoCompat.Builder(ctx, "site-" + url.hashCode())
            .setShortLabel(title.take(24).ifBlank { Store.hostOf(url) ?: "Site" })
            .setLongLabel(title.take(60).ifBlank { url })
            .setIcon(icon)
            .setIntent(Intent(Intent.ACTION_VIEW, Uri.parse(url)).setClass(ctx, MainActivity::class.java))
            .build()
        return ShortcutManagerCompat.requestPinShortcut(ctx, info, null)
    }

    /** The site's icon on a white round tile (or its first letter on a coloured one). */
    private fun launcherIcon(ctx: Context, title: String, favicon: Bitmap?): Bitmap {
        val size = (ctx.resources.displayMetrics.density * 108).toInt().coerceAtLeast(96)
        val bmp = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888)
        val c = Canvas(bmp)
        val p = Paint(Paint.ANTI_ALIAS_FLAG)
        val r = RectF(0f, 0f, size.toFloat(), size.toFloat())
        if (favicon != null) {
            p.color = Color.WHITE
            c.drawOval(r, p)
            val inner = size * 0.5f
            val left = (size - inner) / 2
            c.drawBitmap(favicon, null, RectF(left, left, left + inner, left + inner), Paint(Paint.FILTER_BITMAP_FLAG or Paint.ANTI_ALIAS_FLAG))
        } else {
            val colors = intArrayOf(0xFF4F46E5.toInt(), 0xFF0EA5E9.toInt(), 0xFF16A34A.toInt(), 0xFFDB2777.toInt(), 0xFFEA580C.toInt(), 0xFF7C3AED.toInt())
            p.color = colors[Math.abs(title.hashCode()) % colors.size]
            c.drawOval(r, p)
            p.color = Color.WHITE
            p.textSize = size * 0.45f
            p.textAlign = Paint.Align.CENTER
            p.isFakeBoldText = true
            val letter = title.trim().take(1).uppercase().ifEmpty { "?" }
            c.drawText(letter, size / 2f, size / 2f - (p.descent() + p.ascent()) / 2, p)
        }
        return bmp
    }
}

/** Settings › Clear browsing data, with a time range like Chrome. */
object ClearData {
    private val ranges = listOf(
        "Last 15 minutes" to 15 * 60 * 1000L,
        "Last hour" to 60 * 60 * 1000L,
        "Last 24 hours" to 24 * 60 * 60 * 1000L,
        "Last 7 days" to 7 * 24 * 60 * 60 * 1000L,
        "All time" to Long.MAX_VALUE,
    )

    fun show(act: Activity, after: (() -> Unit)? = null) {
        val pad = act.dp(20)
        val box = LinearLayout(act).apply { orientation = LinearLayout.VERTICAL; setPadding(pad, act.dp(8), pad, 0) }
        box.addView(TextView(act).apply {
            text = "Time range"
            textSize = 13f
            setTextColor(MaterialColors.getColor(box, com.google.android.material.R.attr.colorPrimary))
        })
        val group = ChipGroup(act).apply { isSingleSelection = true; isSelectionRequired = true }
        val chipIds = ranges.mapIndexed { i, (label, _) ->
            val chip = Chip(act).apply {
                id = android.view.View.generateViewId()
                text = label
                isCheckable = true
                isChecked = i == Prefs.int("clear_range", 1)
            }
            group.addView(chip)
            chip.id
        }
        box.addView(group)
        val history = MaterialCheckBox(act).apply { text = "Browsing history"; isChecked = true }
        val cookies = MaterialCheckBox(act).apply { text = "Cookies and site data"; isChecked = false }
        val cache = MaterialCheckBox(act).apply { text = "Cached images and files"; isChecked = true }
        val downloads = MaterialCheckBox(act).apply { text = "Download list (the files stay)"; isChecked = false }
        listOf(history, cookies, cache, downloads).forEach { box.addView(it) }
        box.addView(TextView(act).apply {
            text = "Cookies and cached files are always deleted completely: Android doesn't record when they were saved."
            textSize = 12f
            setPadding(0, act.dp(6), 0, 0)
            setTextColor(MaterialColors.getColor(box, com.google.android.material.R.attr.colorOnSurfaceVariant))
        })

        MaterialAlertDialogBuilder(act)
            .setTitle("Clear browsing data")
            .setView(android.widget.ScrollView(act).apply { addView(box) })
            .setPositiveButton("Clear") { _, _ ->
                val idx = chipIds.indexOf(group.checkedChipId).coerceAtLeast(0)
                Prefs.put("clear_range", idx)
                val span = ranges[idx].second
                val since = if (span == Long.MAX_VALUE) 0L else System.currentTimeMillis() - span
                if (history.isChecked) {
                    Store.history.removeAll { it.time >= since }
                    Store.saveHistory()
                }
                if (downloads.isChecked) {
                    Store.downloads.removeAll { it.time >= since }
                    Store.saveDownloads()
                }
                if (cookies.isChecked) {
                    CookieManager.getInstance().removeAllCookies(null)
                    CookieManager.getInstance().flush()
                    WebStorage.getInstance().deleteAllData()
                }
                if (cache.isChecked) try { WebView(act).apply { clearCache(true); destroy() } } catch (_: Exception) { }
                Toast.makeText(act, "Cleared (" + ranges[idx].first.lowercase() + ")", Toast.LENGTH_SHORT).show()
                after?.invoke()
            }
            .setNegativeButton("Cancel", null)
            .show()
    }
}
