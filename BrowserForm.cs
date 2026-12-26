using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Swiftlet
{
    public class BrowserForm : Form
    {
        // ---------------------------------------------------------------- UI parts
        readonly TabStrip tabStrip = new TabStrip();
        readonly NavBar navBar = new NavBar();
        readonly ToolStrip bookmarkBar = new ToolStrip();
        readonly Panel content = new Panel();
        readonly FindBar findBar = new FindBar { Visible = false };
        readonly SavePasswordBar saveBar = new SavePasswordBar { Visible = false };
        ToolStrip toolbar; // right side of the nav bar: Add to Swiftlet, Update, extension icons, menus
        ToolStripButton backBtn, fwdBtn, reloadBtn, homeBtn, storeBtn, updateBtn;
        ToolStripLabel privateLabel;
        TextBox address;
        ToolStripDropDownButton extMenuBtn, mainMenuBtn;
        readonly List<ToolStripItem> extButtons = new List<ToolStripItem>();

        // ---------------------------------------------------------------- state shared by all windows
        static readonly ExtensionManager extensions = new ExtensionManager();
        static bool extensionsStarted, updateCheckStarted, faviconFetchStarted;
        static Updater.Release pendingRelease;
        static readonly string SessionFile = Path.Combine(AppEnv.DataDir, "session.txt");
        static readonly Font GlyphFont = Theme.Icons(10.5f);

        // ---------------------------------------------------------------- per-window state
        readonly bool isPrivate, restoreSession, isTor;
        readonly string startUrl;
        List<ExtInfo> extInfos = new List<ExtInfo>();
        bool installing, runtimeErrorShown;
        string[] storeTarget; // { kind, id } of the store page being viewed
        readonly Stack<string> closedTabs = new Stack<string>();
        bool fullscreen;
        FormWindowState prevState;
        FormBorderStyle prevBorder;
        Rectangle prevBounds;
        int findIndex, findTotal;
        string findLast = "";

        BrowserTab Current => tabStrip.Selected;
        public bool IsPrivateWindow => isPrivate;

        /// <summary>A link opened from outside (another launch of Swiftlet): new tab in this window.</summary>
        public void OpenFromOutside(string url)
        {
            AddTab(NormalizeInput(url) ?? AppEnv.NewTabUrl, true);
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
        static List<BrowserForm> AllWindows => Application.OpenForms.OfType<BrowserForm>().ToList();

        // Menus over a web page misbehave while the page (another process) holds the keyboard focus:
        // they can close by themselves on the next mouse move. Park the focus on this invisible button first.
        readonly Button focusSink = new Button { Location = new Point(-200, -200), Size = new Size(1, 1), TabStop = false };
        bool focusParked;

        public void ParkFocus()
        {
            if (IsDisposed) return;
            var view = Current?.View;
            if (view != null && view.ContainsFocus || ActiveControl is WebView2)
            {
                focusParked = true;
                focusSink.Focus();
            }
        }

        public void RestoreFocusAfterPopup()
        {
            if (IsDisposed || !focusParked) return;
            focusParked = false;
            if (ActiveControl == focusSink && Form.ActiveForm == this) Current?.View?.Focus();
        }

        public BrowserForm(string startUrl, bool isPrivate, bool restoreSession, bool isTor = false)
        {
            this.startUrl = startUrl;
            this.isTor = isTor;
            if (isTor) isPrivate = true; // Tor windows keep nothing, like private windows
            this.isPrivate = isPrivate;
            this.restoreSession = restoreSession && !isPrivate;
            Text = AppEnv.AppName;
            Font = new Font("Segoe UI", 9f);
            MinimumSize = new Size(S(500), S(300));
            ToolStripManager.Renderer = new FlatRenderer(); // menus and context menus get the flat look
            StartPosition = AllWindows.Count == 0 ? FormStartPosition.CenterScreen : FormStartPosition.WindowsDefaultLocation;
            Size = new Size(S(1280), S(820));
            WindowState = FormWindowState.Maximized; // windows open maximized, like Chrome; the restore button makes them smaller
            Icon = Theme.AppIcon ?? Icon;

            BuildToolbar();
            BuildBookmarkBar();
            content.Dock = DockStyle.Fill;
            content.Controls.Add(findBar);
            content.Controls.Add(saveBar);
            content.Resize += (s, e) => PositionOverlays();
            saveBar.SaveClicked += () => { var p = pendingSave; HideSaveBar(); if (p != null) Vault.Upsert(p[0], p[1], p[2]); };
            saveBar.NeverClicked += () => { var p = pendingSave; HideSaveBar(); if (p != null) Vault.AddNever(p[0]); };
            saveBar.CloseClicked += HideSaveBar;
            Deactivate += (s, e) => ClosePicker();
            Move += (s, e) => ClosePicker();
            findBar.Search += DoFind;
            findBar.Closed += HideFind;

            tabStrip.Dock = DockStyle.Top;
            tabStrip.IsPrivate = isPrivate;
            tabStrip.TabClicked += t => SelectTab(t);
            tabStrip.TabCloseClicked += t => CloseTab(t);
            tabStrip.TabAudioClicked += t => { try { if (t.Core != null) t.Core.IsMuted = !t.Core.IsMuted; } catch { } };
            tabStrip.TabRightClicked += (t, pt) => ShowTabMenu(t, pt);
            tabStrip.NewTabClicked += () => NewTab();
            tabStrip.TabsReordered += () => ScheduleSessionSave();
            StartEnginePanelWatch();
            StartSleepTimer();
            tabStrip.TabTornOff += (t, pt) => TearOff(t, pt);
            tabStrip.WindowDragRequested += DragWindowByTab;
            tabStrip.TabDraggedOutside += pt =>
            {
                // show where the tab would land in another window
                foreach (var w in AllWindows.Where(x => x != this && !x.IsDisposed))
                {
                    bool over = w.isPrivate == isPrivate && w.isTor == isTor && w.Visible && w.WindowState != FormWindowState.Minimized
                        && w.tabStrip.RectangleToScreen(w.tabStrip.ClientRectangle).Contains(pt);
                    if (over) w.tabStrip.ShowDropMarker(pt); else w.tabStrip.ClearDropMarker();
                }
            };
            tabStrip.ListAllClicked += ShowAllTabsMenu;
            Activated += (s, e) => tabStrip.WindowActive = true;
            Deactivate += (s, e) => tabStrip.WindowActive = false;

            // Dock order: last added docks first (tab strip, toolbar, bookmarks bar, then the page).
            Controls.Add(focusSink);
            Controls.Add(content);
            Controls.Add(bookmarkBar);
            Controls.Add(navBar);
            Controls.Add(tabStrip);

            AppSettings.Changed += OnSettingsChanged;
            Bookmarks.Changed += OnBookmarksChanged;
            Downloads.Changed += OnDownloadsChanged;
            if (!vtHooked)
            {
                vtHooked = true;
                VirusTotal.Flagged += d => OnVirusTotalResult(d, true);
                VirusTotal.Skipped += d => OnVirusTotalResult(d, false);
            }
            AdBlock.Changed += OnAdBlockChanged;
            TorService.Changed += OnAdBlockChanged; // refreshes Settings pages too
            Downloads.Started += OnDownloadStarted;
            Downloads.Finished += OnDownloadFinished;
            Favicons.Updated += OnFaviconsUpdated;
            Vault.Changed += OnVaultChanged;
            ApplyTheme();
            ApplySettingsToUi();
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            AppSettings.Changed -= OnSettingsChanged;
            Bookmarks.Changed -= OnBookmarksChanged;
            Downloads.Changed -= OnDownloadsChanged;
            AdBlock.Changed -= OnAdBlockChanged;
            TorService.Changed -= OnAdBlockChanged;
            Downloads.Started -= OnDownloadStarted;
            Downloads.Finished -= OnDownloadFinished;
            Favicons.Updated -= OnFaviconsUpdated;
            if (toast != null && !toast.IsDisposed) toast.Close();
            Vault.Changed -= OnVaultChanged;
            ClosePicker();
            base.OnFormClosed(e);
        }

        // ================================================================== toolbar & menus

        void BuildToolbar()
        {
            navBar.Dock = DockStyle.Top;
            toolbar = navBar.RightStrip;
            toolbar.ImageScalingSize = new Size(S(18), S(18));
            navBar.LeftStrip.ImageScalingSize = new Size(S(18), S(18));

            backBtn = Glyph("", "Back (Alt+Left)", (s, e) => Current?.Core?.GoBack());
            fwdBtn = Glyph("", "Forward (Alt+Right)", (s, e) => Current?.Core?.GoForward());
            reloadBtn = Glyph("", "Reload (F5)", (s, e) => ReloadOrStop());
            homeBtn = Glyph("", "Home (Alt+Home)", (s, e) => Navigate(AppSettings.Current.HomeUrl));

            address = navBar.Address.Box;
            address.KeyDown += Address_KeyDown;
            address.Enter += (s, e) => BeginInvoke((Action)(() =>
            {
                addressEdited = false;
                string url = Current?.Url;
                suppressSuggest = true; // focusing the bar shows the address; suggestions start when you type
                address.Text = string.IsNullOrEmpty(url) || AppEnv.IsNewTab(url) || url == "about:blank" ? "" : url;
                address.SelectAll();
                suppressSuggest = false;
            }));
            address.LostFocus += (s, e) => { addressEdited = false; UpdateChrome(); BeginInvoke((Action)HideSuggest); };
            address.TextChanged += (s, e) => OnAddressTyped();
            Deactivate += (s, e) => HideSuggest();
            navBar.Address.StarClicked += (s, e) => ToggleBookmark();
            navBar.Address.ZoomClicked += (s, e) => ShowZoomBubble();
            navBar.Address.SiteInfoClicked += (s, e) => ShowSiteInfo();
            navBar.Address.Logo = Theme.Logo(S(18));

            storeBtn = AccentButton("Add to Swiftlet", S(124), "Install this extension in Swiftlet");
            storeBtn.Click += StoreBtn_Click;
            updateBtn = AccentButton("Update", S(84), "A new version of Swiftlet is ready");
            updateBtn.Click += (s, e) => PromptInstall();

            privateLabel = new ToolStripLabel("" + (isTor ? "  Tor" : "  Private"))
            {
                Visible = isPrivate, Font = new Font("Segoe UI Semibold", 9f), Margin = new Padding(0, 0, S(8), 0),
                ToolTipText = "Pages you open in this window aren't saved to history. Cookies are deleted when you close it."
            };

            extMenuBtn = new ToolStripDropDownButton("")
            {
                Font = GlyphFont, ShowDropDownArrow = false, ToolTipText = "Extensions", AutoToolTip = false,
                AutoSize = false, Size = new Size(S(34), S(34)), Margin = new Padding(S(1), 0, S(1), 0),
                Visible = !isPrivate
            };
            PopupGuard.Watch(extMenuBtn.DropDown);
            extMenuBtn.DropDownOpening += (s, e) => BuildExtensionsMenu();
            BuildExtensionsMenu();

            mainMenuBtn = new ToolStripDropDownButton("")
            {
                Font = GlyphFont, ShowDropDownArrow = false, ToolTipText = "Customize and control Swiftlet", AutoToolTip = false,
                AutoSize = false, Size = new Size(S(34), S(34)), Margin = new Padding(S(1), 0, S(1), 0)
            };
            PopupGuard.Watch(mainMenuBtn.DropDown);
            BuildMainMenu();

            navBar.LeftStrip.Items.AddRange(new ToolStripItem[] { backBtn, fwdBtn, reloadBtn, homeBtn });
            downloadsBtn = new ToolStripButton("\uE896")
            {
                Font = GlyphFont, AutoToolTip = false, AutoSize = false, Size = new Size(S(34), S(34)),
                Margin = new Padding(S(1), 0, S(1), 0), Visible = false
            };
            downloadsBtn.MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                if (flyout != null && !flyout.IsDisposed) { flyout.Close(); return; } // second click closes it
                ShowDownloadsFlyout();
            };
            adBtn = new ToolStripDropDownButton("\uEA18")
            {
                Font = GlyphFont, ShowDropDownArrow = false, AutoToolTip = false, AutoSize = false,
                Size = new Size(S(34), S(34)), Margin = new Padding(S(1), 0, S(1), 0)
            };
            PopupGuard.Watch(adBtn.DropDown);
            adBtn.DropDownItems.Add(new ToolStripMenuItem("…"));
            adBtn.DropDownOpening += (s, e) => BuildAdMenu();
            chatBtn = new ToolStripButton("\uE74E")
            {
                Font = GlyphFont, AutoToolTip = false, AutoSize = false, Size = new Size(S(34), S(34)),
                Margin = new Padding(S(1), 0, S(1), 0), Visible = false, ToolTipText = "Save this whole chat (PDF, web page, Markdown or text)"
            };
            chatBtn.Click += (s, e) => SaveChat();
            translateBtn = new ToolStripButton("\uE8C1")
            {
                Font = GlyphFont, AutoToolTip = false, AutoSize = false, Size = new Size(S(34), S(34)),
                Margin = new Padding(S(1), 0, S(1), 0), Visible = false
            };
            translateBtn.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Right) ShowTranslateMenu();
                else if (e.Button == MouseButtons.Left) BeginInvoke((Action)(() => TranslatePage(Current, "toggle")));
            };
            toolbar.Items.AddRange(new ToolStripItem[] { privateLabel, storeBtn, updateBtn, chatBtn, translateBtn, downloadsBtn, adBtn, extMenuBtn, mainMenuBtn });
            UpdateAdButton();
            UpdateDownloadsButton();
        }

        ToolStripButton AccentButton(string text, int width, string tip)
        {
            return new ToolStripButton(text)
            {
                Visible = false, Tag = "accent", Font = new Font("Segoe UI Semibold", 9f),
                AutoSize = false, Size = new Size(width, S(32)), Margin = new Padding(0, 0, S(6), 0),
                ToolTipText = tip, AutoToolTip = false
            };
        }

        ToolStripButton Glyph(string glyph, string tip, EventHandler onClick)
        {
            var b = new ToolStripButton(glyph)
            {
                Font = GlyphFont, ToolTipText = tip, AutoToolTip = false,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                AutoSize = false, Size = new Size(S(34), S(34)), Margin = new Padding(S(1), 0, S(1), 0)
            };
            b.Click += onClick;
            return b;
        }

        // ================================================================== downloads

        ToolStripButton downloadsBtn;
        DownloadsFlyout flyout;
        static readonly long sessionStart = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;

        void ShowDownloadsFlyout()
        {
            if (IsDisposed || downloadsBtn == null) return;
            if (toast != null && !toast.IsDisposed) toast.Close();
            if (flyout != null && !flyout.IsDisposed) flyout.Close();
            flyout = new DownloadsFlyout();
            flyout.ShowAll += () => OpenSingleton(AppEnv.DownloadsUrl);
            flyout.Retry += d => RetryDownload(d);
            var f = flyout;
            f.FormClosed += (s, e) => { if (flyout == f) flyout = null; };
            var owner = downloadsBtn.Owner;
            ParkFocus();
            f.ShowUnder(this, owner.RectangleToScreen(downloadsBtn.Bounds));
            PopupGuard.WatchArea(() => f.Bounds, () => !f.IsDisposed && f.Visible, () => f.Close(),
                () => downloadsBtn.Owner.RectangleToScreen(downloadsBtn.Bounds));
            Sounds.Pop();
        }

        // ================================================================== site information (padlock)

        SiteInfoPanel siteInfo;
        DateTime siteInfoClosedAt;

        async void ShowSiteInfo()
        {
            if (siteInfo != null && !siteInfo.IsDisposed) { siteInfo.Close(); return; }
            if ((DateTime.Now - siteInfoClosedAt).TotalMilliseconds < 300) return; // the click that just closed it
            var tab = Current;
            string url = tab?.Url ?? "";
            var p = siteInfo = new SiteInfoPanel();
            p.FormClosed += (s, e) => { if (siteInfo == p) siteInfo = null; siteInfoClosedAt = DateTime.Now; };
            Uri.TryCreate(url, UriKind.Absolute, out Uri u);
            string host = u != null && (u.Scheme == "http" || u.Scheme == "https") ? u.Host : null;
            Task<List<TorControl.Hop>> circuit = null;
            Label loading = null;

            if (AppEnv.IsHome(url) || host == null)
            {
                p.AddText(AppEnv.IsNewTab(url) || url.Length == 0 ? "New Tab" : "Swiftlet page", bold: true);
                p.AddText("A page built into Swiftlet. Nothing here goes over the internet.", muted: true);
            }
            else
            {
                bool https = u.Scheme == "https";
                p.AddText(host, bold: true);
                p.AddText(https ? "Connection is secure" : "Connection is not secure", color: https ? Color.FromArgb(24, 128, 56) : Theme.CloseRed, top: 4);
                p.AddText(https ? "What you send to this site (like passwords) is encrypted on the way."
                                : "Don't enter passwords or card details on this site: they could be read on the way.", muted: true);
                if (AppSettings.Current.AdBlockEnabled && tab?.AdsBlocked > 0)
                    p.AddText(tab.AdsBlocked + " ads and trackers blocked on this page", muted: true, top: 6);
                if (!isTor && tab?.Core != null) await AddPermissionSection(p, tab, u);
                if (p.IsDisposed) return;
                if (isTor)
                {
                    p.AddText("Tor circuit for this site", bold: true, top: 14);
                    loading = p.AddText("Finding the circuit…", muted: true);
                    circuit = TorControl.CircuitForAsync(host);
                }
            }

            var addr = navBar.Address;
            var anchor = addr.RectangleToScreen(addr.IconRect);
            p.Location = new Point(anchor.Left, anchor.Bottom + S(8));
            p.Show(this);
            PopupGuard.WatchArea(() => p.Bounds, () => !p.IsDisposed && p.Visible, () => p.Close(),
                () => { var a = navBar.Address; return a.RectangleToScreen(a.IconRect); });

            if (circuit == null) return;
            List<TorControl.Hop> hops = null;
            try { hops = await circuit; } catch { }
            if (p.IsDisposed) return;
            p.Clear();
            p.AddText(host, bold: true);
            p.AddText("Tor circuit for this site", bold: true, top: 10);
            if (hops == null || hops.Count == 0)
                p.AddText("Tor hasn't carried this site yet, or that connection has closed. Reload the page and look again.", muted: true);
            else
            {
                p.AddHop("This browser", "Swiftlet", null, false);
                for (int i = 0; i < hops.Count; i++)
                {
                    string role = i == 0 ? "Entry (guard)" : i == hops.Count - 1 ? "Exit: sites see this address" : "Relay";
                    p.AddHop(role, hops[i].Country, hops[i].Ip, false);
                }
                p.AddHop("The site", host, null, true);
            }
            p.AddButton("New circuit", true, async () =>
            {
                p.Close();
                await TorService.NewIdentityAsync();
                if (!IsDisposed) Current?.Core?.Reload();
            });
            p.AddText("Gives all Tor tabs new circuits and a new address.", muted: true, top: 4);
        }

        // ================================================================== site permissions (padlock panel)

        /// <summary>Location, camera, microphone, notifications… with switches, then cookies and Site settings, like Chrome.</summary>
        async Task AddPermissionSection(SiteInfoPanel p, BrowserTab tab, Uri u)
        {
            var core = tab.Core;
            string origin = SitePermissions.OriginOf(u?.AbsoluteUri);
            if (core == null || origin == null) return;
            CoreWebView2Profile profile;
            Dictionary<string, CoreWebView2PermissionState> saved;
            try
            {
                profile = core.Profile;
                saved = await SitePermissions.ForAsync(profile, origin);
            }
            catch
            {
                if (p.IsDisposed) return;
                p.AddSeparator();
                p.AddText("Site permissions need a newer Microsoft Edge WebView2 Runtime. Windows Update installs it.", muted: true);
                return;
            }
            if (p.IsDisposed) return;
            p.AddSeparator();
            int w = p.RowWidth;
            var permBox = p.AddBox();
            var afterBox = p.AddBox();
            var rows = new List<PermissionRow>();
            Label reloadNote = null;
            PanelLink resetLink = null;

            void Changed()
            {
                if (p.IsDisposed) return;
                if (reloadNote == null)
                {
                    reloadNote = new Label
                    {
                        Text = "Reload the page to use the new settings.", AutoSize = true, ForeColor = Theme.TextMuted,
                        Margin = new Padding(0, S(6), 0, 0)
                    };
                    afterBox.Controls.Add(reloadNote);
                    var rb = new PillButton { Text = "Reload", Primary = true, AutoSize = false, Size = new Size(S(120), S(30)), Margin = new Padding(0, S(6), 0, S(2)) };
                    rb.Click += (s, e) => { p.Close(); try { tab.Core?.Reload(); } catch { } };
                    afterBox.Controls.Add(rb);
                }
                if (resetLink != null) resetLink.Visible = saved.Count > 0;
            }

            void AddRow(SitePermissions.Kind k)
            {
                var st = saved.TryGetValue(k.Name, out var s0) ? s0 : CoreWebView2PermissionState.Default;
                var row = new PermissionRow(k, st, w);
                row.StateChosen += async (r, ns) =>
                {
                    try
                    {
                        await SitePermissions.SetAsync(profile, origin, k.Name, ns);
                        if (ns == CoreWebView2PermissionState.Default) saved.Remove(k.Name); else saved[k.Name] = ns;
                        Changed();
                    }
                    catch (Exception ex)
                    {
                        r.State = saved.TryGetValue(k.Name, out var back) ? back : CoreWebView2PermissionState.Default;
                        p.AddText("Couldn't change that: " + ex.Message, muted: true);
                    }
                };
                permBox.Controls.Add(row);
                rows.Add(row);
            }

            var known = SitePermissions.Kinds.Where(k => SitePermissions.TryKind(k.Name, out _)).ToList();
            foreach (var k in known.Where(k => k.Always || saved.ContainsKey(k.Name))) AddRow(k);
            // pop-ups and new tabs the site opens by itself (Swiftlet's own setting, not the engine's)
            string popSite = AdBlock.SiteOf(u.AbsoluteUri) ?? "";
            if (popSite.Length > 0)
            {
                var pst = AppSettings.Current;
                var popKind = new SitePermissions.Kind { Name = "Popups", Label = "Pop-ups and new tabs", Glyph = "\uE8A7" };
                var popState = pst.PopupAllowSites.Contains(popSite) ? CoreWebView2PermissionState.Allow
                             : pst.PopupBlockSites.Contains(popSite) ? CoreWebView2PermissionState.Deny : CoreWebView2PermissionState.Default;
                var popRow = new PermissionRow(popKind, popState, w);
                popRow.StateChosen += (r, ns) =>
                {
                    pst.PopupAllowSites.Remove(popSite);
                    pst.PopupBlockSites.Remove(popSite);
                    if (ns == CoreWebView2PermissionState.Allow) pst.PopupAllowSites.Add(popSite);
                    else if (ns == CoreWebView2PermissionState.Deny) pst.PopupBlockSites.Add(popSite);
                    AppSettings.Save();
                };
                permBox.Controls.Add(popRow);
            }
            var rest = known.Where(k => !rows.Any(r => r.Kind == k)).ToList();
            if (rest.Count > 0)
            {
                var more = new PanelLink("\uE712", "More permissions", null, "\uE70D", w);
                more.Click += (s, e) =>
                {
                    permBox.Controls.Remove(more);
                    BeginInvoke((Action)more.Dispose);
                    foreach (var k in rest) AddRow(k);
                };
                permBox.Controls.Add(more);
            }
            resetLink = new PanelLink("\uE72C", "Reset permissions for this site", null, null, w) { Visible = saved.Count > 0 };
            resetLink.Click += async (s, e) =>
            {
                try
                {
                    foreach (var name in saved.Keys.ToList())
                        await SitePermissions.SetAsync(profile, origin, name, CoreWebView2PermissionState.Default);
                    saved.Clear();
                    foreach (var r in rows) r.State = CoreWebView2PermissionState.Default;
                    Changed();
                }
                catch { }
            };
            afterBox.Controls.Add(resetLink);

            // cookies and site data
            p.AddSeparator();
            string host = u.Host;
            var cookiesLink = new PanelLink("\uE8B7", "Cookies and site data", "Counting cookies…", "\uE74D", w);
            cookiesLink.Click += async (s, e) =>
            {
                p.Close();
                if (Msg.Choose(this, "Delete the cookies and saved data of " + host + "?\n\nYou'll probably be signed out of this site.",
                        "Cookies and site data", MessageBoxIcon.Question, "Delete", "Cancel") != 0) return;
                await ClearSiteDataAsync(core, origin);
                try { if (tab.Core == core) core.Reload(); } catch { }
            };
            p.Add(cookiesLink);
            var settingsLink = new PanelLink("\uE713", "Site settings", null, "\uE8A7", w);
            settingsLink.Click += (s, e) => { p.Close(); OpenSingleton(AppEnv.SettingsUrl + "#sites"); };
            p.Add(settingsLink);
            try
            {
                var cookies = await core.CookieManager.GetCookiesAsync(origin);
                if (!cookiesLink.IsDisposed)
                    cookiesLink.Sub = cookies.Count == 0 ? "No cookies" : cookies.Count + (cookies.Count == 1 ? " cookie" : " cookies") + " · click to delete";
            }
            catch { if (!cookiesLink.IsDisposed) cookiesLink.Sub = "Click to delete this site's data"; }
        }

        /// <summary>Deletes a site's cookies and stored data (local storage, caches, databases…).</summary>
        static async Task ClearSiteDataAsync(CoreWebView2 core, string origin)
        {
            try
            {
                var cm = core.CookieManager;
                foreach (var c in await cm.GetCookiesAsync(origin)) cm.DeleteCookie(c);
            }
            catch { }
            try
            {
                await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                    Json(new Dictionary<string, object> { { "origin", origin }, { "storageTypes", "all" } }));
            }
            catch { }
        }

        /// <summary>Settings › Site permissions: every site with a saved answer.</summary>
        static async Task PostSites(CoreWebView2 core)
        {
            try
            {
                var all = await SitePermissions.AllAsync(core.Profile);
                var items = all.GroupBy(x => x.Origin, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key).Select(g =>
                {
                    Uri.TryCreate(g.Key, UriKind.Absolute, out var gu);
                    return new
                    {
                        origin = g.Key,
                        host = gu?.Host ?? g.Key,
                        perms = g.Select(x => new { kind = x.Kind, label = SitePermissions.Find(x.Kind)?.Label ?? x.Kind, state = SitePermissions.StateName(x.State) }).ToList()
                    };
                }).ToList();
                Post(core, new { type = "sites", items });
            }
            catch
            {
                Post(core, new { type = "sites", error = "Site permissions need a newer Microsoft Edge WebView2 Runtime. Windows Update installs it." });
            }
        }

        // ================================================================== zoom

        ZoomBubble zoomBubble;
        static readonly double[] ZoomSteps = { 0.25, 0.33, 0.5, 0.67, 0.75, 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0, 5.0 };

        void UpdateZoomBadge()
        {
            var v = Current?.View;
            double z = v != null && Current.Ready ? v.ZoomFactor : 1.0;
            navBar.Address.ZoomText = Math.Abs(z - 1.0) < 0.005 ? null : (int)Math.Round(z * 100) + "%";
            zoomBubble?.SetPercent((int)Math.Round(z * 100));
        }

        void StepZoom(int dir)
        {
            var v = Current?.View;
            if (v == null || !Current.Ready) return;
            double z = v.ZoomFactor;
            double next = dir == 0 ? 1.0 : dir > 0 ? ZoomSteps.FirstOrDefault(x => x > z + 0.005) : ZoomSteps.LastOrDefault(x => x < z - 0.005);
            if (next > 0) v.ZoomFactor = next;
        }

        void ShowZoomBubble()
        {
            if (IsDisposed || !Visible || WindowState == FormWindowState.Minimized) return;
            if (zoomBubble == null || zoomBubble.IsDisposed)
            {
                var b = zoomBubble = new ZoomBubble();
                b.ZoomIn += () => StepZoom(1);
                b.ZoomOut += () => StepZoom(-1);
                b.Reset += () => StepZoom(0);
                b.FormClosed += (s, e) => { if (zoomBubble == b) zoomBubble = null; };
                var addr = navBar.Address;
                var anchor = addr.RectangleToScreen(addr.ZoomRect.IsEmpty ? new Rectangle(addr.Width - S(40), 0, S(40), addr.Height) : addr.ZoomRect);
                b.Location = new Point(Math.Max(Left, anchor.Right - b.Width), anchor.Bottom + S(8));
                b.Show(this);
                PopupGuard.WatchArea(() => b.Bounds, () => !b.IsDisposed && b.Visible, () => b.Close(),
                    () => { var a = navBar.Address; return a.RectangleToScreen(a.ZoomRect); });
            }
            UpdateZoomBadge();
            zoomBubble?.Poke();
        }

        static bool vtHooked;

        /// <summary>A scan found something (warn, offer to delete) or a file was too big to scan (say so).</summary>
        static void OnVirusTotalResult(DownloadItem d, bool flagged)
        {
            var w = AllWindows.FirstOrDefault(x => x == Form.ActiveForm) ?? AllWindows.FirstOrDefault();
            if (w == null || w.IsDisposed) return;
            w.BeginInvoke((Action)(() =>
            {
                if (!flagged) { w.ShowDownloadsFlyout(); return; } // the panel shows "Not scanned: over the limit"
                int pick = Msg.Choose(w, "VirusTotal says “" + d.Name + "” is dangerous.\n\n" + d.VtStatus + ".\n\nDelete the file?",
                    "Dangerous download", MessageBoxIcon.Warning, "Delete file", "View report", "Keep it");
                if (pick == 0)
                {
                    try { File.Delete(d.Path); } catch { }
                    d.VtStatus = "Deleted (VirusTotal flagged it)";
                    Downloads.SaveAndNotify();
                }
                else if (pick == 1 && !string.IsNullOrEmpty(d.VtLink)) w.AddTab(d.VtLink, true);
            }));
        }

        void RetryDownload(DownloadItem d)
        {
            if (string.IsNullOrEmpty(d?.Url)) return;
            if (!Downloads.CanRetry(d))
            {
                Msg.Show(this, "“" + d.Name + "” was made by the page itself, so it can't be downloaded again from here.\n\nGo back to the page and download it again.", "Try again");
                return;
            }
            Downloads.Remove(d);
            AddTab(d.Url, false); // becomes a download; the empty tab closes itself
        }

        void OnDownloadStarted(DownloadItem d)
        {
            if (IsDisposed) return;
            UpdateDownloadsButton();
            if (Form.ActiveForm == this && d.Private == isPrivate && AppSettings.Current.ShowDownloadsPanel) ShowDownloadToast(d);
        }

        /// <summary>A download finished while its pop-up was closed: show "Download complete" briefly, like Chrome.</summary>
        void OnDownloadFinished(DownloadItem d)
        {
            if (IsDisposed || d.Private != isPrivate || !AppSettings.Current.ShowDownloadsPanel) return;
            if (Form.ActiveForm != this) return;
            if (toast != null && !toast.IsDisposed && toast.Visible && toast.Item != d && toast.Item.Active) return; // still showing another download
            if (flyout != null && !flyout.IsDisposed) return;
            ShowDownloadToast(d);
        }

        DownloadToast toast;

        /// <summary>The small download pop-up under the downloads button (progress, then Open file / Show in folder).</summary>
        void ShowDownloadToast(DownloadItem d)
        {
            if (IsDisposed || downloadsBtn == null || d == null) return;
            if (flyout != null && !flyout.IsDisposed) return; // the full panel is open already
            if (toast == null || toast.IsDisposed)
            {
                toast = new DownloadToast();
                toast.ShowAll += () => OpenSingleton(AppEnv.DownloadsUrl);
                toast.Retry += x => RetryDownload(x);
                var t = toast;
                t.FormClosed += (s, e) => { if (toast == t) toast = null; };
            }
            if (!downloadsBtn.Visible) UpdateDownloadsButton();
            var owner = downloadsBtn.Owner;
            toast.Show(this, owner.RectangleToScreen(downloadsBtn.Bounds), d);
        }

        void OnDownloadsChanged()
        {
            if (IsDisposed) return;
            UpdateDownloadsButton();
            RefreshPages(AppEnv.DownloadsUrl, PostDownloads);
        }

        void UpdateDownloadsButton()
        {
            if (downloadsBtn == null) return;
            bool active = Downloads.Items.Any(d => d.Active);
            bool show = active || Downloads.Items.Any(d => d.Started >= sessionStart);
            if (downloadsBtn.Visible != show) downloadsBtn.Visible = show;
            var color = active ? Theme.Accent : Theme.Text;
            if (downloadsBtn.ForeColor != color) downloadsBtn.ForeColor = color;
        }

        void PostDownloads(CoreWebView2 core) =>
            Post(core, new { type = "dl.list", items = Downloads.ToPage(isPrivate), folder = Downloads.Folder });

        ToolStripMenuItem Item(string text, string keys, EventHandler onClick)
        {
            var i = new ToolStripMenuItem(text) { Padding = new Padding(S(4), S(4), S(4), S(4)) };
            if (keys != null) i.ShortcutKeyDisplayString = keys;
            if (onClick != null)
                i.Click += (s, e) =>
                {
                    // close the menu first, then act (so dialogs don't open with the menu still showing)
                    if (i.Owner is ToolStripDropDown dd) PopupGuard.CloseMenu(dd);
                    BeginInvoke((Action)(() => onClick(s, e)));
                };
            return i;
        }

        void BuildMainMenu()
        {
            var m = mainMenuBtn.DropDownItems;
            m.Add(Item("New tab", "Ctrl+T", (s, e) => NewTab()));
            m.Add(Item("New window", "Ctrl+N", (s, e) => OpenWindow(null, false)));
            m.Add(Item("New private window", "Ctrl+Shift+N", (s, e) => OpenWindow(null, true)));
            m.Add(Item("New Tor window", "Ctrl+Shift+U", (s, e) => OpenTorWindow()));
            if (isTor) m.Add(Item("New Tor identity (new IP)", null, (s, e) => NewTorIdentity()));
            m.Add(new ToolStripSeparator());

            var bm = Item("Bookmarks", null, null);
            bm.DropDownItems.Add(new ToolStripMenuItem("…")); // filled when opened
            bm.DropDownOpening += (s, e) => BuildBookmarksMenu(bm.DropDownItems);
            m.Add(bm);
            var hist = Item("History", null, null);
            hist.DropDownItems.Add(new ToolStripMenuItem("…")); // filled when opened
            hist.DropDownOpening += (s, e) => BuildHistoryMenu(hist.DropDownItems);
            m.Add(hist);
            m.Add(Item("Passwords", null, (s, e) => OpenSingleton(AppEnv.PasswordsUrl)));
            var dls = Item("Downloads", null, null);
            dls.DropDownItems.Add(new ToolStripMenuItem("…"));
            dls.DropDownOpening += (s, e) => BuildDownloadsMenu(dls.DropDownItems);
            m.Add(dls);
            if (!isPrivate) m.Add(Item("Extensions", null, (s, e) => BeginInvoke((Action)(() => extMenuBtn.ShowDropDown()))));
            m.Add(new ToolStripSeparator());

            // the same menu on every page (like Chrome): page tools are grouped, and greyed out where they don't apply
            m.Add(Item("Find on page…", "Ctrl+F", (s, e) => ShowFind()));
            var tr = Item("Translate", null, null);
            var trPage = Item("Translate page to English", null, (s, e) => TranslatePage(Current, "toggle"));
            var trArea = Item("Translate an area or picture…", null, (s, e) => StartAreaPick(Current));
            tr.DropDownItems.Add(trPage);
            tr.DropDownItems.Add(trArea);
            if (!isTor) m.Add(tr);
            var zoom = Item("Zoom", null, null);
            zoom.DropDownItems.Add(Item("Zoom in", "Ctrl++", (s, e) => StepZoom(1)));
            zoom.DropDownItems.Add(Item("Zoom out", "Ctrl+−", (s, e) => StepZoom(-1)));
            zoom.DropDownItems.Add(Item("Reset to 100%", "Ctrl+0", (s, e) => StepZoom(0)));
            m.Add(zoom);
            m.Add(Item("Print…", "Ctrl+P", (s, e) => Current?.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser)));
            var saveChat = Item("Save this whole chat…", null, (s, e) => SaveChat());
            m.Add(saveChat);
            m.Add(Item("Full screen", "F11", (s, e) => SetFullscreen(!fullscreen)));
            mainMenuBtn.DropDownOpening += (s, e) =>
            {
                bool web = CanTranslate(Current);
                tr.Enabled = web;
                trPage.Text = Current != null && Current.TrOn ? "Show original (undo translation)" : "Translate page to English";
                saveChat.Visible = ChatExport.SiteOf(Current?.Url) != null;
                double z = 1;
                try { z = Current?.View?.ZoomFactor ?? 1; } catch { }
                zoom.Text = "Zoom (" + Math.Round(z * 100) + "%)";
            };
            m.Add(new ToolStripSeparator());
            m.Add(Item("Clear browsing data…", null, async (s, e) => await ClearDataAsync("browsing")));
            var tools = Item("More tools", null, null);
            tools.DropDownItems.Add(Item("Task manager", "Shift+Esc", (s, e) => Current?.Core?.OpenTaskManagerWindow()));
            tools.DropDownItems.Add(Item("Developer tools", "F12", (s, e) => Current?.Core?.OpenDevToolsWindow()));
            m.Add(tools);
            m.Add(new ToolStripSeparator());
            m.Add(Item("Settings", null, (s, e) => OpenSingleton(AppEnv.SettingsUrl)));
            var help = Item("Help", null, null);
            help.DropDownItems.Add(Item("Check for updates", null, async (s, e) => await CheckForUpdatesAsync(false)));
            help.DropDownItems.Add(Item("About Swiftlet", null, (s, e) => OpenSingleton(AppEnv.SettingsUrl + "#about")));
            m.Add(help);
        }

        static string Short(string s, int max) => string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";

        /// <summary>⋯ → History: recently closed tabs and recently visited pages, then the full History page.</summary>
        void BuildHistoryMenu(ToolStripItemCollection items)
        {
            items.Clear();
            items.Add(Item("Show full history", "Ctrl+H", (s, e) => OpenSingleton(AppEnv.HistoryUrl)));
            var reopen = Item("Reopen closed tab", "Ctrl+Shift+T", (s, e) => ReopenClosedTab());
            reopen.Enabled = closedTabs.Count > 0 || closedWindows.Count > 0;
            items.Add(reopen);
            if (!isPrivate && CanRestoreLastSession) items.Add(Item("Restore previous session", null, (s, e) => RestoreLastSession()));
            if (closedTabs.Count > 0 || closedWindows.Count > 0)
            {
                items.Add(new ToolStripSeparator());
                items.Add(new ToolStripMenuItem("Recently closed") { Enabled = false });
                if (closedWindows.Count > 0)
                    items.Add(Item("Window (" + closedWindows.Peek().Count + " tab" + (closedWindows.Peek().Count == 1 ? "" : "s") + ")", null, (s, e) => ReopenClosedWindow()));
                foreach (var url in closedTabs.Take(5).ToList())
                {
                    string u = url;
                    var it = Item(Short(TitleFromUrl(u), 48), null, (s, e) => AddTab(u, true));
                    it.Image = Favicons.Get(u);
                    items.Add(it);
                }
            }
            if (!isPrivate)
            {
                var recent = new List<HistoryEntry>();
                var seen = new HashSet<string>();
                var all = History.All;
                for (int i = all.Count - 1; i >= 0 && recent.Count < 12; i--)
                    if (seen.Add(all[i].Url)) recent.Add(all[i]);
                if (recent.Count > 0)
                {
                    items.Add(new ToolStripSeparator());
                    items.Add(new ToolStripMenuItem("Recently visited") { Enabled = false });
                    foreach (var h in recent)
                    {
                        string u = h.Url;
                        var it = Item(Short(string.IsNullOrWhiteSpace(h.Title) ? u : h.Title, 48), null, (s, e) => Navigate(u));
                        it.Image = Favicons.Get(u);
                        it.MouseUp += (s, e) => { if (e.Button == MouseButtons.Middle) { PopupGuard.CloseMenu(mainMenuBtn.DropDown); AddTab(u, false); } };
                        items.Add(it);
                    }
                }
            }
        }

        /// <summary>⋯ → Downloads: the latest files (click to open), then the full Downloads page.</summary>
        void BuildDownloadsMenu(ToolStripItemCollection items)
        {
            items.Clear();
            items.Add(Item("Show all downloads", "Ctrl+J", (s, e) => OpenSingleton(AppEnv.DownloadsUrl)));
            items.Add(Item("Open downloads folder", null, (s, e) => { try { Directory.CreateDirectory(Downloads.Folder); OpenFolder(Downloads.Folder); } catch { } }));
            var recent = Downloads.Items.Where(x => isPrivate || !x.Private).Take(10).ToList();
            items.Add(new ToolStripSeparator());
            if (recent.Count == 0) { items.Add(new ToolStripMenuItem("No downloads yet") { Enabled = false }); return; }
            items.Add(new ToolStripMenuItem("Recent downloads") { Enabled = false });
            foreach (var d in recent)
            {
                var dl = d;
                string state = dl.State == "progress" ? (dl.Total > 0 ? (dl.Received * 100 / dl.Total) + "%" : "Downloading")
                    : dl.State == "paused" ? "Paused" : dl.State == "failed" ? "Failed" : dl.State == "cancelled" ? "Cancelled"
                    : dl.FileExists ? Downloads.Size(dl.Total) : "Deleted";
                var it = Item(Short(dl.Name, 40), state, (s, e) =>
                {
                    if (dl.FileExists) Downloads.Open(dl);
                    else OpenSingleton(AppEnv.DownloadsUrl);
                });
                it.Enabled = true;
                if (!dl.FileExists && dl.State == "done") it.ForeColor = Theme.TextFaint;
                items.Add(it);
            }
        }

        void BuildBookmarksMenu(ToolStripItemCollection items)
        {
            items.Clear();
            items.Add(Item("Bookmark this tab…", "Ctrl+D", (s, e) => ToggleBookmark()));
            var bar = Item("Show bookmarks bar", "Ctrl+Shift+B", (s, e) => ToggleBookmarkBar());
            bar.Checked = AppSettings.Current.ShowBookmarksBar;
            items.Add(bar);
            items.Add(Item("All bookmarks", null, (s, e) => BeginInvoke((Action)(() =>
                ShowFolderPopup(Bookmarks.Root, toolbar.RectangleToScreen(mainMenuBtn.Bounds))))));
            items.Add(Item("Bookmark manager", "Ctrl+Shift+O", (s, e) => OpenSingleton(AppEnv.BookmarksUrl)));
            items.Add(new ToolStripSeparator());
            items.Add(Item("Import bookmarks…", null, (s, e) => OpenSingleton(AppEnv.BookmarksUrl + "#import")));
            items.Add(Item("Export bookmarks…", null, (s, e) => ExportHtmlFile(null)));
        }

        // ================================================================== bookmarks bar

        const string DragFormat = BookmarkPopup.DragFormat;
        ToolStripButton allBookmarksBtn;
        ToolStripItem barDragItem, dropIntoItem;
        Point barDragStart;
        bool barJustDragged;
        int dropMarkX = -1;
        Bookmark dropInto, dropBefore;
        BookmarkPopup folderPopup;
        string popupClosedKey;
        DateTime popupClosedAt;

        void BuildBookmarkBar()
        {
            bookmarkBar.Dock = DockStyle.Top;
            bookmarkBar.GripStyle = ToolStripGripStyle.Hidden;
            bookmarkBar.Renderer = new FlatRenderer();
            bookmarkBar.Padding = new Padding(S(8), S(2), S(8), S(4));
            bookmarkBar.ImageScalingSize = new Size(S(16), S(16));
            bookmarkBar.CanOverflow = false; // items that don't fit are reached through "All bookmarks"
            bookmarkBar.ShowItemToolTips = false;
            bookmarkBar.Font = new Font("Segoe UI", 9f);
            bookmarkBar.AllowDrop = true;
            bookmarkBar.SizeChanged += (s, e) => FitBookmarkBar();

            bookmarkBar.MouseDown += (s, e) =>
            {
                barJustDragged = false;
                barDragItem = e.Button == MouseButtons.Left ? bookmarkBar.GetItemAt(e.Location) : null;
                if (!(barDragItem?.Tag is Bookmark)) barDragItem = null;
                barDragStart = e.Location;
            };
            bookmarkBar.MouseMove += (s, e) =>
            {
                if (barDragItem == null || e.Button != MouseButtons.Left) return;
                var ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - barDragStart.X) < ds.Width && Math.Abs(e.Y - barDragStart.Y) < ds.Height) return;
                var node = (Bookmark)barDragItem.Tag;
                barDragItem = null;
                barJustDragged = true;
                var data = new DataObject();
                data.SetData(DragFormat, node.Id);
                if (!node.IsFolder) data.SetText(node.Url);
                bookmarkBar.DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link);
                ClearDropMark();
            };
            bookmarkBar.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Right || bookmarkBar.GetItemAt(e.Location) != null) return;
                var cms = new ContextMenuStrip();
                PopupGuard.Watch(cms);
                cms.Items.Add(Item("Add folder…", null, (o, a) =>
                {
                    string name = InputBox.Show(this, "New folder", "Folder name:", "Create");
                    if (!string.IsNullOrWhiteSpace(name)) Bookmarks.CreateFolder(Bookmarks.Root, name);
                }));
                cms.Items.Add(Item("Bookmark manager", "Ctrl+Shift+O", (o, a) => OpenSingleton(AppEnv.BookmarksUrl)));
                var bar = Item("Show bookmarks bar", "Ctrl+Shift+B", (o, a) => ToggleBookmarkBar());
                bar.Checked = true;
                cms.Items.Add(bar);
                cms.Closed += (o, a) => BeginInvoke((Action)cms.Dispose);
                cms.Show(bookmarkBar, e.Location);
            };

            DragEventHandler over = (s, e) =>
            {
                var ids = DraggedIds(e.Data);
                string url = ids == null ? DroppedUrl(e.Data) : null;
                if (ids == null && url == null) { e.Effect = DragDropEffects.None; ClearDropMark(); return; }
                ComputeDrop(bookmarkBar.PointToClient(new Point(e.X, e.Y)), ids);
                e.Effect = ids != null ? (e.AllowedEffect.HasFlag(DragDropEffects.Move) ? DragDropEffects.Move : DragDropEffects.Copy) : DragDropEffects.Copy;
                bookmarkBar.Invalidate();
            };
            bookmarkBar.DragEnter += over;
            bookmarkBar.DragOver += over;
            bookmarkBar.DragLeave += (s, e) => ClearDropMark();
            bookmarkBar.DragDrop += (s, e) =>
            {
                var ids = DraggedIds(e.Data);
                string url = ids == null ? DroppedUrl(e.Data) : null;
                var into = dropInto;
                var before = dropBefore;
                ClearDropMark();
                if (ids != null)
                {
                    if (into != null) Bookmarks.Move(ids, into.Id);
                    else Bookmarks.Move(ids, Bookmarks.Root.Id, before?.Id);
                }
                else if (url != null)
                {
                    // a link dragged in from a web page becomes a bookmark right where it was dropped
                    var added = Bookmarks.Add(url, url, null, into ?? Bookmarks.Root);
                    if (into == null) Bookmarks.Move(new[] { added.Id }, Bookmarks.Root.Id, before?.Id);
                }
            };

            bookmarkBar.Paint += (s, e) =>
            {
                var g = e.Graphics;
                using (var p = new Pen(Theme.Border))
                    g.DrawLine(p, 0, bookmarkBar.Height - 1, bookmarkBar.Width, bookmarkBar.Height - 1);
                if (dropIntoItem != null)
                {
                    var r = dropIntoItem.Bounds;
                    using (var p = new Pen(Theme.Accent, Math.Max(2f, S(2))))
                    using (var path = Theme.Round(new RectangleF(r.Left + 1, r.Top + 1, r.Width - 2, r.Height - 2), (r.Height - 2) / 2f))
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.DrawPath(p, path);
                    }
                }
                else if (dropMarkX >= 0)
                    using (var b = new SolidBrush(Theme.Accent))
                        g.FillRectangle(b, dropMarkX - S(1), S(5), Math.Max(2, S(2)), bookmarkBar.Height - S(10));
            };
            FillBookmarkBar();
        }

        const string PageDragMarker = "swiftlet-bookmarks:";

        /// <summary>Bookmark/folder ids being dragged: from the bar or a folder popup (native), or from the Bookmark manager page.</summary>
        static List<string> DraggedIds(IDataObject data)
        {
            try
            {
                if (data.GetDataPresent(DragFormat) && data.GetData(DragFormat) is string id) return new List<string> { id };
                string t = (data.GetData(DataFormats.UnicodeText) as string ?? "").Trim();
                if (!t.StartsWith(PageDragMarker)) return null;
                var ids = t.Substring(PageDragMarker.Length).Split(',').Select(x => x.Trim()).Where(x => Bookmarks.ById(x) != null).ToList();
                return ids.Count > 0 ? ids : null;
            }
            catch { return null; }
        }

        static string DroppedUrl(IDataObject data)
        {
            try
            {
                string t = (data.GetData(DataFormats.UnicodeText) as string ?? data.GetData(DataFormats.Text) as string ?? "").Trim();
                t = t.Split('\n')[0].Trim();
                return Uri.TryCreate(t, UriKind.Absolute, out Uri u) && (u.Scheme == "http" || u.Scheme == "https") ? t : null;
            }
            catch { return null; }
        }

        /// <summary>Where would a drop at this point go: into a folder, or before an item (null = at the end).</summary>
        void ComputeDrop(Point p, List<string> draggingIds)
        {
            draggingIds = draggingIds ?? new List<string>();
            dropInto = null; dropBefore = null; dropIntoItem = null; dropMarkX = -1;
            var shown = bookmarkBar.Items.Cast<ToolStripItem>()
                .Where(i => i.Tag is Bookmark && i.Visible && i.Placement == ToolStripItemPlacement.Main).ToList();
            var all = Bookmarks.Root.Children;
            foreach (var it in shown)
            {
                var r = it.Bounds;
                var node = (Bookmark)it.Tag;
                if (p.X > r.Right) continue;
                bool middle = p.X > r.Left + r.Width / 4 && p.X < r.Right - r.Width / 4;
                if (node.IsFolder && !draggingIds.Contains(node.Id) && middle && p.X >= r.Left)
                {
                    dropInto = node; dropIntoItem = it;
                    return;
                }
                if (p.X < r.Left + r.Width / 2)
                {
                    dropBefore = node; dropMarkX = r.Left - S(1);
                }
                else
                {
                    int i = all.IndexOf(node);
                    dropBefore = i >= 0 && i + 1 < all.Count ? all[i + 1] : null;
                    dropMarkX = r.Right + S(1);
                }
                return;
            }
            dropMarkX = shown.Count > 0 ? shown[shown.Count - 1].Bounds.Right + S(1) : S(12);
            var lastShown = shown.Count > 0 ? (Bookmark)shown[shown.Count - 1].Tag : null;
            int li = lastShown == null ? -1 : all.IndexOf(lastShown);
            dropBefore = li >= 0 && li + 1 < all.Count ? all[li + 1] : null;
        }

        void ClearDropMark()
        {
            if (dropMarkX < 0 && dropIntoItem == null && dropInto == null) return;
            dropMarkX = -1; dropIntoItem = null; dropInto = null; dropBefore = null;
            bookmarkBar.Invalidate();
        }

        void FillBookmarkBar()
        {
            if (folderPopup != null && !folderPopup.IsDisposed) folderPopup.CloseAll();
            bookmarkBar.SuspendLayout();
            foreach (ToolStripItem old in bookmarkBar.Items.Cast<ToolStripItem>().ToList()) { old.Image?.Dispose(); old.Dispose(); }
            bookmarkBar.Items.Clear();
            var root = Bookmarks.Root;
            if (root.Children.Count == 0)
            {
                bookmarkBar.Items.Add(new ToolStripLabel("For quick access, bookmark pages with the star in the address bar (Ctrl+D), drag links here, or import them in Settings.")
                {
                    Enabled = false, Margin = new Padding(S(6), S(4), 0, S(4))
                });
            }
            foreach (var n in root.Children) bookmarkBar.Items.Add(MakeBarItem(n));

            allBookmarksBtn = new ToolStripButton("All bookmarks")
            {
                Alignment = ToolStripItemAlignment.Right,
                Image = Theme.FolderIcon(S(16)),
                ImageScaling = ToolStripItemImageScaling.SizeToFit,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                AutoToolTip = false,
                Padding = new Padding(S(6), S(3), S(6), S(3)),
                Margin = new Padding(S(4), S(1), 0, S(1)),
                Visible = root.Children.Count > 0 && AppSettings.Current.ShowAllBookmarksButton
            };
            allBookmarksBtn.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ShowFolderPopup(Bookmarks.Root, bookmarkBar.RectangleToScreen(allBookmarksBtn.Bounds));
                else if (e.Button == MouseButtons.Right) ShowNodeMenu(Bookmarks.Root, Cursor.Position);
            };
            bookmarkBar.Items.Add(allBookmarksBtn);

            // "»" lists the bookmarks that don't fit on the bar, like Chrome
            overflowBtn = new ToolStripButton("»")
            {
                Alignment = ToolStripItemAlignment.Right,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Font = new Font("Segoe UI", 11f),
                AutoToolTip = false,
                Padding = new Padding(S(6), 0, S(6), 0),
                Margin = new Padding(S(2), S(1), S(2), S(1)),
                Available = false
            };
            overflowBtn.MouseUp += (s, e) =>
            {
                if (e.Button != MouseButtons.Left || overflowNodes.Count == 0) return;
                var more = new Bookmark { Id = null, Title = "More bookmarks", Children = overflowNodes.ToList() };
                ShowFolderPopup(more, bookmarkBar.RectangleToScreen(overflowBtn.Bounds), "overflow");
            };
            bookmarkBar.Items.Add(overflowBtn);
            bookmarkBar.ResumeLayout();
            FitBookmarkBar();
        }

        ToolStripButton overflowBtn;
        List<Bookmark> overflowNodes = new List<Bookmark>();
        bool fitting;

        /// <summary>Shows as many bookmarks as fit; the rest go behind the "»" button.</summary>
        void FitBookmarkBar()
        {
            if (fitting || overflowBtn == null || overflowBtn.IsDisposed) return;
            fitting = true;
            try
            {
                Func<ToolStripItem, int> width = i => i.GetPreferredSize(Size.Empty).Width + i.Margin.Horizontal;
                var links = bookmarkBar.Items.Cast<ToolStripItem>().Where(i => i.Tag is Bookmark).ToList();
                int avail = bookmarkBar.DisplayRectangle.Width - S(4);
                int allW = allBookmarksBtn != null && allBookmarksBtn.Available ? width(allBookmarksBtn) : 0;
                int total = links.Sum(width);
                overflowNodes = new List<Bookmark>();
                bookmarkBar.SuspendLayout();
                if (total + allW <= avail)
                {
                    foreach (var i in links) i.Available = true;
                    overflowBtn.Available = false;
                }
                else
                {
                    int budget = avail - allW - width(overflowBtn), used = 0;
                    bool full = false;
                    foreach (var i in links)
                    {
                        int w = width(i);
                        if (!full && used + w <= budget) { i.Available = true; used += w; }
                        else { full = true; i.Available = false; overflowNodes.Add((Bookmark)i.Tag); }
                    }
                    overflowBtn.Available = overflowNodes.Count > 0;
                }
                bookmarkBar.ResumeLayout();
            }
            finally { fitting = false; }
        }

        ToolStripButton MakeBarItem(Bookmark n)
        {
            var item = new ToolStripButton(Truncate(n.Title ?? n.Url, 24))
            {
                Tag = n,
                Image = n.IsFolder ? Theme.FolderIcon(S(16)) : (n.LoadIcon() ?? Theme.GlobeIcon(S(16))),
                ImageScaling = ToolStripItemImageScaling.SizeToFit,
                DisplayStyle = ToolStripItemDisplayStyle.ImageAndText,
                TextImageRelation = TextImageRelation.ImageBeforeText,
                AutoToolTip = false,
                ToolTipText = n.IsFolder ? null : (n.Title + "\n" + n.Url),
                Padding = new Padding(S(6), S(3), S(6), S(3)),
                Margin = new Padding(0, S(1), S(2), S(1))
            };
            item.MouseUp += (s, e) =>
            {
                if (barJustDragged) { barJustDragged = false; return; }
                if (e.Button == MouseButtons.Left)
                {
                    if (n.IsFolder) ShowFolderPopup(n, bookmarkBar.RectangleToScreen(item.Bounds));
                    else OpenBookmark(n, ModifierKeys.HasFlag(Keys.Control));
                }
                else if (e.Button == MouseButtons.Middle)
                {
                    if (n.IsFolder) OpenAll(n, false); else AddTab(n.Url, false, tabStrip.Tabs.IndexOf(Current) + 1);
                }
                else if (e.Button == MouseButtons.Right)
                    ShowNodeMenu(n, bookmarkBar.PointToScreen(new Point(item.Bounds.Left, item.Bounds.Bottom)));
            };
            return item;
        }

        void ShowFolderPopup(Bookmark folder, Rectangle anchor, string key = null)
        {
            key = key ?? folder.Id ?? "root";
            if (folderPopup != null && !folderPopup.IsDisposed) folderPopup.CloseAll();
            // clicking the same button again just closes it (the press already closed the popup)
            if (popupClosedKey == key && (DateTime.Now - popupClosedAt).TotalMilliseconds < 1500) { popupClosedKey = null; return; }
            popupClosedKey = null;
            var p = new BookmarkPopup(folder);
            p.OpenLink += (b, tab) => OpenBookmark(b, tab);
            p.ContextRequested += (b, pt) => ShowNodeMenu(b, pt, p);
            p.FormClosed += (s, e) =>
            {
                if (folderPopup == p) folderPopup = null;
                if (PopupGuard.MouseIsDown && anchor.Contains(Cursor.Position))
                {
                    popupClosedKey = key;
                    popupClosedAt = DateTime.Now;
                }
            };
            folderPopup = p;
            ParkFocus();
            p.FormClosed += (s, e) => BeginInvoke((Action)RestoreFocusAfterPopup);
            p.ShowAt(this, anchor, false);
            PopupGuard.Watch(p);
            Sounds.Pop();
        }

        void OpenAll(Bookmark folder, bool privateWindow) => OpenAll(folder, privateWindow ? "private" : "tabs");

        /// <summary>Opens a folder's bookmarks (up to 30): as tabs here, in a new window, or in a private window.</summary>
        void OpenAll(Bookmark folder, string where)
        {
            var links = Bookmarks.Links(folder).Take(30).Select(b => b.Url).Where(u => !string.IsNullOrEmpty(u)).ToList();
            if (links.Count == 0) return;
            if (where == "tabs") { foreach (var u in links) AddTab(u, false); return; }
            var lines = links.Select((u, i) => (i == 0 ? "*" : "") + u).ToList(); // the first one is shown, the rest load when opened
            SwiftletContext.Show(new BrowserForm(null, where == "private", false) { initialTabs = lines });
        }

        /// <summary>Right-click menu for a bookmark or folder (bar, folder popup).</summary>
        void ShowNodeMenu(Bookmark n, Point screen, BookmarkPopup popup = null)
        {
            var cms = new ContextMenuStrip();
            PopupGuard.Watch(cms);
            Action done = () => popup?.CloseAll();
            if (n.IsFolder)
            {
                int count = Bookmarks.Links(n).Count();
                cms.Items.Add(Item("Open all (" + Math.Min(count, 30) + ")", null, (s, e) => { done(); OpenAll(n, "tabs"); }));
                cms.Items.Add(Item("Open all in new window", null, (s, e) => { done(); OpenAll(n, "window"); }));
                cms.Items.Add(Item("Open all in private window", null, (s, e) => { done(); OpenAll(n, "private"); }));
                cms.Items.Add(new ToolStripSeparator());
                cms.Items.Add(Item("New folder inside…", null, (s, e) =>
                {
                    done();
                    string name = InputBox.Show(this, "New folder", "Folder name:", "Create");
                    if (!string.IsNullOrWhiteSpace(name)) Bookmarks.CreateFolder(n, name);
                }));
                if (n != Bookmarks.Root)
                {
                    cms.Items.Add(Item("Rename…", null, (s, e) =>
                    {
                        done();
                        string name = InputBox.Show(this, "Rename folder", "Folder name:", "Rename", n.Title);
                        if (!string.IsNullOrWhiteSpace(name)) Bookmarks.Update(n.Id, name, null);
                    }));
                    cms.Items.Add(Item("Delete folder…", null, (s, e) =>
                    {
                        done();
                        if (Msg.Show(this, "Delete the folder \"" + n.Title + "\"" + (count > 0 ? " and the " + count + " bookmarks inside it" : "") + "?",
                                AppEnv.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                            Bookmarks.Delete(new[] { n.Id });
                    }));
                }
            }
            else
            {
                cms.Items.Add(Item("Open", null, (s, e) => { done(); OpenBookmark(n, false); }));
                cms.Items.Add(Item("Open in new tab", null, (s, e) => { done(); AddTab(n.Url, true, tabStrip.Tabs.IndexOf(Current) + 1); }));
                cms.Items.Add(Item("Open in new window", null, (s, e) => { done(); SwiftletContext.Show(new BrowserForm(n.Url, false, false)); }));
                cms.Items.Add(Item("Open in private window", null, (s, e) => { done(); OpenWindow(n.Url, true); }));
                cms.Items.Add(Item("Copy link", null, (s, e) => { done(); try { Clipboard.SetText(n.Url); } catch { } }));
                cms.Items.Add(new ToolStripSeparator());
                cms.Items.Add(Item("Edit…", null, (s, e) => { done(); BookmarkDialog.Show(this, n, false); }));
                cms.Items.Add(Item("Delete", null, (s, e) => { done(); Bookmarks.Remove(n); }));
            }
            cms.Items.Add(new ToolStripSeparator());
            if (n == Bookmarks.Root && popup == null)
                cms.Items.Add(Item("Hide “All bookmarks” button", null, (s, e) =>
                {
                    AppSettings.Current.ShowAllBookmarksButton = false;
                    AppSettings.Save();
                }));
            cms.Items.Add(Item("Bookmark manager", "Ctrl+Shift+O", (s, e) => { done(); OpenSingleton(AppEnv.BookmarksUrl); }));
            cms.Closed += (s, e) => BeginInvoke((Action)cms.Dispose);
            cms.Show(screen);
        }

        void ImportHtmlFile(CoreWebView2 page)
        {
            using (var dlg = new OpenFileDialog { Filter = "Bookmarks file (*.html;*.htm)|*.html;*.htm", Title = "Import bookmarks" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string msg;
                try { msg = "Imported " + Importer.ImportHtml(dlg.FileName) + " new bookmarks from " + Path.GetFileName(dlg.FileName) + "."; }
                catch (Exception ex) { msg = "Couldn't import that file: " + ex.Message; }
                if (page != null) Post(page, new { type = "import.done", status = msg });
                else Msg.Show(this, msg, AppEnv.AppName);
            }
        }

        void ExportHtmlFile(CoreWebView2 page)
        {
            using (var dlg = new SaveFileDialog { Filter = "Bookmarks file (*.html)|*.html", FileName = "swiftlet_bookmarks.html", Title = "Export bookmarks" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string msg;
                try { Importer.ExportHtml(dlg.FileName); msg = "Exported " + Bookmarks.Count + " bookmarks to " + Path.GetFileName(dlg.FileName) + "."; }
                catch (Exception ex) { msg = "Couldn't export: " + ex.Message; }
                if (page != null) Post(page, new { type = "import.done", status = msg });
                else Msg.Show(this, msg, AppEnv.AppName);
            }
        }

        void OpenBookmark(Bookmark b, bool newTab)
        {
            if (b == null || b.IsFolder) return;
            if (newTab) AddTab(b.Url, true, tabStrip.Tabs.IndexOf(Current) + 1);
            else Navigate(b.Url);
        }

        static bool Bookmarkable(string url) =>
            !string.IsNullOrEmpty(url) && !AppEnv.IsHome(url) &&
            (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
             url.StartsWith("file:", StringComparison.OrdinalIgnoreCase));

        /// <summary>Right-click on a tab (or on the empty part of the tab strip), like Chrome.</summary>
        void ShowTabMenu(BrowserTab t, Point screen)
        {
            var cms = new ContextMenuStrip();
            PopupGuard.Watch(cms);
            if (t == null)
            {
                cms.Items.Add(Item("New tab", "Ctrl+T", (s, e) => NewTab()));
                cms.Items.Add(Item("Reopen closed tab", "Ctrl+Shift+T", (s, e) => ReopenClosedTab()));
                if (!isPrivate) cms.Items.Add(Item("Bookmark all tabs…", null, (s, e) => BookmarkAllTabs()));
            }
            else
            {
                int i = tabStrip.Tabs.IndexOf(t);
                cms.Items.Add(Item("New tab to the right", null, (s, e) => AddTab(AppEnv.NewTabUrl, true, tabStrip.Tabs.IndexOf(t) + 1)));
                cms.Items.Add(new ToolStripSeparator());
                cms.Items.Add(Item("Reload", "Ctrl+R", (s, e) => { if (t.Core != null) t.Core.Reload(); else SelectTab(t); }));
                cms.Items.Add(Item("Duplicate", null, (s, e) => { if (!string.IsNullOrEmpty(t.Url)) AddTab(t.Url, true, tabStrip.Tabs.IndexOf(t) + 1); }));
                cms.Items.Add(Item(t.Muted ? "Unmute tab" : "Mute tab", null, (s, e) => { try { if (t.Core != null) t.Core.IsMuted = !t.Core.IsMuted; } catch { } }));
                if (!isPrivate && Bookmarkable(t.Url))
                    cms.Items.Add(Item(Bookmarks.Find(t.Url) != null ? "Edit bookmark…" : "Bookmark tab…", null, (s, e) => { SelectTab(t); ToggleBookmark(); }));
                cms.Items.Add(new ToolStripSeparator());
                if (tabStrip.Tabs.Count > 1)
                    cms.Items.Add(Item("Move tab to new window", null, (s, e) =>
                    {
                        string url = t.Url;
                        if (string.IsNullOrEmpty(url)) return;
                        SwiftletContext.Show(new BrowserForm(url, isPrivate, false, isTor));
                        CloseTab(t);
                    }));
                cms.Items.Add(new ToolStripSeparator());
                cms.Items.Add(Item("Close tab", "Ctrl+W", (s, e) => CloseTab(t)));
                if (tabStrip.Tabs.Count > 1)
                {
                    cms.Items.Add(Item("Close other tabs", null, (s, e) => { foreach (var x in tabStrip.Tabs.Where(x => x != t).ToList()) CloseTab(x); }));
                    if (i < tabStrip.Tabs.Count - 1)
                        cms.Items.Add(Item("Close tabs to the right", null, (s, e) =>
                        {
                            int at = tabStrip.Tabs.IndexOf(t);
                            foreach (var x in tabStrip.Tabs.Skip(at + 1).ToList()) CloseTab(x);
                        }));
                }
                cms.Items.Add(new ToolStripSeparator());
                cms.Items.Add(Item("Reopen closed tab", "Ctrl+Shift+T", (s, e) => ReopenClosedTab()));
            }
            cms.Closed += (s, e) => BeginInvoke((Action)cms.Dispose);
            cms.Show(screen);
        }

        /// <summary>Puts every open tab in a new bookmarks folder (named with today's date unless you change it).</summary>
        void BookmarkAllTabs()
        {
            var tabs = tabStrip.Tabs.Where(x => Bookmarkable(x.Url)).ToList();
            if (tabs.Count == 0) return;
            string name = InputBox.Show(this, "Bookmark all tabs", "Folder name:", "Save", "Tabs " + DateTime.Now.ToString("d MMM yyyy"));
            if (string.IsNullOrWhiteSpace(name)) return;
            var folder = Bookmarks.CreateFolder(Bookmarks.Root, name.Trim());
            foreach (var x in tabs) Bookmarks.Add(x.Title, x.Url, x.Favicon, folder);
        }

        int crashReloads;
        DateTime lastCrash;

        static bool engineGoneAsked;   // the engine stopping reaches every tab of every window: ask once

        /// <summary>A page (or the whole engine) stopped: reload it, like Chrome's "Aw, Snap!" page offers.</summary>
        void OnEngineFailed(BrowserTab tab, CoreWebView2ProcessFailedEventArgs e)
        {
            // read now: the event's details aren't valid later
            var kind = e.ProcessFailedKind;
            string detail = kind + " (reason " + e.Reason + ", exit code " + e.ExitCode + (string.IsNullOrEmpty(e.ProcessDescription) ? "" : ", " + e.ProcessDescription) + ")";
            Diag.Note("engine: " + detail);
            if (kind != CoreWebView2ProcessFailedKind.RenderProcessUnresponsive) Diag.Write("The page engine reported a failure: " + detail);
            BeginInvoke((Action)(() =>
            {
                if (IsDisposed || tab.Closed) return;
                if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
                {
                    if (engineGoneAsked) return;
                    engineGoneAsked = true;
                    if (Msg.Show(this, "The page engine stopped unexpectedly. Restart Swiftlet now? Your tabs will come back.",
                            AppEnv.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        Updater.Restart();
                    return;
                }
                if (kind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                {
                    // the engine repeats this every few seconds while the page is stuck: one question per tab at a time
                    if (tab.AskingUnresponsive) return;
                    tab.AskingUnresponsive = true;
                    try
                    {
                        int pick = Msg.Choose(this, "“" + (tab.Title ?? "This page") + "” isn't responding.", AppEnv.AppName, MessageBoxIcon.Warning, "Reload", "Wait");
                        if (pick == 0 && !tab.Closed) try { tab.Core?.Reload(); } catch { }
                    }
                    finally { tab.AskingUnresponsive = false; }
                    return;
                }
                if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited || kind == CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
                {
                    // reload once by itself; if it keeps crashing, ask (once for the tab, even if several tabs shared the page process)
                    if ((DateTime.Now - lastCrash).TotalSeconds > 30) crashReloads = 0;
                    lastCrash = DateTime.Now;
                    if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited && crashReloads++ < 1) { try { tab.Core?.Reload(); } catch { } return; }
                    if (kind == CoreWebView2ProcessFailedKind.RenderProcessExited && tab == Current && !tab.AskingUnresponsive)
                    {
                        tab.AskingUnresponsive = true;
                        try
                        {
                            if (Msg.Choose(this, "“" + (tab.Title ?? "This page") + "” keeps crashing.", AppEnv.AppName, MessageBoxIcon.Warning, "Reload", "Leave it") == 0)
                                try { tab.Core?.Reload(); } catch { }
                        }
                        finally { tab.AskingUnresponsive = false; }
                    }
                }
            }));
        }

        void ToggleBookmark()
        {
            var t = Current;
            string url = t?.Url;
            if (!Bookmarkable(url)) return;
            var b = Bookmarks.Find(url);
            bool added = b == null;
            if (added) b = Bookmarks.Add(t.Title, url, t.Favicon);
            BookmarkDialog.Show(this, b, added);
            UpdateChrome();
        }

        void ToggleBookmarkBar()
        {
            AppSettings.Current.ShowBookmarksBar = !AppSettings.Current.ShowBookmarksBar;
            AppSettings.Save();
        }

        void OnBookmarksChanged()
        {
            if (IsDisposed) return;
            FillBookmarkBar();
            UpdateChrome();
            RefreshPages(AppEnv.BookmarksUrl, PostBookmarks);
            if (!isPrivate && AllWindows.FirstOrDefault(w => !w.isPrivate) == this)
                _ = Favicons.FetchMissingAsync(Bookmarks.Links().Select(b => b.Url).ToList());
        }

        static string Truncate(string s, int max) =>
            string.IsNullOrEmpty(s) ? "" : s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";

        // ================================================================== windows

        void OpenWindow(string url, bool privateWindow)
        {
            if (isTor && privateWindow) { OpenTorWindow(url); return; } // stay on Tor
            SwiftletContext.Show(new BrowserForm(url, privateWindow, restoreSession: false));
        }

        /// <summary>The "⌄" button when tabs scroll: every tab in this window, click to switch.</summary>
        void ShowAllTabsMenu()
        {
            var cms = new ContextMenuStrip();
            PopupGuard.Watch(cms);
            foreach (var t in tabStrip.Tabs)
            {
                var tab = t;
                var it = Item(Short(string.IsNullOrWhiteSpace(t.Title) ? t.Url : t.Title, 50), null, (s, e) => SelectTab(tab));
                try { it.Image = t.Favicon == null ? null : new Bitmap(t.Favicon); } catch { }
                if (t == Current) it.Font = new Font(it.Font, FontStyle.Bold);
                cms.Items.Add(it);
            }
            cms.Show(tabStrip, new Point(tabStrip.Width - S(46) * 3 - S(40), tabStrip.Height));
        }

        [DllImport("user32.dll", EntryPoint = "ReleaseCapture")] static extern bool NativeReleaseCapture();
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr NativeSendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        /// <summary>
        /// Dragging the only tab moves the whole window, like Chrome. Dropped on another Swiftlet window's tabs,
        /// the tab joins that window and this window closes (so a torn-off tab can go back where it came from).
        /// </summary>
        bool movingByTab;

        BrowserForm MergeTargetAt(Point pt) => AllWindows.FirstOrDefault(w => w != this && !w.IsDisposed && w.Visible && w.isPrivate == isPrivate && w.isTor == isTor
            && w.WindowState != FormWindowState.Minimized && w.tabStrip.RectangleToScreen(w.tabStrip.ClientRectangle).Contains(pt));

        /// <summary>While the window is dragged by its tab: over another window's tabs, show where it will go and fade this window.</summary>
        void UpdateMergeHint()
        {
            var pt = Cursor.Position;
            var target = MergeTargetAt(pt);
            foreach (var w in AllWindows.Where(x => x != this && !x.IsDisposed))
                if (w == target) w.tabStrip.ShowDropMarker(pt); else w.tabStrip.ClearDropMarker();
            double want = target != null ? 0.55 : 1.0;
            if (Math.Abs(Opacity - want) > 0.01) Opacity = want;
        }

        void DragWindowByTab()
        {
            NativeReleaseCapture();
            movingByTab = true;
            try { NativeSendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero); } // returns when the move ends
            finally { movingByTab = false; }
            foreach (var w in AllWindows) w.tabStrip.ClearDropMarker();
            var pt = Cursor.Position;
            var tab = tabStrip.Tabs.FirstOrDefault();
            if (tab == null || string.IsNullOrEmpty(tab.Url)) return;
            var target = MergeTargetAt(pt);
            if (target == null) { Opacity = 1.0; return; }
            target.AddTab(tab.Url, true, target.tabStrip.DropIndexAt(pt));
            target.Activate();
            CloseTab(tab); // the last tab: closes this window
        }

        /// <summary>
        /// A tab dragged out of the tab strip: dropped on another Swiftlet window's tabs it joins that window,
        /// anywhere else it opens in a new window where it was dropped (the page reloads there).
        /// </summary>
        void TearOff(BrowserTab tab, Point screen)
        {
            string url = tab.Url;
            var target = MergeTargetAt(screen);
            foreach (var w in AllWindows) w.tabStrip.ClearDropMarker();
            if (tabStrip.Tabs.Count == 1)
            {
                if (tabStrip.RectangleToScreen(tabStrip.ClientRectangle).Contains(screen)) return; // let go on its own tabs: nothing to do
                if (target != null && !string.IsNullOrEmpty(url))
                {
                    // the window's only tab joins the other window; this window closes
                    target.AddTab(url, true, target.tabStrip.DropIndexAt(screen));
                    target.Activate();
                    CloseTab(tab);
                }
                else
                {
                    // dropped elsewhere: the window moves there
                    if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
                    var wa = Screen.FromPoint(screen).WorkingArea;
                    Location = new Point(Math.Max(wa.Left - Width + S(100), Math.Min(screen.X - S(80), wa.Right - S(100))), Math.Max(wa.Top, Math.Min(screen.Y - S(18), wa.Bottom - S(60))));
                    Activate();
                }
                return;
            }
            if (string.IsNullOrEmpty(url)) return;
            if (target != null)
            {
                target.AddTab(url, true, target.tabStrip.DropIndexAt(screen));
                target.Activate();
            }
            else
            {
                var w = new BrowserForm(url, isPrivate, false, isTor)
                {
                    StartPosition = FormStartPosition.Manual,
                    WindowState = FormWindowState.Normal, // a torn-off tab opens where it was dropped
                    Size = WindowState == FormWindowState.Normal ? Size : new Size(S(1100), S(760))
                };
                var wa = Screen.FromPoint(screen).WorkingArea;
                w.Location = new Point(Math.Max(wa.Left, Math.Min(screen.X - S(120), wa.Right - S(300))), Math.Max(wa.Top, Math.Min(screen.Y - S(18), wa.Bottom - S(200))));
                SwiftletContext.Show(w);
            }
            CloseTab(tab);
        }

        /// <summary>Opens a window whose traffic goes through Tor (connects first, downloading Tor the first time).</summary>
        void OpenTorWindow(string url = null)
        {
            if (!TorService.Ready)
                using (var dlg = new TorConnectDialog())
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
            SwiftletContext.Show(new BrowserForm(url ?? "https://check.torproject.org/", true, false, isTor: true));
        }

        async void NewTorIdentity()
        {
            await TorService.NewIdentityAsync();
            if (!IsDisposed) Current?.Core?.Reload();
        }

        /// <summary>Switch to an already-open History/Settings tab, or open one.</summary>
        void OpenSingleton(string url)
        {
            string basePart = url.Split('#')[0];
            var existing = tabStrip.Tabs.FirstOrDefault(t => (t.Url ?? "").StartsWith(basePart, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                SelectTab(existing);
                if (url != basePart && existing.Core != null) existing.Core.Navigate(url);
            }
            else AddTab(url, true, tabStrip.Tabs.IndexOf(Current) + 1);
        }

        // ================================================================== tabs

        void NewTab(string url = null) => AddTab(url ?? AppEnv.NewTabUrl, true);

        BrowserTab AddTab(string url, bool select, int index = -1, bool lazy = false)
        {
            var tab = new BrowserTab { PendingUrl = url };
            if (lazy) tab.Title = TitleFromUrl(url);
            tabStrip.Insert(index, tab);
            if (!lazy) StartTab(tab);
            if (select) SelectTab(tab);
            ScheduleSessionSave();
            return tab;
        }

        void StartTab(BrowserTab tab)
        {
            if (tab.View != null) return;
            tab.View = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Theme.Toolbar };
            content.Controls.Add(tab.View);
            var unused = tab.View.Handle; // make sure background tabs can start too
            tab.InitTask = InitTabAsync(tab);
        }

        async Task InitTabAsync(BrowserTab tab)
        {
            try
            {
                if (isTor && !await TorService.EnsureAsync())
                {
                    if (!tab.Closed && !IsDisposed)
                        Msg.Show(this, "Couldn't connect to Tor.\n\n" + TorService.Status, AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                var env = isTor ? await AppEnv.GetTorEnvironmentAsync(TorService.Port) : await AppEnv.GetEnvironmentAsync();
                tab.Env = env;
                if (tab.Closed) return;
                if (isPrivate)
                {
                    var opts = env.CreateCoreWebView2ControllerOptions();
                    opts.IsInPrivateModeEnabled = true;
                    opts.ProfileName = isTor ? "Tor" : "Private";
                    await tab.View.EnsureCoreWebView2Async(env, opts);
                }
                else await tab.View.EnsureCoreWebView2Async(env);
                if (tab.Closed) return;
            }
            catch (WebView2RuntimeNotFoundException) { ShowRuntimeMissing(); return; }
            catch (Exception ex)
            {
                if (!tab.Closed && !IsDisposed)
                    Msg.Show(this, "The page engine failed to start.\n\n" + ex.Message, AppEnv.AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            tab.Ready = true;
            HookTab(tab);

            if (!isPrivate && !extensionsStarted)
            {
                extensionsStarted = true;
                try { await extensions.InitAsync(tab.View.CoreWebView2, LiveProfile); } catch { }
                await RefreshAllExtensionsAsync();
                try { await Backup.ReinstallExtensionsAsync(extensions); } catch { }
                await RefreshAllExtensionsAsync();
            }

            if (tab.Closed) return;
            if (!string.IsNullOrEmpty(tab.PendingUrl)) NavigateTab(tab, tab.PendingUrl);
            if (tab == Current) UpdateChrome();
        }

        /// <summary>Profile from any open normal (non-private) tab. All normal tabs share one profile.</summary>
        static CoreWebView2Profile LiveProfile()
        {
            foreach (var w in AllWindows.Where(x => !x.isPrivate && !x.IsDisposed))
            {
                var t = w.Current?.Core != null ? w.Current : w.tabStrip.Tabs.FirstOrDefault(x => x.Core != null);
                if (t?.Core != null) return t.Core.Profile;
            }
            return null;
        }

        void HookTab(BrowserTab tab)
        {
            var core = tab.View.CoreWebView2;
            tab.View.ZoomFactorChanged += (s, e) =>
            {
                if (tab != Current) return;
                UpdateZoomBadge();
                ShowZoomBubble(); // Ctrl+wheel, Ctrl+plus/minus, or the bubble's buttons
            };
            HookEngineKeys(tab);
            // the engine's own download panel (shown for programs, where SmartScreen asks "Keep?").
            // Watch it first: placing it is a separate step that older engines may refuse.
            try
            {
                core.IsDefaultDownloadDialogOpenChanged += (s, e) =>
                {
                    bool open;
                    try { open = core.IsDefaultDownloadDialogOpen; } catch { return; }
                    if (!open) return;
                    if (tab == Current) WatchEnginePanel();
                    if ((DateTime.Now - Downloads.ConfirmAt).TotalSeconds > 3)
                    {
                        // not opened by Swiftlet on purpose: close it. If no program just started downloading,
                        // it was Ctrl+J pressed inside the page, so show Swiftlet's Downloads page instead.
                        bool justStarted = (DateTime.Now - Downloads.RiskyStartAt).TotalSeconds < 5;
                        BeginInvoke((Action)(() =>
                        {
                            try { core.CloseDefaultDownloadDialog(); } catch { }
                            if (!justStarted) OpenSingleton(AppEnv.DownloadsUrl);
                        }));
                        return;
                    }
                    var view = tab.View;
                    PopupGuard.WatchArea(
                        () => view.RectangleToScreen(new Rectangle(Math.Max(0, view.Width - S(410)), 0, S(410), Math.Min(view.Height, S(600)))),
                        () => { try { return !tab.Closed && tab.Core != null && core.IsDefaultDownloadDialogOpen; } catch { return false; } },
                        () => { try { core.CloseDefaultDownloadDialog(); } catch { } });
                };
            }
            catch { }
            try { core.DefaultDownloadDialogCornerAlignment = CoreWebView2DefaultDownloadDialogCornerAlignment.TopRight; } catch { }
            try { core.DefaultDownloadDialogMargin = new Point(S(8), S(4)); } catch { }
            // Serve the built-in pages (New Tab, History, Settings) from https://swiftlet.home/
            try { core.SetVirtualHostNameToFolderMapping(AppEnv.HomeHost, AppEnv.PagesDir, CoreWebView2HostResourceAccessKind.Allow); } catch { }
            ApplyCoreSettings(core);

            // a speaker on the tab while it plays sound; click it to mute the tab
            try
            {
                core.IsDocumentPlayingAudioChanged += (s, e) => { tab.PlayingAudio = core.IsDocumentPlayingAudio; tabStrip.Invalidate(); };
                core.IsMutedChanged += (s, e) => { tab.Muted = core.IsMuted; tabStrip.Invalidate(); };
            }
            catch { }
            core.ProcessFailed += (s, e) => OnEngineFailed(tab, e);
            core.DocumentTitleChanged += (s, e) =>
            {
                tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? TitleFromUrl(core.Source) : core.DocumentTitle;
                if (!isPrivate) History.UpdateTitle(core.Source, core.DocumentTitle);
                tabStrip.Invalidate();
                if (tab == Current) UpdateChrome();
            };
            core.SourceChanged += (s, e) =>
            {
                if (core.Source != "about:blank") tab.Navigating = null; // the real address is known now
                if (tab == Current) UpdateChrome();
                ScheduleSessionSave();
            };
            core.HistoryChanged += (s, e) =>
            {
                if (tab.LoginPass != null) OfferSave(tab); // single-page apps change history instead of navigating
                if (tab == Current) UpdateChrome();
            };
            // login helper (offers saved passwords, notices new ones); runs in every web page
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(Vault.PageScript);
            // translator (page, selected text, pictures); not in Tor windows, where it would go around Tor
            if (!isTor) _ = core.AddScriptToExecuteOnDocumentCreatedAsync(Scripts.Translate);
            RegisterYouTubeScript(tab);
            core.WebResourceRequested += (s, e) => OnResourceRequested(tab, e);
            core.ContextMenuRequested += (s, e) => AddContextItems(tab, e);
            core.NavigationStarting += (s, e) =>
            {
                if (tab == Current) ClosePicker();
                Diag.Note(isPrivate ? "open (private window)" : "open " + (Uri.TryCreate(e.Uri, UriKind.Absolute, out var nu) ? nu.Host : "a page"));
                tab.MainNavUri = e.Uri;
                tab.TrOn = tab.TrAllowed = tab.TrUi = false;
                tab.PageLang = null;
                tab.AdSite = AdBlock.SiteOf(e.Uri);
                tab.AdsBlocked = 0;
                if (tab == Current) UpdateAdButton();
                // links opened by the page itself (new tab, typed elsewhere): show where it's going right away
                if (tab.Navigating == null && (e.IsUserInitiated || string.IsNullOrEmpty(core.Source) || core.Source == "about:blank"))
                    tab.Navigating = e.Uri;
                tab.Loading = true;
                tabStrip.LoadingChanged();
                // a page is opening and nothing was typed in the bar: hand the cursor to the page (like Chrome),
                // so the address shows normally instead of staying selected for typing
                if (tab == Current && address.Focused && !addressEdited && !e.Uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !AppEnv.IsNewTab(e.Uri))
                    BeginInvoke((Action)(() => { if (address.Focused && !addressEdited) { HideSuggest(); tab.View?.Focus(); } }));
                if (tab == Current) UpdateChrome();
            };
            core.NavigationCompleted += (s, e) =>
            {
                tab.Navigating = null;
                tab.Loading = false;
                tabStrip.LoadingChanged();
                if (!isPrivate && e.IsSuccess) History.Add(core.Source, core.DocumentTitle);
                if (e.IsSuccess && !isTor && !AppEnv.IsHome(core.Source) &&
                    (AppSettings.Current.TranslateAlways || (tab.TrStickySite != null && tab.TrStickySite == AdBlock.SiteOf(core.Source))))
                    TranslatePage(tab, "auto");
                if (e.IsSuccess && tab.LoginPass != null) OfferSave(tab);
                if (tab == Current) UpdateChrome();
            };
            core.FaviconChanged += async (s, e) =>
            {
                try
                {
                    using (var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                    {
                        if (tab.Closed) return;
                        Image img = null;
                        if (stream != null)
                        {
                            var ms = new MemoryStream();
                            await stream.CopyToAsync(ms);
                            if (ms.Length > 0)
                            {
                                ms.Position = 0;
                                using (var src = Image.FromStream(ms)) img = new Bitmap(src, S(16), S(16));
                            }
                        }
                        if (tab.Closed) { img?.Dispose(); return; }
                        // remember the site's icon (for bookmarks) the first time we see it
                        if (img != null && !isPrivate && Favicons.PageUrl(core.Source) == null) Favicons.Save(core.Source, img);
                        var old = tab.Favicon;
                        tab.Favicon = img;
                        old?.Dispose();
                        tabStrip.Invalidate();
                    }
                }
                catch { }
            };
            core.DownloadStarting += (s, e) =>
            {
                // a tab opened only to download (a link with target=_blank, or Retry) closes itself, like Chrome
                bool blank = string.IsNullOrEmpty(core.Source) || core.Source == "about:blank";
                Downloads.OnDownloadStarting(this, core, e, isPrivate, d =>
                {
                    tab.Navigating = null;
                    // the page didn't change: the link was a file (stop the loading spinner)
                    tab.Loading = false;
                    tabStrip.LoadingChanged();
                    if (blank && d != null) { tab.Title = "Downloading " + d.Name; tabStrip.Invalidate(); }
                    if (tab == Current) UpdateChrome();
                    if (!blank || d == null) return;
                    // the empty tab is only closed once the file has finished (closing it earlier could stop the download)
                    var t = new System.Windows.Forms.Timer { Interval = 1000 };
                    t.Tick += (o, a) =>
                    {
                        if (!tab.Closed && d.Active) return;
                        t.Stop(); t.Dispose();
                        if (!tab.Closed && tabStrip.Tabs.Count > 1) CloseTab(tab);
                    };
                    t.Start();
                });
            };
            core.NewWindowRequested += (s, e) => OnNewWindowRequested(tab, e);
            // remembers the link you last clicked, so a link that opens a new tab isn't mistaken for a pop-up
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(LastLinkScript);
            core.WindowCloseRequested += (s, e) => CloseTab(tab);
            core.ContainsFullScreenElementChanged += (s, e) =>
            {
                if (tab == Current) SetFullscreen(core.ContainsFullScreenElement);
            };
            core.WebMessageReceived += (s, e) => OnPageMessage(tab, e);
            tab.View.KeyDown += (s, e) => { if (HandleShortcut(e.KeyData)) e.Handled = true; };
        }

        /// <summary>Per-tab engine settings that follow Swiftlet's settings.</summary>
        void ApplyCoreSettings(CoreWebView2 core)
        {
            var st = AppSettings.Current;
            try
            {
                core.Settings.IsPasswordAutosaveEnabled = false; // Swiftlet's own encrypted vault handles passwords
                core.Settings.IsGeneralAutofillEnabled = !isPrivate && st.Autofill;
                // Microsoft Defender SmartScreen for downloads and sites (set by name: older engines don't have it)
                typeof(CoreWebView2Settings).GetProperty("IsReputationCheckingRequired")?.SetValue(core.Settings, st.SmartScreen);
            }
            catch { }
            try
            {
                core.Profile.PreferredColorScheme = !st.MatchSiteTheme ? CoreWebView2PreferredColorScheme.Auto
                    : Theme.IsDark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
            }
            catch { }
        }

        // a name pages can't guess, so an ad script can't pretend you clicked its link
        static readonly string lastLinkKey = "__sw" + Guid.NewGuid().ToString("N").Substring(0, 12);
        static string LastLinkScript =>
            "(function(k){function rec(e){if(e.type==='auxclick'&&e.button!==1)return;var a=e.target&&e.target.closest?e.target.closest('a[href]'):null;" +
            "try{Object.defineProperty(window,k,{value:{href:a?a.href:'',t:Date.now()},configurable:true,enumerable:false,writable:false});}catch(x){}" +
            "try{if(a&&window.top===window&&window.chrome&&chrome.webview)chrome.webview.postMessage({cmd:'sw.link',href:a.href});}catch(x){}}" +
            "document.addEventListener('click',rec,true);document.addEventListener('auxclick',rec,true);})('" + lastLinkKey + "');";

        static string SiteOfUrl(string url) => AdBlock.SiteOf(url ?? "") ?? "";

        static bool SameUrl(string a, string b) =>
            !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(a.TrimEnd('/'), b.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// A page wants a new tab. Links you clicked and the site's own pages open; ad servers and tabs opened without
        /// a click are blocked; anything else (the pop-under ads of sites like torrent sites) asks you first.
        /// </summary>
        async Task<bool> AllowNewWindow(BrowserTab opener, CoreWebView2NewWindowRequestedEventArgs e)
        {
            string uri = e.Uri ?? "";
            string from = opener?.Url ?? "";
            if (AppEnv.IsHome(from) || AppEnv.IsHome(uri)) return true;
            Uri.TryCreate(uri, UriKind.Absolute, out var target);
            string host = target?.Host ?? "";
            string site = SiteOfUrl(from), toSite = SiteOfUrl(uri);
            var st = AppSettings.Current;
            if (!e.IsUserInitiated) return false;                                        // no click: always a pop-up
            if (host.Length > 0 && st.AdBlockEnabled && AdBlock.IsBlocked(host)) return false; // known ad server
            if (site.Length > 0 && st.PopupBlockSites.Contains(site)) return false;
            if (site.Length > 0 && st.PopupAllowSites.Contains(site)) return true;
            if (site.Length > 0 && site == toSite) return true;                           // the site's own pages, sign-in windows
            // the link you just clicked opens in a new tab (target=_blank, Ctrl+click, middle click)
            if ((DateTime.Now - opener.LastLinkAt).TotalSeconds < 3 && SameUrl(opener.LastLinkHref, uri)) return true;
            try
            {
                // Not told yet: ask the page, but never wait long. While a new tab is being decided the page itself
                // is paused, and waiting on it with no limit could freeze that tab for good.
                var ask = opener.Core.ExecuteScriptAsync("JSON.stringify(window['" + lastLinkKey + "']||null)");
                if (await Task.WhenAny(ask, Task.Delay(400)) != ask) throw new TimeoutException();
                string js = ask.Result;
                var raw = js == "null" ? null : new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<string>(js);
                if (!string.IsNullOrEmpty(raw) && raw != "null")
                {
                    var o = new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(raw) as Dictionary<string, object>;
                    string href = o != null && o.TryGetValue("href", out var h) ? h as string : null;
                    double t = o != null && o.TryGetValue("t", out var tt) ? Convert.ToDouble(tt) : 0;
                    double age = (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds - t;
                    if (age < 3000 && SameUrl(href, uri)) return true;
                }
            }
            catch { }
            // ask — one question at a time: while it's on screen, more tabs the page tries to open are blocked
            if (popupAsking) { Diag.Note("pop-up blocked while asking"); return false; }
            string fromHost = Uri.TryCreate(from, UriKind.Absolute, out var fu) ? fu.Host : "This site";
            string shown = string.IsNullOrEmpty(uri) || uri == "about:blank" ? "a blank page" : (uri.Length > 90 ? uri.Substring(0, 90) + "…" : uri);
            int pick;
            popupAsking = true;
            Diag.Note("asking about a pop-up from " + site);
            try
            {
                pick = Msg.Choose(this, fromHost + " wants to open a new tab:\n\n" + shown + "\n\nSites like this often open ads this way.",
                    "Pop-up", MessageBoxIcon.Warning, "Allow once", "Always allow on " + (site.Length > 0 ? site : "this site"),
                    "Always block on " + (site.Length > 0 ? site : "this site"), "Block"); // Esc = the last one = Block
            }
            finally { popupAsking = false; }
            if (pick == 1 && site.Length > 0) { st.PopupAllowSites.Add(site); AppSettings.Save(); }
            if (pick == 2 && site.Length > 0) { st.PopupBlockSites.Add(site); AppSettings.Save(); }
            return pick == 0 || pick == 1;
        }

        bool popupAsking;

        async void OnNewWindowRequested(BrowserTab opener, CoreWebView2NewWindowRequestedEventArgs e)
        {
            var deferral = e.GetDeferral();
            try
            {
                bool allow = true;
                try { allow = await AllowNewWindow(opener, e); } catch { }
                if (!allow)
                {
                    e.Handled = true; // no window
                    return;
                }
                int index = tabStrip.Tabs.IndexOf(opener) + 1;
                var tab = AddTab(null, true, index);
                await tab.InitTask;
                if (tab.Ready && !tab.Closed) e.NewWindow = tab.View.CoreWebView2;
                e.Handled = true;
            }
            catch { e.Handled = true; }
            finally { deferral.Complete(); }
        }

        void SelectTab(BrowserTab tab)
        {
            if (tab == null || tab.Closed) return;
            var prev = Current;
            if (tab.View == null) StartTab(tab);
            tabStrip.Selected = tab;
            tab.View.Visible = true;
            tab.View.BringToFront();
            if (prev != null && prev != tab && prev.View != null && !prev.Closed) prev.View.Visible = false;
            if (prev != tab && findBar.Visible) HideFind();
            if (prev != tab) { ClosePicker(); if (saveBar.Visible) HideSaveBar(); }
            if (fullscreen && (tab.Core == null || !tab.Core.ContainsFullScreenElement)) SetFullscreen(false);
            if (prev != tab)
            {
                if (prev != null && !prev.Closed) prev.HiddenAt = DateTime.Now;
                WakeTab(tab);
                WatchEnginePanel();
            }
            tabStrip.Invalidate();
            UpdateChrome();
            if (tab.Ready && !string.IsNullOrEmpty(tab.Url) && !AppEnv.IsNewTab(tab.Url)) tab.View.Focus();
            else FocusAddress(); // new tab: start typing straight away, like Chrome
        }

        void CloseTab(BrowserTab tab)
        {
            if (tab == null || tab.Closed) return;
            int idx = tabStrip.Tabs.IndexOf(tab);
            if (idx < 0) return;
            string url = tab.Url;
            if (!string.IsNullOrEmpty(url)) closedTabs.Push(url);
            tab.Closed = true;
            tabStrip.Remove(tab);

            if (tabStrip.Tabs.Count == 0)
            {
                if (!string.IsNullOrEmpty(url)) lastTabsSnapshot = new List<string> { "*" + url };
                DisposeTab(tab);
                Close();
                return;
            }
            if (tab == Current) SelectTab(tabStrip.Tabs[Math.Min(idx, tabStrip.Tabs.Count - 1)]);
            DisposeTab(tab);
            ScheduleSessionSave();
        }

        void DisposeTab(BrowserTab tab)
        {
            tab.Ready = false;
            if (tab.View != null)
            {
                content.Controls.Remove(tab.View);
                tab.View.Dispose();
            }
            tab.Favicon?.Dispose();
            tab.Favicon = null;
        }

        void ReopenClosedTab()
        {
            if (closedTabs.Count == 0 && closedWindows.Count > 0) { ReopenClosedWindow(); return; }
            if (closedTabs.Count > 0) AddTab(closedTabs.Pop(), true);
        }

        void CycleTab(int delta)
        {
            int n = tabStrip.Tabs.Count;
            if (n < 2) return;
            int i = (tabStrip.Tabs.IndexOf(Current) + delta + n) % n;
            SelectTab(tabStrip.Tabs[i]);
        }

        // ================================================================== navigation

        bool addressEdited;   // something was typed in the address bar since it got the cursor

        void Navigate(string url)
        {
            addressEdited = false;
            var t = Current;
            if (t == null) { AddTab(url, true); return; }
            if (t.Core != null) NavigateTab(t, url);
            else t.PendingUrl = url;
            UpdateChrome(); // show the new address immediately
        }

        static void NavigateTab(BrowserTab tab, string url)
        {
            tab.Navigating = url;
            try { tab.Core.Navigate(url); }
            catch (ArgumentException)
            {
                url = string.Format(AppSettings.Current.SearchTemplate, Uri.EscapeDataString(url));
                tab.Navigating = url;
                tab.Core.Navigate(url);
            }
        }

        void ReloadOrStop()
        {
            var t = Current;
            if (t?.Core == null) return;
            if (t.Loading) t.Core.Stop(); else t.Core.Reload();
        }

        void Address_KeyDown(object sender, KeyEventArgs e)
        {
            lastKeyDeletes = e.KeyCode == Keys.Back || e.KeyCode == Keys.Delete;
            bool open = suggest != null && !suggest.IsDisposed && suggest.Visible;
            if (open && (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up))
            {
                e.Handled = e.SuppressKeyPress = true;
                suggest.MoveSelection(e.KeyCode == Keys.Down ? 1 : -1);
                var row = suggest.Current;
                suppressSuggest = true;
                address.Text = row != null ? row.Fill : typedText;
                address.SelectionStart = address.Text.Length;
                suppressSuggest = false;
                return;
            }
            if (open && e.KeyCode == Keys.Enter && suggest.Current != null)
            {
                e.Handled = e.SuppressKeyPress = true;
                OpenSuggestion(suggest.Current, e.Alt);
                return;
            }
            if (open && e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                HideSuggest();
                suppressSuggest = true;
                address.Text = typedText ?? "";
                address.SelectionStart = address.Text.Length;
                suppressSuggest = false;
                return;
            }
            if (e.KeyCode == Keys.Enter)
            {
                HideSuggest();
                e.Handled = e.SuppressKeyPress = true;
                string url = NormalizeInput(address.Text);
                if (url == null) return;
                if (e.Alt) AddTab(url, true, tabStrip.Tabs.IndexOf(Current) + 1); // Alt+Enter: open in new tab
                else Navigate(url);
                Current?.View?.Focus();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = e.SuppressKeyPress = true;
                address.Text = "";
                Current?.View?.Focus();
            }
        }

        // ================================================================== the engine's own download panel

        /// <summary>
        /// Ctrl+J pressed inside a page would open the engine's own (Edge) download list. Catch it first and show
        /// Swiftlet's Downloads page. The control doesn't expose the key event, so it's reached by reflection.
        /// </summary>
        void HookEngineKeys(BrowserTab tab)
        {
            try
            {
                var field = typeof(WebView2).GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .FirstOrDefault(f => f.FieldType == typeof(CoreWebView2Controller));
                if (!(field?.GetValue(tab.View) is CoreWebView2Controller ctl)) return;
                ctl.AcceleratorKeyPressed += (s, e) =>
                {
                    if (e.KeyEventKind != CoreWebView2KeyEventKind.KeyDown) return;
                    var mods = Control.ModifierKeys;
                    if (e.VirtualKey == (uint)Keys.J && mods == Keys.Control)
                    {
                        e.Handled = true;
                        BeginInvoke((Action)(() => OpenSingleton(AppEnv.DownloadsUrl)));
                    }
                };
            }
            catch { }
        }

        System.Windows.Forms.Timer enginePanelTimer;

        /// <summary>
        /// Safety net: every half second, close the engine's download panel in the current tab unless a program
        /// is waiting for SmartScreen's "Keep" there. (Its "opened" event doesn't always arrive.)
        /// </summary>
        void StartEnginePanelWatch()
        {
            // Only ticks while the engine's panel is open (it used to check twice a second all the time).
            enginePanelTimer = new System.Windows.Forms.Timer { Interval = 500 };
            enginePanelTimer.Tick += (s, e) =>
            {
                var core = Current?.Core;
                bool open = false;
                try { open = core != null && core.IsDefaultDownloadDialogOpen; } catch { }
                if (!open) { enginePanelTimer.Stop(); return; }
                try
                {
                    bool waitingForKeep = Downloads.Items.Any(d => d.NeedsOk && d.Core == core && d.State == "progress");
                    if (!waitingForKeep && (DateTime.Now - Downloads.ConfirmAt).TotalSeconds > 3) core.CloseDefaultDownloadDialog();
                }
                catch { }
            };
            FormClosed += (s, e) => enginePanelTimer.Dispose();
        }

        // ================================================================== sleeping tabs (like Edge)
        // A tab you haven't looked at for a while stops using the processor and gives back most of its memory.
        // It wakes up as soon as it's shown again, exactly where it was. Tabs playing sound never sleep.

        System.Windows.Forms.Timer sleepTimer;
        bool sleepRunning;

        void StartSleepTimer()
        {
            sleepTimer = new System.Windows.Forms.Timer { Interval = 60000 };
            sleepTimer.Tick += (s, e) => SleepIdleTabs();
            sleepTimer.Start();
            FormClosed += (s, e) => sleepTimer.Dispose();
        }

        async void SleepIdleTabs()
        {
            int minutes = AppSettings.Current.SleepTabsAfter;
            if (minutes <= 0 || IsDisposed || sleepRunning) return;
            sleepRunning = true;
            try { await SleepIdleTabs(minutes); }
            finally { sleepRunning = false; }
        }

        async Task SleepIdleTabs(int minutes)
        {
            foreach (var t in tabStrip.Tabs.ToList())
            {
                if (t == Current || t.Closed || t.Asleep || !t.Ready || t.PlayingAudio || t.View == null || t.View.Visible) continue;
                if ((DateTime.Now - t.HiddenAt).TotalMinutes < minutes) continue;
                var core = t.Core;
                if (core == null) continue;
                if (Downloads.Items.Any(d => d.Core == core && d.State == "progress")) continue; // a file is still coming from it
                bool ok = false;
                try
                {
                    core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
                    ok = await core.TrySuspendAsync();
                }
                catch { }
                if (t.Closed) continue;
                if (!ok || t == Current)
                {
                    // it couldn't sleep (busy page) or was opened meanwhile: try again after another while
                    if (ok) try { core.Resume(); } catch { }
                    try { core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
                    t.HiddenAt = DateTime.Now;
                    continue;
                }
                t.Asleep = true;
                Diag.Note("tab asleep");
            }
            if (!IsDisposed) tabStrip.Invalidate();
        }

        void WakeTab(BrowserTab t)
        {
            if (t == null || !t.Asleep) return;
            t.Asleep = false;
            Diag.Note("tab woken");
            var core = t.Core;
            if (core == null) return;
            try { core.Resume(); } catch { }
            try { core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
        }

        /// <summary>The engine's download panel may be open in the shown tab: watch it until it closes.</summary>
        void WatchEnginePanel()
        {
            try { if (enginePanelTimer != null && !enginePanelTimer.Enabled && !IsDisposed) enginePanelTimer.Start(); } catch { }
        }

        // ================================================================== right-click menu additions

        /// <summary>Adds Chrome/Firefox-style items to the page's right-click menu (links, images, selected text, the page).</summary>
        void AddContextItems(BrowserTab tab, CoreWebView2ContextMenuRequestedEventArgs e)
        {
            try
            {
                var env = tab.Env;
                var target = e.ContextMenuTarget;
                if (env == null || target == null) return;
                var items = e.MenuItems;
                int Next() => tabStrip.Tabs.IndexOf(tab) + 1;
                CoreWebView2ContextMenuItem Cmd(string label, Action act)
                {
                    var it = env.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
                    it.CustomItemSelected += (o, a) => BeginInvoke(act);
                    return it;
                }
                CoreWebView2ContextMenuItem Sep() => env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator);
                int IndexOf(string name) { for (int i = 0; i < items.Count; i++) if (string.Equals(items[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
                string pageUrl = target.PageUri ?? tab.Url;
                var top = new List<CoreWebView2ContextMenuItem>();

                // ---- links
                if (target.HasLinkUri && !string.IsNullOrEmpty(target.LinkUri))
                {
                    string link = target.LinkUri, linkText = target.LinkText; // read now: the menu's details go away once it closes
                    top.Add(Cmd("Open link in new tab", () => AddTab(link, false, Next())));
                    top.Add(Cmd("Open link in new window", () => OpenWindow(link, false)));
                    top.Add(Cmd("Open link in private window", () => OpenWindow(link, true)));
                    if (!isPrivate) top.Add(Cmd("Bookmark link", () => { Bookmarks.Add(string.IsNullOrWhiteSpace(linkText) ? link : linkText, link, null); }));
                }

                // ---- images
                if (target.Kind == CoreWebView2ContextMenuTargetKind.Image && target.HasSourceUri && !string.IsNullOrEmpty(target.SourceUri))
                {
                    string src = target.SourceUri;
                    if (top.Count > 0) top.Add(Sep());
                    if (src.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    {
                        top.Add(Cmd("Open image in new tab", () => AddTab(src, false, Next())));
                        top.Add(Cmd("Search image with Google Lens", () => AddTab("https://lens.google.com/uploadbyurl?url=" + Uri.EscapeDataString(src), true, Next())));
                    }
                    if (!isTor) top.Add(Cmd("Translate image to English", () => TranslateImage(tab)));
                }
                if (top.Count > 0)
                {
                    top.Add(Sep());
                    for (int i = top.Count - 1; i >= 0; i--) items.Insert(0, top[i]);
                }

                // ---- selected text
                if (target.HasSelection && !string.IsNullOrWhiteSpace(target.SelectionText))
                {
                    string text = Regex.Replace(target.SelectionText.Trim(), @"\s+", " ");
                    string shown = text.Length > 28 ? text.Substring(0, 27).TrimEnd() + "…" : text;
                    int at = IndexOf("copy");
                    at = at >= 0 ? at + 1 : 0;
                    string asUrl = text.IndexOf(' ') < 0 && (text.Contains("://") || Regex.IsMatch(text, @"^[\w-]+(\.[\w-]+)+(/\S*)?$")) ? NormalizeInput(text) : null;
                    if (asUrl != null) items.Insert(at++, Cmd("Go to “" + shown + "”", () => AddTab(asUrl, true, Next())));
                    items.Insert(at++, Cmd("Search " + AppSettings.Current.SearchName + " for “" + shown + "”",
                        () => AddTab(string.Format(AppSettings.Current.SearchTemplate, Uri.EscapeDataString(text)), true, Next())));
                    string raw = target.SelectionText.Trim();
                    if (isTor)
                        items.Insert(at++, Cmd("Translate “" + shown + "”",
                            () => AddTab("https://translate.google.com/?sl=auto&tl=en&op=translate&text=" + Uri.EscapeDataString(text), true, Next())));
                    else
                        items.Insert(at++, Cmd("Translate “" + shown + "” to English", () => TranslateSelection(tab, raw)));
                }

                // ---- the page itself (right-click on an empty part of the page)
                bool plainPage = target.Kind == CoreWebView2ContextMenuTargetKind.Page && !target.HasLinkUri && !target.HasSelection && !target.IsEditable;
                if (plainPage && !AppEnv.IsHome(pageUrl) && Uri.TryCreate(pageUrl, UriKind.Absolute, out var pu) && (pu.Scheme == "http" || pu.Scheme == "https"))
                {
                    int at = IndexOf("inspectElement");
                    if (at < 0) at = items.Count;
                    var add = new List<CoreWebView2ContextMenuItem>
                    {
                        Sep(),
                        Cmd("Take screenshot", () => TakeScreenshot(tab)),
                        Cmd("Copy page address", () => { try { Clipboard.SetText(pageUrl); } catch { } }),
                        Cmd(Bookmarks.Find(pageUrl) != null ? "Edit bookmark…" : "Bookmark this page…", () => ToggleBookmark()),
                        isTor ? Cmd("Translate page", () => AddTab("https://translate.google.com/translate?sl=auto&tl=en&u=" + Uri.EscapeDataString(pageUrl), true, Next()))
                              : Cmd(tab.TrOn ? "Show original (undo translation)" : "Translate page to English", () => TranslatePage(tab, "toggle")),
                        Cmd("Open page in private window", () => OpenWindow(pageUrl, true)),
                    };
                    if (!isTor) add.Add(Cmd("Translate an area or picture to English…", () => StartAreaPick(tab)));
                    if (ChatExport.SiteOf(pageUrl) != null) add.Add(Cmd("Save this whole chat…", () => SaveChat()));
                    add.AddRange(new[]
                    {
                        Sep(),
                        Cmd("View page source", () => AddTab("view-source:" + pageUrl, true, Next())),
                    });
                    if (AppSettings.Current.AdBlockEnabled)
                        add.Add(Cmd("Block element…", () => { tab.HidePickAt = DateTime.Now; try { _ = tab.Core?.ExecuteScriptAsync(AdBlock.PickerScript); } catch { } }));
                    foreach (var it in add) items.Insert(at++, it);
                }
            }
            catch { }
        }

        /// <summary>Saves what's visible in the tab as a PNG in the downloads folder and copies it to the clipboard.</summary>
        async void TakeScreenshot(BrowserTab tab)
        {
            var core = tab.Core;
            if (core == null) return;
            try
            {
                var ms = new MemoryStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                Directory.CreateDirectory(Downloads.Folder);
                string name = "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss") + ".png";
                string path = Path.Combine(Downloads.Folder, name);
                File.WriteAllBytes(path, ms.ToArray());
                ms.Position = 0;
                try { using (var img = Image.FromStream(ms)) Clipboard.SetImage(img); } catch { }
                Downloads.AddSaved(path, tab.Url);
                ShowDownloadToast(Downloads.Items.FirstOrDefault());
            }
            catch (Exception ex) { Msg.Show(this, "Couldn't take the screenshot.\n\n" + ex.Message, AppEnv.AppName); }
        }

        // ================================================================== translate to English

        ToolStripButton translateBtn, chatBtn;
        bool chatBusy;
        static readonly JavaScriptSerializer bigJson = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        static string Json(object o) => bigJson.Serialize(o);

        /// <summary>An ordinary web page (not Swiftlet's own pages, not a PDF or a file), in a window that isn't a Tor window.</summary>
        bool CanTranslate(BrowserTab tab)
        {
            string url = tab?.Url;
            return !isTor && tab?.Core != null && url != null && !AppEnv.IsHome(url) &&
                   (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        void UpdateTranslateButton()
        {
            if (translateBtn == null) return;
            var t = Current;
            bool show = AppSettings.Current.TranslateButton && CanTranslate(t);
            if (translateBtn.Visible != show) translateBtn.Visible = show;
            if (!show) return;
            bool foreign = !string.IsNullOrEmpty(t.PageLang) && !t.PageLang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
            var color = t.TrOn || foreign ? Theme.Accent : Theme.Text;
            if (translateBtn.ForeColor != color) translateBtn.ForeColor = color;
            translateBtn.Checked = t.TrOn;
            translateBtn.ToolTipText = t.TrOn ? "Showing this page in English: click for the original (right-click for more)"
                                     : foreign ? "This page isn't in English: click to translate it (right-click for more)"
                                     : "Translate this page to English (right-click for more)";
        }

        void UpdateChatButton()
        {
            if (chatBtn == null) return;
            bool show = AppSettings.Current.ChatSaveButton && Current?.Core != null && ChatExport.SiteOf(Current.Url) != null;
            if (chatBtn.Visible != show) chatBtn.Visible = show;
        }

        void ShowTranslateMenu()
        {
            var tab = Current;
            if (!CanTranslate(tab)) return;
            var cms = new ContextMenuStrip();
            PopupGuard.Watch(cms);
            cms.Items.Add(Item(tab.TrOn ? "Show original" : "Translate this page to English", null, (s, e) => TranslatePage(tab, "toggle")));
            cms.Items.Add(Item("Translate an area or picture…", null, (s, e) => StartAreaPick(tab)));
            cms.Items.Add(new ToolStripSeparator());
            var always = Item("Always translate pages that aren't in English", null, (s, e) =>
            {
                AppSettings.Current.TranslateAlways = !AppSettings.Current.TranslateAlways;
                AppSettings.Save();
                if (AppSettings.Current.TranslateAlways && !tab.TrOn) TranslatePage(tab, "auto");
            });
            always.Checked = AppSettings.Current.TranslateAlways;
            cms.Items.Add(always);
            cms.Items.Add(Item("Translation settings", null, (s, e) => OpenSingleton(AppEnv.SettingsUrl + "#translate")));
            cms.Closed += (s, e) => BeginInvoke((Action)cms.Dispose);
            var b = translateBtn.Bounds;
            cms.Show(toolbar, new Point(b.Left, b.Bottom));
        }

        /// <summary>how: "toggle" (the button), "auto" (only if the page isn't in English), "restore".</summary>
        void TranslatePage(BrowserTab tab, string how)
        {
            if (!CanTranslate(tab)) return;
            if (how != "restore") tab.TrAllowed = true;
            string call = how == "auto" ? "auto()" : how == "restore" ? "restore()" : "toggle()";
            if (how == "toggle" && tab.TrOn) tab.TrStickySite = null;
            try { _ = tab.Core.ExecuteScriptAsync("window.__swTr&&window.__swTr." + call); } catch { }
        }

        /// <summary>The page sent a batch of its text: translate it and send the pieces back.</summary>
        async void OnTranslateRequest(BrowserTab tab, Dictionary<string, object> m)
        {
            var core = tab.Core;
            if (core == null) return;
            double id = Num(m, "id");
            var items = m.TryGetValue("items", out var o) && o is object[] a ? a.Select(x => x as string ?? "").ToList() : new List<string>();
            if (items.Count == 0 || items.Count > 100 || items.Sum(x => x.Length) > 200000) return;
            string js;
            try
            {
                var r = await Translator.TranslateAsync(items, true);
                var pieces = items.Select((h, i) => Translator.SplitPieces(h, i < r.Texts.Count ? r.Texts[i] : null)).ToList();
                js = "window.__swTr&&__swTr.res(" + Json(id) + "," + Json(pieces) + "," + Json(r.Lang ?? "") + "," + Json(Translator.LanguageName(r.Lang)) + ")";
            }
            catch (Exception ex) { js = "window.__swTr&&__swTr.fail(" + Json(id) + "," + Json(ex.Message) + ")"; }
            if (tab.Core == core) try { await core.ExecuteScriptAsync(js); } catch { }
        }

        async Task<bool> HasTranslator(CoreWebView2 core)
        {
            try { return await core.ExecuteScriptAsync("!!window.__swTr") == "true"; } catch { return false; }
        }

        /// <summary>Right-click → Translate "…" to English: the English appears in a bubble under the selected text.</summary>
        async void TranslateSelection(BrowserTab tab, string text)
        {
            var core = tab.Core;
            if (core == null || string.IsNullOrWhiteSpace(text)) return;
            if (text.Length > 5000) text = text.Substring(0, 5000);
            if (!await HasTranslator(core))
            {
                AddTab("https://translate.google.com/?sl=auto&tl=en&op=translate&text=" + Uri.EscapeDataString(text), true, tabStrip.Tabs.IndexOf(tab) + 1);
                return;
            }
            tab.TrUi = true;
            try { await core.ExecuteScriptAsync("__swTr.bubble(" + Json(text) + ",null,'')"); } catch { }
            string js;
            try
            {
                var r = await Translator.TranslateAsync(new[] { text }, false);
                js = "__swTr.bubble(" + Json(text) + "," + Json((r.Texts[0] ?? "").Trim()) + "," + Json(Translator.LanguageName(r.Lang)) + ")";
            }
            catch (Exception ex) { js = "__swTr.bubble(" + Json(text) + "," + Json("Couldn't translate this. " + ex.Message) + ",'')"; }
            if (tab.Core == core) try { await core.ExecuteScriptAsync("window.__swTr&&" + js); } catch { }
        }

        /// <summary>Right-click on a picture → Translate image to English.</summary>
        async void TranslateImage(BrowserTab tab)
        {
            var core = tab.Core;
            if (core == null) return;
            string r = null;
            try { r = await core.ExecuteScriptAsync("window.__swTr?__swTr.ctxRect():null"); } catch { }
            var rect = string.IsNullOrEmpty(r) || r == "null" ? null : bigJson.DeserializeObject(r) as Dictionary<string, object>;
            if (rect == null)
            {
                Msg.Show(this, "Scroll so the picture is on the screen, then try again.", AppEnv.AppName);
                return;
            }
            TranslateRegion(tab, rect);
        }

        /// <summary>Lets you drag a box over any part of the page; its text is then shown in English on top of it.</summary>
        void StartAreaPick(BrowserTab tab)
        {
            if (!CanTranslate(tab)) return;
            tab.TrPickAt = DateTime.Now;
            tab.TrUi = true;
            try { _ = tab.Core.ExecuteScriptAsync("window.__swTr&&__swTr.pick()"); } catch { }
        }

        /// <summary>
        /// Reads the text inside a part of the page (rect in CSS pixels of the visible area) with Windows' text recognition,
        /// translates it and lays the English over the original lines.
        /// </summary>
        async void TranslateRegion(BrowserTab tab, Dictionary<string, object> rect)
        {
            var core = tab.Core;
            if (core == null) return;
            tab.TrUi = true;
            string rj = Json(rect);
            Bitmap shot = null;
            try
            {
                await core.ExecuteScriptAsync("window.__swTr&&__swTr.hideUi(true)");
                await Task.Delay(30);
                var ms = new MemoryStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                ms.Position = 0;
                shot = new Bitmap(ms);
            }
            catch { }
            try { await core.ExecuteScriptAsync("window.__swTr&&(__swTr.hideUi(false),__swTr.busy(" + rj + "))"); } catch { }

            string Done(List<Dictionary<string, object>> lines, string from, string note, bool moreLangs) =>
                "window.__swTr&&__swTr.overlay(" + rj + "," + Json(lines) + "," + Json(from ?? "") + "," + Json(note) + "," + (moreLangs ? "true" : "false") + ")";
            string js;
            try
            {
                double iw = Num(rect, "iw");
                if (shot == null || iw <= 0) throw new Exception("Couldn't take a picture of the page.");
                double scale = shot.Width / iw;
                var area = Rectangle.Round(new RectangleF((float)(Num(rect, "x") * scale), (float)(Num(rect, "y") * scale),
                                                          (float)(Num(rect, "w") * scale), (float)(Num(rect, "h") * scale)));
                List<OcrLine> found;
                float k;
                using (var crop = Ocr.Crop(shot, area, out k))
                {
                    if (crop == null) throw new Exception("That area is too small.");
                    try { found = await Ocr.ReadAsync(crop); }
                    catch (Exception) { throw new Exception("Windows text recognition isn't available on this PC."); }
                }
                bool onlyEnglish = Ocr.OnlyEnglish();
                if (found.Count == 0)
                {
                    js = Done(null, "", onlyEnglish
                        ? "No text found there. Windows on this PC can only read English in pictures: to read Japanese, Hindi, Chinese and other languages, add them in Windows Settings \u203a Time & language \u203a Language & region."
                        : "No text found there.", onlyEnglish);
                }
                else
                {
                    var tr = await Translator.TranslateAsync(found.Select(l => l.Text).ToList(), false);
                    double f = scale * k;
                    var lines = found.Select((l, i) => new Dictionary<string, object>
                    {
                        { "x", Math.Round(l.Box.X / f, 1) }, { "y", Math.Round(l.Box.Y / f, 1) },
                        { "w", Math.Round(l.Box.Width / f, 1) }, { "h", Math.Max(10, Math.Round(l.Box.Height / f, 1)) },
                        { "text", (i < tr.Texts.Count && !string.IsNullOrWhiteSpace(tr.Texts[i]) ? tr.Texts[i] : l.Text).Trim() },
                        { "src", l.Text }
                    }).ToList();
                    bool english = (tr.Lang ?? "").StartsWith("en", StringComparison.OrdinalIgnoreCase);
                    js = Done(lines, Translator.LanguageName(tr.Lang), null, onlyEnglish && english);
                }
            }
            catch (Exception ex) { js = Done(null, "", ex.Message, false); }
            finally { shot?.Dispose(); }
            if (tab.Core == core) try { await core.ExecuteScriptAsync(js); } catch { }
        }

        // ================================================================== save a whole AI chat

        void SaveChat()
        {
            var tab = Current;
            var core = tab?.Core;
            if (core == null || ChatExport.SiteOf(tab.Url) == null) return;
            if (chatBusy && (DateTime.Now - tab.ChatPendingAt).TotalSeconds < 90) return;
            chatBusy = true;
            tab.ChatPendingAt = DateTime.Now;
            chatBtn.Enabled = false;
            chatBtn.ToolTipText = "Reading the chat…";
            var guard = new System.Windows.Forms.Timer { Interval = 90000 };
            guard.Tick += (s, e) => { guard.Stop(); guard.Dispose(); if (chatBusy) ChatDone(); };
            guard.Start();
            try { _ = core.ExecuteScriptAsync(Scripts.ChatExport); } catch { ChatDone(); }
        }

        void ChatDone()
        {
            chatBusy = false;
            if (chatBtn == null) return;
            chatBtn.Enabled = true;
            chatBtn.ToolTipText = "Save this whole chat (PDF, web page, Markdown or text)";
        }

        async void OnChatExported(BrowserTab tab, string source, Dictionary<string, object> m)
        {
            if ((DateTime.Now - tab.ChatPendingAt).TotalSeconds > 90 || ChatExport.SiteOf(source) == null) return; // nobody asked
            tab.ChatPendingAt = DateTime.MinValue;
            ChatDone();
            string error = Str(m, "error");
            if (error != null || !(m.TryGetValue("data", out var d) && d is Dictionary<string, object> data))
            {
                Msg.Show(this, "Couldn't read this chat.\n\n" + (error ?? "No messages found."), "Save chat", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                string path = await ChatExport.SaveAsync(this, data);
                if (path == null) return;
                Downloads.AddSaved(path, tab.Url);
                ShowDownloadToast(Downloads.Items.FirstOrDefault());
            }
            catch (Exception ex) { Msg.Show(this, "Couldn't save the chat.\n\n" + ex.Message, "Save chat", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        // ================================================================== address bar suggestions

        SuggestPopup suggest;
        string typedText;
        bool suppressSuggest, lastKeyDeletes;
        int suggestGen;

        async void OnAddressTyped()
        {
            if (suppressSuggest || !address.Focused) return;
            addressEdited = true;
            string text = address.Text;
            typedText = text;
            int gen = ++suggestGen;
            if (string.IsNullOrWhiteSpace(text)) { HideSuggest(); return; }

            // complete the address inline, like Firefox ("goo" → "google.com/" with the added part selected)
            string completion = null;
            if (!lastKeyDeletes && address.SelectionStart == text.Length && address.SelectionLength == 0)
            {
                completion = Suggest.InlineCompletion(text);
                if (completion != null && completion.StartsWith(text.Trim(), StringComparison.OrdinalIgnoreCase) && text == text.TrimStart())
                {
                    suppressSuggest = true;
                    address.Text = text + completion.Substring(text.Length);
                    address.Select(text.Length, address.Text.Length - text.Length);
                    suppressSuggest = false;
                }
                else completion = null;
            }

            var rows = new List<Suggestion> { Suggest.Heuristic(text, completion) };
            foreach (var r in Suggest.Local(text, 5))
                if (!rows.Any(x => x.Target == r.Target)) rows.Add(r);
            ShowSuggest(rows, text);

            // the search engine's suggestions: not in private or Tor windows (what you type stays on this PC)
            if (isPrivate || !AppSettings.Current.SearchSuggestions) return;
            await Task.Delay(120);
            if (gen != suggestGen || !address.Focused) return;
            var remote = await Suggest.RemoteAsync(text);
            if (gen != suggestGen || !address.Focused || IsDisposed) return;
            foreach (var r in remote.Where(x => !x.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase)).Take(Math.Max(4, 10 - rows.Count)))
                rows.Add(Suggest.SearchRow(r));
            ShowSuggest(rows, text);
        }

        void ShowSuggest(List<Suggestion> rows, string text)
        {
            if (IsDisposed) return;
            if (suggest == null || suggest.IsDisposed)
            {
                var p = suggest = new SuggestPopup();
                p.Chosen += (row, newTab) => OpenSuggestion(row, newTab);
                p.Owner = this;
            }
            var box = navBar.Address;
            int keep = suggest.Visible ? suggest.Selected : -1;
            suggest.Selected = keep < rows.Count ? keep : -1;
            suggest.SetRows(rows, text, box.RectangleToScreen(box.ClientRectangle));
            if (!suggestWatched)
            {
                suggestWatched = true;
                var p = suggest;
                PopupGuard.WatchArea(() => p.Bounds, () => { bool open = !p.IsDisposed && p.Visible; if (!open) suggestWatched = false; return open; },
                    () => HideSuggest(), () => navBar.Address.RectangleToScreen(navBar.Address.ClientRectangle));
            }
        }
        bool suggestWatched;

        void HideSuggest()
        {
            suggestGen++;
            if (suggest != null && !suggest.IsDisposed && suggest.Visible) suggest.Hide();
        }

        void OpenSuggestion(Suggestion row, bool newTab)
        {
            HideSuggest();
            string url = row.Kind == "visit" ? NormalizeInput(row.Fill) ?? row.Target : row.Target;
            if (string.IsNullOrEmpty(url)) return;
            if (newTab) AddTab(url, true, tabStrip.Tabs.IndexOf(Current) + 1);
            else Navigate(url);
            Current?.View?.Focus();
        }

        /// <summary>Turns what was typed into a URL: web address, LAN address, file path or a search.</summary>
        static string NormalizeInput(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return null;
            if (Regex.IsMatch(t, @"^[a-zA-Z][a-zA-Z0-9+.-]*://") ||
                Regex.IsMatch(t, @"^(about|data|view-source|edge|chrome|mailto):", RegexOptions.IgnoreCase))
                return t;
            if (Regex.IsMatch(t, @"^[a-zA-Z]:\\") || t.StartsWith(@"\\"))
                return new Uri(t).AbsoluteUri;
            if (t.IndexOf(' ') < 0)
            {
                // localhost, IPs and bare host:port (home lab servers) -> http
                if (Regex.IsMatch(t, @"^(localhost|\d{1,3}(\.\d{1,3}){3}|\[[0-9a-fA-F:]+\])(:\d+)?([/?#].*)?$", RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(t, @"^[\w-]+:\d+([/?#].*)?$"))
                    return "http://" + t;
                if (Regex.IsMatch(t, @"^[^/\s]+\.[a-zA-Z]{2,}(:\d+)?([/?#].*)?$"))
                    return "https://" + t;
            }
            return string.Format(AppSettings.Current.SearchTemplate, Uri.EscapeDataString(t));
        }

        /// <summary>Chrome-style: hide https:// and a lone trailing slash; hide the New Tab page URL entirely.</summary>
        static string DisplayUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || AppEnv.IsNewTab(url) || url == "about:blank") return "";
            if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) url = url.Substring(8);
            if (url.EndsWith("/") && url.IndexOf('/') == url.Length - 1) url = url.Substring(0, url.Length - 1);
            return url;
        }

        static string TitleFromUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || AppEnv.IsNewTab(url)) return "New Tab";
            if (url.StartsWith(AppEnv.HistoryUrl, StringComparison.OrdinalIgnoreCase)) return "History";
            if (url.StartsWith(AppEnv.SettingsUrl, StringComparison.OrdinalIgnoreCase)) return "Settings";
            if (url.StartsWith(AppEnv.BookmarksUrl, StringComparison.OrdinalIgnoreCase)) return "Bookmarks";
            if (url.StartsWith(AppEnv.PasswordsUrl, StringComparison.OrdinalIgnoreCase)) return "Passwords";
            if (url.StartsWith(AppEnv.DownloadsUrl, StringComparison.OrdinalIgnoreCase)) return "Downloads";
            return Uri.TryCreate(url, UriKind.Absolute, out Uri u) && !string.IsNullOrEmpty(u.Host) ? u.Host : url;
        }

        void FocusAddress()
        {
            address.Focus();
            address.SelectAll();
        }

        void UpdateChrome()
        {
            UpdateAdButton();
            UpdateTranslateButton();
            UpdateChatButton();
            UpdateZoomBadge();
            if (IsDisposed) return;
            var t = Current;
            string url = t?.Url;
            if (!address.Focused) address.Text = DisplayUrl(url);
            else if (!addressEdited)
            {
                // the bar has the cursor (a new tab focuses it) but nothing was typed: still show where the page is going
                string full = string.IsNullOrEmpty(url) || AppEnv.IsNewTab(url) || url == "about:blank" ? "" : url;
                if (address.Text != full)
                {
                    suppressSuggest = true;
                    address.Text = full;
                    address.SelectionStart = address.Text.Length; // no highlight
                    suppressSuggest = false;
                }
            }
            navBar.Address.Glyph = string.IsNullOrEmpty(url) || AppEnv.IsNewTab(url) || url == "about:blank" ? "" // search
                                 : AppEnv.IsHome(url) ? ""                                                      // settings gear
                                 : url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? ""        // padlock
                                 : "";                                                                         // info
            navBar.Address.ShowLogo = AppEnv.IsHome(url) && !AppEnv.IsNewTab(url);
            bool canBookmark = Bookmarkable(url);
            navBar.Address.ShowStar = canBookmark;
            navBar.Address.Starred = canBookmark && Bookmarks.Find(url) != null;
            backBtn.Enabled = t?.Core?.CanGoBack ?? false;
            fwdBtn.Enabled = t?.Core?.CanGoForward ?? false;
            bool loading = t != null && t.Loading;
            reloadBtn.Text = loading ? "" : "";
            reloadBtn.ToolTipText = loading ? "Stop (Esc)" : "Reload (F5)";
            Text = (t != null && !string.IsNullOrEmpty(t.Title) ? t.Title + " - " : "") + AppEnv.AppName + (isPrivate ? " (Private)" : "");
            UpdateStoreButton();
        }

        // ================================================================== find on page

        void ShowFind()
        {
            if (Current?.Core == null) return;
            PositionOverlays();
            findBar.Visible = true;
            findBar.BringToFront();
            findBar.Box.Focus();
            findBar.Box.SelectAll();
            if (findBar.Box.Text.Length > 0) { findLast = ""; DoFind(findBar.Box.Text, false); }
        }

        void HideFind()
        {
            if (!findBar.Visible) return;
            findBar.Visible = false;
            findLast = "";
            var core = Current?.Core;
            if (core != null)
            {
                _ = core.ExecuteScriptAsync("window.getSelection && window.getSelection().removeAllRanges()");
                Current.View.Focus();
            }
        }

        async void DoFind(string text, bool backwards)
        {
            var core = Current?.Core;
            if (core == null) return;
            bool fresh = text != findLast;
            findLast = text;
            if (string.IsNullOrEmpty(text))
            {
                findBar.SetCount(0, 0);
                try { await core.ExecuteScriptAsync("window.getSelection().removeAllRanges()"); } catch { }
                return;
            }
            string js =
                "(function(){var t=" + new JavaScriptSerializer().Serialize(text) + ";" +
                (fresh ? "window.getSelection().removeAllRanges();" : "") +
                "var f=window.find(t,false," + (backwards ? "true" : "false") + ",true,false,false,false);" +
                "var n=0;try{var b=(document.body.innerText||'').toLowerCase(),q=t.toLowerCase(),i=0;" +
                "while((i=b.indexOf(q,i))!==-1){n++;i+=q.length;}}catch(e){}" +
                "return (f?1:0)+'|'+n;})()";
            try
            {
                string r = (await core.ExecuteScriptAsync(js)).Trim('"');
                var parts = r.Split('|');
                bool found = parts[0] == "1";
                int total = parts.Length > 1 && int.TryParse(parts[1], out int n) ? n : 0;
                if (!found) total = Math.Max(total, 0);
                if (!found || total == 0) findIndex = 0;
                else if (fresh) findIndex = 1;
                else findIndex = backwards ? (findIndex <= 1 ? total : findIndex - 1) : (findIndex >= total ? 1 : findIndex + 1);
                findTotal = found ? Math.Max(total, 1) : 0;
                findBar.SetCount(findIndex, findTotal);
            }
            catch { }
        }

        // ================================================================== password manager (web pages)

        AccountPicker picker;
        string[] pendingSave; // { url, user, password } waiting for Save / Never

        static string Str(Dictionary<string, object> m, string key) => m.ContainsKey(key) ? m[key] as string : null;

        static double Num(Dictionary<string, object> m, string key, double fallback = 0)
        {
            try { return m.ContainsKey(key) && m[key] != null ? Convert.ToDouble(m[key]) : fallback; } catch { return fallback; }
        }

        static List<string> Ids(Dictionary<string, object> m) =>
            m.ContainsKey("ids") && m["ids"] is object[] a ? a.Where(o => o != null).Select(o => o.ToString()).ToList() : new List<string>();

        /// <summary>Messages from ordinary websites: only the login helper script uses them.</summary>
        void HandleWebPageMessage(BrowserTab tab, string source, Dictionary<string, object> m)
        {
            switch (Str(m, "cmd"))
            {
                case "sw.link": // the link you just clicked (a new tab it opens is yours, not a pop-up)
                    tab.LastLinkHref = Str(m, "href");
                    tab.LastLinkAt = DateTime.Now;
                    return;
                case "adblock.hide":
                {
                    // only right after you chose "Block element…" (a page can't add rules by itself)
                    if ((DateTime.Now - tab.HidePickAt).TotalMinutes > 10) return;
                    tab.HidePickAt = DateTime.MinValue;
                    string site = AdBlock.SiteOf(tab.Url);
                    AdBlock.AddHideRule(site, Str(m, "selector"));
                    return;
                }
                case "tr.lang":
                    tab.PageLang = Str(m, "lang") ?? "";
                    if (tab == Current) UpdateTranslateButton();
                    return;
                case "tr.state":
                {
                    bool on = m.TryGetValue("on", out var ov) && ov is bool ob && ob;
                    if (on && !tab.TrAllowed) return; // only translations Swiftlet started (it unlocks Copy)
                    tab.TrOn = on;
                    tab.TrStickySite = on ? AdBlock.SiteOf(tab.Url) : null; // keep translating this site in this tab, like Chrome
                    if (tab == Current) UpdateTranslateButton();
                    return;
                }
                case "tr.req":
                    if (!isTor && tab.TrAllowed) OnTranslateRequest(tab, m);
                    return;
                case "tr.area":
                    if (!isTor && (DateTime.Now - tab.TrPickAt).TotalMinutes < 5 && m.TryGetValue("rect", out var ro) && ro is Dictionary<string, object> rect)
                    {
                        tab.TrPickAt = DateTime.MinValue;
                        TranslateRegion(tab, rect);
                    }
                    return;
                case "tr.copy":
                {
                    string text = Str(m, "text");
                    if ((tab.TrUi || tab.TrOn) && !string.IsNullOrEmpty(text) && text.Length < 2000000)
                        try { Clipboard.SetText(text); } catch { }
                    return;
                }
                case "tr.ocrlangs":
                    if (tab.TrUi) try { System.Diagnostics.Process.Start("ms-settings:regionlanguage"); } catch { }
                    return;
                case "chat.export":
                    OnChatExported(tab, source, m);
                    return;
                case "media.play":
                    // a tab started playing sound: pause everything playing in the other tabs
                    if (!AppSettings.Current.PauseOtherTabs) return;
                    foreach (var w in AllWindows)
                        foreach (var t in w.tabStrip.Tabs)
                            if (t != tab && t.Core != null)
                                try { _ = t.Core.ExecuteScriptAsync(YouTube.PauseAllScript); } catch { }
                    return;
                case "pw.focus":
                    {
                        if (tab != Current || tab.Core == null) return;
                        if ((DateTime.Now - filledAt).TotalMilliseconds < 800) return; // the fill itself moves the focus: don't pop up again
                        var creds = Vault.For(source);
                        if (creds.Count == 0) return;
                        double dpr = Num(m, "dpr", 1);
                        var pt = tab.View.PointToScreen(new Point((int)(Num(m, "x") * dpr), (int)(Num(m, "y") * dpr) + S(4)));
                        ShowPicker(tab, creds, pt);
                        break;
                    }
                case "pw.blur":
                    ClosePickerSoon();
                    break;
                case "pw.submit":
                    {
                        if (isPrivate || !AppSettings.Current.SavePasswords || Vault.IsNever(source)) return;
                        string pass = Str(m, "password");
                        if (string.IsNullOrEmpty(pass)) return;
                        tab.LoginUrl = source;
                        tab.LoginUser = Str(m, "username") ?? "";
                        tab.LoginPass = pass;
                        // Offer to save after the next page loads; single-page apps that don't navigate get it after 2.5 s.
                        var timer = new System.Windows.Forms.Timer { Interval = 2500 };
                        timer.Tick += (s, e) => { timer.Stop(); timer.Dispose(); OfferSave(tab); };
                        timer.Start();
                        break;
                    }
            }
        }

        void ShowPicker(BrowserTab tab, List<Credential> creds, Point screenPoint)
        {
            ClosePicker();
            picker = new AccountPicker(creds);
            var wa = Screen.FromPoint(screenPoint).WorkingArea;
            int x = Math.Max(wa.Left, Math.Min(screenPoint.X, wa.Right - picker.Width));
            int y = screenPoint.Y + picker.Height > wa.Bottom ? screenPoint.Y - picker.Height - S(40) : screenPoint.Y;
            picker.Location = new Point(x, y);
            picker.Picked += c => { ClosePicker(); filledAt = DateTime.Now; FillCredential(tab, c); };
            picker.ManageClicked += () => { ClosePicker(); OpenSingleton(AppEnv.PasswordsUrl); };
            picker.Show(this);
        }

        void ClosePicker()
        {
            if (picker == null) return;
            var p = picker;
            picker = null;
            p.Close();
            p.Dispose();
        }

        DateTime filledAt = DateTime.MinValue;

        void ClosePickerSoon()
        {
            // close the picker that's showing now: moving from the username to the password field shows a new
            // picker right after, and that one must stay (this used to close it, so a second click was needed)
            var which = picker;
            if (which == null) return;
            var t = new System.Windows.Forms.Timer { Interval = 300 };
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                if (picker == which && !which.IsDisposed && !which.Bounds.Contains(Cursor.Position)) ClosePicker();
            };
            t.Start();
        }

        async void FillCredential(BrowserTab tab, Credential c)
        {
            var core = tab.Core;
            if (core == null || Vault.SiteOf(core.Source) != Vault.SiteOf(c.Url)) return; // never fill into a different site
            var ser = new JavaScriptSerializer();
            try { await core.ExecuteScriptAsync("window.__swiftletFill && window.__swiftletFill(" + ser.Serialize(c.Username ?? "") + "," + ser.Serialize(c.Password ?? "") + ")"); }
            catch { }
        }

        void OfferSave(BrowserTab tab)
        {
            if (tab.Closed || tab.LoginPass == null) return;
            string url = tab.LoginUrl, user = tab.LoginUser, pass = tab.LoginPass;
            tab.LoginPass = null;
            string kind = Vault.Classify(url, user, pass);
            if (kind == "same") return;
            pendingSave = new[] { url, user, pass };
            string who = user.Length > 0 ? user + " on " : "";
            saveBar.SetMessage((kind == "update" ? "Update the saved password for " : "Save password for ") + who + Vault.SiteOf(url) + "?\n" +
                               "Passwords are encrypted and stay on this PC.", kind == "update");
            PositionOverlays();
            saveBar.Visible = true;
            saveBar.BringToFront();
        }

        void HideSaveBar()
        {
            saveBar.Visible = false;
            pendingSave = null;
        }

        void PositionOverlays()
        {
            int right = content.Width - S(20);
            findBar.Location = new Point(Math.Max(0, right - findBar.Width), 0);
            saveBar.Location = new Point(Math.Max(0, right - saveBar.Width), findBar.Visible ? findBar.Bottom + S(8) : S(8));
        }

        static void CopySecret(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try { Clipboard.SetText(text); } catch { return; }
            var t = new System.Windows.Forms.Timer { Interval = 30000 };
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                try { if (Clipboard.ContainsText() && Clipboard.GetText() == text) Clipboard.Clear(); } catch { }
            };
            t.Start();
        }

        // ================================================================== password & bookmark pages (swiftlet.home)

        static void PostPasswords(CoreWebView2 core)
        {
            var items = Vault.Data.Items.OrderBy(c => Vault.SiteOf(c.Url)).ThenBy(c => c.Username)
                .Select(c => new { id = c.Id, site = Vault.SiteOf(c.Url) ?? c.Url, url = c.Url, username = c.Username ?? "" }).ToList();
            Post(core, new { type = "pw.list", items, hasMaster = Vault.HasMaster });
        }

        static Dictionary<string, object> NodeJson(Bookmark n)
        {
            var d = new Dictionary<string, object> { ["id"] = n.Id, ["title"] = n.Title ?? n.Url ?? "" };
            if (n.IsFolder) d["children"] = n.Children.Select(NodeJson).ToList();
            else
            {
                d["url"] = n.Url;
                d["icon"] = !string.IsNullOrEmpty(n.Icon) ? "data:image/png;base64," + n.Icon : Favicons.PageUrl(n.Url);
            }
            return d;
        }

        static void PostBookmarks(CoreWebView2 core) => Post(core, new { type = "bm", root = NodeJson(Bookmarks.Root) });

        /// <summary>Sends fresh data to every open Swiftlet page whose address starts with pageUrl.</summary>
        void RefreshPages(string pageUrl, Action<CoreWebView2> post)
        {
            foreach (var t in tabStrip.Tabs.Where(x => x.Core != null && (x.Url ?? "").StartsWith(pageUrl, StringComparison.OrdinalIgnoreCase)))
                post(t.Core);
        }

        void PageStatus(CoreWebView2 page, string msg)
        {
            if (page != null) { Post(page, new { type = "pw.status", status = msg }); Post(page, new { type = "import.done", status = msg }); }
            else Msg.Show(this, msg, AppEnv.AppName);
        }

        void ImportPasswordsCsv(CoreWebView2 page)
        {
            using (var dlg = new OpenFileDialog { Filter = "Password export (*.csv)|*.csv", Title = "Import passwords from a CSV file" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    int n = Vault.ImportCsv(dlg.FileName);
                    PageStatus(page, "Imported " + n + " passwords.");
                    if (Msg.Show(this, "Imported " + n + " passwords into Swiftlet.\n\nThe CSV file contains your passwords in plain text. Delete it now?",
                            AppEnv.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        File.Delete(dlg.FileName);
                }
                catch (Exception ex) { PageStatus(page, "Couldn't import that file: " + ex.Message); }
            }
        }

        void ExportPasswordsCsv(CoreWebView2 page)
        {
            if (Vault.Data.Items.Count == 0) { PageStatus(page, "There are no saved passwords to export."); return; }
            if (!Vault.EnsureUnlocked(this, "Enter your master password to export your passwords.")) return;
            if (Msg.Show(this, "The exported file is NOT encrypted: anyone who opens it can read your passwords.\n\n" +
                    "Import it where you need it, then delete it.", "Export passwords", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "Swiftlet Passwords.csv", Title = "Export passwords" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { Vault.ExportCsv(dlg.FileName); PageStatus(page, "Exported " + Vault.Data.Items.Count + " passwords."); }
                catch (Exception ex) { PageStatus(page, "Couldn't export: " + ex.Message); }
            }
        }

        void ExportHistoryCsv(CoreWebView2 page)
        {
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "Swiftlet History.csv", Title = "Export history" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try { Importer.ExportHistoryCsv(dlg.FileName); PageStatus(page, "Exported " + History.All.Count + " history entries."); }
                catch (Exception ex) { PageStatus(page, "Couldn't export: " + ex.Message); }
            }
        }

        void ChangeMasterPassword(CoreWebView2 page)
        {
            if (Vault.HasMaster)
            {
                Vault.Lock();
                if (!Vault.EnsureUnlocked(this, "Enter your current master password.")) return;
            }
            var pw = PasswordPrompt.Create(this);
            if (pw == null) return;
            Vault.SetMaster(pw);
            PageStatus(page, "Master password saved.");
        }

        /// <summary>Commands from Swiftlet's Bookmarks and Passwords pages. Returns false if not handled.</summary>
        bool HandleManagerCommand(CoreWebView2 core, string cmd, Dictionary<string, object> m)
        {
            switch (cmd)
            {
                // ---- bookmark manager
                case "bm.get": PostBookmarks(core); return true;
                case "bm.move":
                    Bookmarks.Move(Ids(m), Str(m, "target"), Str(m, "before"), Str(m, "after"));
                    return true;
                case "bm.delete": Bookmarks.Delete(Ids(m)); return true;
                case "bar.toggle":
                    AppSettings.Current.ShowBookmarksBar = m.ContainsKey("on") && m["on"] is bool on && on;
                    AppSettings.Save();
                    return true;
                case "bar.allbutton":
                    AppSettings.Current.ShowAllBookmarksButton = m.ContainsKey("on") && m["on"] is bool on2 && on2;
                    AppSettings.Save();
                    return true;
                case "bm.update": Bookmarks.Update(Str(m, "id"), Str(m, "title"), Str(m, "url")); return true;
                case "bm.folder.create": Bookmarks.CreateFolder(Bookmarks.ById(Str(m, "parent")) ?? Bookmarks.Root, Str(m, "name")); return true;

                // ---- password manager
                case "pw.list": PostPasswords(core); return true;
                case "pw.reveal":
                    {
                        var c = Vault.ById(Str(m, "id"));
                        if (c != null && Vault.EnsureUnlocked(this, "Enter your master password to show this password."))
                            Post(core, new { type = "pw.revealed", id = c.Id, password = c.Password });
                        return true;
                    }
                case "pw.copy":
                    {
                        var c = Vault.ById(Str(m, "id"));
                        if (c == null) return true;
                        if (Str(m, "field") == "username") { try { Clipboard.SetText(string.IsNullOrEmpty(c.Username) ? " " : c.Username); } catch { } PageStatus(core, "Username copied."); }
                        else if (Vault.EnsureUnlocked(this, "Enter your master password to copy this password."))
                        { CopySecret(c.Password); PageStatus(core, "Password copied. It's cleared from the clipboard in 30 seconds."); }
                        return true;
                    }
                case "pw.add":
                    {
                        string url = Str(m, "url"), pass = Str(m, "password");
                        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrEmpty(pass) || Vault.SiteOf(url) == null) { PageStatus(core, "Enter a website and a password."); return true; }
                        Vault.Upsert(url, Str(m, "username") ?? "", pass);
                        PageStatus(core, "Password saved.");
                        return true;
                    }
                case "pw.update":
                    {
                        if (!Vault.EnsureUnlocked(this, "Enter your master password to edit this password.")) return true;
                        Vault.Edit(Str(m, "id"), Str(m, "url"), Str(m, "username"), Str(m, "password"));
                        PageStatus(core, "Password updated.");
                        return true;
                    }
                case "pw.delete": Vault.Delete(Ids(m)); return true;
                case "pw.import": ImportPasswordsCsv(core); return true;
                case "pw.export": ExportPasswordsCsv(core); return true;
                case "pw.lock": Vault.Lock(); return true;
                case "pw.master": ChangeMasterPassword(core); return true;

                // ---- history import / export
                case "import.history":
                    {
                        string msg;
                        int id = m.ContainsKey("id") ? Convert.ToInt32(m["id"]) : -1;
                        if (id < 0 || id >= Importer.Sources.Count) msg = "That browser wasn't found.";
                        else
                        {
                            var src = Importer.Sources[id];
                            try { msg = "Imported " + Importer.ImportHistory(src) + " history entries from " + src.Name + "."; }
                            catch (Exception ex) { msg = "Couldn't import history from " + src.Name + ": " + ex.Message; }
                        }
                        Post(core, new { type = "import.done", status = msg });
                        return true;
                    }
                case "history.export": ExportHistoryCsv(core); return true;
            }
            return false;
        }

        void OnVaultChanged()
        {
            if (IsDisposed) return;
            RefreshPages(AppEnv.PasswordsUrl, PostPasswords);
        }

        void OnFaviconsUpdated()
        {
            if (IsDisposed) return;
            FillBookmarkBar();
            RefreshPages(AppEnv.BookmarksUrl, PostBookmarks);
        }

        // ================================================================== built-in pages (swiftlet.home)

        static string ToJson(object o) => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o);

        static void Post(CoreWebView2 core, object message)
        {
            try { core.PostWebMessageAsJson(ToJson(message)); } catch { }
        }

        static void PostInit(CoreWebView2 core)
        {
            var st = AppSettings.Current;
            string engine = "";
            try { engine = core.Environment.BrowserVersionString; } catch { }
            Post(core, new
            {
                type = "init",
                dark = Theme.IsDark,
                searchUrl = st.SearchTemplate,
                searchName = st.SearchName,
                settings = st,
                version = Updater.CurrentVersion.ToString(),
                engine,
                dataDir = AppEnv.DataDir,
                defaultRepo = AppEnv.DefaultUpdateRepo,
                installed = Updater.IsInstalled,
                restartNeeded = AppEnv.WantForceDark != AppEnv.ForceDarkActive,
                backupFolder = Backup.Folder,
                canRestore = CanRestoreLastSession,
                downloadFolder = Downloads.Folder,
                vt = new { hasKey = VirusTotal.HasKey },
                adblock = new
                {
                    status = AdBlock.Status, domains = AdBlock.DomainCount, blocked = AdBlock.TotalBlocked,
                    updated = AdBlock.LastUpdate == DateTime.MinValue ? "never" : AdBlock.LastUpdate.ToString("d MMM yyyy, h:mm tt"),
                    allow = AppSettings.Current.AdBlockAllowSites ?? new List<string>(),
                    hidden = AdBlock.HiddenCount
                },
                tor = new { status = TorService.Status, ready = TorService.Ready, installed = TorService.Installed, progress = TorService.Progress }
            });
        }

        static void PostHistory(CoreWebView2 core)
        {
            var items = History.All.AsEnumerable().Reverse()
                .Select(h => new { url = h.Url, title = h.Title, time = h.Time }).ToList();
            Post(core, new { type = "history", items });
        }

        async void OnPageMessage(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs e)
        {
            Dictionary<string, object> m;
            try { m = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(e.WebMessageAsJson) as Dictionary<string, object>; } // a saved chat can be several MB
            catch { return; }
            var core = tab.Core;
            if (m == null || core == null || !m.ContainsKey("cmd")) return;
            // Websites can only use the login helper; everything else is for Swiftlet's own pages.
            if (!AppEnv.IsHome(e.Source)) { HandleWebPageMessage(tab, e.Source, m); return; }
            if (HandleManagerCommand(core, m["cmd"] as string, m)) return;

            string cmd = m["cmd"] as string;
            switch (cmd)
            {
                case "init":
                    PostInit(core);
                    break;
                case "sites.get":
                    await PostSites(core);
                    break;
                case "sites.set":
                    try { await SitePermissions.SetAsync(core.Profile, Str(m, "origin"), Str(m, "kind"), SitePermissions.Parse(Str(m, "state"))); } catch { }
                    await PostSites(core);
                    break;
                case "sites.reset":
                    try
                    {
                        string origin = Str(m, "origin");
                        foreach (var kv in await SitePermissions.ForAsync(core.Profile, origin))
                            await SitePermissions.SetAsync(core.Profile, origin, kv.Key, CoreWebView2PermissionState.Default);
                    }
                    catch { }
                    await PostSites(core);
                    break;
                case "history.get":
                    PostHistory(core);
                    break;
                case "history.delete":
                    if (m.ContainsKey("times") && m["times"] is object[] times)
                        History.Delete(times.Select(o => Convert.ToInt64(o)));
                    break;
                case "settings.set":
                    if (m.ContainsKey("settings")) SaveSettingsFromPage(m["settings"]);
                    break;
                case "update.check":
                    await CheckForUpdatesAsync(false, core);
                    break;
                case "restart":
                    Updater.Restart();
                    break;
                case "private":
                    OpenWindow(null, true);
                    break;
                case "import.wizard":
                    ImportWizard.ShowSingle(this);
                    break;
                case "openData":
                    OpenFolder(AppEnv.DataDir);
                    break;
                case "backup.now":
                    Post(core, new { type = "backup.status", status = "Backing up…" });
                    Post(core, new { type = "backup.status", status = await Backup.RunAsync("manual"), last = AppSettings.Current.LastBackup });
                    break;
                case "backup.open":
                    try { Directory.CreateDirectory(Backup.Folder); OpenFolder(Backup.Folder); } catch { }
                    break;
                case "backup.folder":
                    using (var dlg = new FolderBrowserDialog { Description = "Where should Swiftlet keep its backups?", SelectedPath = Backup.Folder, ShowNewFolderButton = true })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            AppSettings.Current.BackupFolder = string.Equals(dlg.SelectedPath, Backup.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? "" : dlg.SelectedPath;
                            AppSettings.Save();
                        }
                    }
                    break;
                case "dl.list": PostDownloads(core); break;
                case "dl.open": case "dl.show": case "dl.pause": case "dl.resume": case "dl.cancel": case "dl.remove": case "dl.retry":
                case "dl.scan": case "dl.confirm": case "dl.report":
                {
                    var d = Downloads.Find(Str(m, "id"));
                    if (d == null) break;
                    if (cmd == "dl.open") Downloads.Open(d);
                    else if (cmd == "dl.show") Downloads.ShowInFolder(d);
                    else if (cmd == "dl.pause") Downloads.Pause(d);
                    else if (cmd == "dl.resume") Downloads.Resume(d);
                    else if (cmd == "dl.cancel") Downloads.Cancel(d);
                    else if (cmd == "dl.remove") Downloads.Remove(d);
                    else if (cmd == "dl.scan") { if (VirusTotal.HasKey) VirusTotal.Scan(d); else OpenSingleton(AppEnv.SettingsUrl + "#virustotal"); }
                    else if (cmd == "dl.confirm") Downloads.Confirm(d);
                    else if (cmd == "dl.report") { if (!string.IsNullOrEmpty(d.VtLink)) AddTab(d.VtLink, true); }
                    else RetryDownload(d);
                    break;
                }
                case "dl.clear": Downloads.ClearFinished(); break;
                case "dl.folder":
                    try { Directory.CreateDirectory(Downloads.Folder); OpenFolder(Downloads.Folder); } catch { }
                    break;
                case "dl.chooseFolder":
                    using (var dlg = new FolderBrowserDialog { Description = "Where should downloads be saved?", SelectedPath = Downloads.Folder, ShowNewFolderButton = true })
                    {
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            AppSettings.Current.DownloadFolder = string.Equals(dlg.SelectedPath, Downloads.DefaultFolder, StringComparison.OrdinalIgnoreCase) ? "" : dlg.SelectedPath;
                            AppSettings.Save();
                        }
                    }
                    break;
                case "adblock.update": _ = AdBlock.UpdateAsync(); break;
                case "adblock.hide.clear": AppSettings.Current.AdBlockHidden = new Dictionary<string, List<string>>(); AppSettings.Save(); break;
                case "adblock.allow.remove": AdBlock.SetAllowed(Str(m, "site"), false); break;
                case "tor.open": OpenTorWindow(); break;
                case "tor.stop": TorService.Stop(); OnAdBlockChanged(); break;
                case "tor.newid": _ = TorService.NewIdentityAsync(); break;
                case "vt.key":
                    try { VirusTotal.SetKey(Str(m, "key")); } catch { }
                    if (VirusTotal.HasKey && !AppSettings.Current.VtEnabled) AppSettings.Current.VtEnabled = true;
                    AppSettings.Save();
                    break;
                case "vt.join": AddTab("https://www.virustotal.com/gui/join-us", true); break;
                case "suggest":
                {
                    string q = Str(m, "q") ?? "";
                    var list = new List<Suggestion>();
                    if (q.Trim().Length > 0)
                    {
                        list.Add(Suggest.Heuristic(q, null));
                        list.AddRange(Suggest.Local(q, 3).Where(x => !list.Any(y => y.Target == x.Target)));
                        if (!isPrivate && AppSettings.Current.SearchSuggestions)
                            list.AddRange((await Suggest.RemoteAsync(q)).Where(x => !x.Equals(q.Trim(), StringComparison.OrdinalIgnoreCase)).Take(6).Select(Suggest.SearchRow));
                    }
                    Post(core, new
                    {
                        type = "suggest", q,
                        items = list.Select(x => new
                        {
                            kind = x.Kind, title = x.Title, detail = x.Detail, fill = x.Fill,
                            url = x.Kind == "visit" ? NormalizeInput(x.Fill) ?? x.Target : x.Target,
                            icon = x.Kind == "history" || x.Kind == "bookmark" ? Favicons.PageUrl(x.Target) : null
                        }).ToList()
                    });
                    break;
                }
                case "session.restore":
                    RestoreLastSession();
                    break;
                case "backup.restore":
                    RestoreFromBackup(core);
                    break;
                case "import.list":
                    var sources = Importer.Detect();
                    Post(core, new { type = "import.sources", items = sources.Select((x, i) => new { id = i, name = x.Name }).ToList() });
                    break;
                case "import.run":
                    {
                        string msg;
                        int id = m.ContainsKey("id") ? Convert.ToInt32(m["id"]) : -1;
                        if (id < 0 || id >= Importer.Sources.Count) msg = "That browser wasn't found.";
                        else
                        {
                            var src = Importer.Sources[id];
                            try { msg = "Imported " + Importer.Import(src) + " new bookmarks from " + src.Name + "."; }
                            catch (Exception ex) { msg = "Couldn't import from " + src.Name + ": " + ex.Message; }
                        }
                        Post(core, new { type = "import.done", status = msg });
                    }
                    break;
                case "import.html":
                    ImportHtmlFile(core);
                    break;
                case "export.html":
                    ExportHtmlFile(core);
                    break;
                case "clearData":
                    await ClearDataAsync(m.ContainsKey("what") ? m["what"] as string : "browsing");
                    if (tab.Core != null && (tab.Url ?? "").StartsWith(AppEnv.HistoryUrl, StringComparison.OrdinalIgnoreCase))
                        PostHistory(tab.Core);
                    break;
            }
        }

        void RestoreFromBackup(CoreWebView2 page)
        {
            string file;
            using (var dlg = new OpenFileDialog
            {
                Filter = "Swiftlet backup (*.zip)|*.zip", Title = "Restore from backup",
                InitialDirectory = Directory.Exists(Backup.Folder) ? Backup.Folder : AppEnv.DataDir
            })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                file = dlg.FileName;
            }
            Backup.Info info;
            try { info = Backup.ReadInfo(file); }
            catch (Exception ex)
            {
                Msg.Show(this, "Couldn't open that backup.\n\n" + ex.Message, AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (info.Items.Count == 0) { Msg.Show(this, "That backup is empty.", AppEnv.AppName); return; }
            List<string> chosen;
            using (var d = new RestoreDialog(info, !info.Items.Contains("passwords") || Backup.PasswordsReadable(file)))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                chosen = d.Chosen;
            }
            if (chosen.Count == 0) return;
            try
            {
                History.Flush();
                Backup.Create(Backup.AllItems, "before-restore");
                Backup.StageRestore(file, chosen);
            }
            catch (Exception ex)
            {
                Msg.Show(this, "Couldn't restore.\n\n" + ex.Message, AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Updater.Restart();
        }

        static void SaveSettingsFromPage(object raw)
        {
            try
            {
                var incoming = new JavaScriptSerializer().ConvertToType<AppSettings>(raw);
                if (incoming == null) return;
                incoming.LastUpdateCheck = AppSettings.Current.LastUpdateCheck;
                incoming.LastBackup = AppSettings.Current.LastBackup;
                incoming.LastBackupStatus = AppSettings.Current.LastBackupStatus;
                if (incoming.BackupIntervalHours < 1) incoming.BackupIntervalHours = 24;
                if (incoming.BackupKeep < 1) incoming.BackupKeep = 10;
                if (incoming.SleepTabsAfter < 0) incoming.SleepTabsAfter = 0;
                AppSettings.Current = incoming;
                Theme.Apply(incoming.Theme);
                AppSettings.Save(); // raises Changed -> every window re-applies
            }
            catch { }
        }

        // ================================================================== settings & theme

        async void RegisterYouTubeScript(BrowserTab tab)
        {
            var core = tab.Core;
            if (core == null) return;
            try
            {
                // ad blocker: request filter only while it's on (so it costs nothing when off)
                bool want = AppSettings.Current.AdBlockEnabled;
                if (want != tab.AdFilterOn)
                    foreach (var kind in AdRequestKinds)
                    {
                        if (want) core.AddWebResourceRequestedFilter("*", kind);
                        else core.RemoveWebResourceRequestedFilter("*", kind);
                    }
                tab.AdFilterOn = want;
                // Settings can change again before this finishes. Each run takes the old scripts off first, and a run
                // that's been overtaken takes its own back off: before, two quick changes left an extra copy of the
                // ad and YouTube scripts in the tab for good, and every page then ran them twice, three times…
                int run = ++tab.ScriptRun;
                string oldAd = tab.AdScriptId, oldYt = tab.YtScriptId;
                tab.AdScriptId = tab.YtScriptId = null;
                if (oldAd != null) core.RemoveScriptToExecuteOnDocumentCreated(oldAd);
                if (oldYt != null) core.RemoveScriptToExecuteOnDocumentCreated(oldYt);
                string ad = await core.AddScriptToExecuteOnDocumentCreatedAsync(AdBlock.Script());
                if (run != tab.ScriptRun || tab.Closed) { try { core.RemoveScriptToExecuteOnDocumentCreated(ad); } catch { } return; }
                tab.AdScriptId = ad;
                string yt = await core.AddScriptToExecuteOnDocumentCreatedAsync(YouTube.Script());
                if (run != tab.ScriptRun || tab.Closed) { try { core.RemoveScriptToExecuteOnDocumentCreated(yt); } catch { } return; }
                tab.YtScriptId = yt;
                if ((core.Source ?? "").IndexOf("youtube", StringComparison.OrdinalIgnoreCase) >= 0)
                    await core.ExecuteScriptAsync(YouTube.UpdateScript());
            }
            catch { }
        }

        // ================================================================== ad blocker

        // The kinds of requests ads and trackers use. Video and audio pieces, fonts, subtitles and app manifests
        // are left alone: a page can make hundreds of those, and each one checked would wait for this window.
        static readonly CoreWebView2WebResourceContext[] AdRequestKinds =
        {
            CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceContext.Script, CoreWebView2WebResourceContext.Image,
            CoreWebView2WebResourceContext.XmlHttpRequest, CoreWebView2WebResourceContext.Fetch, CoreWebView2WebResourceContext.Ping,
            CoreWebView2WebResourceContext.Stylesheet, CoreWebView2WebResourceContext.Other,
        };

        void OnResourceRequested(BrowserTab tab, CoreWebView2WebResourceRequestedEventArgs e)
        {
            if (!tab.AdFilterOn || tab.Env == null || tab.AdSite == null) return;
            string uri = e.Request.Uri;
            if (e.ResourceContext == CoreWebView2WebResourceContext.Document && uri == tab.MainNavUri) return; // the page itself
            // cheapest checks first: most requests aren't ads, so the allow list is only looked at before blocking
            string host = AdBlock.HostOf(uri);
            if (host == null) return;
            string site = tab.AdSite;
            if (host == site || (host.Length > site.Length && host.EndsWith(site, StringComparison.Ordinal) && host[host.Length - site.Length - 1] == '.')) return; // the site's own servers
            if (!AdBlock.IsBlocked(host) || AdBlock.AllowedOn(site)) return;
            try { e.Response = tab.Env.CreateWebResourceResponse(null, 403, "Blocked by Swiftlet", ""); } catch { return; }
            tab.AdsBlocked++;
            AdBlock.TotalBlocked++;
        }

        ToolStripDropDownButton adBtn;

        void BuildAdMenu()
        {
            var m = adBtn.DropDownItems;
            m.Clear();
            var tab = Current;
            string site = tab?.AdSite;
            var head = new ToolStripMenuItem("Ad blocker") { Enabled = false, Font = new Font("Segoe UI Semibold", 9f) };
            m.Add(head);
            int n = tab?.AdsBlocked ?? 0;
            m.Add(new ToolStripMenuItem(n == 0 ? "Nothing blocked on this page" : n + (n == 1 ? " ad or tracker" : " ads and trackers") + " blocked on this page") { Enabled = false });
            if (site != null && !AppEnv.IsHome(tab?.Url))
            {
                bool on = !AdBlock.AllowedOn(site);
                var toggle = Item((on ? "Allow ads on " : "Block ads on ") + site, null, (s, e) =>
                {
                    AdBlock.SetAllowed(site, on);
                    Current?.Core?.Reload();
                });
                m.Add(toggle);
            }
            m.Add(new ToolStripSeparator());
            m.Add(Item("Ad blocker settings", null, (s, e) => OpenSingleton(AppEnv.SettingsUrl + "#adblock")));
        }

        void UpdateAdButton()
        {
            if (adBtn == null) return;
            bool show = AppSettings.Current.AdBlockEnabled;
            if (adBtn.Visible != show) adBtn.Visible = show;
            var site = Current?.AdSite;
            var color = site != null && !AppEnv.IsHome(Current?.Url) && AdBlock.AllowedOn(site) ? Theme.TextFaint : Theme.Accent;
            if (adBtn.ForeColor != color) adBtn.ForeColor = color;
        }

        void OnAdBlockChanged()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke((Action)OnAdBlockChanged); return; }
            foreach (var t in tabStrip.Tabs.Where(x => x.Core != null && (x.Url ?? "").StartsWith(AppEnv.SettingsUrl, StringComparison.OrdinalIgnoreCase)))
                PostInit(t.Core);
        }

        void OnSettingsChanged()
        {
            if (IsDisposed) return;
            Diag.Note("settings changed");
            Theme.Apply(AppSettings.Current.Theme);
            ApplyTheme();
            ApplySettingsToUi();
            UpdateTranslateButton();
            UpdateChatButton();
            foreach (var t in tabStrip.Tabs.Where(x => x.Core != null))
            {
                ApplyCoreSettings(t.Core);
                RegisterYouTubeScript(t); // YouTube tools pick up changed settings right away
                if (AppEnv.IsHome(t.Url)) PostInit(t.Core); // refresh New Tab / Settings / History pages
            }
        }

        void ApplySettingsToUi()
        {
            bookmarkBar.Visible = AppSettings.Current.ShowBookmarksBar && !fullscreen;
            bool wantAll = AppSettings.Current.ShowAllBookmarksButton && Bookmarks.Root.Children.Count > 0;
            if (allBookmarksBtn != null && allBookmarksBtn.Available != wantAll) { allBookmarksBtn.Available = wantAll; FitBookmarkBar(); }
            navBar.Address.Placeholder = "Search " + AppSettings.Current.SearchName + " or type a URL";
        }

        void ApplyTheme()
        {
            BackColor = Theme.Frame;
            content.BackColor = Theme.Toolbar;
            navBar.ApplyTheme();
            bookmarkBar.BackColor = Theme.Toolbar;
            storeBtn.BackColor = updateBtn.BackColor = Theme.Accent;
            privateLabel.ForeColor = Theme.Accent;
            findBar.ApplyTheme();
            saveBar.ApplyTheme();
            foreach (var t in tabStrip.Tabs.Where(x => x.View != null)) t.View.DefaultBackgroundColor = Theme.Toolbar;
            Theme.ApplyWindowFrame(this);
            tabStrip.Invalidate();
            Invalidate(true);
        }

        // ================================================================== updates

        async Task CheckForUpdatesAsync(bool silent, CoreWebView2 page = null)
        {
            var st = AppSettings.Current;
            if (string.IsNullOrWhiteSpace(st.EffectiveUpdateRepo))
            {
                if (page != null) Post(page, new { type = "update", status = "Enter the GitHub repository above first." });
                else if (!silent) OpenSingleton(AppEnv.SettingsUrl + "#updates");
                return;
            }
            try
            {
                var rel = await Updater.CheckAsync(st.EffectiveUpdateRepo);
                st.LastUpdateCheck = DateTime.UtcNow.Ticks;
                AppSettings.Save(false);
                if (rel == null)
                {
                    string msg = "Swiftlet is up to date (version " + Updater.CurrentVersion + ").";
                    if (page != null) Post(page, new { type = "update", status = msg });
                    else if (!silent) Msg.Show(this, msg, AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                pendingRelease = rel;
                foreach (var w in AllWindows) w.updateBtn.Visible = true;
                if (page != null) Post(page, new { type = "update", status = "Version " + rel.Version + " is available. Click Update in the toolbar to install it." });
                else if (!silent) PromptInstall();
            }
            catch (Exception ex)
            {
                if (page != null) Post(page, new { type = "update", status = "Couldn't check for updates: " + ex.Message });
                else if (!silent) Msg.Show(this, "Couldn't check for updates.\n\n" + ex.Message, AppEnv.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        async void PromptInstall()
        {
            var rel = pendingRelease;
            if (rel == null) return;
            if (Msg.Show(this,
                    "Swiftlet " + rel.Version + " is available (you have " + Updater.CurrentVersion + ").\n\nInstall it now? Swiftlet will close and reopen with your tabs.",
                    "Update Swiftlet", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            try
            {
                updateBtn.Text = "Updating…";
                await Updater.InstallAsync(rel);
            }
            catch (Exception ex)
            {
                updateBtn.Text = "Update";
                Msg.Show(this, "The update failed.\n\n" + ex.Message, AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ================================================================== custom title bar

        const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84;
        const int HTCLIENT = 1, HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

        bool CustomFrame => FormBorderStyle == FormBorderStyle.Sizable;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Ask Windows to recalculate the frame so our WM_NCCALCSIZE (no caption) takes effect.
            SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0002 | 0x0001 | 0x0004 | 0x0020); // NOMOVE|NOSIZE|NOZORDER|FRAMECHANGED
            Theme.ApplyWindowFrame(this);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0216 /* WM_MOVING */ && movingByTab) UpdateMergeHint();
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero && CustomFrame)
            {
                // First RECT of NCCALCSIZE_PARAMS is the proposed window rect; keep its top so no caption is drawn.
                var before = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                base.WndProc(ref m);
                var after = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                after.Top = before.Top;
                if (WindowState == FormWindowState.Maximized)
                    after.Top += GetSystemMetrics(33 /*SM_CYFRAME*/) + GetSystemMetrics(92 /*SM_CXPADDEDBORDER*/);
                Marshal.StructureToPtr(after, m.LParam, false);
                m.Result = IntPtr.Zero;
                return;
            }

            base.WndProc(ref m);

            if (m.Msg == WM_NCHITTEST && m.Result == (IntPtr)HTCLIENT && CustomFrame)
            {
                long lp = m.LParam.ToInt64();
                var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                if (WindowState != FormWindowState.Maximized && p.Y < S(5))
                    m.Result = (IntPtr)(p.X < S(10) ? HTTOPLEFT : p.X > Width - S(10) ? HTTOPRIGHT : HTTOP);
                else if (tabStrip.Visible && p.Y < tabStrip.Bottom)
                    m.Result = (IntPtr)HTCAPTION; // empty tab-strip space drags the window
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            tabStrip.Invalidate(); // maximize/restore glyph
        }

        // ================================================================== keyboard

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (HandleShortcut(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        bool HandleShortcut(Keys k)
        {
            switch (k)
            {
                case Keys.Control | Keys.T: NewTab(); return true;
                case Keys.Control | Keys.N: OpenWindow(null, false); return true;
                case Keys.Control | Keys.Shift | Keys.N: OpenWindow(null, true); return true;
                case Keys.Control | Keys.Shift | Keys.U: OpenTorWindow(); return true;
                case Keys.Control | Keys.W:
                case Keys.Control | Keys.F4: CloseTab(Current); return true;
                case Keys.Control | Keys.Shift | Keys.T: ReopenClosedTab(); return true;
                case Keys.Control | Keys.L:
                case Keys.Alt | Keys.D:
                case Keys.F6: FocusAddress(); return true;
                case Keys.F5:
                case Keys.Control | Keys.R: Current?.Core?.Reload(); return true;
                case Keys.Alt | Keys.Left: Current?.Core?.GoBack(); return true;
                case Keys.Alt | Keys.Right: Current?.Core?.GoForward(); return true;
                case Keys.Alt | Keys.Home: Navigate(AppSettings.Current.HomeUrl); return true;
                case Keys.Control | Keys.Tab:
                case Keys.Control | Keys.PageDown: CycleTab(1); return true;
                case Keys.Control | Keys.Shift | Keys.Tab:
                case Keys.Control | Keys.PageUp: CycleTab(-1); return true;
                case Keys.F11: SetFullscreen(!fullscreen); return true;
                case Keys.Control | Keys.J: OpenSingleton(AppEnv.DownloadsUrl); return true;
                case Keys.Control | Keys.U:
                    if (Current?.Url != null && Current.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) AddTab("view-source:" + Current.Url, true, tabStrip.Tabs.IndexOf(Current) + 1);
                    return true;
                case Keys.Control | Keys.Shift | Keys.Delete: OpenSingleton(AppEnv.SettingsUrl + "#privacy"); return true;
                case Keys.Control | Keys.Shift | Keys.W: Close(); return true;
                case Keys.Control | Keys.P: try { Current?.Core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); } catch { } return true;
                case Keys.Control | Keys.Oemplus:
                case Keys.Control | Keys.Add: StepZoom(1); return true;
                case Keys.Control | Keys.OemMinus:
                case Keys.Control | Keys.Subtract: StepZoom(-1); return true;
                case Keys.Control | Keys.D0:
                case Keys.Control | Keys.NumPad0: StepZoom(0); return true;
                case Keys.Escape when fullscreen && !(Current?.Core?.ContainsFullScreenElement ?? false): SetFullscreen(false); return true;
                case Keys.Control | Keys.D: ToggleBookmark(); return true;
                case Keys.Control | Keys.Shift | Keys.B: ToggleBookmarkBar(); return true;
                case Keys.Control | Keys.H: OpenSingleton(AppEnv.HistoryUrl); return true;
                case Keys.Control | Keys.Shift | Keys.O: OpenSingleton(AppEnv.BookmarksUrl); return true;
                case Keys.Control | Keys.F: ShowFind(); return true;
                case Keys.F3: if (findBar.Visible) DoFind(findBar.Box.Text, false); else ShowFind(); return true;
                case Keys.Shift | Keys.F3: if (findBar.Visible) DoFind(findBar.Box.Text, true); else ShowFind(); return true;
            }
            // Ctrl+1..8 = that tab, Ctrl+9 = last tab
            if ((k & Keys.Modifiers) == Keys.Control)
            {
                Keys code = k & Keys.KeyCode;
                if (code >= Keys.D1 && code <= Keys.D9 && tabStrip.Tabs.Count > 0)
                {
                    int n = code - Keys.D1;
                    SelectTab(code == Keys.D9 ? tabStrip.Tabs[tabStrip.Tabs.Count - 1] : tabStrip.Tabs[Math.Min(n, tabStrip.Tabs.Count - 1)]);
                    return true;
                }
            }
            return false;
        }

        void SetFullscreen(bool on)
        {
            if (on == fullscreen) return;
            fullscreen = on;
            SuspendLayout();
            if (on)
            {
                prevState = WindowState;
                prevBorder = FormBorderStyle;
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                prevBounds = Bounds;
                tabStrip.Visible = false;
                navBar.Visible = false;
                bookmarkBar.Visible = false;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = Screen.FromControl(this).Bounds;
            }
            else
            {
                FormBorderStyle = prevBorder;
                tabStrip.Visible = true;
                navBar.Visible = true;
                bookmarkBar.Visible = AppSettings.Current.ShowBookmarksBar;
                Bounds = prevBounds;
                WindowState = prevState;
                var core = Current?.Core;
                if (core != null && core.ContainsFullScreenElement)
                    _ = core.ExecuteScriptAsync("document.exitFullscreen && document.exitFullscreen()");
            }
            ResumeLayout();
        }

        // ================================================================== extensions UI

        static async Task RefreshAllExtensionsAsync()
        {
            foreach (var w in AllWindows) await w.RefreshExtensionsAsync();
        }

        async Task RefreshExtensionsAsync()
        {
            if (isPrivate || IsDisposed) return; // extensions don't run in private windows
            var old = extInfos;
            try { extInfos = await extensions.ListAsync(S(18)); }
            catch { extInfos = new List<ExtInfo>(); }

            foreach (var b in extButtons) { toolbar.Items.Remove(b); b.Dispose(); }
            extButtons.Clear();

            int idx = toolbar.Items.IndexOf(extMenuBtn);
            foreach (var info in extInfos.Where(i => i.Enabled))
            {
                var b = new ToolStripButton
                {
                    ToolTipText = info.Name, AutoToolTip = false,
                    AutoSize = false, Size = new Size(S(34), S(34)), Margin = new Padding(S(1), 0, S(1), 0)
                };
                if (info.Icon != null)
                {
                    b.Image = info.Icon;
                    b.ImageScaling = ToolStripItemImageScaling.None;
                    b.DisplayStyle = ToolStripItemDisplayStyle.Image;
                }
                else
                {
                    b.Text = info.Name.Substring(0, 1).ToUpperInvariant();
                    b.Font = new Font("Segoe UI Semibold", 9f);
                    b.DisplayStyle = ToolStripItemDisplayStyle.Text;
                }
                var captured = info;
                b.MouseUp += (s, e) =>
                {
                    if (e.Button == MouseButtons.Left) OnExtensionButton(captured, b);
                    else if (e.Button == MouseButtons.Right) ShowExtensionContextMenu(captured, b);
                };
                toolbar.Items.Insert(idx++, b);
                extButtons.Add(b);
            }

            // icons are shared per ListAsync call; only dispose ones no longer used by any window
            if (!ReferenceEquals(old, extInfos)) foreach (var o in old) if (o.Icon != null && !extInfos.Any(n => ReferenceEquals(n.Icon, o.Icon))) o.Icon.Dispose();
            UpdateStoreButton();
        }

        void OnExtensionButton(ExtInfo info, ToolStripItem button)
        {
            if (info.PopupPath != null) ShowPopup(info, button);
            else if (info.OptionsPath != null) AddTab(info.Url(info.OptionsPath), true);
            else ShowExtensionContextMenu(info, button);
        }

        void ShowExtensionContextMenu(ExtInfo info, ToolStripItem button)
        {
            var cms = new ContextMenuStrip();
            PopupGuard.Watch(cms);
            AddExtensionActions(cms.Items, info);
            cms.Closed += (s, e) => BeginInvoke((Action)cms.Dispose);
            cms.Show(toolbar, new Point(button.Bounds.Left, button.Bounds.Bottom));
        }

        void ShowPopup(ExtInfo info, ToolStripItem button)
        {
            Point anchor = button != null && button.Owner == toolbar && button.Available
                ? toolbar.PointToScreen(new Point(button.Bounds.Right, button.Bounds.Bottom))
                : toolbar.PointToScreen(new Point(toolbar.Width - S(8), toolbar.Height));
            var popup = new PopupForm(info.Url(info.PopupPath), anchor, url => AddTab(url, true));
            popup.Show(this);
        }

        void AddExtensionActions(ToolStripItemCollection items, ExtInfo info)
        {
            var header = new ToolStripMenuItem(info.Name) { Enabled = false };
            items.Add(header);
            if (!string.IsNullOrEmpty(info.Source)) items.Add(new ToolStripMenuItem("From: " + info.Source) { Enabled = false });
            items.Add(new ToolStripSeparator());
            if (info.Enabled && info.PopupPath != null)
                items.Add(Item("Open", null, (s, e) => ShowPopup(info, extButtons.FirstOrDefault(b => b.ToolTipText == info.Name))));
            if (info.Enabled && info.OptionsPath != null)
                items.Add(Item("Options", null, (s, e) => AddTab(info.Url(info.OptionsPath), true)));
            items.Add(Item(info.Enabled ? "Turn off" : "Turn on", null,
                async (s, e) => await RunExtensionOpAsync(() => extensions.SetEnabledAsync(info.Id, !info.Enabled))));
            items.Add(Item("Remove…", null, async (s, e) =>
            {
                if (Msg.Show(this, "Remove \"" + info.Name + "\" from Swiftlet?", AppEnv.AppName,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    await RunExtensionOpAsync(() => extensions.RemoveAsync(info.Id));
            }));
            if (info.Folder != null) items.Add(Item("Open folder", null, (s, e) => OpenFolder(info.Folder)));
        }

        void BuildExtensionsMenu()
        {
            var m = extMenuBtn.DropDownItems;
            m.Clear();
            if (extInfos.Count == 0)
                m.Add(new ToolStripMenuItem(extensionsStarted ? "No extensions yet" : "Starting…") { Enabled = false });
            foreach (var info in extInfos)
            {
                var it = new ToolStripMenuItem(info.Name + (info.Enabled ? "" : "   (off)")) { Image = info.Icon };
                AddExtensionActions(it.DropDownItems, info);
                m.Add(it);
            }
            m.Add(new ToolStripSeparator());
            m.Add(Item("Browse Chrome Web Store", null, (s, e) => AddTab("https://chromewebstore.google.com/category/extensions", true)));
            m.Add(Item("Browse Firefox Add-ons", null, (s, e) => AddTab("https://addons.mozilla.org/firefox/extensions/", true)));
            m.Add(Item("Browse Edge Add-ons", null, (s, e) => AddTab("https://microsoftedge.microsoft.com/addons/Microsoft-Edge-Extensions-Home", true)));
            m.Add(new ToolStripSeparator());
            m.Add(Item("Install from link or ID…", null, (s, e) => InstallFromPrompt()));
            m.Add(Item("Install from file (.crx / .xpi / .zip)…", null, (s, e) => InstallFromFile()));
            m.Add(Item("Load unpacked folder…", null, (s, e) => LoadUnpacked()));
        }

        void UpdateStoreButton()
        {
            if (installing) return;
            string url = Current?.Core?.Source;
            if (!isPrivate && url != null && ExtensionManager.TryParseStoreUrl(url, out string kind, out string id))
            {
                storeTarget = new[] { kind, id };
                storeBtn.Text = extensions.IsInstalled(kind, id) ? "Update in Swiftlet" : "Add to Swiftlet";
                storeBtn.Visible = true;
            }
            else storeBtn.Visible = false;
        }

        void StoreBtn_Click(object sender, EventArgs e)
        {
            if (installing) return;
            var p = storeTarget;
            if (p == null) return;
            _ = InstallAsync(() => extensions.InstallFromStoreAsync(p[0], p[1]));
        }

        void InstallFromPrompt()
        {
            string input = InputBox.Show(this, "Install extension",
                "Paste a link from the Chrome Web Store, Firefox Add-ons or Edge Add-ons (or a Chrome extension ID):");
            if (string.IsNullOrWhiteSpace(input)) return;
            if (!ExtensionManager.TryParseStoreUrl(input.Trim(), out string kind, out string id))
            {
                Msg.Show(this, "That doesn't look like an extension link.\n\nExample: https://chromewebstore.google.com/detail/ublock-origin-lite/ddkjiahejlhfcafbddmgiahcphecmpfh",
                    AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _ = InstallAsync(() => extensions.InstallFromStoreAsync(kind, id));
        }

        void InstallFromFile()
        {
            using (var dlg = new OpenFileDialog { Filter = "Extension packages (*.crx;*.xpi;*.zip)|*.crx;*.xpi;*.zip", Title = "Install extension" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string path = dlg.FileName;
                _ = InstallAsync(() => extensions.InstallFromFileAsync(path));
            }
        }

        void LoadUnpacked()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Choose the extension folder (the one containing manifest.json)" })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string path = dlg.SelectedPath;
                _ = InstallAsync(() => extensions.LoadUnpackedAsync(path));
            }
        }

        async Task InstallAsync(Func<Task<string>> op)
        {
            if (installing) return;
            if (!extensions.Ready)
            {
                Msg.Show(this, "The browser is still starting. Try again in a moment.", AppEnv.AppName);
                return;
            }
            installing = true;
            storeBtn.Text = "Installing…";
            storeBtn.Visible = true;
            string name = null;
            Exception error = null;
            try { name = await op(); }
            catch (Exception ex) { error = ex; }
            installing = false;
            await RefreshAllExtensionsAsync();

            if (error != null)
                Msg.Show(this, "Couldn't install this extension.\n\n" + error.Message, AppEnv.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            else
                Msg.Show(this, "\"" + name + "\" was added to Swiftlet.\n\nIts icon is next to the menu button; right-click it for options.",
                    AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        async Task RunExtensionOpAsync(Func<Task> op)
        {
            try { await op(); }
            catch (Exception ex)
            {
                Msg.Show(this, ex.Message, AppEnv.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            await RefreshAllExtensionsAsync();
        }

        // ================================================================== misc

        /// <summary>what = "browsing" (history, cookies, cache), "passwords" or "autofill".</summary>
        async Task ClearDataAsync(string what)
        {
            var profile = isPrivate ? LiveProfile() : (Current?.Core?.Profile ?? LiveProfile());
            string question;
            CoreWebView2BrowsingDataKinds kinds;
            switch (what)
            {
                case "passwords":
                    question = "Delete ALL passwords saved in Swiftlet? This can't be undone.";
                    kinds = CoreWebView2BrowsingDataKinds.PasswordAutosave;
                    break;
                case "autofill":
                    question = "Delete saved autofill data (names, addresses, phone numbers, emails)?";
                    kinds = CoreWebView2BrowsingDataKinds.GeneralAutofill;
                    break;
                default:
                    what = "browsing";
                    question = "Clear history, cookies and cached files?\n\nYou'll be signed out of most sites. Bookmarks, saved passwords and extensions are kept.";
                    kinds = CoreWebView2BrowsingDataKinds.BrowsingHistory | CoreWebView2BrowsingDataKinds.DownloadHistory |
                            CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.DiskCache;
                    break;
            }
            if (Msg.Show(this, question, AppEnv.AppName, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            try
            {
                if (profile != null) await profile.ClearBrowsingDataAsync(kinds);
                if (what == "browsing") History.Clear();
                if (what == "passwords") Vault.DeleteAll();
                Msg.Show(this, "Done.", AppEnv.AppName);
            }
            catch (Exception ex) { Msg.Show(this, ex.Message, AppEnv.AppName); }
        }

        static void OpenFolder(string path)
        {
            try { Directory.CreateDirectory(path); Process.Start("explorer.exe", "\"" + path + "\""); } catch { }
        }

        void ShowRuntimeMissing()
        {
            if (runtimeErrorShown || IsDisposed) return;
            runtimeErrorShown = true;
            if (Msg.Show(this,
                    "Swiftlet needs the Microsoft Edge WebView2 Runtime, which is normally built into Windows 10 and 11.\n\nOpen the download page now?",
                    AppEnv.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                try { Process.Start("https://developer.microsoft.com/microsoft-edge/webview2/"); } catch { }
            }
        }

        // ================================================================== session & startup

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            BrowserTab toSelect = null;
            if (initialTabs != null) toSelect = AddSessionTabs(initialTabs);
            else if (restoreSession && (AppSettings.Current.StartupMode == "continue" || restoreOnce))
            {
                restoreOnce = false;
                toSelect = RestoreLastSession(fromStartup: true);
            }
            if (startUrl != null) toSelect = AddTab(NormalizeInput(startUrl) ?? AppEnv.NewTabUrl, false);
            if (tabStrip.Tabs.Count == 0)
                toSelect = AddTab(restoreSession && AppSettings.Current.StartupMode == "home" ? AppSettings.Current.HomeUrl : AppEnv.NewTabUrl, false);
            SelectTab(toSelect ?? tabStrip.Tabs[0]);

            if (extensionsStarted) await RefreshExtensionsAsync();
            if (!isPrivate && !faviconFetchStarted)
            {
                faviconFetchStarted = true;
                _ = Favicons.FetchMissingAsync(Bookmarks.Links().Select(b => b.Url).ToList());
            }
            if (pendingRelease != null) updateBtn.Visible = true;

            // once per run: daily background update check
            var st = AppSettings.Current;
            if (!isPrivate && !updateCheckStarted && st.AutoUpdate && !string.IsNullOrWhiteSpace(st.EffectiveUpdateRepo) &&
                DateTime.UtcNow.Ticks - st.LastUpdateCheck > TimeSpan.TicksPerDay)
            {
                updateCheckStarted = true;
                await Task.Delay(8000);
                if (!IsDisposed) await CheckForUpdatesAsync(true);
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || isPrivate) return;
            // Swiftlet exiting (update, restart, Windows shutting down): keep the session exactly as it was
            if (e.CloseReason != CloseReason.UserClosing && e.CloseReason != CloseReason.None) { windowClosing = true; return; }
            bool others = AllWindows.Any(w => w != this && !w.isPrivate && !w.IsDisposed && !w.windowClosing && w.Visible);
            var mine = SessionLines();
            windowClosing = true;
            if (others)
            {
                if (mine.Count > 0) closedWindows.Push(mine); // "Reopen closed window"
                SaveSessionNow();
            }
            else SaveSessionNow(mine); // the last window: its tabs are what "Continue where you left off" brings back
        }

        // ================================================================== sessions
        //
        // session.txt is kept up to date while Swiftlet runs (every window, every tab). When Swiftlet starts it
        // becomes last_session.txt, which "Continue where you left off" or "Restore previous session" opens.

        static readonly string LastSessionFile = Path.Combine(AppEnv.DataDir, "last_session.txt");
        static readonly Stack<List<string>> closedWindows = new Stack<List<string>>();
        static bool lastSessionUsed;
        static System.Windows.Forms.Timer sessionTimer;
        List<string> initialTabs, lastTabsSnapshot;
        bool windowClosing;

        /// <summary>Called once when Swiftlet starts, before the first window.</summary>
        static bool restoreOnce; // Swiftlet restarted itself (update): bring the tabs back whatever the startup setting

        public static void RotateSession()
        {
            try
            {
                string flag = Path.Combine(AppEnv.DataDir, "restore-session-next-start");
                if (File.Exists(flag))
                {
                    restoreOnce = (DateTime.Now - File.GetLastWriteTime(flag)).TotalMinutes < 30;
                    File.Delete(flag);
                }
                if (File.Exists(SessionFile) && File.ReadAllLines(SessionFile).Any(l => l.Trim().Length > 0 && !l.StartsWith("#")))
                    File.Copy(SessionFile, LastSessionFile, true);
            }
            catch { }
        }

        public static bool CanRestoreLastSession => !lastSessionUsed && File.Exists(LastSessionFile);

        List<string> SessionLines()
        {
            var lines = tabStrip.Tabs.Where(t => !string.IsNullOrEmpty(t.Url) && t.Url != "about:blank")
                .Select(t => (t == Current ? "*" : "") + t.Url).ToList();
            return lines.Count > 0 ? lines : (lastTabsSnapshot ?? lines);
        }

        void ScheduleSessionSave()
        {
            if (isPrivate) return;
            if (sessionTimer == null)
            {
                sessionTimer = new System.Windows.Forms.Timer { Interval = 1500 };
                sessionTimer.Tick += (s, e) => { sessionTimer.Stop(); SaveSessionNow(); };
            }
            sessionTimer.Stop();
            sessionTimer.Start();
        }

        /// <summary>Writes every open normal window's tabs. lastWindow: the tabs of the final window being closed.</summary>
        static void SaveSessionNow(List<string> lastWindow = null)
        {
            try
            {
                var sb = new List<string>();
                var groups = lastWindow != null ? new List<List<string>> { lastWindow }
                    : AllWindows.Where(w => !w.isPrivate && !w.IsDisposed && !w.windowClosing).Select(w => w.SessionLines()).Where(g => g.Count > 0).ToList();
                if (groups.Count == 0) return;
                foreach (var g in groups) { sb.Add("#window"); sb.AddRange(g); }
                Directory.CreateDirectory(AppEnv.DataDir);
                File.WriteAllLines(SessionFile, sb);
            }
            catch { }
        }

        static List<List<string>> ReadSession(string file)
        {
            var groups = new List<List<string>>();
            if (!File.Exists(file)) return groups;
            List<string> cur = null;
            foreach (var raw in File.ReadAllLines(file))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line.StartsWith("#")) { cur = null; continue; }
                if (cur == null) { cur = new List<string>(); groups.Add(cur); }
                cur.Add(line);
            }
            return groups;
        }

        /// <summary>Adds saved tabs (lazily loaded) and returns the one that was selected.</summary>
        BrowserTab AddSessionTabs(List<string> lines)
        {
            BrowserTab toSelect = null, first = null;
            foreach (var raw in lines)
            {
                bool sel = raw.StartsWith("*");
                string url = sel ? raw.Substring(1) : raw;
                if (string.IsNullOrWhiteSpace(url)) continue;
                var t = AddTab(url, false, -1, lazy: true);
                first = first ?? t;
                if (sel) toSelect = t;
            }
            return toSelect ?? first;
        }

        /// <summary>Opens the previous session: the first window's tabs here, other windows as new windows.</summary>
        BrowserTab RestoreLastSession(bool fromStartup = false)
        {
            if (!CanRestoreLastSession) return null;
            var groups = ReadSession(LastSessionFile);
            lastSessionUsed = true;
            if (groups.Count == 0) return null;
            // a lone New Tab page is replaced by the restored tabs
            var lone = !fromStartup && tabStrip.Tabs.Count == 1 && AppEnv.IsNewTab(tabStrip.Tabs[0].Url) ? tabStrip.Tabs[0] : null;
            var sel = AddSessionTabs(groups[0]);
            foreach (var g in groups.Skip(1)) OpenWindowWithTabs(g);
            if (!fromStartup)
            {
                if (sel != null) SelectTab(sel);
                if (lone != null) CloseTab(lone);
                RefreshHomePages();
            }
            return sel;
        }

        static void OpenWindowWithTabs(List<string> lines)
        {
            var w = new BrowserForm(null, false, false) { initialTabs = lines };
            SwiftletContext.Show(w);
        }

        void ReopenClosedWindow()
        {
            if (closedWindows.Count > 0) OpenWindowWithTabs(closedWindows.Pop());
        }

        static void RefreshHomePages()
        {
            foreach (var w in AllWindows)
                foreach (var t in w.tabStrip.Tabs.Where(x => x.Core != null && AppEnv.IsHome(x.Url)))
                    PostInit(t.Core);
        }
    }
}
