// The picture of the terminal before the picture tube: the cells drawn into an RGBA image
// at the virtual resolution, with the margins around them transparent. This is what
// upstream's QMLTermWidget paints and its ShaderEffectSource "kterminalSource" holds.
using System;
using CoolRetroTerm.Emulation;

namespace CoolRetroTerm.Render
{
    internal sealed class TextLayer
    {
        public int Width, Height;          // the virtual resolution
        public int Margin;                 // virtual pixels around the cells
        public int Cols, Rows;
        public byte[] Pixels = Array.Empty<byte>();   // RGBA, the top row first

        GlyphRenderer glyphs;
        int dirtyTop, dirtyBottom;         // rows of pixels to upload, bottom excluded

        // what is shown, so that only what changed is drawn again
        int lastCursorX = -1, lastCursorY = -1;
        bool lastCursorOn;
        bool[] rowBlinks = Array.Empty<bool>();

        public bool Focused = true;
        public bool BlinkOn = true;            // the phase of blinking text and cursor
        public bool CursorBlinkOn = true;
        public string Overlay;                 // the size shown while the window is resized

        public GlyphRenderer Glyphs => glyphs;

        public void Configure(GlyphRenderer g, int width, int height, int margin)
        {
            glyphs = g;
            Width = Math.Max(1, width);
            Height = Math.Max(1, height);
            Margin = Math.Max(0, margin);
            Cols = Math.Max(2, (Width - 2 * Margin) / g.CellW);
            Rows = Math.Max(1, (Height - 2 * Margin) / g.CellH);
            Pixels = new byte[Width * Height * 4];
            rowBlinks = new bool[Rows];
            lastCursorX = lastCursorY = -1;
            dirtyTop = 0;
            dirtyBottom = Height;
        }

        /// <summary>The rows of pixels that changed since the last call; false if none did.</summary>
        public bool TakeDirty(out int top, out int bottom)
        {
            top = dirtyTop;
            bottom = dirtyBottom;
            dirtyTop = Height;
            dirtyBottom = 0;
            return bottom > top;
        }

        void MarkPixels(int y0, int y1)
        {
            dirtyTop = Math.Min(dirtyTop, Math.Max(0, y0));
            dirtyBottom = Math.Max(dirtyBottom, Math.Min(Height, y1));
        }

        /// <summary>Draws what changed in the terminal. Called with the terminal's lock held.</summary>
        public bool Update(Terminal t, bool force)
        {
            if (glyphs == null) return false;
            bool all = force || t.AllDirty || overlayChanged;
            int rows = Math.Min(Rows, t.Rows);

            bool cursorOn = t.CursorVisible && t.ScrollOffset == 0 && (!Focused || CursorBlinkOn);
            int cx = t.CursorX, cy = t.CursorY + t.ScrollOffset;
            bool cursorMoved = cx != lastCursorX || cy != lastCursorY || cursorOn != lastCursorOn;

            if (all)
            {
                ClearAll();
                for (int y = 0; y < rows; y++) DrawRow(t, y, cursorOn, cx, cy);
                DrawExtras(t);
            }
            else
            {
                bool any = false;
                for (int y = 0; y < rows; y++)
                {
                    int termRow = y - t.ScrollOffset;
                    bool dirty = termRow >= 0 && termRow < t.Rows && t.RowDirty[termRow];
                    if (cursorMoved && (y == cy || y == lastCursorY)) dirty = true;
                    if (rowBlinks[y] && blinkChanged) dirty = true;
                    if (dirty) { DrawRow(t, y, cursorOn, cx, cy); any = true; }
                }
                if (!any && !cursorMoved && !overlayChanged) { blinkChanged = false; return false; }
                // rows drawn again cover the size box and the scrollbar, which go on top again
                if (overlayChanged || (any && (Overlay != null || t.ScrollOffset > 0))) DrawExtras(t);
            }

            Array.Clear(t.RowDirty);
            t.AllDirty = false;
            lastCursorX = cx;
            lastCursorY = cy;
            lastCursorOn = cursorOn;
            blinkChanged = false;
            overlayChanged = false;
            return true;
        }

        bool blinkChanged, overlayChanged;

        public void SetBlink(bool on)
        {
            if (BlinkOn != on) { BlinkOn = on; blinkChanged = true; }
        }

        public void SetOverlay(string text)
        {
            if (Overlay != text) { Overlay = text; overlayChanged = true; }
        }

        void ClearAll()
        {
            Array.Clear(Pixels);
            // the area of the terminal, out to the margins, has the background color
            uint bg = Palette.DefaultBackground;
            FillRect(Margin, Margin, Width - Margin, Height - Margin, bg);
            MarkPixels(0, Height);
        }

        void FillRect(int x0, int y0, int x1, int y1, uint rgb)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
            x1 = Math.Min(Width, x1); y1 = Math.Min(Height, y1);
            if (x1 <= x0 || y1 <= y0) return;
            byte r = (byte)(rgb >> 16), g = (byte)(rgb >> 8), b = (byte)rgb;
            var px = Pixels;
            for (int y = y0; y < y1; y++)
            {
                int o = (y * Width + x0) * 4;
                for (int x = x0; x < x1; x++, o += 4)
                {
                    px[o] = r; px[o + 1] = g; px[o + 2] = b; px[o + 3] = 255;
                }
            }
        }

        void DrawRow(Terminal t, int y, bool cursorOn, int cx, int cy)
        {
            int cw = glyphs.CellW, ch = glyphs.CellH;
            int py = Margin + y * ch;
            var line = t.ViewLine(y);
            long abs = t.AbsoluteRow(y);
            bool sel = t.SelectionBounds(out long r0, out int c0, out long r1, out int c1);
            bool reverse = t.ReverseVideo;
            bool blinks = false;

            // the row's whole width, out to the right margin, in the default background
            FillRect(Margin, py, Width - Margin, py + ch, reverse ? Palette.DefaultForeground : Palette.DefaultBackground);

            for (int x = 0; x < Cols; x++)
            {
                Cell c = line != null && x < line.Cells.Length && x < t.Cols ? line.Cells[x] : Cell.Blank(CellColor.Default);
                if ((c.Attr & Attr.WideTail) != 0) continue;
                int width = (c.Attr & Attr.WideHead) != 0 && x + 1 < Cols ? 2 : 1;
                bool bold = (c.Attr & Attr.Bold) != 0;
                uint fg = Palette.Resolve(c.Fg, true, bold);
                uint bg = Palette.Resolve(c.Bg, false, false);
                if (reverse)
                {
                    if (CellColor.IsDefault(c.Fg)) fg = Palette.DefaultBackground;
                    if (CellColor.IsDefault(c.Bg)) bg = Palette.DefaultForeground;
                }
                bool inverse = (c.Attr & Attr.Inverse) != 0;
                if (sel && t.IsSelected(abs, x, r0, c0, r1, c1)) inverse = !inverse;
                bool isCursor = cursorOn && y == cy && x == cx;
                if (isCursor && Focused && CursorShapeIsBlock(t)) inverse = !inverse;
                if (inverse) (fg, bg) = (bg, fg);
                if ((c.Attr & Attr.Faint) != 0) fg = Dim(fg);

                int px = Margin + x * cw;
                int pw = cw * width;
                if (bg != (reverse ? Palette.DefaultForeground : Palette.DefaultBackground) || inverse)
                    FillRect(px, py, px + pw, py + ch, bg);

                bool hidden = (c.Attr & Attr.Invisible) != 0;
                if ((c.Attr & Attr.Blink) != 0)
                {
                    blinks = true;
                    if (!BlinkOn) hidden = true;
                }
                if (!hidden && c.Ch > ' ')
                {
                    var mask = glyphs.Get(c.Ch, bold, (c.Attr & Attr.Italic) != 0, width);
                    if (mask.Length > 0) Blend(mask, px, py, pw, ch, fg, bg);
                }
                if (!hidden && (c.Attr & Attr.Underline) != 0)
                {
                    int uy = Math.Min(py + ch - 1, py + glyphs.Ascent + 1);
                    FillRect(px, uy, px + pw, uy + Math.Max(1, ch / 16), fg);
                }
                if (!hidden && (c.Attr & Attr.Strike) != 0)
                {
                    int sy = py + glyphs.Ascent * 2 / 3;
                    FillRect(px, sy, px + pw, sy + Math.Max(1, ch / 16), fg);
                }

                if (isCursor && !(Focused && CursorShapeIsBlock(t)))
                    DrawCursorOutline(t, px, py, pw, ch, fg);
            }
            if (y < rowBlinks.Length) rowBlinks[y] = blinks || (cursorOn && y == cy && Focused);
            MarkPixels(py, py + ch);
        }

        static bool CursorShapeIsBlock(Terminal t) => t.CursorShape == CursorShape.Block;

        void DrawCursorOutline(Terminal t, int px, int py, int pw, int ch, uint color)
        {
            int thick = Math.Max(1, glyphs.CellW / 8);
            if (Focused && t.CursorShape == CursorShape.Underline)
            {
                FillRect(px, py + ch - thick * 2, px + pw, py + ch, color);
                return;
            }
            if (Focused && t.CursorShape == CursorShape.Bar)
            {
                FillRect(px, py, px + thick * 2, py + ch, color);
                return;
            }
            // a hollow block when the window is not in front
            FillRect(px, py, px + pw, py + thick, color);
            FillRect(px, py + ch - thick, px + pw, py + ch, color);
            FillRect(px, py, px + thick, py + ch, color);
            FillRect(px + pw - thick, py, px + pw, py + ch, color);
        }

        static uint Dim(uint c) => (c >> 1) & 0x7F7F7F;

        void Blend(byte[] mask, int px, int py, int w, int h, uint fg, uint bg)
        {
            int fr = (int)(fg >> 16 & 0xFF), fgg = (int)(fg >> 8 & 0xFF), fb = (int)(fg & 0xFF);
            int br = (int)(bg >> 16 & 0xFF), bgg = (int)(bg >> 8 & 0xFF), bb = (int)(bg & 0xFF);
            var p = Pixels;
            for (int y = 0; y < h; y++)
            {
                int ty = py + y;
                if (ty < 0 || ty >= Height) continue;
                int mo = y * w;
                int o = (ty * Width + px) * 4;
                for (int x = 0; x < w; x++, o += 4)
                {
                    int a = mask[mo + x];
                    if (a == 0) continue;
                    if (px + x >= Width - Margin) break;
                    if (a == 255)
                    {
                        p[o] = (byte)fr; p[o + 1] = (byte)fgg; p[o + 2] = (byte)fb;
                    }
                    else
                    {
                        p[o] = (byte)(br + (fr - br) * a / 255);
                        p[o + 1] = (byte)(bgg + (fgg - bgg) * a / 255);
                        p[o + 2] = (byte)(bb + (fb - bb) * a / 255);
                    }
                    p[o + 3] = 255;
                }
            }
        }

        /// <summary>The scrollbar while the view is scrolled back, and the size while the window is resized.</summary>
        void DrawExtras(Terminal t)
        {
            if (t.ScrollOffset > 0 && t.HistoryCount > 0)
            {
                // as upstream's QMLTermScrollbar: three quarters of a cell wide, white at 70%
                int bw = Math.Max(1, glyphs.CellW * 3 / 4);
                int x1 = Width - Margin - bw / 2, x0 = x1 - bw;
                int trackTop = Margin + bw / 2, trackBottom = Height - Margin - bw / 2;
                int track = Math.Max(1, trackBottom - trackTop);
                double total = t.HistoryCount + t.Rows;
                int thumb = Math.Max(bw, (int)(track * t.Rows / total));
                int top = trackTop + (int)((track - thumb) * (1.0 - (double)t.ScrollOffset / t.HistoryCount));
                // white at 70% over the background; one color, so that drawing it again changes nothing
                FillRect(Math.Max(0, x0), top, x1, top + thumb, 0xB3B3B3);
                MarkPixels(0, Height);
            }

            if (!string.IsNullOrEmpty(Overlay))
            {
                int cw = glyphs.CellW, ch = glyphs.CellH;
                int w = (Overlay.Length + 2) * cw, h = ch * 3;
                int x0 = (Width - w) / 2, y0 = (Height - h) / 2;
                FillRect(x0, y0, x0 + w, y0 + h, 0xFFFFFF);
                FillRect(x0 + 1, y0 + 1, x0 + w - 1, y0 + h - 1, 0x000000);
                for (int i = 0; i < Overlay.Length; i++)
                {
                    var mask = glyphs.Get(Overlay[i], false, false, 1);
                    if (mask.Length > 0) Blend(mask, x0 + (i + 1) * cw, y0 + ch, cw, ch, 0xFFFFFF, 0);
                }
                MarkPixels(y0, y0 + h);
            }
        }

        /// <summary>The cell under a point of the virtual picture.</summary>
        public (int col, int row) CellAt(double vx, double vy)
        {
            if (glyphs == null) return (0, 0);
            int col = (int)Math.Floor((vx - Margin) / glyphs.CellW);
            int row = (int)Math.Floor((vy - Margin) / glyphs.CellH);
            return (Math.Clamp(col, 0, Cols - 1), Math.Clamp(row, 0, Rows - 1));
        }
    }
}
