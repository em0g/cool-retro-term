// The thread that draws a window: it owns the OpenGL context, draws when the text
// changes, and runs the time of the effects at the frame rate the settings give
// (upstream's TimeManager.qml: the effects move every effectsFrameSkip frames).
using System;
using System.Diagnostics;
using System.Drawing.Imaging;
using System.Threading;
using CoolRetroTerm.Native;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.Render
{
    internal sealed unsafe class RenderLoop : IDisposable
    {
        const double FrameRate = 60.0;

        readonly IntPtr hwnd;
        readonly Session session;
        readonly Thread thread;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly IntPtr timer;
        volatile bool stop;

        readonly object sizeGate = new object();
        int width, height;
        double dpi = 1.0;
        bool sizeChanged = true;
        volatile bool focused = true;
        volatile bool visible = true;

        volatile Geometry geometry;
        volatile string screenshotPath;
        Action<string> screenshotDone;

        public event Action<Exception> Failed;
        /// <summary>The grid has a new size (columns, rows).</summary>
        public event Action<int, int> GridChanged;
        public string RendererInfo { get; private set; }

        public RenderLoop(IntPtr hwnd, Session session)
        {
            this.hwnd = hwnd;
            this.session = session;
            timer = Kernel32.CreateWaitableTimerExW(IntPtr.Zero, null, Kernel32.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, Kernel32.TIMER_ALL_ACCESS);
            if (timer == IntPtr.Zero) timer = Kernel32.CreateWaitableTimerExW(IntPtr.Zero, null, 0, Kernel32.TIMER_ALL_ACCESS);
            thread = new Thread(Run) { IsBackground = true, Name = "render" };
        }

        public Geometry Geometry => geometry;
        public TextLayer Layer { get; } = new TextLayer();

        public void Start() => thread.Start();

        public void SetSize(int w, int h, double scale)
        {
            lock (sizeGate)
            {
                if (w == width && h == height && Math.Abs(scale - dpi) < 1e-6) return;
                width = w;
                height = h;
                dpi = scale;
                sizeChanged = true;
            }
            wake.Set();
        }

        public void SetFocused(bool f) { focused = f; wake.Set(); }
        public void SetVisible(bool v) { visible = v; wake.Set(); }
        public void Wake() => wake.Set();
        /// <summary>Draws the picture again even if nothing changed (the window was uncovered).</summary>
        public void Redraw() { redraw = true; wake.Set(); }
        volatile bool redraw;

        public void RequestScreenshot(string path, Action<string> done)
        {
            screenshotDone = done;
            screenshotPath = path;
            wake.Set();
        }

        /// <summary>The cell under a point of the window, through the curvature of the screen.</summary>
        public (int col, int row) CellAt(int x, int y)
        {
            var g = geometry;
            if (g == null) return (0, 0);
            var (vx, vy) = g.WindowToVirtual(x, y);
            return Layer.CellAt(vx, vy);
        }

        /// <summary>The cell under a point of the window, not clamped to the grid: rows above it are negative.</summary>
        public (int col, int row) CellAtUnclamped(int x, int y)
        {
            var g = geometry;
            var glyphs = Layer.Glyphs;
            if (g == null || glyphs == null) return (0, 0);
            var (vx, vy) = g.WindowToVirtual(x, y);
            return ((int)Math.Floor((vx - Layer.Margin) / glyphs.CellW), (int)Math.Floor((vy - Layer.Margin) / glyphs.CellH));
        }

        void Run()
        {
            IntPtr dc = User32.GetDC(hwnd);
            IntPtr ctx = IntPtr.Zero;
            CrtRenderer crt = null;
            GlyphRenderer glyphs = null;
            try
            {
                ctx = Wgl.Create(dc);
                Wgl.SwapInterval(1);
                crt = new CrtRenderer();
                RendererInfo = crt.Info;
                Log.Debug("OpenGL: " + crt.Info);

                var clock = Stopwatch.StartNew();
                long settingsVersion = -1;
                SettingsSnapshot snap = null;
                Geometry geo = null;
                int cols = 0, rows = 0;
                double nextTick = 0, nextBlink = 0, overlayUntil = 0;
                bool blinkOn = true;
                bool first = true;
                IntPtr* handles = stackalloc IntPtr[2];
                handles[0] = wake.SafeWaitHandle.DangerousGetHandle();
                handles[1] = timer;

                while (!stop)
                {
                    double now = clock.Elapsed.TotalSeconds;

                    // the settings
                    bool settingsChanged = false;
                    long v = AppSettings.Current.Version;
                    if (v != settingsVersion)
                    {
                        var old = snap;
                        snap = AppSettings.Current.Snapshot();
                        settingsVersion = v;
                        settingsChanged = true;
                        if (old != null && (old.Profile.BurnIn != snap.Profile.BurnIn || old.Profile.Rasterization != snap.Profile.Rasterization ||
                                            old.Profile.FontName != snap.Profile.FontName || old.BurnInQuality != snap.BurnInQuality))
                            crt.ClearBurnIn();   // BurnInEffect.restartBlurSource
                    }

                    // the size and the layout
                    int w, h;
                    double scale;
                    bool resized;
                    lock (sizeGate)
                    {
                        w = width; h = height; scale = dpi;
                        resized = sizeChanged;
                        sizeChanged = false;
                    }
                    bool canDraw = w > 0 && h > 0 && visible;
                    bool forceText = false;
                    if (canDraw && (resized || settingsChanged || geo == null))
                    {
                        var g = Geometry.Compute(w, h, scale, snap);
                        if (glyphs == null || !g.SameFont(geo))
                        {
                            glyphs?.Dispose();
                            glyphs = new GlyphRenderer(g.Font, g.PixelSize, g.LineSpacing);
                        }
                        if (geo == null || !g.SameLayout(geo) || Layer.Glyphs != glyphs)
                        {
                            Layer.Configure(glyphs, g.VirtualW, g.VirtualH, g.Margin);
                            forceText = true;
                        }
                        crt.Configure(g, snap);
                        Log.Debug($"Layout: window {w}x{h} at {scale:0.##}, font {g.Font.Name} {g.PixelSize}px, cell {glyphs.CellW}x{glyphs.CellH}, " +
                                  $"virtual {g.VirtualW}x{g.VirtualH}, scaling {g.ScreenScaling:0.###}, grid {Layer.Cols}x{Layer.Rows}");
                        geo = g;
                        geometry = g;
                        if (Layer.Cols != cols || Layer.Rows != rows)
                        {
                            bool wasSet = cols > 0;
                            cols = Layer.Cols;
                            rows = Layer.Rows;
                            session.Resize(cols, rows);
                            GridChanged?.Invoke(cols, rows);
                            if (wasSet && snap.ShowTerminalSize)
                            {
                                Layer.SetOverlay($"{cols}x{rows}");
                                overlayUntil = now + 1.0;
                            }
                        }
                    }

                    if (!canDraw || geo == null)
                    {
                        Kernel32.WaitForSingleObject(handles[0], 250);
                        continue;
                    }

                    // the time of the effects
                    var p = snap.Profile;
                    double tick = Math.Max(1, snap.EffectsFrameSkip) / FrameRate;
                    bool moving = p.StaticNoise > 0 || p.Flickering > 0 || p.Jitter > 0 || p.HorizontalSync > 0 || p.GlowingLine > 0;
                    bool fading = p.BurnIn > 0 && now < crt.BurnInSettledAt + tick * 2;
                    bool animated = moving || fading;
                    double time = Math.Floor(now / tick) * tick;
                    bool timeTick = false;
                    if (animated && now >= nextTick)
                    {
                        timeTick = true;
                        nextTick = time + tick;
                    }

                    // blinking
                    if (now >= nextBlink)
                    {
                        blinkOn = !blinkOn;
                        nextBlink = now + 0.5;
                    }
                    Layer.Focused = focused;
                    Layer.CursorBlinkOn = !p.BlinkingCursor || blinkOn;
                    Layer.SetBlink(blinkOn);
                    if (overlayUntil > 0 && now >= overlayUntil)
                    {
                        Layer.SetOverlay(null);
                        overlayUntil = 0;
                    }

                    // the text
                    bool textChanged;
                    lock (session.Terminal.Lock) textChanged = Layer.Update(session.Terminal, forceText);
                    if (textChanged && Layer.TakeDirty(out int top, out int bottom)) crt.Upload(Layer, top, bottom);

                    bool forced = redraw;
                    redraw = false;
                    bool draw = textChanged || timeTick || settingsChanged || resized || first || forced || screenshotPath != null;
                    if (draw)
                    {
                        if (settingsChanged) crt.SettingsChanged();
                        crt.Render(time, textChanged || first);
                        string shot = screenshotPath;
                        if (shot != null)
                        {
                            screenshotPath = null;
                            try
                            {
                                using var bmp = crt.ReadBack();
                                bmp.Save(shot, ImageFormat.Png);
                            }
                            catch (Exception e) { Log.Write("screenshot: " + e.Message); }
                            screenshotDone?.Invoke(shot);
                        }
                        Gdi32.SwapBuffers(dc);
                        first = false;
                    }

                    // sleep until something happens or the next frame of the effects
                    double next = double.MaxValue;
                    if (animated) next = Math.Min(next, nextTick);
                    next = Math.Min(next, nextBlink);
                    if (overlayUntil > 0) next = Math.Min(next, overlayUntil);
                    double wait = next - clock.Elapsed.TotalSeconds;
                    if (wait > 0)
                    {
                        long due = -(long)(wait * 10_000_000);   // relative, in 100 ns
                        Kernel32.SetWaitableTimer(timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false);
                        Kernel32.WaitForMultipleObjects(2, handles, false, Kernel32.INFINITE);
                    }
                }
            }
            catch (Exception e)
            {
                Log.Write("render: " + e);
                Failed?.Invoke(e);
            }
            finally
            {
                glyphs?.Dispose();
                crt?.Dispose();
                Wgl.Destroy(ctx);
                User32.ReleaseDC(hwnd, dc);
            }
        }

        public void Dispose()
        {
            stop = true;
            wake.Set();
            if (thread.IsAlive) thread.Join(2000);
            if (timer != IntPtr.Zero) Kernel32.CloseHandle(timer);
        }
    }
}
