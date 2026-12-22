using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Swiftlet
{
    /// <summary>
    /// Built-in ad and tracker blocker. Requests to known ad/tracker domains are stopped before they leave
    /// the browser (domain lists from Peter Lowe's list and AdGuard DNS filter, updated every few days),
    /// and leftover ad boxes are hidden with a small stylesheet. Sites can be allowed one by one.
    /// </summary>
    static class AdBlock
    {
        public class ListInfo { public string Id, Name, Url; public bool Hosts; }

        public static readonly ListInfo[] Lists =
        {
            new ListInfo { Id = "adguard", Name = "AdGuard DNS filter (ads and trackers)", Url = "https://adguardteam.github.io/AdGuardSDNSFilter/Filters/filter.txt" },
            new ListInfo { Id = "pgl", Name = "Peter Lowe's ad and tracking server list", Url = "https://pgl.yoyo.org/adservers/serverlist.php?hostformat=hosts&showintro=0&mimetype=plaintext", Hosts = true },
        };

        // works before the first download finishes (and offline)
        static readonly string[] Seed =
        {
            "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com", "googletagservices.com",
            "adnxs.com", "taboola.com", "outbrain.com", "criteo.com", "criteo.net", "amazon-adsystem.com", "scorecardresearch.com",
            "adsrvr.org", "pubmatic.com", "rubiconproject.com", "openx.net", "moatads.com", "quantserve.com", "adform.net",
            "smartadserver.com", "casalemedia.com", "yieldmo.com", "sharethrough.com", "teads.tv", "popads.net", "propellerads.com",
            "adcash.com", "exoclick.com", "mgid.com", "revcontent.com", "zedo.com", "media.net", "adroll.com", "bidswitch.net",
            "contextweb.com", "indexww.com", "lijit.com", "sovrn.com", "33across.com", "gumgum.com", "triplelift.com", "onetag-sys.com",
            "adsafeprotected.com", "doubleverify.com", "imasdk.googleapis.com", "popcash.net", "juicyads.com", "trafficjunky.net",
            "adskeeper.com", "admaven.com", "hilltopads.net", "clickadu.com", "a-ads.com", "coinzilla.com", "ad.plus", "adsterra.com",
        };

        static HashSet<string> blocked = new HashSet<string>(Seed, StringComparer.OrdinalIgnoreCase);
        static HashSet<string> exceptions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static string Dir => Path.Combine(AppEnv.DataDir, "adblock");
        public static int DomainCount => blocked.Count;
        public static DateTime LastUpdate => Lists.Select(l => Path.Combine(Dir, l.Id + ".txt")).Where(File.Exists)
            .Select(File.GetLastWriteTime).DefaultIfEmpty(DateTime.MinValue).Max();
        public static string Status = "";
        public static event Action Changed;
        static bool updating;

        /// <summary>Loads the saved lists, then refreshes them in the background if they're old.</summary>
        public static void Start()
        {
            Task.Run(() =>
            {
                Rebuild();
                if ((DateTime.Now - LastUpdate).TotalDays > 4) _ = UpdateAsync();
            });
        }

        static void Rebuild()
        {
            var set = new HashSet<string>(Seed, StringComparer.OrdinalIgnoreCase);
            var allow = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var l in Lists)
            {
                string f = Path.Combine(Dir, l.Id + ".txt");
                if (!File.Exists(f)) continue;
                try { Parse(File.ReadLines(f), set, allow); } catch { }
            }
            blocked = set;
            exceptions = allow;
            Status = "Blocking " + set.Count.ToString("N0") + " ad and tracker domains";
            Changed?.Invoke();
        }

        static void Parse(IEnumerable<string> lines, HashSet<string> set, HashSet<string> allow)
        {
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '!' || line[0] == '#' || line[0] == '[') continue;
                if (line.StartsWith("@@||"))
                {
                    string d = Domain(line.Substring(4));
                    if (d != null) allow.Add(d);
                    continue;
                }
                if (line.StartsWith("||"))
                {
                    if (line.IndexOf('$') >= 0) continue;         // rules with options: skip, too specific
                    string d = Domain(line.Substring(2));
                    if (d != null) set.Add(d);
                    continue;
                }
                // hosts format: "127.0.0.1 ads.example.com"
                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && (parts[0] == "0.0.0.0" || parts[0] == "127.0.0.1"))
                {
                    string d = parts[1].ToLowerInvariant();
                    if (d != "localhost" && d.IndexOf('.') >= 0) set.Add(d);
                }
            }
        }

        static string Domain(string s)
        {
            int end = s.IndexOfAny(new[] { '^', '/', '|', '*' });
            if (end >= 0) s = s.Substring(0, end);
            s = s.ToLowerInvariant();
            return s.Length > 3 && s.IndexOf('.') >= 0 && s.IndexOf(' ') < 0 ? s : null;
        }

        public static async Task UpdateAsync()
        {
            if (updating) return;
            updating = true;
            Status = "Updating filter lists…";
            Changed?.Invoke();
            int ok = 0;
            try
            {
                Directory.CreateDirectory(Dir);
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Swiftlet/" + Updater.CurrentVersion);
                    foreach (var l in Lists)
                    {
                        try
                        {
                            string text = await http.GetStringAsync(l.Url).ConfigureAwait(false);
                            if (text.Length < 1000) continue; // an error page, not a list
                            File.WriteAllText(Path.Combine(Dir, l.Id + ".txt"), text, Encoding.UTF8);
                            ok++;
                        }
                        catch { }
                    }
                }
            }
            catch { }
            finally { updating = false; }
            Rebuild();
            if (ok == 0) { Status = "Couldn't update the lists (offline?). " + Status; Changed?.Invoke(); }
        }

        /// <summary>True if a request to this host should be stopped.</summary>
        public static bool IsBlocked(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            var b = blocked; var a = exceptions;
            string h = host;
            while (true)
            {
                if (a.Count > 0 && a.Contains(h)) return false;
                if (b.Contains(h)) return true;
                int dot = h.IndexOf('.');
                if (dot < 0 || h.IndexOf('.', dot + 1) < 0) return false; // stop at "example.com"
                h = h.Substring(dot + 1);
            }
        }

        public static string SiteOf(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
            string h = u.Host.ToLowerInvariant();
            return h.StartsWith("www.") ? h.Substring(4) : h;
        }

        static List<string> allowFrom;
        static HashSet<string> allowSet = new HashSet<string>();

        public static bool AllowedOn(string site)
        {
            if (string.IsNullOrEmpty(site)) return true;
            var list = AppSettings.Current.AdBlockAllowSites;
            if (list == null || list.Count == 0) return false;
            if (!ReferenceEquals(list, allowFrom))
            {
                allowSet = new HashSet<string>(list.Where(s => !string.IsNullOrEmpty(s)), StringComparer.OrdinalIgnoreCase);
                allowFrom = list;
            }
            // the site itself or a parent domain of it ("news.example.com" is allowed when "example.com" is)
            string h = site;
            while (true)
            {
                if (allowSet.Contains(h)) return true;
                int dot = h.IndexOf('.');
                if (dot < 0) return false;
                h = h.Substring(dot + 1);
            }
        }

        /// <summary>"https://user@Ads.Example.com:8080/x?y" → "ads.example.com" (null if it isn't a web address).
        /// Faster than building a Uri for every request the page makes.</summary>
        public static string HostOf(string uri)
        {
            if (uri == null || !uri.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return null;
            int s = uri.IndexOf("://", StringComparison.Ordinal);
            if (s < 0 || s > 5) return null;
            s += 3;
            int e = s;
            while (e < uri.Length && uri[e] != '/' && uri[e] != '?' && uri[e] != '#') e++;
            if (e == s) return null;
            int at = uri.LastIndexOf('@', e - 1, e - s);
            if (at >= 0) s = at + 1;
            if (s < uri.Length && uri[s] == '[') return null; // IPv6 address: never on the lists
            int colon = uri.IndexOf(':', s, e - s);
            if (colon >= 0) e = colon;
            if (e <= s) return null;
            return uri.Substring(s, e - s).ToLowerInvariant();
        }

        public static void SetAllowed(string site, bool allowed)
        {
            if (string.IsNullOrEmpty(site)) return;
            var st = AppSettings.Current;
            var list = st.AdBlockAllowSites ?? new List<string>();
            list.RemoveAll(s => s == site);
            if (allowed) list.Add(site);
            st.AdBlockAllowSites = list.OrderBy(s => s).ToList();
            AppSettings.Save();
        }

        public static long TotalBlocked;

        // ---------------------------------------------------------------- hiding leftover ad boxes

        public static string Script()
        {
            var st = AppSettings.Current;
            var cfg = new JavaScriptSerializer().Serialize(new
            {
                on = st.AdBlockEnabled,
                allow = st.AdBlockAllowSites ?? new List<string>(),
                hide = st.AdBlockHidden ?? new Dictionary<string, List<string>>()
            });
            return "(" + CosmeticBody + ")(" + cfg + ");";
        }

        /// <summary>Remembers an element the user hid with "Block element…" on a site.</summary>
        public static void AddHideRule(string site, string selector)
        {
            if (string.IsNullOrEmpty(site) || string.IsNullOrWhiteSpace(selector) || selector.Length > 500) return;
            var st = AppSettings.Current;
            var map = st.AdBlockHidden ?? new Dictionary<string, List<string>>();
            if (!map.TryGetValue(site, out var list)) map[site] = list = new List<string>();
            if (!list.Contains(selector)) list.Add(selector);
            st.AdBlockHidden = map;
            AppSettings.Save();
        }

        public static int HiddenCount => (AppSettings.Current.AdBlockHidden ?? new Dictionary<string, List<string>>()).Sum(kv => kv.Value.Count);

        const string CosmeticBody = @"function (cfg) {
  if (!/^https?:$/.test(location.protocol)) return;
  var h = location.hostname.replace(/^www\./, '');
  var allowed = cfg.allow.some(function (s) { return h === s || h.endsWith('.' + s); });
  var css = '';
  if (cfg.on && !allowed) css += 'ins.adsbygoogle, .adsbygoogle, [id^=""google_ads_iframe""], [id^=""div-gpt-ad""], div[id^=""dfp-ad""],' +
    'iframe[src*=""doubleclick.net""], iframe[src*=""googlesyndication.com""], iframe[src*=""amazon-adsystem.com""],' +
    'a[href*=""doubleclick.net/""], [data-ad-slot], [data-google-query-id], .taboola, [id^=""taboola-""], .OUTBRAIN, [data-widget-id][class*=""outbrain""],' +
    '.trc_rbox_container, amp-ad, amp-embed[type=""taboola""] { display: none !important; }';
  // elements hidden with Block element… on this site
  Object.keys(cfg.hide || {}).forEach(function (site) {
    if (h === site || h.endsWith('.' + site)) cfg.hide[site].forEach(function (sel) { css += sel + ' { display: none !important; }'; });
  });
  if (!css) return;
  function add() {
    var s = document.createElement('style'); s.textContent = css;
    (document.head || document.documentElement).appendChild(s);
  }
  if (document.documentElement) add(); else document.addEventListener('DOMContentLoaded', add);
}";

        /// <summary>Block element…: highlight what's under the mouse, click to hide it on this site for good, Esc to cancel.</summary>
        public const string PickerScript = @"(function () {
  if (window.__swPick) return; window.__swPick = true;
  var box = document.createElement('div'), tip = document.createElement('div'), cur = null;
  box.style.cssText = 'position:fixed;z-index:2147483646;pointer-events:none;background:rgba(66,133,244,.25);outline:2px solid #4285f4;border-radius:3px;transition:all .05s';
  tip.style.cssText = 'position:fixed;z-index:2147483647;top:12px;left:50%;transform:translateX(-50%);padding:8px 16px;border-radius:18px;' +
    'background:#202124;color:#fff;font:500 13px Segoe UI,sans-serif;box-shadow:0 4px 16px rgba(0,0,0,.35);pointer-events:none';
  tip.textContent = 'Click the part of the page to hide · Esc to cancel';
  document.documentElement.appendChild(box); document.documentElement.appendChild(tip);
  function sel(el) {
    var parts = [];
    for (var n = el; n && n.nodeType === 1 && n !== document.body && parts.length < 5; n = n.parentElement) {
      if (n.id && /^[A-Za-z][\w-]*$/.test(n.id)) { parts.unshift('#' + n.id); break; }
      var p = n.tagName.toLowerCase();
      var cls = Array.prototype.filter.call(n.classList, function (c) { return /^[A-Za-z][\w-]*$/.test(c); }).slice(0, 2);
      if (cls.length) p += '.' + cls.join('.');
      var sib = n.parentElement ? Array.prototype.filter.call(n.parentElement.children, function (c) { return c.tagName === n.tagName; }) : [];
      if (sib.length > 1 && !cls.length) p += ':nth-of-type(' + (sib.indexOf(n) + 1) + ')';
      parts.unshift(p);
    }
    return parts.join(' > ');
  }
  function move(e) {
    var el = document.elementFromPoint(e.clientX, e.clientY);
    if (!el || el === box || el === tip || el === document.documentElement || el === document.body) return;
    cur = el; var r = el.getBoundingClientRect();
    box.style.left = r.left + 'px'; box.style.top = r.top + 'px'; box.style.width = r.width + 'px'; box.style.height = r.height + 'px';
  }
  function stop() {
    document.removeEventListener('mousemove', move, true); document.removeEventListener('click', click, true);
    document.removeEventListener('keydown', key, true); box.remove(); tip.remove(); window.__swPick = false;
  }
  function click(e) {
    e.preventDefault(); e.stopPropagation();
    if (cur) {
      var s = sel(cur);
      document.querySelectorAll(s).forEach(function (n) { n.style.setProperty('display', 'none', 'important'); });
      try { window.chrome.webview.postMessage({ cmd: 'adblock.hide', selector: s }); } catch (x) {}
    }
    stop();
  }
  function key(e) { if (e.key === 'Escape') { e.preventDefault(); stop(); } }
  document.addEventListener('mousemove', move, true); document.addEventListener('click', click, true); document.addEventListener('keydown', key, true);
})();";
    }
}
