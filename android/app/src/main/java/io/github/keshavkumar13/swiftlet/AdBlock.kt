package io.github.keshavkumar13.swiftlet

import android.content.Context
import java.io.File

/**
 * Ad and tracker blocker: requests to known ad/tracker domains never leave the phone
 * (same lists as Windows Swiftlet: AdGuard DNS filter and Peter Lowe's list, refreshed every few days),
 * and a small stylesheet hides the empty ad boxes. Sites can be allowed one by one.
 */
object AdBlock {
    private class ListInfo(val id: String, val url: String)

    private val lists = listOf(
        ListInfo("adguard", "https://adguardteam.github.io/AdGuardSDNSFilter/Filters/filter.txt"),
        ListInfo("pgl", "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=hosts&showintro=0&mimetype=plaintext"),
    )

    // works before the first download (and offline)
    private val seed = listOf(
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com", "googletagservices.com",
        "adnxs.com", "taboola.com", "outbrain.com", "criteo.com", "criteo.net", "amazon-adsystem.com", "scorecardresearch.com",
        "adsrvr.org", "pubmatic.com", "rubiconproject.com", "openx.net", "moatads.com", "quantserve.com", "adform.net",
        "smartadserver.com", "casalemedia.com", "yieldmo.com", "sharethrough.com", "teads.tv", "popads.net", "propellerads.com",
        "adcash.com", "exoclick.com", "mgid.com", "revcontent.com", "zedo.com", "media.net", "adroll.com", "bidswitch.net",
        "contextweb.com", "indexww.com", "lijit.com", "sovrn.com", "33across.com", "gumgum.com", "triplelift.com", "onetag-sys.com",
        "adsafeprotected.com", "doubleverify.com", "popcash.net", "juicyads.com", "trafficjunky.net",
        "adskeeper.com", "admaven.com", "hilltopads.net", "clickadu.com", "a-ads.com", "coinzilla.com", "ad.plus", "adsterra.com",
    )

    /** The setting, kept here so the page engine's threads don't read the settings file for every request. */
    @Volatile var enabled = true
    @Volatile private var blocked: Set<String> = HashSet(seed)
    @Volatile private var exceptions: Set<String> = emptySet()
    @Volatile var domainCount = seed.size
        private set
    private lateinit var dir: File

    fun start(ctx: Context) {
        dir = File(ctx.filesDir, "adblock").apply { mkdirs() }
        Work.bg {
            rebuild()
            val newest = lists.map { File(dir, it.id + ".txt") }.filter { it.exists() }.maxOfOrNull { it.lastModified() } ?: 0L
            if (System.currentTimeMillis() - newest > 4L * 24 * 3600 * 1000) update()
        }
    }

    private fun rebuild() {
        val set = HashSet<String>(seed)
        val allow = HashSet<String>()
        for (l in lists) {
            val f = File(dir, l.id + ".txt")
            if (!f.exists()) continue
            try { f.forEachLine { parse(it, set, allow) } } catch (_: Exception) { }
        }
        blocked = set
        exceptions = allow
        domainCount = set.size
    }

    private fun parse(raw: String, set: MutableSet<String>, allow: MutableSet<String>) {
        val line = raw.trim()
        if (line.isEmpty() || line[0] == '!' || line[0] == '#' || line[0] == '[') return
        if (line.startsWith("@@||")) { domain(line.substring(4))?.let { allow.add(it) }; return }
        if (line.startsWith("||")) {
            if (line.indexOf('$') >= 0) return
            domain(line.substring(2))?.let { set.add(it) }
            return
        }
        val parts = line.split(' ', '\t').filter { it.isNotEmpty() }
        if (parts.size >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1")) {
            val d = parts[1].lowercase()
            if (d != "localhost" && d.contains('.')) set.add(d)
        }
    }

    private fun domain(s0: String): String? {
        var s = s0
        val end = s.indexOfAny(charArrayOf('^', '/', '|', '*'))
        if (end >= 0) s = s.substring(0, end)
        s = s.lowercase()
        return if (s.length > 3 && s.contains('.') && !s.contains(' ')) s else null
    }

    fun update() {
        var ok = 0
        for (l in lists) {
            try {
                val r = Net.get(l.url, 60000)
                if (r.code == 200 && r.body.length > 1000) { File(dir, l.id + ".txt").writeText(r.body); ok++ }
            } catch (_: Exception) { }
        }
        if (ok > 0) rebuild()
    }

    /** Is this host (or a parent domain of it) a known ad or tracker server? */
    fun isBlocked(host0: String?): Boolean {
        var host = host0?.lowercase() ?: return false
        val b = blocked
        val ex = exceptions
        while (true) {
            if (ex.contains(host)) return false
            if (b.contains(host)) return true
            val dot = host.indexOf('.')
            if (dot < 0 || host.indexOf('.', dot + 1) < 0) return false
            host = host.substring(dot + 1)
        }
    }

    /** "news.example.co.uk" → "example.co.uk" (roughly: the part a person would call the site). */
    fun siteOf(host: String?): String? {
        val h = host?.lowercase()?.removePrefix("www.") ?: return null
        val parts = h.split('.')
        if (parts.size <= 2) return h
        val sld = parts[parts.size - 2]
        val twoPart = sld.length <= 3 && parts.last().length == 2 // co.uk, com.au, co.in
        return parts.takeLast(if (twoPart && parts.size >= 3) 3 else 2).joinToString(".")
    }

    fun allowedOn(site: String?) = site != null && Prefs.adAllowSites.contains(site)

    fun setAllowed(site: String, allowed: Boolean) {
        val s = Prefs.adAllowSites.toMutableSet()
        if (allowed) s.add(site) else s.remove(site)
        Prefs.adAllowSites = s
    }

    /** Hides the empty boxes ads leave behind. */
    fun cosmeticScript(): String = """
(function (allow) {
  if (window.top !== window || !/^https?:$/.test(location.protocol)) return;
  var h = location.hostname.replace(/^www\./, '');
  if (allow.some(function (s) { return h === s || h.endsWith('.' + s); })) return;
  var css = 'ins.adsbygoogle, .adsbygoogle, [id^="google_ads_iframe"], [id^="div-gpt-ad"], div[id^="dfp-ad"],' +
    'iframe[src*="doubleclick.net"], iframe[src*="googlesyndication.com"], iframe[src*="amazon-adsystem.com"],' +
    '[data-ad-slot], [data-google-query-id], .taboola, [id^="taboola-"], .OUTBRAIN, .trc_rbox_container, amp-ad { display: none !important; }';
  function add() {
    var root = document.head || document.documentElement;
    if (!root) { setTimeout(add, 50); return; }
    var s = document.createElement('style');
    s.textContent = css;
    root.appendChild(s);
  }
  add();
})(""".trimIndent() + org.json.JSONArray(Prefs.adAllowSites.toList()).toString() + ");"
}
