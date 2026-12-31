using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SimpleTools
{
    /// <summary>Registers system-wide shortcuts and reports presses.</summary>
    class HotkeyManager : NativeWindow, IDisposable
    {
        readonly Action<ModuleAction> pressed;
        readonly Dictionary<int, ModuleAction> registered = new Dictionary<int, ModuleAction>();

        public HotkeyManager(Action<ModuleAction> pressed)
        {
            this.pressed = pressed;
            CreateHandle(new CreateParams { Caption = "SimpleTools.Hotkeys" });
        }

        /// <summary>Replaces all registrations and sets HotkeyError on each action.</summary>
        public void Register(IEnumerable<ModuleAction> actions)
        {
            Clear();
            foreach (ModuleAction action in actions)
            {
                action.HotkeyError = null;
                if (action.Hotkey.IsNone) continue;

                Keys keys = action.Hotkey.Keys;
                int modifiers = PlatformNative.MOD_NOREPEAT |
                    ((keys & Keys.Alt) != 0 ? PlatformNative.MOD_ALT : 0) |
                    ((keys & Keys.Control) != 0 ? PlatformNative.MOD_CONTROL : 0) |
                    ((keys & Keys.Shift) != 0 ? PlatformNative.MOD_SHIFT : 0) |
                    (action.Hotkey.Win ? PlatformNative.MOD_WIN : 0);
                int id = registered.Count + 1;
                if (PlatformNative.RegisterHotKey(Handle, id, modifiers, (int)(keys & Keys.KeyCode)))
                    registered.Add(id, action);
                else
                    action.HotkeyError = Marshal.GetLastWin32Error() == PlatformNative.ERROR_HOTKEY_ALREADY_REGISTERED
                        ? "Already used by another program or action" : "Windows does not allow this shortcut";
            }
        }

        public void Clear()
        {
            foreach (int id in registered.Keys) PlatformNative.UnregisterHotKey(Handle, id);
            registered.Clear();
        }

        protected override void WndProc(ref Message m)
        {
            ModuleAction action;
            if (m.Msg == PlatformNative.WM_HOTKEY && registered.TryGetValue(m.WParam.ToInt32(), out action)) pressed(action);
            else base.WndProc(ref m);
        }

        public void Dispose()
        {
            Clear();
            DestroyHandle();
        }
    }

    static class PlatformNative
    {
        public const int WM_HOTKEY = 0x312, ASFW_ANY = -1, ERROR_HOTKEY_ALREADY_REGISTERED = 1409;
        public const int MOD_ALT = 1, MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_WIN = 8, MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, int modifiers, int key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern short GetAsyncKeyState(Keys key);
    }
}
