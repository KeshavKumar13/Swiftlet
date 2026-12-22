using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Swiftlet
{
    // ====================================================================== settings

    public class AppSettings
    {
        public string Theme { get; set; } = "system";        // system, light, dark, blue, green, purple, rose
        public bool MatchSiteTheme { get; set; } = false;      // make websites follow the browser theme (forces dark mode)
        public string HomePage { get; set; } = "";             // empty = New Tab page
        public string SearchEngine { get; set; } = "google";
        public bool ShowBookmarksBar { get; set; } = true;
        public bool SearchSuggestions { get; set; } = true;   // ask the search engine for suggestions while typing
        public bool ShowAllBookmarksButton { get; set; } = true;
        public string StartupMode { get; set; } = "newtab";   // newtab, continue (restore last session), home
        public bool UiSounds { get; set; } = true;            // soft sounds when menus and messages open
        public int SleepTabsAfter { get; set; } = 60;         // minutes in the background before a tab sleeps (0 = never)

        // downloads
        public string DownloadFolder { get; set; } = "";       // empty = the Windows Downloads folder
        public bool AskWhereToSave { get; set; } = false;
        public string DownloadConflict { get; set; } = "ask"; // ask, rename (keep both), replace
        public bool ShowDownloadsPanel { get; set; } = true;
        public bool SmartScreen { get; set; } = true;          // Microsoft Defender SmartScreen checks
        public bool VtEnabled { get; set; } = false;           // scan finished downloads with VirusTotal
        public bool VtUpload { get; set; } = true;             // upload files VirusTotal hasn't seen
        public int VtMaxMB { get; set; } = 32;

        // ad blocker
        public bool AdBlockEnabled { get; set; } = true;
        public List<string> AdBlockAllowSites { get; set; } = new List<string>();
        public List<string> PopupAllowSites { get; set; } = new List<string>();  // sites that may open new tabs by themselves
        public List<string> PopupBlockSites { get; set; } = new List<string>();  // … and sites that may never
        public Dictionary<string, List<string>> AdBlockHidden { get; set; } = new Dictionary<string, List<string>>(); // "Block element…" rules per site

        // built-in YouTube tools
        public bool YtEnabled { get; set; } = false;
        public string YtQuality { get; set; } = "auto";      // auto, max, hd2160, hd1440, hd1080, hd720, large (480p), medium (360p)
        public double YtSpeed { get; set; } = 1.0;
        public int YtVolume { get; set; } = -1;              // -1 = leave as is
        public bool YtTheater { get; set; } = false;
        public bool YtSkipAds { get; set; } = true;
        public bool YtNoAutoplay { get; set; } = false;
        public bool YtWheelVolume { get; set; } = true;
        public bool YtHideShorts { get; set; } = false;
        public bool YtHideEndCards { get; set; } = false;
        public bool YtNoAutostart { get; set; } = false;      // don't start playing when a video page opens
        public int YtBoost { get; set; } = 100;               // volume boost, % (100 = off)
        public bool YtNo60fps { get; set; } = false;
        public bool YtShortsAsVideos { get; set; } = false;
        public bool YtHideComments { get; set; } = false;
        public bool YtHideRelated { get; set; } = false;
        public bool YtHideChat { get; set; } = false;
        public bool YtCinema { get; set; } = false;
        public bool YtButtons { get; set; } = true;           // loop / screenshot / picture-in-picture / cinema buttons
        public bool YtExpandDescription { get; set; } = false;
        public int YtBrightness { get; set; } = 100;
        public int YtContrast { get; set; } = 100;
        public int YtSaturation { get; set; } = 100;
        public bool PauseOtherTabs { get; set; } = true;      // a tab starting video/audio pauses the others
        public bool TranslateButton { get; set; } = true;     // the translate button in the toolbar
        public bool TranslateAlways { get; set; } = false;    // translate every page that isn't in English
        public bool ChatSaveButton { get; set; } = true;      // the Save chat button on ChatGPT, Claude and Grok
        public bool SavePasswords { get; set; } = true;
        public bool Autofill { get; set; } = true;
        public string UpdateRepo { get; set; } = "";           // GitHub "owner/repo"; empty = the repo this build came from
        public bool AutoUpdate { get; set; } = true;
        public long LastUpdateCheck { get; set; }

        // backups
        public bool AutoBackup { get; set; } = true;
        public int BackupIntervalHours { get; set; } = 24;
        public int BackupKeep { get; set; } = 10;              // automatic backups kept
        public string BackupFolder { get; set; } = "";         // empty = <data>\Backups
        public bool BackupBookmarks { get; set; } = true;
        public bool BackupHistory { get; set; } = true;
        public bool BackupPasswords { get; set; } = true;
        public bool BackupSettings { get; set; } = true;
        public bool BackupExtensions { get; set; } = true;
        public long LastBackup { get; set; }
        public string LastBackupStatus { get; set; } = "";

        static readonly string File_ = Path.Combine(AppEnv.DataDir, "settings.json");
        public static AppSettings Current = Load();
        public static event Action Changed;

        public static readonly Dictionary<string, string[]> Engines = new Dictionary<string, string[]>
        {
            { "google",     new[] { "Google",     "https://www.google.com/search?q={0}" } },
            { "bing",       new[] { "Bing",       "https://www.bing.com/search?q={0}" } },
            { "duckduckgo", new[] { "DuckDuckGo", "https://duckduckgo.com/?q={0}" } },
            { "brave",      new[] { "Brave",      "https://search.brave.com/search?q={0}" } },
        };

        string[] Engine => Engines.ContainsKey(SearchEngine ?? "") ? Engines[SearchEngine] : Engines["google"];
        [ScriptIgnore] public string SearchName => Engine[0];
        [ScriptIgnore] public string SearchTemplate => Engine[1];
        [ScriptIgnore] public string EffectiveUpdateRepo => string.IsNullOrWhiteSpace(UpdateRepo) ? AppEnv.DefaultUpdateRepo : UpdateRepo.Trim();
        [ScriptIgnore] public string HomeUrl => string.IsNullOrWhiteSpace(HomePage) ? AppEnv.NewTabUrl : HomePage.Trim();

        static AppSettings Load()
        {
            try
            {
                if (File.Exists(File_))
                    return new JavaScriptSerializer().Deserialize<AppSettings>(File.ReadAllText(File_)) ?? new AppSettings();
            }
            catch { }
            return new AppSettings();
        }

        public static void Save(bool notify = true)
        {
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                File.WriteAllText(File_, new JavaScriptSerializer().Serialize(Current), new UTF8Encoding(false));
            }
            catch { }
            if (notify) Changed?.Invoke();
        }
    }

    // ====================================================================== bookmarks

    /// <summary>A bookmark or a folder (folders have Children). Folders and bookmarks can be mixed in any order.</summary>
    public class Bookmark
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }                 // null for folders
        public string Icon { get; set; }                // base64 PNG favicon (saved when bookmarked from an open tab)
        public List<Bookmark> Children { get; set; }    // non-null only for folders

        /// <summary>Only used while importing: "A/B" folder path under the bookmarks bar.</summary>
        [ScriptIgnore] public string Folder { get; set; } = "";
        [ScriptIgnore] public bool IsFolder => Children != null;

        /// <summary>The site's icon: its own saved one, otherwise the cached favicon for its website.</summary>
        public Image LoadIcon()
        {
            if (IsFolder) return null;
            if (!string.IsNullOrEmpty(Icon))
            {
                try
                {
                    using (var ms = new MemoryStream(Convert.FromBase64String(Icon)))
                    using (var img = Image.FromStream(ms))
                        return new Bitmap(img);
                }
                catch { }
            }
            return Favicons.Get(Url);
        }
    }

    /// <summary>Bookmarks as a tree: Root is the bookmarks bar.</summary>
    static class Bookmarks
    {
        static readonly string treeFile = Path.Combine(AppEnv.DataDir, "bookmarks_tree.json");
        public static readonly Bookmark Root = Load();
        public static event Action Changed;

        static JavaScriptSerializer Ser() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 2000 };
        public static string NewId() => Guid.NewGuid().ToString("N").Substring(0, 12);
        public static Bookmark NewFolder(string title) => new Bookmark { Id = NewId(), Title = title, Children = new List<Bookmark>() };

        static Bookmark Load()
        {
            Bookmark root = null;
            try { if (File.Exists(treeFile)) root = Ser().Deserialize<Bookmark>(File.ReadAllText(treeFile)); } catch { }
            if (root == null) root = Migrate();
            if (root.Children == null) root.Children = new List<Bookmark>();
            root.Title = "Bookmarks bar";
            Repair(root);
            return root;
        }

        static void Repair(Bookmark folder)
        {
            if (string.IsNullOrEmpty(folder.Id)) folder.Id = NewId();
            folder.Children.RemoveAll(c => c == null);
            foreach (var c in folder.Children)
            {
                if (string.IsNullOrEmpty(c.Id)) c.Id = NewId();
                if (c.Url == null && c.Children == null) c.Children = new List<Bookmark>();
                if (c.IsFolder) Repair(c);
            }
        }

        /// <summary>Converts the old flat bookmarks.json (v0.2–0.4) into the tree.</summary>
        static Bookmark Migrate()
        {
            var root = NewFolder("Bookmarks bar");
            try
            {
                string oldFile = Path.Combine(AppEnv.DataDir, "bookmarks.json");
                if (File.Exists(oldFile) && Ser().DeserializeObject(File.ReadAllText(oldFile)) is object[] list)
                    foreach (var o in list.OfType<Dictionary<string, object>>())
                    {
                        string url = o.ContainsKey("Url") ? o["Url"] as string : null;
                        if (string.IsNullOrEmpty(url)) continue;
                        string folder = o.ContainsKey("Folder") ? o["Folder"] as string : "";
                        EnsurePath(root, folder).Children.Add(new Bookmark
                        {
                            Id = NewId(), Url = url,
                            Title = o.ContainsKey("Title") ? o["Title"] as string : url,
                            Icon = o.ContainsKey("Icon") ? o["Icon"] as string : null
                        });
                    }
                string oldFolders = Path.Combine(AppEnv.DataDir, "bookmark_folders.json");
                if (File.Exists(oldFolders) && Ser().DeserializeObject(File.ReadAllText(oldFolders)) is object[] folders)
                    foreach (var f in folders.OfType<string>()) EnsurePath(root, f);
            }
            catch { }
            return root;
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                string tmp = treeFile + ".tmp";
                File.WriteAllText(tmp, Ser().Serialize(Root), new UTF8Encoding(false));
                if (File.Exists(treeFile)) File.Replace(tmp, treeFile, null); else File.Move(tmp, treeFile);
            }
            catch { }
            Changed?.Invoke();
        }

        // ---------------------------------------------------------------- queries

        /// <summary>Every node under a folder (depth-first, in display order).</summary>
        public static IEnumerable<Bookmark> Walk(Bookmark folder = null)
        {
            foreach (var c in (folder ?? Root).Children)
            {
                yield return c;
                if (c.IsFolder) foreach (var d in Walk(c)) yield return d;
            }
        }

        public static IEnumerable<Bookmark> Links(Bookmark folder = null) => Walk(folder).Where(n => !n.IsFolder);
        public static int Count => Links().Count();

        public static Bookmark ById(string id) =>
            string.IsNullOrEmpty(id) ? null : id == Root.Id ? Root : Walk().FirstOrDefault(n => n.Id == id);

        public static Bookmark ParentOf(Bookmark node, Bookmark folder = null)
        {
            folder = folder ?? Root;
            foreach (var c in folder.Children)
            {
                if (c == node) return folder;
                if (c.IsFolder) { var p = ParentOf(node, c); if (p != null) return p; }
            }
            return null;
        }

        /// <summary>True if node is the folder itself or anywhere inside it.</summary>
        public static bool Contains(Bookmark folder, Bookmark node) =>
            folder == node || (folder.IsFolder && folder.Children.Any(c => Contains(c, node)));

        static string Norm(string u) => (u ?? "").Trim().TrimEnd('/').ToLowerInvariant();

        public static Bookmark Find(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            string n = Norm(url);
            return Links().FirstOrDefault(b => Norm(b.Url) == n);
        }

        /// <summary>"Bookmarks bar › Work › Azure" style path of a folder.</summary>
        public static string PathOf(Bookmark folder)
        {
            var parts = new List<string>();
            for (var f = folder; f != null && f != Root; f = ParentOf(f)) parts.Insert(0, f.Title);
            parts.Insert(0, Root.Title);
            return string.Join(" › ", parts);
        }

        /// <summary>All folders (bookmarks bar first), depth-first.</summary>
        public static List<Bookmark> Folders() => new[] { Root }.Concat(Walk().Where(n => n.IsFolder)).ToList();

        // ---------------------------------------------------------------- changes

        public static Bookmark Add(string title, string url, Image favicon, Bookmark folder = null)
        {
            var existing = Find(url);
            if (existing != null) return existing;
            var b = new Bookmark { Id = NewId(), Title = string.IsNullOrWhiteSpace(title) ? url : title.Trim(), Url = url };
            if (favicon != null)
            {
                try
                {
                    using (var ms = new MemoryStream())
                    {
                        favicon.Save(ms, ImageFormat.Png);
                        b.Icon = Convert.ToBase64String(ms.ToArray());
                    }
                }
                catch { }
            }
            (folder ?? Root).Children.Add(b);
            Save();
            return b;
        }

        public static void Remove(Bookmark node)
        {
            var p = ParentOf(node);
            if (p != null && p.Children.Remove(node)) Save();
        }

        static string CleanName(string name) => (name ?? "").Replace("/", "-").Trim();

        /// <summary>Finds or creates the folder at "A/B" under a folder.</summary>
        public static Bookmark EnsurePath(Bookmark under, string path)
        {
            var f = under;
            foreach (var raw in (path ?? "").Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string name = raw.Trim();
                var next = f.Children.FirstOrDefault(c => c.IsFolder && c.Title == name);
                if (next == null) { next = NewFolder(name); f.Children.Add(next); }
                f = next;
            }
            return f;
        }

        /// <summary>Adds many bookmarks at once (skips URLs that already exist), using each item's Folder path. Returns how many were added.</summary>
        public static int AddMany(IEnumerable<Bookmark> list)
        {
            var known = new HashSet<string>(Links().Select(b => Norm(b.Url)));
            int added = 0;
            foreach (var b in list)
            {
                if (string.IsNullOrWhiteSpace(b.Url) || !known.Add(Norm(b.Url))) continue;
                var node = new Bookmark { Id = NewId(), Title = string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title, Url = b.Url, Icon = b.Icon };
                EnsurePath(Root, b.Folder).Children.Add(node);
                added++;
            }
            if (added > 0) Save();
            return added;
        }

        public static Bookmark CreateFolder(Bookmark parent, string name)
        {
            name = CleanName(name);
            if (name.Length == 0) return null;
            var f = NewFolder(name);
            (parent ?? Root).Children.Add(f);
            Save();
            return f;
        }

        /// <summary>
        /// Moves any mix of bookmarks and folders into a folder, before a given item, after a given item, or at the end.
        /// Folders can't be moved into themselves.
        /// </summary>
        public static void Move(IEnumerable<string> ids, string targetId, string beforeId = null, string afterId = null)
        {
            var target = ById(targetId) ?? Root;
            if (!target.IsFolder) return;
            var wanted = new HashSet<string>(ids ?? Enumerable.Empty<string>());
            // tree order keeps the moved items in the order they were shown
            var nodes = Walk().Where(n => wanted.Contains(n.Id)).ToList();
            nodes = nodes.Where(n => !nodes.Any(o => o != n && o.IsFolder && Contains(o, n)))   // parent already moving
                         .Where(n => !(n.IsFolder && Contains(n, target)))                      // no folder into itself
                         .ToList();
            if (nodes.Count == 0) return;
            var moving = new HashSet<Bookmark>(nodes);

            // work out the anchor before removing anything
            Bookmark anchor = null;
            int idx = -1;
            if (afterId != null) { int a = target.Children.FindIndex(c => c.Id == afterId); if (a >= 0) idx = a + 1; }
            else if (beforeId != null) idx = target.Children.FindIndex(c => c.Id == beforeId);
            if (idx >= 0) anchor = target.Children.Skip(idx).FirstOrDefault(c => !moving.Contains(c));

            foreach (var n in nodes) ParentOf(n)?.Children.Remove(n);
            int at = anchor == null ? (idx >= 0 ? target.Children.Count : -1) : target.Children.IndexOf(anchor);
            if (at < 0 || at > target.Children.Count) target.Children.AddRange(nodes);
            else target.Children.InsertRange(at, nodes);
            Save();
        }

        public static void Delete(IEnumerable<string> ids)
        {
            bool changed = false;
            foreach (var id in ids ?? Enumerable.Empty<string>())
            {
                var n = ById(id);
                if (n == null || n == Root) continue;
                var p = ParentOf(n);
                if (p != null && p.Children.Remove(n)) changed = true;
            }
            if (changed) Save();
        }

        public static void Update(string id, string title, string url)
        {
            var b = ById(id);
            if (b == null || b == Root) return;
            if (!string.IsNullOrWhiteSpace(title)) b.Title = b.IsFolder ? CleanName(title) : title.Trim();
            if (!b.IsFolder && !string.IsNullOrWhiteSpace(url) && url.Trim() != b.Url) { b.Url = url.Trim(); b.Icon = null; }
            Save();
        }
    }

    // ====================================================================== site icons

    /// <summary>Per-website icon cache (Home\favicons\host.png). Filled when sites are visited and by a background download.</summary>
    static class Favicons
    {
        public static string Dir => Path.Combine(AppEnv.PagesDir, "favicons");
        static readonly Dictionary<string, Image> memory = new Dictionary<string, Image>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static bool fetching, fetchAgain;

        /// <summary>Raised (on the UI thread) when new icons were stored.</summary>
        public static event Action Updated;

        public static string Host(string url)
        {
            return Uri.TryCreate(url ?? "", UriKind.Absolute, out Uri u) && !string.IsNullOrEmpty(u.Host) ? u.Host.ToLowerInvariant() : null;
        }

        static string FileFor(string host) => Path.Combine(Dir, System.Text.RegularExpressions.Regex.Replace(host, @"[^a-z0-9.\-]", "_") + ".png");

        /// <summary>Relative URL of the cached icon for pages under swiftlet.home, or null.</summary>
        public static string PageUrl(string url)
        {
            string host = Host(url);
            return host != null && File.Exists(FileFor(host)) ? "favicons/" + Path.GetFileName(FileFor(host)) : null;
        }

        /// <summary>A copy of the site's icon (caller owns it), or null.</summary>
        public static Image Get(string url)
        {
            string host = Host(url);
            if (host == null) return null;
            if (!memory.TryGetValue(host, out var img))
            {
                string f = FileFor(host);
                if (!File.Exists(f)) return null;
                try { using (var ms = new MemoryStream(File.ReadAllBytes(f))) using (var src = Image.FromStream(ms)) img = new Bitmap(src); }
                catch { return null; }
                memory[host] = img;
            }
            return new Bitmap(img);
        }

        /// <summary>Stores the icon of a page that was just opened. Returns true if it was new for that site.</summary>
        public static bool Save(string url, Image icon)
        {
            string host = Host(url);
            if (host == null || icon == null) return false;
            string f = FileFor(host);
            bool isNew = !File.Exists(f);
            try
            {
                Directory.CreateDirectory(Dir);
                icon.Save(f, ImageFormat.Png);
                if (memory.TryGetValue(host, out var old)) old.Dispose();
                memory[host] = new Bitmap(icon);
            }
            catch { return false; }
            if (isNew) Updated?.Invoke();
            return isNew;
        }

        /// <summary>Downloads icons for websites that don't have one yet (6 at a time).</summary>
        public static async Task FetchMissingAsync(IEnumerable<string> urls)
        {
            if (fetching) { fetchAgain = true; return; }
            fetching = true;
            try
            {
                do
                {
                    fetchAgain = false;
                    var hosts = urls.Select(Host).Where(h => h != null && !failed.Contains(h) && !File.Exists(FileFor(h)))
                                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                    if (hosts.Count == 0) break;
                    Directory.CreateDirectory(Dir);
                    int saved = 0;
                    using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) })
                    using (var gate = new System.Threading.SemaphoreSlim(6))
                    {
                        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 Swiftlet");
                        await Task.WhenAll(hosts.Select(async host =>
                        {
                            await gate.WaitAsync();
                            try
                            {
                                var bytes = await http.GetByteArrayAsync("https://www.google.com/s2/favicons?sz=64&domain=" + Uri.EscapeDataString(host));
                                using (var ms = new MemoryStream(bytes))
                                using (var img = Image.FromStream(ms))
                                using (var png = new Bitmap(img))
                                    png.Save(FileFor(host), ImageFormat.Png);
                                System.Threading.Interlocked.Increment(ref saved);
                            }
                            catch { lock (failed) failed.Add(host); }
                            finally { gate.Release(); }
                        }));
                    }
                    if (saved > 0) Updated?.Invoke();
                } while (fetchAgain);
            }
            finally { fetching = false; }
        }
    }

    // ====================================================================== history

    public class HistoryEntry
    {
        public long Time { get; set; }   // unix ms
        public string Url { get; set; }
        public string Title { get; set; }
    }

    static class History
    {
        const int Max = 20000;
        static readonly string file = Path.Combine(AppEnv.DataDir, "history.tsv");
        static List<HistoryEntry> items;
        static bool dirty;
        /// <summary>Goes up whenever the history changes (the address bar's suggestions rebuild their index then).</summary>
        public static int Version;

        public static List<HistoryEntry> All { get { if (items == null) Load(); return items; } }

        static long Now => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        static void Load()
        {
            items = new List<HistoryEntry>();
            try
            {
                if (!File.Exists(file)) return;
                foreach (var line in File.ReadLines(file))
                {
                    var p = line.Split('\t');
                    if (p.Length < 3 || !long.TryParse(p[0], out long t)) continue;
                    items.Add(new HistoryEntry { Time = t, Url = p[1], Title = p[2] });
                }
                if (items.Count > Max) { items.RemoveRange(0, items.Count - Max); dirty = true; }
            }
            catch { }
        }

        static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        static bool Skip(string url) =>
            string.IsNullOrEmpty(url) || AppEnv.IsHome(url) ||
            !(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
              url.StartsWith("file:", StringComparison.OrdinalIgnoreCase));

        public static void Add(string url, string title)
        {
            if (Skip(url)) return;
            var list = All;
            var last = list.Count > 0 ? list[list.Count - 1] : null;
            if (last != null && last.Url == url && Now - last.Time < 30000)
            {
                if (!string.IsNullOrWhiteSpace(title) && last.Title != title) { last.Title = title; dirty = true; Version++; }
                return;
            }
            var e = new HistoryEntry { Time = Now, Url = url, Title = string.IsNullOrWhiteSpace(title) ? url : title };
            list.Add(e);
            Version++;
            if (list.Count > Max) { list.RemoveAt(0); dirty = true; }
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                File.AppendAllText(file, e.Time + "\t" + Clean(e.Url) + "\t" + Clean(e.Title) + "\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        public static void UpdateTitle(string url, string title)
        {
            if (Skip(url) || string.IsNullOrWhiteSpace(title)) return;
            var list = All;
            for (int i = list.Count - 1; i >= 0 && i >= list.Count - 20; i--)
                if (list[i].Url == url) { if (list[i].Title != title) { list[i].Title = title; dirty = true; Version++; } return; }
        }

        public static void Delete(IEnumerable<long> times)
        {
            var set = new HashSet<long>(times);
            All.RemoveAll(e => set.Contains(e.Time));
            dirty = true;
            Version++;
            Flush();
        }

        public static void Clear()
        {
            All.Clear();
            dirty = true;
            Version++;
            Flush();
        }

        /// <summary>Adds imported entries (skips ones already present), keeps the list in time order. Returns how many were added.</summary>
        public static int Merge(IEnumerable<HistoryEntry> entries)
        {
            var list = All;
            var known = new HashSet<string>(list.Select(e => e.Time + "|" + e.Url));
            int added = 0;
            foreach (var e in entries)
                if (known.Add(e.Time + "|" + e.Url)) { list.Add(e); added++; }
            if (added == 0) return 0;
            list.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (list.Count > Max) list.RemoveRange(0, list.Count - Max);
            dirty = true;
            Version++;
            Flush();
            return added;
        }

        /// <summary>Rewrites the file (after deletions, title updates, trimming). Called on exit too.</summary>
        public static void Flush()
        {
            if (!dirty || items == null) return;
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                File.WriteAllLines(file, items.Select(e => e.Time + "\t" + Clean(e.Url) + "\t" + Clean(e.Title)), new UTF8Encoding(false));
                dirty = false;
            }
            catch { }
        }
    }

    // ====================================================================== import / export

    /// <summary>Reads bookmarks from other browsers (Chrome, Edge, Brave, Vivaldi, Opera, Firefox) and HTML files.</summary>
    static class Importer
    {
        public class Source { public string Name, Kind, Path; }

        static readonly List<Source> detected = new List<Source>();
        public static List<Source> Sources => detected;

        public static List<Source> Detect()
        {
            detected.Clear();
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var chromium = new[]
            {
                new[] { "Google Chrome", System.IO.Path.Combine(local, @"Google\Chrome\User Data") },
                new[] { "Microsoft Edge", System.IO.Path.Combine(local, @"Microsoft\Edge\User Data") },
                new[] { "Brave", System.IO.Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data") },
                new[] { "Vivaldi", System.IO.Path.Combine(local, @"Vivaldi\User Data") },
                new[] { "Chromium", System.IO.Path.Combine(local, @"Chromium\User Data") },
            };
            foreach (var c in chromium)
            {
                if (!Directory.Exists(c[1])) continue;
                var names = ProfileNames(c[1]);
                var dirs = Directory.GetDirectories(c[1])
                    .Where(d => { var n = System.IO.Path.GetFileName(d); return n == "Default" || n.StartsWith("Profile "); })
                    .Where(d => File.Exists(System.IO.Path.Combine(d, "Bookmarks")))
                    .OrderBy(d => System.IO.Path.GetFileName(d) == "Default" ? "" : System.IO.Path.GetFileName(d))
                    .ToList();
                foreach (var d in dirs)
                {
                    string dir = System.IO.Path.GetFileName(d);
                    string label = names.ContainsKey(dir) ? names[dir] : dir;
                    detected.Add(new Source
                    {
                        Name = c[0] + (dirs.Count > 1 ? " – " + label : ""),
                        Kind = "chromium",
                        Path = System.IO.Path.Combine(d, "Bookmarks")
                    });
                }
            }
            foreach (var opera in new[] { new[] { "Opera", @"Opera Software\Opera Stable" }, new[] { "Opera GX", @"Opera Software\Opera GX Stable" } })
            {
                foreach (var file in new[] { System.IO.Path.Combine(roaming, opera[1], "Bookmarks"), System.IO.Path.Combine(roaming, opera[1], "Default", "Bookmarks") })
                    if (File.Exists(file)) { detected.Add(new Source { Name = opera[0], Kind = "chromium", Path = file }); break; }
            }
            string ffProfiles = System.IO.Path.Combine(roaming, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ffProfiles))
            {
                foreach (var prof in Directory.GetDirectories(ffProfiles))
                {
                    // the live database is current; the jsonlz4 backups can be days old
                    string path = System.IO.Path.Combine(prof, "places.sqlite");
                    if (!File.Exists(path))
                    {
                        string backups = System.IO.Path.Combine(prof, "bookmarkbackups");
                        var newest = Directory.Exists(backups)
                            ? new DirectoryInfo(backups).GetFiles("*.jsonlz4").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault() : null;
                        if (newest == null) continue;
                        path = newest.FullName;
                    }
                    string pname = System.IO.Path.GetFileName(prof);
                    int dot = pname.IndexOf('.');
                    detected.Add(new Source { Name = "Firefox – " + (dot >= 0 ? pname.Substring(dot + 1) : pname), Kind = "firefox", Path = path });
                }
            }
            return detected;
        }

        static Dictionary<string, string> ProfileNames(string userData)
        {
            var result = new Dictionary<string, string>();
            try
            {
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }
                    .DeserializeObject(File.ReadAllText(System.IO.Path.Combine(userData, "Local State"))) as Dictionary<string, object>;
                if (d != null && d.ContainsKey("profile") && d["profile"] is Dictionary<string, object> p &&
                    p.ContainsKey("info_cache") && p["info_cache"] is Dictionary<string, object> cache)
                    foreach (var kv in cache)
                        if (kv.Value is Dictionary<string, object> info && info.ContainsKey("name") && info["name"] is string n)
                            result[kv.Key] = n;
            }
            catch { }
            return result;
        }

        static string CleanName(string folderName) => (folderName ?? "").Replace("/", "-").Trim();

        /// <summary>Imports one detected browser. Returns how many new bookmarks were added.</summary>
        public static int Import(Source src)
        {
            var list = new List<Bookmark>();
            string top = "Imported from " + src.Name.Split('–')[0].Trim();
            if (src.Kind == "firefox" && src.Path.EndsWith(".sqlite", StringComparison.OrdinalIgnoreCase))
            {
                ReadFirefoxPlaces(src.Path, top, list);
                LastFound = list.Count;
                return Bookmarks.AddMany(list);
            }
            string text;
            // the other browser may be running: open with sharing so the read doesn't fail
            using (var fs = new FileStream(src.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (src.Kind == "firefox")
                {
                    var raw = new byte[fs.Length];
                    int read = 0;
                    while (read < raw.Length) { int n = fs.Read(raw, read, raw.Length - read); if (n <= 0) break; read += n; }
                    text = Encoding.UTF8.GetString(MozLz4(raw));
                }
                else using (var r = new StreamReader(fs, Encoding.UTF8)) text = r.ReadToEnd();
            }
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 }.DeserializeObject(text) as Dictionary<string, object>;
            if (json == null) throw new InvalidDataException("Couldn't read the bookmarks file.");

            if (src.Kind == "firefox") WalkFirefox(json, top, list, true);
            else if (json.ContainsKey("roots") && json["roots"] is Dictionary<string, object> roots)
            {
                foreach (var kv in roots)
                {
                    if (!(kv.Value is Dictionary<string, object> node)) continue;
                    string sub = kv.Key == "bookmark_bar" ? "" : kv.Key == "other" ? "Other bookmarks"
                               : kv.Key == "synced" ? "Mobile bookmarks" : CleanName(Str(node, "name"));
                    WalkChromium(node, sub.Length == 0 ? top : top + "/" + sub, list);
                }
            }
            LastFound = list.Count;
            return Bookmarks.AddMany(list);
        }

        static string Str(Dictionary<string, object> d, string key) => d.ContainsKey(key) ? d[key] as string : null;

        static void WalkChromium(Dictionary<string, object> node, string folder, List<Bookmark> list)
        {
            if (!node.ContainsKey("children") || !(node["children"] is object[] children)) return;
            foreach (var c in children.OfType<Dictionary<string, object>>())
            {
                string type = Str(c, "type");
                if (type == "url")
                {
                    string url = Str(c, "url");
                    if (IsWebUrl(url)) list.Add(new Bookmark { Title = Str(c, "name"), Url = url, Folder = folder });
                }
                else if (type == "folder") WalkChromium(c, folder + "/" + CleanName(Str(c, "name")), list);
            }
        }

        /// <summary>How many bookmarks the last Import() found (including ones Swiftlet already had).</summary>
        public static int LastFound;

        /// <summary>Reads bookmarks straight from Firefox's places.sqlite (works while Firefox is open).</summary>
        static void ReadFirefoxPlaces(string db, string top, List<Bookmark> list)
        {
            string copy = CopyDatabase(db);
            try
            {
                var rows = Sqlite.Query(copy,
                    "SELECT b.id, b.type, b.parent, b.title, b.guid, p.url FROM moz_bookmarks b " +
                    "LEFT JOIN moz_places p ON b.fk = p.id ORDER BY b.parent, b.position");
                var children = new Dictionary<long, List<object[]>>();
                foreach (var r in rows)
                {
                    long parent = Sqlite.Long(r[2]);
                    if (!children.TryGetValue(parent, out var l)) children[parent] = l = new List<object[]>();
                    l.Add(r);
                }
                var roots = new Dictionary<string, string>
                {
                    ["toolbar_____"] = "", ["menu________"] = "Bookmarks menu",
                    ["unfiled_____"] = "Other bookmarks", ["mobile______"] = "Mobile bookmarks"
                };
                foreach (var guid in new[] { "toolbar_____", "menu________", "unfiled_____", "mobile______" })
                {
                    var root = rows.FirstOrDefault(r => Sqlite.Str(r[4]) == guid);
                    if (root == null) continue;
                    string sub = roots[guid];
                    WalkPlaces(children, Sqlite.Long(root[0]), sub.Length == 0 ? top : top + "/" + sub, list, 0);
                }
            }
            finally
            {
                try { Directory.Delete(System.IO.Path.GetDirectoryName(copy), true); } catch { }
            }
        }

        static void WalkPlaces(Dictionary<long, List<object[]>> children, long id, string folder, List<Bookmark> list, int depth)
        {
            if (depth > 64 || !children.TryGetValue(id, out var items)) return;
            foreach (var r in items)
            {
                long type = Sqlite.Long(r[1]);
                if (type == 1)
                {
                    string url = Sqlite.Str(r[5]);
                    if (IsWebUrl(url)) list.Add(new Bookmark { Title = Sqlite.Str(r[3]), Url = url, Folder = folder });
                }
                else if (type == 2)
                {
                    string name = CleanName(Sqlite.Str(r[3]));
                    WalkPlaces(children, Sqlite.Long(r[0]), name.Length == 0 ? folder : folder + "/" + name, list, depth + 1);
                }
            }
        }

        static void WalkFirefox(Dictionary<string, object> node, string folder, List<Bookmark> list, bool isRoot)
        {
            if (!node.ContainsKey("children") || !(node["children"] is object[] children)) return;
            foreach (var c in children.OfType<Dictionary<string, object>>())
            {
                string type = Str(c, "type");
                if (type == "text/x-moz-place")
                {
                    string url = Str(c, "uri");
                    if (IsWebUrl(url)) list.Add(new Bookmark { Title = Str(c, "title"), Url = url, Folder = folder });
                }
                else if (type == "text/x-moz-place-container")
                {
                    string sub;
                    if (isRoot)
                    {
                        string root = Str(c, "root");
                        sub = root == "toolbarFolder" ? "" : root == "bookmarksMenuFolder" ? "Bookmarks menu"
                            : root == "unfiledBookmarksFolder" ? "Other bookmarks" : root == "mobileFolder" ? "Mobile bookmarks"
                            : CleanName(Str(c, "title"));
                    }
                    else sub = CleanName(Str(c, "title"));
                    WalkFirefox(c, sub.Length == 0 ? folder : folder + "/" + sub, list, false);
                }
            }
        }

        static bool IsWebUrl(string u) =>
            !string.IsNullOrEmpty(u) && (u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                                         u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                                         u.StartsWith("file:", StringComparison.OrdinalIgnoreCase));

        /// <summary>Firefox's .jsonlz4 = "mozLz40\0" + uint32 size + one LZ4 block.</summary>
        static byte[] MozLz4(byte[] src)
        {
            if (src.Length < 12 || Encoding.ASCII.GetString(src, 0, 7) != "mozLz40") throw new InvalidDataException("Not a Firefox bookmark backup.");
            int outLen = BitConverter.ToInt32(src, 8);
            var dst = new byte[outLen];
            int s = 12, d = 0;
            while (s < src.Length)
            {
                int token = src[s++];
                int lit = token >> 4;
                if (lit == 15) { int b; do { b = src[s++]; lit += b; } while (b == 255); }
                Buffer.BlockCopy(src, s, dst, d, lit);
                s += lit; d += lit;
                if (s >= src.Length) break;
                int offset = src[s] | (src[s + 1] << 8);
                s += 2;
                int len = token & 15;
                if (len == 15) { int b; do { b = src[s++]; len += b; } while (b == 255); }
                len += 4;
                int m = d - offset;
                for (int i = 0; i < len; i++) dst[d++] = dst[m++]; // byte-by-byte: matches may overlap
            }
            if (d == outLen) return dst;
            var trimmed = new byte[d];
            Buffer.BlockCopy(dst, 0, trimmed, 0, d);
            return trimmed;
        }

        static readonly Regex HtmlToken = new Regex(
            @"<H3(?<attrs>[^>]*)>(?<f>.*?)</H3>|(?<close></DL>)|<A\s(?<a>[^>]*)>(?<t>.*?)</A>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        static readonly Regex HrefAttr = new Regex(@"HREF\s*=\s*""(?<u>[^""]*)""", RegexOptions.IgnoreCase);

        /// <summary>Imports a Netscape-format bookmarks HTML file (what every browser exports).</summary>
        public static int ImportHtml(string path)
        {
            string html = File.ReadAllText(path);
            string top = "Imported from " + System.IO.Path.GetFileNameWithoutExtension(path);
            var stack = new List<string>();
            var list = new List<Bookmark>();
            foreach (Match m in HtmlToken.Matches(html))
            {
                if (m.Groups["f"].Success)
                {
                    bool toolbar = m.Groups["attrs"].Value.IndexOf("PERSONAL_TOOLBAR_FOLDER", StringComparison.OrdinalIgnoreCase) >= 0;
                    stack.Add(toolbar && stack.Count == 0 ? "" : CleanName(WebUtility.HtmlDecode(m.Groups["f"].Value)));
                }
                else if (m.Groups["close"].Success)
                {
                    if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                }
                else
                {
                    var h = HrefAttr.Match(m.Groups["a"].Value);
                    if (!h.Success) continue;
                    string url = WebUtility.HtmlDecode(h.Groups["u"].Value);
                    if (!IsWebUrl(url)) continue;
                    string sub = string.Join("/", stack.Where(x => x.Length > 0));
                    list.Add(new Bookmark
                    {
                        Title = WebUtility.HtmlDecode(Regex.Replace(m.Groups["t"].Value, "<[^>]+>", "")).Trim(),
                        Url = url,
                        Folder = sub.Length == 0 ? top : top + "/" + sub
                    });
                }
            }
            return Bookmarks.AddMany(list);
        }

        // ---------------------------------------------------------------- history

        /// <summary>Folder of the browser profile that a source belongs to.</summary>
        static string ProfileDir(Source src) =>
            src.Kind == "firefox" && src.Path.EndsWith(".jsonlz4", StringComparison.OrdinalIgnoreCase)
                ? System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(src.Path))
                : System.IO.Path.GetDirectoryName(src.Path);

        /// <summary>Copies a (possibly locked) database and its journal files to a temp folder.</summary>
        static string CopyDatabase(string db)
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "swiftlet-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string target = System.IO.Path.Combine(dir, System.IO.Path.GetFileName(db));
            foreach (var suffix in new[] { "", "-wal", "-journal" })
            {
                string from = db + suffix;
                if (!File.Exists(from)) continue;
                using (var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var dst = File.Create(target + suffix))
                    src.CopyTo(dst);
            }
            return target;
        }

        /// <summary>Imports browsing history (up to 20,000 most recent pages). Returns how many entries were added.</summary>
        public static int ImportHistory(Source src)
        {
            bool firefox = src.Kind == "firefox";
            string db = System.IO.Path.Combine(ProfileDir(src), firefox ? "places.sqlite" : "History");
            if (!File.Exists(db)) throw new FileNotFoundException("No history database found for " + src.Name + ".");
            string copy = CopyDatabase(db);
            var list = new List<HistoryEntry>();
            try
            {
                string sql = firefox
                    ? "SELECT url, title, last_visit_date FROM moz_places WHERE last_visit_date IS NOT NULL AND hidden = 0 ORDER BY last_visit_date DESC LIMIT 20000"
                    : "SELECT url, title, last_visit_time FROM urls WHERE last_visit_time > 0 AND hidden = 0 ORDER BY last_visit_time DESC LIMIT 20000";
                foreach (var r in Sqlite.Query(copy, sql))
                {
                    string url = Sqlite.Str(r[0]);
                    if (!IsWebUrl(url)) continue;
                    string title = Sqlite.Str(r[1]);
                    long t = Sqlite.Long(r[2]);
                    // Firefox: microseconds since 1970. Chromium: microseconds since 1601.
                    long ms = firefox ? t / 1000 : t / 1000 - 11644473600000L;
                    if (ms <= 0) continue;
                    list.Add(new HistoryEntry { Url = url, Title = string.IsNullOrWhiteSpace(title) ? url : title, Time = ms });
                }
            }
            finally
            {
                try { Directory.Delete(System.IO.Path.GetDirectoryName(copy), true); } catch { }
            }
            return History.Merge(list);
        }

        /// <summary>Writes history as CSV (time, title, url).</summary>
        public static void ExportHistoryCsv(string path)
        {
            var sb = new StringBuilder("time,title,url\r\n");
            var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            foreach (var h in History.All.AsEnumerable().Reverse())
                sb.Append(epoch.AddMilliseconds(h.Time).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")).Append(',')
                  .Append(Vault.Csv(h.Title)).Append(',').Append(Vault.Csv(h.Url)).Append("\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        // ---------------------------------------------------------------- settings (home page, search engine)

        static string MapEngine(string s)
        {
            s = (s ?? "").ToLowerInvariant();
            if (s.Contains("google")) return "google";
            if (s.Contains("bing")) return "bing";
            if (s.Contains("duckduckgo") || s.Contains("ddg")) return "duckduckgo";
            if (s.Contains("brave")) return "brave";
            return null;
        }

        static object Dig(object o, params string[] path)
        {
            foreach (var p in path)
            {
                if (!(o is Dictionary<string, object> d) || !d.TryGetValue(p, out o)) return null;
            }
            return o;
        }

        static string ReadShared(string file)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(fs, Encoding.UTF8)) return r.ReadToEnd();
        }

        /// <summary>Imports the home page and default search engine. Returns a short description of what changed.</summary>
        public static string ImportSettings(Source src)
        {
            string profile = ProfileDir(src);
            string home = null, engine = null;
            if (src.Kind == "firefox")
            {
                string prefs = System.IO.Path.Combine(profile, "prefs.js");
                if (File.Exists(prefs))
                {
                    var m = Regex.Match(ReadShared(prefs), "user_pref\\(\"browser\\.startup\\.homepage\",\\s*\"([^\"]*)\"\\)");
                    if (m.Success) home = m.Groups[1].Value.Split('|').FirstOrDefault(IsWebUrl);
                }
                string search = System.IO.Path.Combine(profile, "search.json.mozlz4");
                if (File.Exists(search))
                {
                    try
                    {
                        byte[] raw;
                        using (var fs = new FileStream(search, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        { raw = new byte[fs.Length]; int read = 0; while (read < raw.Length) { int n = fs.Read(raw, read, raw.Length - read); if (n <= 0) break; read += n; } }
                        var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(Encoding.UTF8.GetString(MozLz4(raw)));
                        engine = MapEngine((Dig(d, "metaData", "defaultEngineId") ?? Dig(d, "metaData", "current")) as string);
                    }
                    catch { }
                }
            }
            else
            {
                string prefs = System.IO.Path.Combine(profile, "Preferences");
                if (File.Exists(prefs))
                {
                    var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 1000 }.DeserializeObject(ReadShared(prefs));
                    bool ntp = Dig(d, "homepage_is_newtabpage") is bool b && b;
                    string hp = Dig(d, "homepage") as string;
                    if (!ntp && IsWebUrl(hp)) home = hp;
                    engine = MapEngine((Dig(d, "default_search_provider_data", "template_url_data", "url") as string)
                                       ?? (Dig(d, "default_search_provider_data", "template_url_data", "keyword") as string));
                }
            }
            var changed = new List<string>();
            if (home != null) { AppSettings.Current.HomePage = home; changed.Add("home page"); }
            if (engine != null) { AppSettings.Current.SearchEngine = engine; changed.Add("search engine (" + AppSettings.Engines[engine][0] + ")"); }
            if (changed.Count > 0) AppSettings.Save();
            return changed.Count > 0 ? string.Join(" and ", changed) : null;
        }

        /// <summary>Writes all bookmarks as a standard HTML file that any browser can import.</summary>
        public static void ExportHtml(string path)
        {
            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE NETSCAPE-Bookmark-file-1>\r\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\r\n");
            sb.Append("<TITLE>Bookmarks</TITLE>\r\n<H1>Bookmarks</H1>\r\n<DL><p>\r\n");
            sb.Append("    <DT><H3 PERSONAL_TOOLBAR_FOLDER=\"true\">Bookmarks bar</H3>\r\n    <DL><p>\r\n");
            WriteFolder(sb, Bookmarks.Root, 2);
            sb.Append("    </DL><p>\r\n</DL><p>\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        static void WriteFolder(StringBuilder sb, Bookmark folder, int depth)
        {
            string pad = new string(' ', depth * 4);
            foreach (var n in folder.Children)
            {
                if (n.IsFolder)
                {
                    sb.Append(pad).Append("<DT><H3>").Append(WebUtility.HtmlEncode(n.Title)).Append("</H3>\r\n")
                      .Append(pad).Append("<DL><p>\r\n");
                    WriteFolder(sb, n, depth + 1);
                    sb.Append(pad).Append("</DL><p>\r\n");
                }
                else
                    sb.Append(pad).Append("<DT><A HREF=\"").Append(WebUtility.HtmlEncode(n.Url)).Append("\">")
                      .Append(WebUtility.HtmlEncode(n.Title)).Append("</A>\r\n");
            }
        }
    }

    // ====================================================================== updates

    /// <summary>Checks a GitHub repo's latest release and installs its .zip over the current folder.</summary>
    static class Updater
    {
        public class Release
        {
            public Version Version;
            public string Tag, ZipUrl, SetupUrl, PageUrl;
        }

        public static Version CurrentVersion
        {
            get { var v = Assembly.GetExecutingAssembly().GetName().Version; return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        }

        static Version ParseTag(string tag)
        {
            string t = (tag ?? "").Trim().TrimStart('v', 'V');
            int cut = t.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut > 0) t = t.Substring(0, cut);
            if (!t.Contains(".")) t += ".0";
            return Version.TryParse(t, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
        }

        /// <summary>Returns the newer release, or null if this version is current. Throws on network/API errors.</summary>
        public static async Task<Release> CheckAsync(string repo)
        {
            repo = (repo ?? "").Trim().Trim('/');
            if (repo.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) repo = repo.Substring(19).Trim('/');
            if (repo.Split('/').Length != 2) throw new ArgumentException("Set the update source as owner/repo, for example keshav/Swiftlet.");

            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) })
            {
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Swiftlet-Updater");
                http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                var resp = await http.GetAsync("https://api.github.com/repos/" + repo + "/releases/latest");
                if ((int)resp.StatusCode == 404) throw new Exception("No releases found in " + repo + " (or the repository is private).");
                resp.EnsureSuccessStatusCode();
                var d = new JavaScriptSerializer().DeserializeObject(await resp.Content.ReadAsStringAsync()) as Dictionary<string, object>;
                if (d == null) throw new Exception("Unexpected reply from GitHub.");

                var rel = new Release
                {
                    Tag = d.ContainsKey("tag_name") ? d["tag_name"] as string : null,
                    PageUrl = d.ContainsKey("html_url") ? d["html_url"] as string : null
                };
                rel.Version = ParseTag(rel.Tag);
                if (d.ContainsKey("assets") && d["assets"] is object[] assets)
                    foreach (var a in assets.OfType<Dictionary<string, object>>())
                    {
                        string name = (a.ContainsKey("name") ? a["name"] as string : "") ?? "";
                        string link = a.ContainsKey("browser_download_url") ? a["browser_download_url"] as string : null;
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && rel.ZipUrl == null) rel.ZipUrl = link;
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && name.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0) rel.SetupUrl = link;
                    }
                if (rel.Version == null || (rel.ZipUrl == null && rel.SetupUrl == null)) throw new Exception("The latest release has no version tag or no download.");
                return rel.Version > CurrentVersion ? rel : null;
            }
        }

        /// <summary>True when Swiftlet was installed with Swiftlet-Setup.exe (it has an uninstaller next to it).</summary>
        public static bool IsInstalled => File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "unins000.exe"));

        /// <summary>
        /// Installed copies: download Swiftlet-Setup.exe and run it silently into the same folder once Swiftlet has closed
        /// (the installer reopens Swiftlet). Portable copies: download the zip and copy the files over.
        /// </summary>
        public static async Task InstallAsync(Release rel)
        {
            string work = Path.Combine(Path.GetTempPath(), "swiftlet-update-" + rel.Version);
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            int pid = Process.GetCurrentProcess().Id;
            string waitForExit =
                "@echo off\r\n" +
                ":wait\r\n" +
                "tasklist /FI \"PID eq " + pid + "\" 2>nul | find \"" + pid + "\" >nul && (timeout /t 1 /nobreak >nul & goto wait)\r\n" +
                "timeout /t 2 /nobreak >nul\r\n";

            if (IsInstalled && rel.SetupUrl != null)
            {
                string setup = Path.Combine(work, "Swiftlet-Setup.exe");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
                {
                    http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Swiftlet-Updater");
                    File.WriteAllBytes(setup, await http.GetByteArrayAsync(rel.SetupUrl));
                }
                string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                bool allUsers = dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StringComparison.OrdinalIgnoreCase) ||
                                dir.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), StringComparison.OrdinalIgnoreCase);
                string runSetup = "\"" + setup + "\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART " + (allUsers ? "/ALLUSERS" : "/CURRENTUSER") + " /DIR=\"" + dir + "\"\r\n";
                string cmd = Path.Combine(work, "apply.cmd");
                File.WriteAllText(cmd, waitForExit + runSetup, Encoding.ASCII);
                Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + cmd + "\"")
                {
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
                });
                MarkRestoreSession();
                Application.Exit();
                return;
            }
            if (rel.ZipUrl == null) throw new Exception("This release only has an installer. Download it from " + rel.PageUrl);
            string zip = Path.Combine(work, "update.zip");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Swiftlet-Updater");
                File.WriteAllBytes(zip, await http.GetByteArrayAsync(rel.ZipUrl));
            }
            string src = Path.Combine(work, "files");
            ZipFile.ExtractToDirectory(zip, src);
            if (!File.Exists(Path.Combine(src, "Swiftlet.exe")))
            {
                var inner = Directory.GetDirectories(src).FirstOrDefault(d => File.Exists(Path.Combine(d, "Swiftlet.exe")));
                if (inner == null) throw new Exception("The update package doesn't contain Swiftlet.exe.");
                src = inner;
            }

            string appDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string exe = Application.ExecutablePath;
            string script = Path.Combine(work, "apply.cmd");
            File.WriteAllText(script,
                waitForExit +
                "robocopy \"" + src + "\" \"" + appDir + "\" /E /R:3 /W:1 /NFL /NDL /NJH /NJS /NP >nul\r\n" +
                "start \"\" \"" + exe + "\"\r\n", Encoding.ASCII);
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + script + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            });
            MarkRestoreSession();
            Application.Exit();
        }

        /// <summary>Restart Swiftlet (used when a setting needs a fresh engine).</summary>
        /// <summary>The next start reopens the tabs that were open (Swiftlet is closing for an update or restart).</summary>
        public static void MarkRestoreSession()
        {
            try { File.WriteAllText(Path.Combine(AppEnv.DataDir, "restore-session-next-start"), DateTime.Now.ToString("o")); } catch { }
        }

        public static void Restart()
        {
            MarkRestoreSession();
            string exe = Application.ExecutablePath;
            Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 2 /nobreak >nul & start \"\" \"" + exe + "\"")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
            });
            Application.Exit();
        }
    }
}
