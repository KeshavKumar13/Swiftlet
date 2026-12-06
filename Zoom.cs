using System;
using System.Drawing;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>Chrome-style zoom bubble under the address bar: "90%  [−] [+]  Reset". Hides itself after a moment.</summary>
    class ZoomBubble : Form
    {
        readonly Label label = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft };
        readonly PillButton minus = new PillButton { Text = "−" }, plus = new PillButton { Text = "+" }, reset = new PillButton { Text = "Reset" };
        readonly Timer hide = new Timer { Interval = 2500 };
        public event Action ZoomIn, ZoomOut, Reset;

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        public ZoomBubble()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.MenuBack;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 10f);
            label.ForeColor = Theme.Text;
            var big = new Font("Segoe UI", 12f);
            minus.Font = plus.Font = big;
            label.SetBounds(S(16), S(10), S(70), S(32));
            minus.SetBounds(S(88), S(10), S(36), S(32));
            plus.SetBounds(S(128), S(10), S(36), S(32));
            reset.SetBounds(S(172), S(10), S(72), S(32));
            Controls.AddRange(new Control[] { label, minus, plus, reset });
            ClientSize = new Size(S(258), S(52));
            minus.Click += (s, e) => { ZoomOut?.Invoke(); Poke(); };
            plus.Click += (s, e) => { ZoomIn?.Invoke(); Poke(); };
            reset.Click += (s, e) => { Reset?.Invoke(); Poke(); };
            hide.Tick += (s, e) =>
            {
                if (Bounds.Contains(Cursor.Position)) return; // keep it while the mouse is on it
                hide.Stop();
                Close();
            };
            Theme.RoundCorners(this);
        }

        protected override bool ShowWithoutActivation => true; // don't take the focus from the page
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000; cp.ClassStyle |= 0x20000; return cp; } // no-activate, shadow
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
            base.WndProc(ref m);
        }

        public void SetPercent(int pct)
        {
            label.Text = pct + "%";
            reset.Enabled = pct != 100;
            reset.Invalidate();
        }

        /// <summary>Restart the hide countdown.</summary>
        public void Poke()
        {
            hide.Stop();
            hide.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Theme.IsWindows11) using (var p = new Pen(Theme.Border)) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(e.Graphics, this);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            hide.Dispose();
            base.OnFormClosed(e);
        }
    }
}
