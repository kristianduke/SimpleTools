using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using SimpleTools.Ui;
using Timer = System.Windows.Forms.Timer;

namespace SimpleTools
{
    /// <summary>The running platform: tray icon, modules, settings window and update schedule.</summary>
    class TrayApp : ApplicationContext
    {
        const int FirstUpdateCheck = 15 * 1000, UpdateInterval = 24 * 60 * 60 * 1000;

        readonly NotifyIcon tray;
        readonly Timer updateTimer = new Timer { Interval = FirstUpdateCheck };
        readonly RegisteredWaitHandle showWait, exitWait;
        SettingsForm settingsForm;

        public readonly SettingsStore Store;
        public readonly ModuleManager Modules;
        public readonly GeneralSettings General;
        public readonly Updater Updater;

        public TrayApp(EventWaitHandle showSettings, EventWaitHandle exitRequest, bool openSettings, string runAction)
        {
            Store = new SettingsStore(Path.Combine(Profile.Folder, "settings.json"));
            Modules = new ModuleManager(this, Store); // before General, which offers their actions as choices
            General = new GeneralSettings(Modules.Modules);
            Store.Bind(General.All, "general");
            Theme.SetStyle(General.Style.Value);
            object api;
            Store.Section("general").TryGetValue("updateApi", out api);
            Updater = new Updater(api as string);
            Updater.CleanUp();
            Updater.UpdateInstalledVersion();

            tray = new NotifyIcon
            {
                Icon = LoadIcon(SystemInformation.SmallIconSize),
                Text = "Simple Tools",
                ContextMenuStrip = new ContextMenuStrip { Renderer = new MenuRenderer(), ShowImageMargin = false },
                Visible = true
            };
            tray.ContextMenuStrip.Items.Add("Settings"); // an empty menu would never raise Opening
            tray.ContextMenuStrip.Opening += delegate
            {
                BuildMenu();
                Theme.RoundPopup(tray.ContextMenuStrip.Handle); // each time, because the style can change
            };
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) TrayClicked(); };

            Startup.Apply(General.RunAtStartup.Value);
            General.RunAtStartup.Changed += delegate { Startup.Apply(General.RunAtStartup.Value); };

            Modules.StartEnabled();
            List<string> taken = Modules.Modules.SelectMany(m => m.Actions).Where(a => a.HotkeyError != null)
                                        .Select(a => a.Hotkey + " (" + a.Name + ")").ToList();
            if (taken.Count > 0) Notify("Shortcut not available", string.Join("\n", taken));
            else if (Modules.Errors.Count > 0) Notify("Module problem", Modules.Errors[0]);

            updateTimer.Tick += delegate
            {
                updateTimer.Interval = UpdateInterval;
                if (General.AutoUpdate.Value) AutoUpdate();
            };
            updateTimer.Start();

            SynchronizationContext ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            // Afterwards, because it rebuilds the settings page that is still handling the choice.
            General.Style.Changed += delegate { ui.Post(delegate { Theme.SetStyle(General.Style.Value); }, null); };
            showWait = ThreadPool.RegisterWaitForSingleObject(showSettings,
                delegate { ui.Post(delegate { ShowSettings(); }, null); }, null, Timeout.Infinite, false);
            exitWait = ThreadPool.RegisterWaitForSingleObject(exitRequest,
                delegate { ui.Post(delegate { ExitThread(); }, null); }, null, Timeout.Infinite, false);

            ModuleAction action = runAction == null ? null : Modules.Find(runAction);
            if (action != null) Modules.Run(action);
            else if (openSettings) ShowSettings();
        }

        public static Icon LoadIcon(Size size)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"))
                return new Icon(stream, size);
        }

        void BuildMenu()
        {
            ToolStripItemCollection items = tray.ContextMenuStrip.Items;
            while (items.Count > 0) items[0].Dispose();
            foreach (ModuleAction action in Modules.Modules.Where(Modules.IsRunning).SelectMany(m => m.Actions))
            {
                ModuleAction current = action;
                items.Add(new ToolStripMenuItem(action.Name, null, delegate { Modules.Run(current); })
                {
                    ShortcutKeyDisplayString = action.HotkeyError == null ? action.Hotkey.ToString() : ""
                });
            }
            if (items.Count > 0) items.Add(new ToolStripSeparator());
            if (Updater.Installed != null)
                items.Add("Restart to update", null, delegate { Restart(false, null); });
            items.Add("Settings", null, delegate { ShowSettings(); });
            items.Add("Exit", null, delegate { ExitThread(); });
            Theme.StyleMenu(tray.ContextMenuStrip); // follows light/dark mode, like the windows
        }

        void TrayClicked()
        {
            ModuleAction action = Modules.Find(General.TrayClick.Value);
            if (action != null) Modules.Run(action);
            else ShowSettings();
        }

        public void ShowSettings()
        {
            if (settingsForm == null || settingsForm.IsDisposed) settingsForm = new SettingsForm(this);
            settingsForm.Show();
            if (settingsForm.WindowState == FormWindowState.Minimized) settingsForm.WindowState = FormWindowState.Normal;
            settingsForm.Activate();
        }

        public void Notify(string title, string text)
        {
            Log.Write(title + ": " + text.Replace("\n", " "));
            if (General != null && tray != null && General.Notifications.Value)
                tray.ShowBalloonTip(5000, title, text, ToolTipIcon.None);
        }

        async void AutoUpdate()
        {
            try
            {
                if (string.IsNullOrWhiteSpace(General.UpdateRepository.Value)) return;
                bool wasInstalled = Updater.Installed != null;
                await Updater.UpdateAsync(General.UpdateRepository.Value);
                if (Updater.Installed == null) return;
                // Never close a window the user is looking at; the next start uses the new version anyway.
                if (!Application.OpenForms.Cast<Form>().Any(f => f.Visible)) Restart(false, null);
                else if (!wasInstalled)
                    Notify("Update installed", "Restart to use version " + Updater.Installed);
            }
            catch (Exception ex) { Log.Write("Update failed: " + ex.Message); } // offline is normal; try again tomorrow
        }

        /// <summary>Returns false if the new process could not be started, for example when elevation was declined.</summary>
        public bool Restart(bool elevated, string runAction)
        {
            string args = "--background --wait-pid " + Process.GetCurrentProcess().Id + Profile.Arguments;
            if (runAction != null) args += " --run " + runAction;
            var info = new ProcessStartInfo(Application.ExecutablePath, args) { UseShellExecute = true };
            if (elevated) info.Verb = "runas";
            try { using (Process.Start(info)) { } }
            catch (Win32Exception ex)
            {
                Log.Write("Restart failed: " + ex.Message);
                return false;
            }
            ExitThread();
            return true;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                showWait.Unregister(null);
                exitWait.Unregister(null);
                updateTimer.Dispose();
                Modules.Dispose();
                tray.Visible = false; // otherwise a dead icon stays until hovered
                tray.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
