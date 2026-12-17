// Box-drawing characters (U+2500-U+257F) and block elements (U+2580-U+259F) are drawn
// here rather than taken from the font, as Konsole does, so that the lines meet across
// cells whatever the font and the line spacing.
using System;

namespace CoolRetroTerm.Render
{
    internal static class BoxDrawing
    {
        // For each character from U+2500: the left, right, up and down arms,
        // 0 none, 1 light, 2 heavy, 3 double.
        const string Arms =
            "1100" + "2200" + "0011" + "0022" + "1100" + "2200" + "0011" + "0022" +   // 2500
            "1100" + "2200" + "0011" + "0022" + "0101" + "0201" + "0102" + "0202" +   // 2508
            "1001" + "2001" + "1002" + "2002" + "0110" + "0210" + "0120" + "0220" +   // 2510
            "1010" + "2010" + "1020" + "2020" + "0111" + "0211" + "0121" + "0112" +   // 2518
            "0122" + "0221" + "0212" + "0222" + "1011" + "2011" + "1021" + "1012" +   // 2520
            "1022" + "2021" + "2012" + "2022" + "1101" + "2101" + "1201" + "2201" +   // 2528
            "1102" + "2102" + "1202" + "2202" + "1110" + "2110" + "1210" + "2210" +   // 2530
            "1120" + "2120" + "1220" + "2220" + "1111" + "2111" + "1211" + "2211" +   // 2538
            "1121" + "1112" + "1122" + "2121" + "1221" + "2112" + "1212" + "2221" +   // 2540
            "2212" + "2122" + "1222" + "2222" + "1100" + "2200" + "0011" + "0022" +   // 2548
            "3300" + "0033" + "0301" + "0103" + "0303" + "3001" + "1003" + "3003" +   // 2550
            "0310" + "0130" + "0330" + "3010" + "1030" + "3030" + "0311" + "0133" +   // 2558
            "0333" + "3011" + "1033" + "3033" + "3301" + "1103" + "3303" + "3310" +   // 2560
            "1130" + "3330" + "3311" + "1133" + "3333" + "0101" + "1001" + "1010" +   // 2568
            "0110" + "0000" + "0000" + "0000" + "1000" + "0010" + "0100" + "0001" +   // 2570
            "2000" + "0020" + "0200" + "0002" + "1200" + "0012" + "2100" + "0021";    // 2578

        public static bool Draw(int cp, byte[] m, int w, int h, bool smooth)
        {
            if (cp >= 0x2500 && cp <= 0x257F)
            {
                if (cp >= 0x2571 && cp <= 0x2573) { Diagonals(cp, m, w, h); return true; }
                int i = (cp - 0x2500) * 4;
                int l = Arms[i] - '0', r = Arms[i + 1] - '0', u = Arms[i + 2] - '0', d = Arms[i + 3] - '0';
                if (cp >= 0x256D && cp <= 0x2570) { Arc(cp, m, w, h); return true; }
                Lines(m, w, h, l, r, u, d);
                return true;
            }
            if (cp >= 0x2580 && cp <= 0x259F) { Block(cp, m, w, h, smooth); return true; }
            return false;
        }

        static int Light(int w, int h) => Math.Max(1, (int)Math.Round(Math.Min(w, h * 0.5) / 7.0));

        static void Fill(byte[] m, int w, int h, int x0, int y0, int x1, int y1, byte v = 255)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0);
            x1 = Math.Min(w, x1); y1 = Math.Min(h, y1);
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++)
                    m[y * w + x] = Math.Max(m[y * w + x], v);
        }

        static void Lines(byte[] m, int w, int h, int l, int r, int u, int d)
        {
            int t = Light(w, h);
            int cx = (w - t) / 2, cy = (h - t) / 2;      // the light line through the middle
            bool vert = u != 0 || d != 0, horz = l != 0 || r != 0;
            bool vDouble = u == 3 || d == 3, hDouble = l == 3 || r == 3;

            // the thickest single line across, which the arms of the other direction reach over
            int tv = u == 2 || d == 2 ? 2 * t : t;
            int th = l == 2 || r == 2 ? 2 * t : t;

            // horizontal arms
            foreach (var (weight, left) in new[] { (l, true), (r, false) })
            {
                if (weight == 0) continue;
                if (weight == 3)
                {
                    // two lines, above and below the middle; at a corner the inner one stops short
                    for (int k = 0; k < 2; k++)
                    {
                        int y = k == 0 ? cy - t : cy + t;
                        bool sameSide = k == 0 ? u != 0 : d != 0;
                        int x0, x1;
                        if (left)
                        {
                            x0 = 0;
                            x1 = sameSide ? cx : vert ? (vDouble ? cx + 2 * t : cx + t) : cx + t;
                        }
                        else
                        {
                            x1 = w;
                            x0 = sameSide ? cx + t : vert ? (vDouble ? cx - t : cx) : cx + t;
                        }
                        Fill(m, w, h, x0, y, x1, y + t);
                    }
                }
                else
                {
                    int tt = weight == 2 ? 2 * t : t;
                    int y = (h - tt) / 2;
                    int x0, x1;
                    if (left) { x0 = 0; x1 = vDouble ? cx : vert ? (w - tv) / 2 + tv : cx + t; }
                    else { x1 = w; x0 = vDouble ? cx + t : vert ? (w - tv) / 2 : cx + t; }
                    if (!vert) { if (left) x1 = (w - tt) / 2 + tt; else x0 = (w - tt) / 2; }
                    Fill(m, w, h, x0, y, x1, y + tt);
                }
            }

            // vertical arms
            foreach (var (weight, up) in new[] { (u, true), (d, false) })
            {
                if (weight == 0) continue;
                if (weight == 3)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        int x = k == 0 ? cx - t : cx + t;
                        bool sameSide = k == 0 ? l != 0 : r != 0;
                        int y0, y1;
                        if (up)
                        {
                            y0 = 0;
                            y1 = sameSide ? cy : horz ? (hDouble ? cy + 2 * t : cy + t) : cy + t;
                        }
                        else
                        {
                            y1 = h;
                            y0 = sameSide ? cy + t : horz ? (hDouble ? cy - t : cy) : cy + t;
                        }
                        Fill(m, w, h, x, y0, x + t, y1);
                    }
                }
                else
                {
                    int tt = weight == 2 ? 2 * t : t;
                    int x = (w - tt) / 2;
                    int y0, y1;
                    if (up) { y0 = 0; y1 = hDouble ? cy : horz ? (h - th) / 2 + th : cy + t; }
                    else { y1 = h; y0 = hDouble ? cy + t : horz ? (h - th) / 2 : cy + t; }
                    if (!horz) { if (up) y1 = (h - tt) / 2 + tt; else y0 = (h - tt) / 2; }
                    Fill(m, w, h, x, y0, x + tt, y1);
                }
            }
        }

        static void Arc(int cp, byte[] m, int w, int h)
        {
            int t = Light(w, h);
            double cx = (w - t) / 2 + t / 2.0, cy = (h - t) / 2 + t / 2.0;   // the middle of the lines
            double rad = Math.Min(w - cx, cx);
            rad = Math.Min(rad, Math.Min(cy, h - cy));
            bool right = cp == 0x256D || cp == 0x2570, down = cp == 0x256D || cp == 0x256E;
            // the center of the quarter circle
            double ox = right ? cx + rad : cx - rad, oy = down ? cy + rad : cy - rad;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    bool inQuadrant = (right ? px <= ox : px >= ox) && (down ? py <= oy : py >= oy);
                    if (inQuadrant)
                    {
                        double dist = Math.Sqrt((px - ox) * (px - ox) + (py - oy) * (py - oy));
                        if (Math.Abs(dist - rad) <= t / 2.0) m[y * w + x] = 255;
                    }
                }
            }
            // straight on to the edges
            int ix = (w - t) / 2, iy = (h - t) / 2;
            if (right) Fill(m, w, h, (int)Math.Floor(ox), iy, w, iy + t); else Fill(m, w, h, 0, iy, (int)Math.Ceiling(ox), iy + t);
            if (down) Fill(m, w, h, ix, (int)Math.Floor(oy), ix + t, h); else Fill(m, w, h, ix, 0, ix + t, (int)Math.Ceiling(oy));
        }

        static void Diagonals(int cp, byte[] m, int w, int h)
        {
            double t = Light(w, h);
            double len = Math.Sqrt(w * w + h * h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    // distance to the line from bottom left to top right, and to the other one
                    double d1 = Math.Abs(h * px + w * py - w * h) / len;
                    double d2 = Math.Abs(h * px - w * py) / len;
                    bool on = (cp != 0x2572 && d1 <= t / 2 + 0.25) || (cp != 0x2571 && d2 <= t / 2 + 0.25);
                    if (on) m[y * w + x] = 255;
                }
            }
        }

        static void Block(int cp, byte[] m, int w, int h, bool smooth)
        {
            int hw = w / 2, hh = h / 2;
            switch (cp)
            {
                case 0x2580: Fill(m, w, h, 0, 0, w, hh); break;
                case 0x2588: Fill(m, w, h, 0, 0, w, h); break;
                case 0x2590: Fill(m, w, h, hw, 0, w, h); break;
                case 0x2594: Fill(m, w, h, 0, 0, w, Math.Max(1, h / 8)); break;
                case 0x2595: Fill(m, w, h, w - Math.Max(1, w / 8), 0, w, h); break;
                case 0x2591: Shade(m, w, h, 1, smooth); break;
                case 0x2592: Shade(m, w, h, 2, smooth); break;
                case 0x2593: Shade(m, w, h, 3, smooth); break;
                default:
                    if (cp >= 0x2581 && cp <= 0x2587)   // lower eighths
                    {
                        int n = cp - 0x2580;
                        Fill(m, w, h, 0, h - (int)Math.Round(h * n / 8.0), w, h);
                    }
                    else if (cp >= 0x2589 && cp <= 0x258F)   // left eighths
                    {
                        int n = 0x2590 - cp;
                        Fill(m, w, h, 0, 0, Math.Max(1, (int)Math.Round(w * n / 8.0)), h);
                    }
                    else if (cp >= 0x2596)
                    {
                        // quadrants: upper left, upper right, lower left, lower right
                        int[] q = { 0b0010, 0b0001, 0b1000, 0b1011, 0b1001, 0b1110, 0b1101, 0b0100, 0b0110, 0b0111 };
                        int bitsq = q[cp - 0x2596];
                        if ((bitsq & 0b1000) != 0) Fill(m, w, h, 0, 0, hw, hh);
                        if ((bitsq & 0b0100) != 0) Fill(m, w, h, hw, 0, w, hh);
                        if ((bitsq & 0b0010) != 0) Fill(m, w, h, 0, hh, hw, h);
                        if ((bitsq & 0b0001) != 0) Fill(m, w, h, hw, hh, w, h);
                    }
                    break;
            }
        }

        static void Shade(byte[] m, int w, int h, int level, bool smooth)
        {
            if (smooth)
            {
                Fill(m, w, h, 0, 0, w, h, (byte)(level * 64));
                return;
            }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    bool on = level switch
                    {
                        1 => x % 2 == 0 && y % 2 == 0,
                        2 => (x + y) % 2 == 0,
                        _ => !(x % 2 == 1 && y % 2 == 1),
                    };
                    if (on) m[y * w + x] = 255;
                }
        }
    }
}
