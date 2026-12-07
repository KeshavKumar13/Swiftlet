using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Swiftlet
{
    class Suggestion
    {
        public string Kind;      // "search", "visit", "history", "bookmark", "suggest"
        public string Title;     // what's shown in bold
        public string Detail;    // the grey part (address, "Search with Google")
        public string Target;    // the URL opened when chosen
        public string Fill;      // what goes into the address bar when the row is highlighted
    }

    /// <summary>
    /// What the address bar offers while you type: the site it would complete to, matching history and
    /// bookmarks, and the search engine's own suggestions (not in private or Tor windows).
    /// </summary>
    static class Suggest
    {
        static readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

        static string Bare(string url)
        {
            string u = url ?? "";
            int i = u.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0) u = u.Substring(i + 3);
            if (u.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) u = u.Substring(4);
            return u;
        }

        static string Host(string url)
        {
            string b = Bare(url);
            int i = b.IndexOfAny(new[] { '/', '?', '#' });
            return i >= 0 ? b.Substring(0, i) : b;
        }

        static bool LooksLikeUrl(string t) =>
            t.IndexOf(' ') < 0 && (t.Contains("://") || (t.Contains(".") && !t.EndsWith(".")) || t.StartsWith("localhost", StringComparison.OrdinalIgnoreCase));

        /// <summary>The address the typed text completes to (inline, like Firefox: "goo" → "google.com/"), or null.</summary>
        public static string InlineCompletion(string typed)
        {
            string t = (typed ?? "").Trim().ToLowerInvariant();
            if (t.Length < 2 || t.IndexOf(' ') >= 0 || t.Contains("://")) return null;
            if (t.StartsWith("www.")) t = t.Substring(4);
            // most visited sites whose address starts with what was typed
            var hosts = History.All.Select(h => Host(h.Url).ToLowerInvariant())
                .Concat(Bookmarks.Links().Select(b => Host(b.Url).ToLowerInvariant()))
                .Where(h => h.Length > t.Length && h.StartsWith(t, StringComparison.Ordinal))
                .GroupBy(h => h).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            return hosts == null ? null : hosts + "/";
        }

        static int Recency(long ms)
        {
            long now = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
            return (int)Math.Max(0, 60 - (now - ms) / 86400000L); // visited in the last two months: a small bonus
        }

        /// <summary>History and bookmark matches, best first.</summary>
        public static List<Suggestion> Local(string typed, int max)
        {
            string q = (typed ?? "").Trim();
            if (q.Length == 0) return new List<Suggestion>();
            var words = q.ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool Matches(string title, string url)
            {
                string hay = ((title ?? "") + " " + Bare(url)).ToLowerInvariant();
                return words.All(w => hay.Contains(w));
            }
            var marks = Bookmarks.Links().Where(b => Matches(b.Title, b.Url))
                .Select(b => new { b.Url, b.Title, Score = 1000 + (Bare(b.Url).StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 500 : 0), Kind = "bookmark" });
            var visits = History.All.Where(h => Matches(h.Title, h.Url)).GroupBy(h => h.Url)
                .Select(g => new { Url = g.Key, Title = g.Last().Title, Score = g.Count() * 10 + Recency(g.Max(x => x.Time))
                    + (Bare(g.Key).StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 500 : 0), Kind = "history" });
            return marks.Concat(visits).GroupBy(x => x.Url).Select(g => g.OrderByDescending(x => x.Score).First())
                .OrderByDescending(x => x.Score).Take(max)
                .Select(x => new Suggestion { Kind = x.Kind, Title = string.IsNullOrWhiteSpace(x.Title) ? Bare(x.Url) : x.Title, Detail = Bare(x.Url).TrimEnd('/'), Target = x.Url, Fill = x.Url })
                .ToList();
        }

        /// <summary>The search engine's own suggestions (OpenSearch format: ["query", ["s1", "s2", …]]).</summary>
        public static async Task<List<string>> RemoteAsync(string typed)
        {
            string q = Uri.EscapeDataString(typed.Trim());
            string url;
            switch (AppSettings.Current.SearchEngine)
            {
                case "bing": url = "https://api.bing.com/osjson.aspx?query=" + q; break;
                case "duckduckgo": url = "https://duckduckgo.com/ac/?type=list&q=" + q; break;
                case "brave": url = "https://search.brave.com/api/suggest?q=" + q; break;
                default: url = "https://suggestqueries.google.com/complete/search?client=firefox&q=" + q; break;
            }
            try
            {
                string json = await http.GetStringAsync(url);
                var arr = new JavaScriptSerializer().DeserializeObject(json) as object[];
                if (arr != null && arr.Length > 1 && arr[1] is object[] list)
                    return list.OfType<string>().Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            }
            catch { }
            return new List<string>();
        }

        /// <summary>The first row: where Enter goes (the completed site, the typed address, or a search).</summary>
        public static Suggestion Heuristic(string typed, string completion)
        {
            var st = AppSettings.Current;
            if (completion != null)
                return new Suggestion { Kind = "visit", Title = completion.TrimEnd('/'), Detail = "Visit", Target = "https://" + completion, Fill = completion };
            string t = typed.Trim();
            if (LooksLikeUrl(t))
                return new Suggestion { Kind = "visit", Title = t, Detail = "Visit", Target = t, Fill = t };
            return new Suggestion
            {
                Kind = "search", Title = t, Detail = "Search with " + st.SearchName,
                Target = string.Format(st.SearchTemplate, Uri.EscapeDataString(t)), Fill = t
            };
        }

        public static Suggestion SearchRow(string text) => new Suggestion
        {
            Kind = "suggest", Title = text, Target = string.Format(AppSettings.Current.SearchTemplate, Uri.EscapeDataString(text)), Fill = text
        };
    }

    /// <summary>The list under the address bar. It never takes the focus, so typing carries on in the address bar.</summary>
    class SuggestPopup : Form
    {
        List<Suggestion> rows = new List<Suggestion>();
        public int Selected = -1;
        int hover = -1;
        string query = "";
        readonly Font titleFont = new Font("Segoe UI", 10f), boldFont = new Font("Segoe UI Semibold", 10f), detailFont = new Font("Segoe UI", 9f), iconFont = Theme.Icons(11f);
        public event Action<Suggestion, bool> Chosen; // (row, in a new tab)

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);
        int RowH => S(36);

        public SuggestPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Theme.MenuBack;
            Theme.RoundCorners(this);
        }

        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80; cp.ClassStyle |= 0x20000; return cp; } // no-activate, tool window, shadow
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // clicks don't take the focus from the address bar
            base.WndProc(ref m);
        }

        public Suggestion Current => Selected >= 0 && Selected < rows.Count ? rows[Selected] : null;
        public int Count => rows.Count;

        public void SetRows(List<Suggestion> list, string typed, Rectangle under)
        {
            rows = list;
            query = typed ?? "";
            if (Selected >= rows.Count) Selected = rows.Count - 1;
            if (rows.Count == 0) { Hide(); return; }
            var size = new Size(under.Width, rows.Count * RowH + S(12));
            Bounds = new Rectangle(under.Left, under.Bottom + S(4), size.Width, size.Height);
            if (!Visible) Show();
            Invalidate();
        }

        public void MoveSelection(int delta)
        {
            if (rows.Count == 0) return;
            Selected += delta;                       // -1 = back to what was typed
            if (Selected < -1) Selected = rows.Count - 1;
            if (Selected >= rows.Count) Selected = -1;
            Invalidate();
        }

        Rectangle RowRect(int i) => new Rectangle(S(6), S(6) + i * RowH, ClientSize.Width - S(12), RowH);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.MenuBack);
            if (Theme.IsWindows11) using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(g, this);
            for (int i = 0; i < rows.Count; i++)
            {
                var r = RowRect(i);
                var row = rows[i];
                if (i == Selected) Theme.Fill(g, Theme.Pressed, r, S(8));
                else if (i == hover) Theme.Fill(g, Theme.MenuHover, r, S(8));
                string glyph = row.Kind == "history" ? "" : row.Kind == "bookmark" ? "" : row.Kind == "visit" ? "" : "";
                Image fav = row.Kind == "history" || row.Kind == "bookmark" || row.Kind == "visit" ? Favicons.Get(row.Target) : null;
                var ir = new Rectangle(r.Left + S(10), r.Top, S(20), r.Height);
                if (fav != null) try { g.DrawImage(fav, ir.Left + (ir.Width - S(16)) / 2, r.Top + (r.Height - S(16)) / 2, S(16), S(16)); } catch { fav = null; }
                if (fav == null) TextRenderer.DrawText(g, glyph, iconFont, ir, Theme.TextMuted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                int x = r.Left + S(42);
                var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                // the part that matches what was typed is plain; the rest is bold, like Chrome and Firefox
                string title = row.Title ?? "";
                int maxTitle = r.Right - x - S(12) - (string.IsNullOrEmpty(row.Detail) ? 0 : Math.Min(S(260), TextRenderer.MeasureText(row.Detail, detailFont).Width + S(30)));
                if (row.Kind == "suggest" && title.StartsWith(query, StringComparison.OrdinalIgnoreCase) && query.Length > 0 && query.Length < title.Length)
                {
                    string a = title.Substring(0, query.Length), b = title.Substring(query.Length);
                    int wa = TextRenderer.MeasureText(g, a, titleFont, Size.Empty, flags).Width;
                    TextRenderer.DrawText(g, a, titleFont, new Rectangle(x, r.Top, wa, r.Height), Theme.Text, flags);
                    TextRenderer.DrawText(g, b, boldFont, new Rectangle(x + wa, r.Top, Math.Max(0, maxTitle - wa), r.Height), Theme.Text, flags | TextFormatFlags.EndEllipsis);
                    x += wa + TextRenderer.MeasureText(g, b, boldFont, Size.Empty, flags).Width;
                }
                else
                {
                    var f = row.Kind == "suggest" ? titleFont : boldFont;
                    int w = Math.Min(maxTitle, TextRenderer.MeasureText(g, title, f, Size.Empty, flags).Width);
                    TextRenderer.DrawText(g, title, f, new Rectangle(x, r.Top, w, r.Height), Theme.Text, flags | TextFormatFlags.EndEllipsis);
                    x += w;
                }
                if (!string.IsNullOrEmpty(row.Detail))
                    TextRenderer.DrawText(g, "  ·  " + row.Detail, detailFont, new Rectangle(x, r.Top, Math.Max(0, r.Right - x - S(10)), r.Height),
                        row.Kind == "history" || row.Kind == "bookmark" ? Theme.Accent : Theme.TextMuted, flags | TextFormatFlags.EndEllipsis);
            }
        }

        int RowAt(Point p) { for (int i = 0; i < rows.Count; i++) if (RowRect(i).Contains(p)) return i; return -1; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = RowAt(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Invalidate(); }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            int i = RowAt(e.Location);
            if (i < 0) return;
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle) Chosen?.Invoke(rows[i], e.Button == MouseButtons.Middle);
        }
    }
}
