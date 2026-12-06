using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>
    /// Runs the official Tor client (the "Tor Expert Bundle" from torproject.org) next to Swiftlet, so Tor windows
    /// send all their traffic through the Tor network. Tor is downloaded once on first use (about 15 MB),
    /// checked against the SHA-256 checksum the Tor Project publishes, and closes together with Swiftlet.
    /// </summary>
    static class TorService
    {
        static string Dir => Path.Combine(AppEnv.DataDir, "tor");
        static string Exe
        {
            get
            {
                string p = Path.Combine(Dir, "tor", "tor.exe");
                if (File.Exists(p) || !Directory.Exists(Dir)) return p;
                return Directory.GetFiles(Dir, "tor.exe", SearchOption.AllDirectories).FirstOrDefault() ?? p;
            }
        }
        public static bool Installed => File.Exists(Exe);
        public static int Port { get; private set; }
        public static int Progress { get; private set; }      // 0-100 while connecting
        public static string Status { get; private set; } = "Not running";
        public static bool Ready { get; private set; }
        public static event Action Changed;

        static Process proc;
        static Task<bool> starting;

        static void Set(string status, int progress = -1)
        {
            Status = status;
            if (progress >= 0) Progress = progress;
            Changed?.Invoke();
        }

        /// <summary>Downloads (first time) and starts Tor; true once it's connected.</summary>
        public static Task<bool> EnsureAsync()
        {
            if (Ready && proc != null && !proc.HasExited) return Task.FromResult(true);
            if (starting != null && !starting.IsCompleted) return starting;
            starting = StartAsync();
            return starting;
        }

        static async Task<bool> StartAsync()
        {
            Ready = false;
            try
            {
                if (!Installed) await DownloadAsync();
                Set("Starting Tor…", 5);
                if (Port == 0) Port = FreePort();
                string data = Path.Combine(Dir, "data");
                Directory.CreateDirectory(data);
                string geoDir = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Exe)), "data");
                string geo = Path.Combine(geoDir, "geoip"), geo6 = Path.Combine(geoDir, "geoip6");
                var torrc = new StringBuilder();
                torrc.AppendLine("SocksPort 127.0.0.1:" + Port + " IsolateSOCKSAuth");
                torrc.AppendLine("DataDirectory " + Path.Combine(Dir, "state"));
                if (File.Exists(geo)) torrc.AppendLine("GeoIPFile " + geo);
                if (File.Exists(geo6)) torrc.AppendLine("GeoIPv6File " + geo6);
                torrc.AppendLine("__OwningControllerProcess " + Process.GetCurrentProcess().Id); // exits with Swiftlet
                torrc.AppendLine("AvoidDiskWrites 1");
                torrc.AppendLine("Log notice stdout");
                string rc = Path.Combine(Dir, "torrc");
                File.WriteAllText(rc, torrc.ToString());

                var tcs = new TaskCompletionSource<bool>();
                proc = new Process
                {
                    StartInfo = new ProcessStartInfo(Exe, "-f \"" + rc + "\"")
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                        WorkingDirectory = Path.GetDirectoryName(Exe)
                    },
                    EnableRaisingEvents = true
                };
                proc.OutputDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    var m = Regex.Match(e.Data, @"Bootstrapped (\d+)%[^:]*:?\s*(.*)$");
                    if (m.Success)
                    {
                        int pct = int.Parse(m.Groups[1].Value);
                        Set(pct >= 100 ? "Connected to Tor" : "Connecting to Tor… " + pct + "%", pct);
                        if (pct >= 100) tcs.TrySetResult(true);
                    }
                    else if (e.Data.Contains("[err]")) Set("Tor error: " + e.Data.Substring(e.Data.IndexOf("[err]") + 5).Trim());
                };
                proc.Exited += (s, e) => { Ready = false; tcs.TrySetResult(false); Set("Tor stopped", 0); };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
                Application.ApplicationExit -= OnExit;
                Application.ApplicationExit += OnExit;

                var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromMinutes(3)));
                if (done != tcs.Task || !tcs.Task.Result)
                {
                    if (done != tcs.Task) Set("Couldn't connect to Tor within 3 minutes. Your network may block Tor.");
                    Stop();
                    return false;
                }
                Ready = true;
                return true;
            }
            catch (Exception ex)
            {
                Set("Tor failed: " + ex.Message, 0);
                return false;
            }
        }

        static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        static void OnExit(object sender, EventArgs e) => Stop();

        public static void Stop()
        {
            Ready = false;
            try { if (proc != null && !proc.HasExited) proc.Kill(); } catch { }
            proc = null;
        }

        /// <summary>Restarts Tor so new connections use new circuits (a new IP address for sites).</summary>
        public static async Task<bool> NewIdentityAsync()
        {
            Stop();
            await Task.Delay(500);
            return await EnsureAsync();
        }

        // ---------------------------------------------------------------- download

        static async Task DownloadAsync()
        {
            Set("Downloading Tor…", 1);
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Swiftlet/" + Updater.CurrentVersion);
                // the current Tor Browser release number names the expert bundle
                string json = await http.GetStringAsync("https://aus1.torproject.org/torbrowser/update_3/release/downloads.json");
                var vm = Regex.Match(json, "\"version\"\\s*:\\s*\"([0-9.]+)\"");
                if (!vm.Success) throw new InvalidDataException("couldn't find the current Tor version");
                string ver = vm.Groups[1].Value;
                string baseUrl = "https://dist.torproject.org/torbrowser/" + ver + "/";
                string file = "tor-expert-bundle-windows-x86_64-" + ver + ".tar.gz";

                string sums = await http.GetStringAsync(baseUrl + "sha256sums-signed-build.txt");
                var sm = Regex.Match(sums, "([0-9a-fA-F]{64})\\s+\\*?" + Regex.Escape(file));
                if (!sm.Success) throw new InvalidDataException("no checksum published for " + file);

                string tmp = Path.Combine(Path.GetTempPath(), "swiftlet-" + file);
                using (var resp = await http.GetAsync(baseUrl + file, HttpCompletionOption.ResponseHeadersRead))
                {
                    resp.EnsureSuccessStatusCode();
                    long total = resp.Content.Headers.ContentLength ?? 0;
                    using (var src = await resp.Content.ReadAsStreamAsync())
                    using (var dst = File.Create(tmp))
                    {
                        var buf = new byte[81920];
                        long got = 0; int n;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n);
                            got += n;
                            if (total > 0) Set("Downloading Tor… " + (got * 100 / total) + "%", 1 + (int)(got * 4 / total));
                        }
                    }
                }

                string hash;
                using (var sha = SHA256.Create())
                using (var fs = File.OpenRead(tmp))
                    hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                if (!hash.Equals(sm.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(tmp);
                    throw new InvalidDataException("the download didn't match its checksum");
                }

                Set("Unpacking Tor…", 5);
                if (Directory.Exists(Dir)) try { Directory.Delete(Path.Combine(Dir, "tor"), true); } catch { }
                Directory.CreateDirectory(Dir);
                string tar = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "tar.exe");
                if (!File.Exists(tar)) throw new FileNotFoundException("Windows' tar.exe is missing (needs Windows 10 1803 or later)");
                var p = Process.Start(new ProcessStartInfo(tar, "-xzf \"" + tmp + "\" -C \"" + Dir + "\"") { UseShellExecute = false, CreateNoWindow = true });
                await Task.Run(() => p.WaitForExit());
                File.Delete(tmp);
                if (!Installed) throw new FileNotFoundException("tor.exe wasn't in the download");
            }
        }
    }

    /// <summary>Small window shown while Tor downloads or connects.</summary>
    class TorConnectDialog : Form
    {
        readonly Label status = new Label { AutoSize = false };
        readonly ProgressBar bar = new ProgressBar { Minimum = 0, Maximum = 100, Style = ProgressBarStyle.Continuous };
        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public TorConnectDialog()
        {
            Text = "Connecting to Tor";
            Icon = Theme.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Font = new Font("Segoe UI", 9.5f);
            var head = new Label { Text = "Opening a Tor window", Font = new Font("Segoe UI Semibold", 11f), AutoSize = true, Location = new Point(S(20), S(18)) };
            var sub = new Label
            {
                AutoSize = false, Location = new Point(S(20), S(46)), Size = new Size(S(380), S(36)), ForeColor = SystemColors.GrayText,
                Text = "The first time, Swiftlet downloads the official Tor client (about 15 MB). Connecting can take up to a minute."
            };
            status.SetBounds(S(20), S(92), S(380), S(20));
            bar.SetBounds(S(20), S(116), S(380), S(8));
            var cancel = new PillButton { Text = "Cancel", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(S(310), S(138), S(90), S(32));
            Controls.AddRange(new Control[] { head, sub, status, bar, cancel });
            CancelButton = cancel;
            ClientSize = new Size(S(420), S(186));
            Theme.StyleDialog(this);
            TorService.Changed += ShowState;
            FormClosed += (s, e) => TorService.Changed -= ShowState;
            Shown += async (s, e) =>
            {
                ShowState();
                bool ok = await TorService.EnsureAsync();
                if (IsDisposed) return;
                if (ok) { DialogResult = DialogResult.OK; Close(); }
                else
                {
                    status.Text = TorService.Status;
                    cancel.Text = "Close";
                }
            };
        }

        void ShowState()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)ShowState); return; }
            status.Text = TorService.Status;
            bar.Value = Math.Max(0, Math.Min(100, TorService.Progress));
        }
    }
}
