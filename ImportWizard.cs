using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>
    /// "Import into Swiftlet": bookmarks, history, settings and passwords from another browser.
    /// Shown by the installer (Swiftlet.exe --import), from the Start menu, or from Settings.
    /// Works without opening a browser window.
    /// </summary>
    class ImportWizard : Form
    {
        static ImportWizard open;

        readonly ComboBox source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly CheckBox cbBookmarks = new CheckBox { Text = "Bookmarks", Checked = true, AutoSize = true };
        readonly CheckBox cbHistory = new CheckBox { Text = "Browsing history", Checked = true, AutoSize = true };
        readonly CheckBox cbSettings = new CheckBox { Text = "Settings (home page and search engine)", Checked = true, AutoSize = true };
        readonly Label status = new Label { AutoSize = false };
        readonly Button import = new PillButton(), close = new PillButton(), pwButton = new PillButton(), htmlButton = new PillButton();
        List<Importer.Source> sources = new List<Importer.Source>();

        /// <summary>Shows the wizard (only one at a time).</summary>
        public static void ShowSingle(IWin32Window owner = null)
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return; }
            open = new ImportWizard();
            if (owner == null) SwiftletContext.Show(open); else open.Show(owner);
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public ImportWizard()
        {
            Text = "Import into Swiftlet";
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(560), S(580));
            if (Theme.AppIcon != null) Icon = Theme.AppIcon;
            BackColor = Theme.Toolbar;
            ForeColor = Theme.Text;

            var logo = new PictureBox { Image = Theme.Logo(S(48)), SizeMode = PictureBoxSizeMode.CenterImage, Location = new Point(S(24), S(22)), Size = new Size(S(48), S(48)) };
            var title = new Label { Text = "Import into Swiftlet", Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Location = new Point(S(84), S(22)) };
            var sub = new Label
            {
                Text = "Bring your bookmarks, history, settings and passwords from the browser you used before.",
                ForeColor = Theme.TextMuted, AutoSize = false, Location = new Point(S(86), S(56)), Size = new Size(S(450), S(40))
            };

            var lSource = new Label { Text = "Import from", AutoSize = true, Location = new Point(S(24), S(110)) };
            source.SetBounds(S(24), S(132), S(512), S(28));

            var lWhat = new Label { Text = "What to import", AutoSize = true, Location = new Point(S(24), S(174)) };
            cbBookmarks.Location = new Point(S(28), S(198));
            cbHistory.Location = new Point(S(28), S(226));
            cbSettings.Location = new Point(S(28), S(254));

            var pwBox = new Panel { Location = new Point(S(24), S(292)), Size = new Size(S(512), S(96)), BackColor = Theme.Omnibox };
            var pwText = new Label
            {
                Text = "Passwords: other browsers lock their saved passwords so only they can read them. " +
                       "Export them to a CSV file in that browser (see how), then choose the file here.",
                AutoSize = false, Location = new Point(S(12), S(10)), Size = new Size(S(488), S(40)), BackColor = Theme.Omnibox, ForeColor = Theme.Text
            };
            var how = new LinkLabel { Text = "How do I export passwords?", AutoSize = true, Location = new Point(S(12), S(60)), BackColor = Theme.Omnibox, LinkColor = Theme.Accent };
            how.Click += (s, e) => ShowPasswordHelp();
            Style(pwButton, "Choose CSV file…", false);
            pwButton.SetBounds(S(340), S(54), S(160), S(32));
            pwButton.Click += (s, e) => ImportPasswords();
            pwBox.Controls.AddRange(new Control[] { pwText, how, pwButton });

            Style(htmlButton, "Import bookmarks from an HTML file…", false);
            htmlButton.SetBounds(S(24), S(402), S(270), S(32));
            htmlButton.Click += (s, e) => ImportHtml();

            status.SetBounds(S(24), S(444), S(512), S(80));
            status.ForeColor = Theme.TextMuted;

            Style(import, "Import", true);
            import.SetBounds(S(336), S(534), S(96), S(34));
            import.Click += (s, e) => RunImport();
            Style(close, "Close", false);
            close.SetBounds(S(440), S(534), S(96), S(34));
            close.Click += (s, e) => Close();
            AcceptButton = import;
            CancelButton = close;

            Controls.AddRange(new Control[] { logo, title, sub, lSource, source, lWhat, cbBookmarks, cbHistory, cbSettings, pwBox, htmlButton, status, import, close });
            foreach (var cb in new[] { cbBookmarks, cbHistory, cbSettings }) cb.ForeColor = Theme.Text;
            source.SelectedIndexChanged += (s, e) => UpdateEnabled();
            Load += (s, e) => Detect();
        }

        void Style(Button b, string text, bool primary)
        {
            b.Text = text;
            b.Tag = primary ? "p" : null;
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = primary ? Theme.Accent : Theme.Toolbar;
            b.ForeColor = primary ? Theme.AccentText : Theme.Text;
            b.FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Border;
            b.FlatAppearance.MouseOverBackColor = primary ? ControlPaint.Dark(Theme.Accent, 0.05f) : Theme.MenuHover;
        }

        void Detect()
        {
            try { sources = Importer.Detect().ToList(); } catch { sources = new List<Importer.Source>(); }
            source.Items.Clear();
            if (sources.Count == 0) source.Items.Add("No other browsers found on this PC");
            else foreach (var s in sources) source.Items.Add(s.Name);
            source.SelectedIndex = 0;
            UpdateEnabled();
        }

        bool HasSource => sources.Count > 0 && source.SelectedIndex >= 0 && source.SelectedIndex < sources.Count;

        void UpdateEnabled()
        {
            cbBookmarks.Enabled = cbHistory.Enabled = cbSettings.Enabled = import.Enabled = HasSource;
        }

        void Report(string text, bool error = false)
        {
            status.Text = text;
            status.ForeColor = error ? Theme.CloseRed : Theme.TextMuted;
            status.Refresh();
        }

        void RunImport()
        {
            if (!HasSource) return;
            var src = sources[source.SelectedIndex];
            var done = new List<string>();
            var failed = new List<string>();
            Cursor = Cursors.WaitCursor;
            Report("Importing from " + src.Name + "…");
            try
            {
                if (cbBookmarks.Checked)
                {
                    try
                    {
                        int added = Importer.Import(src), found = Importer.LastFound;
                        done.Add(added + " new bookmark" + (added == 1 ? "" : "s") +
                                 (found > added ? " (" + (found - added) + " were already in Swiftlet)" : ""));
                    }
                    catch (Exception ex) { failed.Add("bookmarks (" + ex.Message + ")"); }
                }
                if (cbHistory.Checked)
                {
                    try { done.Add(Importer.ImportHistory(src) + " history entries"); }
                    catch (Exception ex) { failed.Add("history (" + ex.Message + ")"); }
                }
                if (cbSettings.Checked)
                {
                    try { var what = Importer.ImportSettings(src); done.Add(what ?? "settings (nothing to change)"); }
                    catch (Exception ex) { failed.Add("settings (" + ex.Message + ")"); }
                }
            }
            finally { Cursor = Cursors.Default; }
            string msg = (done.Count > 0 ? "Imported " + string.Join(", ", done) + " from " + src.Name + "." : "");
            if (failed.Count > 0) msg += (msg.Length > 0 ? " " : "") + "Couldn't import " + string.Join(", ", failed) + ".";
            Report(msg.Length > 0 ? msg : "Nothing selected.", failed.Count > 0 && done.Count == 0);
            close.Text = "Done";
        }

        void ImportPasswords()
        {
            using (var dlg = new OpenFileDialog { Filter = "Password export (*.csv)|*.csv", Title = "Choose the passwords CSV you exported" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    int n = Vault.ImportCsv(dlg.FileName);
                    Report("Imported " + n + " passwords. They're encrypted in Swiftlet.");
                    if (Msg.Show(this, "Imported " + n + " passwords.\n\nThe CSV file contains your passwords in plain text. Delete it now?",
                            "Import into Swiftlet", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        File.Delete(dlg.FileName);
                }
                catch (Exception ex) { Report("Couldn't import that file: " + ex.Message, true); }
            }
        }

        void ImportHtml()
        {
            using (var dlg = new OpenFileDialog { Filter = "Bookmarks file (*.html;*.htm)|*.html;*.htm", Title = "Import bookmarks" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { Report("Imported " + Importer.ImportHtml(dlg.FileName) + " bookmarks from " + Path.GetFileName(dlg.FileName) + "."); }
                catch (Exception ex) { Report("Couldn't import that file: " + ex.Message, true); }
            }
        }

        void ShowPasswordHelp()
        {
            Msg.Show(this,
                "Chrome / Brave / Vivaldi: open chrome://password-manager/settings → Export passwords\n\n" +
                "Microsoft Edge: open edge://wallet/passwords → ⋯ → Export passwords\n\n" +
                "Firefox: open about:logins → ⋯ → Export passwords\n\n" +
                "Opera: Settings → Passwords → ⋮ → Export passwords\n\n" +
                "Bitwarden / 1Password / KeePass: export as CSV\n\n" +
                "Then click \"Choose CSV file…\" here, and delete the CSV afterwards.",
                "Export passwords from another browser", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
