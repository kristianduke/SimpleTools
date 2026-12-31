using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimpleTools.TaskManager
{
    /// <summary>Flat list with Windows 10 style hover and selection colours.</summary>
    class AppListBox : ListBox
    {
        static readonly Color HoverColor = Color.FromArgb(229, 243, 255);
        static readonly Color SelectedColor = Color.FromArgb(204, 232, 255);
        readonly float scale;
        int hover = -1;

        public AppListBox(float scale)
        {
            this.scale = scale;
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            ItemHeight = Px(24);
            BackColor = Color.White;
            ForeColor = Color.Black;
        }

        int Px(int value) { return (int)Math.Round(value * scale); }

        /// <summary>Index of the row under the point, or -1 (IndexFromPoint picks the last row for blank space).</summary>
        public int HitTest(Point p)
        {
            int i = IndexFromPoint(p);
            return i >= 0 && i < Items.Count && GetItemRectangle(i).Contains(p) ? i : -1;
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0) return;
            var app = (AppEntry)Items[e.Index];
            bool selected = (e.State & DrawItemState.Selected) != 0;
            Color back = selected ? SelectedColor : e.Index == hover ? HoverColor : BackColor;

            using (BufferedGraphics buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                Graphics g = buffer.Graphics;
                using (var brush = new SolidBrush(back)) g.FillRectangle(brush, e.Bounds);

                int icon = Px(16);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(app.Icon, new Rectangle(e.Bounds.X + Px(12),
                    e.Bounds.Y + (e.Bounds.Height - icon) / 2, icon, icon));

                const TextFormatFlags flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                                              TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                                              TextFormatFlags.PreserveGraphicsTranslateTransform;
                int left = e.Bounds.X + Px(34);
                int right = e.Bounds.Right - Px(12);
                if (app.Hung)
                {
                    const string status = "Not responding";
                    int width = TextRenderer.MeasureText(g, status, Font).Width;
                    TextRenderer.DrawText(g, status, Font,
                        new Rectangle(right - width, e.Bounds.Y, width, e.Bounds.Height), ForeColor, flags);
                    right -= width + Px(8);
                }
                TextRenderer.DrawText(g, app.Label, Font,
                    Rectangle.FromLTRB(left, e.Bounds.Y, Math.Max(left, right), e.Bounds.Bottom), ForeColor, flags);
                buffer.Render();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            SetHover(HitTest(e.Location));
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHover(-1);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Invalidate();
        }

        void SetHover(int index)
        {
            if (index == hover) return;
            int old = hover;
            hover = index;
            if (old >= 0 && old < Items.Count) Invalidate(GetItemRectangle(old));
            if (index >= 0) Invalidate(GetItemRectangle(index));
        }
    }
}
