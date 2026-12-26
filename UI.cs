using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>Colours, fonts and drawing helpers modelled on Chrome's themes. Colours change when a theme is applied.</summary>
    static class Theme
    {
        public static Color Frame, FrameInactive, Toolbar, Text, TextMuted, TextFaint, Accent, AccentText, Border, Separator,
            Omnibox, OmniboxHover, OmniboxFocus, Hover, Pressed, MenuBack, MenuHover, PrivateFrame;
        public static readonly Color CloseRed = Color.FromArgb(196, 43, 28);
        public static bool IsDark { get; private set; }
        public static string Name { get; private set; } = "";

        static Color C(int r, int g, int b) => Color.FromArgb(r, g, b);

        static bool WindowsUsesDarkApps()
        {
            try
            {
                using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return k != null && k.GetValue("AppsUseLightTheme") is int v && v == 0;
            }
            catch { return false; }
        }

        /// <summary>Applies a theme by name. Returns true if the colours changed.</summary>
        public static bool Apply(string name)
        {
            string resolved = name == "system" ? (WindowsUsesDarkApps() ? "dark" : "light") : name;
            if (resolved == Name) return false;
            Name = resolved;
            IsDark = resolved == "dark";

            if (IsDark)
            {
                Frame = C(31, 31, 31); FrameInactive = C(43, 43, 45); Toolbar = C(53, 54, 58);
                Text = C(232, 234, 237); TextMuted = C(199, 202, 207); TextFaint = C(154, 160, 166);
                Accent = C(138, 180, 248); AccentText = C(6, 46, 111);
                Border = C(72, 73, 77); Separator = C(110, 113, 118);
                Omnibox = C(40, 41, 44); OmniboxHover = C(48, 49, 52); OmniboxFocus = C(32, 33, 36);
                Hover = Color.FromArgb(34, 255, 255, 255); Pressed = Color.FromArgb(60, 255, 255, 255);
                MenuBack = C(41, 42, 45); MenuHover = C(63, 64, 68); PrivateFrame = C(52, 42, 74);
                return true;
            }

            // light family: a tinted frame and omnibox per colour theme
            Toolbar = Color.White; Text = C(31, 31, 31); TextMuted = C(68, 71, 70); TextFaint = C(117, 117, 117);
            Border = C(218, 220, 224); Separator = C(160, 166, 174); OmniboxFocus = Color.White; AccentText = Color.White;
            Hover = Color.FromArgb(20, 0, 0, 0); Pressed = Color.FromArgb(40, 0, 0, 0);
            MenuBack = Color.White; MenuHover = C(236, 239, 243); PrivateFrame = C(214, 205, 235);
            switch (resolved)
            {
                case "blue":   Frame = C(211, 227, 253); FrameInactive = C(230, 238, 252); Omnibox = C(232, 240, 254); OmniboxHover = C(222, 233, 252); Accent = C(11, 87, 208); break;
                case "green":  Frame = C(196, 234, 207); FrameInactive = C(224, 243, 229); Omnibox = C(231, 246, 235); OmniboxHover = C(218, 240, 224); Accent = C(19, 115, 51); break;
                case "purple": Frame = C(229, 219, 250); FrameInactive = C(240, 234, 252); Omnibox = C(243, 237, 253); OmniboxHover = C(234, 226, 251); Accent = C(103, 58, 183); break;
                case "rose":   Frame = C(251, 218, 230); FrameInactive = C(252, 234, 240); Omnibox = C(253, 238, 243); OmniboxHover = C(250, 226, 235); Accent = C(176, 29, 91); break;
                default:       Frame = C(223, 228, 234); FrameInactive = C(240, 242, 245); Omnibox = C(237, 240, 244); OmniboxHover = C(229, 232, 237); Accent = C(11, 87, 208); break;
            }
            return true;
        }

        [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
        static extern int DwmSetAttr(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Dark window border/shadow on Windows 10/11 when the theme is dark.</summary>
        public static void ApplyWindowFrame(Form f)
        {
            if (!f.IsHandleCreated) return;
            try { int on = IsDark ? 1 : 0; DwmSetAttr(f.Handle, 20 /*DWMWA_USE_IMMERSIVE_DARK_MODE*/, ref on, sizeof(int)); } catch { }
        }

        // ---------------------------------------------------------------- logo

        static Icon appIcon;
        static Image logoSource;

        /// <summary>The Swiftlet icon (embedded swiftlet.ico) for windows and dialogs.</summary>
        public static Icon AppIcon
        {
            get
            {
                if (appIcon == null)
                    try { using (var s = typeof(Theme).Assembly.GetManifestResourceStream("swiftlet.ico")) if (s != null) appIcon = new Icon(s); } catch { }
                return appIcon;
            }
        }

        /// <summary>The Swiftlet logo at a given pixel size (from the embedded 256 px PNG).</summary>
        public static Image Logo(int size)
        {
            try
            {
                if (logoSource == null)
                    using (var s = typeof(Theme).Assembly.GetManifestResourceStream("logo.png"))
                        if (s != null) using (var img = Image.FromStream(s)) logoSource = new Bitmap(img);
                if (logoSource == null) return null;
                var bmp = new Bitmap(size, size);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(logoSource, 0, 0, size, size);
                }
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>Generic site icon (globe) for bookmarks whose site has no icon yet.</summary>
        public static Image GlobeIcon(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            using (var f = new Font(IconFontName, size * 0.78f, GraphicsUnit.Pixel))
            using (var b = new SolidBrush(TextMuted))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.DrawString("\uE774", f, b, new RectangleF(0, 0, size, size), sf);
            }
            return bmp;
        }

        /// <summary>The swift from the logo as a path, in 100x100 units (centred near 50,57).</summary>
        public static GraphicsPath BirdPath()
        {
            var p = new GraphicsPath();
            PointF P(float x, float y) => new PointF(x, y);
            p.AddBezier(P(50, 26), P(54.5f, 26), P(57.5f, 30), P(57.5f, 35.5f));
            p.AddBezier(P(57.5f, 35.5f), P(69, 38), P(83, 45), P(96, 60));
            p.AddBezier(P(96, 60), P(82, 54.5f), P(69, 52.5f), P(58.5f, 54.5f));
            p.AddLines(new[] { P(58.5f, 54.5f), P(57.5f, 66), P(63, 88), P(50, 74), P(37, 88), P(42.5f, 66), P(41.5f, 54.5f) });
            p.AddBezier(P(41.5f, 54.5f), P(31, 52.5f), P(18, 54.5f), P(4, 60));
            p.AddBezier(P(4, 60), P(17, 45), P(31, 38), P(42.5f, 35.5f));
            p.AddBezier(P(42.5f, 35.5f), P(42.5f, 30), P(45.5f, 26), P(50, 26));
            p.CloseFigure();
            return p;
        }

        /// <summary>Swiftlet's own folder icon: an indigo folder with a small white swift (for bookmark folders).</summary>
        public static Image FolderIcon(int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                float u = size / 16f;
                Color back = IsDark ? Color.FromArgb(129, 140, 248) : Color.FromArgb(79, 70, 229);
                Color front = IsDark ? Color.FromArgb(125, 190, 250) : Color.FromArgb(59, 130, 246);
                using (var p = new GraphicsPath())
                {
                    p.AddArc(1 * u, 2.5f * u, 2 * u, 2 * u, 180, 90);
                    p.AddLine(2 * u, 2.5f * u, 6 * u, 2.5f * u);
                    p.AddLine(6 * u, 2.5f * u, 7.6f * u, 4.2f * u);
                    p.AddLine(7.6f * u, 4.2f * u, 14 * u, 4.2f * u);
                    p.AddArc(13 * u, 4.2f * u, 2 * u, 2 * u, 270, 90);
                    p.AddLine(15 * u, 5.2f * u, 15 * u, 12.5f * u);
                    p.AddLine(15 * u, 12.5f * u, 1 * u, 12.5f * u);
                    p.CloseFigure();
                    using (var b = new SolidBrush(back)) g.FillPath(b, p);
                }
                using (var p = Round(new RectangleF(1 * u, 5.6f * u, 14 * u, 8.4f * u), 1.4f * u))
                using (var b = new SolidBrush(front)) g.FillPath(b, p);
                if (size >= 14)
                    using (var bird = BirdPath())
                    using (var m = new Matrix())
                    using (var wb = new SolidBrush(Color.FromArgb(240, 255, 255, 255)))
                    {
                        // same pose as the logo, small, centred on the folder front
                        m.Translate(8 * u, 9.9f * u);
                        m.Rotate(32);
                        m.Scale(0.075f * u, 0.075f * u);
                        m.Translate(-50, -57);
                        bird.Transform(m);
                        g.FillPath(wb, bird);
                    }
            }
            return bmp;
        }

        /// <summary>Windows 11 icon font if present, otherwise the Windows 10 one (same code points).</summary>
        public static readonly string IconFontName = PickIconFont();

        static string PickIconFont()
        {
            try
            {
                using (var fonts = new InstalledFontCollection())
                    if (fonts.Families.Any(f => f.Name == "Segoe Fluent Icons")) return "Segoe Fluent Icons";
            }
            catch { }
            return "Segoe MDL2 Assets";
        }

        public static Font Icons(float size) => new Font(IconFontName, size);

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.Left, r.Top, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color c, RectangleF r, float radius)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = Round(r, radius))
            using (var b = new SolidBrush(c))
                g.FillPath(b, p);
            g.SmoothingMode = old;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        /// <summary>Windows 11 rounds popups itself; Windows 10 needs a window region.</summary>
        public static readonly bool IsWindows11 = Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 22000;

        /// <summary>Corner radius used for menus, popups and dialogs' buttons.</summary>
        public static int CornerRadius(Control c) => (int)Math.Round(8 * (c.IsHandleCreated ? c.DeviceDpi : 96) / 96.0);

        /// <summary>Rounded corners for menus and popups (Windows 11: by the system; Windows 10: a rounded window region).</summary>
        public static void RoundCorners(Control c)
        {
            void apply()
            {
                if (IsWindows11)
                {
                    try { int pref = 2; /* DWMWCP_ROUND */ DwmSetWindowAttribute(c.Handle, 33, ref pref, sizeof(int)); } catch { }
                    return;
                }
                if (c.Width <= 0 || c.Height <= 0) return;
                int d = CornerRadius(c) * 2;
                IntPtr h = CreateRoundRectRgn(0, 0, c.Width + 1, c.Height + 1, d, d);
                try { var old = c.Region; c.Region = Region.FromHrgn(h); old?.Dispose(); } finally { DeleteObject(h); }
            }
            if (c.IsHandleCreated) apply();
            c.HandleCreated += (s, e) => apply();
            if (!IsWindows11) c.SizeChanged += (s, e) => apply();
        }

        /// <summary>Border for a self-drawn popup: rounded to match the window shape.</summary>
        public static void DrawPopupBorder(Graphics g, Control c)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Border))
            using (var path = Round(new RectangleF(0.5f, 0.5f, c.Width - 2f, c.Height - 2f), CornerRadius(c) - 0.5f))
                g.DrawPath(p, path);
            g.SmoothingMode = old;
        }

        /// <summary>Dark/light colours for a plain dialog and its text boxes, plus the dark title bar.</summary>
        public static void StyleDialog(Form f)
        {
            f.BackColor = Toolbar;
            f.ForeColor = Text;
            void walk(Control.ControlCollection cs)
            {
                foreach (Control c in cs)
                {
                    if (c is TextBox || c is ComboBox || c is ListBox || c is TreeView)
                    {
                        c.BackColor = Omnibox;
                        c.ForeColor = Text;
                        if (c is TextBox tb) tb.BorderStyle = BorderStyle.FixedSingle;
                        if (c is TreeView tv) { tv.BorderStyle = BorderStyle.FixedSingle; tv.LineColor = TextFaint; }
                    }
                    else if (c is Label || c is CheckBox || c is RadioButton)
                    {
                        if (c.ForeColor == SystemColors.GrayText) c.ForeColor = TextMuted;
                        else if (c.ForeColor == SystemColors.ControlText) c.ForeColor = Text;
                        if (c is LinkLabel ll) { ll.LinkColor = Accent; ll.ActiveLinkColor = Accent; }
                    }
                    walk(c.Controls);
                }
            }
            walk(f.Controls);
            if (f.IsHandleCreated) ApplyWindowFrame(f); else f.HandleCreated += (s, e) => ApplyWindowFrame(f);
        }
    }

    /// <summary>Soft, quiet interface sounds (made in code, no files). Can be turned off in Settings.</summary>
    static class Sounds
    {
        static System.Media.SoundPlayer pop, chime;
        static DateTime last;

        static System.Media.SoundPlayer Make(double f1, double f2, int ms, double volume)
        {
            const int rate = 44100;
            int n = rate * ms / 1000;
            var data = new short[n];
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                double t = (double)i / n;
                double f = f1 + (f2 - f1) * t;                       // gentle glide
                phase += 2 * Math.PI * f / rate;
                double env = Math.Min(1, i / (rate * 0.004)) * Math.Exp(-5.5 * t); // 4 ms fade-in, soft decay
                data[i] = (short)(Math.Sin(phase) * env * volume * short.MaxValue);
            }
            var ms_ = new System.IO.MemoryStream();
            var w = new System.IO.BinaryWriter(ms_);
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + n * 2);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(System.Text.Encoding.ASCII.GetBytes("data")); w.Write(n * 2);
            foreach (var v in data) w.Write(v);
            ms_.Position = 0;
            var player = new System.Media.SoundPlayer(ms_);
            player.Load();
            return player;
        }

        static void Play(ref System.Media.SoundPlayer p, double f1, double f2, int ms, double vol)
        {
            if (!AppSettings.Current.UiSounds) return;
            if ((DateTime.Now - last).TotalMilliseconds < 90) return; // no stutter when menus open in a row
            last = DateTime.Now;
            try { if (p == null) p = Make(f1, f2, ms, vol); p.Play(); } catch { }
        }

        /// <summary>Menus and popups opening: a tiny, soft "tick".</summary>
        public static void Pop() => Play(ref pop, 1250, 1050, 45, 0.07);

        /// <summary>Messages and confirmations: a soft two-tone chime.</summary>
        public static void Chime() => Play(ref chime, 740, 990, 140, 0.08);
    }

    /// <summary>Rounded, themed button used in Swiftlet's dialogs and bars.</summary>
    class PillButton : Button
    {
        bool hover, down;

        public PillButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
        }

        /// <summary>Filled with the accent colour (also automatic for the dialog's default button).</summary>
        public bool Primary { get; set; }

        bool IsPrimary => Primary || Tag as string == "p" || (FindForm()?.AcceptButton == this && Text != "Cancel");
        bool Ghost => FlatAppearance.BorderSize == 0 && !IsPrimary; // icon buttons: no outline, round hover

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var bg = Parent?.BackColor ?? Theme.Toolbar;
            g.Clear(bg);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            float radius = Ghost ? Math.Min(r.Width, r.Height) / 2 : Math.Min(r.Height / 2, Theme.CornerRadius(this) + 6);
            Color fill, text;
            if (IsPrimary)
            {
                fill = !Enabled ? ControlPaint.Light(Theme.Accent, 0.6f) : down ? ControlPaint.Dark(Theme.Accent, 0.12f)
                     : hover ? ControlPaint.Dark(Theme.Accent, 0.05f) : Theme.Accent;
                text = Theme.AccentText;
            }
            else
            {
                fill = down ? Theme.Pressed : hover ? Theme.Hover : (Ghost ? bg : bg);
                text = Enabled ? (ForeColor == SystemColors.ControlText || ForeColor.IsEmpty ? Theme.Text : ForeColor) : Theme.TextFaint;
            }
            using (var path = Theme.Round(r, radius))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (!IsPrimary && !Ghost) using (var p = new Pen(Theme.Border)) g.DrawPath(p, path);
            }
            if (Focused && ShowFocusCues && !Ghost)
                using (var p = new Pen(Theme.Accent, 2f))
                using (var path = Theme.Round(new RectangleF(1.5f, 1.5f, Width - 3.5f, Height - 3.5f), radius))
                    g.DrawPath(p, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Swiftlet's own message box: themed, rounded buttons, a soft chime instead of the Windows "ding".</summary>
    static class Msg
    {
        public static DialogResult Show(string text) => Show(null, text, AppEnv.AppName);
        public static DialogResult Show(IWin32Window owner, string text) => Show(owner, text, AppEnv.AppName);
        public static DialogResult Show(string text, string caption) => Show(null, text, caption);
        public static DialogResult Show(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon = MessageBoxIcon.None,
            MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1) => Show(null, text, caption, buttons, icon, def);

        public static DialogResult Show(IWin32Window owner, string text, string caption,
            MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
            MessageBoxDefaultButton def = MessageBoxDefaultButton.Button1)
        {
            var specs = buttons == MessageBoxButtons.YesNo ? new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No) }
                      : buttons == MessageBoxButtons.YesNoCancel ? new[] { ("Yes", DialogResult.Yes), ("No", DialogResult.No), ("Cancel", DialogResult.Cancel) }
                      : buttons == MessageBoxButtons.OKCancel ? new[] { ("OK", DialogResult.OK), ("Cancel", DialogResult.Cancel) }
                      : buttons == MessageBoxButtons.RetryCancel ? new[] { ("Retry", DialogResult.Retry), ("Cancel", DialogResult.Cancel) }
                      : new[] { ("OK", DialogResult.OK) };
            int defIndex = def == MessageBoxDefaultButton.Button2 ? 1 : def == MessageBoxDefaultButton.Button3 ? 2 : 0;
            return Build(owner, text, caption, icon, specs, Math.Min(defIndex, specs.Length - 1));
        }

        /// <summary>A message with your own button labels. Returns the index of the button clicked (the last one on Esc).</summary>
        public static int Choose(IWin32Window owner, string text, string caption, MessageBoxIcon icon, params string[] labels)
        {
            // Each button reports its own number. (A button's DialogResult can only be one of Windows' few values —
            // OK, Cancel, Yes, No… — so numbering them through it made every one of these questions fail.)
            int chosen = -1;
            var specs = labels.Select(l => (l, DialogResult.None)).ToArray();
            Build(owner, text, caption, icon, specs, 0, i => chosen = i);
            return chosen >= 0 && chosen < labels.Length ? chosen : labels.Length - 1;
        }

        static DialogResult Build(IWin32Window owner, string text, string caption, MessageBoxIcon icon, (string, DialogResult)[] specs, int defIndex,
            Action<int> picked = null)
        {
            var ownerForm = owner as Form ?? (owner as Control)?.FindForm() ?? Form.ActiveForm;
            int dpi = ownerForm != null && ownerForm.IsHandleCreated ? ownerForm.DeviceDpi : 96;
            int S(int v) => (int)Math.Round(v * dpi / 96.0);
            using (var f = new Form())
            {
                f.Text = string.IsNullOrEmpty(caption) ? AppEnv.AppName : caption;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = f.MaximizeBox = false;
                f.ShowInTaskbar = ownerForm == null;
                f.StartPosition = ownerForm != null ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                f.Font = new Font("Segoe UI", 9.5f);
                f.AutoScaleMode = AutoScaleMode.None;
                if (Theme.AppIcon != null) f.Icon = Theme.AppIcon;

                string glyph = icon == MessageBoxIcon.Warning ? "\uE7BA" : icon == MessageBoxIcon.Error ? "\uEA39"
                             : icon == MessageBoxIcon.Question ? "\uE9CE" : icon == MessageBoxIcon.Information ? "\uE946" : null;
                int left = S(22);
                if (glyph != null)
                {
                    var ic = new Label
                    {
                        Text = glyph, Font = Theme.Icons(20f), AutoSize = false, Size = new Size(S(36), S(36)),
                        Location = new Point(S(18), S(20)), TextAlign = ContentAlignment.MiddleCenter,
                        ForeColor = icon == MessageBoxIcon.Warning ? Color.FromArgb(232, 160, 0) : icon == MessageBoxIcon.Error ? Theme.CloseRed : Theme.Accent
                    };
                    f.Controls.Add(ic);
                    left = S(64);
                }
                int maxW = S(420);
                var size = TextRenderer.MeasureText(text ?? "", f.Font, new Size(maxW, int.MaxValue), TextFormatFlags.WordBreak);
                var label = new Label { Text = text, AutoSize = false, Location = new Point(left, S(24)), Size = new Size(Math.Max(S(220), size.Width + S(4)), size.Height + S(4)) };
                f.Controls.Add(label);


                int bw = S(92), bh = S(32), gap = S(8);
                int width = Math.Max(left + label.Width + S(22), specs.Length * (bw + gap) + S(36));
                int y = Math.Max(label.Bottom, glyph != null ? S(58) : 0) + S(20);
                int x = width - S(20) - bw;
                PillButton defaultBtn = null;
                for (int i = specs.Length - 1; i >= 0; i--)
                {
                    int index = i;
                    var b = new PillButton { Text = specs[i].Item1, Size = new Size(bw, bh), Location = new Point(x, y), Primary = i == defIndex };
                    if (picked == null) b.DialogResult = specs[i].Item2;
                    else b.Click += (s, e) => { picked(index); f.DialogResult = DialogResult.OK; };
                    f.Controls.Add(b);
                    if (i == defIndex) defaultBtn = b;
                    // Esc: the last button of your own labels, else the right-most Cancel / No (or the only button)
                    bool cancels = picked != null ? i == specs.Length - 1
                                 : specs[i].Item2 == DialogResult.Cancel || specs[i].Item2 == DialogResult.No || specs.Length == 1;
                    if (cancels && f.CancelButton == null) f.CancelButton = b;
                    x -= bw + gap;
                }
                f.AcceptButton = defaultBtn;
                f.ClientSize = new Size(width, y + bh + S(18));
                Theme.StyleDialog(f);
                f.Shown += (s, e) => { defaultBtn?.Focus(); Sounds.Chime(); };
                Diag.Note("question: " + f.Text + " — " + (text ?? "").Replace("\n", " "));
                var answer = ownerForm != null ? f.ShowDialog(ownerForm) : f.ShowDialog();
                Diag.Note("answered: " + f.Text);
                return answer;
            }
        }
    }

    /// <summary>Chrome-style tab strip that is also the window's title bar.</summary>
    class TabStrip : Control
    {
        public readonly List<BrowserTab> Tabs = new List<BrowserTab>();
        BrowserTab selected;
        public BrowserTab Selected { get => selected; set { selected = value; EnsureVisible(value); } }
        public event Action ListAllClicked;
        public event Action<Point> TabDraggedOutside;   // while a torn-off tab is dragged (screen point)
        int scrollX;                                     // tabs scrolled left when they don't all fit
        int hoverArrow = -1;                             // 0 left, 1 right, 2 list-all
        int dropMarkerIndex = -1;                        // another window's tab is being dragged over this strip
        public event Action<BrowserTab> TabClicked;
        public event Action<BrowserTab> TabCloseClicked;
        public event Action<BrowserTab> TabAudioClicked;            // the speaker icon: mute / unmute
        public event Action<BrowserTab, Point> TabRightClicked;     // tab = null: the empty part of the strip
        public event Action NewTabClicked;
        public event Action TabsReordered;
        /// <summary>A tab was dragged out of the strip and dropped (screen point): open it in another window.</summary>
        public event Action<BrowserTab, Point> TabTornOff;
        /// <summary>The window's only tab is being dragged: move the whole window (and maybe merge it into another).</summary>
        public event Action WindowDragRequested;
        bool tornOff;
        TabGhost ghost;

        // dragging a tab to a new position
        int dragIndex = -1, dragOffset, dragX;
        Point dragStart;
        bool dragging;

        bool windowActive = true;
        public bool WindowActive { get => windowActive; set { windowActive = value; Invalidate(); } }
        public bool IsPrivate;

        int hover = -1;
        bool hoverClose, hoverNew;
        int hoverCaption = -1, pressedCaption = -1; // 0 = minimize, 1 = maximize/restore, 2 = close
        float angle;
        readonly System.Windows.Forms.Timer spinner = new System.Windows.Forms.Timer { Interval = 40 };
        readonly Font captionFont = Theme.Icons(7.5f);
        readonly Font plusFont = Theme.Icons(9f);

        public TabStrip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Font = new Font("Segoe UI", 9f);
            Height = S(42);
            spinner.Tick += (s, e) =>
            {
                angle = (angle + 24) % 360;
                if (!Tabs.Exists(t => t.Loading)) spinner.Stop();
                Invalidate();
            };
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        Color FrameColor => IsPrivate ? Theme.PrivateFrame : windowActive ? Theme.Frame : Theme.FrameInactive;

        public void Insert(int index, BrowserTab tab)
        {
            if (index < 0 || index > Tabs.Count) Tabs.Add(tab); else Tabs.Insert(index, tab);
            Invalidate();
        }

        public void Remove(BrowserTab tab) { Tabs.Remove(tab); hover = -1; scrollX = Math.Min(scrollX, MaxScrollX); Invalidate(); }

        public void LoadingChanged()
        {
            if (Tabs.Exists(t => t.Loading)) spinner.Start();
            Invalidate();
        }

        // ---------------------------------------------------------------- geometry

        int TabTop => S(8);
        int CaptionWidth => S(46) * 3;

        // Tabs shrink down to a minimum width (like Firefox), then the strip scrolls with arrow buttons.
        int MinTabW => S(88);
        int ArrowW => S(32);
        int AvailTabs => Width - S(12) - S(40) - CaptionWidth - S(48); // keep empty space to drag the window
        bool Overflow => Tabs.Count * MinTabW > AvailTabs;
        int RegionLeft => Overflow ? S(6) + ArrowW : S(12);
        int RegionWidth => Overflow ? Math.Max(MinTabW, AvailTabs - 2 * ArrowW - S(4)) : Tabs.Count * TabWidth();
        int RegionRight => RegionLeft + RegionWidth;
        int MaxScrollX => Math.Max(0, Tabs.Count * TabWidth() - RegionWidth);

        int TabWidth()
        {
            if (Tabs.Count == 0) return S(240);
            if (Overflow) return MinTabW;
            return Math.Max(MinTabW, Math.Min(S(240), AvailTabs / Tabs.Count));
        }

        Rectangle TabRect(int i)
        {
            int w = TabWidth();
            int x = dragging && i == dragIndex ? dragX : RegionLeft + i * w - scrollX; // the dragged tab follows the mouse
            return new Rectangle(x, TabTop, w, Height - TabTop);
        }

        Rectangle ArrowRect(int which)
        {
            int h = S(30), y = TabTop + (Height - TabTop - h) / 2 - S(2);
            if (which == 0) return new Rectangle(S(6), y, ArrowW - S(4), h);
            if (which == 1) return new Rectangle(RegionRight + S(2), y, ArrowW - S(4), h);
            return new Rectangle(Width - CaptionWidth - S(40), y, S(34), h); // list all tabs
        }

        void ScrollTabs(int dx)
        {
            int s = Math.Max(0, Math.Min(MaxScrollX, scrollX + dx));
            if (s != scrollX) { scrollX = s; Invalidate(); }
        }

        /// <summary>Scrolls so a tab is fully visible (the selected one, a new one).</summary>
        public void EnsureVisible(BrowserTab t)
        {
            int i = t == null ? -1 : Tabs.IndexOf(t);
            if (i < 0 || !Overflow) { scrollX = Math.Min(scrollX, MaxScrollX); Invalidate(); return; }
            int w = TabWidth(), left = i * w, right = left + w;
            if (left < scrollX) scrollX = left;
            else if (right > scrollX + RegionWidth) scrollX = right - RegionWidth;
            scrollX = Math.Max(0, Math.Min(MaxScrollX, scrollX));
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); EnsureVisible(selected); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (Overflow) ScrollTabs(e.Delta > 0 ? -TabWidth() : TabWidth());
        }

        /// <summary>Insertion index for a tab dropped at this screen point (for tabs coming from other windows).</summary>
        public int DropIndexAt(Point screen)
        {
            var p = PointToClient(screen);
            int w = TabWidth();
            return Math.Max(0, Math.Min(Tabs.Count, (p.X - RegionLeft + scrollX + w / 2) / w));
        }

        public void ShowDropMarker(Point screen) { int i = DropIndexAt(screen); if (i != dropMarkerIndex) { dropMarkerIndex = i; Invalidate(); } }
        public void ClearDropMarker() { if (dropMarkerIndex != -1) { dropMarkerIndex = -1; Invalidate(); } }

        bool ShowAudio(int i) => (Tabs[i].PlayingAudio || Tabs[i].Muted) && TabRect(i).Width >= S(110);

        /// <summary>The speaker on a tab that's playing sound (or muted), just left of the close button.</summary>
        Rectangle AudioRect(int i)
        {
            var r = TabRect(i);
            int s = S(20);
            int right = ShowClose(i) ? CloseRect(r).Left - S(2) : r.Right - S(10);
            return new Rectangle(right - s, r.Top + (r.Height - s) / 2, s, s);
        }

        Rectangle CloseRect(Rectangle r)
        {
            int s = S(20);
            return new Rectangle(r.Right - S(10) - s, r.Top + (r.Height - s) / 2, s, s);
        }

        Rectangle NewRect()
        {
            int s = S(28);
            int x = Overflow ? ArrowRect(1).Right + S(4) : S(12) + Tabs.Count * TabWidth() + S(6);
            return new Rectangle(x, TabTop + (Height - TabTop - s) / 2, s, s);
        }

        Rectangle CaptionRect(int i) => new Rectangle(Width - CaptionWidth + i * S(46), 0, S(46), S(34));

        bool ShowClose(int i) => TabRect(i).Width >= MinTabW || Tabs[i] == Selected;

        bool NewHit(Point p) { var r = NewRect(); return p.X >= r.Left - S(2) && p.X < r.Right + S(2) && p.Y >= 0 && p.Y < Height; }

        /// <summary>The tab under a point. The space above a tab counts too (like Chrome), so a click at the very top still picks it.</summary>
        int HitTab(Point p)
        {
            for (int i = 0; i < Tabs.Count; i++)
            {
                var r = TabRect(i);
                if (Overflow && (p.X < RegionLeft || p.X >= RegionRight)) return -1;
                if (p.X >= r.Left && p.X < r.Right && p.Y >= 0 && p.Y < Height) return i;
            }
            return -1;
        }

        int HitCaption(Point p)
        {
            for (int i = 0; i < 3; i++) if (CaptionRect(i).Contains(p)) return i;
            return -1;
        }

        bool IsMaximized => FindForm()?.WindowState == FormWindowState.Maximized;

        // ---------------------------------------------------------------- window dragging

        const int WM_NCHITTEST = 0x84, HTTRANSPARENT = -1;

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_NCHITTEST)
            {
                long lp = m.LParam.ToInt64();
                var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
                bool topEdge = !IsMaximized && p.Y < S(5);
                bool onSomething = HitTab(p) >= 0 || NewHit(p) || HitCaption(p) >= 0 ||
                    (Overflow && (ArrowRect(0).Contains(p) || ArrowRect(1).Contains(p) || ArrowRect(2).Contains(p)));
                // Empty space and the top resize edge belong to the window: drag, double-click, snap, resize.
                if (topEdge || !onSomething) m.Result = (IntPtr)HTTRANSPARENT;
            }
        }

        // ---------------------------------------------------------------- painting

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(FrameColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            int sel = Tabs.IndexOf(Selected);
            bool overflow = Overflow;
            if (overflow) g.SetClip(new Rectangle(RegionLeft, 0, RegionWidth, Height));

            // separators between inactive, un-hovered tabs
            for (int i = 1; i < Tabs.Count; i++)
            {
                if (i == sel || i - 1 == sel || i == hover || i - 1 == hover) continue;
                var r = TabRect(i);
                using (var p = new Pen(Theme.Separator))
                    g.DrawLine(p, r.Left, r.Top + S(9), r.Left, r.Bottom - S(11));
            }

            for (int i = 0; i < Tabs.Count; i++)
            {
                if (i == sel) continue;
                var r = TabRect(i);
                if (i == hover)
                    Theme.Fill(g, Theme.IsDark ? Color.FromArgb(28, 255, 255, 255) : Color.FromArgb(windowActive ? 26 : 16, 0, 0, 0),
                        new RectangleF(r.Left + S(2), r.Top + S(2), r.Width - S(4), r.Height - S(8)), S(8));
                DrawTabContent(g, i, r, false);
            }

            if (sel >= 0)
            {
                var r = TabRect(sel);
                using (var path = ChromeTabShape(r, S(8)))
                using (var b = new SolidBrush(Theme.Toolbar))
                    g.FillPath(b, path);
                DrawTabContent(g, sel, r, true);
            }
            if (dropMarkerIndex >= 0)
            {
                int x = RegionLeft + dropMarkerIndex * TabWidth() - scrollX;
                Theme.Fill(g, Theme.Accent, new RectangleF(x - S(2), TabTop + S(4), S(4), Height - TabTop - S(10)), S(2));
            }
            g.ResetClip();

            if (overflow)
            {
                string[] arrows = { "\uE76B", "\uE76C", "\uE70D" }; // ‹  ›  ⌄
                for (int k = 0; k < 3; k++)
                {
                    var ar = ArrowRect(k);
                    bool enabled = k == 2 || (k == 0 ? scrollX > 0 : scrollX < MaxScrollX);
                    if (k == hoverArrow && enabled) Theme.Fill(g, Theme.Hover, ar, S(8));
                    TextRenderer.DrawText(g, arrows[k], plusFont, ar, enabled ? Theme.Text : Theme.TextFaint,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }

            // "+" new tab button
            var nr = NewRect();
            if (hoverNew) Theme.Fill(g, Theme.Hover, nr, nr.Width / 2f);
            TextRenderer.DrawText(g, "", plusFont, nr, Theme.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            // window buttons
            string[] glyphs = { "", IsMaximized ? "" : "", "" };
            for (int i = 0; i < 3; i++)
            {
                var cr = CaptionRect(i);
                Color fore = windowActive ? Theme.Text : Theme.TextFaint;
                if (i == hoverCaption)
                {
                    bool down = pressedCaption == i;
                    Color back = i == 2 ? (down ? Color.FromArgb(200, Theme.CloseRed) : Theme.CloseRed)
                                        : (down ? Theme.Pressed : Theme.Hover);
                    using (var b = new SolidBrush(back)) g.FillRectangle(b, cr);
                    if (i == 2) fore = Color.White;
                }
                TextRenderer.DrawText(g, glyphs[i], captionFont, cr, fore,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }

        void DrawTabContent(Graphics g, int i, Rectangle r, bool selected)
        {
            var t = Tabs[i];
            int iconSize = S(16);
            bool compact = r.Width < S(70) && !selected; // very narrow: icon only, centred
            int iconX = compact ? r.Left + (r.Width - iconSize) / 2 : r.Left + S(14);
            var ir = new Rectangle(iconX, r.Top + (r.Height - iconSize) / 2 - S(1), iconSize, iconSize);

            if (t.Loading)
            {
                using (var p = new Pen(Theme.Accent, Math.Max(2f, S(2))))
                {
                    p.StartCap = p.EndCap = LineCap.Round;
                    g.DrawArc(p, Rectangle.Inflate(ir, -S(1), -S(1)), angle, 260);
                }
            }
            else if (t.Favicon != null)
            {
                if (t.Asleep)
                {
                    // a sleeping tab: its icon is faded, like Edge
                    using (var ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 0.45f });
                        g.DrawImage(t.Favicon, ir, 0, 0, t.Favicon.Width, t.Favicon.Height, GraphicsUnit.Pixel, ia);
                    }
                }
                else g.DrawImage(t.Favicon, ir);
            }
            else
            {
                // generic globe
                using (var p = new Pen(Theme.TextFaint, Math.Max(1.2f, DeviceDpi / 80f)))
                {
                    var gr = Rectangle.Inflate(ir, -S(1), -S(1));
                    g.DrawEllipse(p, gr);
                    g.DrawEllipse(p, gr.Left + gr.Width / 4f, gr.Top, gr.Width / 2f, gr.Height);
                    g.DrawLine(p, gr.Left, gr.Top + gr.Height / 2f, gr.Right, gr.Top + gr.Height / 2f);
                }
            }
            if (compact) return;

            bool showClose = ShowClose(i);
            var cr = CloseRect(r);
            int textLeft = ir.Right + S(8);
            int textRight = showClose ? cr.Left - S(4) : r.Right - S(8);
            if (ShowAudio(i))
            {
                var ar = AudioRect(i);
                textRight = ar.Left - S(2);
                if (i == hover && hoverAudio) Theme.Fill(g, Theme.Pressed, ar, ar.Width / 2f);
                TextRenderer.DrawText(g, t.Muted ? "\uE74F" : "\uE767", audioFont, ar, t.Muted ? Theme.CloseRed : Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            if (textRight > textLeft)
            {
                TextRenderer.DrawText(g, t.Title ?? "", Font,
                    new Rectangle(textLeft, r.Top - S(1), textRight - textLeft, r.Height),
                    selected ? Theme.Text : (windowActive ? Theme.TextMuted : Theme.TextFaint),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }

            if (showClose)
            {
                if (i == hover && hoverClose) Theme.Fill(g, Theme.Pressed, cr, cr.Width / 2f);
                float p = S(6.5f);
                using (var pen = new Pen(Theme.TextMuted, Math.Max(1.3f, DeviceDpi / 74f)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, cr.Left + p, cr.Top + p, cr.Right - p, cr.Bottom - p);
                    g.DrawLine(pen, cr.Right - p, cr.Top + p, cr.Left + p, cr.Bottom - p);
                }
            }
        }

        float S(float v) => (float)(v * DeviceDpi / 96.0);
        Font audioFont => audioFontCache ?? (audioFontCache = Theme.Icons(9.5f));
        Font audioFontCache;
        bool hoverAudio;

        /// <summary>Rounded top corners plus the outward "flare" curves at the bottom, like Chrome.</summary>
        static GraphicsPath ChromeTabShape(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.Left - d, r.Bottom - d, d, d, 90, -90);   // bottom-left flare
            p.AddArc(r.Left, r.Top, d, d, 180, 90);              // top-left corner
            p.AddArc(r.Right - d, r.Top, d, d, 270, 90);         // top-right corner
            p.AddArc(r.Right, r.Bottom - d, d, d, 180, -90);     // bottom-right flare
            p.CloseFigure();
            return p;
        }

        // ---------------------------------------------------------------- mouse

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            // the only tab: dragging it anywhere carries the window (shown as a preview), like Firefox
            if (dragIndex >= 0 && e.Button == MouseButtons.Left && Tabs.Count == 1 && !dragging &&
                (Math.Abs(e.X - dragStart.X) >= SystemInformation.DragSize.Width * 2 || Math.Abs(e.Y - dragStart.Y) >= SystemInformation.DragSize.Height * 2))
                dragging = true;
            if (dragIndex >= 0 && e.Button == MouseButtons.Left && dragIndex < Tabs.Count)
            {
                if (!dragging && Math.Abs(e.X - dragStart.X) >= SystemInformation.DragSize.Width * 2) dragging = true;
                if (dragging)
                {
                    int w = TabWidth();
                    // near the ends of a scrolling strip, scroll along
                    if (Overflow) { if (e.X < RegionLeft + S(10)) ScrollTabs(-S(12)); else if (e.X > RegionRight - S(10)) ScrollTabs(S(12)); }
                    int min = Overflow ? RegionLeft : S(12), max = Overflow ? RegionRight - w : S(12) + (Tabs.Count - 1) * w;
                    dragX = Math.Max(min, Math.Min(max, e.X - dragOffset));
                    int target = Math.Max(0, Math.Min(Tabs.Count - 1, (dragX - RegionLeft + scrollX + w / 2) / w));
                    if (target != dragIndex)
                    {
                        var t = Tabs[dragIndex];
                        Tabs.RemoveAt(dragIndex);
                        Tabs.Insert(target, t);
                        dragIndex = target;
                    }
                    hover = dragIndex; hoverClose = false;
                    // dragged well above or below the strip: it will become its own window
                    bool torn = Tabs.Count == 1 || e.Y > Height + S(28) || e.Y < -S(28);
                    if (torn != tornOff)
                    {
                        tornOff = torn;
                        if (torn)
                        {
                            if (ghost == null) { ghost = new TabGhost(Tabs[dragIndex].Title, Tabs[dragIndex].Favicon); CapturePreview(Tabs[dragIndex], ghost); }
                            ghost.ShowAt(Cursor.Position);
                        }
                        else { ghost?.Close(); ghost = null; TabDraggedOutside?.Invoke(new Point(-100000, -100000)); } // clears drop markers
                    }
                    if (tornOff) { ghost?.MoveTo(Cursor.Position); TabDraggedOutside?.Invoke(Cursor.Position); }
                    Invalidate();
                    return;
                }
            }
            int h = HitTab(e.Location);
            bool hc = h >= 0 && ShowClose(h) && CloseRect(TabRect(h)).Contains(e.Location);
            bool hau = h >= 0 && ShowAudio(h) && AudioRect(h).Contains(e.Location);
            if (hau != hoverAudio) { hoverAudio = hau; Invalidate(); }
            bool hn = NewHit(e.Location);
            int hcap = HitCaption(e.Location);
            int ha = !Overflow ? -1 : ArrowRect(0).Contains(e.Location) ? 0 : ArrowRect(1).Contains(e.Location) ? 1 : ArrowRect(2).Contains(e.Location) ? 2 : -1;
            if (h != hover || hc != hoverClose || hn != hoverNew || hcap != hoverCaption || ha != hoverArrow)
            {
                hover = h; hoverClose = hc; hoverNew = hn; hoverCaption = hcap; hoverArrow = ha;
                Invalidate();
            }

        }

        /// <summary>A small picture of the page for the dragged-tab preview, like Firefox.</summary>
        static async void CapturePreview(BrowserTab t, TabGhost g)
        {
            try
            {
                var core = t.Core;
                if (core == null) return;
                var ms = new System.IO.MemoryStream();
                await core.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Jpeg, ms);
                if (g.IsDisposed) return;
                ms.Position = 0;
                using (var img = Image.FromStream(ms)) g.SetPreview(img);
            }
            catch { }
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && dragging) { dragging = false; dragIndex = -1; tornOff = false; ghost?.Close(); ghost = null; Invalidate(); TabsReordered?.Invoke(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hover = -1; hoverClose = hoverNew = false; hoverCaption = pressedCaption = -1; hoverArrow = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int ha = HitTab(e.Location);
            if (ha >= 0 && ShowAudio(ha) && AudioRect(ha).Contains(e.Location)) { TabAudioClicked?.Invoke(Tabs[ha]); return; }
            pressedCaption = HitCaption(e.Location);
            if (pressedCaption >= 0) { Invalidate(); return; }
            if (Overflow)
            {
                if (ArrowRect(0).Contains(e.Location)) { ScrollTabs(-TabWidth() * 2); return; }
                if (ArrowRect(1).Contains(e.Location)) { ScrollTabs(TabWidth() * 2); return; }
                if (ArrowRect(2).Contains(e.Location)) { ListAllClicked?.Invoke(); return; }
            }
            int h = HitTab(e.Location);
            if (h >= 0 && !(ShowClose(h) && CloseRect(TabRect(h)).Contains(e.Location)))
            {
                TabClicked?.Invoke(Tabs[h]);
                dragIndex = h;
                dragStart = e.Location;
                dragOffset = e.X - TabRect(h).Left;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left && dragIndex >= 0)
            {
                bool wasDragging = dragging, wasTorn = tornOff;
                int idx = dragIndex;
                dragging = false;
                dragIndex = -1;
                tornOff = false;
                ghost?.Close(); ghost = null;
                if (wasDragging)
                {
                    Invalidate();
                    if (wasTorn && idx >= 0 && idx < Tabs.Count) TabTornOff?.Invoke(Tabs[idx], Cursor.Position);
                    else TabsReordered?.Invoke();
                    return;
                }
            }
            int h = HitTab(e.Location);
            if (e.Button == MouseButtons.Left && pressedCaption >= 0)
            {
                int c = pressedCaption;
                pressedCaption = -1;
                Invalidate();
                var form = FindForm();
                if (form == null || HitCaption(e.Location) != c) return;
                hoverCaption = -1;
                if (c == 0) form.WindowState = FormWindowState.Minimized;
                else if (c == 1) form.WindowState = IsMaximized ? FormWindowState.Normal : FormWindowState.Maximized;
                else form.Close();
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                if (h >= 0 && ShowClose(h) && CloseRect(TabRect(h)).Contains(e.Location))
                {
                    var t = Tabs[h]; hover = -1; TabCloseClicked?.Invoke(t);
                }
                else if (NewHit(e.Location)) NewTabClicked?.Invoke();
            }
            else if (e.Button == MouseButtons.Middle && h >= 0)
            {
                var t = Tabs[h]; hover = -1; TabCloseClicked?.Invoke(t);
            }
            else if (e.Button == MouseButtons.Right && HitCaption(e.Location) < 0)
                TabRightClicked?.Invoke(h >= 0 ? Tabs[h] : null, PointToScreen(e.Location));
        }
    }

    /// <summary>A small window-like preview (title + picture of the page) that follows the mouse while a tab is dragged out.</summary>
    class TabGhost : Form
    {
        readonly string title;
        readonly Image icon;
        Image preview;
        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        int HeaderH => S(32);

        public TabGhost(string title, Image icon)
        {
            this.title = title ?? "";
            // own copy: the tab's icon can be replaced (and disposed) while the preview is showing
            try { this.icon = icon == null ? null : new Bitmap(icon); } catch { this.icon = null; }
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Opacity = 0.92;
            DoubleBuffered = true;
            BackColor = Theme.Toolbar;
            ClientSize = new Size(S(280), HeaderH + S(150));
            Theme.RoundCorners(this);
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x20 | 0x80; cp.ClassStyle |= 0x20000; return cp; } // no-activate, click-through, tool window, shadow
        }

        public void ShowAt(Point p) { MoveTo(p); if (!Visible) Show(); }
        public void MoveTo(Point p) => Location = new Point(p.X - S(30), p.Y + S(12));

        public void SetPreview(Image img)
        {
            if (img == null || img.Width <= 0) return;
            int w = S(280) - S(12);
            int h = Math.Max(S(60), Math.Min(S(190), w * img.Height / img.Width));
            var bmp = new Bitmap(w, h);
            using (var g = Graphics.FromImage(bmp))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                // fill the width, crop the bottom if the page is very tall
                int srcH = Math.Min(img.Height, img.Width * h / w);
                g.DrawImage(img, new Rectangle(0, 0, w, h), new Rectangle(0, 0, img.Width, srcH), GraphicsUnit.Pixel);
            }
            preview?.Dispose();
            preview = bmp;
            ClientSize = new Size(S(280), HeaderH + h + S(6));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int x = S(10);
            if (icon != null) { try { g.DrawImage(icon, x, (HeaderH - S(16)) / 2, S(16), S(16)); } catch { } x += S(24); }
            TextRenderer.DrawText(g, title, Font, new Rectangle(x, 0, Width - x - S(10), HeaderH), Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            var pr = new Rectangle(S(6), HeaderH, Width - S(12), Height - HeaderH - S(6));
            if (preview != null) g.DrawImage(preview, pr.Location);
            else Theme.Fill(g, Theme.Omnibox, pr, S(6));
            if (Theme.IsWindows11) using (var pen = new Pen(Theme.Border)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(g, this);
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { preview?.Dispose(); icon?.Dispose(); base.OnFormClosed(e); }
    }

    /// <summary>Row under the tabs: nav buttons | address box (fills the middle) | extensions and menu.</summary>
    class NavBar : Panel
    {
        public readonly ToolStrip LeftStrip = NewStrip();
        public readonly ToolStrip RightStrip = NewStrip();
        public readonly AddressBox Address = new AddressBox();

        static ToolStrip NewStrip() => new ToolStrip
        {
            Dock = DockStyle.None,
            AutoSize = true,
            LayoutStyle = ToolStripLayoutStyle.HorizontalStackWithOverflow,
            CanOverflow = false,
            GripStyle = ToolStripGripStyle.Hidden,
            Renderer = new FlatRenderer(),
            BackColor = Theme.Toolbar,
            Padding = Padding.Empty
        };

        public NavBar()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Toolbar;
            Height = S(46);
            Controls.Add(LeftStrip);
            Controls.Add(Address);
            Controls.Add(RightStrip);
            LeftStrip.SizeChanged += (s, e) => PerformLayout();
            RightStrip.SizeChanged += (s, e) => PerformLayout();
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public void ApplyTheme()
        {
            BackColor = LeftStrip.BackColor = RightStrip.BackColor = Theme.Toolbar;
            Address.ApplyTheme();
            Invalidate(true);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = S(6);
            var lp = LeftStrip.GetPreferredSize(Size.Empty);
            var rp = RightStrip.GetPreferredSize(Size.Empty);
            LeftStrip.SetBounds(pad, (Height - lp.Height) / 2, lp.Width, lp.Height);
            RightStrip.SetBounds(Width - pad - rp.Width, (Height - rp.Height) / 2, rp.Width, rp.Height);
            int left = pad + lp.Width + S(6);
            int right = Width - pad - rp.Width - S(8);
            int h = S(36);
            Address.SetBounds(left, (Height - h) / 2, Math.Max(S(80), right - left), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var p = new Pen(Theme.Border))
                e.Graphics.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    /// <summary>Rounded "omnibox": site icon on the left, URL text, bookmark star on the right, focus ring.</summary>
    class AddressBox : Control
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None };
        readonly Font iconFont = Theme.Icons(9.5f);
        readonly Font starFont = Theme.Icons(11f);
        bool hovered, starHover;
        string glyph = "\uE721";
        bool showStar, starred;

        public event EventHandler StarClicked;
        public event EventHandler ZoomClicked;
        public event EventHandler SiteInfoClicked;     // the padlock / site icon on the left
        bool iconHover;
        public Rectangle IconRect => new Rectangle(S(6), (Height - S(28)) / 2, S(32), S(28));

        string zoomText;
        bool zoomHover;
        readonly Font zoomFont = new Font("Segoe UI", 8.5f);
        /// <summary>"90%" when the page is zoomed (shown like Chrome, left of the star); null at 100%.</summary>
        public string ZoomText { get => zoomText; set { if (zoomText != value) { zoomText = value; PerformLayout(); Invalidate(); } } }
        public Rectangle ZoomRect => zoomText == null ? Rectangle.Empty
            : new Rectangle((showStar ? StarRect.Left : Width - S(8)) - S(62), (Height - S(26)) / 2, S(58), S(26));

        /// <summary>Icon shown at the left: search, padlock or info.</summary>
        public string Glyph { get => glyph; set { if (glyph != value) { glyph = value; Invalidate(); } } }
        public bool ShowStar { get => showStar; set { if (showStar != value) { showStar = value; PerformLayout(); Invalidate(); } } }
        public bool Starred { get => starred; set { if (starred != value) { starred = value; Invalidate(); } } }
        Image logo;
        bool showLogo;
        public Image Logo { get => logo; set { logo = value; Invalidate(); } }
        public bool ShowLogo { get => showLogo; set { if (showLogo != value) { showLogo = value; Invalidate(); } } }

        string placeholder = "Search Google or type a URL";
        public string Placeholder
        {
            get => placeholder;
            set { placeholder = value; if (Box.IsHandleCreated) SendMessage(Box.Handle, 0x1501, (IntPtr)1, value); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        public AddressBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Box.Font = new Font("Segoe UI", 10.5f);
            Controls.Add(Box);
            ApplyTheme();
            Box.GotFocus += (s, e) => { Box.BackColor = Theme.OmniboxFocus; Invalidate(); };
            Box.LostFocus += (s, e) => { Box.BackColor = hovered ? Theme.OmniboxHover : Theme.Omnibox; Invalidate(); };
            Box.MouseEnter += (s, e) => SetHover(true);
            Box.MouseLeave += (s, e) => SetHover(ClientRectangle.Contains(PointToClient(MousePosition)));
            // grey placeholder text, like Chrome's "Search Google or type a URL" (EM_SETCUEBANNER)
            Box.HandleCreated += (s, e) => SendMessage(Box.Handle, 0x1501, (IntPtr)1, placeholder);
            Cursor = Cursors.IBeam;
        }

        public void ApplyTheme()
        {
            Box.ForeColor = Theme.Text;
            Box.BackColor = Box.Focused ? Theme.OmniboxFocus : hovered ? Theme.OmniboxHover : Theme.Omnibox;
            Invalidate();
        }

        void SetHover(bool on)
        {
            if (hovered == on) return;
            hovered = on;
            if (!Box.Focused) Box.BackColor = on ? Theme.OmniboxHover : Theme.Omnibox;
            Invalidate();
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        Rectangle StarRect => new Rectangle(Width - S(38), (Height - S(30)) / 2, S(30), S(30));

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHover(true); }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            starHover = zoomHover = iconHover = false;
            SetHover(ClientRectangle.Contains(PointToClient(MousePosition)));
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool h = showStar && StarRect.Contains(e.Location);
            bool z = zoomText != null && ZoomRect.Contains(e.Location);
            bool ic = IconRect.Contains(e.Location);
            Cursor = h || z || ic ? Cursors.Default : Cursors.IBeam;
            if (h != starHover || z != zoomHover || ic != iconHover) { starHover = h; zoomHover = z; iconHover = ic; Invalidate(); }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int h = Box.PreferredHeight;
            int right = (showStar ? S(44) : S(16)) + (zoomText != null ? S(64) : 0);
            Box.SetBounds(S(40), (Height - h) / 2, Math.Max(10, Width - S(40) - right), h);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (showStar && StarRect.Contains(e.Location)) { StarClicked?.Invoke(this, EventArgs.Empty); return; }
            if (zoomText != null && ZoomRect.Contains(e.Location)) { ZoomClicked?.Invoke(this, EventArgs.Empty); return; }
            if (IconRect.Contains(e.Location)) { SiteInfoClicked?.Invoke(this, EventArgs.Empty); return; }
            Box.Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? Theme.Toolbar);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color fill = Box.Focused ? Theme.OmniboxFocus : hovered ? Theme.OmniboxHover : Theme.Omnibox;
            using (var path = Theme.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (Box.Focused)
                    using (var p = new Pen(Theme.Accent, Math.Max(1.6f, DeviceDpi / 60f))) g.DrawPath(p, path);
            }
            if (iconHover) Theme.Fill(g, Theme.Pressed, IconRect, IconRect.Height / 2f);
            var ir = new Rectangle(S(10), 0, S(24), Height);
            if (showLogo && logo != null)
                g.DrawImage(logo, ir.Left + (ir.Width - logo.Width) / 2, (Height - logo.Height) / 2, logo.Width, logo.Height);
            else
                TextRenderer.DrawText(g, glyph, iconFont, ir, Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            if (zoomText != null)
            {
                var zr = ZoomRect;
                Theme.Fill(g, zoomHover ? Theme.Pressed : Theme.Hover, zr, zr.Height / 2f);
                var gr = new Rectangle(zr.Left + S(6), zr.Top, S(16), zr.Height);
                TextRenderer.DrawText(g, "\uE71E", iconFont, gr, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g, zoomText, zoomFont, new Rectangle(gr.Right, zr.Top, zr.Right - gr.Right - S(4), zr.Height), Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (showStar)
            {
                var sr = StarRect;
                if (starHover) Theme.Fill(g, Theme.Hover, sr, sr.Width / 2f);
                TextRenderer.DrawText(g, starred ? "\uE735" : "\uE734", starFont, sr, starred ? Theme.Accent : Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    class MenuColors : ProfessionalColorTable
    {
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Theme.MenuHover;
        public override Color MenuItemSelected => Theme.MenuHover;
        public override Color MenuItemSelectedGradientBegin => Theme.MenuHover;
        public override Color MenuItemSelectedGradientEnd => Theme.MenuHover;
        public override Color MenuItemPressedGradientBegin => Theme.MenuHover;
        public override Color MenuItemPressedGradientMiddle => Theme.MenuHover;
        public override Color MenuItemPressedGradientEnd => Theme.MenuHover;
        public override Color ToolStripDropDownBackground => Theme.MenuBack;
        public override Color ImageMarginGradientBegin => Theme.MenuBack;
        public override Color ImageMarginGradientMiddle => Theme.MenuBack;
        public override Color ImageMarginGradientEnd => Theme.MenuBack;
        public override Color SeparatorDark => Theme.Border;
        public override Color SeparatorLight => Theme.MenuBack;
        public override Color CheckBackground => Theme.MenuHover;
        public override Color CheckSelectedBackground => Theme.MenuHover;
        public override Color CheckPressedBackground => Theme.MenuHover;
        public override Color ButtonSelectedBorder => Theme.MenuHover;
    }

    /// <summary>Flat look: round hover circles on toolbar buttons, clean white menus with rounded highlights.</summary>
    class FlatRenderer : ToolStripProfessionalRenderer
    {
        public FlatRenderer() : base(new MenuColors()) { RoundedEdges = false; }

        protected override void Initialize(ToolStrip toolStrip)
        {
            base.Initialize(toolStrip);
            toolStrip.ShowItemToolTips = false; // no hover text on toolbars, the bookmarks bar or menus
            if (toolStrip is ToolStripDropDown dd) PopupGuard.Watch(dd); // close when the page is clicked
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (!(e.ToolStrip is ToolStripDropDown)) return;
            if (!Theme.IsWindows11) { Theme.DrawPopupBorder(e.Graphics, e.ToolStrip); return; }
            using (var p = new Pen(Theme.Border))
                e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(e.ToolStrip is ToolStripDropDown ? Theme.MenuBack : e.ToolStrip.BackColor))
                e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.MenuBack)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) => RenderRound(e);
        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) => RenderRound(e);

        static void RenderRound(ToolStripItemRenderEventArgs e)
        {
            var item = e.Item;
            var r = new RectangleF(1, 1, item.Width - 2, item.Height - 2);
            if (item.Tag as string == "accent")
            {
                Color c = item.Pressed ? ControlPaint.Dark(item.BackColor, 0.15f)
                        : item.Selected ? ControlPaint.Dark(item.BackColor, 0.05f) : item.BackColor;
                Theme.Fill(e.Graphics, c, r, r.Height / 2);
                return;
            }
            bool open = item is ToolStripDropDownItem dd && dd.DropDown.Visible;
            if (item.Pressed || open) Theme.Fill(e.Graphics, Theme.Pressed, r, Math.Min(r.Width, r.Height) / 2);
            else if ((item.Selected && item.Enabled) || (item is ToolStripButton tb && tb.Checked)) Theme.Fill(e.Graphics, Theme.Hover, r, Math.Min(r.Width, r.Height) / 2);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.IsOnDropDown) { base.OnRenderMenuItemBackground(e); return; }
            if (!e.Item.Selected || !e.Item.Enabled) return;
            var r = new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
            Theme.Fill(e.Graphics, Theme.MenuHover, r, 6);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            if (!e.Item.IsOnDropDown) { base.OnRenderSeparator(e); return; }
            int y = e.Item.Height / 2;
            using (var p = new Pen(Theme.Border)) e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            if (e.Item.Tag as string == "accent") e.TextColor = Theme.AccentText;
            else e.TextColor = e.Item.Enabled ? Theme.Text : Theme.TextFaint;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Theme.TextMuted;
            base.OnRenderArrow(e);
        }
    }
}

namespace Swiftlet
{
    /// <summary>Chrome-style find bar that floats at the top-right of the page.</summary>
    class FindBar : Control
    {
        public readonly TextBox Box = new TextBox { BorderStyle = BorderStyle.None };
        readonly Label count = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleRight };
        readonly Button prev = new PillButton(), next = new PillButton(), close = new PillButton();

        public event Action<string, bool> Search;   // text, backwards
        public event Action Closed;

        public FindBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            Size = new Size(S(380), S(48));
            Box.Font = new Font("Segoe UI", 10f);
            count.Font = new Font("Segoe UI", 9f);
            var icons = Theme.Icons(9f);
            SetupButton(prev, "", "Previous (Shift+Enter)", icons, () => Search?.Invoke(Box.Text, true));
            SetupButton(next, "", "Next (Enter)", icons, () => Search?.Invoke(Box.Text, false));
            SetupButton(close, "", "Close (Esc)", icons, () => Closed?.Invoke());
            Controls.AddRange(new Control[] { Box, count, prev, next, close });
            Box.TextChanged += (s, e) => Search?.Invoke(Box.Text, false);
            Box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Search?.Invoke(Box.Text, e.Shift); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Closed?.Invoke(); }
            };
            ApplyTheme();
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        void SetupButton(Button b, string glyph, string tip, Font font, Action click)
        {
            b.Text = glyph; b.Font = font; b.FlatStyle = FlatStyle.Flat; b.TabStop = false;
            b.FlatAppearance.BorderSize = 0;
            b.Click += (s, e) => click();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Toolbar;
            Box.BackColor = Theme.Toolbar; Box.ForeColor = Theme.Text;
            count.BackColor = Theme.Toolbar;
            foreach (var b in new[] { prev, next, close })
            {
                b.BackColor = Theme.Toolbar; b.ForeColor = Theme.Text;
                b.FlatAppearance.MouseOverBackColor = Theme.MenuHover;
                b.FlatAppearance.MouseDownBackColor = Theme.MenuHover;
            }
            Invalidate();
        }

        public void SetCount(int current, int total)
        {
            count.Text = Box.Text.Length == 0 ? "" : total == 0 ? "0/0" : current + "/" + total;
            count.ForeColor = total == 0 && Box.Text.Length > 0 ? Theme.CloseRed : Theme.TextFaint;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int b = S(32), y = (Height - b) / 2;
            close.SetBounds(Width - S(8) - b, y, b, b);
            next.SetBounds(close.Left - S(2) - b, y, b, b);
            prev.SetBounds(next.Left - S(2) - b, y, b, b);
            count.SetBounds(prev.Left - S(64), 0, S(58), Height);
            int h = Box.PreferredHeight;
            Box.SetBounds(S(16), (Height - h) / 2, count.Left - S(20), h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Toolbar);
            using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            using (var p = new Pen(Theme.Border)) g.DrawLine(p, prev.Left - S(6), S(12), prev.Left - S(6), Height - S(12));
        }
    }
}
