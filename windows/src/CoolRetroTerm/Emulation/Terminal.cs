// The terminal emulator: it reads the text and the escape sequences a program writes and
// keeps the screen they describe. It does the work that Konsole's Vt102Emulation and
// Screen do in upstream's qmltermwidget, written anew for the port: an xterm-compatible
// VT100/VT220 with 256 and 24-bit colors, the alternate screen, scroll regions, mouse
// reporting and bracketed paste.
//
// The parser follows the state machine of the DEC VT500 series as described by Paul
// Williams (https://vt100.net/emu/dec_ansi_parser).
using System;
using System.Collections.Generic;
using System.Text;

namespace CoolRetroTerm.Emulation
{
    internal enum MouseTracking { None, X10, Normal, ButtonEvent, AnyEvent }

    internal enum CursorShape { Block, Underline, Bar }

    internal sealed partial class Terminal
    {
        /// <summary>Everything is read and changed under this lock: the program's output arrives on a
        /// thread of its own, the keyboard on the window's, and the picture is drawn on a third.</summary>
        public readonly object Lock = new object();

        public int Cols { get; private set; }
        public int Rows { get; private set; }

        // the screens
        Line[] main, alt, screen;
        bool altActive;
        public bool AltScreen => altActive;

        // the scrollback of the main screen, a ring of lines
        Line[] history;
        int historyStart, historyCount;
        readonly int historyCapacity;
        /// <summary>Every line that has ever gone into the scrollback; it numbers the lines for the selection.</summary>
        long linesScrolledOff;

        // the cursor
        struct CursorState
        {
            public int X, Y;
            public Attr Attr;
            public uint Fg, Bg;
            public bool OriginMode, PendingWrap;
            public char G0, G1;
            public int Gl;
        }
        CursorState cur;
        CursorState savedMain, savedAlt;

        int scrollTop, scrollBottom;
        bool[] tabStops;
        bool autoWrap = true, insertMode, newLineMode;
        int lastPrinted = ' ';

        // modes the keyboard and mouse need
        public bool AppCursorKeys { get; private set; }
        public bool AppKeypad { get; private set; }
        public bool BracketedPaste { get; private set; }
        public bool FocusEvents { get; private set; }
        public MouseTracking Mouse { get; private set; }
        public bool MouseSgr { get; private set; }
        public bool CursorVisible { get; private set; } = true;
        public bool ReverseVideo { get; private set; }
        public CursorShape CursorShape { get; private set; } = CursorShape.Block;
        public string Title { get; private set; } = "";

        /// <summary>Answers the terminal sends back to the program, such as the cursor position.</summary>
        public Action<string> Reply;
        public Action<string> TitleChanged;
        public Action Bell;

        // what the renderer needs to redraw
        public bool[] RowDirty;
        public bool AllDirty = true;
        /// <summary>Goes up at every change, so that the renderer knows the picture is old.</summary>
        public long Version;

        /// <summary>How many lines the view is scrolled back into the scrollback; 0 shows the screen.</summary>
        public int ScrollOffset { get; private set; }

        public Terminal(int cols, int rows, int historyLines = 10000)
        {
            Cols = Math.Max(2, cols);
            Rows = Math.Max(1, rows);
            historyCapacity = Math.Max(0, historyLines);
            history = new Line[Math.Max(1, historyCapacity)];
            main = NewScreen(Cols, Rows);
            alt = NewScreen(Cols, Rows);
            screen = main;
            RowDirty = new bool[Rows];
            ResetState();
        }

        static Line[] NewScreen(int cols, int rows)
        {
            var s = new Line[rows];
            for (int i = 0; i < rows; i++) s[i] = new Line(cols);
            return s;
        }

        void ResetState()
        {
            cur = new CursorState { G0 = 'B', G1 = 'B' };
            savedMain = savedAlt = cur;
            scrollTop = 0;
            scrollBottom = Rows - 1;
            autoWrap = true;
            insertMode = newLineMode = false;
            AppCursorKeys = AppKeypad = BracketedPaste = FocusEvents = false;
            Mouse = MouseTracking.None;
            MouseSgr = false;
            CursorVisible = true;
            ReverseVideo = false;
            CursorShape = CursorShape.Block;
            ResetTabs();
        }

        void ResetTabs()
        {
            tabStops = new bool[Cols];
            for (int i = 8; i < Cols; i += 8) tabStops[i] = true;
        }

        // ------------------------------------------------------------------ view

        public int CursorX => Math.Min(cur.X, Cols - 1);
        public int CursorY => cur.Y;
        public int HistoryCount => AltScreen ? 0 : historyCount;

        /// <summary>The line shown at a row of the view, which may be scrolled back.</summary>
        public Line ViewLine(int row)
        {
            int back = ScrollOffset - row;      // > 0: in the scrollback
            if (back > 0)
            {
                if (back > historyCount) return null;
                return history[(historyStart + historyCount - back) % history.Length];
            }
            int y = row - ScrollOffset;
            return y >= 0 && y < Rows ? screen[y] : null;
        }

        /// <summary>The number that a row of the view has among all lines ever shown.</summary>
        public long AbsoluteRow(int viewRow) => linesScrolledOff - ScrollOffset + viewRow;

        /// <summary>A line by its number among all lines ever shown, or null if it is gone.</summary>
        public Line LineAt(long abs)
        {
            long first = linesScrolledOff - historyCount;
            if (abs < first) return null;
            if (abs < linesScrolledOff)
            {
                if (AltScreen) return null;
                return history[(historyStart + (int)(abs - first)) % history.Length];
            }
            long y = abs - linesScrolledOff;
            return y < Rows ? screen[y] : null;
        }

        public long FirstAbsoluteRow => linesScrolledOff - (AltScreen ? 0 : historyCount);
        public long LastAbsoluteRow => linesScrolledOff + Rows - 1;

        public void ScrollView(int lines)
        {
            int max = AltScreen ? 0 : historyCount;
            int off = Math.Clamp(ScrollOffset + lines, 0, max);
            if (off != ScrollOffset)
            {
                ScrollOffset = off;
                Invalidate();
            }
        }

        public void ScrollViewToBottom()
        {
            if (ScrollOffset != 0) { ScrollOffset = 0; Invalidate(); }
        }

        public void Invalidate()
        {
            AllDirty = true;
            Version++;
        }

        void Dirty(int y)
        {
            if (y >= 0 && y < Rows) RowDirty[y] = true;
            Version++;
        }

        void DirtyRange(int from, int to)
        {
            for (int y = Math.Max(0, from); y <= to && y < Rows; y++) RowDirty[y] = true;
            Version++;
        }

        // ------------------------------------------------------------------ resizing

        public void Resize(int cols, int rows)
        {
            cols = Math.Max(2, cols);
            rows = Math.Max(1, rows);
            if (cols == Cols && rows == Rows) return;

            // Lines that no longer fit below go into the scrollback, so that the cursor stays on the screen.
            if (rows < Rows)
            {
                int mainCursorY = AltScreen ? savedMain.Y : cur.Y;
                int mainExcess = Math.Max(0, mainCursorY - (rows - 1));
                for (int i = 0; i < mainExcess; i++) PushHistory(main[i]);
                main = ShrinkScreen(main, mainExcess, rows);
                int altExcess = AltScreen ? Math.Max(0, cur.Y - (rows - 1)) : 0;
                alt = ShrinkScreen(alt, altExcess, rows);
                if (AltScreen) cur.Y -= altExcess; else cur.Y -= mainExcess;
                savedMain.Y = Math.Max(0, savedMain.Y - mainExcess);
            }
            else if (rows > Rows)
            {
                main = GrowScreen(main, rows, cols);
                alt = GrowScreen(alt, rows, cols);
            }
            foreach (var l in main) l.Resize(cols);
            foreach (var l in alt) l.Resize(cols);
            screen = altActive ? alt : main;

            Cols = cols;
            Rows = rows;
            cur.X = Math.Min(cur.X, cols - 1);
            cur.Y = Math.Clamp(cur.Y, 0, rows - 1);
            cur.PendingWrap = false;
            savedMain.X = Math.Min(savedMain.X, cols - 1); savedMain.Y = Math.Min(savedMain.Y, rows - 1);
            savedAlt.X = Math.Min(savedAlt.X, cols - 1); savedAlt.Y = Math.Min(savedAlt.Y, rows - 1);
            scrollTop = 0;
            scrollBottom = rows - 1;
            var tabs = tabStops;
            ResetTabs();
            for (int i = 0; i < Math.Min(tabs.Length, cols); i++) tabStops[i] = tabs[i];
            RowDirty = new bool[rows];
            ScrollOffset = Math.Min(ScrollOffset, HistoryCount);
            ClearSelection();
            Invalidate();
        }

        Line[] ShrinkScreen(Line[] s, int dropTop, int rows)
        {
            var n = new Line[rows];
            for (int i = 0; i < rows; i++)
                n[i] = dropTop + i < s.Length ? s[dropTop + i] : new Line(Cols);
            return n;
        }

        Line[] GrowScreen(Line[] s, int rows, int cols)
        {
            var n = new Line[rows];
            Array.Copy(s, n, s.Length);
            for (int i = s.Length; i < rows; i++) n[i] = new Line(cols);
            return n;
        }

        // ------------------------------------------------------------------ scrollback

        void PushHistory(Line line)
        {
            if (historyCapacity == 0) { linesScrolledOff++; return; }
            if (historyCount < historyCapacity)
            {
                history[(historyStart + historyCount) % history.Length] = line;
                historyCount++;
            }
            else
            {
                history[historyStart] = line;
                historyStart = (historyStart + 1) % history.Length;
            }
            linesScrolledOff++;
            // a view scrolled back stays on the same text
            if (ScrollOffset > 0) ScrollOffset = Math.Min(ScrollOffset + 1, historyCount);
        }

        public void ClearHistory()
        {
            for (int i = 0; i < history.Length; i++) history[i] = null;
            historyStart = historyCount = 0;
            ScrollOffset = 0;
            Invalidate();
        }

        // ------------------------------------------------------------------ the parser

        enum State { Ground, Escape, EscapeIntermediate, CsiEntry, CsiParam, CsiIntermediate, CsiIgnore, OscString, DcsString, IgnoreString }

        State state;
        const int MaxParams = 32;
        readonly int[] prm = new int[MaxParams];
        readonly bool[] prmSub = new bool[MaxParams];   // the parameter came after a ':' rather than a ';'
        int prmCount;
        bool prmStarted;
        char prefix;              // ? > < = after CSI
        char intermediate;        // the last of the bytes 0x20-0x2F
        readonly StringBuilder osc = new StringBuilder();
        bool stringEsc;           // an ESC inside a string, which may begin the string terminator
        char highSurrogate;

        /// <summary>Reads text the program wrote.</summary>
        public void Feed(string text) => Feed(text.AsSpan());

        public void Feed(ReadOnlySpan<char> text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (highSurrogate != 0)
                {
                    char hs = highSurrogate;
                    highSurrogate = '\0';
                    if (char.IsLowSurrogate(c))
                    {
                        if (state == State.Ground) Print(char.ConvertToUtf32(hs, c));
                        else if (state == State.OscString && osc.Length < 4096) osc.Append(hs).Append(c);
                        continue;
                    }
                }
                if (char.IsHighSurrogate(c)) { highSurrogate = c; continue; }
                Step(c);
            }
        }

        void Step(char c)
        {
            // strings end at BEL or at ESC \ and may hold any other text
            if (state == State.OscString || state == State.DcsString || state == State.IgnoreString)
            {
                if (stringEsc)
                {
                    stringEsc = false;
                    if (c == '\\') { EndString(); state = State.Ground; return; }
                    // an ESC that does not end the string: the string is cut off, and the ESC begins anew
                    EndString();
                    state = State.Escape;
                    ClearSequence();
                    Step(c);
                    return;
                }
                if (c == '\x1b') { stringEsc = true; return; }
                if (c == '\a' && state == State.OscString) { EndString(); state = State.Ground; return; }
                if (c == '\x18' || c == '\x1a') { state = State.Ground; return; }
                if (state == State.OscString && osc.Length < 4096 && c >= ' ') osc.Append(c);
                return;
            }

            if (c < 0x20 || c == 0x7F)
            {
                switch (c)
                {
                    case '\x1b':
                        state = State.Escape;
                        ClearSequence();
                        return;
                    case '\x18':
                    case '\x1a':
                        state = State.Ground;
                        return;
                    case '\x7f':
                        return;
                    default:
                        Execute(c);
                        return;
                }
            }

            switch (state)
            {
                case State.Ground:
                    if (c >= 0x80 && c < 0xA0) return;   // C1 controls are not used
                    Print(c);
                    return;

                case State.Escape:
                    if (c >= 0x20 && c <= 0x2F) { intermediate = c; state = State.EscapeIntermediate; return; }
                    switch (c)
                    {
                        case '[': state = State.CsiEntry; return;
                        case ']': state = State.OscString; osc.Clear(); return;
                        case 'P': state = State.DcsString; return;
                        case 'X': case '^': case '_': state = State.IgnoreString; return;
                    }
                    state = State.Ground;
                    EscDispatch(c);
                    return;

                case State.EscapeIntermediate:
                    if (c >= 0x20 && c <= 0x2F) { intermediate = c; return; }
                    state = State.Ground;
                    EscDispatch(c);
                    return;

                case State.CsiEntry:
                case State.CsiParam:
                    if (c >= '0' && c <= '9')
                    {
                        if (!prmStarted) { prmStarted = true; if (prmCount == 0) prmCount = 1; }
                        int idx = prmCount - 1;
                        if (idx < MaxParams) prm[idx] = Math.Min(prm[idx] * 10 + (c - '0'), 99999);
                        state = State.CsiParam;
                        return;
                    }
                    if (c == ';' || c == ':')
                    {
                        if (prmCount == 0) prmCount = 1;
                        if (prmCount < MaxParams) { prm[prmCount] = 0; prmSub[prmCount] = c == ':'; prmCount++; }
                        prmStarted = true;
                        state = State.CsiParam;
                        return;
                    }
                    if (c >= '<' && c <= '?')
                    {
                        if (state == State.CsiEntry) { prefix = c; state = State.CsiParam; }
                        else state = State.CsiIgnore;
                        return;
                    }
                    if (c >= 0x20 && c <= 0x2F) { intermediate = c; state = State.CsiIntermediate; return; }
                    if (c >= 0x40 && c <= 0x7E) { state = State.Ground; CsiDispatch(c); return; }
                    state = State.CsiIgnore;
                    return;

                case State.CsiIntermediate:
                    if (c >= 0x20 && c <= 0x2F) { intermediate = c; return; }
                    if (c >= 0x40 && c <= 0x7E) { state = State.Ground; CsiDispatch(c); return; }
                    state = State.CsiIgnore;
                    return;

                case State.CsiIgnore:
                    if (c >= 0x40 && c <= 0x7E) state = State.Ground;
                    return;
            }
        }

        void ClearSequence()
        {
            prmCount = 0;
            prmStarted = false;
            Array.Clear(prm);
            Array.Clear(prmSub);
            prefix = '\0';
            intermediate = '\0';
            stringEsc = false;
        }

        void EndString()
        {
            if (state == State.OscString) OscDispatch(osc.ToString());
            osc.Clear();
        }

        int P(int i, int def)
        {
            if (i >= prmCount) return def;
            int v = prm[i];
            return v == 0 ? def : v;
        }

        int P0(int i) => i < prmCount ? prm[i] : 0;

        // ------------------------------------------------------------------ control characters

        void Execute(char c)
        {
            switch (c)
            {
                case '\a': Bell?.Invoke(); break;
                case '\b':
                    if (cur.X > 0) cur.X = Math.Min(cur.X, Cols - 1) - 1;
                    cur.PendingWrap = false;
                    Dirty(cur.Y);
                    break;
                case '\t': Tab(1); break;
                case '\n':
                case '\v':
                case '\f':
                    LineFeed();
                    if (newLineMode) cur.X = 0;
                    break;
                case '\r':
                    cur.X = 0;
                    cur.PendingWrap = false;
                    Dirty(cur.Y);
                    break;
                case '\x0e': cur.Gl = 1; break;   // SO
                case '\x0f': cur.Gl = 0; break;   // SI
            }
        }

        // ------------------------------------------------------------------ text

        static int DecGraphics(int c)
        {
            switch (c)
            {
                case '_': return 0x00A0;
                case '`': return 0x25C6;
                case 'a': return 0x2592;
                case 'b': return 0x2409;
                case 'c': return 0x240C;
                case 'd': return 0x240D;
                case 'e': return 0x240A;
                case 'f': return 0x00B0;
                case 'g': return 0x00B1;
                case 'h': return 0x2424;
                case 'i': return 0x240B;
                case 'j': return 0x2518;
                case 'k': return 0x2510;
                case 'l': return 0x250C;
                case 'm': return 0x2514;
                case 'n': return 0x253C;
                case 'o': return 0x23BA;
                case 'p': return 0x23BB;
                case 'q': return 0x2500;
                case 'r': return 0x23BC;
                case 's': return 0x23BD;
                case 't': return 0x251C;
                case 'u': return 0x2524;
                case 'v': return 0x2534;
                case 'w': return 0x252C;
                case 'x': return 0x2502;
                case 'y': return 0x2264;
                case 'z': return 0x2265;
                case '{': return 0x03C0;
                case '|': return 0x2260;
                case '}': return 0x00A3;
                case '~': return 0x00B7;
            }
            return c;
        }

        void Print(int ch)
        {
            char set = cur.Gl == 0 ? cur.G0 : cur.G1;
            if (ch < 0x80)
            {
                if (set == '0') ch = DecGraphics(ch);
                else if (set == 'A' && ch == '#') ch = 0xA3;
            }
            int w = CharWidth.Of(ch);
            if (w == 0) return;   // combining marks are not kept
            if (w == 2 && Cols < 2) w = 1;

            if (cur.PendingWrap)
            {
                if (autoWrap)
                {
                    screen[cur.Y].Wrapped = true;
                    cur.X = 0;
                    LineFeed();
                }
                cur.PendingWrap = false;
            }
            if (w == 2 && cur.X >= Cols - 1)
            {
                if (autoWrap)
                {
                    screen[cur.Y].Cells[Cols - 1] = Cell.Blank(cur.Bg);
                    screen[cur.Y].Wrapped = true;
                    cur.X = 0;
                    LineFeed();
                }
                else cur.X = Cols - 2;
            }

            var line = screen[cur.Y];
            if (insertMode) InsertCellsAt(line, cur.X, w);
            var cells = line.Cells;
            int x = cur.X;

            // writing over half of a wide character blanks the other half
            if ((cells[x].Attr & Attr.WideTail) != 0 && x > 0) cells[x - 1] = Cell.Blank(cells[x - 1].Bg);
            int end = x + w - 1;
            if (end + 1 < Cols && (cells[end].Attr & Attr.WideHead) != 0) cells[end + 1] = Cell.Blank(cells[end + 1].Bg);

            cells[x] = new Cell { Ch = ch, Fg = cur.Fg, Bg = cur.Bg, Attr = cur.Attr | (w == 2 ? Attr.WideHead : Attr.None) };
            if (w == 2) cells[x + 1] = new Cell { Ch = 0, Fg = cur.Fg, Bg = cur.Bg, Attr = cur.Attr | Attr.WideTail };
            lastPrinted = ch;

            if (x + w >= Cols)
            {
                cur.X = Cols - 1;
                cur.PendingWrap = autoWrap;
            }
            else cur.X = x + w;
            Dirty(cur.Y);
        }

        void InsertCellsAt(Line line, int x, int n)
        {
            var cells = line.Cells;
            n = Math.Min(n, Cols - x);
            if (n <= 0) return;
            Array.Copy(cells, x, cells, x + n, Cols - x - n);
            for (int i = x; i < x + n; i++) cells[i] = Cell.Blank(cur.Bg);
            FixWideAtEnd(line);
        }

        static void FixWideAtEnd(Line line)
        {
            var cells = line.Cells;
            int last = cells.Length - 1;
            if (last >= 0 && (cells[last].Attr & Attr.WideHead) != 0) cells[last] = Cell.Blank(cells[last].Bg);
            if (cells.Length > 0 && (cells[0].Attr & Attr.WideTail) != 0) cells[0] = Cell.Blank(cells[0].Bg);
        }

        // ------------------------------------------------------------------ cursor movement and scrolling

        void LineFeed()
        {
            cur.PendingWrap = false;
            if (cur.Y == scrollBottom) ScrollUp(1);
            else if (cur.Y < Rows - 1) { cur.Y++; Dirty(cur.Y - 1); Dirty(cur.Y); }
        }

        void ReverseIndex()
        {
            cur.PendingWrap = false;
            if (cur.Y == scrollTop) ScrollDown(1);
            else if (cur.Y > 0) { cur.Y--; Dirty(cur.Y + 1); Dirty(cur.Y); }
        }

        void ScrollUp(int n)
        {
            n = Math.Min(n, scrollBottom - scrollTop + 1);
            if (n <= 0) return;
            bool toHistory = scrollTop == 0 && !AltScreen;
            for (int i = 0; i < n; i++)
            {
                var top = screen[scrollTop];
                if (toHistory) PushHistory(top);
                for (int y = scrollTop; y < scrollBottom; y++) screen[y] = screen[y + 1];
                screen[scrollBottom] = toHistory ? new Line(Cols, cur.Bg) : Reuse(top, cur.Bg);
            }
            // lines that go into the scrollback keep their numbers; others move under the selection
            if (!toHistory) ClearSelection();
            DirtyRange(scrollTop, scrollBottom);
        }

        void ScrollDown(int n)
        {
            n = Math.Min(n, scrollBottom - scrollTop + 1);
            if (n <= 0) return;
            for (int i = 0; i < n; i++)
            {
                var bottom = screen[scrollBottom];
                for (int y = scrollBottom; y > scrollTop; y--) screen[y] = screen[y - 1];
                screen[scrollTop] = Reuse(bottom, cur.Bg);
            }
            DirtyRange(scrollTop, scrollBottom);
        }

        Line Reuse(Line l, uint bg)
        {
            if (l.Cells.Length != Cols) return new Line(Cols, bg);
            l.Clear(0, Cols, bg);
            l.Wrapped = false;
            return l;
        }

        void MoveTo(int x, int y)
        {
            Dirty(cur.Y);
            int top = cur.OriginMode ? scrollTop : 0;
            int bottom = cur.OriginMode ? scrollBottom : Rows - 1;
            cur.X = Math.Clamp(x, 0, Cols - 1);
            cur.Y = Math.Clamp(y + top, top, bottom);
            cur.PendingWrap = false;
            Dirty(cur.Y);
        }

        void MoveRel(int dx, int dy)
        {
            Dirty(cur.Y);
            int x = Math.Min(cur.X, Cols - 1) + dx;
            int y = cur.Y + dy;
            // up and down stop at the scroll region if the cursor is inside it
            if (dy < 0) y = Math.Max(y, cur.Y >= scrollTop ? scrollTop : 0);
            if (dy > 0) y = Math.Min(y, cur.Y <= scrollBottom ? scrollBottom : Rows - 1);
            cur.X = Math.Clamp(x, 0, Cols - 1);
            cur.Y = Math.Clamp(y, 0, Rows - 1);
            cur.PendingWrap = false;
            Dirty(cur.Y);
        }

        void Tab(int n)
        {
            int x = Math.Min(cur.X, Cols - 1);
            while (n-- > 0)
            {
                x++;
                while (x < Cols - 1 && !tabStops[x]) x++;
                if (x >= Cols - 1) { x = Cols - 1; break; }
            }
            cur.X = x;
            cur.PendingWrap = false;
        }

        void BackTab(int n)
        {
            int x = Math.Min(cur.X, Cols - 1);
            while (n-- > 0 && x > 0)
            {
                x--;
                while (x > 0 && !tabStops[x]) x--;
            }
            cur.X = x;
            cur.PendingWrap = false;
        }

        // ------------------------------------------------------------------ erasing and editing

        void EraseInDisplay(int mode)
        {
            switch (mode)
            {
                case 0:
                    EraseInLine(0);
                    for (int y = cur.Y + 1; y < Rows; y++) { screen[y].Clear(0, Cols, cur.Bg); screen[y].Wrapped = false; }
                    DirtyRange(cur.Y, Rows - 1);
                    break;
                case 1:
                    EraseInLine(1);
                    for (int y = 0; y < cur.Y; y++) { screen[y].Clear(0, Cols, cur.Bg); screen[y].Wrapped = false; }
                    DirtyRange(0, cur.Y);
                    break;
                case 2:
                    for (int y = 0; y < Rows; y++) { screen[y].Clear(0, Cols, cur.Bg); screen[y].Wrapped = false; }
                    ClearSelection();
                    DirtyRange(0, Rows - 1);
                    break;
                case 3:
                    if (!AltScreen) ClearHistory();
                    break;
            }
        }

        void EraseInLine(int mode)
        {
            var line = screen[cur.Y];
            int x = Math.Min(cur.X, Cols - 1);
            switch (mode)
            {
                case 0: line.Clear(x, Cols, cur.Bg); line.Wrapped = false; break;
                case 1: line.Clear(0, x + 1, cur.Bg); break;
                case 2: line.Clear(0, Cols, cur.Bg); line.Wrapped = false; break;
            }
            cur.PendingWrap = false;
            Dirty(cur.Y);
        }

        void InsertLines(int n)
        {
            if (cur.Y < scrollTop || cur.Y > scrollBottom) return;
            int saveTop = scrollTop;
            scrollTop = cur.Y;
            ScrollDown(n);
            scrollTop = saveTop;
            cur.X = 0;
            cur.PendingWrap = false;
        }

        void DeleteLines(int n)
        {
            if (cur.Y < scrollTop || cur.Y > scrollBottom) return;
            int saveTop = scrollTop;
            scrollTop = cur.Y;
            n = Math.Min(n, scrollBottom - scrollTop + 1);
            for (int i = 0; i < n; i++)
            {
                var top = screen[scrollTop];
                for (int y = scrollTop; y < scrollBottom; y++) screen[y] = screen[y + 1];
                screen[scrollBottom] = Reuse(top, cur.Bg);
            }
            DirtyRange(scrollTop, scrollBottom);
            scrollTop = saveTop;
            cur.X = 0;
            cur.PendingWrap = false;
        }

        void InsertChars(int n)
        {
            InsertCellsAt(screen[cur.Y], Math.Min(cur.X, Cols - 1), n);
            cur.PendingWrap = false;
            Dirty(cur.Y);
        }

        void DeleteChars(int n)
        {
            var line = screen[cur.Y];
            var cells = line.Cells;
            int x = Math.Min(cur.X, Cols - 1);
            n = Math.Min(n, Cols - x);
            if ((cells[x].Attr & Attr.WideTail) != 0 && x > 0) cells[x - 1] = Cell.Blank(cells[x - 1].Bg);
            Array.Copy(cells, x + n, cells, x, Cols - x - n);
            for (int i = Cols - n; i < Cols; i++) cells[i] = Cell.Blank(cur.Bg);
            if ((cells[x].Attr & Attr.WideTail) != 0) cells[x] = Cell.Blank(cur.Bg);
            cur.PendingWrap = false;
            Dirty(cur.Y);
        }

        void EraseChars(int n)
        {
            int x = Math.Min(cur.X, Cols - 1);
            screen[cur.Y].Clear(x, x + n, cur.Bg);
            cur.PendingWrap = false;
            Dirty(cur.Y);
        }

        // ------------------------------------------------------------------ escape sequences

        void EscDispatch(char c)
        {
            if (intermediate == '(' || intermediate == ')' || intermediate == '*' || intermediate == '+')
            {
                char set = c == '0' ? '0' : c == 'A' ? 'A' : 'B';
                if (intermediate == '(') cur.G0 = set;
                else if (intermediate == ')') cur.G1 = set;
                return;
            }
            if (intermediate == '#')
            {
                if (c == '8')   // DECALN: fill the screen with E
                {
                    for (int y = 0; y < Rows; y++)
                        for (int x = 0; x < Cols; x++)
                            screen[y].Cells[x] = new Cell { Ch = 'E' };
                    DirtyRange(0, Rows - 1);
                }
                return;
            }
            if (intermediate != '\0') return;
            switch (c)
            {
                case '7': SaveCursor(); break;
                case '8': RestoreCursor(); break;
                case 'D': LineFeed(); break;
                case 'E': LineFeed(); cur.X = 0; break;
                case 'H': if (cur.X < Cols) tabStops[Math.Min(cur.X, Cols - 1)] = true; break;
                case 'M': ReverseIndex(); break;
                case 'c': FullReset(); break;
                case '=': AppKeypad = true; break;
                case '>': AppKeypad = false; break;
                case 'n': cur.Gl = 1; break;   // LS2/LS3 are not used; treat as shifts
                case 'o': cur.Gl = 0; break;
            }
        }

        void SaveCursor()
        {
            if (AltScreen) savedAlt = cur; else savedMain = cur;
        }

        void RestoreCursor()
        {
            Dirty(cur.Y);
            cur = AltScreen ? savedAlt : savedMain;
            cur.X = Math.Min(cur.X, Cols - 1);
            cur.Y = Math.Min(cur.Y, Rows - 1);
            Dirty(cur.Y);
        }

        public void FullReset()
        {
            main = NewScreen(Cols, Rows);
            alt = NewScreen(Cols, Rows);
            screen = main;
            altActive = false;
            ClearHistory();
            ResetState();
            Title = "";
            ClearSelection();
            Invalidate();
        }

        void SoftReset()
        {
            CursorVisible = true;
            cur.OriginMode = false;
            autoWrap = true;
            insertMode = false;
            AppCursorKeys = false;
            AppKeypad = false;
            scrollTop = 0;
            scrollBottom = Rows - 1;
            cur.Attr = Attr.None;
            cur.Fg = cur.Bg = CellColor.Default;
            cur.G0 = cur.G1 = 'B';
            cur.Gl = 0;
            savedMain = savedAlt = cur;
        }

        void CsiDispatch(char c)
        {
            if (prefix == '\0' && intermediate == '\0')
            {
                switch (c)
                {
                    case '@': InsertChars(P(0, 1)); return;
                    case 'A': MoveRel(0, -P(0, 1)); return;
                    case 'B': case 'e': MoveRel(0, P(0, 1)); return;
                    case 'C': case 'a': MoveRel(P(0, 1), 0); return;
                    case 'D': MoveRel(-P(0, 1), 0); return;
                    case 'E': MoveRel(0, P(0, 1)); cur.X = 0; return;
                    case 'F': MoveRel(0, -P(0, 1)); cur.X = 0; return;
                    case 'G': case '`':
                        MoveTo(P(0, 1) - 1, cur.Y - (cur.OriginMode ? scrollTop : 0)); return;
                    case 'H': case 'f': MoveTo(P(1, 1) - 1, P(0, 1) - 1); return;
                    case 'I': Tab(P(0, 1)); return;
                    case 'J': EraseInDisplay(P0(0)); return;
                    case 'K': EraseInLine(P0(0)); return;
                    case 'L': InsertLines(P(0, 1)); return;
                    case 'M': DeleteLines(P(0, 1)); return;
                    case 'P': DeleteChars(P(0, 1)); return;
                    case 'S': ScrollUpRegion(P(0, 1)); return;
                    case 'T': if (prmCount <= 1) ScrollDown(P(0, 1)); return;
                    case 'X': EraseChars(P(0, 1)); return;
                    case 'Z': BackTab(P(0, 1)); return;
                    case 'b':
                        for (int i = Math.Min(P(0, 1), 65535); i > 0; i--) Print(lastPrinted);
                        return;
                    case 'c': if (P0(0) == 0) Reply?.Invoke("\x1b[?62;22c"); return;
                    case 'd': MoveTo(Math.Min(cur.X, Cols - 1), P(0, 1) - 1); return;
                    case 'g':
                        if (P0(0) == 0) tabStops[Math.Min(cur.X, Cols - 1)] = false;
                        else if (P0(0) == 3) Array.Clear(tabStops);
                        return;
                    case 'h': for (int i = 0; i < Math.Max(1, prmCount); i++) SetAnsiMode(P0(i), true); return;
                    case 'l': for (int i = 0; i < Math.Max(1, prmCount); i++) SetAnsiMode(P0(i), false); return;
                    case 'm': Sgr(); return;
                    case 'n':
                        if (P0(0) == 5) Reply?.Invoke("\x1b[0n");
                        else if (P0(0) == 6)
                        {
                            int y = cur.Y - (cur.OriginMode ? scrollTop : 0);
                            Reply?.Invoke($"\x1b[{y + 1};{Math.Min(cur.X, Cols - 1) + 1}R");
                        }
                        return;
                    case 'r':
                    {
                        int top = P(0, 1) - 1, bottom = P(1, Rows) - 1;
                        bottom = Math.Min(bottom, Rows - 1);
                        if (top < bottom)
                        {
                            scrollTop = top;
                            scrollBottom = bottom;
                            MoveTo(0, 0);
                        }
                        return;
                    }
                    case 's': SaveCursor(); return;
                    case 'u': RestoreCursor(); return;
                    case 't':
                        if (P0(0) == 18) Reply?.Invoke($"\x1b[8;{Rows};{Cols}t");
                        return;
                }
                return;
            }

            if (prefix == '?' && intermediate == '\0')
            {
                switch (c)
                {
                    case 'h': for (int i = 0; i < Math.Max(1, prmCount); i++) SetDecMode(P0(i), true); return;
                    case 'l': for (int i = 0; i < Math.Max(1, prmCount); i++) SetDecMode(P0(i), false); return;
                    case 'J': EraseInDisplay(P0(0)); return;   // DECSED: no protected cells here
                    case 'K': EraseInLine(P0(0)); return;
                    case 'n':
                        if (P0(0) == 6) Reply?.Invoke($"\x1b[?{cur.Y + 1};{Math.Min(cur.X, Cols - 1) + 1}R");
                        return;
                }
                return;
            }

            if (prefix == '>' && c == 'c') { Reply?.Invoke("\x1b[>1;10;0c"); return; }

            if (intermediate == ' ' && c == 'q')   // DECSCUSR
            {
                int s = P0(0);
                CursorShape = s <= 2 ? CursorShape.Block : s <= 4 ? CursorShape.Underline : CursorShape.Bar;
                Dirty(cur.Y);
                return;
            }
            if (intermediate == '!' && c == 'p') { SoftReset(); return; }
            if (intermediate == '$' && c == 'p')   // DECRQM: report a mode as not recognized or as its state
            {
                int mode = P0(0);
                int state = 0;
                if (prefix == '?') state = DecModeState(mode);
                Reply?.Invoke(prefix == '?' ? $"\x1b[?{mode};{state}$y" : $"\x1b[{mode};{state}$y");
            }
        }

        void ScrollUpRegion(int n)
        {
            // SU scrolls the region without putting lines into the scrollback when the region is not the whole screen
            ScrollUp(n);
        }

        void SetAnsiMode(int mode, bool on)
        {
            if (mode == 4) insertMode = on;
            else if (mode == 20) newLineMode = on;
        }

        int DecModeState(int mode)
        {
            bool? v = mode switch
            {
                1 => AppCursorKeys,
                5 => ReverseVideo,
                6 => cur.OriginMode,
                7 => autoWrap,
                25 => CursorVisible,
                1000 => Mouse == MouseTracking.Normal,
                1002 => Mouse == MouseTracking.ButtonEvent,
                1003 => Mouse == MouseTracking.AnyEvent,
                1004 => FocusEvents,
                1006 => MouseSgr,
                1049 => AltScreen,
                2004 => BracketedPaste,
                _ => null,
            };
            return v == null ? 0 : v.Value ? 1 : 2;
        }

        void SetDecMode(int mode, bool on)
        {
            switch (mode)
            {
                case 1: AppCursorKeys = on; break;
                case 5: if (ReverseVideo != on) { ReverseVideo = on; Invalidate(); } break;
                case 6: cur.OriginMode = on; MoveTo(0, 0); break;
                case 7: autoWrap = on; if (!on) cur.PendingWrap = false; break;
                case 9: Mouse = on ? MouseTracking.X10 : MouseTracking.None; break;
                case 25: CursorVisible = on; Dirty(cur.Y); break;
                case 47:
                case 1047:
                    SwitchScreen(on, clearAlt: mode == 1047 && on);
                    break;
                case 1048: if (on) SaveCursor(); else RestoreCursor(); break;
                case 1049:
                    if (on)
                    {
                        savedMain = cur;
                        SwitchScreen(true, clearAlt: true);
                    }
                    else
                    {
                        SwitchScreen(false, clearAlt: false);
                        cur = savedMain;
                        cur.X = Math.Min(cur.X, Cols - 1);
                        cur.Y = Math.Min(cur.Y, Rows - 1);
                    }
                    break;
                case 1000: Mouse = on ? MouseTracking.Normal : MouseTracking.None; break;
                case 1002: Mouse = on ? MouseTracking.ButtonEvent : MouseTracking.None; break;
                case 1003: Mouse = on ? MouseTracking.AnyEvent : MouseTracking.None; break;
                case 1004: FocusEvents = on; break;
                case 1006: MouseSgr = on; break;
                case 2004: BracketedPaste = on; break;
                // 9001 (win32-input-mode), which the pseudo console asks for, is not supported on
                // purpose: the keyboard is sent as VT sequences, which it then translates itself.
            }
        }

        void SwitchScreen(bool toAlt, bool clearAlt)
        {
            if (toAlt == AltScreen) return;
            if (toAlt)
            {
                if (clearAlt) foreach (var l in alt) { l.Clear(0, Cols, CellColor.Default); l.Wrapped = false; }
                screen = alt;
            }
            else screen = main;
            altActive = toAlt;
            ScrollOffset = 0;
            ClearSelection();
            Invalidate();
        }

        // ------------------------------------------------------------------ colors and styles

        void Sgr()
        {
            if (prmCount == 0) { cur.Attr = Attr.None; cur.Fg = cur.Bg = CellColor.Default; return; }
            for (int i = 0; i < prmCount; i++)
            {
                int p = prm[i];
                switch (p)
                {
                    case 0: cur.Attr = Attr.None; cur.Fg = cur.Bg = CellColor.Default; break;
                    case 1: cur.Attr |= Attr.Bold; break;
                    case 2: cur.Attr |= Attr.Faint; break;
                    case 3: cur.Attr |= Attr.Italic; break;
                    case 4:
                        // 4:0 is no underline, 4:x the kinds of underline
                        if (i + 1 < prmCount && prmSub[i + 1])
                        {
                            if (prm[i + 1] == 0) cur.Attr &= ~Attr.Underline; else cur.Attr |= Attr.Underline;
                            i++;
                        }
                        else cur.Attr |= Attr.Underline;
                        break;
                    case 5: case 6: cur.Attr |= Attr.Blink; break;
                    case 7: cur.Attr |= Attr.Inverse; break;
                    case 8: cur.Attr |= Attr.Invisible; break;
                    case 9: cur.Attr |= Attr.Strike; break;
                    case 21: cur.Attr |= Attr.Underline; break;
                    case 22: cur.Attr &= ~(Attr.Bold | Attr.Faint); break;
                    case 23: cur.Attr &= ~Attr.Italic; break;
                    case 24: cur.Attr &= ~Attr.Underline; break;
                    case 25: cur.Attr &= ~Attr.Blink; break;
                    case 27: cur.Attr &= ~Attr.Inverse; break;
                    case 28: cur.Attr &= ~Attr.Invisible; break;
                    case 29: cur.Attr &= ~Attr.Strike; break;
                    case 39: cur.Fg = CellColor.Default; break;
                    case 49: cur.Bg = CellColor.Default; break;
                    case 38:
                    case 48:
                    case 58:
                    {
                        uint color = ExtendedColor(ref i);
                        if (p == 38) cur.Fg = color;
                        else if (p == 48) cur.Bg = color;
                        break;
                    }
                    default:
                        if (p >= 30 && p <= 37) cur.Fg = CellColor.Palette(p - 30);
                        else if (p >= 40 && p <= 47) cur.Bg = CellColor.Palette(p - 40);
                        else if (p >= 90 && p <= 97) cur.Fg = CellColor.Palette(p - 90 + 8);
                        else if (p >= 100 && p <= 107) cur.Bg = CellColor.Palette(p - 100 + 8);
                        break;
                }
            }
        }

        /// <summary>38;5;n, 38;2;r;g;b and their forms with colons, 38:2::r:g:b among them.</summary>
        uint ExtendedColor(ref int i)
        {
            if (i + 1 >= prmCount) return CellColor.Default;
            bool colon = prmSub[i + 1];
            int kind = prm[i + 1];
            if (kind == 5)
            {
                if (i + 2 >= prmCount) { i = prmCount; return CellColor.Default; }
                int n = prm[i + 2];
                i += 2;
                return CellColor.Palette(n);
            }
            if (kind == 2)
            {
                int start = i + 2;
                // with colons there may be a color space id before the three values
                int count = 0;
                for (int j = start; j < prmCount && (!colon || prmSub[j]); j++) count++;
                if (colon && count >= 4) start++;
                if (start + 2 >= prmCount) { i = prmCount; return CellColor.Default; }
                uint c = CellColor.Rgb(prm[start], prm[start + 1], prm[start + 2]);
                i = start + 2;
                return c;
            }
            i++;
            return CellColor.Default;
        }

        // ------------------------------------------------------------------ operating system commands

        void OscDispatch(string s)
        {
            int semi = s.IndexOf(';');
            string code = semi < 0 ? s : s.Substring(0, semi);
            string arg = semi < 0 ? "" : s.Substring(semi + 1);
            switch (code)
            {
                case "0":
                case "2":
                    Title = arg;
                    TitleChanged?.Invoke(arg);
                    break;
                case "10":
                    if (arg == "?") Reply?.Invoke("\x1b]10;rgb:ffff/ffff/ffff\x1b\\");
                    break;
                case "11":
                    if (arg == "?") Reply?.Invoke("\x1b]11;rgb:0000/0000/0000\x1b\\");
                    break;
                case "4":
                {
                    // 4;n;? asks for a color of the palette
                    var parts = arg.Split(';');
                    for (int k = 0; k + 1 < parts.Length; k += 2)
                    {
                        if (parts[k + 1] == "?" && int.TryParse(parts[k], out int n) && n >= 0 && n < 256)
                        {
                            uint rgb = Palette.Xterm[n];
                            int r = (int)(rgb >> 16 & 0xFF), g = (int)(rgb >> 8 & 0xFF), b = (int)(rgb & 0xFF);
                            Reply?.Invoke($"\x1b]4;{n};rgb:{r:x2}{r:x2}/{g:x2}{g:x2}/{b:x2}{b:x2}\x1b\\");
                        }
                    }
                    break;
                }
            }
        }
    }
}
