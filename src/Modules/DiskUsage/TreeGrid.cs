using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    /// <summary>
    /// A virtual tree list with columns: only the visible rows are drawn, so folders with
    /// hundreds of thousands of entries stay fast. Painted entirely in the theme's style.
    /// </summary>
    partial class TreeGrid : Control
    {
        public sealed class Column
        {
            public string Id, Title;
            public int Width, MinWidth, X;
            public bool Visible = true, Right, Flex;
            public bool Descending; // default direction when first sorted on
        }

        public readonly List<Column> Columns = new List<Column>();
        readonly List<Node> rows = new List<Node>();
        readonly List<int> depths = new List<int>();
        readonly HashSet<Node> selection = new HashSet<Node>();
        Node root, focus, anchor, hover, dropTarget;
        int scrollY;
        Column sortColumn;
        bool sortDescending = true;
        Basis basis;
        SizeUnit unit;

        /// <summary>Supplies the files of a folder when it is expanded for the first time.</summary>
        public Func<Node, Node[]> FileLoader;
        public event EventHandler SelectionChanged;
        /// <summary>Enter or double-click on a file.</summary>
        public event Action<Node> Activated;

        static int Px(float v) { return Theme.Px(v); }
        Theme T { get { return Theme.Current; } }
        int RowH { get { return T.RowHeight; } }
        int HeaderH { get { return Px(32); } }

        public TreeGrid()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AllowDrop = true;
            AccessibleRole = AccessibleRole.Outline;
            AccessibleName = "Folders and files";
            AddColumn("name", "Name", 260, 140, false, false).Flex = true;
            AddColumn("size", "Size", 92, 60, true, true);
            AddColumn("alloc", "Allocated", 92, 60, true, true);
            AddColumn("files", "Files", 82, 50, true, true);
            AddColumn("folders", "Folders", 72, 50, true, true);
            AddColumn("percent", "% of parent", 132, 90, false, true);
            AddColumn("modified", "Last modified", 104, 70, false, true);
            sortColumn = Columns[1];
            Theme.Changed += OnThemeChanged;
        }

        Column AddColumn(string id, string title, int width, int min, bool right, bool descending)
        {
            var c = new Column { Id = id, Title = title, Width = Px(width), MinWidth = Px(min), Right = right, Descending = descending };
            Columns.Add(c);
            return c;
        }

        void OnThemeChanged(object s, EventArgs e) { Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Theme.Changed -= OnThemeChanged;
            base.Dispose(disposing);
        }

        // ---- Data ----

        public Node Root
        {
            get { return root; }
            set
            {
                root = value;
                selection.Clear();
                focus = anchor = hover = null;
                scrollY = 0;
                if (root != null) { root.Expanded = true; focus = anchor = root; selection.Add(root); rootLabel = RootLabel(root); }
                RefreshRows();
                OnSelectionChanged();
            }
        }

        public Basis Basis
        {
            get { return basis; }
            set
            {
                basis = value;
                string id = value == Basis.Size ? "size" : value == Basis.Allocated ? "alloc" : "files";
                if (sortColumn.Id != "name" && sortColumn.Id != "modified") { sortColumn = Find(id); sortDescending = true; }
                RefreshRows();
            }
        }

        public SizeUnit Unit { get { return unit; } set { unit = value; Invalidate(); } }

        public Column Find(string id) { return Columns.Find(c => c.Id == id); }

        public Node FocusedNode { get { return focus; } }

        /// <summary>Selected nodes in display order.</summary>
        public List<Node> Selection
        {
            get { return rows.FindAll(selection.Contains); }
        }

        long Value(Node n)
        {
            return basis == Basis.Size ? n.Size : basis == Basis.Allocated ? n.Alloc : n.Files;
        }

        public double Fraction(Node n)
        {
            if (n.Parent == null) return 1;
            long whole = Value(n.Parent);
            return whole <= 0 ? 0 : Math.Min(1, (double)Value(n) / whole);
        }

        int Compare(Node a, Node b)
        {
            int r;
            switch (sortColumn.Id)
            {
                case "name":
                    r = a.IsFolder == b.IsFolder ? Native.StrCmpLogicalW(a.Name, b.Name) : a.IsFolder ? -1 : 1;
                    return sortDescending ? -r : r;
                case "alloc": r = a.Alloc.CompareTo(b.Alloc); break;
                case "files": r = a.Files.CompareTo(b.Files); break;
                case "folders": r = a.Folders.CompareTo(b.Folders); break;
                case "percent": r = Value(a).CompareTo(Value(b)); break;
                case "modified": r = a.LastWrite.CompareTo(b.LastWrite); break;
                default: r = a.Size.CompareTo(b.Size); break;
            }
            if (sortDescending) r = -r;
            return r != 0 ? r : Native.StrCmpLogicalW(a.Name, b.Name);
        }

        public void SortBy(Column c)
        {
            if (sortColumn == c) sortDescending = !sortDescending;
            else { sortColumn = c; sortDescending = c.Descending; }
            RefreshRows();
        }

        public List<Node> Children(Node n)
        {
            var list = new List<Node>();
            if (!n.IsFolder) return list;
            Node[] subs = n.Subfolders;
            if (subs != null) list.AddRange(subs);
            if (n.FileList != null) list.AddRange(n.FileList);
            list.Sort(Compare);
            return list;
        }

        /// <summary>Whether a node shows an expand arrow.</summary>
        static bool CanExpand(Node n)
        {
            if (!n.IsFolder || n.Kind == NodeKind.Link) return false;
            Node[] subs = n.Subfolders;
            return subs == null || subs.Length > 0 || n.OwnFiles > 0 || (n.FileList != null && n.FileList.Length > 0);
        }

        /// <summary>Rebuilds the visible rows after the tree, sort order or expansion changed.</summary>
        public void RefreshRows()
        {
            rows.Clear();
            depths.Clear();
            if (root != null)
            {
                var stack = new Stack<KeyValuePair<Node, int>>();
                stack.Push(new KeyValuePair<Node, int>(root, 0));
                while (stack.Count > 0)
                {
                    var item = stack.Pop();
                    rows.Add(item.Key);
                    depths.Add(item.Value);
                    if (!item.Key.Expanded) continue;
                    List<Node> kids = Children(item.Key);
                    for (int i = kids.Count - 1; i >= 0; i--) stack.Push(new KeyValuePair<Node, int>(kids[i], item.Value + 1));
                }
            }
            // Forget nodes that are no longer shown, for example because they were deleted.
            var shown = new HashSet<Node>(rows);
            int before = selection.Count;
            selection.RemoveWhere(n => !shown.Contains(n));
            if (focus != null && !shown.Contains(focus)) focus = FindShownAncestor(focus, shown);
            if (anchor != null && !shown.Contains(anchor)) anchor = focus;
            if (hover != null && !shown.Contains(hover)) hover = null;
            if (selection.Count == 0 && focus != null && before > 0) selection.Add(focus);
            ClampScroll();
            Invalidate();
            if (selection.Count != before) OnSelectionChanged();
        }

        static Node FindShownAncestor(Node n, HashSet<Node> shown)
        {
            for (Node p = n.Parent; p != null; p = p.Parent) if (shown.Contains(p)) return p;
            return null;
        }

        public void SetExpanded(Node n, bool expanded)
        {
            if (!n.IsFolder || n.Expanded == expanded) return;
            if (expanded && !CanExpand(n)) return;
            if (expanded && n.FileList == null && FileLoader != null) n.FileList = FileLoader(n);
            n.Expanded = expanded;
            if (!expanded && focus != null && focus != n && focus.IsUnder(n)) SelectOnly(n);
            RefreshRows();
        }

        /// <summary>Shows the given number of levels below the node; 0 collapses everything below it.</summary>
        public void ExpandLevels(Node start, int levels)
        {
            var stack = new Stack<KeyValuePair<Node, int>>();
            stack.Push(new KeyValuePair<Node, int>(start, 0));
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                Node n = item.Key;
                if (!n.IsFolder) continue;
                bool open = item.Value < levels && CanExpand(n);
                if (open && n.FileList == null && FileLoader != null) n.FileList = FileLoader(n);
                n.Expanded = open || n == root;
                Node[] subs = n.Subfolders;
                if (subs != null) foreach (Node s in subs) stack.Push(new KeyValuePair<Node, int>(s, item.Value + 1));
            }
            if (focus != null && !focus.IsUnder(start)) { RefreshRows(); return; }
            RefreshRows();
            if (focus != null) EnsureVisible(focus);
        }

        // ---- Selection ----

        void OnSelectionChanged()
        {
            if (SelectionChanged != null) SelectionChanged(this, EventArgs.Empty);
        }

        public void SelectOnly(Node n)
        {
            selection.Clear();
            if (n != null) selection.Add(n);
            focus = anchor = n;
            EnsureVisible(n);
            Invalidate();
            OnSelectionChanged();
        }

        void SelectRange(Node to)
        {
            int a = rows.IndexOf(anchor ?? to), b = rows.IndexOf(to);
            if (a < 0) a = b;
            selection.Clear();
            for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) selection.Add(rows[i]);
            focus = to;
            EnsureVisible(to);
            Invalidate();
            OnSelectionChanged();
        }

        public void SelectAll()
        {
            foreach (Node n in rows) selection.Add(n);
            Invalidate();
            OnSelectionChanged();
        }

        public void EnsureVisible(Node n)
        {
            int i = n == null ? -1 : rows.IndexOf(n);
            if (i < 0) return;
            int view = ViewHeight;
            if (i * RowH < scrollY) scrollY = i * RowH;
            else if ((i + 1) * RowH > scrollY + view) scrollY = (i + 1) * RowH - view;
            ClampScroll();
            Invalidate();
        }

        // ---- Layout ----

        int ViewHeight { get { return Math.Max(0, ClientSize.Height - HeaderH); } }
        int ContentHeight { get { return rows.Count * RowH; } }

        void ClampScroll()
        {
            scrollY = Math.Max(0, Math.Min(scrollY, ContentHeight - ViewHeight));
        }

        void LayoutColumns()
        {
            int fixedWidth = 0;
            foreach (Column c in Columns) if (c.Visible && !c.Flex) fixedWidth += c.Width;
            int x = Px(4);
            int available = ClientSize.Width - x - Px(14) - fixedWidth;
            foreach (Column c in Columns)
            {
                if (!c.Visible) continue;
                if (c.Flex) c.Width = Math.Max(c.MinWidth, available);
                c.X = x;
                x += c.Width;
            }
        }

        int RowAt(int y)
        {
            if (y < HeaderH) return -1;
            int i = (y - HeaderH + scrollY) / RowH;
            return i >= 0 && i < rows.Count ? i : -1;
        }

        Rectangle RowBounds(int i)
        {
            return new Rectangle(0, HeaderH + i * RowH - scrollY, ClientSize.Width, RowH);
        }

        int Indent(int depth) { return Px(6) + depth * Px(18); }

        Rectangle ChevronBounds(int i)
        {
            Column name = Find("name");
            Rectangle r = RowBounds(i);
            return new Rectangle(name.X + Indent(depths[i]), r.Y, Px(20), r.Height);
        }

        Rectangle NameTextBounds(int i)
        {
            Column name = Find("name");
            Rectangle r = RowBounds(i);
            int x = name.X + Indent(depths[i]) + Px(46);
            return Rectangle.FromLTRB(x, r.Y, name.X + name.Width - Px(4), r.Bottom);
        }

        // ---- Painting ----

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = T;
            Graphics g = e.Graphics;
            g.Clear(t.Surface);
            LayoutColumns();
            if (root != null)
            {
                int first = Math.Max(0, scrollY / RowH);
                int last = Math.Min(rows.Count - 1, (scrollY + ViewHeight) / RowH);
                g.SetClip(new Rectangle(0, HeaderH, ClientSize.Width, ViewHeight));
                for (int i = first; i <= last; i++) PaintRow(g, t, i);
                g.ResetClip();
            }
            PaintHeader(g, t);
            PaintScrollBar(g, t);
        }

        const TextFormatFlags CellFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        // Measured without EndEllipsis, which would measure the shortened text.
        const TextFormatFlags MeasureFlags = CellFlags & ~TextFormatFlags.EndEllipsis;

        void PaintHeader(Graphics g, Theme t)
        {
            var bounds = new Rectangle(0, 0, ClientSize.Width, HeaderH);
            using (var b = new SolidBrush(t.Surface)) g.FillRectangle(b, bounds);
            foreach (Column c in Columns)
            {
                if (!c.Visible) continue;
                var r = new Rectangle(c.X + Px(10), 0, c.Width - Px(20), HeaderH);
                bool sorted = c == sortColumn;
                int glyphW = sorted ? Px(14) : 0;
                Rectangle text = c.Right ? new Rectangle(r.X, r.Y, r.Width - glyphW, r.Height)
                                         : new Rectangle(r.X + (c.Flex ? Px(46) : 0), r.Y, r.Width - glyphW, r.Height);
                TextRenderer.DrawText(g, c.Title, t.Font, text, sorted ? t.Text : t.TextSecondary,
                    CellFlags | (c.Right ? TextFormatFlags.Right : TextFormatFlags.Left));
                if (sorted)
                {
                    int w = TextRenderer.MeasureText(g, c.Title, t.Font, Size.Empty, MeasureFlags).Width;
                    int gx = c.Right ? text.Right + Px(2) : Math.Min(text.X + w + Px(4), r.Right - glyphW);
                    t.Glyph(g, sortDescending ? "\uE70D" : "\uE70E", new Rectangle(gx, 0, glyphW, HeaderH), t.TextSecondary, t.SmallIcons);
                }
                if (c != Columns.FindLast(x => x.Visible))
                    using (var pen = new Pen(t.Divider))
                        g.DrawLine(pen, c.X + c.Width - 1, Px(9), c.X + c.Width - 1, HeaderH - Px(9));
            }
            using (var pen = new Pen(t.Divider)) g.DrawLine(pen, 0, HeaderH - 1, ClientSize.Width, HeaderH - 1);
        }

        void PaintRow(Graphics g, Theme t, int i)
        {
            Node n = rows[i];
            Rectangle r = RowBounds(i);
            bool selected = selection.Contains(n);
            bool hot = n == hover || n == dropTarget;
            var fill = new Rectangle(r.X + Px(4), r.Y + Px(1), r.Width - Px(18), r.Height - Px(2));
            if (!Theme.Win11) fill = new Rectangle(r.X, r.Y, r.Width, r.Height);
            if (selected || hot)
            {
                Color back = selected ? (hot ? t.SelectedHover : t.Selected) : t.Hover;
                if (selected && !Focused && !Theme.Win11) back = t.Dark ? Theme.Blend(Color.White, t.Surface, 0.18) : Color.FromArgb(217, 217, 217);
                Theme.FillRound(g, back, fill, t.SmallRadius);
                if (n == dropTarget) Theme.StrokeRound(g, t.Accent, fill, t.SmallRadius);
                else if (selected && t.SelectedBorder != Color.Empty && Focused) Theme.StrokeRound(g, t.SelectedBorder, fill, 0);
            }
            if (selected && Theme.Win11 && n == focus)
                Theme.FillRound(g, t.Accent, new Rectangle(fill.X, r.Y + (r.Height - Px(16)) / 2, Px(3), Px(16)), Px(1.5f));

            bool dim = n.Error || n.Kind == NodeKind.Link;
            Color text = dim ? t.TextSecondary : t.Text;
            Color secondary = t.TextSecondary;
            foreach (Column c in Columns)
            {
                if (!c.Visible) continue;
                var cell = new Rectangle(c.X + Px(10), r.Y, c.Width - Px(20), r.Height);
                switch (c.Id)
                {
                    case "name": PaintName(g, t, i, n, text); break;
                    case "size": Cell(g, cell, n.Kind == NodeKind.Link ? "" : Format.Size(n.Size, unit), n.Incomplete ? secondary : text, true); break;
                    case "alloc": Cell(g, cell, n.Kind == NodeKind.Link ? "" : Format.Size(n.Alloc, unit), secondary, true); break;
                    case "files": Cell(g, cell, n.IsFolder && n.Kind != NodeKind.Link ? Format.Count(n.Files) : "", secondary, true); break;
                    case "folders": Cell(g, cell, n.IsFolder && n.Kind != NodeKind.Link ? Format.Count(n.Folders) : "", secondary, true); break;
                    case "modified": Cell(g, cell, Format.Date(n.LastWrite), secondary, false); break;
                    case "percent": PaintPercent(g, t, cell, n); break;
                }
            }
        }

        static void Cell(Graphics g, Rectangle r, string s, Color color, bool right)
        {
            TextRenderer.DrawText(g, s, Theme.Current.Font, r, color, CellFlags | (right ? TextFormatFlags.Right : TextFormatFlags.Left));
        }

        void PaintName(Graphics g, Theme t, int i, Node n, Color color)
        {
            Rectangle chevron = ChevronBounds(i);
            if (CanExpand(n))
                t.Glyph(g, n.Expanded ? "\uE70D" : "\uE76C", chevron, t.TextSecondary, t.SmallIcons);
            Bitmap icon = Icons.For(n);
            int size = Px(16);
            if (icon != null)
                g.DrawImage(icon, new Rectangle(chevron.Right + Px(4), chevron.Y + (chevron.Height - size) / 2, size, size));
            Rectangle text = NameTextBounds(i);
            if (renameBox != null && renaming == n) return;
            string name = n.Kind == NodeKind.Root ? rootLabel : n.Name;
            string note = n.Error ? "Access denied" : n.Kind == NodeKind.Link ? "Link" : null;
            Font font = n.Kind == NodeKind.Root ? t.Semibold : t.Font;
            if (note == null) { TextRenderer.DrawText(g, name, font, text, color, CellFlags); return; }
            int noteW = TextRenderer.MeasureText(g, note, t.Small, Size.Empty, MeasureFlags).Width + Px(12);
            int nameW = Math.Min(TextRenderer.MeasureText(g, name, font, Size.Empty, MeasureFlags).Width, Math.Max(0, text.Width - noteW));
            TextRenderer.DrawText(g, name, font, new Rectangle(text.X, text.Y, nameW, text.Height), color, CellFlags);
            var badge = new Rectangle(text.X + nameW + Px(8), text.Y, Math.Max(0, Math.Min(noteW - Px(8), text.Right - text.X - nameW - Px(8))), text.Height);
            TextRenderer.DrawText(g, note, t.Small, badge, n.Error ? t.Danger : t.TextTertiary, CellFlags);
        }

        string rootLabel;

        static string RootLabel(Node n)
        {
            string path = n.FullPath;
            if (path.Length <= 3)
            {
                try
                {
                    var drive = new System.IO.DriveInfo(path);
                    if (drive.IsReady && drive.VolumeLabel.Length > 0) return drive.VolumeLabel + " (" + path.TrimEnd('\\') + ")";
                }
                catch (Exception) { }
            }
            return path;
        }

        void PaintPercent(Graphics g, Theme t, Rectangle cell, Node n)
        {
            if (n.Kind == NodeKind.Link) return;
            double f = Fraction(n);
            int textW = Px(44);
            Cell(g, new Rectangle(cell.X, cell.Y, textW, cell.Height), Format.Percent(f), t.TextSecondary, true);
            int barX = cell.X + textW + Px(10);
            int barH = Px(4);
            var track = new Rectangle(barX, cell.Y + (cell.Height - barH) / 2, Math.Max(0, cell.Right - barX), barH);
            if (track.Width <= 0) return;
            Theme.FillRound(g, t.Track, track, Theme.Win11 ? barH / 2f : 0);
            int w = (int)Math.Round(track.Width * f);
            if (w > 0) Theme.FillRound(g, t.Accent, new Rectangle(track.X, track.Y, Math.Max(w, barH), barH), Theme.Win11 ? barH / 2f : 0);
        }
    }
}
