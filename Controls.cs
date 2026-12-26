using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Swiftlet
{
    class BrowserTab
    {
        public WebView2 View;          // created lazily (restored tabs load only when opened)
        public Task InitTask = Task.CompletedTask;
        public string Title = "New Tab";
        public Image Favicon;
        public bool Loading, Ready, Closed;
        public string PendingUrl;      // where to go once the engine is ready
        public string LoginUrl, LoginUser, LoginPass; // login captured on this tab, waiting to be offered for saving

        public CoreWebView2 Core => Ready && !Closed ? View.CoreWebView2 : null;
        public string Navigating;
        public string YtScriptId;      // the built-in YouTube tools script registered on this tab
        public CoreWebView2Environment Env;
        // ad blocker
        public bool AdFilterOn;
        public string AdScriptId, AdSite, MainNavUri;
        public int AdsBlocked;
        public bool PlayingAudio, Muted;   // shown as a speaker on the tab; click it to mute
        // translation
        public bool TrOn, TrAllowed, TrUi;  // page shown in English / page may ask for translations / a bubble or picture overlay is open
        public string PageLang;            // the page's language as it reports it ("" = unknown, "other" = not English by the look of it)
        public string TrStickySite;        // keep translating pages of this site in this tab (until "Show original")
        public DateTime TrPickAt, ChatPendingAt, HidePickAt;
        public DateTime HiddenAt = DateTime.Now;   // when it last went to the background
        public bool Asleep;                        // put to sleep to save memory (wakes up when shown)
        public string LastLinkHref;                // the link last clicked in the page (told by the page itself)
        public DateTime LastLinkAt;
        public int ScriptRun;                      // which run of the page-script setup is the latest
        public bool AskingUnresponsive;            // the "isn't responding" question is on screen for this tab

        public string Url => Navigating ?? (Core != null ? Core.Source : PendingUrl);
    }

    static class InputBox
    {
        public static string Show(Form owner, string title, string prompt, string okText = "Install", string initial = null)
        {
            float s = owner.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * s);
            using (var f = new Form())
            {
                f.Text = title;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.Font = new Font("Segoe UI", 9f);
                f.ClientSize = new Size(S(520), S(132));
                if (Theme.AppIcon != null) f.Icon = Theme.AppIcon;

                var label = new Label { Text = prompt, Location = new Point(S(12), S(12)), Size = new Size(S(496), S(36)) };
                var box = new TextBox { Location = new Point(S(12), S(52)), Width = S(496) };
                var ok = new PillButton { Text = okText, DialogResult = DialogResult.OK, Location = new Point(S(332), S(92)), Size = new Size(S(84), S(28)) };
                var cancel = new PillButton { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(S(424), S(92)), Size = new Size(S(84), S(28)) };
                f.Controls.AddRange(new Control[] { label, box, ok, cancel });
                f.AcceptButton = ok;
                f.CancelButton = cancel;
                if (initial != null) { box.Text = initial; f.Shown += (o, e) => box.SelectAll(); }
                if (okText == "Install" && Clipboard.ContainsText())
                {
                    string clip = Clipboard.GetText().Trim();
                    if (ExtensionManager.TryParseStoreUrl(clip, out _, out _)) box.Text = clip;
                }
                Theme.StyleDialog(f);
                return f.ShowDialog(owner) == DialogResult.OK ? box.Text : null;
            }
        }
    }

    /// <summary>Small window that shows an extension's toolbar popup (chrome-extension://id/popup.html).</summary>
    class PopupForm : Form
    {
        readonly WebView2 view = new WebView2 { Dock = DockStyle.Fill };
        readonly string url;
        readonly Point anchor;
        readonly Action<string> openTab;
        bool closing;

        public PopupForm(string url, Point anchorTopRight, Action<string> openTab)
        {
            this.url = url;
            anchor = anchorTopRight;
            this.openTab = openTab;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(200, 200, 200);
            Padding = new Padding(1);
            ClientSize = new Size(S(240), S(80));
            Controls.Add(view);
            Theme.RoundCorners(this);
            Place();
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ return cp; }
        }

        void Place()
        {
            var wa = Screen.FromPoint(anchor).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(anchor.X - Width, wa.Right - Width));
            int y = Math.Max(wa.Top, Math.Min(anchor.Y, wa.Bottom - Height));
            Location = new Point(x, y);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                await view.EnsureCoreWebView2Async(await AppEnv.GetEnvironmentAsync());
                if (IsDisposed) return;
                var core = view.CoreWebView2;
                core.WindowCloseRequested += (s, a) => SafeClose();
                core.NewWindowRequested += (s, a) => { a.Handled = true; openTab(a.Uri); };
                core.NavigationCompleted += async (s, a) =>
                {
                    await FitAsync();
                    await Task.Delay(350);
                    await FitAsync();
                };
                core.Navigate(url);
                view.Focus();
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    Msg.Show(Owner, "Couldn't open the extension popup.\n\n" + ex.Message, AppEnv.AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    SafeClose();
                }
            }
        }

        async Task FitAsync()
        {
            if (IsDisposed || closing || view.CoreWebView2 == null) return;
            try
            {
                string r = await view.CoreWebView2.ExecuteScriptAsync(
                    "(function(){var d=document.documentElement,b=document.body;" +
                    "return Math.max(d.scrollWidth,b?b.scrollWidth:0)+','+Math.max(d.scrollHeight,b?b.scrollHeight:0);})()");
                var parts = r.Trim('"').Split(',');
                if (parts.Length != 2 || IsDisposed) return;
                double scale = DeviceDpi / 96.0 * view.ZoomFactor;
                int w = (int)(double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture) * scale) + 2;
                int h = (int)(double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) * scale) + 2;
                w = Math.Max(S(220), Math.Min(S(800), w));
                h = Math.Max(S(60), Math.Min(S(600), h));
                ClientSize = new Size(w, h);
                Place();
            }
            catch { }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            SafeClose(); // behaves like a popup: click elsewhere to dismiss
        }

        void SafeClose()
        {
            if (closing || IsDisposed) return;
            closing = true;
            BeginInvoke((Action)Close);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            view.Dispose();
        }
    }

    /// <summary>Chrome-style "Bookmark added / Edit bookmark" dialog with a folder picker.</summary>
    static class BookmarkDialog
    {
        /// <summary>Returns false if the user chose Remove.</summary>
        public static bool Show(Form owner, Bookmark b, bool justAdded)
        {
            float s = owner.DeviceDpi / 96f;
            int S(int v) => (int)Math.Round(v * s);
            using (var f = new Form())
            {
                f.Text = justAdded ? "Bookmark added" : "Edit bookmark";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.Font = new Font("Segoe UI", 9f);
                f.ClientSize = new Size(S(460), S(186));
                if (Theme.AppIcon != null) f.Icon = Theme.AppIcon;

                var l1 = new Label { Text = "Name", Location = new Point(S(14), S(18)), AutoSize = true };
                var name = new TextBox { Text = b.Title, Location = new Point(S(80), S(14)), Width = S(364) };
                var l2 = new Label { Text = "URL", Location = new Point(S(14), S(54)), AutoSize = true };
                var url = new TextBox { Text = b.Url, Location = new Point(S(80), S(50)), Width = S(364) };
                var l3 = new Label { Text = "Folder", Location = new Point(S(14), S(90)), AutoSize = true };
                var folder = new ComboBox { Location = new Point(S(80), S(86)), Width = S(364), DropDownStyle = ComboBoxStyle.DropDownList };
                var folders = Bookmarks.Folders();
                foreach (var fd in folders) folder.Items.Add(Bookmarks.PathOf(fd));
                var current = Bookmarks.ParentOf(b) ?? Bookmarks.Root;
                folder.SelectedIndex = Math.Max(0, folders.IndexOf(current));
                var remove = new PillButton { Text = "Remove", DialogResult = DialogResult.Abort, Location = new Point(S(268), S(140)), Size = new Size(S(84), S(30)) };
                var done = new PillButton { Text = "Done", DialogResult = DialogResult.OK, Location = new Point(S(360), S(140)), Size = new Size(S(84), S(30)) };
                f.Controls.AddRange(new Control[] { l1, name, l2, url, l3, folder, remove, done });
                f.AcceptButton = done;
                f.CancelButton = done;
                f.Shown += (o, e) => { name.Focus(); name.SelectAll(); };

                Theme.StyleDialog(f);

                var r = f.ShowDialog(owner);
                if (r == DialogResult.Abort) { Bookmarks.Remove(b); return false; }
                var chosen = folder.SelectedIndex >= 0 ? folders[folder.SelectedIndex] : current;
                if (chosen != current) Bookmarks.Move(new[] { b.Id }, chosen.Id);
                Bookmarks.Update(b.Id, name.Text, url.Text);
                return true;
            }
        }
    }
}
