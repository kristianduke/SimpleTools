using System;
using System.Windows.Forms;

namespace SimpleTools
{
    /// <summary>An immutable key combination such as "Ctrl+Alt+T" or "Win+Shift+F2".</summary>
    public sealed class Hotkey
    {
        public static readonly Hotkey None = new Hotkey(Keys.None, false);

        public Hotkey(Keys keys, bool win)
        {
            Keys = keys;
            Win = win;
        }

        public Keys Keys { get; private set; }
        public bool Win { get; private set; }
        public bool IsNone { get { return (Keys & Keys.KeyCode) == Keys.None; } }

        /// <summary>A plain letter as a global shortcut would make it untypeable, so require a modifier.</summary>
        public bool IsUsable
        {
            get
            {
                Keys code = Keys & Keys.KeyCode;
                bool functionKey = code >= Keys.F1 && code <= Keys.F24;
                bool modifier = Win || (Keys & (Keys.Control | Keys.Alt)) != 0;
                return !IsNone && !IsModifier(code) && (modifier || functionKey);
            }
        }

        internal static bool IsModifier(Keys code)
        {
            return code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu ||
                   code == Keys.LWin || code == Keys.RWin;
        }

        /// <summary>Returns None for empty or invalid text.</summary>
        public static Hotkey Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return None;
            Keys keys = Keys.None;
            bool win = false;
            foreach (string raw in text.Split('+'))
            {
                string part = raw.Trim();
                Keys code;
                if (Is(part, "Win")) win = true;
                else if (Is(part, "Ctrl")) keys |= Keys.Control;
                else if (Is(part, "Alt")) keys |= Keys.Alt;
                else if (Is(part, "Shift")) keys |= Keys.Shift;
                else if (part.Length == 1 && char.IsDigit(part[0])) keys |= Keys.D0 + (part[0] - '0');
                else if (part.Length > 1 && char.IsDigit(part[0])) return None;
                else if (Enum.TryParse(part, true, out code) && (code & Keys.Modifiers) == 0) keys |= code;
                else return None;
            }
            var result = new Hotkey(keys, win);
            return result.IsUsable ? result : None;
        }

        static bool Is(string a, string b) { return a.Equals(b, StringComparison.OrdinalIgnoreCase); }

        public override string ToString()
        {
            if (IsNone) return "";
            Keys code = Keys & Keys.KeyCode;
            string name = code >= Keys.D0 && code <= Keys.D9 ? ((char)('0' + (code - Keys.D0))).ToString() : code.ToString();
            return (Win ? "Win+" : "") +
                   ((Keys & Keys.Control) != 0 ? "Ctrl+" : "") +
                   ((Keys & Keys.Alt) != 0 ? "Alt+" : "") +
                   ((Keys & Keys.Shift) != 0 ? "Shift+" : "") + name;
        }
    }
}
