// A character cell of the screen, a line of cells, and how colors are kept in them.
using System;

namespace CoolRetroTerm.Emulation
{
    [Flags]
    internal enum Attr : ushort
    {
        None = 0,
        Bold = 1 << 0,
        Faint = 1 << 1,
        Italic = 1 << 2,
        Underline = 1 << 3,
        Blink = 1 << 4,
        Inverse = 1 << 5,
        Invisible = 1 << 6,
        Strike = 1 << 7,
        /// <summary>The left half of a character two cells wide.</summary>
        WideHead = 1 << 8,
        /// <summary>The right half of a character two cells wide; it has no character of its own.</summary>
        WideTail = 1 << 9,
        /// <summary>The style bits that SGR sets; the rest belong to the cell.</summary>
        StyleMask = Bold | Faint | Italic | Underline | Blink | Inverse | Invisible | Strike,
    }

    /// <summary>A color in a cell: the default color, one of the 256 of the palette, or one of 24 bits.</summary>
    internal static class CellColor
    {
        public const uint Default = 0;
        const uint PaletteTag = 0x01000000;
        const uint RgbTag = 0x02000000;

        public static uint Palette(int index) => PaletteTag | (uint)(index & 0xFF);
        public static uint Rgb(int r, int g, int b) => RgbTag | (uint)((r & 0xFF) << 16 | (g & 0xFF) << 8 | (b & 0xFF));
        public static bool IsDefault(uint c) => c == Default;
        public static bool IsPalette(uint c) => (c & 0xFF000000) == PaletteTag;
        public static bool IsRgb(uint c) => (c & 0xFF000000) == RgbTag;
        public static int Index(uint c) => (int)(c & 0xFF);
        public static uint RgbValue(uint c) => c & 0xFFFFFF;
    }

    internal struct Cell
    {
        /// <summary>The character (a Unicode code point); 0 for a cell nothing was written in.</summary>
        public int Ch;
        public uint Fg;
        public uint Bg;
        public Attr Attr;

        public static Cell Blank(uint bg) => new Cell { Ch = 0, Fg = CellColor.Default, Bg = bg, Attr = Attr.None };
    }

    internal sealed class Line
    {
        public Cell[] Cells;
        /// <summary>The text went on to the next line because it reached the end of this one.</summary>
        public bool Wrapped;

        public Line(int cols, uint bg = CellColor.Default)
        {
            Cells = new Cell[cols];
            if (bg != CellColor.Default) Clear(0, cols, bg);
        }

        public void Clear(int from, int to, uint bg)
        {
            to = Math.Min(to, Cells.Length);
            for (int i = Math.Max(0, from); i < to; i++) Cells[i] = Cell.Blank(bg);
        }

        public void Resize(int cols)
        {
            if (cols == Cells.Length) return;
            var cells = new Cell[cols];
            Array.Copy(Cells, cells, Math.Min(cols, Cells.Length));
            // a wide character cut in half at the new end
            if (cols > 0 && cols < Cells.Length && (cells[cols - 1].Attr & Attr.WideHead) != 0) cells[cols - 1] = Cell.Blank(cells[cols - 1].Bg);
            Cells = cells;
        }

        public Line Copy()
        {
            var l = new Line(0) { Cells = (Cell[])Cells.Clone(), Wrapped = Wrapped };
            return l;
        }

        /// <summary>The text of the line, without the blank cells at its end.</summary>
        public string Text(int from = 0, int to = int.MaxValue, bool trimEnd = true)
        {
            to = Math.Min(to, Cells.Length);
            var sb = new System.Text.StringBuilder(Math.Max(0, to - from));
            int lastNonBlank = sb.Length;
            for (int i = Math.Max(0, from); i < to; i++)
            {
                var c = Cells[i];
                if ((c.Attr & Attr.WideTail) != 0) continue;
                if (c.Ch == 0 || c.Ch == ' ') { sb.Append(' '); continue; }
                sb.Append(char.ConvertFromUtf32(c.Ch));
                lastNonBlank = sb.Length;
            }
            if (trimEnd) sb.Length = lastNonBlank;
            return sb.ToString();
        }
    }
}
