using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;

namespace SimpleTools.TaskManager
{
    /// <summary>One row: a process and its open windows.</summary>
    class AppEntry
    {
        public string Key;
        public int Pid;
        public string Path;
        public string Name;
        public Image Icon;
        public bool Hung;
        // Killing these processes would take down more than the listed windows
        // (the taskbar, or every Store app), so they are only ever asked to close.
        public bool CloseOnly;
        public List<IntPtr> Windows = new List<IntPtr>();
        public List<string> Titles = new List<string>();

        public string Label
        {
            get { return Windows.Count > 1 ? Name + " (" + Windows.Count + ")" : Name; }
        }

        public override string ToString() // also what screen readers announce
        {
            return Hung ? Label + ", Not responding" : Label;
        }
    }

    static class WindowList
    {
        static readonly int OwnPid = Process.GetCurrentProcess().Id;
        static readonly Dictionary<string, Image> Icons = new Dictionary<string, Image>();
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>();

        public static List<AppEntry> GetApps(int iconSize)
        {
            var apps = new Dictionary<string, AppEntry>();
            Native.EnumWindows(delegate(IntPtr hwnd, IntPtr unused)
            {
                string title = Native.GetText(hwnd);
                string cls = Native.GetClass(hwnd);
                if (title.Length == 0 || !IsAppWindow(hwnd, cls)) return true;

                int pid = Native.GetPid(hwnd);
                bool storeFrame = cls == "ApplicationFrameWindow";
                bool unresolvedFrame = false;
                if (storeFrame)
                {
                    // Store apps are drawn inside a frame owned by a shared host process.
                    int realPid = FindStoreAppPid(hwnd, pid);
                    unresolvedFrame = realPid == 0;
                    if (!unresolvedFrame) pid = realPid;
                }
                if (pid == 0 || pid == OwnPid) return true;

                string key = unresolvedFrame ? "w" + hwnd : "p" + pid;
                AppEntry app;
                if (!apps.TryGetValue(key, out app))
                {
                    string path = Native.GetPath(pid);
                    bool explorer = string.Equals(System.IO.Path.GetFileName(path), "explorer.exe",
                                                  StringComparison.OrdinalIgnoreCase);
                    app = new AppEntry
                    {
                        Key = key,
                        Pid = pid,
                        Path = path,
                        Name = storeFrame ? title : GetName(path, title),
                        Icon = GetIcon(path, pid, iconSize),
                        CloseOnly = explorer || unresolvedFrame
                    };
                    apps.Add(key, app);
                }
                app.Windows.Add(hwnd);
                app.Titles.Add(title);
                app.Hung |= Native.IsHungAppWindow(hwnd);
                return true;
            }, IntPtr.Zero);

            return apps.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                              .ThenBy(a => a.Pid).ToList();
        }

        /// <summary>Same idea as the taskbar / Alt+Tab: real, visible, top-level windows.</summary>
        static bool IsAppWindow(IntPtr hwnd, string cls)
        {
            if (!Native.IsWindowVisible(hwnd)) return false;
            // "Ghost" is the stand-in dwm.exe shows over a hung app; the real window is listed itself.
            if (cls == "Progman" || cls == "WorkerW" || cls == "Ghost" || cls == "Windows.UI.Core.CoreWindow") return false;

            int ex = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
            bool forced = (ex & Native.WS_EX_APPWINDOW) != 0;
            if (!forced && (ex & (Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return false;
            if (!forced && Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero) return false;

            int cloaked;
            if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out cloaked, 4) != 0) cloaked = 0;
            // Shell-cloaked normal windows are on another virtual desktop: keep them.
            // Shell-cloaked Store frames are usually suspended background apps: skip them.
            return cloaked == 0 || (cloaked == Native.DWM_CLOAKED_SHELL && cls != "ApplicationFrameWindow");
        }

        static int FindStoreAppPid(IntPtr frame, int hostPid)
        {
            int found = 0;
            Native.EnumChildWindows(frame, delegate(IntPtr child, IntPtr unused)
            {
                int pid = Native.GetPid(child);
                if (pid == hostPid || Native.GetClass(child) != "Windows.UI.Core.CoreWindow") return true;
                found = pid;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        static string GetName(string path, string title)
        {
            if (path == null) return title;
            string name;
            if (Names.TryGetValue(path, out name)) return name;
            try { name = FileVersionInfo.GetVersionInfo(path).FileDescription; }
            catch (Exception) { name = null; }
            if (string.IsNullOrWhiteSpace(name)) name = System.IO.Path.GetFileNameWithoutExtension(path);
            return Names[path] = name.Trim();
        }

        static Image GetIcon(string path, int pid, int size)
        {
            string key = path ?? "";
            Image icon;
            if (Icons.TryGetValue(key, out icon)) return icon;
            try { icon = ExeIcon(path, size) ?? StoreIcon(pid, size); }
            catch (Exception) { icon = null; }
            return Icons[key] = icon ?? new Bitmap(SystemIcons.Application.ToBitmap(), size, size);
        }

        static Image ExeIcon(string path, int size)
        {
            if (path == null) return null;
            var handles = new IntPtr[1];
            var ids = new int[1];
            int count = Native.PrivateExtractIcons(path, 0, size, size, handles, ids, 1, 0);
            if (count <= 0 || handles[0] == IntPtr.Zero) return null;
            try { using (Icon i = Icon.FromHandle(handles[0])) return i.ToBitmap(); }
            finally { Native.DestroyIcon(handles[0]); }
        }

        /// <summary>Store app executables usually have no icon; ask the shell for the app's tile.</summary>
        static Image StoreIcon(int pid, int size)
        {
            string appId = Native.GetAppId(pid);
            if (appId == null) return null;
            Guid iid = typeof(Native.IShellItemImageFactory).GUID;
            object item;
            if (Native.SHCreateItemFromParsingName("shell:AppsFolder\\" + appId, IntPtr.Zero, ref iid, out item) != 0)
                return null;
            IntPtr hbmp = IntPtr.Zero;
            try
            {
                var wanted = new Native.SIZE { Width = size, Height = size };
                if (((Native.IShellItemImageFactory)item).GetImage(wanted, Native.SIIGBF_ICONONLY, out hbmp) != 0)
                    return null;
                // FromHbitmap marks the pixels as opaque RGB; copy them back into an alpha bitmap.
                using (Bitmap raw = Image.FromHbitmap(hbmp))
                {
                    var rect = new Rectangle(0, 0, raw.Width, raw.Height);
                    var result = new Bitmap(raw.Width, raw.Height, PixelFormat.Format32bppPArgb);
                    BitmapData src = raw.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
                    BitmapData dst = result.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                    var bytes = new byte[src.Stride * raw.Height];
                    Marshal.Copy(src.Scan0, bytes, 0, bytes.Length);
                    Marshal.Copy(bytes, 0, dst.Scan0, bytes.Length);
                    raw.UnlockBits(src);
                    result.UnlockBits(dst);
                    return result;
                }
            }
            finally
            {
                if (hbmp != IntPtr.Zero) Native.DeleteObject(hbmp);
                Marshal.ReleaseComObject(item);
            }
        }
    }
}
