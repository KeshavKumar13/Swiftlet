using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;

namespace Swiftlet
{
    /// <summary>One extension we installed (kept in extensions.tsv so we can restore it).</summary>
    class ExtRecord
    {
        public string Key;      // e.g. "chrome-<id>", "firefox-<slug>", "local-<hash>"
        public string Folder;   // unpacked extension folder (contains manifest.json)
        public string Id;       // extension id assigned by the engine
        public string Source;   // human readable source
        public bool Enabled = true;
    }

    /// <summary>What the UI needs to show an extension.</summary>
    class ExtInfo
    {
        public string Id, Name, Folder, PopupPath, OptionsPath, Source;
        public bool Enabled;
        public Image Icon;
        public string Url(string path) => "chrome-extension://" + Id + "/" + path.TrimStart('/');
    }

    class ExtensionManager
    {
        readonly string root = Path.Combine(AppEnv.DataDir, "Extensions");
        readonly string registryFile = Path.Combine(AppEnv.DataDir, "extensions.tsv");
        readonly List<ExtRecord> records = new List<ExtRecord>();
        // Profile of any open tab. Never cache it: the tab it came from may be closed later.
        Func<CoreWebView2Profile> profileSource;
        CoreWebView2Profile profile
        {
            get { try { return profileSource?.Invoke(); } catch (ObjectDisposedException) { return null; } catch (InvalidOperationException) { return null; } }
        }
        string browserVersion = "130.0.0.0";

        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly HttpClient http = CreateHttp();

        public bool Ready => profile != null;

        static HttpClient CreateHttp()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(3) };
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            return client;
        }

        // ------------------------------------------------------------------ startup

        public async Task InitAsync(CoreWebView2 core, Func<CoreWebView2Profile> source)
        {
            profileSource = source;
            var profile = core.Profile;
            try { browserVersion = core.Environment.BrowserVersionString; } catch { }
            Directory.CreateDirectory(root);
            LoadRecords();

            var loaded = await profile.GetBrowserExtensionsAsync();
            if (AppEnv.Migrated)
            {
                // data folder moved: the engine still points at the old extension folders, so register them again
                foreach (var e in loaded) { try { await e.RemoveAsync(); } catch { } }
                loaded = await profile.GetBrowserExtensionsAsync();
            }
            var byId = new Dictionary<string, CoreWebView2BrowserExtension>();
            foreach (var e in loaded) byId[e.Id] = e;

            bool changed = false;
            foreach (var rec in records.ToList())
            {
                if (!Directory.Exists(rec.Folder))
                {
                    records.Remove(rec);
                    changed = true;
                    if (rec.Id != null && byId.TryGetValue(rec.Id, out var gone))
                        try { await gone.RemoveAsync(); } catch { }
                    continue;
                }
                if (rec.Id != null && byId.ContainsKey(rec.Id)) continue; // engine already has it

                try
                {
                    var ext = await profile.AddBrowserExtensionAsync(rec.Folder);
                    if (ext.Id != rec.Id) { rec.Id = ext.Id; changed = true; }
                    if (!rec.Enabled) await ext.EnableAsync(false);
                }
                catch { /* keep the record; user can remove it from the menu */ }
            }
            if (changed) SaveRecords();
            CleanupOrphanFolders();
        }

        // ------------------------------------------------------------------ queries

        public bool IsInstalled(string kind, string id) => records.Exists(r => r.Key == StoreKey(kind, id));

        public async Task<List<ExtInfo>> ListAsync(int iconSize)
        {
            var result = new List<ExtInfo>();
            if (profile == null) return result;
            var loaded = await profile.GetBrowserExtensionsAsync();
            foreach (var ext in loaded)
            {
                // Only show extensions the user installed through Swiftlet; the engine also
                // reports Microsoft's own built-in helper extensions, which we hide.
                var rec = records.Find(r => r.Id == ext.Id);
                if (rec == null) continue;
                var info = new ExtInfo { Id = ext.Id, Name = ext.Name, Enabled = ext.IsEnabled };
                if (Directory.Exists(rec.Folder))
                {
                    info.Folder = rec.Folder;
                    info.Source = rec.Source;
                    try { ReadUiInfo(info, iconSize); } catch { }
                }
                if (string.IsNullOrEmpty(info.Name)) info.Name = ext.Id;
                result.Add(info);
            }
            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        static void ReadUiInfo(ExtInfo info, int iconSize)
        {
            var m = ReadManifest(info.Folder);
            info.PopupPath = Get(m, "action", "default_popup") as string
                          ?? Get(m, "browser_action", "default_popup") as string
                          ?? Get(m, "page_action", "default_popup") as string;
            if (string.IsNullOrWhiteSpace(info.PopupPath)) info.PopupPath = null;
            info.OptionsPath = Get(m, "options_ui", "page") as string ?? Get(m, "options_page") as string;
            if (string.IsNullOrWhiteSpace(info.OptionsPath)) info.OptionsPath = null;

            if (info.Name != null && info.Name.StartsWith("__MSG_"))
                info.Name = ResolveMessage(info.Folder, m, info.Name) ?? info.Name;

            string icon = PickIcon(Get(m, "action", "default_icon"))
                       ?? PickIcon(Get(m, "browser_action", "default_icon"))
                       ?? PickIcon(Get(m, "icons"));
            if (icon != null)
            {
                string p = Path.Combine(info.Folder, icon.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(p))
                {
                    using (var ms = new MemoryStream(File.ReadAllBytes(p)))
                    using (var img = Image.FromStream(ms))
                        info.Icon = new Bitmap(img, iconSize, iconSize);
                }
            }
        }

        static string PickIcon(object o)
        {
            if (o is string s) return s.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? null : s;
            if (!(o is Dictionary<string, object> d)) return null;
            string best = null; int bestScore = int.MaxValue;
            foreach (var kv in d)
            {
                if (!(kv.Value is string path) || path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
                int size; if (!int.TryParse(kv.Key, out size)) size = 32;
                int score = size >= 32 ? size - 32 : (32 - size) * 4; // prefer 32 or a bit larger
                if (score < bestScore) { bestScore = score; best = path; }
            }
            return best;
        }

        static string ResolveMessage(string folder, Dictionary<string, object> m, string name)
        {
            string key = name.Substring(6).TrimEnd('_');
            var locales = new List<string>();
            if (Get(m, "default_locale") is string def) locales.Add(def);
            locales.Add("en"); locales.Add("en_US");
            foreach (var loc in locales)
            {
                string file = Path.Combine(folder, "_locales", loc, "messages.json");
                if (!File.Exists(file)) continue;
                try
                {
                    var msgs = Json().DeserializeObject(StripJsonComments(File.ReadAllText(file))) as Dictionary<string, object>;
                    if (msgs == null) continue;
                    foreach (var kv in msgs)
                        if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase))
                            return Get(kv.Value, "message") as string;
                }
                catch { }
            }
            return null;
        }

        // ------------------------------------------------------------------ install

        /// <summary>kind = "chrome" | "edge" | "firefox"; id = extension id or Firefox slug.</summary>
        public async Task<string> InstallFromStoreAsync(string kind, string id)
        {
            EnsureReady();
            if (kind == "firefox") return await InstallFirefoxAsync(id);

            string major = browserVersion.Split('.')[0];
            string url = kind == "edge"
                ? "https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&prod=chromiumcrx&prodchannel=&x=id%3D" + id + "%26installsource%3Dondemand%26uc"
                : "https://clients2.google.com/service/update2/crx?response=redirect&prodversion=" + major + ".0.0.0&acceptformat=crx2,crx3&x=id%3D" + id + "%26installsource%3Dondemand%26uc";
            byte[] data = await DownloadAsync(url);
            return await InstallPackageAsync(data, StoreKey(kind, id),
                kind == "edge" ? "Edge Add-ons" : "Chrome Web Store", id, false);
        }

        async Task<string> InstallFirefoxAsync(string slug)
        {
            string fileUrl = null;
            try
            {
                string api = "https://addons.mozilla.org/api/v5/addons/addon/" + Uri.EscapeDataString(slug) + "/";
                var d = Json().DeserializeObject(await http.GetStringAsync(api));
                fileUrl = Get(d, "current_version", "file", "url") as string;
            }
            catch { }
            if (fileUrl == null)
                fileUrl = "https://addons.mozilla.org/firefox/downloads/latest/" + Uri.EscapeDataString(slug) + "/latest.xpi";
            byte[] data = await DownloadAsync(fileUrl);
            return await InstallPackageAsync(data, StoreKey("firefox", slug), "Firefox Add-ons", null, true);
        }

        public async Task<string> InstallFromFileAsync(string path)
        {
            EnsureReady();
            byte[] data = File.ReadAllBytes(path);
            bool xpi = path.EndsWith(".xpi", StringComparison.OrdinalIgnoreCase);
            return await InstallPackageAsync(data, "file-" + SafeName(Path.GetFileNameWithoutExtension(path)),
                "File: " + Path.GetFileName(path), null, xpi);
        }

        public async Task<string> LoadUnpackedAsync(string folder)
        {
            EnsureReady();
            if (!File.Exists(Path.Combine(folder, "manifest.json")))
                throw new InvalidDataException("That folder has no manifest.json, so it isn't an unpacked extension.");
            string key = "local-" + Hex(SHA256Bytes(Encoding.UTF8.GetBytes(folder.ToLowerInvariant()))).Substring(0, 16);
            await RemoveByKeyAsync(key, deleteFiles: false);
            var ext = await profile.AddBrowserExtensionAsync(folder);
            records.Add(new ExtRecord { Key = key, Folder = folder, Id = ext.Id, Source = "Unpacked folder", Enabled = true });
            SaveRecords();
            return ext.Name;
        }

        async Task<string> InstallPackageAsync(byte[] data, string key, string source, string expectedId, bool firefoxHint)
        {
            byte[] zip, publicKey = null;
            if (data.Length > 4 && data[0] == 'C' && data[1] == 'r' && data[2] == '2' && data[3] == '4')
                ParseCrx(data, expectedId, out zip, out publicKey);
            else if (data.Length > 4 && data[0] == 'P' && data[1] == 'K')
                zip = data;
            else
                throw new InvalidDataException("The download isn't an extension package (expected .crx, .xpi or .zip). The store may not offer this extension for this browser.");

            // Replace any previous version of the same extension.
            await RemoveByKeyAsync(key, deleteFiles: false);
            string folder = Path.Combine(root, SafeName(key));
            await DeleteDirAsync(folder);
            Directory.CreateDirectory(folder);

            string tmp = Path.Combine(Path.GetTempPath(), "swiftlet-" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                File.WriteAllBytes(tmp, zip);
                ZipFile.ExtractToDirectory(tmp, folder);
            }
            finally { try { File.Delete(tmp); } catch { } }

            string extRoot = FindManifestRoot(folder);
            foreach (var junk in new[] { "_metadata", "__MACOSX" })
            {
                string p = Path.Combine(extRoot, junk);
                if (Directory.Exists(p)) Directory.Delete(p, true);
            }

            int manifestVersion = PatchManifest(extRoot, publicKey, firefoxHint, out bool firefox);

            CoreWebView2BrowserExtension ext;
            try
            {
                ext = await profile.AddBrowserExtensionAsync(extRoot);
            }
            catch (Exception ex)
            {
                try { Directory.Delete(folder, true); } catch { }
                throw new Exception(FailMessage(ex, manifestVersion, firefox), ex);
            }

            records.Add(new ExtRecord { Key = key, Folder = extRoot, Id = ext.Id, Source = source, Enabled = true });
            SaveRecords();
            string name = ext.Name;
            if (name != null && name.StartsWith("__MSG_"))
            {
                try { name = ResolveMessage(extRoot, ReadManifest(extRoot), name) ?? name; } catch { }
            }
            return name;
        }

        static string FailMessage(Exception ex, int manifestVersion, bool firefox)
        {
            var sb = new StringBuilder(ex.Message);
            if (manifestVersion < 3)
                sb.Append("\n\nThis is an older Manifest V2 extension. Chromium-based engines have dropped Manifest V2, " +
                          "so look for a newer (Manifest V3) version of it, e.g. \"uBlock Origin Lite\" instead of \"uBlock Origin\".");
            else if (firefox)
                sb.Append("\n\nThis is a Firefox add-on. Swiftlet converts most of them, but some use Firefox-only features that Chromium can't run. " +
                          "Try the same extension from the Chrome Web Store if it exists there.");
            return sb.ToString();
        }

        static async Task<byte[]> DownloadAsync(string url)
        {
            using (var resp = await http.GetAsync(url))
            {
                if (!resp.IsSuccessStatusCode)
                    throw new Exception("Download failed (" + (int)resp.StatusCode + " " + resp.ReasonPhrase + ").");
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length == 0)
                    throw new Exception("The store returned an empty file. The extension may have been removed or isn't offered for this browser.");
                return bytes;
            }
        }

        static string FindManifestRoot(string folder)
        {
            if (File.Exists(Path.Combine(folder, "manifest.json"))) return folder;
            var dirs = Directory.GetDirectories(folder);
            if (dirs.Length == 1 && File.Exists(Path.Combine(dirs[0], "manifest.json"))) return dirs[0];
            throw new InvalidDataException("No manifest.json found in the package.");
        }

        // ------------------------------------------------------------------ manage

        public async Task SetEnabledAsync(string id, bool enabled)
        {
            EnsureReady();
            var ext = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);
            if (ext != null) await ext.EnableAsync(enabled);
            var rec = records.Find(r => r.Id == id);
            if (rec != null) { rec.Enabled = enabled; SaveRecords(); }
        }

        public async Task RemoveAsync(string id)
        {
            EnsureReady();
            var ext = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == id);
            if (ext != null) await ext.RemoveAsync();
            var rec = records.Find(r => r.Id == id);
            if (rec != null)
            {
                records.Remove(rec);
                SaveRecords();
                string top = TopDirUnderRoot(rec.Folder);
                if (top != null) { try { await DeleteDirAsync(top); } catch { /* cleaned on next start */ } }
            }
        }

        async Task RemoveByKeyAsync(string key, bool deleteFiles)
        {
            var rec = records.Find(r => r.Key == key);
            if (rec == null) return;
            var ext = (await profile.GetBrowserExtensionsAsync()).FirstOrDefault(e => e.Id == rec.Id);
            if (ext != null) { try { await ext.RemoveAsync(); } catch { } }
            records.Remove(rec);
            SaveRecords();
            if (deleteFiles)
            {
                string top = TopDirUnderRoot(rec.Folder);
                if (top != null) await DeleteDirAsync(top);
            }
        }

        string TopDirUnderRoot(string folder)
        {
            string full = Path.GetFullPath(folder);
            string r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(r, StringComparison.OrdinalIgnoreCase)) return null; // user's own folder: never delete
            string rest = full.Substring(r.Length);
            int slash = rest.IndexOf(Path.DirectorySeparatorChar);
            return Path.Combine(root, slash < 0 ? rest : rest.Substring(0, slash));
        }

        static async Task DeleteDirAsync(string dir)
        {
            for (int i = 0; i < 6 && Directory.Exists(dir); i++)
            {
                try { Directory.Delete(dir, true); return; }
                catch (IOException) { await Task.Delay(300); }
                catch (UnauthorizedAccessException) { await Task.Delay(300); }
            }
            if (Directory.Exists(dir))
            {
                // Still locked by the engine: move it aside and clean it up on next start.
                Directory.Move(dir, dir + ".old-" + DateTime.Now.Ticks);
            }
        }

        void CleanupOrphanFolders()
        {
            try
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var r in records) { var top = TopDirUnderRoot(r.Folder); if (top != null) used.Add(Path.GetFullPath(top)); }
                foreach (var dir in Directory.GetDirectories(root))
                    if (!used.Contains(Path.GetFullPath(dir)))
                        try { Directory.Delete(dir, true); } catch { }
            }
            catch { }
        }

        void EnsureReady()
        {
            if (profile == null) throw new InvalidOperationException("The browser engine is still starting. Try again in a moment.");
        }

        // ------------------------------------------------------------------ registry file

        void LoadRecords()
        {
            records.Clear();
            if (!File.Exists(registryFile)) return;
            foreach (var line in File.ReadAllLines(registryFile))
            {
                var p = line.Split('\t');
                if (p.Length < 5) continue;
                string folder = p[1];
                if (folder.StartsWith(AppEnv.OldDataDir, StringComparison.OrdinalIgnoreCase))
                    folder = AppEnv.DataDir + folder.Substring(AppEnv.OldDataDir.Length);
                records.Add(new ExtRecord { Key = p[0], Folder = folder, Id = p[2].Length == 0 ? null : p[2], Source = p[3], Enabled = p[4] != "0" });
            }
        }

        void SaveRecords()
        {
            Directory.CreateDirectory(AppEnv.DataDir);
            File.WriteAllLines(registryFile, records.Select(r =>
                string.Join("\t", Clean(r.Key), Clean(r.Folder), Clean(r.Id), Clean(r.Source), r.Enabled ? "1" : "0")), Utf8);
        }

        static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        // ------------------------------------------------------------------ store URLs

        public static string StoreKey(string kind, string id) => kind + "-" + (kind == "firefox" ? SafeName(id) : id);

        static readonly Regex[] ChromePatterns =
        {
            new Regex(@"^https?://chromewebstore\.google\.com/detail/(?:[^/?#]+/)?([a-p]{32})(?:[/?#]|$)", RegexOptions.IgnoreCase),
            new Regex(@"^https?://chrome\.google\.com/webstore/detail/(?:[^/?#]+/)?([a-p]{32})(?:[/?#]|$)", RegexOptions.IgnoreCase),
        };
        static readonly Regex EdgePattern =
            new Regex(@"^https?://microsoftedge\.microsoft\.com/addons/detail/(?:[^/?#]+/)?([a-p]{32})(?:[/?#]|$)", RegexOptions.IgnoreCase);
        static readonly Regex FirefoxPattern =
            new Regex(@"^https?://addons\.mozilla\.org/(?:[A-Za-z-]+/)?(?:firefox|android)/addon/([^/?#]+)", RegexOptions.IgnoreCase);

        /// <summary>Recognises store pages (and bare Chrome extension IDs).</summary>
        public static bool TryParseStoreUrl(string url, out string kind, out string id)
        {
            kind = id = null;
            if (string.IsNullOrWhiteSpace(url)) return false;
            url = url.Trim();
            foreach (var re in ChromePatterns)
            {
                var m = re.Match(url);
                if (m.Success) { kind = "chrome"; id = m.Groups[1].Value.ToLowerInvariant(); return true; }
            }
            var em = EdgePattern.Match(url);
            if (em.Success) { kind = "edge"; id = em.Groups[1].Value.ToLowerInvariant(); return true; }
            var fm = FirefoxPattern.Match(url);
            if (fm.Success) { kind = "firefox"; id = Uri.UnescapeDataString(fm.Groups[1].Value); return true; }
            if (Regex.IsMatch(url, "^[a-p]{32}$")) { kind = "chrome"; id = url; return true; }
            return false;
        }

        // ------------------------------------------------------------------ CRX parsing

        /// <summary>Splits a .crx (v2 or v3) into its zip payload and the public key that gives the store ID.</summary>
        static void ParseCrx(byte[] d, string expectedId, out byte[] zip, out byte[] publicKey)
        {
            uint version = BitConverter.ToUInt32(d, 4);
            if (version == 2)
            {
                int keyLen = (int)BitConverter.ToUInt32(d, 8);
                int sigLen = (int)BitConverter.ToUInt32(d, 12);
                publicKey = Sub(d, 16, keyLen);
                int off = 16 + keyLen + sigLen;
                zip = Sub(d, off, d.Length - off);
                return;
            }
            if (version != 3) throw new InvalidDataException("Unsupported .crx version " + version + ".");

            int headerLen = (int)BitConverter.ToUInt32(d, 8);
            byte[] header = Sub(d, 12, headerLen);
            zip = Sub(d, 12 + headerLen, d.Length - 12 - headerLen);

            var keys = new List<byte[]>();
            string signedId = null;
            foreach (var f in ReadProto(header))
            {
                if (f.Key == 2 || f.Key == 3) // sha256_with_rsa / sha256_with_ecdsa proofs
                    foreach (var g in ReadProto(f.Value))
                        if (g.Key == 1) keys.Add(g.Value);
                if (f.Key == 10000) // signed_header_data -> crx_id
                    foreach (var g in ReadProto(f.Value))
                        if (g.Key == 1 && g.Value.Length == 16) signedId = IdFromHash(g.Value);
            }
            string want = expectedId ?? signedId;
            publicKey = want == null ? null : keys.FirstOrDefault(k => IdFromKey(k) == want);
        }

        static List<KeyValuePair<int, byte[]>> ReadProto(byte[] b)
        {
            var result = new List<KeyValuePair<int, byte[]>>();
            int i = 0;
            try
            {
                while (i < b.Length)
                {
                    ulong tag = ReadVarint(b, ref i);
                    int field = (int)(tag >> 3), wire = (int)(tag & 7);
                    switch (wire)
                    {
                        case 0: ReadVarint(b, ref i); break;
                        case 1: i += 8; break;
                        case 5: i += 4; break;
                        case 2:
                            int len = (int)ReadVarint(b, ref i);
                            if (len < 0 || i + len > b.Length) return result;
                            result.Add(new KeyValuePair<int, byte[]>(field, Sub(b, i, len)));
                            i += len;
                            break;
                        default: return result;
                    }
                }
            }
            catch (IndexOutOfRangeException) { }
            return result;
        }

        static ulong ReadVarint(byte[] b, ref int i)
        {
            ulong v = 0; int shift = 0;
            while (true)
            {
                byte x = b[i++];
                v |= (ulong)(x & 0x7F) << shift;
                if ((x & 0x80) == 0) return v;
                shift += 7;
                if (shift > 63) throw new IndexOutOfRangeException();
            }
        }

        static string IdFromKey(byte[] key) => IdFromHash(SHA256Bytes(key).Take(16).ToArray());

        static string IdFromHash(byte[] h16)
        {
            var sb = new StringBuilder(32);
            foreach (byte x in h16) { sb.Append((char)('a' + (x >> 4))); sb.Append((char)('a' + (x & 15))); }
            return sb.ToString();
        }

        static byte[] SHA256Bytes(byte[] data) { using (var sha = SHA256.Create()) return sha.ComputeHash(data); }
        static string Hex(byte[] b) => BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
        static byte[] Sub(byte[] a, int off, int len)
        {
            if (off < 0 || len < 0 || off + len > a.Length) throw new InvalidDataException("Corrupt extension package.");
            var r = new byte[len]; Buffer.BlockCopy(a, off, r, 0, len); return r;
        }

        // ------------------------------------------------------------------ manifest patching

        const string ShimFile = "swiftlet_compat.js";
        const string ShimJs =
            "/* Added by Swiftlet Browser: lets Firefox add-ons use the browser.* API name on Chromium. */\n" +
            "if (typeof globalThis.browser === 'undefined' && typeof chrome !== 'undefined') { globalThis.browser = chrome; }\n";

        /// <summary>Adds the store key (so the extension keeps its real ID) and converts Firefox add-ons. Returns manifest_version.</summary>
        static int PatchManifest(string folder, byte[] publicKey, bool firefoxHint, out bool firefox)
        {
            var m = ReadManifest(folder);
            int mv = ToInt(Get(m, "manifest_version"), 2);
            firefox = firefoxHint || m.ContainsKey("browser_specific_settings") || m.ContainsKey("applications");

            if (publicKey != null && !m.ContainsKey("key")) m["key"] = Convert.ToBase64String(publicKey);
            if (firefox) ApplyFirefoxCompat(folder, m, mv);

            File.WriteAllText(Path.Combine(folder, "manifest.json"), Json().Serialize(m), Utf8);
            return mv;
        }

        static void ApplyFirefoxCompat(string folder, Dictionary<string, object> m, int mv)
        {
            File.WriteAllText(Path.Combine(folder, ShimFile), ShimJs, Utf8);
            m.Remove("browser_specific_settings");
            m.Remove("applications");

            // Background: Firefox uses "scripts"; Chromium MV3 needs a service worker.
            if (Get(m, "background") is Dictionary<string, object> bg)
            {
                var scripts = AsList(Get(bg, "scripts"));
                if (scripts != null)
                {
                    var all = new List<object> { ShimFile };
                    all.AddRange(scripts);
                    if (mv >= 3)
                    {
                        if (!bg.ContainsKey("service_worker"))
                        {
                            bool module = "module".Equals(Get(bg, "type") as string);
                            string body = module
                                ? string.Concat(all.Select(s => "import '/" + s.ToString().TrimStart('/') + "';\n"))
                                : "importScripts(" + string.Join(", ", all.Select(s => Json().Serialize("/" + s.ToString().TrimStart('/')))) + ");\n";
                            File.WriteAllText(Path.Combine(folder, "swiftlet_background.js"), body, Utf8);
                            bg["service_worker"] = "swiftlet_background.js";
                        }
                        bg.Remove("scripts");
                        bg.Remove("persistent");
                    }
                    else bg["scripts"] = all.ToArray();
                }
            }

            // Content scripts: load the shim first.
            var contentScripts = AsList(Get(m, "content_scripts"));
            if (contentScripts != null)
            {
                foreach (var cs in contentScripts)
                {
                    if (!(cs is Dictionary<string, object> d)) continue;
                    var js = AsList(Get(d, "js"));
                    if (js == null) continue;
                    var all = new List<object> { ShimFile };
                    all.AddRange(js);
                    d["js"] = all.ToArray();
                }
            }

            // Extension pages (popup, options...): add the shim as the first script.
            string tag = "<script src=\"/" + ShimFile + "\"></script>";
            foreach (var html in Directory.GetFiles(folder, "*.htm*", SearchOption.AllDirectories))
            {
                try
                {
                    string text = File.ReadAllText(html);
                    if (text.IndexOf(ShimFile, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var head = Regex.Match(text, "<head[^>]*>", RegexOptions.IgnoreCase);
                    text = head.Success ? text.Insert(head.Index + head.Length, tag) : tag + text;
                    File.WriteAllText(html, text, Utf8);
                }
                catch { }
            }
        }

        // ------------------------------------------------------------------ JSON helpers

        static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 };

        static Dictionary<string, object> ReadManifest(string folder)
        {
            string text = File.ReadAllText(Path.Combine(folder, "manifest.json"));
            object o;
            try { o = Json().DeserializeObject(text); }
            catch { o = Json().DeserializeObject(StripJsonComments(text)); }
            var d = o as Dictionary<string, object>;
            if (d == null) throw new InvalidDataException("manifest.json is not valid.");
            return d;
        }

        static object Get(object o, params string[] path)
        {
            foreach (var p in path)
            {
                var d = o as Dictionary<string, object>;
                if (d == null || !d.TryGetValue(p, out o)) return null;
            }
            return o;
        }

        static List<object> AsList(object o) => o is IList l ? l.Cast<object>().ToList() : null;

        static int ToInt(object o, int def)
        {
            try { return o == null ? def : Convert.ToInt32(o); } catch { return def; }
        }

        static string StripJsonComments(string s)
        {
            var sb = new StringBuilder(s.Length);
            bool inString = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (inString)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < s.Length) sb.Append(s[++i]);
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') { inString = true; sb.Append(c); continue; }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
                {
                    while (i < s.Length && s[i] != '\n') i++;
                    sb.Append('\n');
                    continue;
                }
                if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
                {
                    int end = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? s.Length : end + 1;
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        static string SafeName(string s)
        {
            s = Regex.Replace(s ?? "", @"[^A-Za-z0-9._-]", "_");
            return s.Length > 80 ? s.Substring(0, 80) : s;
        }
    }
}
