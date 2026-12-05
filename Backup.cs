using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>
    /// Backups of Swiftlet's data as a .zip: bookmarks, history, passwords, settings and the extension list.
    /// Runs automatically on a schedule (default every 24 hours) and on demand. Restoring replaces the chosen
    /// items and restarts Swiftlet. Passwords stay encrypted inside the backup (same Windows-account lock as the vault).
    /// </summary>
    static class Backup
    {
        public static readonly string[] AllItems = { "bookmarks", "history", "passwords", "settings", "extensions" };

        static readonly Dictionary<string, string> Files = new Dictionary<string, string>
        {
            ["bookmarks"] = "bookmarks_tree.json",
            ["history"] = "history.tsv",
            ["passwords"] = "passwords.vault",
            ["settings"] = "settings.json",
            ["extensions"] = "extensions.txt",   // list of store extensions, reinstalled on restore
        };

        public static string Label(string item) =>
            item == "bookmarks" ? "Bookmarks" : item == "history" ? "History" : item == "passwords" ? "Passwords"
            : item == "settings" ? "Settings" : item == "extensions" ? "Extensions list" : item;

        public static string DefaultFolder => Path.Combine(AppEnv.DataDir, "Backups");
        static string PendingDir => Path.Combine(AppEnv.DataDir, "restore-pending");
        static string ReinstallFile => Path.Combine(AppEnv.DataDir, "extensions-to-reinstall.txt");

        public static string Folder
        {
            get
            {
                string f = AppSettings.Current.BackupFolder;
                return string.IsNullOrWhiteSpace(f) ? DefaultFolder : f.Trim();
            }
        }

        public static List<string> ChosenItems()
        {
            var st = AppSettings.Current;
            var list = new List<string>();
            if (st.BackupBookmarks) list.Add("bookmarks");
            if (st.BackupHistory) list.Add("history");
            if (st.BackupPasswords) list.Add("passwords");
            if (st.BackupSettings) list.Add("settings");
            if (st.BackupExtensions) list.Add("extensions");
            return list;
        }

        static long Now => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        // ------------------------------------------------------------------ create

        /// <summary>Writes a backup zip. kind: "auto", "manual" or "before-restore". Call History.Flush() first (UI thread).</summary>
        public static string Create(IEnumerable<string> items, string kind, string folder = null)
        {
            folder = folder ?? Folder;
            Directory.CreateDirectory(folder);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmmss");
            string name = "Swiftlet-backup-" + (kind == "manual" ? "" : kind + "-") + stamp + ".zip";
            string path = Path.Combine(folder, name);
            string tmp = path + ".part";
            var included = new List<string>();
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var item in items.Distinct())
                {
                    if (!Files.ContainsKey(item)) continue;
                    byte[] data = item == "extensions" ? ExtensionList() : ReadShared(Path.Combine(AppEnv.DataDir, Files[item]));
                    if (data == null) continue;
                    var entry = zip.CreateEntry(Files[item], CompressionLevel.Optimal);
                    using (var s = entry.Open()) s.Write(data, 0, data.Length);
                    included.Add(item);
                }
                var manifest = new Dictionary<string, object>
                {
                    ["app"] = AppEnv.AppName,
                    ["version"] = Updater.CurrentVersion.ToString(),
                    ["created"] = Now,
                    ["computer"] = Environment.MachineName,
                    ["user"] = Environment.UserName,
                    ["kind"] = kind,
                    ["items"] = included
                };
                var m = zip.CreateEntry("manifest.json");
                using (var w = new StreamWriter(m.Open(), new UTF8Encoding(false))) w.Write(new JavaScriptSerializer().Serialize(manifest));
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
            if (kind == "auto") Prune(folder);
            return path;
        }

        static byte[] ReadShared(string file)
        {
            if (!File.Exists(file)) return null;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                return ms.ToArray();
            }
        }

        /// <summary>Store extensions ("chrome-id", "edge-id", "firefox-slug"), one per line.</summary>
        static byte[] ExtensionList()
        {
            string reg = Path.Combine(AppEnv.DataDir, "extensions.tsv");
            if (!File.Exists(reg)) return null;
            var keys = File.ReadAllLines(reg).Select(l => l.Split('\t')[0])
                .Where(k => k.StartsWith("chrome-") || k.StartsWith("edge-") || k.StartsWith("firefox-")).Distinct().ToList();
            return Encoding.UTF8.GetBytes(string.Join("\r\n", keys));
        }

        /// <summary>Keeps the newest automatic backups only (manual ones are never deleted).</summary>
        static void Prune(string folder)
        {
            int keep = Math.Max(1, AppSettings.Current.BackupKeep);
            foreach (var old in new DirectoryInfo(folder).GetFiles("Swiftlet-backup-auto-*.zip")
                         .OrderByDescending(f => f.Name).Skip(keep))
                try { old.Delete(); } catch { }
        }

        // ------------------------------------------------------------------ schedule

        static bool running;

        /// <summary>Runs an automatic backup if one is due. Safe to call often.</summary>
        public static async void RunIfDue()
        {
            var st = AppSettings.Current;
            if (running || !st.AutoBackup) return;
            long interval = Math.Max(1, st.BackupIntervalHours) * 3600000L;
            if (Now - st.LastBackup < interval) return;
            await RunAsync("auto");
        }

        /// <summary>Backs up the chosen items now. Returns a status line.</summary>
        public static async Task<string> RunAsync(string kind)
        {
            if (running) return "A backup is already running.";
            running = true;
            string status;
            try
            {
                History.Flush();
                var items = ChosenItems();
                if (items.Count == 0) status = "Nothing is selected to back up.";
                else
                {
                    string path = await Task.Run(() => Create(items, kind));
                    status = "Saved " + Path.GetFileName(path);
                    AppSettings.Current.LastBackup = Now;
                }
            }
            catch (Exception ex) { status = "Backup failed: " + ex.Message; }
            finally { running = false; }
            AppSettings.Current.LastBackupStatus = status;
            AppSettings.Save();
            return status;
        }

        public static void Start()
        {
            var timer = new Timer { Interval = 10 * 60 * 1000 }; // check every 10 minutes
            timer.Tick += (s, e) => RunIfDue();
            timer.Start();
            var first = new Timer { Interval = 60 * 1000 };       // and a minute after start
            first.Tick += (s, e) => { first.Stop(); first.Dispose(); RunIfDue(); };
            first.Start();
        }

        // ------------------------------------------------------------------ restore

        public class Info
        {
            public string Path;
            public DateTime Created;
            public string Computer, User, Version;
            public List<string> Items = new List<string>();
        }

        public static Info ReadInfo(string zipPath)
        {
            var info = new Info { Path = zipPath, Created = File.GetLastWriteTime(zipPath) };
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var m = zip.GetEntry("manifest.json");
                if (m == null) throw new InvalidDataException("This isn't a Swiftlet backup.");
                using (var r = new StreamReader(m.Open(), Encoding.UTF8))
                {
                    var d = new JavaScriptSerializer().DeserializeObject(r.ReadToEnd()) as Dictionary<string, object>;
                    if (d == null) throw new InvalidDataException("This isn't a Swiftlet backup.");
                    if (d.TryGetValue("created", out var c))
                        info.Created = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(Convert.ToDouble(c)).ToLocalTime();
                    info.Computer = d.TryGetValue("computer", out var pc) ? pc as string : null;
                    info.User = d.TryGetValue("user", out var u) ? u as string : null;
                    info.Version = d.TryGetValue("version", out var v) ? v as string : null;
                }
                foreach (var item in AllItems)
                    if (zip.GetEntry(Files[item]) != null) info.Items.Add(item);
            }
            return info;
        }

        static byte[] ReadEntry(string zipPath, string item)
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var e = zip.GetEntry(Files[item]);
                if (e == null) return null;
                using (var s = e.Open())
                using (var ms = new MemoryStream()) { s.CopyTo(ms); return ms.ToArray(); }
            }
        }

        public static bool PasswordsReadable(string zipPath)
        {
            var data = ReadEntry(zipPath, "passwords");
            return data != null && Vault.CanDecrypt(data);
        }

        /// <summary>Stages the chosen items; they're put in place when Swiftlet restarts (before anything loads).</summary>
        public static void StageRestore(string zipPath, IEnumerable<string> items)
        {
            if (Directory.Exists(PendingDir)) Directory.Delete(PendingDir, true);
            Directory.CreateDirectory(PendingDir);
            var staged = new List<string>();
            foreach (var item in items)
            {
                var data = ReadEntry(zipPath, item);
                if (data == null) continue;
                File.WriteAllBytes(Path.Combine(PendingDir, Files[item]), data);
                staged.Add(item);
            }
            File.WriteAllLines(Path.Combine(PendingDir, "items.txt"), staged);
        }

        /// <summary>Called at startup before settings, bookmarks, history or passwords are read.</summary>
        public static void ApplyPendingRestore()
        {
            try
            {
                string list = Path.Combine(PendingDir, "items.txt");
                if (!File.Exists(list)) return;
                foreach (var item in File.ReadAllLines(list).Where(Files.ContainsKey))
                {
                    string src = Path.Combine(PendingDir, Files[item]);
                    if (!File.Exists(src)) continue;
                    string dst = item == "extensions" ? ReinstallFile : Path.Combine(AppEnv.DataDir, Files[item]);
                    File.Copy(src, dst, true);
                }
                Directory.Delete(PendingDir, true);
            }
            catch { }
        }

        /// <summary>After a restore: reinstalls store extensions that aren't installed yet.</summary>
        public static async Task ReinstallExtensionsAsync(ExtensionManager ext)
        {
            if (!File.Exists(ReinstallFile)) return;
            var keys = File.ReadAllLines(ReinstallFile).Select(k => k.Trim()).Where(k => k.Length > 0).ToList();
            try { File.Delete(ReinstallFile); } catch { }
            foreach (var key in keys)
            {
                int dash = key.IndexOf('-');
                if (dash <= 0) continue;
                string kind = key.Substring(0, dash), id = key.Substring(dash + 1);
                if (ext.IsInstalled(kind, id)) continue;
                try { await ext.InstallFromStoreAsync(kind, id); } catch { }
            }
        }
    }

    /// <summary>Asks which parts of a backup to restore.</summary>
    class RestoreDialog : Form
    {
        readonly Dictionary<string, CheckBox> boxes = new Dictionary<string, CheckBox>();
        public List<string> Chosen => boxes.Where(b => b.Value.Checked && b.Value.Enabled).Select(b => b.Key).ToList();

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public RestoreDialog(Backup.Info info, bool passwordsReadable)
        {
            Text = "Restore from backup";
            Icon = Theme.AppIcon;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Theme.Toolbar;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f);

            int y = S(18);
            var head = new Label
            {
                AutoSize = false, Text = "Backup from " + info.Created.ToString("d MMM yyyy, h:mm tt") +
                    (string.IsNullOrEmpty(info.Computer) ? "" : " on " + info.Computer) +
                    (string.IsNullOrEmpty(info.Version) ? "" : " (Swiftlet " + info.Version + ")"),
                Font = new Font("Segoe UI Semibold", 10f)
            };
            head.SetBounds(S(20), y, S(400), S(40));
            Controls.Add(head);
            y += S(44);
            var what = new Label { AutoSize = true, Text = "Restore these:", ForeColor = Theme.TextMuted };
            what.Location = new Point(S(20), y);
            Controls.Add(what);
            y += S(26);
            foreach (var item in info.Items)
            {
                var cb = new CheckBox { Text = Backup.Label(item), Checked = true, AutoSize = true, Location = new Point(S(24), y) };
                if (item == "passwords" && !passwordsReadable)
                {
                    cb.Checked = false;
                    cb.Enabled = false;
                    cb.Text = "Passwords (made on another Windows account, can't be opened here)";
                }
                if (item == "extensions") cb.Text = "Extensions (reinstalled from their stores)";
                boxes[item] = cb;
                Controls.Add(cb);
                y += S(28);
            }
            y += S(6);
            var warn = new Label
            {
                AutoSize = false, ForeColor = Theme.TextMuted,
                Text = "What you check replaces what Swiftlet has now. Your current data is backed up first, " +
                       "then Swiftlet restarts."
            };
            warn.SetBounds(S(20), y, S(400), S(40));
            Controls.Add(warn);
            y += S(52);
            var ok = new PillButton { Text = "Restore", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
            ok.FlatAppearance.BorderSize = 0;
            ok.SetBounds(S(236), y, S(90), S(32));
            var cancel = new PillButton { Text = "Cancel", DialogResult = DialogResult.Cancel, FlatStyle = FlatStyle.Flat };
            cancel.FlatAppearance.BorderColor = Theme.Border;
            cancel.SetBounds(S(332), y, S(90), S(32));
            Controls.Add(ok);
            Controls.Add(cancel);
            AcceptButton = ok;
            CancelButton = cancel;
            ClientSize = new Size(S(442), y + S(50));
            Load += (s, e) => Theme.ApplyWindowFrame(this);
        }
    }
}
