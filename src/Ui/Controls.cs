using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SimpleTools.Ui
{
    /// <summary>
    /// A button in one of three styles: a command bar button (icon glyph and text, transparent until hovered),
    /// a standard push button (Standard), or an accent button (Primary).
    /// </summary>
    class FluentButton : Button
    {
        bool hot, down, isChecked;
        string glyph;

        public bool Dropdown, Primary, Standard;
        /// <summary>Shown as a selected item of a selector bar.</summary>
        public bool Checked { get { return isChecked; } set { isChecked = value; Invalidate(); } }
        public string Glyph { get { return glyph; } set { glyph = value; Fit(); } }

        public FluentButton(string text, string glyph)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            UseMnemonic = true;
            Margin = new Padding(0, 0, Theme.Px(2), 0);
            this.glyph = glyph;
            Text = text;
            AccessibleName = text.Replace("&", "");
        }

        /// <summary>A standard push button, as used on settings pages.</summary>
        public static FluentButton Push(string text)
        {
            var b = new FluentButton("", null) { Standard = true };
            b.Text = text;
            b.AccessibleName = text.Replace("&", "");
            return b;
        }

        Font TextFont { get { return Standard ? Theme.Current.Body : Theme.Current.Font; } }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); }

        public void Fit()
        {
            Theme t = Theme.Current;
            if (Standard)
            {
                int tw = TextRenderer.MeasureText(Text.Replace("&&", "&"), TextFont).Width;
                Size = new Size(Math.Max(tw + Theme.Px(28), Theme.Px(120)), Theme.Px(32));
                Invalidate();
                return;
            }
            int w = Theme.Px(10);
            if (!string.IsNullOrEmpty(glyph)) w += Theme.Px(16) + (Text.Length > 0 ? Theme.Px(8) : 0);
            if (Text.Length > 0) w += TextRenderer.MeasureText(Text.Replace("&&", "&"), t.Font).Width - Theme.Px(6);
            if (Dropdown) w += Theme.Px(16);
            w += Theme.Px(10);
            Size = new Size(Math.Max(w, Theme.Px(32)), Theme.Px(32));
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = e.Button == MouseButtons.Left; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            Color parent = Parent != null ? Parent.BackColor : t.Window;
            g.Clear(parent);
            var r = new Rectangle(0, 0, Width, Height);
            if (Standard) { PaintStandard(g, t, parent, r); return; }
            Color fg = Enabled ? t.Text : t.TextTertiary;
            if (Primary && Enabled)
            {
                Theme.FillRound(g, down ? Theme.Blend(parent, t.Accent, 0.2) : hot ? Theme.Blend(parent, t.Accent, 0.1) : t.Accent, r, t.SmallRadius);
                fg = t.OnAccent;
            }
            else if (Enabled && (hot || down || (isChecked && !Theme.Win11)))
            {
                Color over = t.Dark ? Color.White : Color.Black;
                if (!Theme.Win11)
                {
                    // Windows 10 command bars: File Explorer's blue hover in light mode, grey in dark mode.
                    Color back = down ? t.Pressed : hot ? t.Hover : t.Selected;
                    Theme.FillRound(g, back, r, 0);
                    if (!t.Dark && t.SelectedBorder != Color.Empty && (isChecked || down))
                        Theme.StrokeRound(g, t.SelectedBorder, r, 0);
                }
                else
                {
                    double a = down ? (t.Dark ? 0.04 : 0.025) : isChecked ? (t.Dark ? 0.09 : 0.06) : (t.Dark ? 0.06 : 0.04);
                    Theme.FillRound(g, Theme.Blend(over, parent, a), r, t.SmallRadius);
                }
            }
            int x = Theme.Px(10);
            if (!string.IsNullOrEmpty(glyph))
            {
                Color gc = Primary && Enabled ? fg : Enabled ? (isChecked ? t.AccentText : t.Text) : t.TextTertiary;
                t.Glyph(g, glyph, new Rectangle(x, 0, Theme.Px(16), Height), gc);
                x += Theme.Px(16) + Theme.Px(8);
            }
            if (Text.Length > 0)
            {
                int right = Width - Theme.Px(10) - (Dropdown ? Theme.Px(16) : 0);
                TextRenderer.DrawText(g, Text, t.Font, Rectangle.FromLTRB(x, 0, right, Height), fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                    (string.IsNullOrEmpty(glyph) ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left) |
                    (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
            }
            if (Dropdown)
                t.Glyph(g, "\uE70D", new Rectangle(Width - Theme.Px(24), 0, Theme.Px(14), Height), t.TextSecondary, t.SmallIcons);
            if (isChecked && Theme.Win11)
            {
                int pill = Theme.Px(16);
                Theme.FillRound(g, t.Accent, new Rectangle((Width - pill) / 2, Height - Theme.Px(4), pill, Theme.Px(3)), Theme.Px(1.5f));
            }
            if (Focused && ShowFocusCues) t.FocusRing(g, r, t.SmallRadius + 1);
        }

        void PaintStandard(Graphics g, Theme t, Color parent, Rectangle r)
        {
            Color fg = !Enabled ? t.TextTertiary : down && Theme.Win11 ? t.TextSecondary : t.Text;
            if (Theme.Win11)
            {
                Theme.FillRound(g, !Enabled ? t.ControlFill(parent) : down ? t.ControlPressed(parent) : hot ? t.ControlHover(parent) : t.ControlFill(parent),
                                r, t.SmallRadius);
                Theme.StrokeRound(g, t.ControlStroke(parent), r, t.SmallRadius);
            }
            else
            {
                Theme.FillRound(g, Enabled && down ? t.ControlPressed(parent) : t.ControlFill(parent), r, 0);
                if (Enabled && hot && !down) Theme.StrokeInside(g, t.ControlStroke(parent), r, Theme.Px(2));
            }
            TextRenderer.DrawText(g, Text, TextFont, r, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
            if (Focused && ShowFocusCues) t.FocusRing(g, r, t.SmallRadius + 1);
        }
    }

    /// <summary>A thin vertical line between groups of commands.</summary>
    class BarSeparator : Control
    {
        public BarSeparator()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Size = new Size(Theme.Px(17), Theme.Px(32));
            Margin = new Padding(0);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            using (var pen = new Pen(Theme.Current.Divider))
                e.Graphics.DrawLine(pen, Width / 2, Theme.Px(8), Width / 2, Height - Theme.Px(8));
        }
    }

    /// <summary>A rounded surface with a hairline border (square on Windows 10).</summary>
    class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            e.Graphics.Clear(Parent.BackColor);
            var r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, t.Surface, r, t.Radius);
            Theme.StrokeRound(e.Graphics, t.Dark && Theme.Win11 ? Theme.Blend(Color.Black, t.Window, 0.3) : t.Stroke, r, t.Radius);
        }
    }

    /// <summary>The Windows 11 indeterminate progress bar: an accent segment sliding along a thin line.</summary>
    class ProgressLine : Control
    {
        readonly Timer timer = new Timer { Interval = 16 };
        readonly DateTime start = DateTime.Now;

        public ProgressLine()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = Theme.Px(3);
            timer.Tick += delegate { Invalidate(); };
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            timer.Enabled = Visible;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            e.Graphics.Clear(Parent.BackColor);
            if (Theme.Win11)
            {
                double phase = ((DateTime.Now - start).TotalMilliseconds % 1600) / 1600.0;
                int seg = Math.Max(Theme.Px(40), Width / 3);
                int x = (int)(-seg + (Width + seg) * phase);
                Theme.FillRound(e.Graphics, t.Accent, new Rectangle(x, 0, seg, Height), Height / 2f);
                return;
            }
            // Windows 10: five accent dots that run across, speeding up in the middle.
            double time = ((DateTime.Now - start).TotalMilliseconds % 2400) / 2400.0;
            int dot = Height;
            using (var brush = new SolidBrush(t.Accent))
                for (int i = 0; i < 5; i++)
                {
                    double p = time * 1.6 - i * 0.08;
                    if (p < 0 || p > 1) continue;
                    double eased = 0.5 + Math.Sin((p - 0.5) * Math.PI) * 0.35 + (p - 0.5) * 0.3; // slow in the middle
                    e.Graphics.FillRectangle(brush, (int)(eased * Width), 0, dot, dot);
                }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) timer.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>An on/off switch with an "On" / "Off" label, as on the Windows 11 and Windows 10 settings pages.</summary>
    class ToggleSwitch : CheckBox
    {
        bool hot, down;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoSize = false;
            Theme t = Theme.Current;
            int text = Math.Max(TextRenderer.MeasureText("Off", t.Body).Width, TextRenderer.MeasureText("On", t.Body).Width);
            Size = new Size(TrackWidth + Theme.Px(8) + text, Theme.Px(32));
            Cursor = Cursors.Hand;
        }

        static int TrackWidth { get { return Theme.Px(Theme.Win11 ? 40 : 44); } }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); down = true; Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            Color under = Parent.BackColor;
            g.Clear(under);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int h = Theme.Px(20);
            // Windows 11 puts the label before the switch, Windows 10 after it.
            int trackX = Theme.Win11 ? Width - TrackWidth : 0;
            var track = new RectangleF(trackX + 0.5f, (Height - h) / 2 + 0.5f, TrackWidth - 1, h - 1);
            Color stroke = !Enabled ? t.TextTertiary : Theme.Win11 ? t.TextSecondary : t.Text;
            using (GraphicsPath path = Theme.RoundRect(track, track.Height / 2))
            {
                if (Checked)
                {
                    Color fill = !Enabled ? t.TextTertiary : down ? Theme.Blend(under, t.Accent, 0.2) : hot ? Theme.Blend(under, t.Accent, 0.1) : t.Accent;
                    if (!Theme.Win11 && hot && Enabled && !down) fill = Theme.Blend(Color.White, t.Accent, 0.15);
                    using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                }
                else
                {
                    if (Theme.Win11)
                        using (var b = new SolidBrush(hot ? t.ControlHover(under) : Theme.Blend(t.Dark ? Color.Black : Color.Black, under, t.Dark ? 0.1 : 0.02)))
                            g.FillPath(b, path);
                    using (var pen = new Pen(stroke, Theme.Win11 ? 1f : Theme.Px(2))) g.DrawPath(pen, path);
                }
            }
            float knob = Theme.Win11 ? Theme.Px(hot || down ? 14 : 12) : Theme.Px(10);
            float pad = (h - knob) / 2f;
            float knobX = Checked ? track.Right - pad - knob + 0.5f : track.X + pad - 0.5f;
            if (Theme.Win11 && down) knobX += Checked ? -Theme.Px(3) : 0;
            float knobW = Theme.Win11 && down ? knob + Theme.Px(3) : knob;
            Color knobColor = Checked ? (Enabled ? t.OnAccent : under) : stroke;
            using (var b = new SolidBrush(knobColor))
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(knobX, track.Y + pad, knobW, knob), knob / 2))
                g.FillPath(b, p);
            g.SmoothingMode = SmoothingMode.None;

            var text = Theme.Win11 ? new Rectangle(0, 0, trackX - Theme.Px(8), Height)
                                   : new Rectangle(TrackWidth + Theme.Px(8), 0, Width - TrackWidth - Theme.Px(8), Height);
            TextRenderer.DrawText(g, Checked ? "On" : "Off", t.Body, text, Enabled ? t.Text : t.TextTertiary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding |
                (Theme.Win11 ? TextFormatFlags.Right : TextFormatFlags.Left));
            if (Focused && ShowFocusCues)
                t.FocusRing(g, Rectangle.Inflate(Rectangle.Round(new RectangleF(trackX, track.Y, TrackWidth, h)), Theme.Px(3), Theme.Px(3)),
                            Theme.Win11 ? h / 2 + Theme.Px(3) : 0);
        }
    }

    /// <summary>
    /// A text box in the system style: on Windows 11 a filled rounded box with an underline that turns into the
    /// accent colour when focused, on Windows 10 a box with a 2 px border.
    /// </summary>
    class InputBox : Control
    {
        public readonly TextBox Box;
        protected bool Hot;
        /// <summary>Space kept free at the right, for buttons drawn by a subclass.</summary>
        protected int RightInset;

        public InputBox(TextBox box)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Box = box ?? new TextBox();
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Theme.Current.Body;
            Controls.Add(Box);
            Size = new Size(Theme.Px(200), Theme.Px(32));
            Cursor = Cursors.IBeam;
            EventHandler refresh = delegate { UpdateColors(); Invalidate(); };
            Box.GotFocus += refresh;
            Box.LostFocus += refresh;
            Box.MouseEnter += delegate { SetHot(true); };
            Box.MouseLeave += delegate { SetHot(ClientRectangle.Contains(PointToClient(MousePosition))); };
            UpdateColors();
        }

        protected void SetHot(bool value)
        {
            if (Hot == value) return;
            Hot = value;
            UpdateColors();
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); SetHot(true); }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            SetHot(Box.ClientRectangle.Contains(Box.PointToClient(MousePosition)));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.X < Width - RightInset) Box.Focus();
        }

        protected override void OnParentBackColorChanged(EventArgs e) { base.OnParentBackColorChanged(e); UpdateColors(); }

        void UpdateColors()
        {
            if (Parent == null) return;
            Theme t = Theme.Current;
            Box.BackColor = t.InputFill(Parent.BackColor, Hot, Box.Focused);
            Box.ForeColor = Enabled ? t.Text : t.TextTertiary;
        }

        protected override void OnParentChanged(EventArgs e) { base.OnParentChanged(e); UpdateColors(); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int pad = Theme.Px(Theme.Win11 ? 11 : 10);
            Box.SetBounds(pad, (Height - Box.Height) / 2 + (Theme.Win11 ? 0 : 0), Math.Max(0, Width - pad * 2 - RightInset + Theme.Px(4)), Box.Height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            Color under = Parent.BackColor;
            g.Clear(under);
            var r = new Rectangle(0, 0, Width, Height);
            bool focused = Box.Focused;
            Color fill = t.InputFill(under, Hot, focused);
            if (Theme.Win11)
            {
                Theme.FillRound(g, fill, r, t.SmallRadius);
                Theme.StrokeRound(g, t.ControlStroke(under), r, t.SmallRadius);
                // The underline, clipped to the rounded corners.
                int line = focused ? Theme.Px(2) : 1;
                using (GraphicsPath clip = Theme.RoundRect(r, t.SmallRadius))
                {
                    Region old = g.Clip;
                    g.SetClip(clip);
                    using (var b = new SolidBrush(focused ? t.Accent : t.InputLine(under, Hot)))
                        g.FillRectangle(b, 0, Height - line, Width, line);
                    g.Clip = old;
                }
            }
            else
            {
                Theme.FillRound(g, fill, r, 0);
                Theme.StrokeInside(g, focused ? t.Accent : t.InputLine(under, Hot), r, Theme.Px(2));
            }
            PaintExtras(g, t);
        }

        protected virtual void PaintExtras(Graphics g, Theme t) { }
    }

    /// <summary>A number box with small up and down buttons, like the Windows 11 NumberBox.</summary>
    class NumberBox : InputBox
    {
        readonly int min, max;
        int value;
        int hotButton; // 0 none, 1 up, -1 down

        public event EventHandler ValueChanged;

        public NumberBox(int min, int max) : base(null)
        {
            this.min = min;
            this.max = max;
            RightInset = Theme.Px(56);
            Width = Theme.Px(140);
            Box.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Up) { Step(1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Down) { Step(-1); e.Handled = e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Enter) { Commit(); e.SuppressKeyPress = true; }
                else if (e.KeyCode == Keys.Escape) { ShowValue(); e.SuppressKeyPress = true; }
            };
            Box.Leave += delegate { Commit(); };
            Box.MouseWheel += delegate(object s, MouseEventArgs e) { if (Box.Focused) Step(e.Delta > 0 ? 1 : -1); };
            ShowValue();
        }

        public int Value
        {
            get { return value; }
            set
            {
                int v = Math.Max(min, Math.Min(max, value));
                bool changed = v != this.value;
                this.value = v;
                ShowValue();
                if (changed && ValueChanged != null) ValueChanged(this, EventArgs.Empty);
            }
        }

        void ShowValue() { Box.Text = value.ToString(); }

        void Step(int delta)
        {
            Commit();
            Value = value + delta;
            Box.SelectAll();
        }

        void Commit()
        {
            int parsed;
            if (int.TryParse(Box.Text.Trim(), out parsed)) Value = parsed;
            else ShowValue();
        }

        Rectangle ButtonRect(int which)
        {
            int w = Theme.Px(24), gap = Theme.Px(4);
            int x = which > 0 ? Width - gap - w * 2 : Width - gap - w;
            return new Rectangle(x, Theme.Px(4), w, Height - Theme.Px(8));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = ButtonRect(1).Contains(e.Location) ? 1 : ButtonRect(-1).Contains(e.Location) ? -1 : 0;
            Cursor = h != 0 ? Cursors.Default : Cursors.IBeam;
            if (h != hotButton) { hotButton = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hotButton = 0; Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (ButtonRect(1).Contains(e.Location)) { Box.Focus(); Step(1); }
            else if (ButtonRect(-1).Contains(e.Location)) { Box.Focus(); Step(-1); }
        }

        protected override void PaintExtras(Graphics g, Theme t)
        {
            foreach (int which in new[] { 1, -1 })
            {
                Rectangle r = ButtonRect(which);
                if (hotButton == which)
                    Theme.FillRound(g, Theme.Blend(t.Dark ? Color.White : Color.Black, Box.BackColor, t.Dark ? 0.08 : 0.05), r, t.SmallRadius);
                t.Glyph(g, which > 0 ? "\uE70E" : "\uE70D", r, Enabled ? t.TextSecondary : t.TextTertiary, t.SmallIcons);
            }
        }
    }

    /// <summary>A drop-down list in the system style, which opens a themed menu.</summary>
    class ChoiceBox : Control
    {
        readonly List<string> items = new List<string>();
        int selected = -1;
        bool hot, down, open;

        public event EventHandler SelectedIndexChanged;

        public ChoiceBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.ComboBox;
            Size = new Size(Theme.Px(200), Theme.Px(32));
        }

        public IList<string> Items { get { return items; } }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < -1 || value >= items.Count || value == selected) return;
                selected = value;
                Text = selected >= 0 ? items[selected] : "";
                AccessibleDescription = Text;
                Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            down = true;
            Invalidate();
            ShowList();
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            return k == Keys.Up || k == Keys.Down || base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.F4 || (e.Alt && e.KeyCode == Keys.Down) || e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                ShowList();
            else if (e.KeyCode == Keys.Up && selected > 0) SelectedIndex = selected - 1;
            else if (e.KeyCode == Keys.Down && selected < items.Count - 1) SelectedIndex = selected + 1;
            else if (e.KeyCode == Keys.Home && items.Count > 0) SelectedIndex = 0;
            else if (e.KeyCode == Keys.End && items.Count > 0) SelectedIndex = items.Count - 1;
            else return;
            e.Handled = true;
        }

        void ShowList()
        {
            if (open || items.Count == 0) return;
            Theme t = Theme.Current;
            ContextMenuStrip menu = t.CreateMenu();
            for (int i = 0; i < items.Count; i++)
            {
                int index = i;
                var item = new ToolStripMenuItem(items[i].Replace("&", "&&"), null, delegate { SelectedIndex = index; }) { Checked = i == selected };
                menu.Items.Add(item);
            }
            Theme.StyleMenu(menu);
            menu.MinimumSize = new Size(Width, 0);
            menu.Closed += delegate
            {
                open = false;
                down = false;
                Invalidate();
                BeginInvoke(new Action(menu.Dispose));
            };
            open = true;
            menu.Show(this, new Point(0, Height + Theme.Px(2)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            Color under = Parent.BackColor;
            g.Clear(under);
            var r = new Rectangle(0, 0, Width, Height);
            if (Theme.Win11)
            {
                Theme.FillRound(g, down || open ? t.ControlPressed(under) : hot ? t.ControlHover(under) : t.ControlFill(under), r, t.SmallRadius);
                Theme.StrokeRound(g, t.ControlStroke(under), r, t.SmallRadius);
            }
            else
            {
                Theme.FillRound(g, t.Dark ? Theme.Blend(Color.Black, under, 0.4) : Color.White, r, 0);
                Theme.StrokeInside(g, Focused || open ? t.Accent : t.InputLine(under, hot), r, Theme.Px(2));
            }
            int pad = Theme.Px(11);
            TextRenderer.DrawText(g, selected >= 0 ? items[selected] : "", t.Body,
                Rectangle.FromLTRB(pad, 0, Width - Theme.Px(36), Height), Enabled ? t.Text : t.TextTertiary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            t.Glyph(g, "\uE70D", new Rectangle(Width - Theme.Px(32), 0, Theme.Px(20), Height), t.TextSecondary, t.SmallIcons);
            if (Focused && ShowFocusCues && Theme.Win11) t.FocusRing(g, r, t.SmallRadius + 1);
        }
    }
}
