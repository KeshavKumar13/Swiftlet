using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace Swiftlet
{
    class DownloadItem
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Url, Path, Name, Mime, State = "progress", Error;   // State: progress, paused, done, failed, cancelled
        public long Total, Received, Started, Finished;
        public double Speed;                                               // bytes per second
        [ScriptIgnore] public bool Private;
        [ScriptIgnore] public CoreWebView2DownloadOperation Op;
        [ScriptIgnore] public string ReplaceTarget;                       // "Replace" chosen: moved over the old file when done
        [ScriptIgnore] public long LastBytes, LastTick;
        [ScriptIgnore] public Action Sync;                                 // re-reads the engine's state
        [ScriptIgnore] public CoreWebView2 Core;                           // the page that started it
        [ScriptIgnore] public bool NeedsOk, OkPrompted;                    // SmartScreen is waiting for "Keep"
        [ScriptIgnore] public int FullSince, OpErrors;
        [ScriptIgnore] public bool SavedByApp;                             // a screenshot, a saved chat…
        public string Sha256, VtLevel, VtStatus, VtLink;                   // VirusTotal result

        public bool Active => State == "progress" || State == "paused";
        public bool FileExists => State == "done" && !string.IsNullOrEmpty(Path) && File.Exists(Path);
    }

    /// <summary>
    /// Swiftlet's download manager: where files go, what happens when a file already exists, progress,
    /// pause/resume/cancel/retry, and the list shown in the downloads panel and on the Downloads page.
    /// </summary>
    static class Downloads
    {
        public static readonly List<DownloadItem> Items = Load();
        public static event Action Changed;
        public static event Action<DownloadItem> Started;
        public static event Action<DownloadItem> Finished;

        static string ListFile => System.IO.Path.Combine(AppEnv.DataDir, "downloads.json");
        static long Now => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

        public static string DefaultFolder
        {
            get
            {
                try
                {
                    if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out IntPtr p) == 0)
                    {
                        string s = Marshal.PtrToStringUni(p);
                        Marshal.FreeCoTaskMem(p);
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
                catch { }
                return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            }
        }

        public static string Folder
        {
            get
            {
                string f = AppSettings.Current.DownloadFolder;
                return string.IsNullOrWhiteSpace(f) ? DefaultFolder : f.Trim();
            }
        }

        static List<DownloadItem> Load()
        {
            try
            {
                if (File.Exists(ListFile))
                {
                    var list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<List<DownloadItem>>(File.ReadAllText(ListFile)) ?? new List<DownloadItem>();
                    foreach (var d in list.Where(d => d.Active)) { d.State = "failed"; d.Error = "Interrupted when Swiftlet closed"; }
                    return list;
                }
            }
            catch { }
            return new List<DownloadItem>();
        }

        public static void Save()
        {
            try
            {
                var keep = Items.Where(d => !d.Private).Take(300).ToList();
                File.WriteAllText(ListFile, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(keep));
            }
            catch { }
        }

        static DateTime lastNotify;
        static void Notify(bool force)
        {
            if (!force && (DateTime.Now - lastNotify).TotalMilliseconds < 250) return;
            lastNotify = DateTime.Now;
            Changed?.Invoke();
        }

        public static void SaveAndNotify() { Save(); Notify(true); }

        /// <summary>Lists a file Swiftlet saved itself (like a screenshot) with the downloads.</summary>
        public static void AddSaved(string path, string fromUrl)
        {
            long size = 0;
            try { size = new FileInfo(path).Length; } catch { }
            Items.Insert(0, new DownloadItem
            {
                Url = fromUrl, Path = path, Name = System.IO.Path.GetFileName(path), State = "done",
                Total = size, Received = size, Started = Now, Finished = Now, SavedByApp = true
            });
            Save();
            Notify(true);
        }

        // file types Windows SmartScreen may ask about before they're kept
        static readonly HashSet<string> Risky = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".appxbundle", ".bat", ".cmd", ".com", ".scr", ".pif", ".ps1", ".vbs",
            ".vbe", ".js", ".jse", ".wsf", ".hta", ".jar", ".dll", ".reg", ".lnk", ".cpl", ".msc", ".application", ".appref-ms"
        };
        public static bool IsRisky(string name) => Risky.Contains(System.IO.Path.GetExtension(name ?? ""));

        /// <summary>Opens the engine's own download panel, where SmartScreen's "Keep" button is.</summary>
        public static DateTime ConfirmAt = DateTime.MinValue;
        public static DateTime RiskyStartAt = DateTime.MinValue;   // a program started downloading (the engine shows its panel)

        public static void Confirm(DownloadItem d)
        {
            ConfirmAt = DateTime.Now;
            try { d.Core?.OpenDefaultDownloadDialog(); d.OkPrompted = true; } catch { }
        }

        public static DownloadItem Find(string id) => Items.FirstOrDefault(d => d.Id == id);

        static string Unique(string path)
        {
            if (!File.Exists(path)) return path;
            string dir = System.IO.Path.GetDirectoryName(path), name = System.IO.Path.GetFileNameWithoutExtension(path), ext = System.IO.Path.GetExtension(path);
            for (int i = 1; i < 10000; i++)
            {
                string p = System.IO.Path.Combine(dir, name + " (" + i + ")" + ext);
                if (!File.Exists(p)) return p;
            }
            return path;
        }

        static string CleanName(string name)
        {
            foreach (var c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim().TrimEnd('.');
            return string.IsNullOrEmpty(name) ? "download" : name;
        }

        /// <summary>Decides where a download goes (asking only if needed) and starts tracking it.</summary>
        public static void OnDownloadStarting(Form owner, CoreWebView2 core, CoreWebView2DownloadStartingEventArgs e, bool isPrivate, Action<DownloadItem> afterStart)
        {
            var st = AppSettings.Current;
            var op = e.DownloadOperation;
            string name = CleanName(System.IO.Path.GetFileName(e.ResultFilePath ?? "") ?? "download");
            string folder = Folder;
            try { Directory.CreateDirectory(folder); } catch { folder = DefaultFolder; }
            string target = System.IO.Path.Combine(folder, name);
            bool exists = File.Exists(target) || Items.Any(d => d.Active && string.Equals(d.Path, target, StringComparison.OrdinalIgnoreCase));
            string mode = st.DownloadConflict ?? "ask";

            // most downloads need no question: decide right here, without holding the download back
            if (!st.AskWhereToSave && (!exists || mode != "ask"))
            {
                string replace = null;
                if (exists)
                {
                    if (mode == "replace" && File.Exists(target)) replace = target;
                    target = Unique(target);
                }
                Start(e, core, op, target, replace, isPrivate, afterStart);
                return;
            }

            // a question is needed: hold the download until it's answered
            e.Handled = !IsRisky(name); // set before waiting
            if (!e.Handled) RiskyStartAt = DateTime.Now;
            var deferral = e.GetDeferral();
            owner.BeginInvoke((Action)(() =>
            {
                try
                {
                    string replaceTarget = null;
                    if (st.AskWhereToSave)
                    {
                        string ext = System.IO.Path.GetExtension(name);
                        using (var dlg = new SaveFileDialog
                        {
                            FileName = name, InitialDirectory = folder, Title = "Save as", OverwritePrompt = true, AddExtension = true,
                            Filter = (ext.Length > 0 ? ext.TrimStart('.').ToUpperInvariant() + " file|*" + ext + "|" : "") + "All files|*.*"
                        })
                        {
                            if (dlg.ShowDialog(owner) != DialogResult.OK) { e.Cancel = true; return; }
                            target = dlg.FileName;
                            if (File.Exists(target)) { replaceTarget = target; target = Unique(target); } // the dialog already asked
                        }
                    }
                    else
                    {
                        int pick = Msg.Choose(owner, "“" + name + "” is already in " + folder + ".\n\nReplace it, or keep both files?",
                            "File already exists", MessageBoxIcon.Question, "Replace", "Keep both", "Cancel");
                        if (pick == 2) { e.Cancel = true; return; }
                        if (pick == 0 && File.Exists(target)) replaceTarget = target;
                        target = Unique(target);
                    }
                    Start(e, core, op, target, replaceTarget, isPrivate, afterStart);
                }
                catch (Exception ex) { Debug.WriteLine(ex); }
                finally { deferral.Complete(); }
            }));
        }

        static void Start(CoreWebView2DownloadStartingEventArgs e, CoreWebView2 core, CoreWebView2DownloadOperation op, string target, string replaceTarget,
            bool isPrivate, Action<DownloadItem> afterStart)
        {
            e.ResultFilePath = target;
            // Swiftlet shows its own panel. Programs and scripts also get the engine's panel, because Windows
            // SmartScreen may ask there whether to keep the file, and the download waits until you answer.
            e.Handled = !IsRisky(target);
            if (!e.Handled) RiskyStartAt = DateTime.Now;
            var d = Track(op, target, replaceTarget, isPrivate);
            d.Core = core;
            afterStart?.Invoke(d);
        }

        /// <summary>Expected size, or 0 when unknown (works whatever numeric type the SDK uses).</summary>
        static long TotalOf(CoreWebView2DownloadOperation op)
        {
            try { object v = op.TotalBytesToReceive; return v == null ? 0 : Math.Max(0, Convert.ToInt64(v)); }
            catch { return 0; }
        }

        static DownloadItem Track(CoreWebView2DownloadOperation op, string target, string replaceTarget, bool isPrivate)
        {
            var d = new DownloadItem
            {
                Url = op.Uri, Path = target, Name = System.IO.Path.GetFileName(replaceTarget ?? target), Mime = op.MimeType,
                Total = TotalOf(op), Started = Now, Private = isPrivate, Op = op,
                ReplaceTarget = replaceTarget, LastTick = Environment.TickCount
            };
            Items.Insert(0, d);
            op.BytesReceivedChanged += (s, a) =>
            {
                d.Received = op.BytesReceived;
                if (d.Total <= 0) d.Total = TotalOf(op);
                int tick = Environment.TickCount;
                if (tick - d.LastTick >= 700)
                {
                    double inst = (d.Received - d.LastBytes) * 1000.0 / Math.Max(1, tick - d.LastTick);
                    d.Speed = d.Speed <= 0 ? inst : d.Speed * 0.6 + inst * 0.4;
                    d.LastBytes = d.Received;
                    d.LastTick = tick;
                }
                Notify(false);
            };
            d.Sync = () =>
            {
                if (d.State == "done") return; // already finished (late or stray engine events change nothing)
                switch (op.State)
                {
                    case CoreWebView2DownloadState.Completed:
                        string result = d.Path;
                        try { result = op.ResultFilePath; d.Received = op.BytesReceived; } catch { }
                        Finish(d, result);
                        return; // Finish saves and tells the screens
                    case CoreWebView2DownloadState.Interrupted:
                        d.Speed = 0;
                        if (d.NeedsOk) try { d.Core?.CloseDefaultDownloadDialog(); } catch { }
                        d.NeedsOk = false;
                        if (op.InterruptReason == CoreWebView2DownloadInterruptReason.UserPaused) d.State = "paused";
                        else if (op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled) { d.State = "cancelled"; d.Op = null; }
                        else
                        {
                            d.State = op.CanResume ? "paused" : "failed";
                            d.Error = Friendly(op.InterruptReason.ToString());
                            if (!op.CanResume) d.Op = null;
                        }
                        break;
                    default:
                        d.State = "progress";
                        d.Error = null;
                        break;
                }
                Save();
                Notify(true);
            };
            op.StateChanged += (s, a) => d.Sync();
            Save();
            Notify(true);
            Started?.Invoke(d);
            StartPolling();
            return d;
        }

        /// <summary>A download is complete (told by the engine, or found finished on disk).</summary>
        static void Finish(DownloadItem d, string path)
        {
            if (d.State == "done") return;
            d.State = "done";
            if (!string.IsNullOrEmpty(path)) d.Path = path;
            if (d.Total <= 0) d.Total = d.Received;
            if (d.Received <= 0 && File.Exists(d.Path)) d.Received = d.Total = new FileInfo(d.Path).Length;
            d.Finished = Now;
            d.Speed = 0;
            d.Error = null;
            if (d.ReplaceTarget != null)
            {
                try
                {
                    File.Delete(d.ReplaceTarget);
                    File.Move(d.Path, d.ReplaceTarget);
                    d.Path = d.ReplaceTarget;
                }
                catch { }
            }
            d.Name = System.IO.Path.GetFileName(d.Path);
            d.Op = null;
            if (d.NeedsOk) try { d.Core?.CloseDefaultDownloadDialog(); } catch { } // "Keep" was clicked
            d.NeedsOk = false;
            Save();
            Notify(true);
            Finished?.Invoke(d);
            var done = d;
            Application.OpenForms.Cast<Form>().FirstOrDefault()?.BeginInvoke((Action)(() => VirusTotal.OnFinished(done)));
        }

        /// <summary>The file is already complete in its folder (the engine just didn't say so).</summary>
        static bool CompleteOnDisk(DownloadItem d)
        {
            try
            {
                if (string.IsNullOrEmpty(d.Path) || !File.Exists(d.Path)) return false;
                long len = new FileInfo(d.Path).Length;
                return d.Total > 0 ? len >= d.Total : len > 0 && len >= d.Received;
            }
            catch { return false; }
        }

        // The engine's progress events don't always arrive, so progress is also read twice a second.
        static Timer poll;
        static void StartPolling()
        {
            if (poll == null)
            {
                poll = new Timer { Interval = 500 };
                poll.Tick += (s, e) =>
                {
                    bool any = false;
                    foreach (var d in Items.ToList())
                    {
                        if (d.Op == null || !d.Active) continue;
                        any = true;
                        try
                        {
                            long got = d.Op.BytesReceived;
                            if (got != d.Received) { d.Received = got; Notify(false); }
                            if (d.Total <= 0) d.Total = TotalOf(d.Op);
                            var state = d.Op.State;
                            d.OpErrors = 0;
                            // All bytes are in but the engine hasn't finished the file. Either it's done and just didn't
                            // say so (then the file is complete on disk), or it's waiting for "Keep" in its own panel
                            // (SmartScreen for programs; for other files, e.g. one that came over an insecure connection).
                            if (state == CoreWebView2DownloadState.InProgress && d.Received > 0 && (d.Total <= 0 ? d.Speed <= 1 : d.Received >= d.Total))
                            {
                                if (d.FullSince == 0) d.FullSince = Environment.TickCount;
                                int waited = Environment.TickCount - d.FullSince;
                                // (never while Windows may still be scanning a file that's to replace another: moving it
                                // during the scan makes the scan fail; the engine's own "done" handles that case)
                                if (waited > 6000 && d.ReplaceTarget == null && !IsRisky(d.Path) && CompleteOnDisk(d)) { Finish(d, d.Path); continue; }
                                if (!d.NeedsOk && waited > (IsRisky(d.Path) ? 4000 : 15000))
                                {
                                    d.NeedsOk = true;
                                    Notify(true);
                                    if (!d.OkPrompted) Confirm(d);
                                }
                            }
                            else d.FullSince = 0;
                            if (state == CoreWebView2DownloadState.Completed && d.State != "done") d.Sync?.Invoke();
                            else if (state == CoreWebView2DownloadState.Interrupted && d.State == "progress") d.Sync?.Invoke();
                        }
                        catch
                        {
                            // the page that started it is gone and the engine can't be asked any more:
                            // go by what's on disk
                            if (++d.OpErrors >= 4)
                            {
                                if (CompleteOnDisk(d)) Finish(d, d.Path);
                                else
                                {
                                    d.State = "failed";
                                    d.Error = "Stopped when its tab closed";
                                    d.Op = null;
                                    Save();
                                    Notify(true);
                                }
                            }
                        }
                    }
                    if (!any) poll.Stop();
                };
            }
            poll.Start();
        }

        static string Friendly(string reason)
        {
            if (reason.StartsWith("Network")) return "Network problem";
            if (reason.StartsWith("Server")) return "Server problem";
            if (reason == "FileNoSpace") return "Disk full";
            if (reason == "FileAccessDenied") return "Can't save to that folder";
            if (reason == "FileMalicious" || reason == "FileSecurityCheckFailed") return "Blocked: may be harmful";
            if (reason == "FileBlockedByPolicy") return "Blocked by policy";
            if (reason.StartsWith("File")) return "File problem";
            return reason;
        }

        // ------------------------------------------------------------------ actions

        /// <summary>Only web addresses can be fetched again (not files a page made itself: blob:/data:).</summary>
        public static bool CanRetry(DownloadItem d) =>
            d?.Url != null && (d.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || d.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        public static void Pause(DownloadItem d) { try { d.Op?.Pause(); } catch { } }
        public static void Resume(DownloadItem d) { try { d.Op?.Resume(); } catch { } }
        public static void Cancel(DownloadItem d)
        {
            try { if (d.Op != null) d.Op.Cancel(); else { d.State = "cancelled"; Save(); Notify(true); } } catch { }
        }

        public static void Open(DownloadItem d)
        {
            if (d.FileExists) try { Process.Start(new ProcessStartInfo(d.Path) { UseShellExecute = true }); } catch { }
        }

        public static void ShowInFolder(DownloadItem d)
        {
            try
            {
                if (!string.IsNullOrEmpty(d.Path) && File.Exists(d.Path)) Process.Start("explorer.exe", "/select,\"" + d.Path + "\"");
                else Process.Start("explorer.exe", "\"" + Folder + "\"");
            }
            catch { }
        }

        public static void Remove(DownloadItem d)
        {
            if (d.Active) Cancel(d);
            Items.Remove(d);
            Save();
            Notify(true);
        }

        public static void ClearFinished()
        {
            Items.RemoveAll(d => !d.Active);
            Save();
            Notify(true);
        }

        public static string Size(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024.0).ToString("0.#") + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.#") + " MB";
            return (b / 1073741824.0).ToString("0.##") + " GB";
        }

        public static string Status(DownloadItem d)
        {
            switch (d.State)
            {
                case "progress":
                    if (d.NeedsOk) return IsRisky(d.Path) ? "Windows SmartScreen is checking this file: click “Keep” in the panel that opened (or Confirm)"
                                                          : "Waiting for your OK: click “Keep” in the panel that opened (or Confirm)";
                    string s = d.Total > 0 ? Size(d.Received) + " of " + Size(d.Total) : Size(d.Received);
                    if (d.Speed > 1)
                    {
                        s += " · " + Size((long)d.Speed) + "/s";
                        if (d.Total > d.Received)
                        {
                            double secs = (d.Total - d.Received) / d.Speed;
                            s += " · " + (secs < 60 ? Math.Ceiling(secs) + " s left" : secs < 3600 ? Math.Ceiling(secs / 60) + " min left" : (secs / 3600).ToString("0.#") + " h left");
                        }
                    }
                    return s;
                case "paused": return "Paused · " + Size(d.Received) + (d.Total > 0 ? " of " + Size(d.Total) : "") + (d.Error != null ? " · " + d.Error : "");
                case "done": return (d.FileExists ? Size(d.Total) + " · Done" : "Deleted or moved") + (d.VtStatus != null ? " · " + d.VtStatus : "");
                case "cancelled": return "Cancelled";
                default: return "Failed" + (d.Error != null ? " · " + d.Error : "");
            }
        }

        /// <summary>The list as sent to the Downloads page.</summary>
        public static object ToPage(bool includePrivate) => Items.Where(d => includePrivate || !d.Private).Select(d => new
        {
            id = d.Id, name = d.Name, url = d.Url, path = d.Path, state = d.State, status = Status(d),
            total = d.Total, received = d.Received, started = d.Started, exists = d.FileExists,
            canPause = d.State == "progress" && d.Op != null && !d.NeedsOk, canResume = d.State == "paused" && d.Op != null, canRetry = CanRetry(d),
            needsOk = d.NeedsOk, vt = d.VtLevel, vtLink = d.VtLink, vtStatus = d.VtStatus
        }).ToList();
    }

    /// <summary>The downloads panel under the toolbar button (like Firefox's and Chrome's).</summary>
    class DownloadsFlyout : Form
    {
        readonly Font nameFont = new Font("Segoe UI", 9.5f), smallFont = new Font("Segoe UI", 8.25f), iconFont = Theme.Icons(13f), btnFont = Theme.Icons(10f);
        readonly Timer refresh = new Timer { Interval = 300 };
        List<DownloadItem> rows = new List<DownloadItem>();
        int hoverRow = -1, hoverBtn = -1;
        bool hoverFooter;
        public event Action ShowAll;

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        int RowH => S(58);
        const int MaxRows = 6;

        public DownloadsFlyout()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            KeyPreview = true;
            BackColor = Theme.MenuBack;
            Theme.RoundCorners(this);
            refresh.Tick += (s, e) => Reload();
            Reload();
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
        }

        void Reload()
        {
            rows = Downloads.Items.Take(MaxRows).ToList();
            int h = S(8) + Math.Max(1, rows.Count) * RowH + S(44);
            var size = new Size(S(360), h);
            if (ClientSize != size)
            {
                var right = Right;
                ClientSize = size;
                if (Visible) Left = right - Width;
            }
            Invalidate();
        }

        public void ShowUnder(Form owner, Rectangle anchor)
        {
            Reload();
            var wa = Screen.FromRectangle(anchor).WorkingArea;
            Location = new Point(Math.Max(wa.Left, Math.Min(anchor.Right - Width, wa.Right - Width)), anchor.Bottom + S(4));
            Show(owner);
            refresh.Start();
        }

        Rectangle RowRect(int i) => new Rectangle(S(6), S(6) + i * RowH, ClientSize.Width - S(12), RowH);
        Rectangle FooterRect => new Rectangle(S(6), ClientSize.Height - S(40), ClientSize.Width - S(12), S(34));

        // buttons on a row, right to left
        List<(string glyph, string action)> Buttons(DownloadItem d)
        {
            var b = new List<(string, string)>();
            if (d.State == "progress" && d.NeedsOk) { b.Add(("", "cancel")); b.Add(("\uE73E", "confirm")); }
            else if (d.State == "progress") { b.Add(("", "cancel")); if (d.Op != null) b.Add(("", "pause")); }
            else if (d.State == "paused") { b.Add(("", "cancel")); if (d.Op != null) b.Add(("", "resume")); }
            else if (d.State == "done" && d.FileExists) b.Add(("", "folder"));
            else if ((d.State == "failed" || d.State == "cancelled") && Downloads.CanRetry(d)) b.Add(("", "retry"));
            return b;
        }

        Rectangle BtnRect(int row, int k)
        {
            var r = RowRect(row);
            int s = S(30);
            return new Rectangle(r.Right - S(8) - (k + 1) * s - k * S(2), r.Top + (r.Height - s) / 2, s, s);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.MenuBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Theme.IsWindows11) using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(g, this);

            if (rows.Count == 0)
                TextRenderer.DrawText(g, "No downloads yet", nameFont, RowRect(0), Theme.TextFaint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            for (int i = 0; i < rows.Count; i++)
            {
                var d = rows[i];
                var r = RowRect(i);
                if (i == hoverRow && hoverBtn < 0) Theme.Fill(g, Theme.MenuHover, r, S(8));
                var ir = new Rectangle(r.Left + S(8), r.Top, S(30), r.Height);
                Color iconColor = d.VtLevel == "bad" || d.State == "failed" ? Theme.CloseRed
                    : d.VtLevel == "suspicious" ? Color.FromArgb(232, 160, 0) : d.State == "done" ? Theme.Accent : Theme.TextMuted;
                TextRenderer.DrawText(g, d.State == "failed" ? "" : "", iconFont, ir, iconColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                var btns = Buttons(d);
                int textRight = r.Right - S(12) - btns.Count * S(32);
                int left = r.Left + S(46);
                TextRenderer.DrawText(g, d.Name ?? "", nameFont, new Rectangle(left, r.Top + S(9), textRight - left, S(20)),
                    d.State == "cancelled" || (d.State == "done" && !d.FileExists) ? Theme.TextFaint : Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                if (d.Active)
                {
                    var bar = new Rectangle(left, r.Top + S(32), textRight - left, S(4));
                    Theme.Fill(g, Theme.Pressed, bar, S(2));
                    double frac = d.Total > 0 ? Math.Min(1, (double)d.Received / d.Total) : 0.15;
                    if (frac > 0) Theme.Fill(g, d.State == "paused" ? Theme.TextFaint : Theme.Accent, new Rectangle(bar.Left, bar.Top, Math.Max(S(4), (int)(bar.Width * frac)), bar.Height), S(2));
                    TextRenderer.DrawText(g, Downloads.Status(d), smallFont, new Rectangle(left, r.Top + S(38), textRight - left, S(16)), Theme.TextMuted,
                        TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                }
                else
                    TextRenderer.DrawText(g, Downloads.Status(d), smallFont, new Rectangle(left, r.Top + S(30), textRight - left, S(18)), Theme.TextMuted,
                        TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                for (int k = 0; k < btns.Count; k++)
                {
                    var br = BtnRect(i, k);
                    if (i == hoverRow && k == hoverBtn) Theme.Fill(g, Theme.Pressed, br, br.Width / 2f);
                    TextRenderer.DrawText(g, btns[k].glyph, btnFont, br, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }

            var fr = FooterRect;
            using (var p = new Pen(Theme.Separator)) g.DrawLine(p, S(14), fr.Top - S(3), ClientSize.Width - S(14), fr.Top - S(3));
            if (hoverFooter) Theme.Fill(g, Theme.MenuHover, fr, S(8));
            TextRenderer.DrawText(g, "Show all downloads", nameFont, fr, Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        void HitTest(Point p, out int row, out int btn)
        {
            row = -1; btn = -1;
            for (int i = 0; i < rows.Count; i++)
                if (RowRect(i).Contains(p))
                {
                    row = i;
                    var b = Buttons(rows[i]);
                    for (int k = 0; k < b.Count; k++) if (BtnRect(i, k).Contains(p)) btn = k;
                }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            HitTest(e.Location, out int r, out int b);
            bool f = FooterRect.Contains(e.Location);
            if (r != hoverRow || b != hoverBtn || f != hoverFooter) { hoverRow = r; hoverBtn = b; hoverFooter = f; Invalidate(); }
            Cursor = r >= 0 || f ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverRow = hoverBtn = -1; hoverFooter = false; Invalidate();
        }

        public event Action<DownloadItem> Retry;

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (FooterRect.Contains(e.Location)) { Close(); ShowAll?.Invoke(); return; }
            HitTest(e.Location, out int r, out int b);
            if (r < 0) return;
            var d = rows[r];
            if (b >= 0)
            {
                switch (Buttons(d)[b].action)
                {
                    case "cancel": Downloads.Cancel(d); break;
                    case "confirm": Downloads.Confirm(d); break;
                    case "pause": Downloads.Pause(d); break;
                    case "resume": Downloads.Resume(d); break;
                    case "folder": Downloads.ShowInFolder(d); Close(); break;
                    case "retry": Close(); Retry?.Invoke(d); break;
                }
                Reload();
                return;
            }
            if (d.FileExists) { Downloads.Open(d); Close(); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            BeginInvoke((Action)(() => { if (!IsDisposed) Close(); }));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            refresh.Dispose();
            base.OnFormClosed(e);
        }
    }

    /// <summary>
    /// The small pop-up under the downloads button while a file downloads and right after (like Chrome's download bubble):
    /// progress, then "Download complete" with Open file / Show in folder. It doesn't take the keyboard and goes away
    /// by itself a few seconds after the download ends (not while the mouse is on it).
    /// </summary>
    class DownloadToast : Form
    {
        readonly Font titleFont = new Font("Segoe UI Semibold", 10f), nameFont = new Font("Segoe UI", 9.25f), smallFont = new Font("Segoe UI", 8.5f),
                      iconFont = Theme.Icons(14f), closeFont = Theme.Icons(8f), btnFont = new Font("Segoe UI Semibold", 9f);
        readonly Timer tick = new Timer { Interval = 250 };
        public DownloadItem Item { get; private set; }
        int endedAt;            // when the download stopped (0 = still going)
        int hover = -2;         // button index under the mouse, -1 = close, -2 = none
        bool mouseIn;
        public event Action ShowAll;
        public event Action<DownloadItem> Retry;
        const int StayMs = 5000;

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public DownloadToast()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Theme.MenuBack;
            ClientSize = new Size(S(360), S(122));
            Theme.RoundCorners(this);
            tick.Tick += (s, e) => OnTick();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080; // no activate, tool window
                cp.ClassStyle |= 0x20000;              // drop shadow
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
            base.WndProc(ref m);
        }

        /// <summary>Shows (or switches to) a download.</summary>
        public void Show(Form owner, Rectangle anchor, DownloadItem d)
        {
            Item = d;
            endedAt = d.Active ? 0 : Environment.TickCount;
            var wa = Screen.FromRectangle(anchor).WorkingArea;
            Location = new Point(Math.Max(wa.Left, Math.Min(anchor.Right - Width + S(6), wa.Right - Width)), anchor.Bottom + S(4));
            if (!Visible) Show(owner);
            tick.Start();
            Invalidate();
        }

        void OnTick()
        {
            var d = Item;
            if (d == null) { Close(); return; }
            if (endedAt == 0 && !d.Active) endedAt = Environment.TickCount;
            if (endedAt != 0 && d.Active) endedAt = 0; // resumed
            bool inside = Bounds.Contains(Cursor.Position);
            if (inside != mouseIn) { mouseIn = inside; if (!inside) { hover = -2; } }
            if (inside && endedAt != 0) endedAt = Environment.TickCount; // stays while you're on it
            if (endedAt != 0 && Environment.TickCount - endedAt > StayMs) { Close(); return; }
            Invalidate();
        }

        string Title(DownloadItem d)
        {
            int others = Downloads.Items.Count(x => x != d && x.State == "progress");
            string more = others > 0 ? "  ·  " + others + " more downloading" : "";
            switch (d.State)
            {
                case "progress": return (d.NeedsOk ? "Waiting for your OK" : "Downloading") + more;
                case "paused": return "Paused" + more;
                case "done": return (d.SavedByApp ? "Saved" : "Download complete") + more;
                case "cancelled": return "Download cancelled" + more;
                default: return "Download failed" + more;
            }
        }

        List<(string label, string action)> Buttons(DownloadItem d)
        {
            var b = new List<(string, string)>();
            if (d.State == "done" && d.FileExists) { b.Add(("Open file", "open")); b.Add(("Show in folder", "folder")); }
            else if (d.State == "progress" && d.NeedsOk) { b.Add(("Keep file", "confirm")); b.Add(("Cancel", "cancel")); }
            else if (d.State == "progress") b.Add(("Cancel", "cancel"));
            else if (d.State == "paused") { b.Add(("Resume", "resume")); b.Add(("Cancel", "cancel")); }
            else if ((d.State == "failed" || d.State == "cancelled") && Downloads.CanRetry(d)) b.Add(("Try again", "retry"));
            b.Add(("All downloads", "all"));
            return b;
        }

        List<Rectangle> ButtonRects(DownloadItem d)
        {
            var list = new List<Rectangle>();
            int x = S(14), y = ClientSize.Height - S(40);
            using (var g = CreateGraphics())
                foreach (var b in Buttons(d))
                {
                    int w = TextRenderer.MeasureText(g, b.label, btnFont).Width + S(18);
                    list.Add(new Rectangle(x, y, w, S(28)));
                    x += w + S(6);
                }
            return list;
        }

        Rectangle CloseRect => new Rectangle(ClientSize.Width - S(36), S(8), S(28), S(28));

        protected override void OnPaint(PaintEventArgs e)
        {
            var d = Item;
            var g = e.Graphics;
            g.Clear(Theme.MenuBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Theme.IsWindows11) using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(g, this);
            if (d == null) return;

            // round icon: ✓ done, ↓ downloading, ! problem
            bool ok = d.State == "done", bad = d.State == "failed" || d.VtLevel == "bad" || d.NeedsOk;
            var ic = new Rectangle(S(14), S(14), S(32), S(32));
            Theme.Fill(g, bad ? Color.FromArgb(40, Theme.CloseRed) : Color.FromArgb(Theme.IsDark ? 60 : 30, Theme.Accent), ic, ic.Width / 2f);
            TextRenderer.DrawText(g, ok ? "\uE73E" : bad ? "\uE7BA" : d.State == "cancelled" ? "\uE711" : "\uE896", iconFont, ic,
                bad ? Theme.CloseRed : Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            int left = S(58), right = ClientSize.Width - S(40);
            TextRenderer.DrawText(g, Title(d), titleFont, new Rectangle(left, S(10), right - left, S(22)), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, d.Name ?? "", nameFont, new Rectangle(left, S(33), ClientSize.Width - left - S(14), S(20)), Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int y = S(56);
            if (d.Active)
            {
                var bar = new Rectangle(left, y + S(2), ClientSize.Width - left - S(16), S(4));
                Theme.Fill(g, Theme.Pressed, bar, S(2));
                double frac = d.Total > 0 ? Math.Min(1, (double)d.Received / d.Total) : 0.15;
                if (frac > 0) Theme.Fill(g, d.State == "paused" ? Theme.TextFaint : Theme.Accent,
                    new Rectangle(bar.Left, bar.Top, Math.Max(S(4), (int)(bar.Width * frac)), bar.Height), S(2));
                y += S(9);
            }
            TextRenderer.DrawText(g, Downloads.Status(d), smallFont, new Rectangle(left, y, ClientSize.Width - left - S(14), S(17)), Theme.TextMuted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);

            var btns = Buttons(d);
            var rects = ButtonRects(d);
            for (int i = 0; i < btns.Count; i++)
            {
                var r = rects[i];
                bool primary = i == 0 && btns[i].action != "all";
                if (primary) Theme.Fill(g, hover == i ? ControlPaint.Light(Theme.Accent, 0.15f) : Theme.Accent, r, r.Height / 2f);
                else if (hover == i) Theme.Fill(g, Theme.MenuHover, r, r.Height / 2f);
                TextRenderer.DrawText(g, btns[i].label, btnFont, r, primary ? Theme.AccentText : Theme.Accent,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (hover == -1) Theme.Fill(g, Theme.MenuHover, CloseRect, CloseRect.Width / 2f);
            TextRenderer.DrawText(g, "\uE711", closeFont, CloseRect, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        int HitTest(Point p)
        {
            if (Item == null) return -2;
            if (CloseRect.Contains(p)) return -1;
            var rects = ButtonRects(Item);
            for (int i = 0; i < rects.Count; i++) if (rects[i].Contains(p)) return i;
            return -2;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = h != -2 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = -2;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left || Item == null) return;
            int h = HitTest(e.Location);
            if (h == -1) { Close(); return; }
            if (h < 0) return;
            var d = Item;
            switch (Buttons(d)[h].action)
            {
                case "open": Downloads.Open(d); Close(); break;
                case "folder": Downloads.ShowInFolder(d); Close(); break;
                case "confirm": Downloads.Confirm(d); break;
                case "cancel": Downloads.Cancel(d); break;
                case "resume": Downloads.Resume(d); break;
                case "retry": Close(); Retry?.Invoke(d); break;
                case "all": Close(); ShowAll?.Invoke(); break;
            }
            Invalidate();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            tick.Dispose();
            base.OnFormClosed(e);
        }
    }
}
