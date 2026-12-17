// The characters of the terminal, drawn with GDI into masks the size of a cell: at the
// font's own small size and without smoothing for the low-resolution fonts, which the
// picture tube then enlarges, and smoothed at full size for the modern ones.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CoolRetroTerm.Native;
using CoolRetroTerm.Settings;

namespace CoolRetroTerm.Render
{
    internal static unsafe class GlyphMetrics
    {
        const string RepChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefgjijklmnopqrstuvwxyz0123456789./+@";

        public static IntPtr CreateFont(string family, int pixelSize, bool smooth, bool bold, bool italic)
        {
            var lf = new Gdi32.LOGFONT
            {
                lfHeight = -Math.Max(1, pixelSize),
                lfWeight = bold ? Gdi32.FW_BOLD : Gdi32.FW_NORMAL,
                lfItalic = (byte)(italic ? 1 : 0),
                lfCharSet = Gdi32.DEFAULT_CHARSET,
                lfOutPrecision = Gdi32.OUT_TT_PRECIS,
                lfClipPrecision = Gdi32.CLIP_DEFAULT_PRECIS,
                lfQuality = smooth ? Gdi32.ANTIALIASED_QUALITY : Gdi32.NONANTIALIASED_QUALITY,
                lfPitchAndFamily = Gdi32.FIXED_PITCH | Gdi32.FF_MODERN,
                lfFaceName = family.Length > 31 ? family.Substring(0, 31) : family,
            };
            return Gdi32.CreateFontIndirectW(ref lf);
        }

        /// <summary>The width of a cell, the average advance over many characters as Konsole measures it.</summary>
        public static int MeasureWidth(IntPtr dc)
        {
            fixed (char* s = RepChars)
            {
                Gdi32.GetTextExtentPoint32W(dc, s, RepChars.Length, out Gdi32.SIZE size);
                return Math.Max(1, (int)Math.Round(size.cx / (double)RepChars.Length));
            }
        }

        /// <summary>Upstream's computeBaseWidth: the width that makes a character half as wide as it is tall.</summary>
        public static double ComputeBaseWidth(string family, int pixelSize, double fallback)
        {
            IntPtr dc = Gdi32.CreateCompatibleDC(IntPtr.Zero);
            IntPtr font = CreateFont(family, pixelSize, false, false, false);
            try
            {
                Gdi32.SelectObject(dc, font);
                Gdi32.GetTextMetricsW(dc, out var tm);
                char m = 'M';
                Gdi32.GetTextExtentPoint32W(dc, &m, 1, out var size);
                if (size.cx <= 0 || tm.tmHeight <= 0) return fallback;
                return Math.Clamp(0.5 * tm.tmHeight / size.cx, 0.25, 2.0);
            }
            finally
            {
                Gdi32.DeleteObject(font);
                Gdi32.DeleteDC(dc);
            }
        }
    }

    internal sealed unsafe class GlyphRenderer : IDisposable
    {
        public readonly int CellW, CellH, Ascent, FontHeight;
        public readonly bool Smooth;
        readonly bool allowStyles;

        sealed class Face
        {
            public string Family;
            public IntPtr Regular, Bold, Italic, BoldItalic;
            public int Ascent;
        }

        readonly List<Face> faces = new List<Face>();
        readonly IntPtr dc;
        readonly IntPtr dib;
        readonly IntPtr bits;
        readonly int dibW, dibH;
        readonly Dictionary<long, byte[]> cache = new Dictionary<long, byte[]>();
        static readonly byte[] Blank = new byte[0];

        /// <param name="lineSpacing">pixels added below each line</param>
        public GlyphRenderer(FontEntry font, int pixelSize, int lineSpacing)
        {
            Smooth = !font.LowResolution;
            allowStyles = !font.LowResolution;   // upstream turns off bold and italic for the low-resolution fonts
            dc = Gdi32.CreateCompatibleDC(IntPtr.Zero);

            var families = new List<string> { font.Family };
            if (!string.IsNullOrEmpty(font.FallbackName))
            {
                var fb = FontCatalog.Find(font.FallbackName);
                if (fb != null && fb.Family != font.Family) families.Add(fb.Family);
            }
            families.AddRange(new[] { "Cascadia Mono", "Consolas", "Lucida Console", "Segoe UI Symbol", "MS Gothic", "Malgun Gothic", "Microsoft YaHei", "Segoe UI Emoji" });

            foreach (string family in families)
            {
                var f = new Face { Family = family, Regular = GlyphMetrics.CreateFont(family, pixelSize, Smooth, false, false) };
                Gdi32.SelectObject(dc, f.Regular);
                Gdi32.GetTextMetricsW(dc, out var tm);
                f.Ascent = tm.tmAscent;
                faces.Add(f);
            }

            Gdi32.SelectObject(dc, faces[0].Regular);
            Gdi32.GetTextMetricsW(dc, out var main);
            Ascent = main.tmAscent;
            FontHeight = main.tmHeight;
            CellW = GlyphMetrics.MeasureWidth(dc);
            CellH = Math.Max(1, main.tmHeight + Math.Max(0, lineSpacing));

            dibW = CellW * 2 + 4;
            dibH = CellH;
            var bmi = new Gdi32.BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<Gdi32.BITMAPINFOHEADER>(),
                biWidth = dibW,
                biHeight = -dibH,   // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = Gdi32.BI_RGB,
            };
            dib = Gdi32.CreateDIBSection(dc, ref bmi, Gdi32.DIB_RGB_COLORS, out bits, IntPtr.Zero, 0);
            Gdi32.SelectObject(dc, dib);
            Gdi32.SetTextColor(dc, 0xFFFFFF);
            Gdi32.SetBkMode(dc, Gdi32.TRANSPARENT);
        }

        IntPtr FontOf(Face f, bool bold, bool italic)
        {
            if (!allowStyles || (!bold && !italic)) return f.Regular;
            ref IntPtr slot = ref (bold ? ref (italic ? ref f.BoldItalic : ref f.Bold) : ref f.Italic);
            if (slot == IntPtr.Zero)
            {
                int px = -1;
                Gdi32.SelectObject(dc, f.Regular);
                Gdi32.GetTextMetricsW(dc, out var tm);
                px = tm.tmHeight - tm.tmInternalLeading;
                slot = GlyphMetrics.CreateFont(f.Family, px, Smooth, bold, italic);
            }
            return slot;
        }

        bool HasGlyph(IntPtr font, int cp)
        {
            if (cp >= 0x10000) return true;   // GDI cannot tell for these; the first font that draws one is used
            Gdi32.SelectObject(dc, font);
            char c = (char)cp;
            ushort index;
            Gdi32.GetGlyphIndicesW(dc, &c, 1, &index, Gdi32.GGI_MARK_NONEXISTING_GLYPHS);
            return index != 0xFFFF;
        }

        /// <summary>The coverage of a character, width cells wide and one cell tall; an empty array for nothing to draw.</summary>
        public byte[] Get(int cp, bool bold, bool italic, int width)
        {
            if (cp <= ' ' || cp == 0xA0) return Blank;
            if (!allowStyles) { bold = false; italic = false; }
            long key = (long)cp << 4 | (bold ? 1L : 0) | (italic ? 2L : 0) | (width == 2 ? 4L : 0);
            if (cache.TryGetValue(key, out var mask)) return mask;

            int w = CellW * width;
            mask = new byte[w * CellH];
            if (!BoxDrawing.Draw(cp, mask, w, CellH, Smooth))
                DrawText(cp, bold, italic, mask, w);
            cache[key] = mask;
            return mask;
        }

        void DrawText(int cp, bool bold, bool italic, byte[] mask, int w)
        {
            Face face = faces[0];
            bool cjkOrEmoji = cp >= 0x10000;
            foreach (var f in faces)
            {
                if (cjkOrEmoji && f == faces[0]) continue;
                if (HasGlyph(f.Regular, cp)) { face = f; break; }
            }
            IntPtr font = FontOf(face, bold, italic);
            Gdi32.SelectObject(dc, font);

            new Span<byte>((void*)bits, dibW * dibH * 4).Clear();
            string s = char.ConvertFromUtf32(cp);
            int y = Ascent - face.Ascent;   // the baselines of the fonts line up
            fixed (char* p = s) Gdi32.ExtTextOutW(dc, 0, y, 0, IntPtr.Zero, p, (uint)s.Length, IntPtr.Zero);
            Gdi32.GdiFlush();

            byte* src = (byte*)bits;
            for (int row = 0; row < CellH; row++)
            {
                byte* line = src + row * dibW * 4;
                int o = row * w;
                for (int x = 0; x < w; x++)
                {
                    byte b = line[x * 4], g = line[x * 4 + 1], r = line[x * 4 + 2];
                    byte v = Math.Max(r, Math.Max(g, b));
                    if (!Smooth) v = v >= 128 ? (byte)255 : (byte)0;
                    mask[o + x] = v;
                }
            }
        }

        public void Dispose()
        {
            foreach (var f in faces)
            {
                Gdi32.DeleteObject(f.Regular);
                if (f.Bold != IntPtr.Zero) Gdi32.DeleteObject(f.Bold);
                if (f.Italic != IntPtr.Zero) Gdi32.DeleteObject(f.Italic);
                if (f.BoldItalic != IntPtr.Zero) Gdi32.DeleteObject(f.BoldItalic);
            }
            faces.Clear();
            Gdi32.DeleteObject(dib);
            Gdi32.DeleteDC(dc);
        }
    }
}
