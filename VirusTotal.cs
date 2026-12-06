using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Swiftlet
{
    /// <summary>
    /// Checks finished downloads with VirusTotal (70+ antivirus engines), using the user's own free API key.
    /// First it asks VirusTotal about the file's SHA-256 fingerprint (nothing is uploaded); only files VirusTotal
    /// hasn't seen before are uploaded, and only if they're under the size limit and uploading is allowed.
    /// Scans run one at a time to stay inside the free plan's limit (4 requests a minute).
    /// </summary>
    static class VirusTotal
    {
        const string Api = "https://www.virustotal.com/api/v3/";
        static string KeyFile => Path.Combine(AppEnv.DataDir, "virustotal.key");
        static readonly Queue<DownloadItem> queue = new Queue<DownloadItem>();
        static bool running;
        static DateTime lastCall = DateTime.MinValue;
        public static event Action Changed;

        // ------------------------------------------------------------------ API key (encrypted for this Windows user)

        public static bool HasKey => File.Exists(KeyFile);

        public static string Key
        {
            get
            {
                try
                {
                    if (!File.Exists(KeyFile)) return null;
                    var plain = ProtectedData.Unprotect(File.ReadAllBytes(KeyFile), Encoding.UTF8.GetBytes("Swiftlet.VT"), DataProtectionScope.CurrentUser);
                    return Encoding.UTF8.GetString(plain);
                }
                catch { return null; }
            }
        }

        public static void SetKey(string key)
        {
            key = (key ?? "").Trim();
            if (key.Length == 0) { try { File.Delete(KeyFile); } catch { } return; }
            var enc = ProtectedData.Protect(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes("Swiftlet.VT"), DataProtectionScope.CurrentUser);
            File.WriteAllBytes(KeyFile, enc);
        }

        public static long LimitBytes => Math.Max(1, AppSettings.Current.VtMaxMB) * 1024L * 1024L;

        // ------------------------------------------------------------------ scanning

        /// <summary>Called when a download finishes: scans it if automatic scanning is on.</summary>
        public static void OnFinished(DownloadItem d)
        {
            if (AppSettings.Current.VtEnabled && HasKey && !d.Private) Scan(d);
        }

        /// <summary>Adds a download to the scan queue.</summary>
        public static void Scan(DownloadItem d)
        {
            if (d == null || !d.FileExists) return;
            if (!HasKey) { Set(d, "error", "Add your VirusTotal API key in Settings → VirusTotal"); return; }
            if (queue.Contains(d) || d.VtLevel == "scanning") return;
            Set(d, "scanning", "Waiting to scan…");
            queue.Enqueue(d);
            if (!running) _ = RunQueue();
        }

        static void Set(DownloadItem d, string level, string text, string link = null)
        {
            d.VtLevel = level;
            d.VtStatus = text;
            if (link != null) d.VtLink = link;
            Downloads.SaveAndNotify();
            Changed?.Invoke();
        }

        static async Task RunQueue()
        {
            running = true;
            try
            {
                while (queue.Count > 0)
                {
                    var d = queue.Dequeue();
                    try { await ScanOne(d); }
                    catch (Exception ex) { Set(d, "error", "VirusTotal check failed: " + ex.Message); }
                }
            }
            finally { running = false; }
        }

        static async Task Throttle()
        {
            // free API: 4 requests a minute
            var wait = TimeSpan.FromSeconds(16) - (DateTime.Now - lastCall);
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            lastCall = DateTime.Now;
        }

        static HttpClient Client()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
            http.DefaultRequestHeaders.Add("x-apikey", Key ?? "");
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Swiftlet/" + Updater.CurrentVersion);
            return http;
        }

        static async Task ScanOne(DownloadItem d)
        {
            if (!d.FileExists) { Set(d, "error", "File was moved or deleted"); return; }
            long size = new FileInfo(d.Path).Length;

            Set(d, "scanning", "Checking with VirusTotal…");
            string sha;
            using (var s = File.OpenRead(d.Path))
            using (var h = SHA256.Create())
                sha = BitConverter.ToString(await Task.Run(() => h.ComputeHash(s))).Replace("-", "").ToLowerInvariant();
            d.Sha256 = sha;
            string link = "https://www.virustotal.com/gui/file/" + sha;

            using (var http = Client())
            {
                // 1. does VirusTotal already know this file? (nothing uploaded)
                await Throttle();
                var resp = await http.GetAsync(Api + "files/" + sha);
                if (resp.StatusCode == HttpStatusCode.OK)
                {
                    Report(d, ParseStats(await resp.Content.ReadAsStringAsync(), "last_analysis_stats"), link);
                    return;
                }
                if (resp.StatusCode == HttpStatusCode.Unauthorized || resp.StatusCode == HttpStatusCode.Forbidden)
                { Set(d, "error", "VirusTotal rejected the API key — check it in Settings"); return; }
                if ((int)resp.StatusCode == 429) { Set(d, "error", "VirusTotal daily limit reached — try again later"); return; }
                if (resp.StatusCode != HttpStatusCode.NotFound) { Set(d, "error", "VirusTotal error " + (int)resp.StatusCode); return; }

                // 2. unknown file: upload it, if allowed and small enough
                if (!AppSettings.Current.VtUpload)
                { Set(d, "skipped", "Not known to VirusTotal (uploading is off in Settings)", link); return; }
                if (size > LimitBytes)
                {
                    Set(d, "skipped", "Not scanned: " + Downloads.Size(size) + " is over the " + AppSettings.Current.VtMaxMB + " MB VirusTotal limit");
                    Skipped?.Invoke(d);
                    return;
                }

                Set(d, "scanning", "Uploading to VirusTotal…");
                string uploadUrl = Api + "files";
                if (size > 32L * 1024 * 1024) // big files go to a one-time upload address
                {
                    await Throttle();
                    var u = await http.GetStringAsync(Api + "files/upload_url");
                    uploadUrl = (new JavaScriptSerializer().DeserializeObject(u) as Dictionary<string, object>)?["data"] as string ?? uploadUrl;
                }
                await Throttle();
                string analysisId;
                using (var form = new MultipartFormDataContent())
                using (var fs = File.OpenRead(d.Path))
                {
                    form.Add(new StreamContent(fs), "file", Path.GetFileName(d.Path));
                    var up = await http.PostAsync(uploadUrl, form);
                    string body = await up.Content.ReadAsStringAsync();
                    if (!up.IsSuccessStatusCode) { Set(d, "error", "Upload failed (" + (int)up.StatusCode + ")"); return; }
                    var data = (new JavaScriptSerializer().DeserializeObject(body) as Dictionary<string, object>)?["data"] as Dictionary<string, object>;
                    analysisId = data?["id"] as string;
                }
                if (analysisId == null) { Set(d, "error", "VirusTotal didn't return a result"); return; }

                // 3. wait for the engines (usually 1–3 minutes)
                for (int i = 0; i < 40; i++)
                {
                    Set(d, "scanning", "VirusTotal is scanning… (" + (i * 16 / 60) + " min)");
                    await Throttle();
                    string a = await http.GetStringAsync(Api + "analyses/" + analysisId);
                    var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(a) as Dictionary<string, object>;
                    var attrs = (root?["data"] as Dictionary<string, object>)?["attributes"] as Dictionary<string, object>;
                    if (attrs != null && attrs.TryGetValue("status", out var st) && (st as string) == "completed")
                    {
                        Report(d, attrs.TryGetValue("stats", out var stats) ? stats as Dictionary<string, object> : null, link);
                        return;
                    }
                }
                Set(d, "error", "VirusTotal is taking too long — open the report later", link);
            }
        }

        public static event Action<DownloadItem> Skipped;
        public static event Action<DownloadItem> Flagged;

        static Dictionary<string, object> ParseStats(string json, string key)
        {
            var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as Dictionary<string, object>;
            var attrs = (root?["data"] as Dictionary<string, object>)?["attributes"] as Dictionary<string, object>;
            return attrs != null && attrs.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
        }

        static int Num(Dictionary<string, object> s, string k) => s != null && s.TryGetValue(k, out var v) ? Convert.ToInt32(v) : 0;

        static void Report(DownloadItem d, Dictionary<string, object> stats, string link)
        {
            int bad = Num(stats, "malicious"), sus = Num(stats, "suspicious");
            int total = bad + sus + Num(stats, "undetected") + Num(stats, "harmless");
            if (bad > 0)
            {
                Set(d, "bad", "VirusTotal: " + bad + " of " + total + " antivirus engines say this file is malicious", link);
                Flagged?.Invoke(d);
            }
            else if (sus > 0) Set(d, "suspicious", "VirusTotal: " + sus + " of " + total + " engines find it suspicious", link);
            else Set(d, "clean", "VirusTotal: clean (0 of " + total + " engines)", link);
        }
    }
}
