using System;
using System.IO;
using System.Windows.Forms;

using SimpleTools.Ui;

namespace SimpleTools.DiskUsage
{
    class DiskUsageModule : ToolModule
    {
        internal readonly NumberSetting Threads;
        internal readonly ModuleAction Open;
        DiskUsageForm form;

        public override string Id { get { return "disk-usage"; } }
        public override string Name { get { return "Disk Usage"; } }
        public override string Glyph { get { return "\uEDA2"; } } // hard drive
        public override string Description
        {
            get { return "Shows which folders and files take up space on a drive, largest first, and lets you clean them up."; }
        }

        public DiskUsageModule()
        {
            Open = AddAction("open", "Disk Usage", "Ctrl+Alt+D", Show);
            Threads = AddSetting(new NumberSetting("threads", "Scan threads",
                "How many folders are read at the same time. 0 picks a number based on your processor.", 0, 0, 64));
        }

        public override void Stop()
        {
            if (form != null) form.Close();
        }

        void Show()
        {
            if (form == null)
            {
                form = new DiskUsageForm(this);
                form.FormClosed += delegate { form = null; };
            }
            form.Show();
            if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        string ResumeFile { get { return Path.Combine(Host.GetDataFolder(), "resume.txt"); } }

        /// <summary>Restarts elevated and scans the same folder again afterwards.</summary>
        internal void RestartElevated(string path)
        {
            try { File.WriteAllText(ResumeFile, path ?? ""); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (!Host.RestartAsAdministrator(Open)) TakeResumePath();
        }

        /// <summary>The folder to scan right away after an elevated restart, or null.</summary>
        internal string TakeResumePath()
        {
            try
            {
                var file = new FileInfo(ResumeFile);
                if (!file.Exists) return null;
                string path = File.ReadAllText(file.FullName).Trim();
                bool fresh = DateTime.Now - file.LastWriteTime < TimeSpan.FromMinutes(2);
                file.Delete();
                return fresh && path.Length > 0 ? path : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
    }
}
