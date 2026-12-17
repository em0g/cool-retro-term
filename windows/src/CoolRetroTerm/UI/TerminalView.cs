// One terminal: the window the picture tube is drawn into, the program running in it,
// and the keyboard and mouse (upstream's TerminalContainer with its PreprocessedTerminal).
using System;
using System.Drawing;
using System.Windows.Forms;
using CoolRetroTerm.Emulation;
using CoolRetroTerm.Native;
using CoolRetroTerm.Render;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.UI
{
    internal enum AppCommand { NewWindow, NewTab, CloseTab, Quit, Fullscreen, ZoomIn, ZoomOut, Settings, SelectTab }

    internal sealed class TerminalView : Control
    {
        readonly Session session;
        readonly string commandLine, workingDirectory;
        RenderLoop loop;
        bool started;
        char pendingHighSurrogate;

        // the mouse
        int clickCount;
        long lastClickTicks;
        Point lastClickPos;
        bool selecting, selectionPending;
        long anchorRow;
        int anchorCol;
        SelectionUnit selectUnit;
        Point lastMouse;
        MouseButtons reportedButtons;
        (int col, int row) lastReportedCell = (-1, -1);
        int wheelRemainder;
        readonly Timer autoScroll = new Timer { Interval = 50 };
        long lastBell;

        public string Title { get; private set; } = "";
        public bool IsFinished { get; private set; }
        /// <summary>Keep the terminal when its program ends (the screenshot test).</summary>
        public bool KeepOnExit;

        public event Action<TerminalView> TitleChanged;
        public event Action<TerminalView> Finished;
        public event Action<TerminalView, Point> MenuRequested;
        public event Action<TerminalView> Started;
        /// <summary>A shortcut of the application; returns false if it does not apply, and the key goes to the program.</summary>
        public Func<AppCommand, int, bool> Command;

        public Session Session => session;
        public RenderLoop Loop => loop;

        public TerminalView(string commandLine, string workingDirectory)
        {
            this.commandLine = commandLine;
            this.workingDirectory = workingDirectory;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.StandardDoubleClick, false);
            TabStop = true;
            BackColor = Color.Black;
            Cursor = Cursors.IBeam;

            session = new Session(80, 24);
            session.Output += () => loop?.Wake();
            session.TitleChanged += t => Post(() => { Title = (t ?? "").Trim(); TitleChanged?.Invoke(this); });
            session.Finished += code => Post(() =>
            {
                IsFinished = true;
                Log.Debug($"The program ended with {code}");
                if (!KeepOnExit) Finished?.Invoke(this);
            });
            session.Terminal.Bell = OnBell;
            AppSettings.Current.Changed += OnSettingsChanged;
            autoScroll.Tick += (s, e) => AutoScrollTick();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x0020;   // CS_OWNDC: OpenGL keeps the device context
                return cp;
            }
        }

        void Post(Action a)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(a);
            }
            catch (InvalidOperationException) { }
        }

        void OnSettingsChanged() => loop?.Wake();

        double Dpi => IsHandleCreated ? User32.GetDpiForWindow(Handle) / 96.0 : DeviceDpi / 96.0;

        // ------------------------------------------------------------------ the window

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            loop = new RenderLoop(Handle, session);
            loop.GridChanged += (c, r) => Post(StartSession);
            loop.Failed += ex => Post(() => RenderFailed(ex));
            loop.SetSize(ClientSize.Width, ClientSize.Height, Dpi);
            loop.SetVisible(Visible);
            loop.SetFocused(Focused);
            loop.Start();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            loop?.Dispose();
            loop = null;
            base.OnHandleDestroyed(e);
        }

        void RenderFailed(Exception ex)
        {
            MessageBox.Show(FindForm(),
                "cool-retro-term needs OpenGL 3.3 to draw its screen, and it could not be started:\n\n" + ex.Message,
                "cool-retro-term", MessageBoxButtons.OK, MessageBoxIcon.Error);
            FindForm()?.Close();
        }

        void StartSession()
        {
            if (started || IsDisposed) return;
            started = true;
            try
            {
                session.Start(commandLine, workingDirectory);
                Log.Debug("Started: " + commandLine);
                Started?.Invoke(this);
            }
            catch (Exception ex)
            {
                Log.Write("Could not start " + commandLine + ": " + ex.Message);
                lock (session.Terminal.Lock)
                    session.Terminal.Feed("\x1b[1mcool-retro-term:\x1b[0m could not start\r\n  " + commandLine + "\r\n  " + ex.Message + "\r\n");
                loop?.Wake();
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            loop?.SetSize(ClientSize.Width, ClientSize.Height, Dpi);
        }

        protected override void OnDpiChangedAfterParent(EventArgs e)
        {
            base.OnDpiChangedAfterParent(e);
            loop?.SetSize(ClientSize.Width, ClientSize.Height, Dpi);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (loop == null) return;
            loop.SetVisible(Visible);
            if (Visible)
            {
                loop.SetSize(ClientSize.Width, ClientSize.Height, Dpi);
                loop.Redraw();
            }
        }

        protected override void OnPaint(PaintEventArgs e) => loop?.Redraw();
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            loop?.SetFocused(true);
            if (session.Terminal.FocusEvents) session.Write("\x1b[I");
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            loop?.SetFocused(false);
            if (session.Terminal.FocusEvents) session.Write("\x1b[O");
        }

        public void RequestScreenshot(string path, Action<string> done) => loop?.RequestScreenshot(path, done);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                AppSettings.Current.Changed -= OnSettingsChanged;
                autoScroll.Dispose();
                loop?.Dispose();
                loop = null;
                session.Dispose();
            }
            base.Dispose(disposing);
        }

        void OnBell()
        {
            long now = Environment.TickCount64;
            if (now - lastBell < 300) return;
            lastBell = now;
            User32.MessageBeep(0);
        }

        // ------------------------------------------------------------------ the keyboard

        public override bool PreProcessMessage(ref Message msg)
        {
            // every key goes to the terminal: WndProc sees it before WinForms makes it a dialog key
            switch (msg.Msg)
            {
                case User32.WM_KEYDOWN: case User32.WM_SYSKEYDOWN: case User32.WM_KEYUP: case User32.WM_SYSKEYUP:
                case User32.WM_CHAR: case User32.WM_SYSCHAR:
                    return false;
            }
            return base.PreProcessMessage(ref msg);
        }

        protected override bool IsInputKey(Keys keyData) => true;
        protected override bool IsInputChar(char charCode) => true;

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case User32.WM_GETDLGCODE:
                    m.Result = (IntPtr)(User32.DLGC_WANTALLKEYS | User32.DLGC_WANTCHARS | User32.DLGC_WANTARROWS | User32.DLGC_WANTTAB);
                    return;
                case User32.WM_KEYDOWN:
                case User32.WM_SYSKEYDOWN:
                    if (HandleKeyDown((Keys)(int)(long)m.WParam, m.Msg == User32.WM_SYSKEYDOWN)) DropChars();
                    return;
                case User32.WM_KEYUP:
                case User32.WM_SYSKEYUP:
                    return;   // no menu mode when Alt or F10 is released
                case User32.WM_CHAR:
                    HandleChar((char)(long)m.WParam, false);
                    return;
                case User32.WM_SYSCHAR:
                    {
                        char c = (char)(long)m.WParam;
                        if (c == ' ')
                        {
                            // Alt+Space opens the window menu, as everywhere on Windows
                            var form = FindForm();
                            if (form != null) User32.SendMessageW(form.Handle, User32.WM_SYSCOMMAND, (IntPtr)User32.SC_KEYMENU, (IntPtr)' ');
                            return;
                        }
                        HandleChar(c, true);
                        return;
                    }
            }
            base.WndProc(ref m);
        }

        /// <summary>Takes the characters that TranslateMessage made of a key that was already handled.</summary>
        void DropChars()
        {
            while (User32.PeekMessageW(out _, Handle, User32.WM_CHAR, User32.WM_DEADCHAR, User32.PM_REMOVE)) { }
            while (User32.PeekMessageW(out _, Handle, User32.WM_SYSCHAR, User32.WM_SYSDEADCHAR, User32.PM_REMOVE)) { }
        }

        static bool Down(Keys k) => (User32.GetKeyState((int)k) & 0x8000) != 0;

        bool HandleKeyDown(Keys key, bool sys)
        {
            bool shift = Down(Keys.ShiftKey), ctrl = Down(Keys.ControlKey), alt = Down(Keys.Menu);
            var t = session.Terminal;

            if (key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu || key == Keys.LWin || key == Keys.RWin) return false;

            // the shortcuts of the application (upstream's TerminalWindow actions)
            if (ctrl && shift && !alt)
            {
                switch (key)
                {
                    case Keys.C: Copy(); return true;
                    case Keys.V: Paste(); return true;
                    case Keys.N: return Run(AppCommand.NewWindow);
                    case Keys.T: return Run(AppCommand.NewTab);
                    case Keys.W: return Run(AppCommand.CloseTab);
                    case Keys.Q: return Run(AppCommand.Quit);
                    case Keys.Oemcomma: return Run(AppCommand.Settings);
                }
            }
            if (ctrl && !shift && !alt && key == Keys.Insert) { Copy(); return true; }
            if (shift && !ctrl && !alt && key == Keys.Insert) { Paste(); return true; }
            if ((key == Keys.F11 && !ctrl && !alt && !shift) || (key == Keys.Return && alt && !ctrl && !shift))
                return Run(AppCommand.Fullscreen);
            if (ctrl && !alt && (key == Keys.Oemplus || key == Keys.Add)) return Run(AppCommand.ZoomIn);
            if (ctrl && !alt && (key == Keys.OemMinus || key == Keys.Subtract)) return Run(AppCommand.ZoomOut);
            if (alt && !ctrl && !shift && key >= Keys.D1 && key <= Keys.D9 && Run(AppCommand.SelectTab, key - Keys.D1)) return true;
            if (alt && !ctrl && !shift && key == Keys.F4)
            {
                FindForm()?.Close();
                return true;
            }

            // the scrollback (Konsole's default keys)
            if (shift && !ctrl && !alt && !t.AltScreen)
            {
                int page = Math.Max(1, t.Rows / 2);
                switch (key)
                {
                    case Keys.PageUp: ScrollView(page); return true;
                    case Keys.PageDown: ScrollView(-page); return true;
                    case Keys.Up: ScrollView(1); return true;
                    case Keys.Down: ScrollView(-1); return true;
                    case Keys.Home: ScrollView(int.MaxValue / 2); return true;
                    case Keys.End: ScrollView(-int.MaxValue / 2); return true;
                }
            }

            string seq = KeyEncoder.Encode(key, shift, alt, ctrl, t.AppCursorKeys);
            if (seq != null)
            {
                Send(seq);
                return true;
            }
            return false;
        }

        bool Run(AppCommand c, int arg = 0) => Command != null && Command(c, arg);

        void HandleChar(char c, bool alt)
        {
            if (char.IsHighSurrogate(c)) { pendingHighSurrogate = c; return; }
            string s;
            if (char.IsLowSurrogate(c) && pendingHighSurrogate != 0)
                s = new string(new[] { pendingHighSurrogate, c });
            else
                s = c.ToString();
            pendingHighSurrogate = '\0';
            if (c == '\b') s = "\x7f";              // Backspace when it reaches here as a character
            Send(alt ? "\x1b" + s : s);
        }

        /// <summary>Input typed by the user: the view goes back to the bottom.</summary>
        void Send(string text)
        {
            lock (session.Terminal.Lock) session.Terminal.ScrollViewToBottom();
            session.Write(text);
            loop?.Wake();
        }

        void ScrollView(int lines)
        {
            lock (session.Terminal.Lock) session.Terminal.ScrollView(lines);
            loop?.Wake();
        }

        // ------------------------------------------------------------------ the clipboard

        public bool HasSelection
        {
            get { lock (session.Terminal.Lock) return session.Terminal.HasSelection; }
        }

        public void Copy()
        {
            string text;
            lock (session.Terminal.Lock) text = session.Terminal.HasSelection ? session.Terminal.SelectedText() : "";
            if (text.Length == 0) return;
            try { Clipboard.SetText(text); } catch (Exception e) { Log.Write("copy: " + e.Message); }
        }

        public void Paste()
        {
            string text;
            try { text = Clipboard.ContainsText() ? Clipboard.GetText() : null; }
            catch (Exception e) { Log.Write("paste: " + e.Message); return; }
            if (string.IsNullOrEmpty(text)) return;
            text = text.Replace("\r\n", "\r").Replace('\n', '\r');
            if (session.Terminal.BracketedPaste)
                text = "\x1b[200~" + text.Replace("\x1b", "") + "\x1b[201~";
            Send(text);
        }

        public void SelectAll()
        {
            lock (session.Terminal.Lock) session.Terminal.SelectAll();
            loop?.Wake();
        }

        // ------------------------------------------------------------------ the mouse

        bool Reporting(Keys modifiers) => session.Terminal.Mouse != MouseTracking.None && (modifiers & Keys.Shift) == 0;

        static MouseButton ToButton(MouseButtons b) => b switch
        {
            MouseButtons.Left => MouseButton.Left,
            MouseButtons.Middle => MouseButton.Middle,
            MouseButtons.Right => MouseButton.Right,
            _ => MouseButton.None,
        };

        void Report(MouseButton button, MouseAction action, int col, int row)
        {
            var mods = ModifierKeys;
            string s = session.Terminal.EncodeMouse(button, action, col, row,
                (mods & Keys.Shift) != 0, (mods & Keys.Alt) != 0, (mods & Keys.Control) != 0, reportedButtons != MouseButtons.None);
            if (s != null) session.Write(s);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Focused) Focus();
            if (loop == null) return;
            var (col, row) = loop.CellAt(e.X, e.Y);

            if (Reporting(ModifierKeys) && ToButton(e.Button) != MouseButton.None)
            {
                reportedButtons |= e.Button;
                Capture = true;
                Report(ToButton(e.Button), MouseAction.Press, col, row);
                lastReportedCell = (col, row);
                return;
            }

            switch (e.Button)
            {
                case MouseButtons.Left:
                    LeftDown(e.Location, col, row);
                    break;
                case MouseButtons.Middle:
                    Paste();
                    break;
                case MouseButtons.Right:
                    MenuRequested?.Invoke(this, e.Location);
                    break;
            }
        }

        void LeftDown(Point p, int col, int row)
        {
            long now = Environment.TickCount64;
            var size = SystemInformation.DoubleClickSize;
            if (now - lastClickTicks <= User32.GetDoubleClickTime() &&
                Math.Abs(p.X - lastClickPos.X) <= size.Width && Math.Abs(p.Y - lastClickPos.Y) <= size.Height)
                clickCount = clickCount % 3 + 1;
            else
                clickCount = 1;
            lastClickTicks = now;
            lastClickPos = p;
            Capture = true;

            var t = session.Terminal;
            lock (t.Lock)
            {
                long abs = t.AbsoluteRow(row);
                if (clickCount == 1 && (ModifierKeys & Keys.Shift) != 0 && t.HasSelection)
                {
                    t.ExtendSelection(abs, col);
                    selecting = true;
                    selectionPending = false;
                }
                else if (clickCount == 1)
                {
                    t.ClearSelection();
                    anchorRow = abs;
                    anchorCol = col;
                    selectUnit = SelectionUnit.Char;
                    selecting = true;
                    selectionPending = true;     // a click alone selects nothing
                }
                else
                {
                    selectUnit = clickCount == 2 ? SelectionUnit.Word : SelectionUnit.Line;
                    t.StartSelection(abs, col, selectUnit);
                    selecting = true;
                    selectionPending = false;
                }
            }
            loop.Wake();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            lastMouse = e.Location;
            if (loop == null) return;

            if (reportedButtons != MouseButtons.None || (Reporting(ModifierKeys) && session.Terminal.Mouse == MouseTracking.AnyEvent))
            {
                var cell = loop.CellAt(e.X, e.Y);
                if (cell == lastReportedCell) return;
                lastReportedCell = cell;
                var b = reportedButtons.HasFlag(MouseButtons.Left) ? MouseButton.Left :
                        reportedButtons.HasFlag(MouseButtons.Middle) ? MouseButton.Middle :
                        reportedButtons.HasFlag(MouseButtons.Right) ? MouseButton.Right : MouseButton.None;
                Report(b, MouseAction.Move, cell.col, cell.row);
                return;
            }

            if (selecting)
            {
                ExtendTo(e.Location);
                var (_, row) = loop.CellAtUnclamped(e.X, e.Y);
                autoScroll.Enabled = row < 0 || row >= session.Terminal.Rows;
            }
        }

        void ExtendTo(Point p)
        {
            var (col, row) = loop.CellAtUnclamped(p.X, p.Y);
            var t = session.Terminal;
            lock (t.Lock)
            {
                int r = Math.Clamp(row, 0, t.Rows - 1);
                int c = row < 0 ? 0 : row >= t.Rows ? t.Cols - 1 : Math.Clamp(col, 0, t.Cols - 1);
                long abs = t.AbsoluteRow(r);
                if (selectionPending)
                {
                    if (abs == anchorRow && c == anchorCol) return;
                    t.StartSelection(anchorRow, anchorCol, selectUnit);
                    selectionPending = false;
                }
                t.ExtendSelection(abs, c);
            }
            loop.Wake();
        }

        void AutoScrollTick()
        {
            if (!selecting || loop == null) { autoScroll.Enabled = false; return; }
            var (_, row) = loop.CellAtUnclamped(lastMouse.X, lastMouse.Y);
            if (row < 0) ScrollView(1);
            else if (row >= session.Terminal.Rows) ScrollView(-1);
            else { autoScroll.Enabled = false; return; }
            ExtendTo(lastMouse);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (loop == null) return;
            if ((reportedButtons & e.Button) != 0)
            {
                reportedButtons &= ~e.Button;
                var (col, row) = loop.CellAt(e.X, e.Y);
                Report(ToButton(e.Button), MouseAction.Release, col, row);
                if (reportedButtons == MouseButtons.None) Capture = false;
                return;
            }
            if (e.Button == MouseButtons.Left)
            {
                selecting = false;
                selectionPending = false;
                autoScroll.Enabled = false;
                Capture = false;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (loop == null) return;
            wheelRemainder += e.Delta;
            int notches = wheelRemainder / 120;
            if (notches == 0) return;
            wheelRemainder -= notches * 120;

            var mods = ModifierKeys;
            if ((mods & Keys.Control) != 0)
            {
                Run(notches > 0 ? AppCommand.ZoomIn : AppCommand.ZoomOut);
                return;
            }
            var t = session.Terminal;
            if (Reporting(mods))
            {
                var (col, row) = loop.CellAt(e.X, e.Y);
                for (int i = 0; i < Math.Abs(notches); i++)
                    Report(notches > 0 ? MouseButton.WheelUp : MouseButton.WheelDown, MouseAction.Press, col, row);
                return;
            }
            if (t.AltScreen)
            {
                // programs on the alternate screen get arrow keys, as Konsole sends them
                string key = KeyEncoder.Encode(notches > 0 ? Keys.Up : Keys.Down, false, false, false, t.AppCursorKeys);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < Math.Abs(notches) * 3; i++) sb.Append(key);
                session.Write(sb.ToString());
                return;
            }
            ScrollView(notches * 3);
        }
    }
}
