using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Swiftlet
{
    public class Credential
    {
        public string Id { get; set; }
        public string Url { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public long Updated { get; set; }
    }

    public class VaultData
    {
        public List<Credential> Items { get; set; } = new List<Credential>();
        public List<string> Never { get; set; } = new List<string>();   // sites where the user chose "Never save"
        public string MasterSalt { get; set; }
        public string MasterHash { get; set; }
        public int MasterIterations { get; set; }
    }

    /// <summary>
    /// Swiftlet's password manager. The vault file is encrypted with Windows DPAPI (only your Windows account can
    /// decrypt it, same protection Chrome uses on Windows). Viewing, copying or exporting a password additionally
    /// needs Swiftlet's master password (PBKDF2-SHA256, 210,000 rounds).
    /// </summary>
    static class Vault
    {
        static readonly string file = Path.Combine(AppEnv.DataDir, "passwords.vault");
        // Encryption label for the vault. Keep it unchanged (also from the pre-1.0 name), or existing vaults can't be decrypted.
        static readonly byte[] entropy = Encoding.UTF8.GetBytes("Feather.Vault.v1");
        static VaultData data;
        static DateTime unlockedUntil = DateTime.MinValue;
        public static event Action Changed;

        public static VaultData Data { get { if (data == null) Load(); return data; } }

        static JavaScriptSerializer Ser() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static long Now => (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        static void Load()
        {
            try
            {
                if (File.Exists(file))
                {
                    var plain = ProtectedData.Unprotect(File.ReadAllBytes(file), entropy, DataProtectionScope.CurrentUser);
                    data = Ser().Deserialize<VaultData>(Encoding.UTF8.GetString(plain));
                    Array.Clear(plain, 0, plain.Length);
                }
            }
            catch { data = null; }
            if (data == null) data = new VaultData();
            if (data.Items == null) data.Items = new List<Credential>();
            if (data.Never == null) data.Never = new List<string>();
        }

        /// <summary>True if a vault file (e.g. from a backup) can be opened by this Windows account.</summary>
        public static bool CanDecrypt(byte[] vaultFile)
        {
            try
            {
                var plain = ProtectedData.Unprotect(vaultFile, entropy, DataProtectionScope.CurrentUser);
                Array.Clear(plain, 0, plain.Length);
                return true;
            }
            catch { return false; }
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(AppEnv.DataDir);
                var plain = Encoding.UTF8.GetBytes(Ser().Serialize(Data));
                var enc = ProtectedData.Protect(plain, entropy, DataProtectionScope.CurrentUser);
                Array.Clear(plain, 0, plain.Length);
                string tmp = file + ".tmp";
                File.WriteAllBytes(tmp, enc);
                if (File.Exists(file)) File.Replace(tmp, file, null); else File.Move(tmp, file);
            }
            catch { }
            Changed?.Invoke();
        }

        // ---------------------------------------------------------------- matching

        /// <summary>Site key used for matching: host without "www.".</summary>
        public static string SiteOf(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return null;
            if (!url.Contains("://")) url = "https://" + url;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri u) || string.IsNullOrEmpty(u.Host)) return null;
            string h = u.Host.ToLowerInvariant();
            if (h.StartsWith("www.")) h = h.Substring(4);
            return u.IsDefaultPort ? h : h + ":" + u.Port;
        }

        public static List<Credential> For(string url)
        {
            string site = SiteOf(url);
            return site == null ? new List<Credential>() : Data.Items.Where(c => SiteOf(c.Url) == site).OrderByDescending(c => c.Updated).ToList();
        }

        public static Credential ById(string id) => Data.Items.FirstOrDefault(c => c.Id == id);

        public static bool IsNever(string url) { string s = SiteOf(url); return s != null && Data.Never.Contains(s); }

        public static void AddNever(string url)
        {
            string s = SiteOf(url);
            if (s != null && !Data.Never.Contains(s)) { Data.Never.Add(s); Save(); }
        }

        /// <summary>"new", "update" or "same" for a captured login.</summary>
        public static string Classify(string url, string user, string pass)
        {
            var existing = For(url).FirstOrDefault(c => string.Equals(c.Username ?? "", user ?? "", StringComparison.OrdinalIgnoreCase));
            if (existing == null) return "new";
            return existing.Password == pass ? "same" : "update";
        }

        public static void Upsert(string url, string user, string pass, bool save = true)
        {
            var existing = For(url).FirstOrDefault(c => string.Equals(c.Username ?? "", user ?? "", StringComparison.OrdinalIgnoreCase));
            if (existing != null) { existing.Password = pass; existing.Updated = Now; }
            else Data.Items.Add(new Credential { Id = Guid.NewGuid().ToString("N").Substring(0, 12), Url = OriginUrl(url), Username = user ?? "", Password = pass, Updated = Now });
            if (save) Save();
        }

        static string OriginUrl(string url)
        {
            if (!url.Contains("://")) url = "https://" + url;
            return Uri.TryCreate(url, UriKind.Absolute, out Uri u) ? u.GetLeftPart(UriPartial.Authority) + "/" : url;
        }

        public static void Edit(string id, string url, string user, string pass)
        {
            var c = ById(id);
            if (c == null) return;
            if (!string.IsNullOrWhiteSpace(url) && SiteOf(url) != null) c.Url = OriginUrl(url.Trim());
            if (user != null) c.Username = user;
            if (!string.IsNullOrEmpty(pass)) c.Password = pass;
            c.Updated = Now;
            Save();
        }

        public static void Delete(IEnumerable<string> ids)
        {
            var set = new HashSet<string>(ids);
            if (Data.Items.RemoveAll(c => set.Contains(c.Id)) > 0) Save();
        }

        public static void DeleteAll()
        {
            Data.Items.Clear();
            Save();
        }

        // ---------------------------------------------------------------- master password

        public static bool HasMaster => !string.IsNullOrEmpty(Data.MasterHash);
        public static bool Unlocked => DateTime.UtcNow < unlockedUntil;
        public static void Lock() => unlockedUntil = DateTime.MinValue;

        static byte[] Derive(string pw, byte[] salt, int iterations)
        {
            using (var kdf = new Rfc2898DeriveBytes(pw, salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(32);
        }

        public static void SetMaster(string pw)
        {
            var salt = new byte[16];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            Data.MasterIterations = 210000;
            Data.MasterSalt = Convert.ToBase64String(salt);
            Data.MasterHash = Convert.ToBase64String(Derive(pw, salt, Data.MasterIterations));
            Save();
            unlockedUntil = DateTime.UtcNow.AddMinutes(5);
        }

        public static bool CheckMaster(string pw)
        {
            if (!HasMaster || pw == null) return false;
            var expected = Convert.FromBase64String(Data.MasterHash);
            var actual = Derive(pw, Convert.FromBase64String(Data.MasterSalt), Data.MasterIterations);
            int diff = expected.Length ^ actual.Length;
            for (int i = 0; i < Math.Min(expected.Length, actual.Length); i++) diff |= expected[i] ^ actual[i];
            if (diff != 0) return false;
            unlockedUntil = DateTime.UtcNow.AddMinutes(5);
            return true;
        }

        /// <summary>Forgotten master password: removes it together with every saved password.</summary>
        public static void Reset()
        {
            data = new VaultData();
            Lock();
            Save();
        }

        /// <summary>Asks for (or creates) the master password. True when the vault may be shown/exported.</summary>
        public static bool EnsureUnlocked(Form owner, string reason)
        {
            if (Unlocked) return true;
            if (!HasMaster)
            {
                var pw = PasswordPrompt.Create(owner);
                if (pw == null) return false;
                SetMaster(pw);
                return true;
            }
            for (int attempt = 0; attempt < 5; attempt++)
            {
                var pw = PasswordPrompt.Ask(owner, reason, attempt > 0);
                if (pw == null) return false;
                if (CheckMaster(pw)) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- CSV import / export

        /// <summary>Imports a passwords CSV exported by Chrome, Edge, Brave, Firefox, Opera, Bitwarden, 1Password, etc.</summary>
        public static int ImportCsv(string path)
        {
            var rows = ParseCsv(File.ReadAllText(path));
            if (rows.Count < 2) throw new InvalidDataException("The file has no passwords.");
            var head = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
            int Col(params string[] names) { foreach (var n in names) { int i = head.IndexOf(n); if (i >= 0) return i; } return -1; }
            int cUrl = Col("url", "login_uri", "origin", "website", "web site", "login url", "hostname");
            int cUser = Col("username", "login_username", "login", "user", "email", "user name");
            int cPass = Col("password", "login_password");
            if (cUrl < 0 || cPass < 0) throw new InvalidDataException("This CSV doesn't look like a password export (needs url and password columns).");
            int added = 0;
            foreach (var r in rows.Skip(1))
            {
                string url = cUrl < r.Length ? r[cUrl].Trim() : "";
                string pass = cPass < r.Length ? r[cPass] : "";
                string user = cUser >= 0 && cUser < r.Length ? r[cUser].Trim() : "";
                if (url.Length == 0 || pass.Length == 0 || SiteOf(url) == null) continue;
                if (url.StartsWith("android://", StringComparison.OrdinalIgnoreCase)) continue;
                Upsert(url, user, pass, save: false);
                added++;
            }
            Save();
            return added;
        }

        /// <summary>Writes a Chrome-compatible passwords CSV (plain text: keep it safe and delete it after use).</summary>
        public static void ExportCsv(string path)
        {
            var sb = new StringBuilder("name,url,username,password,note\r\n");
            foreach (var c in Data.Items.OrderBy(c => SiteOf(c.Url)))
                sb.Append(Csv(SiteOf(c.Url))).Append(',').Append(Csv(c.Url)).Append(',').Append(Csv(c.Username)).Append(',')
                  .Append(Csv(c.Password)).Append(",\r\n");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }

        public static string Csv(string v)
        {
            v = v ?? "";
            return v.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
        }

        static List<string[]> ParseCsv(string text)
        {
            var rows = new List<string[]>();
            var row = new List<string>();
            var cell = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (quoted)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else if (c == '"') quoted = false;
                    else cell.Append(c);
                }
                else if (c == '"') quoted = true;
                else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
                else if (c == '\n' || c == '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(cell.ToString()); cell.Clear();
                    if (row.Count > 1 || row[0].Length > 0) rows.Add(row.ToArray());
                    row = new List<string>();
                }
                else if (c != '﻿') cell.Append(c);
            }
            if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row.ToArray()); }
            return rows;
        }

        // ---------------------------------------------------------------- page script

        /// <summary>
        /// Injected into web pages. It only reports where a login field is and what was submitted;
        /// saved passwords are offered from a native Swiftlet popup the page can't see or click.
        /// </summary>
        public const string PageScript = @"(function(){
if (window.top !== window || window.__swiftletPw) return; window.__swiftletPw = true;
if (!window.chrome || !chrome.webview || !/^https?:$/.test(location.protocol)) return;
var lastField = null;
function vis(el){ return el && el.offsetParent !== null && !el.disabled && !el.readOnly; }
function pwFields(root){ return Array.prototype.filter.call((root||document).querySelectorAll('input[type=password]'), vis); }
function userFor(pw){
  var all = Array.prototype.slice.call((pw.form||document).querySelectorAll('input'));
  for (var i = all.indexOf(pw) - 1; i >= 0; i--) {
    var t = (all[i].getAttribute('type') || 'text').toLowerCase();
    if ((t === 'text' || t === 'email' || t === 'tel') && vis(all[i])) return all[i];
  }
  return null;
}
function isLoginField(el){
  if (!el || el.tagName !== 'INPUT') return false;
  if ((el.type||'').toLowerCase() === 'password') return vis(el);
  return pwFields().some(function(p){ return userFor(p) === el; });
}
function report(el){
  if (window.__swFilling) return; // filling moves the focus between the fields: no picker for that
  var r = el.getBoundingClientRect();
  chrome.webview.postMessage({ cmd: 'pw.focus', x: r.left, y: r.bottom, w: r.width, dpr: window.devicePixelRatio || 1 });
}
document.addEventListener('focusin', function(e){ if (isLoginField(e.target)) { lastField = e.target; report(e.target); } }, true);
document.addEventListener('mousedown', function(e){ if (e.target === document.activeElement && isLoginField(e.target)) { lastField = e.target; report(e.target); } }, true);
document.addEventListener('focusout', function(e){ if (e.target === lastField) chrome.webview.postMessage({ cmd: 'pw.blur' }); }, true);
window.__swiftletFill = function(user, pass){
  var pw = lastField && lastField.type === 'password' ? lastField : null;
  if (!pw) { var list = pwFields(); pw = list.filter(function(p){ return userFor(p) === lastField; })[0] || list[0]; }
  if (!pw) return false;
  var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
  function put(el, v){ el.focus(); setter.call(el, v); el.dispatchEvent(new Event('input', { bubbles: true })); el.dispatchEvent(new Event('change', { bubbles: true })); }
  var u = userFor(pw);
  window.__swFilling = true;
  try { if (u && user) put(u, user); put(pw, pass); }
  finally { setTimeout(function(){ window.__swFilling = false; }, 400); }
  return true;
};
function capture(root){
  var list = pwFields(root || document).filter(function(p){ return p.value; });
  if (!list.length) list = pwFields().filter(function(p){ return p.value; });
  if (!list.length) return;
  var u = userFor(list[0]);
  chrome.webview.postMessage({ cmd: 'pw.submit', username: u ? u.value : '', password: list[list.length - 1].value });
}
document.addEventListener('submit', function(e){ capture(e.target); }, true);
document.addEventListener('keydown', function(e){ if (e.key === 'Enter' && e.target && e.target.tagName === 'INPUT' && pwFields().length) capture(e.target.form); }, true);
document.addEventListener('click', function(e){
  var b = e.target && e.target.closest && e.target.closest('button,input[type=submit],[role=button]');
  if (b && pwFields().length) capture(b.form);
}, true);
})();";
    }

    // ====================================================================== dialogs & popups

    /// <summary>Native master-password dialogs (the master password never touches a web page).</summary>
    static class PasswordPrompt
    {
        static Form NewDialog(Form owner, string title, int height, out Func<int, int> S)
        {
            float s = (owner?.DeviceDpi ?? 96) / 96f;
            S = v => (int)Math.Round(v * s);
            var f = new Form
            {
                Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                ShowInTaskbar = false, StartPosition = owner != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen,
                Font = new Font("Segoe UI", 9f), ClientSize = new Size(S(420), S(height))
            };
            if (Theme.AppIcon != null) f.Icon = Theme.AppIcon;
            return f;
        }

        public static string Ask(Form owner, string reason, bool wrong)
        {
            using (var f = NewDialog(owner, "Swiftlet password manager", 170, out var S))
            {
                var msg = new Label { Text = (wrong ? "That master password is wrong. Try again.\n" : "") + (reason ?? "Enter your Swiftlet master password."),
                    Location = new Point(S(14), S(14)), Size = new Size(S(392), S(40)), ForeColor = wrong ? Color.Firebrick : SystemColors.ControlText };
                var box = new TextBox { UseSystemPasswordChar = true, Location = new Point(S(14), S(62)), Width = S(392) };
                var forgot = new LinkLabel { Text = "Forgot it?", Location = new Point(S(14), S(130)), AutoSize = true };
                var ok = new PillButton { Text = "Unlock", DialogResult = DialogResult.OK, Location = new Point(S(232), S(124)), Size = new Size(S(84), S(30)) };
                var cancel = new PillButton { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(S(322), S(124)), Size = new Size(S(84), S(30)) };
                forgot.Click += (o, e) =>
                {
                    if (Msg.Show(f, "Without the master password your saved passwords can't be shown.\n\nReset the master password and DELETE all passwords saved in Swiftlet?",
                            "Reset password manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    { Vault.Reset(); f.DialogResult = DialogResult.Abort; f.Close(); }
                };
                f.Controls.AddRange(new Control[] { msg, box, forgot, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                f.Shown += (o, e) => box.Focus();
                Theme.StyleDialog(f);
                var r = f.ShowDialog(owner);
                return r == DialogResult.OK ? box.Text : null;
            }
        }

        public static string Create(Form owner)
        {
            using (var f = NewDialog(owner, "Create a master password", 230, out var S))
            {
                var msg = new Label
                {
                    Text = "Protect your saved passwords. Swiftlet asks for this master password before showing, copying or exporting them. " +
                           "It can't be recovered, so choose one you'll remember.",
                    Location = new Point(S(14), S(12)), Size = new Size(S(392), S(52))
                };
                var l1 = new Label { Text = "Master password (8+ characters)", Location = new Point(S(14), S(70)), AutoSize = true };
                var p1 = new TextBox { UseSystemPasswordChar = true, Location = new Point(S(14), S(90)), Width = S(392) };
                var l2 = new Label { Text = "Confirm", Location = new Point(S(14), S(122)), AutoSize = true };
                var p2 = new TextBox { UseSystemPasswordChar = true, Location = new Point(S(14), S(142)), Width = S(392) };
                var ok = new PillButton { Text = "Create", Location = new Point(S(232), S(186)), Size = new Size(S(84), S(30)) };
                var cancel = new PillButton { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(S(322), S(186)), Size = new Size(S(84), S(30)) };
                ok.Click += (o, e) =>
                {
                    if (p1.Text.Length < 8) { Msg.Show(f, "Use at least 8 characters.", "Swiftlet"); return; }
                    if (p1.Text != p2.Text) { Msg.Show(f, "The two passwords don't match.", "Swiftlet"); return; }
                    f.DialogResult = DialogResult.OK; f.Close();
                };
                f.Controls.AddRange(new Control[] { msg, l1, p1, l2, p2, ok, cancel });
                f.AcceptButton = ok; f.CancelButton = cancel;
                f.Shown += (o, e) => p1.Focus();
                Theme.StyleDialog(f);
                return f.ShowDialog(owner) == DialogResult.OK ? p1.Text : null;
            }
        }
    }

    /// <summary>Account chooser shown under a login field. It never takes focus, so typing keeps working.</summary>
    class AccountPicker : Form
    {
        readonly List<Credential> creds;
        public event Action<Credential> Picked;
        public event Action ManageClicked;
        int hover = -1;
        readonly Font bold = new Font("Segoe UI Semibold", 9.5f), small = new Font("Segoe UI", 8.5f), icon = Theme.Icons(11f);

        public AccountPicker(List<Credential> creds)
        {
            this.creds = creds;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Theme.MenuBack;
            ClientSize = new Size(S(300), RowH * (creds.Count + 1) + S(8));
            Theme.RoundCorners(this);
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        int RowH => S(46);
        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 /*NOACTIVATE*/ | 0x00000080 /*TOOLWINDOW*/ | 0x00000008 /*TOPMOST*/;
                cp.ClassStyle |= 0x20000; // drop shadow
                return cp;
            }
        }

        int RowAt(Point p) { int i = (p.Y - S(4)) / RowH; return p.Y < S(4) || i > creds.Count ? -1 : i; }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); int h = RowAt(e.Location); if (h != hover) { hover = h; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = RowAt(e.Location);
            if (i < 0) return;
            if (i < creds.Count) Picked?.Invoke(creds[i]); else ManageClicked?.Invoke();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.MenuBack);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            for (int i = 0; i <= creds.Count; i++)
            {
                var r = new Rectangle(S(4), S(4) + i * RowH, Width - S(8), RowH);
                if (i == hover) Theme.Fill(g, Theme.MenuHover, r, S(6));
                if (i == creds.Count)
                {
                    using (var p = new Pen(Theme.Border)) g.DrawLine(p, S(8), r.Top, Width - S(8), r.Top);
                    TextRenderer.DrawText(g, "Manage passwords…", small, new Rectangle(r.Left + S(44), r.Top, r.Width - S(50), r.Height), Theme.Accent,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                    continue;
                }
                TextRenderer.DrawText(g, "", icon, new Rectangle(r.Left + S(6), r.Top, S(32), r.Height), Theme.TextMuted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
                string user = string.IsNullOrEmpty(creds[i].Username) ? "(no username)" : creds[i].Username;
                TextRenderer.DrawText(g, user, bold, new Rectangle(r.Left + S(44), r.Top + S(5), r.Width - S(50), S(20)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, "••••••••  ·  " + Vault.SiteOf(creds[i].Url), small, new Rectangle(r.Left + S(44), r.Top + S(24), r.Width - S(50), S(18)),
                    Theme.TextFaint, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>"Save password?" bubble shown at the top-right of the page after a login.</summary>
    class SavePasswordBar : Control
    {
        readonly Label text = new Label { AutoSize = false };
        readonly Button save = new PillButton(), never = new PillButton(), close = new PillButton();
        public event Action SaveClicked, NeverClicked, CloseClicked;

        public SavePasswordBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Size = new Size(S(380), S(120));
            text.Font = new Font("Segoe UI", 9.5f);
            Setup(save, "Save", () => SaveClicked?.Invoke(), true);
            Setup(never, "Never for this site", () => NeverClicked?.Invoke(), false);
            Setup(close, "", () => CloseClicked?.Invoke(), false);
            close.Font = Theme.Icons(8f);
            Controls.AddRange(new Control[] { text, save, never, close });
            ApplyTheme();
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        void Setup(Button b, string t, Action a, bool primary)
        {
            b.Text = t; b.FlatStyle = FlatStyle.Flat; b.TabStop = false; b.Tag = primary ? "p" : null;
            b.Font = new Font("Segoe UI", 9f);
            b.Click += (s, e) => a();
        }

        public void SetMessage(string message, bool update)
        {
            text.Text = message;
            save.Text = update ? "Update" : "Save";
        }

        public void ApplyTheme()
        {
            BackColor = text.BackColor = Theme.Toolbar;
            text.ForeColor = Theme.Text;
            foreach (var b in new[] { save, never, close })
            {
                bool primary = b.Tag as string == "p";
                b.BackColor = primary ? Theme.Accent : Theme.Toolbar;
                b.ForeColor = primary ? Theme.AccentText : Theme.Text;
                b.FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Border;
                b.FlatAppearance.BorderSize = b == close ? 0 : 1;
                b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Dark(Theme.Accent, 0.05f) : Theme.MenuHover;
            }
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            close.SetBounds(Width - S(40), S(8), S(30), S(30));
            text.SetBounds(S(16), S(14), Width - S(60), S(52));
            save.SetBounds(Width - S(16) - S(90), Height - S(44), S(90), S(32));
            never.SetBounds(save.Left - S(8) - S(150), Height - S(44), S(150), S(32));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Toolbar);
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }
    }
}
