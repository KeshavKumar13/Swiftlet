package io.github.keshavkumar13.swiftlet

import android.text.Html
import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener
import java.net.URLEncoder
import java.util.Locale

/**
 * Translation to English, like Windows Swiftlet: Microsoft's translator (the one Edge uses) first,
 * Google's if that fails. Free, no account. Call from a background thread.
 */
object Translator {
    class Result(val texts: List<String?>, val lang: String)

    private var token: String? = null
    private var tokenAt = 0L
    private var msDownAt = 0L

    fun translate(texts: List<String>, html: Boolean, to: String = "en"): Result {
        if (texts.isEmpty()) return Result(emptyList(), "")
        var first: Exception? = null
        if (System.currentTimeMillis() - msDownAt > 10 * 60 * 1000) {
            try { return microsoft(texts, html, to) } catch (e: Exception) { first = e; msDownAt = System.currentTimeMillis() }
        }
        try { return google(texts, html, to) } catch (e: Exception) {
            if (first == null) try { return microsoft(texts, html, to) } catch (_: Exception) { }
            throw Exception("Check your internet connection and try again.")
        }
    }

    @Synchronized
    private fun token(fresh: Boolean): String {
        val t = token
        if (!fresh && t != null && System.currentTimeMillis() - tokenAt < 8 * 60 * 1000) return t
        val r = Net.get("https://edge.microsoft.com/translate/auth")
        val v = r.body.trim().trim('"')
        if (r.code != 200 || v.length < 40 || v.contains('<') || v.contains(' ')) throw Exception("no translator token")
        token = v
        tokenAt = System.currentTimeMillis()
        return v
    }

    private val msEndpoints = listOf(
        "https://api-edge.cognitivetranslator.com/translate",
        "https://api.cognitive.microsofttranslator.com/translate",
    )

    private fun microsoft(texts: List<String>, html: Boolean, to: String): Result {
        val all = mutableListOf<String?>()
        val langs = mutableMapOf<String, Int>()
        for (chunk in chunks(texts, 100, 40000)) {
            val body = JSONArray().apply { chunk.forEach { put(JSONObject().put("Text", it)) } }.toString()
            var arr: JSONArray? = null
            var last: Exception? = null
            for (ep in msEndpoints) {
                for (attempt in 0..1) {
                    try {
                        val url = ep + "?from=&to=" + to + "&api-version=3.0&includeSentenceLength=false" + (if (html) "&textType=html" else "")
                        val r = Net.request(url, "POST", body, "application/json; charset=UTF-8",
                            mapOf("Authorization" to "Bearer " + token(attempt > 0)))
                        if (r.code == 401 && attempt == 0) continue
                        if (r.code !in 200..299) throw Exception("Microsoft translator: " + r.code)
                        val a = JSONArray(r.body)
                        if (a.length() != chunk.size) throw Exception("Microsoft translator: unexpected answer")
                        arr = a
                        break
                    } catch (e: Exception) { last = e; break }
                }
                if (arr != null) break
            }
            val result = arr ?: throw (last ?: Exception("Microsoft translator didn't answer"))
            for (i in 0 until result.length()) {
                val o = result.optJSONObject(i)
                val tr = o?.optJSONArray("translations")?.optJSONObject(0)?.optString("text")
                val lang = o?.optJSONObject("detectedLanguage")?.optString("language")
                if (!lang.isNullOrEmpty()) langs[lang] = (langs[lang] ?: 0) + 1
                all.add(tr)
            }
        }
        return Result(all, mostCommon(langs))
    }

    private fun google(texts: List<String>, html: Boolean, to: String): Result {
        val all = mutableListOf<String?>()
        val langs = mutableMapOf<String, Int>()
        for (chunk in chunks(texts, 60, 12000)) {
            val url = "https://translate.googleapis.com/translate_a/t?client=gtx&sl=auto&tl=$to&format=" + (if (html) "html" else "text")
            val body = chunk.joinToString("&") { "q=" + URLEncoder.encode(it, "UTF-8") }
            val r = Net.request(url, "POST", body, "application/x-www-form-urlencoded; charset=UTF-8")
            if (r.code !in 200..299) throw Exception("Google translator: " + r.code)
            val parsed = JSONTokener(r.body).nextValue()
            val items = mutableListOf<Any?>()
            if (parsed is JSONArray) {
                if (chunk.size == 1 && parsed.length() >= 1 && parsed.opt(0) is String) items.add(parsed)
                else for (i in 0 until parsed.length()) items.add(parsed.opt(i))
            } else items.add(parsed)
            if (items.size != chunk.size) throw Exception("Google translator: unexpected answer")
            for (it in items) {
                var tr: String? = null
                var lang: String? = null
                if (it is String) tr = it
                else if (it is JSONArray && it.length() > 0) { tr = it.optString(0, ""); if (it.length() > 1) lang = it.optString(1, "") }
                if (tr != null && !html) tr = decode(tr)
                if (!lang.isNullOrEmpty()) langs[lang] = (langs[lang] ?: 0) + 1
                all.add(tr)
            }
        }
        return Result(all, mostCommon(langs))
    }

    private fun chunks(texts: List<String>, maxItems: Int, maxChars: Int): List<List<String>> {
        val out = mutableListOf<List<String>>()
        var cur = mutableListOf<String>()
        var chars = 0
        for (t in texts) {
            if (cur.isNotEmpty() && (cur.size >= maxItems || chars + t.length > maxChars)) { out.add(cur); cur = mutableListOf(); chars = 0 }
            cur.add(t); chars += t.length
        }
        if (cur.isNotEmpty()) out.add(cur)
        return out
    }

    private fun mostCommon(langs: Map<String, Int>): String {
        if (langs.isEmpty()) return ""
        return langs.filterKeys { !it.startsWith("en", true) }.maxByOrNull { it.value }?.key
            ?: langs.maxByOrNull { it.value }!!.key
    }

    fun languageName(code: String?): String {
        if (code.isNullOrEmpty()) return ""
        return try {
            val n = Locale.forLanguageTag(if (code.equals("iw", true)) "he" else code).getDisplayLanguage(Locale.ENGLISH)
            if (n.isNullOrEmpty() || n.equals(code, true)) code else n
        } catch (_: Exception) { code }
    }

    private val piece = Regex("(\\s*)<b\\s+id\\s*=\\s*[\"']?(\\d+)[\"']?\\s*>([\\s\\S]*?)</b\\s*>", RegexOption.IGNORE_CASE)
    private val tag = Regex("<[^>]+>")

    @Suppress("DEPRECATION")
    private fun decode(s: String): String = Html.fromHtml(s.replace("\n", "<br>")).toString()

    /** Splits a translated paragraph back into its <b id=N> pieces (same as Windows Swiftlet). */
    fun splitPieces(original: String, translated: String?): JSONArray {
        val count = piece.findAll(original).count().coerceAtLeast(1)
        val res = arrayOfNulls<String>(count)
        if (translated != null) {
            var found = 0
            for (m in piece.findAll(translated)) {
                val id = m.groupValues[2].toIntOrNull() ?: continue
                if (id < 0 || id >= count) continue
                val inner = decode(tag.replace(m.groupValues[3], ""))
                val lead = if (m.groupValues[1].isNotEmpty()) " " else ""
                res[id] = if (res[id] == null) lead + inner else res[id] + " " + inner
                found++
            }
            if (found == 0) {
                res[0] = decode(tag.replace(translated, "")).trim()
                for (i in 1 until count) res[i] = ""
            }
        }
        val a = JSONArray()
        for (r in res) a.put(r ?: JSONObject.NULL)
        return a
    }
}
