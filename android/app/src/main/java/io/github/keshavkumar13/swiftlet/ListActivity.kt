package io.github.keshavkumar13.swiftlet

import android.annotation.SuppressLint
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.res.ColorStateList
import android.graphics.Bitmap
import android.os.Bundle
import android.text.Editable
import android.text.TextUtils
import android.text.TextWatcher
import android.text.format.DateUtils
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.ImageButton
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.appcompat.widget.PopupMenu
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.google.android.material.appbar.MaterialToolbar
import com.google.android.material.color.MaterialColors
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import java.text.SimpleDateFormat
import java.util.Calendar
import java.util.Date
import java.util.Locale

/** Bookmarks, History, Downloads and Site permissions: one screen, four lists. */
class ListActivity : AppCompatActivity() {

    private class Row(val header: String?, val title: String, val sub: String, val icon: Bitmap?, val iconRes: Int, val url: String?, val item: Any?)

    private lateinit var mode: String
    private lateinit var list: RecyclerView
    private lateinit var empty: TextView
    private lateinit var search: EditText
    private val adapter = RowAdapter()

    private val importLauncher = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@registerForActivityResult
        try {
            val html = contentResolver.openInputStream(uri)?.bufferedReader()?.use { it.readText() } ?: return@registerForActivityResult
            val re = Regex("<a\\s[^>]*href=\"([^\"]+)\"[^>]*>(.*?)</a>", setOf(RegexOption.IGNORE_CASE, RegexOption.DOT_MATCHES_ALL))
            var added = 0
            for (m in re.findAll(html)) {
                val url = m.groupValues[1]
                if (!url.startsWith("http") || Store.isBookmarked(url)) continue
                @Suppress("DEPRECATION")
                val title = android.text.Html.fromHtml(m.groupValues[2]).toString().trim()
                Store.bookmarks.add(Bookmark(title.ifEmpty { url }, url, System.currentTimeMillis()))
                added++
            }
            Store.saveBookmarks()
            Toast.makeText(this, "Imported $added bookmarks", Toast.LENGTH_SHORT).show()
            reload()
        } catch (_: Exception) {
            Toast.makeText(this, "Couldn't read that file", Toast.LENGTH_SHORT).show()
        }
    }

    private val exportLauncher = registerForActivityResult(ActivityResultContracts.CreateDocument("text/html")) { uri ->
        if (uri == null) return@registerForActivityResult
        try {
            val sb = StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n<DL><p>\n")
            for (b in Store.bookmarks)
                sb.append("    <DT><A HREF=\"").append(TextUtils.htmlEncode(b.url)).append("\" ADD_DATE=\"").append(b.time / 1000).append("\">")
                    .append(TextUtils.htmlEncode(b.title)).append("</A>\n")
            sb.append("</DL><p>\n")
            contentResolver.openOutputStream(uri)?.use { it.write(sb.toString().toByteArray()) }
            Toast.makeText(this, "Bookmarks exported", Toast.LENGTH_SHORT).show()
        } catch (_: Exception) {
            Toast.makeText(this, "Couldn't save the file", Toast.LENGTH_SHORT).show()
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_list)
        mode = intent.getStringExtra("mode") ?: "bookmarks"
        val toolbar = findViewById<MaterialToolbar>(R.id.toolbar)
        toolbar.title = when (mode) { "history" -> "History"; "downloads" -> "Downloads"; "sites" -> "Site permissions"; else -> "Bookmarks" }
        toolbar.setNavigationOnClickListener { finish() }
        val menu = toolbar.menu
        when (mode) {
            "bookmarks" -> {
                menu.add(0, 1, 0, "Import bookmarks (HTML file)")
                menu.add(0, 2, 1, "Export bookmarks")
            }
            "history" -> {
                menu.add(0, 6, 0, "Clear browsing data…")
                menu.add(0, 3, 1, "Clear all history")
            }
            "downloads" -> {
                menu.add(0, 4, 0, "All downloads (Files)")
                menu.add(0, 5, 1, "Clear the list")
            }
        }
        toolbar.setOnMenuItemClickListener {
            when (it.itemId) {
                1 -> importLauncher.launch(arrayOf("text/html", "text/plain", "application/octet-stream"))
                2 -> exportLauncher.launch("Swiftlet bookmarks.html")
                3 -> confirm("Clear all history?") { Store.clearHistory(); reload() }
                4 -> Downloads.showAll(this)
                5 -> { Store.clearDownloads(); reload() }
                6 -> ClearData.show(this) { reload() }
            }
            true
        }
        list = findViewById(R.id.list)
        empty = findViewById(R.id.listEmpty)
        search = findViewById(R.id.listSearch)
        if (mode == "sites" || mode == "downloads") search.visibility = View.GONE
        list.layoutManager = LinearLayoutManager(this)
        list.adapter = adapter
        search.addTextChangedListener(object : TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(s: Editable?) = reload()
        })
        reload()
    }

    override fun onResume() {
        super.onResume()
        if (mode == "downloads") reload() // progress
    }

    override fun onPause() {
        super.onPause()
        Store.flush()
    }

    private fun confirm(q: String, yes: () -> Unit) {
        MaterialAlertDialogBuilder(this).setTitle(q).setPositiveButton("Yes") { _, _ -> yes() }.setNegativeButton("Cancel", null).show()
    }

    private fun dayHeader(time: Long): String = when {
        DateUtils.isToday(time) -> "Today"
        DateUtils.isToday(time + DateUtils.DAY_IN_MILLIS) -> "Yesterday"
        else -> {
            val c = Calendar.getInstance()
            val y = c.get(Calendar.YEAR)
            c.timeInMillis = time
            SimpleDateFormat(if (c.get(Calendar.YEAR) == y) "EEEE, d MMMM" else "d MMMM yyyy", Locale.getDefault()).format(Date(time))
        }
    }

    private fun clock(time: Long) = SimpleDateFormat("HH:mm", Locale.getDefault()).format(Date(time))

    private fun reload() {
        val q = search.text.toString().trim().lowercase(Locale.ROOT)
        fun match(vararg s: String) = q.isEmpty() || s.any { it.lowercase(Locale.ROOT).contains(q) }
        val rows = mutableListOf<Row>()
        when (mode) {
            "bookmarks" -> Store.bookmarks.filter { match(it.title, it.url) }.forEach {
                rows.add(Row(null, it.title, it.url.removePrefix("https://").removePrefix("www."), Store.icon(Store.hostOf(it.url)), R.drawable.ic_star, it.url, it))
            }
            "history" -> {
                var last = ""
                Store.history.filter { match(it.title, it.url) }.take(1500).forEach {
                    val h = dayHeader(it.time)
                    rows.add(Row(if (h != last) h else null, it.title.ifBlank { it.url }, clock(it.time) + " · " + (Store.hostOf(it.url) ?: ""),
                        Store.icon(Store.hostOf(it.url)), R.drawable.ic_globe, it.url, it))
                    last = h
                }
            }
            "downloads" -> Store.downloads.forEach {
                val st = Downloads.status(this, it)
                rows.add(Row(null, it.name, listOf(st, Store.hostOf(it.url) ?: "", dayHeader(it.time)).filter { s -> s.isNotEmpty() }.joinToString(" · "),
                    null, R.drawable.ic_download, null, it))
            }
            "sites" -> Store.sitePerms.toSortedMap().forEach { (origin, perms) ->
                val sub = perms.entries.joinToString(" · ") { (k, v) ->
                    k.replaceFirstChar { c -> c.uppercase() } + ": " + (if (v == "allow") "Allowed" else "Blocked")
                }
                rows.add(Row(null, android.net.Uri.parse(origin).host ?: origin, sub, Store.icon(Store.hostOf(origin)), R.drawable.ic_globe, null, origin))
            }
        }
        adapter.set(rows)
        empty.visibility = if (rows.isEmpty()) View.VISIBLE else View.GONE
        empty.text = when {
            q.isNotEmpty() -> "Nothing found"
            mode == "history" -> "Pages you visit appear here.\nPrivate tabs aren't saved."
            mode == "downloads" -> "Files you download appear here"
            mode == "sites" -> "Sites you allow or block (camera, microphone, location, pop-ups) appear here"
            else -> "No bookmarks yet.\nTap ☆ in the menu to bookmark a page,\nor import them from Chrome, Firefox or Swiftlet for Windows (⋮ above)."
        }
    }

    private fun openUrl(url: String, newTab: Boolean) {
        setResult(RESULT_OK, Intent().putExtra("url", url).putExtra("newTab", newTab))
        finish()
    }

    private fun copy(text: String) {
        (getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager).setPrimaryClip(ClipData.newPlainText("link", text))
        Toast.makeText(this, "Copied", Toast.LENGTH_SHORT).show()
    }

    private fun onClick(r: Row) {
        when (mode) {
            "bookmarks", "history" -> r.url?.let { openUrl(it, false) }
            "downloads" -> (r.item as? DownloadRec)?.let { Downloads.open(this, it) }
            "sites" -> onMore(r, null)
        }
    }

    private fun onMore(r: Row, anchor: View?) {
        if (mode == "sites") {
            val origin = r.item as? String ?: return
            confirm("Reset permissions for ${r.title}?") {
                Store.sitePerms[origin]?.keys?.toList()?.forEach { Store.setPerm(origin, it, null) }
                reload()
            }
            return
        }
        val pm = PopupMenu(this, anchor ?: list)
        val url = r.url
        if (url != null) {
            pm.menu.add(0, 1, 0, "Open in new tab")
            pm.menu.add(0, 2, 1, "Copy link")
        }
        if (mode == "bookmarks") pm.menu.add(0, 3, 2, "Edit")
        if (url != null && url.startsWith("http")) {
            pm.menu.add(0, 6, 3, if (Shortcuts.isPinned(url)) "Unpin from New tab" else "Pin to New tab")
            pm.menu.add(0, 7, 4, "Add to Home screen")
        }
        if (mode == "downloads") {
            pm.menu.add(0, 4, 0, "Open")
            pm.menu.add(0, 5, 1, "Copy download link")
        }
        pm.menu.add(0, 9, 9, if (mode == "downloads") "Remove from list" else "Delete")
        pm.setOnMenuItemClickListener {
            when (it.itemId) {
                1 -> url?.let { u -> openUrl(u, true) }
                2 -> url?.let { u -> copy(u) }
                3 -> editBookmark(r.item as Bookmark)
                6 -> url?.let { u ->
                    if (Shortcuts.isPinned(u)) { Shortcuts.unpin(u); Toast.makeText(this, "Unpinned", Toast.LENGTH_SHORT).show() }
                    else { Shortcuts.pin(u, r.title); Toast.makeText(this, "Pinned to the New tab page", Toast.LENGTH_SHORT).show() }
                }
                7 -> url?.let { u ->
                    if (!Shortcuts.addToHomeScreen(this, r.title, u, r.icon))
                        Toast.makeText(this, "Your home screen doesn't support this", Toast.LENGTH_SHORT).show()
                }
                4 -> (r.item as? DownloadRec)?.let { d -> Downloads.open(this, d) }
                5 -> (r.item as? DownloadRec)?.let { d -> copy(d.url) }
                9 -> {
                    when (val item = r.item) {
                        is Bookmark -> { Store.bookmarks.remove(item); Store.saveBookmarks() }
                        is Visit -> { Store.history.remove(item); Store.saveHistory() }
                        is DownloadRec -> { Store.downloads.remove(item); Store.saveDownloads() }
                    }
                    reload()
                }
            }
            true
        }
        pm.show()
    }

    private fun editBookmark(b: Bookmark) {
        val pad = (20 * resources.displayMetrics.density).toInt()
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(pad, pad / 2, pad, 0) }
        val title = EditText(this).apply { setText(b.title); hint = "Name"; setSingleLine() }
        val url = EditText(this).apply { setText(b.url); hint = "Address"; setSingleLine() }
        box.addView(title)
        box.addView(url)
        MaterialAlertDialogBuilder(this)
            .setTitle("Edit bookmark")
            .setView(box)
            .setPositiveButton("Save") { _, _ ->
                b.title = title.text.toString().trim().ifEmpty { b.url }
                val u = url.text.toString().trim()
                if (u.startsWith("http")) b.url = u
                Store.saveBookmarks()
                reload()
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private inner class RowAdapter : RecyclerView.Adapter<RowAdapter.VH>() {
        private var rows: List<Row> = emptyList()

        inner class VH(v: View) : RecyclerView.ViewHolder(v) {
            val header: TextView = v.findViewById(R.id.lHeader)
            val row: View = v.findViewById(R.id.lRow)
            val icon: ImageView = v.findViewById(R.id.lIcon)
            val title: TextView = v.findViewById(R.id.lTitle)
            val sub: TextView = v.findViewById(R.id.lSub)
            val more: ImageButton = v.findViewById(R.id.lMore)
        }

        @SuppressLint("NotifyDataSetChanged")
        fun set(list: List<Row>) { rows = list; notifyDataSetChanged() }

        override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) =
            VH(LayoutInflater.from(parent.context).inflate(R.layout.item_list, parent, false))

        override fun getItemCount() = rows.size

        override fun onBindViewHolder(h: VH, position: Int) {
            val r = rows[position]
            h.header.visibility = if (r.header != null) View.VISIBLE else View.GONE
            h.header.text = r.header ?: ""
            if (r.icon != null) {
                h.icon.setImageBitmap(r.icon)
                h.icon.imageTintList = null
            } else {
                h.icon.setImageResource(r.iconRes)
                h.icon.imageTintList = ColorStateList.valueOf(MaterialColors.getColor(h.itemView, com.google.android.material.R.attr.colorOnSurfaceVariant))
            }
            h.title.text = r.title
            h.sub.text = r.sub
            h.row.setOnClickListener { onClick(r) }
            h.row.setOnLongClickListener { onMore(r, h.more); true }
            h.more.setOnClickListener { onMore(r, it) }
        }
    }
}
