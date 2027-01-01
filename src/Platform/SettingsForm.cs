using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SimpleTools.Ui;

namespace SimpleTools
{
    /// <summary>
    /// Navigation on the left, one page per module on the right, laid out like the Windows 11 Settings app
    /// (cards) or the Windows 10 one (flat rows). Pages are generated from what modules declare, and every
    /// change applies immediately.
    /// </summary>
    class SettingsForm : Form
    {
        const string GeneralGlyph = "\uE713", ModuleGlyph = "\uE71D"; // gear, app grid

        readonly TrayApp app;
        readonly Panel side;
        readonly SideHeader header;
        readonly NavList nav;
        readonly StackPanel content;
        readonly Font formFont = new Font("Segoe UI", 9f);

        static int Px(float value) { return Theme.Px(value); }

        public SettingsForm(TrayApp app)
        {
            this.app = app;
            Text = "Simple Tools Settings";
            Icon = TrayApp.LoadIcon(new Size(32, 32));
            Font = formFont;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Px(920), Px(640));
            MinimumSize = new Size(Px(640), Px(420));

            content = new StackPanel { Dock = DockStyle.Fill, MaxContentWidth = Px(1000) };
            content.HandleCreated += delegate { UiNative.ThemeScrollBars(content.Handle, Theme.Current.Dark); };
            nav = new NavList { Dock = DockStyle.Fill, AccessibleName = "Pages" };
            nav.DrawItem += DrawNavItem;
            nav.Items.Add(new NavItem("General", GeneralGlyph));
            foreach (ToolModule module in app.Modules.Modules) nav.Items.Add(new NavItem(module.Name, module.Glyph ?? ModuleGlyph));
            nav.SelectedIndexChanged += delegate { ShowPage(); };

            header = new SideHeader(TrayApp.LoadIcon(new Size(Px(32), Px(32)))) { Dock = DockStyle.Top, Height = Px(76) };
            side = new Panel { Dock = DockStyle.Left };
            side.Controls.Add(nav);
            side.Controls.Add(header);
            Controls.Add(content);
            Controls.Add(side);

            FormClosing += delegate { ActiveControl = null; }; // commits a text box that is being edited
            // Synchronously when possible: the old theme's fonts are disposed right after the event.
            EventHandler themeChanged = delegate
            {
                if (IsDisposed || !IsHandleCreated) return;
                if (InvokeRequired) Invoke(new Action(Rethemed));
                else Rethemed();
            };
            Theme.Changed += themeChanged;
            Disposed += delegate { Theme.Changed -= themeChanged; formFont.Dispose(); };
            ApplyTheme();
            nav.SelectedIndex = 0;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Current.ApplyChrome(Handle, side.BackColor);
        }

        void Rethemed()
        {
            Control focused = ActiveControl;
            string name = focused != null && content.Contains(focused) ? focused.AccessibleName : null;
            int scroll = -content.AutoScrollPosition.Y;
            ApplyTheme();
            ShowPage();
            // The page was rebuilt: return to the same place and control.
            content.AutoScrollPosition = new Point(0, scroll);
            if (name == null) return;
            foreach (Control row in content.Controls)
                foreach (Control editor in row.Controls)
                    if (editor.AccessibleName == name) { ActiveControl = editor; return; }
        }

        void ApplyTheme()
        {
            Theme t = Theme.Current;
            // Windows 11: one background with cards on it. Windows 10: a tinted navigation pane next to a plain page.
            BackColor = t.Window;
            side.BackColor = t.Window;
            side.Width = Px(Theme.Win11 ? 280 : 260);
            content.BackColor = Theme.Win11 ? t.Window : t.Surface;
            nav.BackColor = side.BackColor;
            nav.ItemHeight = Px(Theme.Win11 ? 40 : 44);
            content.Padding = Theme.Win11 ? new Padding(Px(36), Px(20), Px(36), Px(36)) : new Padding(Px(32), Px(20), Px(32), Px(32));
            if (IsHandleCreated) t.ApplyChrome(Handle, side.BackColor);
            if (content.IsHandleCreated) UiNative.ThemeScrollBars(content.Handle, t.Dark);
            header.Invalidate();
            nav.Invalidate();
        }

        void DrawNavItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            var item = (NavItem)nav.Items[e.Index];
            Color back = nav.BackColor;
            using (var b = new SolidBrush(back)) g.FillRectangle(b, e.Bounds);
            bool selected = (e.State & DrawItemState.Selected) != 0;
            bool hot = e.Index == nav.Hot;
            Color over = t.Dark ? Color.White : Color.Black;
            Rectangle r;
            if (Theme.Win11)
            {
                r = new Rectangle(e.Bounds.X + Px(6), e.Bounds.Y + Px(2), e.Bounds.Width - Px(12), e.Bounds.Height - Px(4));
                if (selected || hot)
                {
                    double a = selected ? (hot ? (t.Dark ? 0.08 : 0.055) : (t.Dark ? 0.06 : 0.037)) : (t.Dark ? 0.04 : 0.024);
                    Theme.FillRound(g, Theme.Blend(over, back, a), r, t.SmallRadius);
                }
                if (selected)
                    Theme.FillRound(g, t.Accent, new Rectangle(r.X, r.Y + (r.Height - Px(16)) / 2, Px(3), Px(16)), Px(1.5f));
            }
            else
            {
                r = e.Bounds;
                if (hot) using (var b = new SolidBrush(Theme.Blend(over, back, t.Dark ? 0.1 : 0.08))) g.FillRectangle(b, r);
                if (selected)
                    using (var b = new SolidBrush(t.Accent))
                        g.FillRectangle(b, r.X, r.Y + Px(8), Px(5), r.Height - Px(16));
            }
            int icon = Theme.Win11 ? Px(14) : Px(18);
            t.Glyph(g, item.Glyph, new Rectangle(r.X + icon, r.Y, Px(20), r.Height), t.Text, t.NavIcons);
            Rectangle text = Rectangle.FromLTRB(r.X + icon + Px(34), r.Y, r.Right - Px(8), r.Bottom);
            TextRenderer.DrawText(g, item.Text, t.Body, text, t.Text, TextFormatFlags.PreserveGraphicsTranslateTransform |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if ((e.State & DrawItemState.Focus) != 0 && (e.State & DrawItemState.NoFocusRect) == 0 && nav.Focused && nav.KeyboardCues)
                t.FocusRing(g, r, t.SmallRadius + 1);
        }

        void ShowPage()
        {
            if (nav.SelectedIndex < 0) return;
            content.SuspendLayout();
            while (content.Controls.Count > 0) content.Controls[0].Dispose();
            content.AutoScrollPosition = Point.Empty;
            if (nav.SelectedIndex == 0) BuildGeneral();
            else BuildModule(app.Modules.Modules[nav.SelectedIndex - 1]);
            content.ResumeLayout(true);
        }

        // ---- Pages ----

        void BuildGeneral()
        {
            Theme t = Theme.Current;
            AddTitle("General");
            foreach (string error in app.Modules.Errors) AddText(error, t.Danger);
            foreach (Setting setting in app.General.All) AddSetting(setting);

            AddHeading("About");
            FluentButton update = FluentButton.Push("Check for updates");
            SettingRow status = AddRow("Version " + Updater.Current, "", update);
            Action refresh = delegate { update.Text = app.Updater.Installed == null ? "Check for updates" : "Restart now"; };
            refresh();
            if (app.Updater.Installed != null) status.Detail = "Version " + app.Updater.Installed + " ready";
            update.Click += async delegate
            {
                if (app.Updater.Installed != null) { app.Restart(false, null); return; }
                update.Enabled = false;
                status.DetailColor = Color.Empty;
                status.Detail = "Checking";
                string result;
                bool failed = false;
                try { result = await app.Updater.UpdateAsync(app.General.UpdateRepository.Value); }
                catch (UpdateException ex) { result = ex.Message; failed = true; }
                if (update.IsDisposed) return;
                status.Detail = result;
                if (failed) status.DetailColor = Theme.Current.Danger;
                update.Enabled = true;
                refresh();
            };

            FluentButton folder = FluentButton.Push("Open folder");
            folder.Click += delegate { using (Process.Start("explorer.exe", "\"" + Profile.Folder + "\"")) { } };
            AddRow("Settings folder", "Exit the app before editing files", folder);
        }

        void BuildModule(ToolModule module)
        {
            Theme t = Theme.Current;
            AddTitle(module.Name);
            AddText(module.Description, t.TextSecondary);

            var enabled = new ToggleSwitch { Checked = app.Modules.IsRunning(module), AccessibleName = "Enable " + module.Name };
            SettingRow status = AddRow("Enabled", "", enabled);
            status.DetailColor = t.Danger;
            enabled.CheckedChanged += delegate
            {
                bool ok = app.Modules.SetEnabled(module, enabled.Checked);
                status.Detail = ok ? "" : "Could not start, see log.txt";
            };

            if (module.Actions.Count > 0) AddHeading("Shortcuts");
            foreach (ModuleAction action in module.Actions) AddHotkey(action);
            if (module.Settings.Count > 0) AddHeading("Settings");
            foreach (Setting setting in module.Settings) AddSetting(setting);
        }

        // ---- Rows ----

        void AddHotkey(ModuleAction action)
        {
            var box = new HotkeyBox { Hotkey = action.Hotkey, AccessibleName = action.Name + " shortcut" };
            var input = new InputBox(box) { Width = Px(200), AccessibleName = box.AccessibleName };
            SettingRow status = AddRow(action.Name, "", input);
            Action refresh = delegate
            {
                status.Detail = action.HotkeyError ?? "Backspace to remove";
                status.DetailColor = action.HotkeyError == null ? Color.Empty : Theme.Current.Danger;
            };
            refresh();
            box.Enter += delegate { app.Modules.SuspendHotkeys(); };
            box.Leave += delegate { app.Modules.RegisterHotkeys(); };
            box.HotkeyChosen += delegate
            {
                app.Modules.SetHotkey(action, box.Hotkey);
                nav.Focus(); // done; also makes a second key press use the new shortcut
            };
            app.Modules.HotkeysChanged += refresh;
            box.Disposed += delegate { app.Modules.HotkeysChanged -= refresh; };
        }

        void AddSetting(Setting setting)
        {
            Control editor;
            Action show; // setting -> editor, also when the module itself changes the value
            var boolean = setting as BoolSetting;
            var number = setting as NumberSetting;
            var choice = setting as ChoiceSetting;
            var text = setting as TextSetting;
            if (boolean != null)
            {
                var toggle = new ToggleSwitch();
                show = delegate { toggle.Checked = boolean.Value; };
                show();
                toggle.CheckedChanged += delegate { boolean.Value = toggle.Checked; };
                editor = toggle;
            }
            else if (number != null)
            {
                var spinner = new NumberBox(number.Min, number.Max);
                show = delegate { spinner.Value = number.Value; };
                show();
                spinner.ValueChanged += delegate { number.Value = spinner.Value; };
                spinner.Box.AccessibleName = setting.Label;
                editor = spinner;
            }
            else if (choice != null)
            {
                var combo = new ChoiceBox { Width = Px(220) };
                foreach (KeyValuePair<string, string> option in choice.Options) combo.Items.Add(option.Value);
                show = delegate { combo.SelectedIndex = choice.Options.ToList().FindIndex(o => o.Key == choice.Value); };
                show();
                combo.SelectedIndexChanged += delegate { if (combo.SelectedIndex >= 0) choice.Value = choice.Options[combo.SelectedIndex].Key; };
                editor = combo;
            }
            else if (text != null)
            {
                var input = new InputBox(null) { Width = Px(240) };
                TextBox box = input.Box;
                show = delegate { box.Text = text.Value; };
                show();
                box.Leave += delegate { text.Value = box.Text.Trim(); };
                box.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.KeyCode != Keys.Enter) return;
                    text.Value = box.Text.Trim();
                    e.SuppressKeyPress = true;
                };
                box.AccessibleName = setting.Label;
                editor = input;
            }
            else return; // a kind of setting this version cannot show

            editor.AccessibleName = setting.Label;
            EventHandler changed = delegate { show(); };
            setting.Changed += changed;
            editor.Disposed += delegate { setting.Changed -= changed; };
            AddRow(setting.Label, setting.Description, editor);
        }

        SettingRow AddRow(string title, string description, Control editor)
        {
            var row = new SettingRow(title, description, editor);
            Add(row, 0, Px(Theme.Win11 ? 4 : 10));
            return row;
        }

        void AddTitle(string text) { Add(new TextBlock(text, Theme.Current.Display, Theme.Current.Text), 0, Px(20)); }

        void AddHeading(string text)
        {
            Add(new TextBlock(text, Theme.Current.BodyStrong, Theme.Current.Text), Px(Theme.Win11 ? 24 : 22), Px(Theme.Win11 ? 8 : 10));
        }

        void AddText(string text, Color color) { Add(new TextBlock(text, Theme.Current.Body, color), 0, Px(16)); }

        void Add(Control control, int top, int bottom)
        {
            control.Margin = new Padding(0, top, 0, bottom);
            content.Controls.Add(control);
        }
    }

    // ---- Parts of the settings window ----

    class NavItem
    {
        public readonly string Text, Glyph;
        public NavItem(string text, string glyph) { Text = text; Glyph = glyph; }
        public override string ToString() { return Text; } // read by screen readers
    }

    /// <summary>The page list, drawn by the form; remembers which item the mouse is over.</summary>
    class NavList : ListBox
    {
        public int Hot = -1;
        public bool KeyboardCues { get { return ShowFocusCues; } }

        public NavList()
        {
            BorderStyle = BorderStyle.None;
            DrawMode = DrawMode.OwnerDrawFixed;
            IntegralHeight = false;
        }

        void SetHot(int index)
        {
            if (index == Hot) return;
            if (Hot >= 0 && Hot < Items.Count) Invalidate(GetItemRectangle(Hot));
            Hot = index;
            if (Hot >= 0 && Hot < Items.Count) Invalidate(GetItemRectangle(Hot));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = IndexFromPoint(e.Location);
            SetHot(index == NoMatches ? -1 : index);
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHot(-1); }

        /// <summary>Draws each item in memory first, so a half-drawn one is never visible.</summary>
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            // Not a Bitmap: text drawn on one loses its smoothing.
            using (BufferedGraphics buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                base.OnDrawItem(new DrawItemEventArgs(buffer.Graphics, e.Font, e.Bounds, e.Index, e.State));
                buffer.Render();
            }
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_ERASEBKGND = 0x14;
            if (m.Msg != WM_ERASEBKGND) { base.WndProc(ref m); return; }
            // Items fill their own background; erasing it first would make them flicker.
            int used = Items.Count == 0 ? 0 : Math.Max(0, GetItemRectangle(Items.Count - 1).Bottom);
            using (Graphics g = Graphics.FromHdc(m.WParam))
            using (var brush = new SolidBrush(BackColor)) g.FillRectangle(brush, 0, used, Width, Math.Max(0, Height - used));
            m.Result = (IntPtr)1;
        }
    }

    /// <summary>The app's icon, name and version above the page list.</summary>
    class SideHeader : Control
    {
        readonly Icon icon;

        public SideHeader(Icon icon)
        {
            this.icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            int size = Theme.Px(32), x = Theme.Px(Theme.Win11 ? 20 : 18), y = (Height - size) / 2;
            g.DrawIcon(icon, new Rectangle(x, y, size, size));
            int tx = x + size + Theme.Px(12);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            int th = t.BodyStrong.Height, sh = t.Font.Height;
            int top = (Height - th - sh) / 2;
            TextRenderer.DrawText(g, "Simple Tools", t.BodyStrong, new Rectangle(tx, top, Width - tx - Theme.Px(8), th), t.Text, flags);
            TextRenderer.DrawText(g, "Version " + Updater.Current, t.Font, new Rectangle(tx, top + th, Width - tx - Theme.Px(8), sh), t.TextSecondary, flags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) icon.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>A control whose height depends on the width it is given.</summary>
    interface IStackItem
    {
        int HeightFor(int width);
    }

    /// <summary>A scrolling page that stacks its controls top to bottom at the full (capped) width.</summary>
    class StackPanel : Panel
    {
        public int MaxContentWidth = int.MaxValue;
        bool arranging;

        public StackPanel()
        {
            AutoScroll = true;
            DoubleBuffered = true;
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (!arranging) Arrange();
            base.OnLayout(e); // shows or hides the scroll bar for AutoScrollMinSize
        }

        void Arrange()
        {
            arranging = true;
            try
            {
                // Twice at most: showing or hiding the scroll bar changes the width available.
                for (int pass = 0; pass < 2; pass++)
                {
                    int clientWidth = ClientSize.Width;
                    int width = Math.Max(Theme.Px(200), Math.Min(clientWidth - Padding.Horizontal, MaxContentWidth));
                    int y = Padding.Top + AutoScrollPosition.Y;
                    foreach (Control c in Controls)
                    {
                        if (!c.Visible) continue;
                        y += c.Margin.Top;
                        var item = c as IStackItem;
                        int h = item != null ? item.HeightFor(width) : c.Height;
                        c.SetBounds(Padding.Left, y, width, h);
                        y += h + c.Margin.Bottom;
                    }
                    AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y + Padding.Bottom);
                    if (ClientSize.Width == clientWidth) break;
                }
            }
            finally { arranging = false; }
        }
    }

    /// <summary>Wrapped text on a page: the title, headings and descriptions.</summary>
    class TextBlock : Control, IStackItem
    {
        const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;
        readonly Font font;
        readonly Color color;

        public TextBlock(string text, Font font, Color color)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            Text = text ?? "";
            this.font = font;
            this.color = color;
        }

        public int HeightFor(int width)
        {
            return TextRenderer.MeasureText(Text, font, new Size(width, int.MaxValue), Flags).Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            TextRenderer.DrawText(e.Graphics, Text, font, ClientRectangle, color, Flags);
        }
    }

    /// <summary>One setting: its name and description on the left, its control on the right. A card on Windows 11.</summary>
    class SettingRow : Panel, IStackItem
    {
        const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPadding;
        readonly string title;
        readonly Control editor;
        string detail;
        Color detailColor = Color.Empty;
        Rectangle titleRect, detailRect;

        public SettingRow(string title, string detail, Control editor)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            this.title = title ?? "";
            this.detail = detail ?? "";
            this.editor = editor;
            AccessibleName = this.title;
            BackColor = Theme.Current.Surface;
            Controls.Add(editor);
            editor.SizeChanged += delegate { Relayout(); };
        }

        /// <summary>The description, which some rows use as a status line.</summary>
        public string Detail
        {
            get { return detail; }
            set { detail = (value ?? "").Trim(); Relayout(); Invalidate(); }
        }

        /// <summary>Colour of the description; Color.Empty for the usual secondary text.</summary>
        public Color DetailColor
        {
            get { return detailColor; }
            set { detailColor = value; Invalidate(); }
        }

        void Relayout()
        {
            if (Parent != null) Parent.PerformLayout();
        }

        static int Pad { get { return Theme.Win11 ? Theme.Px(16) : 0; } }

        public int HeightFor(int width)
        {
            Theme t = Theme.Current;
            int textWidth = Math.Max(Theme.Px(120), width - Pad * 2 - editor.Width - Theme.Px(24));
            int th = TextRenderer.MeasureText(title, t.Body, new Size(textWidth, int.MaxValue), Flags).Height;
            int dh = detail.Length == 0 ? 0 : TextRenderer.MeasureText(detail, t.Font, new Size(textWidth, int.MaxValue), Flags).Height;
            int gap = dh > 0 ? Theme.Px(2) : 0;
            int min = Theme.Win11 ? Theme.Px(dh > 0 ? 68 : 56) : Theme.Px(dh > 0 ? 52 : 40);
            int height = Math.Max(min, Math.Max(th + gap + dh, editor.Height) + Theme.Px(Theme.Win11 ? 26 : 12));
            int top = (height - (th + gap + dh)) / 2;
            titleRect = new Rectangle(Pad, top, textWidth, th);
            detailRect = new Rectangle(Pad, top + th + gap, textWidth, dh);
            editor.Location = new Point(width - Pad - editor.Width, (height - editor.Height) / 2);
            return height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            if (Theme.Win11)
            {
                var r = new Rectangle(0, 0, Width, Height);
                Theme.FillRound(g, BackColor, r, t.Radius);
                Theme.StrokeRound(g, t.Dark ? Theme.Blend(Color.Black, t.Window, 0.3) : t.Stroke, r, t.Radius);
            }
            TextRenderer.DrawText(g, title, t.Body, titleRect, t.Text, Flags);
            if (detail.Length > 0)
                TextRenderer.DrawText(g, detail, t.Font, detailRect, detailColor.IsEmpty ? t.TextSecondary : detailColor, Flags);
        }
    }

    /// <summary>Shows a shortcut and records a new one when focused.</summary>
    class HotkeyBox : TextBox
    {
        Hotkey hotkey = Hotkey.None;
        public event EventHandler HotkeyChosen;

        public HotkeyBox()
        {
            ReadOnly = true;
            TextAlign = HorizontalAlignment.Center;
            ShortcutsEnabled = false;
            Cursor = Cursors.Hand;
        }

        public Hotkey Hotkey
        {
            get { return hotkey; }
            set { hotkey = value; ShowCurrent(); }
        }

        void ShowCurrent() { Text = hotkey.IsNone ? "None" : hotkey.ToString(); }

        protected override void OnEnter(EventArgs e) { base.OnEnter(e); Text = "Press keys"; }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); ShowCurrent(); }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            bool win = PlatformNative.GetAsyncKeyState(Keys.LWin) < 0 || PlatformNative.GetAsyncKeyState(Keys.RWin) < 0;
            if (!win && (code == Keys.Tab || keyData == Keys.Escape)) // leave the box without changing anything
            {
                Control scope = FindForm() ?? (Control)Parent;
                scope.SelectNextControl(this, (keyData & Keys.Shift) == 0, true, true, true);
                return true;
            }
            var pressed = new Hotkey(keyData, win);
            if (keyData == Keys.Back || keyData == Keys.Delete) pressed = Hotkey.None;
            else if (!pressed.IsUsable) return true;
            Hotkey = pressed;
            if (HotkeyChosen != null) HotkeyChosen(this, EventArgs.Empty);
            return true;
        }
    }
}
