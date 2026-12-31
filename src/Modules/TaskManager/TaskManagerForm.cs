using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SimpleTools.TaskManager
{
    class TaskManagerForm : Form
    {
        readonly TaskManagerModule module;
        readonly AppListBox list;
        readonly Button endTask;
        readonly Label empty;
        readonly ToolTip tip = new ToolTip();
        readonly Timer timer = new Timer();
        readonly int iconSize;
        readonly float scale;
        string snapshot;
        int tipIndex = -1;

        int Px(int value) { return (int)Math.Round(value * scale); }

        public TaskManagerForm(TaskManagerModule module)
        {
            this.module = module;
            using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
            iconSize = Px(16);

            Text = "Task Manager";
            Icon = TrayApp.LoadIcon(new Size(32, 32));
            Font = new Font("Segoe UI", 9f);
            BackColor = Color.White;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Px(380), Px(330));
            MinimumSize = new Size(Px(280), Px(220));

            list = new AppListBox(scale) { Dock = DockStyle.Fill, AccessibleName = "Open apps" };
            empty = new Label
            {
                Text = "There are no running apps",
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Color.DimGray,
                Visible = false
            };

            var footer = new Panel { Dock = DockStyle.Bottom, Height = Px(46), BackColor = SystemColors.Control };
            footer.Paint += delegate(object s, PaintEventArgs e)
            {
                using (var pen = new Pen(Color.FromArgb(223, 223, 223))) e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
            };
            endTask = new Button
            {
                Text = "&End task",
                Size = new Size(Px(84), Px(25)),
                Enabled = false,
                FlatStyle = FlatStyle.System
            };
            footer.Controls.Add(endTask);
            footer.Resize += delegate
            {
                footer.Invalidate();
                endTask.Location = new Point(footer.Width - endTask.Width - Px(12), (footer.Height - endTask.Height) / 2);
            };

            var top = new Panel { Dock = DockStyle.Top, Height = Px(8), BackColor = Color.White };
            Controls.Add(list);
            Controls.Add(empty);
            Controls.Add(top);
            Controls.Add(footer);

            endTask.Click += delegate { EndSelected(); };
            list.SelectedIndexChanged += delegate { endTask.Enabled = list.SelectedItem != null; };
            list.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Delete) EndSelected();
                else if (e.KeyCode == Keys.Enter) SwitchToSelected();
            };
            list.MouseDown += delegate(object s, MouseEventArgs e)
            {
                // Right-click selects the row; clicking blank space clears the selection.
                int hit = list.HitTest(e.Location);
                if (e.Button == MouseButtons.Right || hit < 0) list.SelectedIndex = hit;
            };
            list.MouseDoubleClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && list.HitTest(e.Location) >= 0) SwitchToSelected();
            };
            list.MouseMove += delegate(object s, MouseEventArgs e) { UpdateTip(list.HitTest(e.Location)); };
            list.MouseLeave += delegate { UpdateTip(-1); };
            list.ContextMenuStrip = BuildMenu();

            timer.Tick += delegate { RefreshList(); };
            Activated += delegate { RefreshList(); };
            ApplySettings(null, EventArgs.Empty);
            module.AlwaysOnTop.Changed += ApplySettings;
            module.RefreshSeconds.Changed += ApplySettings;
            RefreshList();
            timer.Start();
        }

        void ApplySettings(object sender, EventArgs e)
        {
            TopMost = module.AlwaysOnTop.Value;
            timer.Interval = module.RefreshSeconds.Value * 1000;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                module.AlwaysOnTop.Changed -= ApplySettings;
                module.RefreshSeconds.Changed -= ApplySettings;
                timer.Dispose();
                tip.Dispose();
            }
            base.Dispose(disposing);
        }

        AppEntry Selected { get { return (AppEntry)list.SelectedItem; } }

        ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip();
            var switchTo = menu.Items.Add("Switch to", null, delegate { SwitchToSelected(); });
            var close = menu.Items.Add("Close normally", null, delegate { CloseSelected(); });
            var end = menu.Items.Add("End task", null, delegate { EndSelected(); });
            menu.Items.Add(new ToolStripSeparator());
            var location = menu.Items.Add("Open file location", null, delegate
            {
                if (Selected != null && Selected.Path != null)
                    Process.Start("explorer.exe", "/select,\"" + Selected.Path + "\"");
            });
            var onTop = new ToolStripMenuItem("Always on top");
            onTop.Click += delegate { module.AlwaysOnTop.Value = !module.AlwaysOnTop.Value; };
            menu.Items.Add(onTop);
            menu.Opening += delegate
            {
                bool any = Selected != null;
                onTop.Checked = module.AlwaysOnTop.Value;
                switchTo.Enabled = close.Enabled = end.Enabled = any;
                location.Enabled = any && Selected.Path != null;
            };
            return menu;
        }

        void RefreshList()
        {
            List<AppEntry> apps = WindowList.GetApps(iconSize);
            // Only touch the control when something changed, so it never flickers.
            string now = string.Join("\n", apps.Select(a =>
                a.Key + "|" + a + "|" + string.Join("|", a.Windows) + "|" + string.Join("|", a.Titles)));
            if (now == snapshot) return;
            snapshot = now;

            string selected = Selected == null ? null : Selected.Key;
            int topIndex = list.TopIndex;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(apps.ToArray());
            list.SelectedIndex = apps.FindIndex(a => a.Key == selected);
            if (apps.Count > 0) list.TopIndex = Math.Min(Math.Max(topIndex, 0), apps.Count - 1);
            list.EndUpdate();

            endTask.Enabled = Selected != null;
            list.Visible = apps.Count > 0;
            empty.Visible = apps.Count == 0;
            tipIndex = -1;
        }

        void UpdateTip(int index)
        {
            if (index == tipIndex) return;
            tipIndex = index;
            tip.SetToolTip(list, index < 0 ? null : string.Join("\n", ((AppEntry)list.Items[index]).Titles));
        }

        void SwitchToSelected()
        {
            if (Selected == null) return;
            IntPtr hwnd = Selected.Windows[0];
            if (Native.IsIconic(hwnd)) Native.ShowWindowAsync(hwnd, Native.SW_RESTORE);
            Native.SetForegroundWindow(hwnd);
        }

        /// <summary>Same as clicking each window's X: the app may still ask to save.</summary>
        void CloseSelected()
        {
            AppEntry app = Selected;
            if (app == null) return;
            bool denied = false;
            foreach (IntPtr hwnd in app.Windows)
            {
                if (!Native.PostMessage(hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
                    denied |= Marshal.GetLastWin32Error() == Native.ERROR_ACCESS_DENIED;
            }
            if (denied) OfferElevation(app);
        }

        void EndSelected()
        {
            AppEntry app = Selected;
            if (app == null) return;
            if (app.CloseOnly) { CloseSelected(); return; }
            if (module.ConfirmEnd.Value && MessageBox.Show(this, "End " + app.Name + "? Unsaved work will be lost.", "End task",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
            try
            {
                using (Process p = Process.GetProcessById(app.Pid))
                {
                    p.Kill();
                    p.WaitForExit(500);
                }
            }
            catch (ArgumentException) { }          // already gone
            catch (InvalidOperationException) { }  // exited in the meantime
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode == Native.ERROR_ACCESS_DENIED) OfferElevation(app);
                else MessageBox.Show(this, ex.Message, "Unable to end task", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            RefreshList();
        }

        void OfferElevation(AppEntry app)
        {
            if (new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent())
                    .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))
            {
                MessageBox.Show(this, "Windows denied access to " + app.Name + ".", "Unable to end task",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (MessageBox.Show(this, app.Name + " is running with higher privileges.\n\n" +
                    "Restart Simple Tools as administrator?", "Unable to end task",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            module.Host.RestartAsAdministrator(module.Open);
        }
    }
}
