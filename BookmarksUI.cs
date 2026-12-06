using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Swiftlet
{
    /// <summary>
    /// Chrome-style folder dropdown for the bookmarks bar: themed, scrollable (mouse wheel), site icons,
    /// sub-folders open to the side on hover. Only the first popup takes focus, so the chain stays open.
    /// </summary>
    class BookmarkPopup : Form
    {
        readonly Bookmark folder;
        List<Bookmark> items;
        int dropRow = -1, dropMode;  // 1 before, 2 after, 3 into (a folder)
        readonly BookmarkPopup parentPopup;
        readonly Dictionary<Bookmark, Image> icons = new Dictionary<Bookmark, Image>();
        readonly Font font = new Font("Segoe UI", 9.5f), glyphFont = Theme.Icons(8f), emptyFont = new Font("Segoe UI", 9f, FontStyle.Italic);
        readonly Image folderIcon, globeIcon;
        readonly Timer hoverTimer = new Timer { Interval = 220 };
        BookmarkPopup child;
        int scroll, hover = -1;
        bool closing, dragging;
        int pressRow = -1;
        Point pressAt;

        /// <summary>Same format the bookmarks bar uses, so items dragged out of a folder can be dropped on the bar.</summary>
        public const string DragFormat = "SwiftletBookmarkId";

        public event Action<Bookmark, bool> OpenLink;          // node, in new tab
        public event Action<Bookmark, Point> ContextRequested; // node, screen point

        public BookmarkPopup(Bookmark folder, BookmarkPopup parentPopup = null)
        {
            this.folder = folder;
            this.parentPopup = parentPopup;
            items = folder.Children.ToList();
            AllowDrop = true; // drag rows to reorder them or move them into sub-folders
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            KeyPreview = true;
            BackColor = Theme.MenuBack;
            folderIcon = Theme.FolderIcon(S(16));
            globeIcon = Theme.GlobeIcon(S(16));
            int rows = Math.Max(1, Math.Min(items.Count, MaxRows));
            ClientSize = new Size(MeasureWidth(), rows * RowH + S(12));
            Theme.RoundCorners(this);
            hoverTimer.Tick += (s, e) => { hoverTimer.Stop(); OpenChildForHover(); };
        }

        int S(int v) => (int)Math.Round(v * DeviceDpi / 96.0);

        /// <summary>As wide as the longest title needs, between 180 and 280 px (like Firefox's bookmark menus).</summary>
        int MeasureWidth()
        {
            int text = items.Count == 0 ? S(140) : 0;
            foreach (var n in items.Take(400))
                text = Math.Max(text, TextRenderer.MeasureText(n.Title ?? n.Url ?? "", font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width);
            int extra = S(12) + S(36) + S(28) + (items.Count > MaxRows ? S(6) : 0); // margins, icon, folder arrow, scrollbar
            return Math.Max(S(180), Math.Min(S(280), text + extra));
        }

        protected override void WndProc(ref Message m)
        {
            // sub-folder popups must never take activation: if they did, the first popup would think
            // you clicked elsewhere and close everything before the click on a link registered
            if (m.Msg == 0x21 && parentPopup != null) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE → MA_NOACTIVATE
            base.WndProc(ref m);
        }
        int RowH => S(32);
        int MaxRows => Math.Max(5, (Screen.PrimaryScreen.WorkingArea.Height - S(160)) / S(32));
        int VisibleRows => Math.Max(1, (ClientSize.Height - S(12)) / RowH);
        int MaxScroll => Math.Max(0, items.Count - VisibleRows);

        /// <summary>Child popups don't take focus; the first popup keeps it (so mouse wheel and Esc work).</summary>
        protected override bool ShowWithoutActivation => parentPopup != null;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // drop shadow
                if (parentPopup != null) cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                return cp;
            }
        }

        public BookmarkPopup Root => parentPopup == null ? this : parentPopup.Root;

        /// <summary>Show under (or beside) a screen rectangle, kept on screen.</summary>
        public void ShowAt(Form owner, Rectangle anchor, bool beside)
        {
            var wa = Screen.FromRectangle(anchor).WorkingArea;
            int x = beside ? anchor.Right - S(4) : anchor.Left;
            int y = beside ? anchor.Top - S(6) : anchor.Bottom + S(2);
            if (x + Width > wa.Right) x = beside ? anchor.Left - Width + S(4) : wa.Right - Width;
            if (y + Height > wa.Bottom) y = Math.Max(wa.Top, wa.Bottom - Height);
            Location = new Point(Math.Max(wa.Left, x), y);
            Show(owner);
        }

        Rectangle RowRect(int index) => new Rectangle(S(6), S(6) + (index - scroll) * RowH, ClientSize.Width - S(12) - (MaxScroll > 0 ? S(6) : 0), RowH);

        int RowAt(Point p)
        {
            if (items.Count == 0 || p.Y < S(6)) return -1;
            int i = scroll + (p.Y - S(6)) / RowH;
            return i >= 0 && i < items.Count && i < scroll + VisibleRows ? i : -1;
        }

        Image IconFor(Bookmark n)
        {
            if (n.IsFolder) return folderIcon;
            if (!icons.TryGetValue(n, out var img)) { img = n.LoadIcon(); icons[n] = img; }
            return img ?? globeIcon;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.MenuBack);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (Theme.IsWindows11) using (var p = new Pen(Theme.Border)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            else Theme.DrawPopupBorder(g, this);

            if (items.Count == 0)
            {
                TextRenderer.DrawText(g, "This folder is empty", emptyFont, new Rectangle(S(16), S(6), Width - S(32), RowH),
                    Theme.TextFaint, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
                return;
            }
            for (int i = scroll; i < Math.Min(items.Count, scroll + VisibleRows); i++)
            {
                var n = items[i];
                var r = RowRect(i);
                bool open = child != null && child.folder == n;
                if (i == hover || open) Theme.Fill(g, Theme.MenuHover, r, S(6));
                int icon = S(16);
                var img = IconFor(n);
                if (img != null) g.DrawImage(img, r.Left + S(10), r.Top + (r.Height - icon) / 2, icon, icon);
                int textRight = r.Right - (n.IsFolder ? S(28) : S(10));
                TextRenderer.DrawText(g, n.Title ?? n.Url, font, new Rectangle(r.Left + S(36), r.Top, textRight - r.Left - S(36), r.Height),
                    Theme.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                if (n.IsFolder)
                    TextRenderer.DrawText(g, "", glyphFont, new Rectangle(r.Right - S(26), r.Top, S(20), r.Height), Theme.TextMuted,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            }
            if (MaxScroll > 0)
            {
                // slim scroll indicator
                int track = ClientSize.Height - S(16);
                int thumb = Math.Max(S(24), track * VisibleRows / items.Count);
                int y = S(8) + (track - thumb) * scroll / MaxScroll;
                Theme.Fill(g, Theme.Separator, new RectangleF(ClientSize.Width - S(8), y, S(4), thumb), S(2));
            }
            // where a dragged bookmark will land
            if (dropMode != 0 && dropRow >= 0 && dropRow < items.Count)
            {
                var r = RowRect(dropRow);
                if (dropMode == 3)
                    using (var p = new Pen(Theme.Accent, S(2)))
                    using (var path = Theme.Round(new RectangleF(r.Left + 1, r.Top + 1, r.Width - 2, r.Height - 2), S(6)))
                        g.DrawPath(p, path);
                else
                {
                    int y = dropMode == 1 ? r.Top : r.Bottom;
                    Theme.Fill(g, Theme.Accent, new RectangleF(r.Left + S(4), y - S(1), r.Width - S(8), S(3)), 1.5f);
                }
            }
        }

        // ---------------------------------------------------------------- drag and drop inside the popup

        static List<string> DraggedIds(IDataObject data)
        {
            try
            {
                if (data.GetDataPresent(DragFormat) && data.GetData(DragFormat) is string id) return new List<string> { id };
                string t = (data.GetData(DataFormats.UnicodeText) as string ?? "").Trim();
                if (!t.StartsWith("swiftlet-bookmarks:")) return null;
                var ids = t.Substring("swiftlet-bookmarks:".Length).Split(',').Select(x => x.Trim()).Where(x => Bookmarks.ById(x) != null).ToList();
                return ids.Count > 0 ? ids : null;
            }
            catch { return null; }
        }

        void ComputeDrop(Point screen, List<string> ids)
        {
            var p = PointToClient(screen);
            int oldRow = dropRow, oldMode = dropMode;
            // auto-scroll near the edges
            if (p.Y < S(18) && scroll > 0) { scroll--; Invalidate(); }
            else if (p.Y > ClientSize.Height - S(18) && scroll < MaxScroll) { scroll++; Invalidate(); }
            int row = RowAt(p);
            if (row < 0)
            {
                dropRow = items.Count - 1;
                dropMode = items.Count == 0 ? 0 : 2; // below the last row: at the end
            }
            else
            {
                var r = RowRect(row);
                var n = items[row];
                double rel = (p.Y - r.Top) / (double)r.Height;
                dropRow = row;
                if (n.IsFolder && rel > 0.25 && rel < 0.75 && !ids.Contains(n.Id)) dropMode = 3;
                else dropMode = rel < 0.5 ? 1 : 2;
            }
            if (dropRow != oldRow || dropMode != oldMode)
            {
                Invalidate();
                // hold over a folder to open it, like menus
                hoverTimer.Stop();
                if (dropMode == 3) { hover = dropRow; hoverTimer.Start(); }
            }
        }

        protected override void OnDragEnter(DragEventArgs e) { base.OnDragEnter(e); OnDragOver(e); }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            var ids = DraggedIds(e.Data);
            if (ids == null) { e.Effect = DragDropEffects.None; return; }
            e.Effect = DragDropEffects.Move;
            ComputeDrop(new Point(e.X, e.Y), ids);
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            dropMode = 0; dropRow = -1;
            Invalidate();
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            var ids = DraggedIds(e.Data);
            int row = dropRow, mode = dropMode;
            dropMode = 0; dropRow = -1;
            hoverTimer.Stop();
            if (ids == null) { Invalidate(); return; }
            if ((mode == 1 || mode == 2) && row >= 0 && ids.Contains(items[row].Id)) { Invalidate(); return; } // dropped on itself
            string folderId = folder.Id; // null for the "»" list = the bookmarks bar itself
            if (mode == 3 && row >= 0) Bookmarks.Move(ids, items[row].Id);
            else if (mode == 1 && row >= 0) Bookmarks.Move(ids, folderId, beforeId: items[row].Id);
            else if (mode == 2 && row >= 0) Bookmarks.Move(ids, folderId, afterId: items[row].Id);
            else Bookmarks.Move(ids, folderId);
            if (folder.Id == null) { CloseAll(); return; } // the "»" list: the bar shows the new order
            Root.Reload();
        }

        /// <summary>Re-reads the folders' contents after a move (this popup and any open sub-folder popups).</summary>
        void Reload()
        {
            if (IsDisposed) return;
            if (folder.Id != null) items = folder.Children.ToList();
            scroll = Math.Max(0, Math.Min(scroll, MaxScroll));
            foreach (var img in icons.Values) img?.Dispose();
            icons.Clear();
            int rows = Math.Max(1, Math.Min(items.Count, MaxRows));
            var size = new Size(ClientSize.Width, rows * RowH + S(12));
            if (ClientSize != size) ClientSize = size;
            Invalidate();
            child?.Reload();
        }

        public void ScrollBy(int rows)
        {
            int s = Math.Max(0, Math.Min(MaxScroll, scroll + rows));
            if (s == scroll) return;
            scroll = s;
            CloseChild();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            // the focused (first) popup receives the wheel: scroll whichever popup is under the mouse
            var target = Root.PopupAt(Cursor.Position) ?? this;
            target.ScrollBy(-e.Delta / 120 * 3);
        }

        BookmarkPopup PopupAt(Point screen)
        {
            if (child != null) { var c = child.PopupAt(screen); if (c != null) return c; }
            return Bounds.Contains(screen) ? this : null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            pressRow = e.Button == MouseButtons.Left ? RowAt(e.Location) : -1;
            pressAt = e.Location;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (pressRow >= 0 && e.Button == MouseButtons.Left)
            {
                var ds = SystemInformation.DragSize;
                if (Math.Abs(e.X - pressAt.X) >= ds.Width || Math.Abs(e.Y - pressAt.Y) >= ds.Height)
                {
                    var n = items[pressRow];
                    pressRow = -1;
                    dragging = true;
                    var data = new DataObject();
                    data.SetData(DragFormat, n.Id);
                    if (!n.IsFolder) data.SetText(n.Url);
                    DoDragDrop(data, DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link);
                    dragging = false;
                    return;
                }
            }
            int h = RowAt(e.Location);
            if (h == hover) return;
            hover = h;
            Invalidate();
            hoverTimer.Stop();
            hoverTimer.Start(); // open/close sub-folder after a short pause, like menus
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverTimer.Stop();
            if (child == null) { hover = -1; Invalidate(); }
        }

        void OpenChildForHover()
        {
            if (hover < 0 || hover >= items.Count) return;
            var n = items[hover];
            if (child != null && child.folder == n) return;
            CloseChild();
            if (!n.IsFolder) return;
            OpenChild(hover);
        }

        void OpenChild(int index)
        {
            CloseChild();
            var n = items[index];
            child = new BookmarkPopup(n, this);
            child.OpenLink += (b, tab) => OpenLink?.Invoke(b, tab);
            child.ContextRequested += (b, p) => ContextRequested?.Invoke(b, p);
            var r = RowRect(index);
            child.ShowAt(Owner, RectangleToScreen(r), beside: true);
            Invalidate();
        }

        void CloseChild()
        {
            if (child == null) return;
            var c = child;
            child = null;
            c.CloseChain();
            Invalidate();
        }

        void CloseChain()
        {
            if (closing) return;
            closing = true;
            CloseChild();
            Close();
        }

        /// <summary>Closes every popup in this chain.</summary>
        public void CloseAll() => Root.CloseChain();

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            pressRow = -1;
            int i = RowAt(e.Location);
            if (i < 0) return;
            var n = items[i];
            if (e.Button == MouseButtons.Right)
            {
                ContextRequested?.Invoke(n, Cursor.Position);
                return;
            }
            if (n.IsFolder) { if (e.Button == MouseButtons.Left) OpenChild(i); return; }
            bool newTab = e.Button == MouseButtons.Middle || ModifierKeys.HasFlag(Keys.Control);
            if (e.Button == MouseButtons.Left || e.Button == MouseButtons.Middle)
            {
                OpenLink?.Invoke(n, newTab);
                if (!newTab || e.Button == MouseButtons.Left) CloseAll();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) CloseAll();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // the first popup lost focus (clicked elsewhere): close everything shortly after
            if (parentPopup == null && !dragging)
                BeginInvoke((Action)(() =>
                {
                    if (!closing && !dragging && !ContainsFocusOrMouseMenu()) CloseAll();
                }));
        }

        bool ContainsFocusOrMouseMenu() =>
            Form.ActiveForm is BookmarkPopup || (PopupGuard.MouseIsDown && PopupAt(Cursor.Position) != null);

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            hoverTimer.Dispose();
            foreach (var img in icons.Values) img?.Dispose();
            folderIcon?.Dispose();
            globeIcon?.Dispose();
            base.OnFormClosed(e);
        }
    }
}

namespace Swiftlet
{
    /// <summary>
    /// Closes menus and bookmark popups when you click anywhere outside them, including on a web page.
    /// WinForms can't see clicks on the page (WebView2 draws it from another process), so menus used to stay open.
    /// </summary>
    static class PopupGuard
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);

        static readonly HashSet<ToolStripDropDown> menus = new HashSet<ToolStripDropDown>();
        static readonly HashSet<ToolStripDropDown> watched = new HashSet<ToolStripDropDown>();
        static readonly List<BookmarkPopup> popups = new List<BookmarkPopup>();
        static Timer timer;
        static bool wasDown;

        static readonly Dictionary<ToolStripDropDown, DateTime> openedAt = new Dictionary<ToolStripDropDown, DateTime>();
        static DateTime OpenedAt(ToolStripDropDown dd) => openedAt.TryGetValue(dd, out var t) ? t : DateTime.MinValue;

        static bool IsSubmenu(ToolStripDropDown dd) => dd.OwnerItem?.Owner is ToolStripDropDown;

        static ToolStripDropDown RootOf(ToolStripDropDown dd)
        {
            var r = dd;
            while (r.OwnerItem?.Owner is ToolStripDropDown p) r = p;
            return r;
        }

        /// <summary>Closes the whole menu that this menu belongs to.</summary>
        public static void CloseMenu(ToolStripDropDown dd)
        {
            var root = RootOf(dd);
            if (root.Visible) root.Close(); // Close() with no reason always works, even with AutoClose off
        }

        /// <summary>
        /// Takes over closing for a menu. WinForms' own auto-close gets confused by the web page (another process
        /// holding the focus) and closes menus on a mouse move, or not at all. So top-level menus don't auto-close:
        /// Swiftlet closes them on a click outside, a click on an item, Esc, or the window losing focus.
        /// </summary>
        public static void Watch(ToolStripDropDown dd)
        {
            if (dd == null || !watched.Add(dd)) return;
            Theme.RoundCorners(dd);
            dd.Opening += (s, e) =>
            {
                if (IsSubmenu(dd)) return;
                dd.AutoClose = false;
                (FormFor(dd) as BrowserForm)?.ParkFocus();
            };
            dd.Opened += (s, e) =>
            {
                // submenus (and ones rebuilt on the fly) get the same treatment
                foreach (ToolStripItem it in dd.Items)
                    if (it is ToolStripDropDownItem di && di.HasDropDownItems) Watch(di.DropDown);
                if (IsSubmenu(dd)) return;
                openedAt[dd] = DateTime.Now;
                menus.Add(dd);
                Start();
                Sounds.Pop();
            };
            dd.ItemClicked += (s, e) =>
            {
                var it = e.ClickedItem;
                if (it == null || !it.Enabled || it is ToolStripSeparator) return;
                if (it is ToolStripDropDownItem di && di.HasDropDownItems) return; // opens a submenu
                dd.BeginInvoke((Action)(() => CloseMenu(dd)));
            };
            dd.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape && !IsSubmenu(dd)) dd.Close(); };
            dd.Closed += (s, e) =>
            {
                menus.Remove(dd);
                if (IsSubmenu(dd)) return;
                var f = FormFor(dd) as BrowserForm;
                f?.BeginInvoke((Action)(() => f.RestoreFocusAfterPopup()));
            };
            dd.Disposed += (s, e) => { menus.Remove(dd); watched.Remove(dd); openedAt.Remove(dd); };
        }

        static Form FormFor(ToolStripDropDown dd)
        {
            ToolStripItem owner = dd.OwnerItem;
            while (owner?.Owner is ToolStripDropDown parent && parent.OwnerItem != null) owner = parent.OwnerItem;
            return owner?.Owner?.FindForm() ?? (owner?.Owner as ToolStripDropDown as ContextMenuStrip)?.SourceControl?.FindForm()
                ?? (dd as ContextMenuStrip)?.SourceControl?.FindForm() ?? Form.ActiveForm;
        }

        class Area { public Func<Rectangle> Bounds, Anchor; public Func<bool> IsOpen; public Action Close; }
        static readonly List<Area> areas = new List<Area>();

        /// <summary>
        /// Any other popup (downloads panel, zoom bubble, the engine's own download panel): closed by a press outside
        /// its bounds, except on the button that opened it (which toggles it itself).
        /// </summary>
        public static void WatchArea(Func<Rectangle> bounds, Func<bool> isOpen, Action close, Func<Rectangle> anchor = null)
        {
            areas.Add(new Area { Bounds = bounds, IsOpen = isOpen, Close = close, Anchor = anchor });
            Start();
        }

        public static void Watch(BookmarkPopup p)
        {
            popups.Add(p);
            p.FormClosed += (s, e) => popups.Remove(p);
            Start();
        }

        static void Start()
        {
            if (timer == null)
            {
                timer = new Timer { Interval = 25 };
                timer.Tick += Tick;
            }
            wasDown = AnyButtonDown();
            timer.Start();
        }

        public static bool MouseIsDown => AnyButtonDown();

        static bool AnyButtonDown() =>
            (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;

        static void Tick(object sender, EventArgs e)
        {
            areas.RemoveAll(a => { try { return !a.IsOpen(); } catch { return true; } });
            if (menus.Count == 0 && popups.Count == 0 && areas.Count == 0) { timer.Stop(); return; }
            // Swiftlet lost focus (Alt+Tab, Start menu, another app): close open menus
            if (Form.ActiveForm == null)
                foreach (var m in menus.ToList()) if (m.Visible) m.Close();
            bool down = AnyButtonDown();
            bool pressed = down && !wasDown;
            wasDown = down;
            if (!pressed) return;

            var pt = Cursor.Position;
            Control hit = null;
            try { hit = Control.FromChildHandle(WindowFromPoint(pt)); } catch { }
            Control top = hit?.TopLevelControl ?? hit;

            // menus: close on any press that isn't on a menu (or submenu) or on the button that opened it.
            // WinForms alone misses presses on the web page, which belongs to another process.
            if (!(top is ToolStripDropDown))
                foreach (var m in menus.ToList())
                {
                    if (!m.Visible) continue;
                    var oi = m.OwnerItem;
                    bool onButton = oi?.Owner != null && !oi.Owner.IsDisposed && oi.Owner.RectangleToScreen(oi.Bounds).Contains(pt);
                    // a press on the button that opened it: the button toggles it closed itself; make sure
                    if (onButton) { m.BeginInvoke((Action)(() => { if (m.Visible && (DateTime.Now - OpenedAt(m)).TotalMilliseconds > 250) m.Close(); })); continue; }
                    m.Close();
                }

            foreach (var a in areas.ToList())
            {
                try
                {
                    if (a.Bounds().Contains(pt) || (a.Anchor != null && a.Anchor().Contains(pt))) continue;
                    a.Close();
                }
                catch { }
            }

            // bookmark popups: close on any click that isn't on a popup or on a menu opened from one
            if (!(top is BookmarkPopup) && !(top is ToolStripDropDown))
                foreach (var p in popups.ToList())
                    if (!p.IsDisposed) p.CloseAll();
        }
    }
}
