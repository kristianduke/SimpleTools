using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SimpleTools.Ui
{
    /// <summary>
    /// Colours, fonts and metrics for the Windows 11 look (Windows 10 look on older systems),
    /// following the system light/dark setting and accent colour. Shared by every styled window.
    /// </summary>
    sealed class Theme : IDisposable
    {
        /// <summary>
        /// Whether to use the Windows 11 look: as chosen in the settings, otherwise from the real build number.
        /// SIMPLETOOLS_STYLE=win10 or win11 overrides both, and SIMPLETOOLS_THEME=light or dark overrides the
        /// colour mode, so every look can be checked on one machine.
        /// </summary>
        public static bool Win11 { get; private set; }
        public static readonly float Scale;
        static Theme current;

        /// <summary>Raised on the UI thread after the style, the system theme or the accent colour changed.</summary>
        public static event EventHandler Changed;

        static Theme()
        {
            Win11 = ChooseStyle(null);
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = g.DpiX / 96f;
            SystemEvents.UserPreferenceChanged += delegate(object s, UserPreferenceChangedEventArgs e)
            {
                if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color &&
                    e.Category != UserPreferenceCategory.VisualStyle) return;
                Theme fresh = new Theme();
                if (current != null && fresh.Same(current)) { fresh.Dispose(); return; }
                Replace(fresh);
            };
        }

        static void Replace(Theme fresh)
        {
            Theme old = current;
            current = fresh;
            if (Changed != null) Changed(null, EventArgs.Empty);
            if (old != null) old.Dispose();
        }

        /// <summary>Switches every open window to "win10" or "win11"; anything else follows the Windows version.</summary>
        public static void SetStyle(string style)
        {
            bool win11 = ChooseStyle(style);
            if (win11 == Win11) return;
            Win11 = win11;
            if (current != null) Replace(new Theme());
        }

        static bool ChooseStyle(string chosen)
        {
            string forced = (Environment.GetEnvironmentVariable("SIMPLETOOLS_STYLE") ?? chosen ?? "").Trim().ToLowerInvariant();
            if (forced == "win10") return false;
            if (forced == "win11") return true;
            return UiNative.OsBuild() >= 22000;
        }

        public static Theme Current { get { return current ?? (current = new Theme()); } }
        public static int Px(float value) { return (int)Math.Round(value * Scale); }

        public readonly bool Dark;
        public readonly Color Window, Surface, Stroke, Divider, Text, TextSecondary, TextTertiary;
        public readonly Color Hover, Pressed, Selected, SelectedHover, SelectedBorder, Track;
        public readonly Color Accent, OnAccent, AccentText, MenuBack, MenuStroke, Danger;
        public readonly int Radius, SmallRadius, RowHeight;
        /// <summary>Font is the compact 9 pt text of lists; Body and Display are the larger text of settings pages.</summary>
        public readonly Font Font, Semibold, Title, Small, Body, BodyStrong, Display, Icons, SmallIcons, NavIcons;
        public readonly string IconFamily;

        Theme()
        {
            Dark = ReadDark();
            Color accentBase, accentLight2, accentDark1;
            ReadAccent(out accentBase, out accentLight2, out accentDark1);
            Danger = Dark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
            if (Win11)
            {
                Window = Dark ? Rgb(0x202020) : Rgb(0xF3F3F3);
                Surface = Dark ? Rgb(0x2B2B2B) : Rgb(0xFBFBFB);
                Stroke = Dark ? Rgb(0x1D1D1D) : Rgb(0xE5E5E5);
                Divider = Dark ? Rgb(0x3A3A3A) : Rgb(0xEBEBEB);
                Hover = Dark ? Blend(Color.White, Surface, 0.06) : Blend(Color.Black, Surface, 0.04);
                Pressed = Dark ? Blend(Color.White, Surface, 0.04) : Blend(Color.Black, Surface, 0.025);
                Selected = Dark ? Blend(Color.White, Surface, 0.085) : Blend(Color.Black, Surface, 0.06);
                SelectedHover = Dark ? Blend(Color.White, Surface, 0.11) : Blend(Color.Black, Surface, 0.08);
                SelectedBorder = Color.Empty;
                Accent = Dark ? accentLight2 : accentDark1;
                MenuBack = Dark ? Rgb(0x2C2C2C) : Rgb(0xF9F9F9);
                MenuStroke = Dark ? Rgb(0x404040) : Rgb(0xDCDCDC);
                Radius = Px(8);
                SmallRadius = Px(4);
                RowHeight = Px(28);
            }
            else
            {
                // Windows 10: flat and square, File Explorer's blue selection in light mode, the accent as is.
                Window = Dark ? Rgb(0x1F1F1F) : Rgb(0xF2F2F2);
                Surface = Dark ? Rgb(0x191919) : Color.White;
                Stroke = Dark ? Rgb(0x3F3F3F) : Rgb(0xD9D9D9);
                Divider = Dark ? Rgb(0x333333) : Rgb(0xE5E5E5);
                Hover = Dark ? Rgb(0x2D2D2D) : Rgb(0xE5F3FF);
                Pressed = Dark ? Rgb(0x404040) : Rgb(0xCCE8FF);
                Selected = Dark ? Rgb(0x434343) : Rgb(0xCCE8FF);
                SelectedHover = Dark ? Rgb(0x4D4D4D) : Rgb(0xC4E3FD);
                SelectedBorder = Dark ? Color.Empty : Rgb(0x99D1FF);
                Accent = accentBase;
                MenuBack = Dark ? Rgb(0x2B2B2B) : Rgb(0xF2F2F2);
                MenuStroke = Dark ? Rgb(0x4A4A4A) : Rgb(0xCCCCCC);
                Radius = 0;
                SmallRadius = 0;
                RowHeight = Px(24);
            }
            Text = Dark ? Color.White : Rgb(0x1B1B1B);
            TextSecondary = Dark ? Rgb(0xC5C5C5) : Rgb(0x5F5F5F);
            TextTertiary = Dark ? Rgb(0x9A9A9A) : Rgb(0x8A8A8A);
            Track = Dark ? Blend(Color.White, Surface, 0.12) : Blend(Color.Black, Surface, 0.09);
            OnAccent = Win11 && Dark ? Color.Black : Color.White;
            AccentText = Win11 ? (Dark ? accentLight2 : accentDark1) : (Dark ? accentLight2 : accentBase);

            Font = MakeFont(Win11 ? "Segoe UI Variable Text" : "Segoe UI", 9f, FontStyle.Regular);
            Semibold = MakeFont("Segoe UI Semibold", 9f, FontStyle.Regular);
            Title = MakeFont(Win11 ? "Segoe UI Variable Display Semib" : "Segoe UI Semibold", 15f, FontStyle.Regular, "Segoe UI Semibold");
            Small = MakeFont(Win11 ? "Segoe UI Variable Small" : "Segoe UI", 8f, FontStyle.Regular);
            Body = MakeFont(Win11 ? "Segoe UI Variable Text" : "Segoe UI", 10.5f, FontStyle.Regular);
            BodyStrong = MakeFont(Win11 ? "Segoe UI Variable Text Semibold" : "Segoe UI Semibold", 10.5f, FontStyle.Regular, "Segoe UI Semibold");
            Display = Win11 ? MakeFont("Segoe UI Variable Display Semib", 21f, FontStyle.Regular, "Segoe UI Semibold")
                            : MakeFont("Segoe UI Semilight", 21f, FontStyle.Regular, "Segoe UI Light");
            IconFamily = Win11 && Installed("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
            Icons = new Font(IconFamily, 10.5f);
            SmallIcons = new Font(IconFamily, 7f);
            NavIcons = new Font(IconFamily, 12f);
        }

        bool Same(Theme other) { return other.Dark == Dark && other.Accent == Accent; }

        public void Dispose()
        {
            foreach (Font f in new[] { Font, Semibold, Title, Small, Body, BodyStrong, Display, Icons, SmallIcons, NavIcons }) f.Dispose();
        }

        static Color Rgb(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }

        public static Color Blend(Color over, Color under, double alpha)
        {
            return Color.FromArgb(
                (int)Math.Round(under.R + (over.R - under.R) * alpha),
                (int)Math.Round(under.G + (over.G - under.G) * alpha),
                (int)Math.Round(under.B + (over.B - under.B) * alpha));
        }

        // ---- Colours of buttons, text boxes and drop-downs, on a given background ----

        public Color ControlFill(Color under)
        {
            if (Win11) return Dark ? Blend(Color.White, under, 0.061) : Blend(Color.White, under, 0.7);
            return Dark ? Rgb(0x333333) : Rgb(0xCCCCCC);
        }

        public Color ControlHover(Color under)
        {
            if (Win11) return Dark ? Blend(Color.White, under, 0.084) : Blend(Rgb(0xF6F6F6), under, 0.5);
            return ControlFill(under); // Windows 10 shows hover with a border instead
        }

        public Color ControlPressed(Color under)
        {
            if (Win11) return Dark ? Blend(Color.White, under, 0.033) : Blend(Rgb(0xF6F6F6), under, 0.3);
            return Dark ? Rgb(0x666666) : Rgb(0x999999);
        }

        /// <summary>Hairline border on Windows 11; the 2 px hover border on Windows 10.</summary>
        public Color ControlStroke(Color under)
        {
            if (Win11) return Dark ? Blend(Color.White, under, 0.075) : Blend(Color.Black, under, 0.075);
            return Dark ? Rgb(0x858585) : Rgb(0x7A7A7A);
        }

        /// <summary>The underline of a Windows 11 text box, or the resting border of a Windows 10 one.</summary>
        public Color InputLine(Color under, bool hot)
        {
            if (Win11) return Dark ? Blend(Color.White, under, 0.54) : Blend(Color.Black, under, 0.45);
            if (Dark) return hot ? Rgb(0xA6A6A6) : Rgb(0x707070);
            return hot ? Rgb(0x666666) : Rgb(0x999999);
        }

        public Color InputFill(Color under, bool hot, bool focused)
        {
            if (!Win11) return Dark ? Blend(Color.Black, under, 0.4) : Color.White;
            if (focused) return Dark ? Blend(Rgb(0x1E1E1E), under, 0.7) : Color.White;
            return hot ? ControlHover(under) : ControlFill(under);
        }

        static bool Installed(string family)
        {
            using (var f = new Font(family, 9f)) return f.Name == family;
        }

        static Font MakeFont(string family, float size, FontStyle style, string fallback = "Segoe UI")
        {
            var font = new Font(family, size, style);
            if (font.Name == family) return font;
            font.Dispose();
            return new Font(fallback, size, style);
        }

        static bool ReadDark()
        {
            string forced = (Environment.GetEnvironmentVariable("SIMPLETOOLS_THEME") ?? "").Trim().ToLowerInvariant();
            if (forced == "dark") return true;
            if (forced == "light") return false;
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                                             "AppsUseLightTheme", 1);
                return v is int && (int)v == 0 && !SystemInformation.HighContrast;
            }
            catch (Exception) { return false; }
        }

        static void ReadAccent(out Color baseColor, out Color light2, out Color dark1)
        {
            baseColor = Color.FromArgb(0, 120, 212);
            light2 = Color.FromArgb(118, 185, 237);
            dark1 = Color.FromArgb(0, 95, 184);
            try
            {
                var palette = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent",
                                                "AccentPalette", null) as byte[];
                if (palette != null && palette.Length >= 32)
                {
                    Func<int, Color> at = i => Color.FromArgb(palette[i * 4], palette[i * 4 + 1], palette[i * 4 + 2]);
                    light2 = at(1);
                    baseColor = at(3);
                    dark1 = at(4);
                    return;
                }
                uint color;
                bool opaque;
                if (UiNative.DwmGetColorizationColor(out color, out opaque) == 0)
                {
                    baseColor = Color.FromArgb((int)(color | 0xFF000000));
                    light2 = Blend(Color.White, baseColor, 0.45);
                    dark1 = Blend(Color.Black, baseColor, 0.2);
                }
            }
            catch (Exception) { }
        }

        // ---- Window chrome ----

        /// <summary>Dark title bar to match the theme; on Windows 11 the caption also blends into the window.</summary>
        public void ApplyChrome(IntPtr hwnd) { ApplyChrome(hwnd, Window); }

        public void ApplyChrome(IntPtr hwnd, Color caption)
        {
            int dark = Dark ? 1 : 0;
            if (UiNative.DwmSetWindowAttribute(hwnd, UiNative.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, 4) != 0)
                UiNative.DwmSetWindowAttribute(hwnd, UiNative.DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, 4);
            // The Windows 10 look has the system's own caption colour. Windows 10 itself ignores this attribute.
            int color = Win11 ? ColorTranslator.ToWin32(caption) : UiNative.DWMWA_COLOR_DEFAULT;
            UiNative.DwmSetWindowAttribute(hwnd, UiNative.DWMWA_CAPTION_COLOR, ref color, 4);
            UiNative.AllowDarkMenus(hwnd, Dark);
        }

        /// <summary>Windows 11 rounds popup menus only when asked.</summary>
        public static void RoundPopup(IntPtr hwnd)
        {
            int round = Win11 ? UiNative.DWMWCP_ROUNDSMALL : UiNative.DWMWCP_DEFAULT;
            UiNative.DwmSetWindowAttribute(hwnd, UiNative.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, 4);
        }

        // ---- Drawing ----

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { path.AddRectangle(r); return path; }
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void FillRound(Graphics g, Color color, RectangleF r, float radius)
        {
            using (var brush = new SolidBrush(color))
            {
                if (radius < 1) { g.FillRectangle(brush, r); return; }
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath p = RoundRect(r, radius)) g.FillPath(brush, p);
                g.SmoothingMode = old;
            }
        }

        public static void StrokeRound(Graphics g, Color color, RectangleF r, float radius)
        {
            using (var pen = new Pen(color))
            {
                if (radius < 1) { g.DrawRectangle(pen, r.X, r.Y, r.Width - 1, r.Height - 1); return; }
                SmoothingMode old = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath p = RoundRect(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), radius))
                    g.DrawPath(pen, p);
                g.SmoothingMode = old;
            }
        }

        /// <summary>A border drawn inside r, of the given width (the 2 px borders of Windows 10 controls).</summary>
        public static void StrokeInside(Graphics g, Color color, Rectangle r, int width)
        {
            using (var brush = new SolidBrush(color))
            {
                g.FillRectangle(brush, r.X, r.Y, r.Width, width);
                g.FillRectangle(brush, r.X, r.Bottom - width, r.Width, width);
                g.FillRectangle(brush, r.X, r.Y, width, r.Height);
                g.FillRectangle(brush, r.Right - width, r.Y, width, r.Height);
            }
        }

        /// <summary>The keyboard focus outline: 2 px around the control, rounded on Windows 11.</summary>
        public void FocusRing(Graphics g, Rectangle r, int radius)
        {
            if (!Win11) { StrokeInside(g, Text, r, Math.Max(2, Px(2))); return; }
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float w = Px(2);
            using (var pen = new Pen(Text, w))
            using (GraphicsPath p = RoundRect(new RectangleF(r.X + w / 2, r.Y + w / 2, r.Width - w, r.Height - w), radius))
                g.DrawPath(pen, p);
            g.SmoothingMode = old;
        }

        public void Glyph(Graphics g, string glyph, Rectangle r, Color color, Font font = null)
        {
            TextRenderer.DrawText(g, glyph, font ?? Icons, r, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsTranslateTransform);
        }

        // ---- Menus ----

        public ContextMenuStrip CreateMenu()
        {
            var menu = new ContextMenuStrip { Renderer = new MenuRenderer(), ShowImageMargin = false, ShowCheckMargin = true };
            menu.HandleCreated += delegate { RoundPopup(menu.Handle); };
            menu.Opening += delegate { StyleMenu(menu); };
            return menu;
        }

        public static void StyleMenu(ToolStripDropDown menu)
        {
            Theme t = Current;
            menu.Renderer = new MenuRenderer();
            menu.Font = t.Font;
            menu.BackColor = t.MenuBack;
            menu.ForeColor = t.Text;
            menu.Padding = new Padding(Px(4), Px(4), Px(4), Px(4));
            foreach (ToolStripItem item in menu.Items)
            {
                item.ForeColor = t.Text;
                if (item is ToolStripMenuItem) item.Padding = new Padding(Px(4), Px(5), Px(8), Px(5));
                var sub = item as ToolStripMenuItem;
                if (sub != null && sub.HasDropDownItems && sub.DropDown != null) StyleMenu(sub.DropDown);
            }
        }
    }

    /// <summary>Flat Windows 11 / 10 style menus: rounded hover highlight, theme colours.</summary>
    class MenuRenderer : ToolStripRenderer
    {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (var b = new SolidBrush(Theme.Current.MenuBack)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            if (Theme.Win11) return; // the system draws the border of rounded popups
            using (var pen = new Pen(Theme.Current.MenuStroke))
                e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            Theme t = Theme.Current;
            if (Theme.Win11)
            {
                var r = new Rectangle(Theme.Px(2), 0, e.Item.Width - Theme.Px(4), e.Item.Height);
                Theme.FillRound(e.Graphics, Theme.Blend(t.Dark ? Color.White : Color.Black, t.MenuBack, t.Dark ? 0.08 : 0.05),
                                r, t.SmallRadius);
            }
            else
                using (var b = new SolidBrush(t.Dark ? Color.FromArgb(0x41, 0x41, 0x41) : Color.FromArgb(0xDA, 0xDA, 0xDA)))
                    e.Graphics.FillRectangle(b, 0, 0, e.Item.Width, e.Item.Height);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            Theme t = Theme.Current;
            var item = e.Item as ToolStripMenuItem;
            bool shortcut = item != null && e.Text != item.Text; // the shortcut column is drawn as a second text
            e.TextColor = !e.Item.Enabled ? t.TextTertiary : shortcut ? t.TextSecondary : t.Text;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (var pen = new Pen(Theme.Current.MenuStroke))
                e.Graphics.DrawLine(pen, Theme.Px(4), y, e.Item.Width - Theme.Px(4), y);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Theme t = Theme.Current;
            t.Glyph(e.Graphics, "\uE73E", e.ImageRectangle, e.Item.Enabled ? t.Text : t.TextTertiary, t.SmallIcons);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            Theme t = Theme.Current;
            t.Glyph(e.Graphics, "\uE76C", e.ArrowRectangle, t.TextSecondary, t.SmallIcons);
        }
    }
}
