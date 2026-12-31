using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    /// <summary>Scroll bar, mouse, keyboard, drag and drop and in-place renaming.</summary>
    partial class TreeGrid
    {
        /// <summary>Screen point where the context menu for the selection should open.</summary>
        public event Action<Point> MenuRequested;
        public event Action<List<Node>> DragStarted;
        /// <summary>Files dropped on a folder, with the chosen copy or move effect.</summary>
        public event Action<Node, string[], DragDropEffects> FilesDropped;
        /// <summary>Returns true if the rename succeeded.</summary>
        public event Func<Node, string, bool> RenameCommitted;

        bool sbHot, sbDragging;
        int sbGrab;
        Column resizing;
        int resizeStart, resizeWidth;
        Column pressedHeader;
        Point downPoint;
        bool dragArmed, deferSelect;
        string typed = "";
        DateTime typedAt;
        TextBox renameBox;
        Node renaming;

        // ---- Scroll bar ----

        Rectangle TrackBounds { get { return new Rectangle(ClientSize.Width - Px(14), HeaderH, Px(14), ViewHeight); } }

        Rectangle ThumbBounds
        {
            get
            {
                int view = ViewHeight, content = ContentHeight;
                if (content <= view || view <= 0) return Rectangle.Empty;
                int h = Math.Max(Px(28), (int)((long)view * view / content));
                int y = HeaderH + (int)((long)(view - h) * scrollY / (content - view));
                return new Rectangle(TrackBounds.X, y, TrackBounds.Width, h);
            }
        }

        void PaintScrollBar(Graphics g, Theme t)
        {
            Rectangle thumb = ThumbBounds;
            if (thumb.IsEmpty) return;
            bool wide = sbHot || sbDragging;
            if (Theme.Win11)
            {
                int w = wide ? Px(6) : Px(2);
                var r = new RectangleF(thumb.Right - Px(4) - w, thumb.Y + Px(2), w, thumb.Height - Px(4));
                Theme.FillRound(g, wide ? t.TextSecondary : t.TextTertiary, r, w / 2f);
            }
            else
            {
                using (var b = new SolidBrush(t.Dark ? Theme.Blend(Color.White, t.Surface, 0.05) : Color.FromArgb(240, 240, 240)))
                    g.FillRectangle(b, TrackBounds);
                var r = new Rectangle(thumb.X + Px(3), thumb.Y, thumb.Width - Px(6), thumb.Height);
                using (var b = new SolidBrush(wide ? t.TextSecondary : t.TextTertiary)) g.FillRectangle(b, r);
            }
        }

        void ScrollTo(int y)
        {
            int old = scrollY;
            scrollY = y;
            ClampScroll();
            if (scrollY == old) return;
            if (renameBox != null) EndRename(true);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines < 0) ScrollTo(scrollY - Math.Sign(e.Delta) * ViewHeight);
            else ScrollTo(scrollY - e.Delta * lines * RowH / 120);
        }

        // ---- Mouse ----

        Column ResizeEdge(Point p)
        {
            if (p.Y >= HeaderH) return null;
            foreach (Column c in Columns)
                if (c.Visible && !c.Flex && Math.Abs(p.X - (c.X + c.Width)) <= Px(4)) return c;
            // The edge between Name and the next column resizes the next column from its left side.
            return null;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (renameBox != null) EndRename(true);
            downPoint = e.Location;
            dragArmed = deferSelect = false;

            if (e.Button == MouseButtons.Left && TrackBounds.Contains(e.Location) && !ThumbBounds.IsEmpty)
            {
                Rectangle thumb = ThumbBounds;
                if (thumb.Contains(e.Location)) { sbDragging = true; sbGrab = e.Y - thumb.Y; }
                else ScrollTo(scrollY + (e.Y < thumb.Y ? -ViewHeight : ViewHeight));
                Capture = true;
                Invalidate();
                return;
            }
            if (e.Y < HeaderH)
            {
                if (e.Button != MouseButtons.Left) return;
                resizing = ResizeEdge(e.Location);
                if (resizing != null) { resizeStart = e.X; resizeWidth = resizing.Width; Capture = true; return; }
                pressedHeader = ColumnAt(e.X);
                return;
            }

            int i = RowAt(e.Y);
            if (i < 0)
            {
                if (e.Button == MouseButtons.Left && ModifierKeys == Keys.None && root != null) SelectOnly(focus);
                return;
            }
            Node n = rows[i];
            if (e.Button == MouseButtons.Left && ChevronBounds(i).Contains(e.Location) && CanExpand(n))
            {
                SetExpanded(n, !n.Expanded);
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                if (!selection.Contains(n)) SelectOnly(n);
                else { focus = n; Invalidate(); }
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if ((ModifierKeys & Keys.Control) != 0)
            {
                if (!selection.Remove(n)) selection.Add(n);
                focus = anchor = n;
                Invalidate();
                OnSelectionChanged();
            }
            else if ((ModifierKeys & Keys.Shift) != 0) SelectRange(n);
            else if (selection.Contains(n)) { focus = n; deferSelect = true; Invalidate(); }
            else SelectOnly(n);
            dragArmed = true;
        }

        Column ColumnAt(int x)
        {
            foreach (Column c in Columns) if (c.Visible && x >= c.X && x < c.X + c.Width) return c;
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (sbDragging)
            {
                int view = ViewHeight, content = ContentHeight, h = ThumbBounds.Height;
                if (view > h) ScrollTo((int)((long)(e.Y - sbGrab - HeaderH) * (content - view) / (view - h)));
                return;
            }
            if (resizing != null)
            {
                resizing.Width = Math.Max(resizing.MinWidth, resizeWidth + e.X - resizeStart);
                Invalidate();
                return;
            }
            if (dragArmed && e.Button == MouseButtons.Left)
            {
                Size drag = SystemInformation.DragSize;
                if (Math.Abs(e.X - downPoint.X) > drag.Width || Math.Abs(e.Y - downPoint.Y) > drag.Height)
                {
                    dragArmed = deferSelect = false;
                    List<Node> items = Selection.FindAll(n => n.Kind != NodeKind.Root);
                    if (items.Count > 0 && DragStarted != null) DragStarted(items);
                    return;
                }
            }
            bool hot = TrackBounds.Contains(e.Location) && !ThumbBounds.IsEmpty;
            if (hot != sbHot) { sbHot = hot; Invalidate(TrackBounds); }
            Cursor = ResizeEdge(e.Location) != null ? Cursors.SizeWE : Cursors.Default;
            int i = hot ? -1 : RowAt(e.Y);
            SetHover(i < 0 ? null : rows[i]);
        }

        void SetHover(Node n)
        {
            if (n == hover) return;
            hover = n;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (sbDragging || resizing != null)
            {
                sbDragging = false;
                resizing = null;
                Capture = false;
                Invalidate();
                return;
            }
            if (pressedHeader != null && e.Button == MouseButtons.Left)
            {
                if (ColumnAt(e.X) == pressedHeader && e.Y < HeaderH) SortBy(pressedHeader);
                pressedHeader = null;
                return;
            }
            if (e.Button == MouseButtons.Right)
            {
                if (e.Y < HeaderH) ShowColumnMenu(PointToScreen(e.Location));
                else if (RowAt(e.Y) >= 0 && MenuRequested != null) MenuRequested(PointToScreen(e.Location));
                return;
            }
            if (deferSelect && e.Button == MouseButtons.Left)
            {
                int i = RowAt(e.Y);
                if (i >= 0) SelectOnly(rows[i]);
            }
            deferSelect = dragArmed = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int i = RowAt(e.Y);
            if (i < 0 || ChevronBounds(i).Contains(e.Location)) return;
            Activate(rows[i]);
        }

        void Activate(Node n)
        {
            if (n.IsFolder && CanExpand(n)) SetExpanded(n, !n.Expanded);
            else if (Activated != null) Activated(n);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            sbHot = false;
            SetHover(null);
            Invalidate();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        void ShowColumnMenu(Point screen)
        {
            ContextMenuStrip menu = T.CreateMenu();
            foreach (Column c in Columns)
            {
                if (c.Flex) continue;
                Column col = c;
                var item = new ToolStripMenuItem(c.Title) { Checked = c.Visible };
                item.Click += delegate { col.Visible = !col.Visible; Invalidate(); };
                menu.Items.Add(item);
            }
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            menu.Show(screen);
        }

        // ---- Keyboard ----

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right:
                case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: case Keys.Enter:
                    return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); // the window handles commands such as Ctrl+C first
            if (e.Handled || root == null) return;
            int i = Math.Max(0, rows.IndexOf(focus));
            int page = Math.Max(1, ViewHeight / RowH - 1);
            int target = -1;
            switch (e.KeyCode)
            {
                case Keys.Up: target = i - 1; break;
                case Keys.Down: target = i + 1; break;
                case Keys.PageUp: target = i - page; break;
                case Keys.PageDown: target = i + page; break;
                case Keys.Home: target = 0; break;
                case Keys.End: target = rows.Count - 1; break;
                case Keys.Left:
                    if (focus != null && focus.Expanded && focus.IsFolder && focus != root) SetExpanded(focus, false);
                    else if (focus != null && focus.Parent != null) SelectOnly(focus.Parent);
                    e.Handled = true;
                    return;
                case Keys.Right:
                    if (focus != null && !focus.Expanded && CanExpand(focus)) SetExpanded(focus, true);
                    else if (focus != null && focus.Expanded && i + 1 < rows.Count && rows[i + 1].Parent == focus) SelectOnly(rows[i + 1]);
                    e.Handled = true;
                    return;
                case Keys.Add: if (focus != null) SetExpanded(focus, true); e.Handled = true; return;
                case Keys.Subtract: if (focus != null) SetExpanded(focus, false); e.Handled = true; return;
                case Keys.Multiply: if (focus != null) ExpandLevels(focus, 64); e.Handled = true; return;
                case Keys.Enter: if (focus != null && e.Modifiers == Keys.None) { Activate(focus); e.Handled = true; } return;
                case Keys.Apps: OpenMenuAtFocus(); e.Handled = true; return;
                case Keys.F10: if (e.Shift) { OpenMenuAtFocus(); e.Handled = true; } return;
                case Keys.A: if (e.Control) { SelectAll(); e.Handled = true; } return;
                default: return;
            }
            target = Math.Max(0, Math.Min(rows.Count - 1, target));
            if (e.Shift) SelectRange(rows[target]);
            else SelectOnly(rows[target]);
            e.Handled = true;
        }

        void OpenMenuAtFocus()
        {
            if (focus == null || MenuRequested == null) return;
            EnsureVisible(focus);
            Rectangle r = NameTextBounds(rows.IndexOf(focus));
            MenuRequested(PointToScreen(new Point(r.X, r.Bottom)));
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (char.IsControl(e.KeyChar) || rows.Count == 0 || ModifierKeys.HasFlag(Keys.Control)) return;
            if ((DateTime.Now - typedAt).TotalSeconds > 1) typed = "";
            typedAt = DateTime.Now;
            typed += e.KeyChar;
            int start = Math.Max(0, rows.IndexOf(focus)) + (typed.Length == 1 ? 1 : 0);
            for (int k = 0; k < rows.Count; k++)
            {
                Node n = rows[(start + k) % rows.Count];
                if (n.Name.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase)) { SelectOnly(n); break; }
            }
            e.Handled = true;
        }

        // ---- Drag and drop onto folders ----

        Node DropFolderAt(Point client)
        {
            int i = RowAt(client.Y);
            if (i < 0) return null;
            Node n = rows[i];
            return n.IsFolder ? (n.Kind == NodeKind.Link ? null : n) : n.Parent;
        }

        DragDropEffects EffectFor(DragEventArgs e, Node target, out string[] paths)
        {
            paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (target == null || paths == null || paths.Length == 0) return DragDropEffects.None;
            string dest = target.FullPath.TrimEnd('\\');
            foreach (string p in paths)
            {
                string src = p.TrimEnd('\\');
                if (string.Equals(src, dest, StringComparison.OrdinalIgnoreCase) ||
                    dest.StartsWith(src + "\\", StringComparison.OrdinalIgnoreCase)) return DragDropEffects.None;
            }
            bool sameDrive = string.Equals(Path.GetPathRoot(paths[0]), Path.GetPathRoot(dest + "\\"), StringComparison.OrdinalIgnoreCase);
            bool ctrl = (e.KeyState & 8) != 0, shift = (e.KeyState & 4) != 0;
            DragDropEffects wanted = ctrl ? DragDropEffects.Copy : shift ? DragDropEffects.Move :
                                     sameDrive ? DragDropEffects.Move : DragDropEffects.Copy;
            if ((e.AllowedEffect & wanted) != 0) return wanted;
            return (e.AllowedEffect & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.None;
        }

        protected override void OnDragOver(DragEventArgs e)
        {
            base.OnDragOver(e);
            Point p = PointToClient(new Point(e.X, e.Y));
            if (p.Y < HeaderH + RowH) ScrollTo(scrollY - RowH / 2);
            else if (p.Y > ClientSize.Height - RowH) ScrollTo(scrollY + RowH / 2);
            Node target = DropFolderAt(p);
            string[] paths;
            e.Effect = EffectFor(e, target, out paths);
            Node shown = e.Effect == DragDropEffects.None ? null : target;
            if (shown != dropTarget) { dropTarget = shown; Invalidate(); }
        }

        protected override void OnDragLeave(EventArgs e)
        {
            base.OnDragLeave(e);
            dropTarget = null;
            Invalidate();
        }

        protected override void OnDragDrop(DragEventArgs e)
        {
            base.OnDragDrop(e);
            Node target = DropFolderAt(PointToClient(new Point(e.X, e.Y)));
            dropTarget = null;
            Invalidate();
            string[] paths;
            DragDropEffects effect = EffectFor(e, target, out paths);
            if (effect != DragDropEffects.None && FilesDropped != null) FilesDropped(target, paths, effect);
        }

        // ---- Rename ----

        public void BeginRename(Node n)
        {
            if (n == null || n.Kind == NodeKind.Root) return;
            EndRename(true);
            EnsureVisible(n);
            int i = rows.IndexOf(n);
            if (i < 0) return;
            Theme t = T;
            Rectangle r = NameTextBounds(i);
            renaming = n;
            renameBox = new TextBox
            {
                Text = n.Name,
                Font = t.Font,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = t.Dark ? Theme.Blend(Color.White, t.Surface, 0.04) : Color.White,
                ForeColor = t.Text
            };
            renameBox.Bounds = new Rectangle(r.X - Px(3), r.Y + (r.Height - renameBox.PreferredHeight) / 2,
                                             Math.Max(Px(120), r.Width), renameBox.PreferredHeight);
            Controls.Add(renameBox);
            int dot = n.IsFolder ? -1 : n.Name.LastIndexOf('.');
            renameBox.Select(0, dot > 0 ? dot : n.Name.Length);
            renameBox.Focus();
            renameBox.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { EndRename(true); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape) { EndRename(false); e.SuppressKeyPress = true; }
            };
            renameBox.LostFocus += delegate { EndRename(true); };
            Invalidate();
        }

        void EndRename(bool commit)
        {
            TextBox box = renameBox;
            Node n = renaming;
            if (box == null) return;
            renameBox = null;
            renaming = null;
            string name = box.Text.Trim();
            bool hadFocus = box.Focused;
            Controls.Remove(box);
            BeginInvoke((Action)box.Dispose);
            if (hadFocus) Focus();
            if (commit && name.Length > 0 && name != n.Name && RenameCommitted != null && RenameCommitted(n, name))
                RefreshRows();
            Invalidate();
        }
    }
}
