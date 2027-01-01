using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SimpleTools.Ui;

namespace SimpleTools.SpeedTest
{
    /// <summary>Speed texts in the chosen unit, and the colours and fonts of this tool.</summary>
    static class Look
    {
        public const TextFormatFlags Left = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                                            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
        public const TextFormatFlags Center = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                                              TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter;
        public const string NoValue = "\u2013";
        static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        public static bool Bytes;
        public static string Unit { get { return Bytes ? "MB/s" : "Mbps"; } }
        public static double InUnit(double mbps) { return Bytes ? mbps / 8 : mbps; }

        public static string Speed(double mbps)
        {
            if (double.IsNaN(mbps)) return NoValue;
            double v = InUnit(mbps);
            return v.ToString(v < 9.995 ? "0.00" : v < 99.95 ? "0.0" : "0");
        }

        public static string Ms(double ms) { return double.IsNaN(ms) ? NoValue : ms.ToString(ms < 9.95 ? "0.0" : "0"); }

        /// <summary>Download has the accent colour.</summary>
        public static Color Down { get { return Theme.Current.Accent; } }

        /// <summary>Upload is orange, or blue when the accent colour is itself warm, so the two always differ.</summary>
        public static Color Up
        {
            get
            {
                Theme t = Theme.Current;
                float hue = t.Accent.GetHue();
                bool warm = t.Accent.GetSaturation() > 0.15f && (hue < 75 || hue > 320);
                if (warm) return t.Dark ? Color.FromArgb(0x3E, 0x95, 0xDB) : Color.FromArgb(0x0F, 0x7F, 0xC4);
                return t.Dark ? Color.FromArgb(0xD9, 0x76, 0x2B) : Color.FromArgb(0xC2, 0x57, 0x0C);
            }
        }

        public static Color Of(bool upload) { return upload ? Up : Down; }

        /// <summary>The full width of a text. (Measuring with the ellipsis flag would give a shortened one.)</summary>
        public static int Width(Graphics g, string text, Font font)
        {
            return TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;
        }

        /// <summary>The heading typeface of the current style in another size. Kept, because it is needed for every frame.</summary>
        public static Font Big(float size) { return Cached(Theme.Current.Display, size); }
        public static Font Icon(float size) { return Cached(Theme.Current.Icons, size); }

        static Font Cached(Font like, float size)
        {
            string key = like.Name + size;
            Font font;
            if (!Fonts.TryGetValue(key, out font)) Fonts[key] = font = new Font(like.Name, size, like.Style);
            return font;
        }

        [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int param, out bool value, int flags);

        /// <summary>The "Animation effects" switch in the Windows accessibility settings.</summary>
        public static bool Animations
        {
            get
            {
                bool on;
                return !SystemParametersInfo(0x1042, 0, out on, 0) || on; // SPI_GETCLIENTAREAANIMATION
            }
        }

        /// <summary>Moves a shown value towards its target; true while it still moves.</summary>
        public static bool Ease(ref double shown, double target, double amount)
        {
            if (shown == target) return false;
            shown += (target - shown) * amount;
            if (Math.Abs(target - shown) < 0.0005 * Math.Max(1, Math.Abs(target))) shown = target;
            return true;
        }
    }

    /// <summary>Base of the drawn parts: a card surface in the system style.</summary>
    abstract class Visual : Control
    {
        protected Visual()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(Parent.BackColor);
            var r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(g, t.Surface, r, t.Radius);
            g.SmoothingMode = Theme.Win11 ? SmoothingMode.AntiAlias : SmoothingMode.None;
            Draw(g, t);
            g.SmoothingMode = SmoothingMode.None;
            Theme.StrokeRound(g, t.Dark && Theme.Win11 ? Theme.Blend(Color.Black, t.Window, 0.3) : t.Stroke, r, t.Radius);
        }

        protected abstract void Draw(Graphics g, Theme t);
        protected static int Px(float v) { return Theme.Px(v); }
    }

    /// <summary>
    /// The dial: download on the outer arc, upload on the inner one. Windows 11 gets smooth arcs,
    /// Windows 10 a flat dial of separate bars. While idle its centre is the start button.
    /// </summary>
    class Gauge : Visual
    {
        const float StartAngle = 135, Sweep = 270;
        static readonly double[] Low = { 0, 1, 5, 10, 25, 50, 100, 250, 500, 1000 };
        static readonly double[] High = { 0, 10, 50, 100, 250, 500, 1000, 2500, 5000, 10000 };
        double down, up, number, burst = 1;
        bool hot, big;
        DateTime last = DateTime.Now;
        readonly DateTime start = DateTime.Now;

        public TestRun Test;
        public event EventHandler StartClicked;

        public Gauge()
        {
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = "Start speed test";
        }

        bool Idle { get { return Test == null || Test.Phase == Phase.Cancelled || Test.Phase == Phase.Failed; } }

        public void Reset(TestRun test)
        {
            Test = test;
            big = false;
            burst = 1;
            AccessibleName = Idle ? "Start speed test" : "Speed test";
            Invalidate();
        }

        /// <summary>Starts the ring that spreads from the dial when a test is done.</summary>
        public void Celebrate()
        {
            if (Theme.Win11 && Look.Animations) burst = 0;
            AccessibleName = "Download " + Look.Speed(Test.Download) + " " + Look.Unit + ", upload " + Look.Speed(Test.Upload) + " " + Look.Unit;
        }

        /// <summary>Advances the animation; returns whether another frame is needed.</summary>
        public bool Advance(bool active)
        {
            double elapsed = Math.Min(0.1, (DateTime.Now - last).TotalSeconds);
            last = DateTime.Now;
            double amount = Look.Animations ? 1 - Math.Exp(-elapsed * 7) : 1;
            bool idle = Idle;
            Phase phase = idle ? Phase.Cancelled : Test.Phase;
            double downTarget = idle ? 0 : phase == Phase.Download ? Test.Speed : Known(Test.Download);
            double upTarget = idle ? 0 : phase == Phase.Upload ? Test.Speed : Known(Test.Upload);
            if (Look.InUnit(Math.Max(downTarget, upTarget)) > 1000) big = true;
            bool moving = Look.Ease(ref down, downTarget, amount);
            moving |= Look.Ease(ref up, upTarget, amount);
            moving |= Look.Ease(ref number, phase == Phase.Upload ? upTarget : downTarget, amount);
            if (burst < 1) { burst = Math.Min(1, burst + elapsed / 1.1); moving = true; }
            bool pulse = active && Look.Animations && idle && Theme.Win11;
            bool searching = !idle && phase < Phase.Download;
            if (moving || searching) Invalidate();
            else if (pulse) Invalidate(Rectangle.Inflate(StartButton, Px(24), Px(24)));
            return moving || pulse || searching;
        }

        static double Known(double v) { return double.IsNaN(v) ? 0 : v; }

        /// <summary>Position on the dial, 0 to 1. Steps between the marks are equal, so slow speeds are readable too.</summary>
        double Position(double mbps)
        {
            double v = Look.InUnit(mbps);
            double[] scale = big ? High : Low;
            for (int i = 1; i < scale.Length; i++)
                if (v <= scale[i]) return (i - 1 + (v - scale[i - 1]) / (scale[i] - scale[i - 1])) / (scale.Length - 1);
            return 1;
        }

        static PointF OnCircle(PointF c, float radius, double degrees)
        {
            double a = degrees * Math.PI / 180;
            return new PointF(c.X + (float)(Math.Cos(a) * radius), c.Y + (float)(Math.Sin(a) * radius));
        }

        static RectangleF Around(PointF c, float radius) { return new RectangleF(c.X - radius, c.Y - radius, radius * 2, radius * 2); }

        PointF Middle { get { return new PointF(Width / 2f, Height / 2f + Radius * 0.1f); } }
        float Radius { get { return Math.Max(Px(60), Math.Min(Width / 2f - Px(26), (Height - Px(40)) / 1.84f)); } }

        protected override void Draw(Graphics g, Theme t)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            PointF c = Middle;
            float outer = Radius, inner = outer - Px(21);
            bool idle = Idle, searching = !idle && Test.Phase < Phase.Download;
            bool upload = !idle && Test.Phase == Phase.Upload;
            if (Theme.Win11) DrawBurst(g, c, outer);

            if (Theme.Win11)
            {
                SmoothArc(g, t, c, outer, Px(13), Position(down), Look.Down, !idle && Test.Phase == Phase.Download);
                SmoothArc(g, t, c, inner, Px(7), Position(up), Look.Up, upload);
                if (searching) Comet(g, t, c, outer);
            }
            else
            {
                BarArc(g, t, c, outer + Px(6), Px(18), Position(down), Look.Down, searching);
                BarArc(g, t, c, inner - Px(1), Px(8), Position(up), Look.Up, false);
            }
            DrawScale(g, t, c, inner - Px(Theme.Win11 ? 19 : 22));
            if (idle) DrawStart(g, t, c);
            else DrawNumber(g, t, c, searching, upload);
        }

        /// <summary>The ring that spreads when a test is done.</summary>
        void DrawBurst(Graphics g, PointF c, float radius)
        {
            if (burst >= 1) return;
            float spread = radius + Px(60) * (float)(1 - Math.Pow(1 - burst, 3));
            using (var pen = new Pen(Color.FromArgb((int)(150 * (1 - burst)), Look.Down), Px(3))) g.DrawEllipse(pen, Around(c, spread));
            using (var pen = new Pen(Color.FromArgb((int)(110 * (1 - burst)), Look.Up), Px(2))) g.DrawEllipse(pen, Around(c, spread - Px(14)));
        }

        static void SmoothArc(Graphics g, Theme t, PointF c, float radius, float width, double value, Color color, bool live)
        {
            RectangleF r = Around(c, radius);
            using (var pen = new Pen(t.Track, width) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawArc(pen, r, StartAngle, Sweep);
            float sweep = (float)(Sweep * value);
            if (sweep < 0.5f) return;
            // From a muted to the full colour, in short overlapping pieces because GDI+ has no gradient along an arc.
            Color from = Theme.Blend(color, t.Surface, 0.45);
            int pieces = Math.Max(1, (int)(sweep / 4));
            float step = sweep / pieces;
            for (int i = 0; i < pieces; i++)
                using (var pen = new Pen(Theme.Blend(color, from, (i + 1.0) / pieces), width))
                {
                    if (i == 0) pen.StartCap = LineCap.Round;
                    if (i == pieces - 1) pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, r, StartAngle + step * i, i == pieces - 1 ? step : step + 0.8f);
                }
            if (!live) return;
            PointF head = OnCircle(c, radius, StartAngle + sweep);
            using (var b = new SolidBrush(t.Dark ? Color.White : t.Surface)) g.FillEllipse(b, Around(head, width * 0.28f));
        }

        /// <summary>The Windows 10 dial: separate flat bars that light up.</summary>
        void BarArc(Graphics g, Theme t, PointF c, float radius, float length, double value, Color color, bool searching)
        {
            const int Bars = 72;
            double wave = (DateTime.Now - start).TotalSeconds * 0.9 % 1 * Bars;
            using (var on = new Pen(color, Px(3)))
            using (var off = new Pen(t.Track, Px(3)))
                for (int i = 0; i <= Bars; i++)
                {
                    bool lit = searching ? (wave - i + Bars) % Bars < 9 : value > 0 && i <= value * Bars;
                    double angle = StartAngle + Sweep * i / Bars;
                    g.DrawLine(lit ? on : off, OnCircle(c, radius - length, angle), OnCircle(c, radius, angle));
                }
        }

        /// <summary>A light running along the dial while there is no speed to show yet.</summary>
        void Comet(Graphics g, Theme t, PointF c, float radius)
        {
            double time = (DateTime.Now - start).TotalSeconds * 0.75;
            double head = (1 - Math.Cos(time * Math.PI)) / 2;
            bool back = Math.Sin(time * Math.PI) < 0;
            for (int i = 0; i < 14; i++)
            {
                double at = head + (back ? 1 : -1) * i * 0.011;
                if (at < 0 || at > 1) continue;
                using (var b = new SolidBrush(Color.FromArgb(230 - i * 16, t.Accent)))
                    g.FillEllipse(b, Around(OnCircle(c, radius, StartAngle + Sweep * at), Px(6.5f) * (1 - i * 0.045f)));
            }
        }

        void DrawScale(Graphics g, Theme t, PointF c, float radius)
        {
            double[] scale = big ? High : Low;
            double reached = Position(Math.Max(down, up));
            for (int i = 0; i < scale.Length; i++)
            {
                double at = (double)i / (scale.Length - 1);
                PointF p = OnCircle(c, radius, StartAngle + Sweep * at);
                string text = scale[i] >= 1000 ? scale[i] / 1000 + "k" : scale[i].ToString();
                bool lit = reached > 0 && at <= reached;
                TextRenderer.DrawText(g, text, t.Small, new Rectangle((int)p.X - Px(18), (int)p.Y - Px(9), Px(36), Px(18)),
                                      lit ? t.Text : t.TextTertiary, Look.Center);
            }
        }

        Rectangle StartButton
        {
            get { int r = Math.Min(Px(48), (int)(Radius * 0.36f)); PointF c = Middle; return new Rectangle((int)c.X - r, (int)c.Y - r, r * 2, r * 2); }
        }

        void DrawStart(Graphics g, Theme t, PointF c)
        {
            Rectangle r = StartButton;
            Color fill = hot ? Theme.Blend(t.Surface, t.Accent, 0.12) : t.Accent;
            if (Theme.Win11)
            {
                if (Look.Animations)
                    for (int i = 0; i < 2; i++)
                    {
                        double p = ((DateTime.Now - start).TotalSeconds / 2.6 + i * 0.5) % 1;
                        using (var pen = new Pen(Color.FromArgb((int)(90 * (1 - p)), t.Accent), Px(2)))
                            g.DrawEllipse(pen, Around(c, r.Width / 2f + Px(20) * (float)p));
                    }
                using (var b = new LinearGradientBrush(r, Theme.Blend(Color.White, fill, 0.14), fill, 60f)) g.FillEllipse(b, r);
            }
            else using (var b = new SolidBrush(fill)) g.FillRectangle(b, r);
            TextRenderer.DrawText(g, "Start", Look.Big(r.Width < Px(84) ? 13f : 17f), r, t.OnAccent, Look.Center);
            if (!Focused || !ShowFocusCues) return;
            Rectangle ring = Rectangle.Inflate(r, Px(5), Px(5));
            t.FocusRing(g, ring, ring.Width / 2);
        }

        void DrawNumber(Graphics g, Theme t, PointF c, bool searching, bool upload)
        {
            string text = searching ? Look.Ms(Test.Ping) : Look.Speed(number);
            string unit = searching ? (Test.Phase == Phase.Connecting ? "Connecting" : "ms") : Look.Unit;
            var line = new Rectangle((int)c.X - Px(80), (int)c.Y - Px(34), Px(160), Px(56));
            TextRenderer.DrawText(g, text, Look.Big(33f), line, t.Text, Look.Center);
            var below = new Rectangle(line.X, line.Bottom - Px(2), line.Width, Px(20));
            TextRenderer.DrawText(g, unit, t.Font, below, t.TextSecondary, Look.Center);
            if (searching) return;
            // The gap at the bottom of the dial names what the number is.
            string name = upload ? "Upload" : "Download";
            int w = Look.Width(g, name, t.Semibold) + Px(22);
            var label = new Rectangle((int)c.X - w / 2, (int)(c.Y + Radius * 0.62f), w, Px(22));
            t.Glyph(g, upload ? "\uE898" : "\uE896", new Rectangle(label.X, label.Y, Px(16), label.Height), Look.Of(upload));
            TextRenderer.DrawText(g, name, t.Semibold, Rectangle.FromLTRB(label.X + Px(22), label.Y, label.Right + Px(4), label.Bottom), t.Text, Look.Left);
        }

        // ---- Start button ----

        void SetHot(bool value)
        {
            if (hot == value) return;
            hot = value;
            Cursor = value ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        void RaiseStart() { if (Idle && StartClicked != null) { SetHot(false); StartClicked(this, EventArgs.Empty); } }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetHot(Idle && StartButton.Contains(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHot(false); }
        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && StartButton.Contains(e.Location)) RaiseStart();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) RaiseStart();
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    }

    /// <summary>This PC, the network it uses and the test server, with the data flowing between them.</summary>
    class PathView : Visual
    {
        readonly DateTime start = DateTime.Now;
        double flow;
        DateTime last = DateTime.Now;
        public TestRun Test;
        NetworkInfo network = new NetworkInfo();
        string server = "", location = "";

        public NetworkInfo Network
        {
            set { network = value; UpdateName(); }
        }

        public void SetServer(string name, string place)
        {
            if (server == name && location == place) return;
            server = name;
            location = place;
            UpdateName();
        }

        void UpdateName()
        {
            AccessibleName = "Connection: " + string.Join(", ", new[] { network.Name, network.Detail, network.Detail2, "to " + server, location }
                .Where(s => !string.IsNullOrEmpty(s)));
            Invalidate();
        }

        public void Advance()
        {
            double elapsed = Math.Min(0.1, (DateTime.Now - last).TotalSeconds);
            last = DateTime.Now;
            if (Test == null || !Test.Running) return;
            double speed = Test.Phase >= Phase.Download ? Test.Speed : 0;
            flow += elapsed * (0.25 + Math.Log10(1 + speed) * 0.3);
            Invalidate();
        }

        static string KindGlyph(LinkKind kind)
        {
            switch (kind)
            {
                case LinkKind.WiFi: return "\uE701";
                case LinkKind.Ethernet: return "\uE839";
                case LinkKind.Vpn: return "\uE705";
                case LinkKind.Mobile: return "\uEC3B";
                case LinkKind.None: return "\uEB55";
                default: return "\uE774";
            }
        }

        protected override void Draw(Graphics g, Theme t)
        {
            int pad = Px(18), icon = Px(44), gap = Px(12);
            bool running = Test != null && Test.Running;
            int pcW = icon + gap + Math.Min(Px(150), Measure(g, t, Environment.MachineName, "This PC", ""));
            int serverW = icon + gap + Math.Min(Px(170), Measure(g, t, server, location.Length > 0 ? location : "Test server", ""));
            string signal = network.Name;
            int netW = icon + gap + Math.Min(Px(290), Measure(g, t, signal, network.Detail, network.Detail2) + Px(4));
            int free = Width - pad * 2 - pcW - serverW - netW;
            int line = Math.Max(Px(24), free / 2);
            int x1 = pad, x2 = pad + pcW + line, x3 = Width - pad - serverW;

            bool failed = Test != null && Test.Phase == Phase.Failed;
            Flow(g, t, x1 + pcW + gap, x2 - gap, running);
            Flow(g, t, x2 + netW + gap, x3 - gap, running);
            Node(g, t, x1, pcW, "\uE7F8", "This PC", Environment.MachineName, "", false);
            Node(g, t, x2, netW, KindGlyph(network.Kind), signal, network.Detail, network.Detail2, network.Kind != LinkKind.None);
            Node(g, t, x3, serverW, failed ? "\uE7BA" : "\uE753", server, location.Length > 0 ? location : "Test server", "", running);
        }

        static int Measure(Graphics g, Theme t, string title, string a, string b)
        {
            return Math.Max(Look.Width(g, title, t.BodyStrong),
                   Math.Max(Look.Width(g, a, t.Font),
                            Look.Width(g, b, t.Font))) + Px(2);
        }

        void Node(Graphics g, Theme t, int x, int width, string glyph, string title, string a, string b, bool strong)
        {
            int icon = Px(44), y = (Height - icon) / 2, gap = Px(12);
            var r = new Rectangle(x, y, icon, icon);
            Color back = Theme.Win11 ? Theme.Blend(t.Accent, t.Surface, strong ? 0.2 : 0.1) : strong ? t.Accent : t.Track;
            Theme.FillRound(g, back, r, Theme.Win11 ? icon / 2f : 0);
            g.SmoothingMode = Theme.Win11 ? SmoothingMode.AntiAlias : SmoothingMode.None;
            t.Glyph(g, glyph, r, Theme.Win11 ? t.AccentText : strong ? t.OnAccent : t.Text, Look.Icon(15f));
            int lines = (a.Length > 0 ? 1 : 0) + (b.Length > 0 ? 1 : 0);
            int tx = r.Right + gap, tw = width - icon - gap, ty = (Height - Px(22) - lines * Px(17)) / 2;
            TextRenderer.DrawText(g, title, t.BodyStrong, new Rectangle(tx, ty, tw, Px(22)), t.Text, Look.Left);
            ty += Px(22);
            foreach (string s in new[] { a, b })
            {
                if (s.Length == 0) continue;
                TextRenderer.DrawText(g, s, t.Font, new Rectangle(tx, ty, tw, Px(17)), t.TextSecondary, Look.Left);
                ty += Px(17);
            }
        }

        /// <summary>Dots that travel towards this PC for a download and away from it for an upload, faster with the speed.</summary>
        void Flow(Graphics g, Theme t, int from, int to, bool running)
        {
            if (to - from < Px(10)) return;
            float y = Height / 2f;
            using (var pen = new Pen(t.Track, Px(2)) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLine(pen, from, y, to, y);
            if (!running || !Look.Animations) return;
            bool upload = Test.Phase == Phase.Upload, both = Test.Phase < Phase.Download;
            Color color = Look.Of(upload);
            int count = both ? 1 : Math.Max(3, (to - from) / Px(22));
            for (int i = 0; i < count; i++)
            {
                double p = (flow + (double)i / count) % 1;
                if (both) p = (1 - Math.Cos((DateTime.Now - start).TotalSeconds * 4)) / 2; // latency: there and back
                else if (!upload) p = 1 - p;
                double fade = both ? 1 : Math.Min(1, Math.Min(p, 1 - p) * 5);
                float x = (float)(from + (to - from) * p), size = Px(3);
                if (Theme.Win11)
                    using (var b = new SolidBrush(Color.FromArgb((int)(255 * fade), color))) g.FillEllipse(b, x - size, y - size, size * 2, size * 2);
                else using (var b = new SolidBrush(color)) g.FillRectangle(b, x - size, y - size, size * 2, size * 2);
            }
        }
    }

    /// <summary>One number with its name; the large form also has a coloured icon.</summary>
    class Tile : Visual
    {
        readonly string label, glyph;
        readonly bool large;
        readonly Func<Color> color;
        string value = Look.NoValue, unit = "";
        bool live;

        public Tile(string label, string glyph, Func<Color> color, bool large)
        {
            this.label = label;
            this.glyph = glyph;
            this.color = color;
            this.large = large;
            AccessibleRole = AccessibleRole.StaticText;
        }

        /// <param name="live">Marks the value that is being measured right now.</param>
        public void Set(string value, string unit, bool live)
        {
            if (this.value == value && this.unit == unit && this.live == live) return;
            this.value = value;
            this.unit = unit;
            this.live = live;
            AccessibleName = label + " " + (value == Look.NoValue ? "not measured" : value + " " + unit);
            Invalidate();
        }

        protected override void Draw(Graphics g, Theme t)
        {
            int pad = Px(large ? 16 : 14), top = Px(large ? 11 : 8);
            Color mark = color();
            if (live)
            {
                // The Windows 11 selection pill, or the Windows 10 accent edge.
                if (Theme.Win11) Theme.FillRound(g, mark, new RectangleF(Px(5), Height / 2f - Px(11), Px(3), Px(22)), Px(1.5f));
                else Theme.FillRound(g, mark, new Rectangle(0, 0, Px(4), Height), 0);
            }
            t.Glyph(g, glyph, new Rectangle(pad, top, Px(16), Px(20)), mark);
            TextRenderer.DrawText(g, label, t.Font, Rectangle.FromLTRB(pad + Px(23), top, Width - Px(6), top + Px(20)), t.TextSecondary, Look.Left);
            Font font = Look.Big(large ? 24f : 15f);
            var r = new Rectangle(pad, top + Px(20), Math.Min(Look.Width(g, value, font) + Px(2), Width - pad), Height - top - Px(20) - Px(5));
            TextRenderer.DrawText(g, value, font, r, value == Look.NoValue ? t.TextTertiary : t.Text, Look.Left);
            if (value == Look.NoValue) return;
            int drop = Px(large ? 6 : 3); // brings the unit down to the number's baseline
            TextRenderer.DrawText(g, unit, t.Font, Rectangle.FromLTRB(r.Right + Px(5), r.Top + drop, Width - Px(4), r.Bottom + drop), t.TextSecondary, Look.Left);
        }
    }

    /// <summary>Speed over time in both directions, drawn live, with the values under the mouse pointer.</summary>
    class SpeedChart : Visual
    {
        double top = 10, niceTop = 10;
        int samples;
        int mouseX = -1;
        public TestRun Test;

        public SpeedChart() { AccessibleName = "Speed"; }

        /// <summary>Returns whether another frame is needed.</summary>
        public bool Advance()
        {
            if (Test == null) return false;
            PointF[] all = Test.Samples(false).Concat(Test.Samples(true)).ToArray();
            niceTop = NiceTop(Look.InUnit(all.Select(p => (double)p.Y).DefaultIfEmpty(0).Max()));
            bool moving = Look.Ease(ref top, niceTop, Look.Animations ? 0.25 : 1);
            if (moving || all.Length != samples) Invalidate();
            samples = all.Length;
            return moving;
        }

        static double NiceTop(double max)
        {
            max = Math.Max(max * 1.08, 1);
            double power = Math.Pow(10, Math.Floor(Math.Log10(max)));
            foreach (double step in new[] { 1, 1.5, 2, 3, 4, 5, 6, 8, 10 }) if (step * power >= max) return step * power;
            return max;
        }

        protected override void Draw(Graphics g, Theme t)
        {
            int pad = Px(14);
            TextRenderer.DrawText(g, "Speed", t.Semibold, new Rectangle(pad, Px(8), Px(180), Px(20)), t.Text, Look.Left);
            int x = Legend(g, t, "Upload", Look.Up, Width - pad);
            Legend(g, t, "Download", Look.Down, x - Px(14));

            var plot = Rectangle.FromLTRB(pad + Px(34), Px(38), Width - pad, Height - Px(26));
            if (plot.Width < Px(60) || plot.Height < Px(30)) return;
            g.SmoothingMode = SmoothingMode.None;
            int lines = plot.Height > Px(110) ? 4 : 2;
            using (var pen = new Pen(t.Divider))
                for (int i = 0; i <= lines; i++)
                {
                    // Round values that move to their new places while the scale changes.
                    double value = niceTop * i / lines;
                    int y = plot.Bottom - (int)Math.Round(plot.Height * value / top);
                    if (y < plot.Top - Px(2)) continue;
                    g.DrawLine(pen, plot.Left, y, plot.Right, y);
                    TextRenderer.DrawText(g, value.ToString("0.##"), t.Small, new Rectangle(0, y - Px(9), plot.Left - Px(7), Px(18)), t.TextTertiary,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                }
            double seconds = Test == null ? 10 : Test.Seconds;
            for (int i = 0; i <= 5; i++)
            {
                int at = plot.Left + (int)(plot.Width * i / 5.0);
                int left = i == 5 ? at - Px(40) : i == 0 ? at : at - Px(20);
                TextRenderer.DrawText(g, (seconds * i / 5).ToString("0.#") + " s", t.Small, new Rectangle(left, plot.Bottom + Px(4), Px(40), Px(16)), t.TextTertiary,
                    (i == 5 ? TextFormatFlags.Right : i == 0 ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter) | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
            if (Test == null) return;
            PointF[] down = Test.Samples(false), up = Test.Samples(true);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Region old = g.Clip;
            g.SetClip(Rectangle.FromLTRB(plot.Left, plot.Top - Px(6), plot.Right + Px(6), plot.Bottom));
            Series(g, t, plot, seconds, down, Look.Down, Test.Phase == Phase.Download);
            Series(g, t, plot, seconds, up, Look.Up, Test.Phase == Phase.Upload);
            g.Clip = old;
            Hover(g, t, plot, seconds, down, up);
        }

        static int Legend(Graphics g, Theme t, string text, Color color, int right)
        {
            int w = Look.Width(g, text, t.Font);
            TextRenderer.DrawText(g, text, t.Font, new Rectangle(right - w, Px(8), w + Px(2), Px(20)), t.TextSecondary, Look.Left);
            Theme.FillRound(g, color, new RectangleF(right - w - Px(18), Px(17), Px(12), Px(3)), Theme.Win11 ? Px(1.5f) : 0);
            return right - w - Px(18);
        }

        PointF Map(Rectangle plot, double seconds, PointF p)
        {
            return new PointF(plot.Left + (float)(plot.Width * Math.Min(1, p.X / seconds)),
                              plot.Bottom - (float)(plot.Height * Math.Min(1.05, Look.InUnit(p.Y) / top)));
        }

        void Series(Graphics g, Theme t, Rectangle plot, double seconds, PointF[] data, Color color, bool live)
        {
            if (data.Length < 2) return;
            PointF[] line = data.Select(p => Map(plot, seconds, p)).ToArray();
            using (var area = new GraphicsPath())
            {
                area.AddLines(line);
                area.AddLine(line[line.Length - 1].X, plot.Bottom, line[0].X, plot.Bottom);
                area.CloseFigure();
                var box = new Rectangle(plot.Left, plot.Top - Px(8), plot.Width, plot.Height + Px(10));
                // A fading wash on Windows 11, an even one on Windows 10.
                using (Brush b = Theme.Win11
                    ? (Brush)new LinearGradientBrush(box, Color.FromArgb(t.Dark ? 75 : 55, color), Color.FromArgb(4, color), LinearGradientMode.Vertical)
                    : new SolidBrush(Color.FromArgb(t.Dark ? 45 : 30, color))) g.FillPath(b, area);
            }
            using (var pen = new Pen(color, Px(2)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawLines(pen, line);
            if (live) Dot(g, t, line[line.Length - 1], color);
        }

        static void Dot(Graphics g, Theme t, PointF p, Color color)
        {
            float r = Px(4), ring = r + Px(2);
            using (var b = new SolidBrush(t.Surface)) g.FillEllipse(b, p.X - ring, p.Y - ring, ring * 2, ring * 2);
            using (var b = new SolidBrush(color)) g.FillEllipse(b, p.X - r, p.Y - r, r * 2, r * 2);
        }

        void Hover(Graphics g, Theme t, Rectangle plot, double seconds, PointF[] down, PointF[] up)
        {
            if (mouseX < plot.Left || mouseX > plot.Right || down.Length < 2) return;
            double time = (mouseX - plot.Left) * seconds / plot.Width;
            using (var pen = new Pen(t.TextTertiary)) g.DrawLine(pen, mouseX, plot.Top, mouseX, plot.Bottom);
            var rows = new List<KeyValuePair<Color, string>>();
            foreach (bool upload in new[] { false, true })
            {
                PointF[] data = upload ? up : down;
                if (data.Length == 0 || time > data[data.Length - 1].X + 0.3) continue;
                PointF near = data.OrderBy(p => Math.Abs(p.X - time)).First();
                Dot(g, t, Map(plot, seconds, near), Look.Of(upload));
                rows.Add(new KeyValuePair<Color, string>(Look.Of(upload), (upload ? "Upload " : "Download ") + Look.Speed(near.Y) + " " + Look.Unit));
            }
            if (rows.Count == 0) return;
            int w = rows.Max(r => Look.Width(g, r.Value, t.Font)) + Px(38), h = Px(30) + rows.Count * Px(19);
            int x = mouseX + Px(12) + w > Width - Px(6) ? mouseX - Px(12) - w : mouseX + Px(12);
            var box = new Rectangle(x, plot.Top, w, h);
            Theme.FillRound(g, t.MenuBack, box, t.SmallRadius);
            Theme.StrokeRound(g, t.MenuStroke, box, t.SmallRadius);
            TextRenderer.DrawText(g, time.ToString("0.0") + " s", t.Small, new Rectangle(x + Px(10), box.Y + Px(5), w, Px(17)), t.TextSecondary, Look.Left);
            for (int i = 0; i < rows.Count; i++)
            {
                int y = box.Y + Px(23) + i * Px(19);
                Theme.FillRound(g, rows[i].Key, new RectangleF(x + Px(10), y + Px(8), Px(10), Px(3)), 0);
                TextRenderer.DrawText(g, rows[i].Value, t.Font, new Rectangle(x + Px(26), y, w - Px(28), Px(19)), t.Text, Look.Left);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); mouseX = e.X; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); mouseX = -1; Invalidate(); }
    }

    /// <summary>Earlier results as a table with small bars for comparing.</summary>
    class HistoryView : Visual
    {
        readonly History history;
        int first, hot = -1;

        public HistoryView(History history)
        {
            this.history = history;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.Table;
            Reload();
        }

        static int RowHeight { get { return Theme.Current.RowHeight; } }
        static int HeadHeight { get { return Px(34); } }
        int RowsShown { get { return Math.Max(0, (Height - HeadHeight - Px(6)) / RowHeight); } }

        public void Reload()
        {
            first = 0;
            HistoryEntry e = history.Entries.FirstOrDefault();
            AccessibleName = "Results: " + (e == null ? "none" : history.Entries.Count + ", latest download " + Look.Speed(e.Download) +
                             " and upload " + Look.Speed(e.Upload) + " " + Look.Unit);
            Invalidate();
        }

        public HistoryEntry EntryAt(Point p)
        {
            int i = RowAt(p);
            return i < 0 ? null : history.Entries[i];
        }

        int RowAt(Point p)
        {
            if (p.Y < HeadHeight) return -1;
            int row = (p.Y - HeadHeight) / RowHeight;
            return row < RowsShown && first + row < history.Entries.Count ? first + row : -1;
        }

        protected override void Draw(Graphics g, Theme t)
        {
            int pad = Px(14), w = Width - pad * 2;
            int when = pad, service = pad + (int)(w * 0.17), network = pad + (int)(w * 0.29), down = pad + (int)(w * 0.47), up = pad + (int)(w * 0.69), ping = pad + (int)(w * 0.91);
            var head = new[] { "Results", "Service", "Network", "Download (" + Look.Unit + ")", "Upload (" + Look.Unit + ")", "Ping" };
            var at = new[] { when, service, network, down, up, ping, Width - pad };
            for (int i = 0; i < head.Length; i++)
                TextRenderer.DrawText(g, head[i], i == 0 ? t.Semibold : t.Font, Rectangle.FromLTRB(at[i], Px(4), at[i + 1] - Px(6), HeadHeight - Px(2)),
                                      i == 0 ? t.Text : t.TextSecondary, Look.Left);
            using (var pen = new Pen(t.Divider)) g.DrawLine(pen, 1, HeadHeight - 1, Width - 2, HeadHeight - 1);
            if (history.Entries.Count == 0)
            {
                TextRenderer.DrawText(g, "No results", t.Font, Rectangle.FromLTRB(pad, HeadHeight, Width - pad, Height), t.TextTertiary, Look.Center);
                return;
            }
            double max = Math.Max(0.1, history.Entries.Max(e => Math.Max(e.Download, e.Upload)));
            for (int i = 0; i < RowsShown && first + i < history.Entries.Count; i++)
            {
                HistoryEntry e = history.Entries[first + i];
                int y = HeadHeight + i * RowHeight;
                if (first + i == hot)
                    Theme.FillRound(g, t.Hover, new Rectangle(Px(4), y + 1, Width - Px(8), RowHeight - 2), t.SmallRadius);
                Cell(g, t, When(e.Time), when, service, y, t.Text);
                Cell(g, t, e.Provider, service, network, y, t.TextSecondary);
                Cell(g, t, e.Network, network, down, y, t.TextSecondary);
                Bar(g, t, e.Download, max, Look.Down, down, up, y);
                Bar(g, t, e.Upload, max, Look.Up, up, ping, y);
                Cell(g, t, double.IsNaN(e.Ping) ? Look.NoValue : Look.Ms(e.Ping) + " ms", ping, Width - pad + Px(6), y, t.Text);
            }
            if (history.Entries.Count <= RowsShown) return;
            // A thin scroll indicator like the one of Windows 11 lists.
            float track = Height - HeadHeight - Px(12), size = Math.Max(Px(16), track * RowsShown / history.Entries.Count);
            float pos = (track - size) * first / (history.Entries.Count - RowsShown);
            Theme.FillRound(g, t.TextTertiary, new RectangleF(Width - Px(6), HeadHeight + Px(4) + pos, Px(Theme.Win11 ? 2 : 3), size), Theme.Win11 ? Px(1) : 0);
        }

        static string When(DateTime time)
        {
            string day = time.Date == DateTime.Today ? "Today" : time.Date == DateTime.Today.AddDays(-1) ? "Yesterday" : time.ToString("d MMM");
            return day + " " + time.ToShortTimeString();
        }

        static void Cell(Graphics g, Theme t, string text, int left, int right, int y, Color color)
        {
            TextRenderer.DrawText(g, text, t.Font, Rectangle.FromLTRB(left, y, right - Px(6), y + RowHeight), color, Look.Left);
        }

        static void Bar(Graphics g, Theme t, double mbps, double max, Color color, int left, int right, int y)
        {
            Cell(g, t, Look.Speed(mbps), left, left + Px(54), y, t.Text);
            int x = left + Px(54), room = right - x - Px(20);
            if (room < Px(10)) return;
            float w = Math.Max(Px(3), (float)(room * mbps / max));
            Theme.FillRound(g, color, new RectangleF(x, y + RowHeight / 2f - Px(3), w, Px(6)), Theme.Win11 ? Px(3) : 0);
        }

        void ScrollTo(int row)
        {
            row = Math.Max(0, Math.Min(row, history.Entries.Count - RowsShown));
            if (row == first) return;
            first = row;
            Invalidate();
        }

        void SetHot(int row) { if (row != hot) { hot = row; Invalidate(); } }

        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); SetHot(RowAt(e.Location)); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); SetHot(-1); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Form.ActiveForm == FindForm()) Focus(); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollTo(first - Math.Sign(e.Delta)); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); ScrollTo(first); }
        protected override bool IsInputKey(Keys keyData) { return keyData == Keys.Up || keyData == Keys.Down || base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up) ScrollTo(first - 1);
            else if (e.KeyCode == Keys.Down) ScrollTo(first + 1);
        }
    }

    /// <summary>The line at the bottom: what is happening, or what the result means.</summary>
    class InsightBar : Control
    {
        string glyph = "", text = "", right = "";
        bool error;

        public InsightBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StatusBar;
        }

        public void Set(string glyph, string text, string right, bool error)
        {
            if (this.glyph == glyph && this.text == text && this.right == right && this.error == error) return;
            this.glyph = glyph;
            this.text = text;
            this.right = right;
            this.error = error;
            AccessibleName = text + (right.Length > 0 ? ", " + right : "");
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme t = Theme.Current;
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            int pad = Theme.Px(16);
            int w = right.Length > 0 ? Look.Width(g, right, t.Font) + Theme.Px(2) : 0;
            TextRenderer.DrawText(g, right, t.Font, new Rectangle(Width - pad - w, 0, w, Height), t.TextSecondary, Look.Left);
            t.Glyph(g, glyph, new Rectangle(pad, 0, Theme.Px(16), Height), error ? t.Danger : t.AccentText);
            TextRenderer.DrawText(g, text, t.Font, Rectangle.FromLTRB(pad + Theme.Px(24), 0, Width - pad - w - Theme.Px(12), Height),
                                  error ? t.Danger : t.Text, Look.Left);
        }
    }
}
