using System;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace Swiftlet
{
    static class Program
    {
        const string MutexName = "Swiftlet.SingleInstance"; // also used by the installer to detect a running Swiftlet
        static readonly string PipeName = "Swiftlet.Pipe." + Environment.UserName;
        static Mutex mutex;

        /// <summary>Writes unexpected errors to errors.log in Swiftlet's data folder (for bug reports).</summary>
        static void LogError(Exception ex)
        {
            if (ex == null) return;
            Diag.Write(ex.ToString());
        }

        [STAThread] // the page engine (WebView2) and the UI need a single-threaded apartment
        static void Main(string[] args)
        {
            mutex = new Mutex(true, MutexName, out bool first);
            // Swiftlet is already running: hand over (open a window / URL / the import wizard) and quit.
            if (!first && SendToRunningInstance(args)) return;

            AppEnv.MigrateOldData(); // before anything reads settings or bookmarks
            Backup.ApplyPendingRestore(); // a restore chosen in Settings is put in place now
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            // a glitch in drawing or a menu shouldn't take the browser down: log it and carry on
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => LogError(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);
            Application.SetCompatibleTextRenderingDefault(false);
            Diag.Start(); // freeze watchdog, and a note if the last run ended without closing properly
            AppEnv.InstallPages();
            Theme.Apply(AppSettings.Current.Theme);

            bool importOnly = args.Any(a => a.Equals("--import", StringComparison.OrdinalIgnoreCase));
            string url = args.FirstOrDefault(a => !a.StartsWith("--"));
            Application.Run(new SwiftletContext(url, importOnly, StartPipeServer));
            Diag.CleanExit();
            GC.KeepAlive(mutex);
        }

        static bool SendToRunningInstance(string[] args)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(3000);
                    using (var w = new StreamWriter(client, new UTF8Encoding(false)))
                        w.Write(string.Join("\n", args));
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>Listens for later launches (shortcut clicks, links, the installer's import step).</summary>
        static void StartPipeServer(SynchronizationContext ui)
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1))
                        {
                            server.WaitForConnection();
                            string payload;
                            using (var r = new StreamReader(server, Encoding.UTF8)) payload = r.ReadToEnd();
                            ui.Post(_ => SwiftletContext.HandleLaunch(payload.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)), null);
                        }
                    }
                    catch { Thread.Sleep(500); }
                }
            }) { IsBackground = true, Name = "Swiftlet launch listener" };
            t.Start();
        }
    }

    /// <summary>Keeps the app alive while any Swiftlet window (browser, private, import wizard) is open.</summary>
    class SwiftletContext : ApplicationContext
    {
        static int open;

        public SwiftletContext(string startUrl, bool importOnly, Action<SynchronizationContext> startListener)
        {
            // Follow Windows light/dark changes when the theme is "System" (event may arrive on another thread).
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, e) =>
            {
                Action apply = () => { if (AppSettings.Current.Theme == "system" && Theme.Apply("system")) AppSettings.Save(); };
                var f = Application.OpenForms.Count > 0 ? Application.OpenForms[0] : null;
                if (f != null && f.InvokeRequired) f.BeginInvoke(apply); else apply();
            };
            BrowserForm.RotateSession(); // the last run's tabs become "previous session"
            if (importOnly) ImportWizard.ShowSingle();
            else Show(new BrowserForm(startUrl, isPrivate: false, restoreSession: true));
            Backup.Start();
            AdBlock.Start();
            startListener?.Invoke(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext());
        }

        public static void Show(Form form)
        {
            open++;
            form.FormClosed += (s, e) =>
            {
                if (--open == 0)
                {
                    History.Flush();
                    Application.ExitThread();
                }
            };
            form.Show();
        }

        /// <summary>Another launch of Swiftlet.exe while Swiftlet is running.</summary>
        public static void HandleLaunch(string[] args)
        {
            if (args.Any(a => a.Equals("--import", StringComparison.OrdinalIgnoreCase))) { ImportWizard.ShowSingle(); return; }
            string url = args.FirstOrDefault(a => !a.StartsWith("--"));
            var window = Application.OpenForms.OfType<BrowserForm>().LastOrDefault(w => !w.IsPrivateWindow);
            if (url != null && window != null) { window.OpenFromOutside(url); return; }
            Show(new BrowserForm(url, isPrivate: false, restoreSession: window == null));
        }
    }

    /// <summary>App-wide constants and the one shared browser engine (all windows, tabs and extensions share it).</summary>
    static class AppEnv
    {
        public const string AppName = "Swiftlet";
        public const string HomeHost = "swiftlet.home";
        public const string NewTabUrl = "https://swiftlet.home/newtab.html";
        public const string HistoryUrl = "https://swiftlet.home/history.html";
        public const string SettingsUrl = "https://swiftlet.home/settings.html";
        public const string BookmarksUrl = "https://swiftlet.home/bookmarks.html";
        public const string PasswordsUrl = "https://swiftlet.home/passwords.html";
        public const string DownloadsUrl = "https://swiftlet.home/downloads.html";

        public static readonly string DataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Swiftlet");

        public static readonly string PagesDir = Path.Combine(DataDir, "Home");

        /// <summary>True on the first start after moving data from the pre-1.0 "FeatherBrowser" folder.</summary>
        public static bool Migrated { get; private set; }
        public static readonly string OldDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FeatherBrowser");

        /// <summary>Moves data from the pre-1.0 folder (bookmarks, passwords, history, extensions) on first start.</summary>
        public static void MigrateOldData()
        {
            try
            {
                if (Directory.Exists(DataDir) || !Directory.Exists(OldDataDir)) return;
                Directory.Move(OldDataDir, DataDir);
                Migrated = true;
                string session = Path.Combine(DataDir, "session.txt");
                if (File.Exists(session))
                    File.WriteAllText(session, File.ReadAllText(session).Replace("https://feather.home/", "https://" + HomeHost + "/"));
            }
            catch { }
        }

        /// <summary>GitHub repo this build was published from (set by the release workflow); used for updates.</summary>
        public static readonly string DefaultUpdateRepo = typeof(AppEnv).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>()
            .Where(a => a.Key == "UpdateRepo").Select(a => a.Value).FirstOrDefault() ?? "";

        /// <summary>True if the engine was started with forced dark mode for websites.</summary>
        public static bool ForceDarkActive { get; private set; }

        /// <summary>Writes the built-in pages (embedded in the exe) to disk; tabs serve them as https://swiftlet.home/.</summary>
        public static void InstallPages()
        {
            try
            {
                Directory.CreateDirectory(PagesDir);
                var asm = typeof(AppEnv).Assembly;
                foreach (var name in new[] { "newtab.html", "history.html", "settings.html", "bookmarks.html", "passwords.html", "downloads.html", "logo.png" })
                {
                    using (var s = asm.GetManifestResourceStream(name))
                    {
                        if (s == null) continue;
                        using (var f = File.Create(Path.Combine(PagesDir, name))) s.CopyTo(f);
                    }
                }
            }
            catch { }
        }

        public static bool IsHome(string url) =>
            url != null && url.StartsWith("https://" + HomeHost + "/", StringComparison.OrdinalIgnoreCase);

        public static bool IsNewTab(string url) =>
            url != null && url.StartsWith(NewTabUrl, StringComparison.OrdinalIgnoreCase);

        /// <summary>Should websites be forced dark? (Needs an engine restart to change.)</summary>
        public static bool WantForceDark => AppSettings.Current.MatchSiteTheme && Theme.IsDark;

        static Task<CoreWebView2Environment> env;

        static Task<CoreWebView2Environment> torEnv;
        static int torEnvPort;

        /// <summary>
        /// A separate engine for Tor windows: its own profile folder, all traffic through Tor's SOCKS port,
        /// no local DNS lookups, no WebRTC address leaks, no QUIC. Nothing from it is kept on disk between runs.
        /// </summary>
        public static Task<CoreWebView2Environment> GetTorEnvironmentAsync(int port)
        {
            if (torEnv == null || torEnvPort != port)
            {
                torEnvPort = port;
                string folder = Path.Combine(DataDir, "TorProfile");
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
                var options = new CoreWebView2EnvironmentOptions(
                    "--proxy-server=socks5://127.0.0.1:" + port +
                    " --host-resolver-rules=\"MAP * ~NOTFOUND , EXCLUDE 127.0.0.1\"" +
                    " --force-webrtc-ip-handling-policy=disable_non_proxied_udp --webrtc-ip-handling-policy=disable_non_proxied_udp" +
                    " --disable-quic --disable-features=NetworkPrediction");
                options.AreBrowserExtensionsEnabled = false;
                torEnv = CoreWebView2Environment.CreateAsync(null, folder, options);
            }
            return torEnv;
        }

        public static Task<CoreWebView2Environment> GetEnvironmentAsync()
        {
            if (env == null)
            {
                Directory.CreateDirectory(DataDir);
                ForceDarkActive = WantForceDark;
                var options = new CoreWebView2EnvironmentOptions(
                    ForceDarkActive ? "--enable-features=WebContentsForceDark" : null);
                options.AreBrowserExtensionsEnabled = true;
                env = CoreWebView2Environment.CreateAsync(null, Path.Combine(DataDir, "Profile"), options);
            }
            return env;
        }
    }

    /// <summary>
    /// What Swiftlet was doing, for bug reports (all in errors.log in Swiftlet's data folder):
    /// the last events before an error; a note when the window stops responding for 10 seconds or more
    /// (and when it recovers); and, at the next start, a note if Swiftlet closed without shutting down properly
    /// (a crash Windows ended), with what it was doing just before.
    /// </summary>
    static class Diag
    {
        static readonly string[] ring = new string[80];
        static int pos;
        static readonly object gate = new object();
        static string LogFile => Path.Combine(AppEnv.DataDir, "errors.log");
        static string TrailFile => Path.Combine(AppEnv.DataDir, "running.txt"); // exists only while Swiftlet runs
        static Control ui;
        static volatile bool dirty;

        public static void Note(string what)
        {
            if (string.IsNullOrEmpty(what)) return;
            if (what.Length > 300) what = what.Substring(0, 300) + "…";
            lock (gate) { ring[pos % ring.Length] = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + what; pos++; }
            dirty = true;
        }

        static string Recent()
        {
            var sb = new StringBuilder();
            lock (gate)
                for (int i = 0; i < ring.Length; i++)
                {
                    string r = ring[(pos + i) % ring.Length];
                    if (r != null) sb.Append("    ").Append(r).Append("\r\n");
                }
            return sb.ToString();
        }

        static string Memory()
        {
            try
            {
                using (var p = System.Diagnostics.Process.GetCurrentProcess())
                    return "memory " + (p.PrivateMemorySize64 >> 20) + " MB, handles " + p.HandleCount + ", GDI " + GetGuiResources(p.Handle, 0) + ", USER " + GetGuiResources(p.Handle, 1);
            }
            catch { return ""; }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int GetGuiResources(IntPtr process, int flags);

        public static void Write(string what)
        {
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                var fi = new FileInfo(LogFile);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024) { File.Delete(LogFile + ".old"); File.Move(LogFile, LogFile + ".old"); }
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + Application.ProductVersion + "  " + Memory() + "\r\n" +
                    what + "\r\nWhat Swiftlet did just before:\r\n" + Recent() + "\r\n");
            }
            catch { }
        }

        public static void Start()
        {
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                if (File.Exists(TrailFile))
                {
                    // the last run never reached its proper end: it was closed by a crash (or by Windows / Task Manager)
                    string trail = File.ReadAllText(TrailFile);
                    File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + Application.ProductVersion + "\r\n" +
                        "The last time, Swiftlet closed without shutting down properly. What it did just before:\r\n" + trail + "\r\n");
                }
                File.WriteAllText(TrailFile, "");
            }
            catch { }
            Note("started " + Application.ProductVersion);

            // a hidden control on the UI thread, so the watchdog can check the window is still answering
            ui = new Control();
            ui.CreateControl();
            var _ = ui.Handle;
            var t = new Thread(Watch) { IsBackground = true, Name = "Swiftlet watchdog", Priority = ThreadPriority.BelowNormal };
            t.Start();
        }

        static void Watch()
        {
            int sinceSave = 0;
            while (true)
            {
                Thread.Sleep(2000);
                // the trail of recent events, kept on disk so it survives a crash (written only when something happened)
                if (dirty && ++sinceSave >= 2)
                {
                    sinceSave = 0; dirty = false;
                    try { File.WriteAllText(TrailFile, Memory() + "\r\n" + Recent()); } catch { }
                }
                var answered = new ManualResetEventSlim(false);
                try { ui.BeginInvoke((Action)(() => answered.Set())); } catch { return; } // shutting down
                if (answered.Wait(10000)) continue;
                var stuck = DateTime.Now.AddSeconds(-10);
                Write("The window stopped responding (no answer for 10 seconds).");
                try { File.WriteAllText(TrailFile, "(frozen since " + stuck.ToString("HH:mm:ss") + ")  " + Memory() + "\r\n" + Recent()); } catch { }
                answered.Wait();
                Note("responding again after " + (int)(DateTime.Now - stuck).TotalSeconds + " seconds");
                Write("The window is responding again after " + (int)(DateTime.Now - stuck).TotalSeconds + " seconds.");
            }
        }

        public static void CleanExit()
        {
            try { File.Delete(TrailFile); } catch { }
        }
    }
}
