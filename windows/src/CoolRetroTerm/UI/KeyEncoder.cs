// What the keys that are not plain characters send, as xterm sends them (upstream uses
// Konsole's default.keytab, which follows xterm for these keys).
using System.Windows.Forms;

namespace CoolRetroTerm.UI
{
    internal static class KeyEncoder
    {
        /// <summary>The sequence for a key, or null if the key gives a character (WM_CHAR sends it) or nothing.</summary>
        public static string Encode(Keys key, bool shift, bool alt, bool ctrl, bool appCursorKeys)
        {
            int m = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0);
            // AltGr is Ctrl+Alt on Windows: keys typed with it are characters
            bool altGr = ctrl && alt;

            switch (key)
            {
                case Keys.Up: return Cursor('A', m, appCursorKeys);
                case Keys.Down: return Cursor('B', m, appCursorKeys);
                case Keys.Right: return Cursor('C', m, appCursorKeys);
                case Keys.Left: return Cursor('D', m, appCursorKeys);
                case Keys.Home: return Cursor('H', m, appCursorKeys);
                case Keys.End: return Cursor('F', m, appCursorKeys);
                case Keys.Insert: return Tilde(2, m);
                case Keys.Delete: return Tilde(3, m);
                case Keys.PageUp: return Tilde(5, m);
                case Keys.PageDown: return Tilde(6, m);
                case Keys.F1: return Ss3('P', m);
                case Keys.F2: return Ss3('Q', m);
                case Keys.F3: return Ss3('R', m);
                case Keys.F4: return Ss3('S', m);
                case Keys.F5: return Tilde(15, m);
                case Keys.F6: return Tilde(17, m);
                case Keys.F7: return Tilde(18, m);
                case Keys.F8: return Tilde(19, m);
                case Keys.F9: return Tilde(20, m);
                case Keys.F10: return Tilde(21, m);
                case Keys.F11: return Tilde(23, m);
                case Keys.F12: return Tilde(24, m);
                case Keys.F13: return Tilde(25, m);
                case Keys.F14: return Tilde(26, m);
                case Keys.F15: return Tilde(28, m);
                case Keys.F16: return Tilde(29, m);
                case Keys.F17: return Tilde(31, m);
                case Keys.F18: return Tilde(32, m);
                case Keys.F19: return Tilde(33, m);
                case Keys.F20: return Tilde(34, m);

                case Keys.Back:
                    if (altGr) return null;
                    return (alt ? "\x1b" : "") + (ctrl ? "\x08" : "\x7f");
                case Keys.Tab:
                    if (altGr) return null;
                    if (shift) return "\x1b[Z";
                    return alt ? "\x1b\t" : "\t";
                case Keys.Return:
                    if (altGr) return null;
                    return alt ? "\x1b\r" : "\r";
                case Keys.Escape:
                    return alt ? "\x1b\x1b" : "\x1b";
                case Keys.Space:
                    if (ctrl && !alt) return "\0";
                    return null;
                case Keys.D2:
                    if (ctrl && !alt) return "\0";       // Ctrl+2 (Ctrl+@)
                    return null;
                case Keys.D6:
                    if (ctrl && !alt) return "\x1e";     // Ctrl+6 (Ctrl+^)
                    return null;
            }
            return null;
        }

        static string Cursor(char c, int m, bool app) =>
            m == 1 ? (app ? "\x1bO" : "\x1b[") + c : $"\x1b[1;{m}{c}";

        static string Ss3(char c, int m) => m == 1 ? "\x1bO" + c : $"\x1b[1;{m}{c}";

        static string Tilde(int n, int m) => m == 1 ? $"\x1b[{n}~" : $"\x1b[{n};{m}~";
    }
}
