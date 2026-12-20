using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace Swiftlet
{
    /// <summary>
    /// What a site may use (location, camera, microphone, notifications…). The page engine remembers your
    /// Allow / Block answers per site; this reads and changes them, for the padlock panel and Settings › Site permissions.
    /// </summary>
    static class SitePermissions
    {
        public class Kind
        {
            public string Name;          // the engine's name for it (CoreWebView2PermissionKind)
            public string Label, Glyph;
            public bool Always;          // always listed in the padlock panel, like Chrome
        }

        // Looked up by name, so a permission the installed engine doesn't know about is simply left out.
        public static readonly Kind[] Kinds =
        {
            new Kind { Name = "Geolocation", Label = "Location", Glyph = "\uE81D", Always = true },
            new Kind { Name = "Camera", Label = "Camera", Glyph = "\uE722", Always = true },
            new Kind { Name = "Microphone", Label = "Microphone", Glyph = "\uE720", Always = true },
            new Kind { Name = "Notifications", Label = "Notifications", Glyph = "\uEA8F", Always = true },
            new Kind { Name = "ClipboardRead", Label = "Clipboard", Glyph = "\uE77F" },
            new Kind { Name = "Autoplay", Label = "Autoplay (sound)", Glyph = "\uE767" },
            new Kind { Name = "MultipleAutomaticDownloads", Label = "Automatic downloads", Glyph = "\uE896" },
            new Kind { Name = "FileReadWrite", Label = "File editing", Glyph = "\uE8E5" },
            new Kind { Name = "OtherSensors", Label = "Motion sensors", Glyph = "\uE957" },
            new Kind { Name = "MidiSystemExclusiveMessages", Label = "MIDI devices", Glyph = "\uE8D6" },
            new Kind { Name = "LocalFonts", Label = "Fonts on this PC", Glyph = "\uE8D2" },
            new Kind { Name = "WindowManagement", Label = "Window management", Glyph = "\uE737" },
        };

        public static Kind Find(string name) => Kinds.FirstOrDefault(k => string.Equals(k.Name, name, StringComparison.OrdinalIgnoreCase));

        public static bool TryKind(string name, out CoreWebView2PermissionKind kind) =>
            Enum.TryParse(name, true, out kind) && kind != CoreWebView2PermissionKind.UnknownPermission;

        /// <summary>"https://www.google.com/search?q=x" → "https://www.google.com" (how the engine names a site).</summary>
        public static string OriginOf(string url)
        {
            if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return null;
            return u.GetLeftPart(UriPartial.Authority).TrimEnd('/');
        }

        static bool SameOrigin(string a, string b) =>
            string.Equals((a ?? "").TrimEnd('/'), (b ?? "").TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        /// <summary>Every saved answer, for every site.</summary>
        public static async Task<List<(string Origin, string Kind, CoreWebView2PermissionState State)>> AllAsync(CoreWebView2Profile profile)
        {
            var list = new List<(string Origin, string Kind, CoreWebView2PermissionState State)>();
            var settings = await profile.GetNonDefaultPermissionSettingsAsync();
            foreach (var s in settings)
            {
                if (s.PermissionState == CoreWebView2PermissionState.Default) continue;
                list.Add(((s.PermissionOrigin ?? "").TrimEnd('/'), s.PermissionKind.ToString(), s.PermissionState));
            }
            return list;
        }

        /// <summary>The saved answers for one site: kind name → Allow / Deny.</summary>
        public static async Task<Dictionary<string, CoreWebView2PermissionState>> ForAsync(CoreWebView2Profile profile, string origin)
        {
            var map = new Dictionary<string, CoreWebView2PermissionState>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in await AllAsync(profile))
                if (SameOrigin(s.Origin, origin)) map[s.Kind] = s.State;
            return map;
        }

        public static async Task SetAsync(CoreWebView2Profile profile, string origin, string kindName, CoreWebView2PermissionState state)
        {
            if (!TryKind(kindName, out var kind)) return;
            await profile.SetPermissionStateAsync(kind, origin, state);
        }

        public static string StateText(CoreWebView2PermissionState s) =>
            s == CoreWebView2PermissionState.Allow ? "Allowed" : s == CoreWebView2PermissionState.Deny ? "Blocked" : "Ask (default)";

        public static string StateName(CoreWebView2PermissionState s) =>
            s == CoreWebView2PermissionState.Allow ? "allow" : s == CoreWebView2PermissionState.Deny ? "block" : "ask";

        public static CoreWebView2PermissionState Parse(string s) =>
            s == "allow" ? CoreWebView2PermissionState.Allow : s == "block" ? CoreWebView2PermissionState.Deny : CoreWebView2PermissionState.Default;
    }

    /// <summary>
    /// A permission line in the padlock panel: icon, name, "Allowed / Blocked / Ask (default)" and a switch.
    /// The switch flips Allow ↔ Block; clicking the line opens Ask · Allow · Block underneath.
    /// </summary>
    class PermissionRow : Control
    {
        public readonly SitePermissions.Kind Kind;
        CoreWebView2PermissionState state;
        bool expanded, hover;
        public event Action<PermissionRow, CoreWebView2PermissionState> StateChosen;

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        int RowH => S(46);

        public PermissionRow(SitePermissions.Kind kind, CoreWebView2PermissionState state, int width)
        {
            Kind = kind;
            this.state = state;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            Margin = new Padding(0);
            Size = new Size(width, RowH);
        }

        public CoreWebView2PermissionState State
        {
            get => state;
            set { state = value; Invalidate(); }
        }

        Rectangle SwitchRect => new Rectangle(Width - S(64), (RowH - S(20)) / 2, S(36), S(20));
        Rectangle ChevronRect => new Rectangle(Width - S(24), 0, S(24), RowH);

        Rectangle SegmentRect(int i)
        {
            int left = S(30), w = (Width - left - S(4)) / 3;
            return new Rectangle(left + i * w, RowH + S(2), w - S(4), S(28));
        }

        static readonly CoreWebView2PermissionState[] Segments =
            { CoreWebView2PermissionState.Default, CoreWebView2PermissionState.Allow, CoreWebView2PermissionState.Deny };
        static readonly string[] SegmentText = { "Ask", "Allow", "Block" };

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            if (expanded && e.Y > RowH)
            {
                for (int i = 0; i < 3; i++)
                    if (SegmentRect(i).Contains(e.Location)) { Choose(Segments[i]); return; }
                return;
            }
            var sw = SwitchRect;
            sw.Inflate(S(6), S(8));
            if (sw.Contains(e.Location))
            {
                Choose(state == CoreWebView2PermissionState.Allow ? CoreWebView2PermissionState.Deny : CoreWebView2PermissionState.Allow);
                return;
            }
            expanded = !expanded;
            Height = expanded ? RowH + S(36) : RowH;
            Invalidate();
        }

        void Choose(CoreWebView2PermissionState s)
        {
            if (s == state) return;
            state = s;
            Invalidate();
            StateChosen?.Invoke(this, s);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.MenuBack);
            if (hover) Theme.Fill(g, Theme.MenuHover, new RectangleF(-S(8), 1, Width + S(16), RowH - 2), S(8));

            bool allowed = state == CoreWebView2PermissionState.Allow;
            using (var icon = Theme.Icons(12f))
                TextRenderer.DrawText(g, Kind.Glyph, icon, new Rectangle(0, 0, S(24), RowH), allowed ? Theme.Accent : Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            using (var bold = new Font("Segoe UI Semibold", 9.5f))
                TextRenderer.DrawText(g, Kind.Label, bold, new Point(S(30), S(5)), Theme.Text, TextFormatFlags.NoPadding);
            using (var small = new Font("Segoe UI", 8.5f))
                TextRenderer.DrawText(g, SitePermissions.StateText(state), small, new Point(S(30), S(25)),
                    state == CoreWebView2PermissionState.Deny ? Theme.CloseRed : Theme.TextMuted, TextFormatFlags.NoPadding);

            // switch
            var sw = SwitchRect;
            Theme.Fill(g, allowed ? Theme.Accent : (Theme.IsDark ? Color.FromArgb(95, 99, 104) : Color.FromArgb(189, 193, 198)), sw, sw.Height / 2f);
            int d = sw.Height - S(6);
            var knob = new RectangleF(allowed ? sw.Right - d - S(3) : sw.Left + S(3), sw.Top + S(3), d, d);
            using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, knob);

            using (var icon = Theme.Icons(8f))
                TextRenderer.DrawText(g, expanded ? "\uE70E" : "\uE70D", icon, ChevronRect, Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            if (!expanded) return;
            using (var f = new Font("Segoe UI", 9f))
                for (int i = 0; i < 3; i++)
                {
                    var r = SegmentRect(i);
                    bool on = Segments[i] == state;
                    Theme.Fill(g, on ? Theme.Accent : Theme.Hover, r, r.Height / 2f);
                    TextRenderer.DrawText(g, SegmentText[i], f, r, on ? Theme.AccentText : Theme.Text,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
        }
    }

    /// <summary>A clickable line in the padlock panel: icon, title, small text, arrow (e.g. "Cookies and site data").</summary>
    class PanelLink : Control
    {
        readonly string glyph, title, arrow;
        string sub;
        bool hover;
        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public PanelLink(string glyph, string title, string sub, string arrow, int width)
        {
            this.glyph = glyph; this.title = title; this.sub = sub; this.arrow = arrow;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            Cursor = Cursors.Hand;
            Margin = new Padding(0);
            Size = new Size(width, string.IsNullOrEmpty(sub) ? S(36) : S(46));
        }

        public string Sub
        {
            get => sub;
            set { sub = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent?.BackColor ?? Theme.MenuBack);
            if (hover) Theme.Fill(g, Theme.MenuHover, new RectangleF(-S(8), 1, Width + S(16), Height - 2), S(8));
            using (var icon = Theme.Icons(12f))
                TextRenderer.DrawText(g, glyph, icon, new Rectangle(0, 0, S(24), Height), Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            using (var bold = new Font("Segoe UI Semibold", 9.5f))
            {
                if (string.IsNullOrEmpty(sub))
                    TextRenderer.DrawText(g, title, bold, new Rectangle(S(30), 0, Width - S(60), Height), Theme.Text,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                else
                    TextRenderer.DrawText(g, title, bold, new Point(S(30), S(5)), Theme.Text, TextFormatFlags.NoPadding);
            }
            if (!string.IsNullOrEmpty(sub))
                using (var small = new Font("Segoe UI", 8.5f))
                    TextRenderer.DrawText(g, sub, small, new Point(S(30), S(25)), Theme.TextMuted, TextFormatFlags.NoPadding);
            if (!string.IsNullOrEmpty(arrow))
                using (var icon = Theme.Icons(9f))
                    TextRenderer.DrawText(g, arrow, icon, new Rectangle(Width - S(24), 0, S(24), Height), Theme.TextMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }
}
