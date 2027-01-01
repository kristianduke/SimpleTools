using System;
using System.Runtime.InteropServices;

namespace SimpleTools.Ui
{
    /// <summary>Version detection and window chrome calls shared by every styled window.</summary>
    static class UiNative
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OSVERSIONINFOEX
        {
            public int Size, Major, Minor, Build, Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string CSDVersion;
            public ushort SpMajor, SpMinor, SuiteMask;
            public byte ProductType, Reserved;
        }

        [DllImport("ntdll.dll")] static extern int RtlGetVersion(ref OSVERSIONINFOEX info);

        /// <summary>The real build number, whatever the manifest says.</summary>
        public static int OsBuild()
        {
            var info = new OSVERSIONINFOEX { Size = Marshal.SizeOf(typeof(OSVERSIONINFOEX)) };
            try { return RtlGetVersion(ref info) == 0 ? info.Build : Environment.OSVersion.Version.Build; }
            catch (Exception) { return Environment.OSVersion.Version.Build; }
        }

        public const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19, DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_CAPTION_COLOR = 35, DWMWCP_DEFAULT = 0, DWMWCP_ROUNDSMALL = 3;
        public const int DWMWA_COLOR_DEFAULT = -1;

        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmGetColorizationColor(out uint color, out bool opaque);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);
        [DllImport("uxtheme.dll", EntryPoint = "#133")] static extern bool AllowDarkModeForWindow(IntPtr hwnd, bool allow);
        [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
        [DllImport("uxtheme.dll", EntryPoint = "#136")] static extern void FlushMenuThemes();

        /// <summary>
        /// Makes Win32 popup menus (the Explorer context menu) dark in dark mode. These exports are
        /// undocumented but stable since Windows 10 1903; on anything else nothing happens.
        /// </summary>
        public static void AllowDarkMenus(IntPtr hwnd, bool dark)
        {
            if (OsBuild() < 18362) return;
            try
            {
                SetPreferredAppMode(dark ? 2 : 3); // force dark / force light, to match the window
                AllowDarkModeForWindow(hwnd, dark);
                FlushMenuThemes();
            }
            catch (Exception) { }
        }

        /// <summary>Dark or light native scroll bars for a scrolling control.</summary>
        public static void ThemeScrollBars(IntPtr hwnd, bool dark)
        {
            if (OsBuild() < 17763) return;
            try { SetWindowTheme(hwnd, dark ? "DarkMode_Explorer" : "Explorer", null); }
            catch (Exception) { }
        }
    }
}
