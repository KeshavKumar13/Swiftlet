using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>
    /// The panel under the padlock: whether the connection is secure, and in Tor windows the Tor circuit for
    /// the site (entry, middle and exit relay with their countries), like Tor Browser.
    /// </summary>
    class SiteInfoPanel : Form
    {
        readonly FlowLayoutPanel body = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public SiteInfoPanel()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.MenuBack;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 9.5f);
            KeyPreview = true;
            body.Padding = new Padding(S(16), S(12), S(16), S(12));
            body.Location = new Point(1, 1);
            Controls.Add(body);
            body.SizeChanged += (s, e) => ClientSize = new Size(Math.Max(S(320), body.Width) + 2, body.Height + 2);
            Theme.RoundCorners(this);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; } // shadow
        }

        public void Clear() { body.Controls.Clear(); }

        public Label AddText(string text, bool bold = false, bool muted = false, Color? color = null, int top = 0)
        {
            var l = new Label
            {
                Text = text, AutoSize = true, MaximumSize = new Size(S(330), 0),
                Font = bold ? new Font("Segoe UI Semibold", 10f) : Font,
                ForeColor = color ?? (muted ? Theme.TextMuted : Theme.Text),
                Margin = new Padding(0, S(top), 0, S(2))
            };
            body.Controls.Add(l);
            return l;
        }

        /// <summary>One relay row: "● Germany  198.51.100.7  Guard".</summary>
        public void AddHop(string role, string country, string detail, bool last)
        {
            var row = new Panel { Size = new Size(S(330), S(40)), Margin = new Padding(0) };
            row.Paint += (s, e) =>
            {
                var g = e.Graphics;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                int cx = S(8);
                using (var p = new Pen(Theme.Accent, S(2)))
                {
                    if (!last) g.DrawLine(p, cx, S(20), cx, S(40));
                    g.DrawLine(p, cx, 0, cx, S(20));
                }
                using (var b = new SolidBrush(Theme.Accent)) g.FillEllipse(b, cx - S(5), S(15), S(10), S(10));
                TextRenderer.DrawText(g, country, new Font("Segoe UI Semibold", 9.5f), new Point(S(24), S(3)), Theme.Text);
                TextRenderer.DrawText(g, role + (string.IsNullOrEmpty(detail) ? "" : "  ·  " + detail), new Font("Segoe UI", 8.5f), new Point(S(24), S(21)), Theme.TextMuted);
            };
            body.Controls.Add(row);
        }

        /// <summary>Width of a full line in the panel.</summary>
        public int RowWidth => S(330);

        public void Add(Control c) => body.Controls.Add(c);

        /// <summary>A group of lines that can grow later (keeps its place in the panel).</summary>
        public FlowLayoutPanel AddBox()
        {
            var box = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), Padding = new Padding(0)
            };
            body.Controls.Add(box);
            return box;
        }

        public void AddSeparator(Control into = null)
        {
            var line = new Panel { Size = new Size(RowWidth, 1), Margin = new Padding(0, S(8), 0, S(8)), BackColor = Theme.Separator };
            (into ?? body).Controls.Add(line);
        }

        public PillButton AddButton(string text, bool primary, Action onClick)
        {
            var b = new PillButton { Text = text, Primary = primary, AutoSize = false, Size = new Size(S(170), S(32)), Margin = new Padding(0, S(10), 0, 0) };
            b.Click += (s, e) => onClick();
            body.Controls.Add(b);
            return b;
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

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Theme.IsWindows11) using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(e.Graphics, this);
        }
    }
}
