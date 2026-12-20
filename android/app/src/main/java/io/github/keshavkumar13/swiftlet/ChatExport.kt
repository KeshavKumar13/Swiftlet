package io.github.keshavkumar13.swiftlet

import android.net.Uri
import android.text.TextUtils
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Saves a whole ChatGPT / Claude / Grok conversation (the page part is the shared chatexport.js). */
object ChatExport {
    fun siteOf(url: String?): String? {
        val u = try { Uri.parse(url ?: return null) } catch (_: Exception) { return null }
        if (u.scheme != "https") return null
        val h = u.host?.lowercase() ?: return null
        fun isOn(d: String) = h == d || h.endsWith(".$d")
        return when {
            isOn("chatgpt.com") || isOn("chat.openai.com") -> "ChatGPT"
            isOn("claude.ai") -> "Claude"
            isOn("grok.com") -> "Grok"
            else -> null
        }
    }

    class Message(val user: Boolean, val md: String, val html: String)
    class Chat(val site: String, val title: String, val url: String, val how: String, val messages: List<Message>)

    fun parse(o: JSONObject): Chat {
        val list = mutableListOf<Message>()
        val a = o.optJSONArray("messages")
        if (a != null) for (i in 0 until a.length()) {
            val m = a.optJSONObject(i) ?: continue
            list.add(Message(m.optString("role") == "user", m.optString("md"), m.optString("html")))
        }
        return Chat(o.optString("site", "AI"), o.optString("title", "Chat"), o.optString("url"), o.optString("how"), list)
    }

    private fun who(c: Chat, m: Message) = if (m.user) "You" else c.site
    private val stamp get() = SimpleDateFormat("d MMMM yyyy, HH:mm", Locale.ENGLISH).format(Date())

    fun fileName(c: Chat, ext: String): String {
        var s = (c.site + " - " + c.title).replace(Regex("[^\\p{L}\\p{N} ._-]"), " ").replace(Regex("\\s+"), " ").trim().trim('.')
        if (s.length > 90) s = s.substring(0, 90).trim()
        return (s.ifEmpty { "Chat" }) + ext
    }

    fun markdown(c: Chat): String = buildString {
        append("# ").append(c.title).append("\n\n*").append(c.site).append(" chat")
        if (c.url.isNotEmpty()) append(" · <").append(c.url).append(">")
        append(" · saved ").append(stamp).append(" with Swiftlet*\n\n---\n\n")
        for (m in c.messages) append("## ").append(who(c, m)).append("\n\n").append(m.md.trim()).append("\n\n---\n\n")
    }

    fun text(c: Chat): String = buildString {
        append(c.title).append("\n").append(c.site).append(" chat · saved ").append(stamp).append("\n")
        if (c.url.isNotEmpty()) append(c.url).append("\n")
        append("\n")
        for (m in c.messages) {
            val w = who(c, m)
            append(w).append(":\n").append("-".repeat(w.length + 1)).append("\n").append(m.md.trim()).append("\n\n")
        }
    }

    fun html(c: Chat): String {
        fun e(s: String) = TextUtils.htmlEncode(s)
        val sb = StringBuilder()
        sb.append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n")
        sb.append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<meta name=\"color-scheme\" content=\"light\">\n")
        sb.append("<title>").append(e(c.title)).append("</title>\n<style>\n").append(CSS).append("\n</style></head><body>\n")
        sb.append("<header><h1>").append(e(c.title)).append("</h1><div class=\"meta\">").append(e(c.site)).append(" chat · ")
            .append(c.messages.size).append(" messages · saved ").append(e(stamp))
        if (c.url.startsWith("https://")) sb.append(" · <a href=\"").append(e(c.url)).append("\">open the original</a>")
        sb.append("</div></header>\n<main>\n")
        for (m in c.messages) {
            sb.append("<section class=\"msg ").append(if (m.user) "you" else "ai").append("\"><div class=\"who\">").append(e(who(c, m))).append("</div>")
            sb.append("<div class=\"body\">").append(if (m.html.isEmpty()) "<p>" + e(m.md).replace("\n", "<br>") + "</p>" else m.html).append("</div></section>\n")
        }
        sb.append("</main>\n<footer>Saved with Swiftlet</footer>\n</body></html>")
        return sb.toString()
    }

    private const val CSS = """
:root{--fg:#1f2328;--muted:#656d76;--line:#d8dee4;--you:#eef2ff;--code:#f6f8fa}
*{box-sizing:border-box}
body{margin:0;background:#fff;color:var(--fg);font:15px/1.6 'Segoe UI',Roboto,system-ui,sans-serif}
header{max-width:860px;margin:0 auto;padding:28px 20px 8px;border-bottom:1px solid var(--line)}
h1{font-size:24px;line-height:1.25;margin:0 0 6px}
.meta{color:var(--muted);font-size:13px}
.meta a{color:#0969da}
main{max-width:860px;margin:0 auto;padding:8px 20px 32px}
.msg{padding:16px 0;border-bottom:1px solid #eef0f2}
.who{font-weight:700;font-size:12.5px;letter-spacing:.02em;text-transform:uppercase;color:var(--muted);margin-bottom:6px}
.msg.you .body{background:var(--you);border-radius:14px;padding:10px 16px;display:inline-block;max-width:100%}
.msg.you .who{color:#3b5bdb}
.body > :first-child{margin-top:0}.body > :last-child{margin-bottom:0}
p{margin:.6em 0}
h1,h2,h3,h4,h5,h6{line-height:1.3;margin:1.1em 0 .5em}
.body h1{font-size:1.45em}.body h2{font-size:1.25em}.body h3{font-size:1.12em}
a{color:#0969da;word-break:break-word}
code{font-family:'Cascadia Mono',Consolas,'Roboto Mono',monospace;font-size:.9em;background:var(--code);padding:.1em .35em;border-radius:5px}
pre{background:var(--code);border:1px solid var(--line);border-radius:10px;padding:12px 14px;overflow:auto;white-space:pre-wrap;word-break:break-word;break-inside:avoid-page}
pre code{background:none;padding:0;font-size:13px;line-height:1.5}
pre .lang{font-size:12px;color:var(--muted);margin-bottom:6px}
blockquote{margin:.6em 0;padding:.1em 1em;border-left:4px solid var(--line);color:#424a53}
table{border-collapse:collapse;margin:.8em 0;display:block;overflow:auto;max-width:100%}
th,td{border:1px solid var(--line);padding:6px 10px;text-align:left;vertical-align:top}
th{background:#f6f8fa}
ul,ol{padding-left:1.6em;margin:.5em 0}
li{margin:.2em 0}
hr{border:0;border-top:1px solid var(--line);margin:1.2em 0}
footer{max-width:860px;margin:0 auto;padding:12px 20px 40px;color:var(--muted);font-size:12px}
@media print{body{font-size:12.5px}header{padding-top:0}a{color:inherit}footer{display:none}}
"""
}
