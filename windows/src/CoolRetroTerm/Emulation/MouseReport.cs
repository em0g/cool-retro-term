// Mouse events sent to programs that ask for them (xterm's mouse tracking).
using System;

namespace CoolRetroTerm.Emulation
{
    internal enum MouseButton { Left = 0, Middle = 1, Right = 2, None = 3, WheelUp = 64, WheelDown = 65 }

    internal enum MouseAction { Press, Release, Move }

    internal sealed partial class Terminal
    {
        /// <summary>The sequence for a mouse event at a cell (0-based), or null if the program did not ask for it.</summary>
        public string EncodeMouse(MouseButton button, MouseAction action, int col, int row, bool shift, bool alt, bool ctrl, bool anyButtonDown)
        {
            switch (Mouse)
            {
                case MouseTracking.None: return null;
                case MouseTracking.X10:
                    if (action != MouseAction.Press) return null;
                    break;
                case MouseTracking.Normal:
                    if (action == MouseAction.Move) return null;
                    break;
                case MouseTracking.ButtonEvent:
                    if (action == MouseAction.Move && !anyButtonDown) return null;
                    break;
            }

            int cb = (int)button;
            if (action == MouseAction.Move) cb += 32;
            if (Mouse != MouseTracking.X10)
            {
                if (shift) cb += 4;
                if (alt) cb += 8;
                if (ctrl) cb += 16;
            }
            col = Math.Clamp(col, 0, Cols - 1) + 1;
            row = Math.Clamp(row, 0, Rows - 1) + 1;

            if (MouseSgr)
                return $"\x1b[<{cb};{col};{row}{(action == MouseAction.Release ? 'm' : 'M')}";

            if (action == MouseAction.Release) cb = 3 + (cb & ~3 & ~64);
            if (col > 223 || row > 223) return null;
            return "\x1b[M" + (char)(32 + cb) + (char)(32 + col) + (char)(32 + row);
        }
    }
}
