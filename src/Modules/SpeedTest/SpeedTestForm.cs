using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using SimpleTools.Ui;

namespace SimpleTools.SpeedTest
{
    class SpeedTestForm : Form
    {
        readonly SpeedTestModule module;
        readonly History history;
        readonly FlowLayoutPanel bar;
        readonly Panel body;
        readonly FluentButton run, cloudflare, mlab, mbps, mbytes, quick, copy;
        readonly PathView path = new PathView();
        readonly Gauge gauge = new Gauge();
        readonly Tile download, upload, ping, jitter, loaded;
        readonly SpeedChart chart = new SpeedChart();
        readonly HistoryView results;
        readonly InsightBar insight = new InsightBar { Dock = DockStyle.Bottom, Height = Theme.Px(38) };
        readonly ToolTip tips = new ToolTip();
        readonly Timer frames = new Timer { Interval = FrameTime }, networkTimer = new Timer { Interval = 2500 };
        const int FrameTime = 30; // smooth enough, without taking processor time from the test itself
        DateTime lastValues;
        NetworkInfo network = new NetworkInfo();
        bool readingNetwork;
        TestRun test;
        Phase shownPhase = Phase.Cancelled;

        static int Px(float v) { return Theme.Px(v); }

        public SpeedTestForm(SpeedTestModule module)
        {
            this.module = module;
            history = new History(Path.Combine(module.Host.GetDataFolder(), "history.tsv"), module.Host.Log);
            Text = "Speed Test";
            Icon = TrayApp.LoadIcon(new Size(32, 32));
            StartPosition = FormStartPosition.CenterScreen;
            Rectangle screen = Screen.FromPoint(MousePosition).WorkingArea;
            ClientSize = new Size(Math.Min(Px(1020), screen.Width - Px(40)), Math.Min(Px(730), screen.Height - Px(60)));
            MinimumSize = new Size(Math.Min(Px(880), screen.Width), Math.Min(Px(650), screen.Height));

            bar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = Px(48),
                Padding = new Padding(Px(12), Px(8), Px(8), 0),
                WrapContents = false
            };
            run = Command("Start", "\uE768", "F5 to start, Esc to stop");
            run.Primary = true;
            bar.Controls.Add(new BarSeparator());
            cloudflare = Command("Cloudflare", null, "Multiple connections");
            mlab = Command("M-Lab", null, "Used by Google, single connection");
            bar.Controls.Add(new BarSeparator());
            mbps = Command("Mbps", null, null);
            mbytes = Command("MB/s", null, null);
            bar.Controls.Add(new BarSeparator());
            quick = Command("Quick", "\uE945", "Shorter test, less data");
            copy = Command("Copy result", "\uE8C8", "Ctrl+C");

            download = new Tile("Download", "\uE896", delegate { return Look.Down; }, true);
            upload = new Tile("Upload", "\uE898", delegate { return Look.Up; }, true);
            Func<Color> neutral = delegate { return Theme.Current.TextSecondary; };
            ping = new Tile("Ping", "\uE916", neutral, false);
            jitter = new Tile("Jitter", "\uE9D9", neutral, false);
            loaded = new Tile("Ping under load", "\uE9F5", neutral, false);
            tips.SetToolTip(ping, "Round trip to the server");
            tips.SetToolTip(jitter, "Variation in ping");
            tips.SetToolTip(loaded, "Ping during the transfer");

            results = new HistoryView(history);
            body = new Panel { Dock = DockStyle.Fill };
            body.Controls.AddRange(new Control[] { path, gauge, download, upload, ping, jitter, loaded, chart, results });
            body.Resize += delegate { LayoutBody(); };
            Controls.Add(body);
            Controls.Add(insight);
            Controls.Add(bar);

            run.Click += delegate { if (Running) test.Cancel(); else StartTest(); };
            gauge.StartClicked += delegate { StartTest(); };
            cloudflare.Click += delegate { module.Provider.Value = "cloudflare"; };
            mlab.Click += delegate { module.Provider.Value = "mlab"; };
            mbps.Click += delegate { module.Unit.Value = "mbps"; };
            mbytes.Click += delegate { module.Unit.Value = "mbytes"; };
            quick.Click += delegate { module.Length.Value = module.Length.Value == "quick" ? "full" : "quick"; };
            copy.Click += delegate { CopyResult(history.Entries.Count > 0 ? history.Entries[0] : null); };
            results.MouseUp += ShowHistoryMenu;
            frames.Tick += delegate { Frame(); };
            networkTimer.Tick += delegate { ReadNetwork(); };

            module.Provider.Changed += OnSettingChanged;
            module.Unit.Changed += OnSettingChanged;
            module.Length.Changed += OnSettingChanged;
            Theme.Changed += OnThemeChanged;
            ApplySettings();
            ApplyTheme();
            UpdateValues();
            ReadNetwork();
            networkTimer.Start();
            frames.Start();
            ActiveControl = gauge;
        }

        bool Running { get { return test != null && test.Running; } }

        FluentButton Command(string text, string glyph, string tip)
        {
            var b = new FluentButton(text, glyph);
            tips.SetToolTip(b, tip);
            bar.Controls.Add(b);
            return b;
        }

        // ---- Theme and layout ----

        void OnThemeChanged(object sender, EventArgs e) { ApplyTheme(); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.Current.ApplyChrome(Handle);
        }

        void ApplyTheme()
        {
            Theme t = Theme.Current;
            if (IsHandleCreated) t.ApplyChrome(Handle);
            Font = t.Font;
            BackColor = bar.BackColor = body.BackColor = insight.BackColor = t.Window;
            foreach (Control c in bar.Controls) { var b = c as FluentButton; if (b != null) b.Fit(); }
            LayoutBody();
            Invalidate(true);
        }

        void LayoutBody()
        {
            int pad = Px(12), gap = Px(Theme.Win11 ? 8 : 6);
            int w = body.ClientSize.Width - pad * 2, h = body.ClientSize.Height;
            if (w < Px(200) || h < Px(200)) return;
            int y = Px(4);
            path.SetBounds(pad, y, w, Px(86));
            y = path.Bottom + gap;
            // The history takes what is left after the dial, and at least two rows.
            int row = Theme.Current.RowHeight, head = Px(40);
            int rows = Math.Max(2, Math.Min(8, (h - y - Px(370) - gap - head) / row));
            int historyHeight = head + rows * row;
            results.SetBounds(pad, h - historyHeight, w, historyHeight);
            int middle = results.Top - gap - y;
            int dial = Math.Min(middle + Px(10), w * 2 / 5);
            gauge.SetBounds(pad, y, dial, middle);
            int x = gauge.Right + gap, right = pad + w - x;
            int half = (right - gap) / 2, third = (right - gap * 2) / 3, tall = Px(84), low = Px(62);
            download.SetBounds(x, y, half, tall);
            upload.SetBounds(x + half + gap, y, right - half - gap, tall);
            y += tall + gap;
            ping.SetBounds(x, y, third, low);
            jitter.SetBounds(x + third + gap, y, third, low);
            loaded.SetBounds(x + (third + gap) * 2, y, right - (third + gap) * 2, low);
            y += low + gap;
            chart.SetBounds(x, y, right, results.Top - gap - y);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Theme.Changed -= OnThemeChanged;
                module.Provider.Changed -= OnSettingChanged;
                module.Unit.Changed -= OnSettingChanged;
                module.Length.Changed -= OnSettingChanged;
                if (test != null) test.Cancel();
                frames.Dispose();
                networkTimer.Dispose();
                tips.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.F5) { if (!Running) StartTest(); return true; }
            if (keyData == Keys.Escape && Running) { test.Cancel(); return true; }
            if (keyData == (Keys.Control | Keys.C) && copy.Enabled) { copy.PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // ---- Settings ----

        void OnSettingChanged(object sender, EventArgs e) { ApplySettings(); }

        void ApplySettings()
        {
            Look.Bytes = module.Unit.Value == "mbytes";
            mbps.Checked = !Look.Bytes;
            mbytes.Checked = Look.Bytes;
            cloudflare.Checked = module.Provider.Value == "cloudflare";
            mlab.Checked = module.Provider.Value == "mlab";
            quick.Checked = module.Length.Value == "quick";
            if (!Running) path.SetServer(module.CreateProvider().Name, "");
            results.Reload();
            UpdateValues();
            gauge.Invalidate();
            chart.Invalidate();
        }

        // ---- Network ----

        void ReadNetwork()
        {
            if (readingNetwork || WindowState == FormWindowState.Minimized) return;
            readingNetwork = true;
            Task.Factory.StartNew(delegate
            {
                NetworkInfo info = NetworkInfo.Read();
                try
                {
                    BeginInvoke((Action)delegate
                    {
                        readingNetwork = false;
                        network = info;
                        path.Network = info;
                    });
                }
                catch (InvalidOperationException) { readingNetwork = false; } // no window yet, or closed meanwhile
            });
        }

        protected override void OnShown(EventArgs e) { base.OnShown(e); ReadNetwork(); }

        // ---- Testing ----

        public void StartTest()
        {
            if (Running) return;
            if (module.Provider.Value == "mlab" && !module.MLabConsent.Value)
            {
                if (MessageBox.Show(this, "M-Lab permanently publishes your results and IP address. Continue?", "Speed Test", MessageBoxButtons.YesNo, MessageBoxIcon.Information,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                module.MLabConsent.Value = true;
            }
            test = new TestRun(module.CreateProvider(), module.Length.Value == "quick" ? 5 : 10, module.Host.Log);
            path.Test = chart.Test = test;
            gauge.Reset(test);
            shownPhase = Phase.Cancelled;
            test.Start();
            Frame();
        }

        void Frame()
        {
            if (!Visible || WindowState == FormWindowState.Minimized)
            {
                if (test != null && test.Phase != shownPhase) PhaseChanged();
                frames.Interval = 250;
                return;
            }
            if (test != null && test.Phase != shownPhase) PhaseChanged();
            bool moving = gauge.Advance(ActiveForm == this);
            moving |= chart.Advance();
            path.Advance();
            if (Running && (DateTime.Now - lastValues).TotalMilliseconds > 120)
            {
                lastValues = DateTime.Now;
                UpdateValues();
            }
            int interval = Running || moving ? FrameTime : 100;
            if (frames.Interval != interval) frames.Interval = interval;
        }

        void PhaseChanged()
        {
            shownPhase = test.Phase;
            path.SetServer(test.Provider.Name, test.Provider.Location);
            run.Text = test.Running ? "Stop" : shownPhase == Phase.Done ? "Run again" : "Start";
            run.Glyph = test.Running ? "\uE71A" : "\uE768";
            run.AccessibleName = run.Text;
            foreach (FluentButton b in new[] { cloudflare, mlab, quick }) b.Enabled = !test.Running;
            if (shownPhase == Phase.Done)
            {
                history.Add(new HistoryEntry
                {
                    Time = test.Started, Provider = test.Provider.Name, Network = (test.Network ?? network).Name,
                    Download = test.Download, Upload = test.Upload, Ping = test.Ping, Jitter = test.Jitter, LoadedPing = test.LoadedPing
                });
                results.Reload();
                gauge.Celebrate();
            }
            else if (!test.Running)
            {
                gauge.Reset(test);
                if (ActiveControl == null || !ActiveControl.Enabled) ActiveControl = gauge;
            }
            path.Invalidate();
            chart.Invalidate();
            UpdateValues();
        }

        void UpdateValues()
        {
            copy.Enabled = !Running && history.Entries.Count > 0;
            Phase phase = test == null ? Phase.Cancelled : test.Phase;
            double nan = double.NaN;
            download.Set(Look.Speed(test == null ? nan : phase == Phase.Download ? test.Speed : test.Download), Look.Unit, phase == Phase.Download);
            upload.Set(Look.Speed(test == null ? nan : phase == Phase.Upload ? test.Speed : test.Upload), Look.Unit, phase == Phase.Upload);
            ping.Set(Look.Ms(test == null ? nan : test.Ping), "ms", phase == Phase.Latency);
            jitter.Set(Look.Ms(test == null ? nan : test.Jitter), "ms", phase == Phase.Latency);
            loaded.Set(Look.Ms(test == null ? nan : test.LoadedPing), "ms", false);

            string used = test == null ? "" : (test.Bytes / 1e6).ToString("0") + " MB";
            switch (phase)
            {
                case Phase.Connecting: insight.Set("\uE774", "Connecting to " + test.Provider.Name, "", false); break;
                case Phase.Latency: insight.Set("\uE916", "Testing ping", "", false); break;
                case Phase.Download: insight.Set("\uE896", "Testing download", used, false); break;
                case Phase.Upload: insight.Set("\uE898", "Testing upload", used, false); break;
                case Phase.Failed: insight.Set("\uE7BA", test.Error, used, true); break;
                case Phase.Done: insight.Set("\uE73E", Note(test), used, false); break;
                default:
                    insight.Set("\uE946", test != null ? "Stopped" : "Ready", "", false);
                    break;
            }
        }

        /// <summary>What may hold the result back, if anything.</summary>
        static string Note(TestRun test)
        {
            NetworkInfo net = test.Network;
            WiFiInfo wifi = net == null ? null : net.WiFi;
            if (wifi != null && wifi.Quality > 0 && wifi.Quality < 45)
                return "Weak Wi-Fi signal";
            if (wifi != null && wifi.Is24)
                return "Using 2.4 GHz Wi-Fi";
            if (net != null && net.Kind == LinkKind.Vpn)
                return "Using VPN";
            if (wifi != null && net.LinkMbps > 0 && test.Download > net.LinkMbps * 0.5)
                return "Likely limited by Wi-Fi";
            if (!double.IsNaN(test.LoadedPing) && !double.IsNaN(test.Ping) && test.LoadedPing > test.Ping + 100)
                return "High ping under load";
            return "Done";
        }

        // ---- Results ----

        void ShowHistoryMenu(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || history.Entries.Count == 0) return;
            HistoryEntry entry = results.EntryAt(e.Location);
            ContextMenuStrip menu = Theme.Current.CreateMenu();
            if (entry != null) menu.Items.Add("Copy result", null, delegate { CopyResult(entry); });
            menu.Items.Add("Clear all", null, delegate
            {
                if (MessageBox.Show(this, "Delete all " + history.Entries.Count + " results?", "Speed Test", MessageBoxButtons.OKCancel,
                                    MessageBoxIcon.Question) != DialogResult.OK) return;
                history.Clear();
                results.Reload();
                UpdateValues();
            });
            menu.Closed += delegate { BeginInvoke((Action)menu.Dispose); };
            menu.Show(results, e.Location);
        }

        void CopyResult(HistoryEntry e)
        {
            if (e == null) return;
            string text = "Speed test " + e.Time.ToString("g") + " (" + e.Provider + ", " + e.Network + ")" + Environment.NewLine +
                "Download " + Look.Speed(e.Download) + " " + Look.Unit + ", upload " + Look.Speed(e.Upload) + " " + Look.Unit +
                ", ping " + Look.Ms(e.Ping) + " ms, jitter " + Look.Ms(e.Jitter) + " ms, ping under load " + Look.Ms(e.LoadedPing) + " ms";
            try { Clipboard.SetText(text); }
            catch (ExternalException) { module.Host.Notify("Speed Test", "Could not copy"); }
        }
    }
}
