using System;
using System.Drawing;
using System.Windows.Forms;
using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    // The general controls (buttons, cards, progress line) are in Ui\Controls.cs.

    /// <summary>A capacity bar like the one in Settings > Storage.</summary>
    class UsageBar : Control
    {
        double fraction;
        public double Fraction { get { return fraction; } set { fraction = Math.Max(0, Math.Min(1, value)); Invalidate(); } }

        public UsageBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            Height = Theme.Px(6);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            e.Graphics.Clear(Parent.BackColor);
            float radius = Theme.Win11 ? Height / 2f : 0;
            var track = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, t.Dark ? Theme.Blend(Color.White, Parent.BackColor, 0.14) : Theme.Blend(Color.Black, Parent.BackColor, 0.1), track, radius);
            int w = (int)Math.Round(Width * fraction);
            Color fill = fraction > 0.9 ? t.Danger : t.Accent;
            if (w > 0) Theme.FillRound(e.Graphics, fill, new Rectangle(0, 0, Math.Max(w, Height), Height), radius);
        }
    }

    /// <summary>A clickable drive tile on the start page.</summary>
    class DriveCard : Button
    {
        bool hot, down;
        public readonly string Root;
        readonly string title, detail;
        readonly double used;

        public DriveCard(System.IO.DriveInfo drive)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            Root = drive.RootDirectory.FullName;
            string letter = Root.TrimEnd('\\');
            string label = "";
            try { label = drive.VolumeLabel; } catch (Exception) { }
            if (label.Length == 0) label = drive.DriveType == System.IO.DriveType.Removable ? "USB Drive" :
                                           drive.DriveType == System.IO.DriveType.Network ? "Network Drive" : "Local Disk";
            title = label + " (" + letter + ")";
            long total = drive.TotalSize, free = drive.TotalFreeSpace;
            used = total > 0 ? (double)(total - free) / total : 0;
            detail = Format.Size(free, SizeUnit.Auto) + " free of " + Format.Size(total, SizeUnit.Auto);
            Text = title;
            AccessibleName = title + ", " + detail;
            Size = new Size(Theme.Px(272), Theme.Px(84));
            Margin = new Padding(0, 0, Theme.Px(12), Theme.Px(12));
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            Color parent = Parent.BackColor;
            g.Clear(parent);
            var r = new Rectangle(0, 0, Width, Height);
            Color over = t.Dark ? Color.White : Color.Black;
            Color back = Theme.Blend(over, parent, down ? (t.Dark ? 0.03 : 0.02) : hot ? (t.Dark ? 0.08 : 0.04) : (t.Dark ? 0.05 : 0.0));
            if (!t.Dark && !down && !hot) back = Theme.Blend(Color.White, parent, 0.7);
            Theme.FillRound(g, back, r, t.Radius);
            Theme.StrokeRound(g, Focused && ShowFocusCues ? t.Text : t.Dark ? Theme.Blend(Color.White, parent, 0.08) : t.Stroke, r, t.Radius);

            int pad = Theme.Px(16);
            using (var big = new Font(t.IconFamily, 18f))
                t.Glyph(g, "\uEDA2", new Rectangle(pad - Theme.Px(2), pad - Theme.Px(2), Theme.Px(30), Theme.Px(30)), t.AccentText, big);
            int x = pad + Theme.Px(36);
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, title, t.Semibold, new Rectangle(x, pad - Theme.Px(2), Width - x - pad, Theme.Px(20)), t.Text, flags);
            TextRenderer.DrawText(g, detail, t.Font, new Rectangle(x, pad + Theme.Px(18), Width - x - pad, Theme.Px(20)), t.TextSecondary, flags);
            var bar = new Rectangle(x, Height - pad - Theme.Px(4), Width - x - pad, Theme.Px(4));
            float radius = Theme.Win11 ? bar.Height / 2f : 0;
            Theme.FillRound(g, t.Dark ? Theme.Blend(Color.White, back, 0.14) : Theme.Blend(Color.Black, back, 0.1), bar, radius);
            int w = (int)Math.Round(bar.Width * used);
            if (w > 0) Theme.FillRound(g, used > 0.9 ? t.Danger : t.Accent, new Rectangle(bar.X, bar.Y, Math.Max(w, bar.Height), bar.Height), radius);
        }
    }
}
