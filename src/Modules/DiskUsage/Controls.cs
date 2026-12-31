using System;
using System.Drawing;
using System.Linq;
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

    /// <summary>
    /// The status bar: a small progress bar while scanning, the status text, a note with an optional link,
    /// and the selection summary on the right. Drawn as one control so everything lines up and nothing is cut off.
    /// </summary>
    class StatusBar : Control
    {
        const TextFormatFlags Flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        readonly Timer timer = new Timer { Interval = 16 };
        readonly DateTime start = DateTime.Now;
        string left = "", note = "", link = "", right = "";
        double progress = -1;
        Rectangle linkRect;
        bool linkHot;

        public event EventHandler LinkClicked;

        public StatusBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            TabStop = false;
            timer.Tick += delegate { Invalidate(); };
        }

        public void Set(string left, string note, string link, string right)
        {
            this.left = left ?? "";
            this.note = note ?? "";
            this.link = link ?? "";
            this.right = right ?? "";
            TabStop = this.link.Length > 0;
            AccessibleName = string.Join("  ", new[] { this.left, this.note, this.link, this.right }.Where(s => s.Length > 0));
            Invalidate();
        }

        public void SetRight(string text) { right = text ?? ""; Invalidate(); }

        /// <summary>Below 0 hides the bar, NaN shows it moving (no known end), 0 to 1 shows how far the scan is.</summary>
        public double Progress
        {
            get { return progress; }
            set
            {
                progress = value;
                timer.Enabled = double.IsNaN(value);
                Invalidate();
            }
        }

        bool ProgressShown { get { return double.IsNaN(progress) || progress >= 0; } }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            int pad = Theme.Px(16), gap = Theme.Px(12);
            int x = pad, end = Width - pad;

            // The selection summary keeps its place on the right; the rest is shortened if needed.
            if (right.Length > 0)
            {
                int rw = Math.Min(TextRenderer.MeasureText(g, right, t.Font, Size.Empty, Flags).Width, Width / 2);
                TextRenderer.DrawText(g, right, t.Font, new Rectangle(end - rw, 0, rw, Height), t.TextSecondary, Flags | TextFormatFlags.EndEllipsis | TextFormatFlags.Right);
                end -= rw + gap * 2;
            }

            if (ProgressShown)
            {
                int bw = Theme.Px(96), bh = Theme.Px(4);
                var track = new Rectangle(x, (Height - bh) / 2, bw, bh);
                float radius = Theme.Win11 ? bh / 2f : 0;
                Theme.FillRound(g, t.Dark ? Theme.Blend(Color.White, BackColor, 0.14) : Theme.Blend(Color.Black, BackColor, 0.1), track, radius);
                Region old = g.Clip;
                g.SetClip(track);
                if (double.IsNaN(progress))
                {
                    double phase = ((DateTime.Now - start).TotalMilliseconds % 1400) / 1400.0;
                    int seg = bw / 3;
                    Theme.FillRound(g, t.Accent, new Rectangle(track.X - seg + (int)((bw + seg) * phase), track.Y, seg, bh), radius);
                }
                else if (progress > 0)
                    Theme.FillRound(g, t.Accent, new Rectangle(track.X, track.Y, Math.Max(bh, (int)(bw * Math.Min(1, progress))), bh), radius);
                g.Clip = old;
                x += bw + gap;
            }

            int linkW = link.Length > 0 ? TextRenderer.MeasureText(g, link, t.Font, Size.Empty, Flags).Width : 0;
            int noteW = note.Length > 0 ? TextRenderer.MeasureText(g, note, t.Font, Size.Empty, Flags).Width : 0;
            int tail = (noteW > 0 ? noteW + gap : 0) + (linkW > 0 ? linkW + Theme.Px(6) : 0);
            if (left.Length > 0)
            {
                int lw = Math.Min(TextRenderer.MeasureText(g, left, t.Font, Size.Empty, Flags).Width, Math.Max(0, end - x - tail));
                TextRenderer.DrawText(g, left, t.Font, new Rectangle(x, 0, lw, Height), t.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
                x += lw + gap;
            }
            if (noteW > 0)
            {
                int nw = Math.Min(noteW, Math.Max(0, end - x - (linkW > 0 ? linkW + Theme.Px(6) : 0)));
                TextRenderer.DrawText(g, note, t.Font, new Rectangle(x, 0, nw, Height), t.TextSecondary, Flags | TextFormatFlags.EndEllipsis);
                x += nw + Theme.Px(6);
            }
            linkRect = Rectangle.Empty;
            if (linkW > 0)
            {
                int lw = Math.Min(linkW, Math.Max(0, end - x));
                linkRect = new Rectangle(x, 0, lw, Height);
                Font f = t.Font;
                using (Font under = linkHot ? new Font(f, FontStyle.Underline) : null)
                    TextRenderer.DrawText(g, link, under ?? f, linkRect, t.AccentText, Flags | TextFormatFlags.EndEllipsis);
                if (Focused && ShowFocusCues) t.FocusRing(g, Rectangle.Inflate(linkRect, Theme.Px(4), -Theme.Px(4)), t.SmallRadius);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hot = linkRect.Contains(e.Location);
            Cursor = hot ? Cursors.Hand : Cursors.Default;
            if (hot != linkHot) { linkHot = hot; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (linkHot) { linkHot = false; Invalidate(); } }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && linkRect.Contains(e.Location) && LinkClicked != null) LinkClicked(this, EventArgs.Empty);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if ((e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) && link.Length > 0 && LinkClicked != null) LinkClicked(this, EventArgs.Empty);
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }}
