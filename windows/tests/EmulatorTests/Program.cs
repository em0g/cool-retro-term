// Checks of the terminal emulator with known input. Prints each check and exits with 1 if one fails.
using System;
using System.Collections.Generic;
using CoolRetroTerm.Emulation;

namespace CoolRetroTerm.Tests
{
    internal static class Program
    {
        static int failed, passed;

        static void Check(string name, bool ok, string detail = "")
        {
            if (ok) passed++;
            else failed++;
            Console.WriteLine((ok ? "  ok    " : "  FAIL  ") + name + (ok || detail.Length == 0 ? "" : "  -> " + detail));
        }

        static void Equal<T>(string name, T expected, T actual) =>
            Check(name, EqualityComparer<T>.Default.Equals(expected, actual), $"expected [{expected}], got [{actual}]");

        static string Row(Terminal t, int y) => t.ViewLine(y)?.Text(0, t.Cols, trimEnd: true) ?? "<null>";

        static Terminal New(int cols = 20, int rows = 5, List<string> replies = null)
        {
            var t = new Terminal(cols, rows, 100);
            if (replies != null) t.Reply = replies.Add;
            return t;
        }

        static int Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            Console.WriteLine("printing");
            {
                var t = New();
                t.Feed("hello\r\nworld");
                Equal("two lines", "hello", Row(t, 0));
                Equal("second line", "world", Row(t, 1));
                Equal("cursor x", 5, t.CursorX);
                Equal("cursor y", 1, t.CursorY);
            }
            {
                var t = New(10, 3);
                t.Feed("0123456789AB");
                Equal("wrap: first row", "0123456789", Row(t, 0));
                Equal("wrap: second row", "AB", Row(t, 1));
                Check("wrap: marked as wrapped", t.ViewLine(0).Wrapped);
            }
            {
                var t = New(10, 3);
                t.Feed("0123456789");
                Equal("pending wrap keeps the cursor on the last column", 9, t.CursorX);
                t.Feed("\r\nx");
                Equal("CR LF after a full row", "x", Row(t, 1));
            }

            Console.WriteLine("cursor and erasing");
            {
                var t = New();
                t.Feed("abcdefgh\x1b[1;3H\x1b[K");
                Equal("EL 0", "ab", Row(t, 0));
                t.Feed("\x1b[2;5Hxyz\x1b[2;6H\x1b[1K");
                Equal("EL 1", "      z", Row(t, 1));
                t.Feed("\x1b[2J");
                Equal("ED 2 row 0", "", Row(t, 0));
                Equal("ED 2 row 1", "", Row(t, 1));
                t.Feed("\x1b[3;4H*\x1b[A\x1b[2D#");
                Equal("CUP, CUU, CUB", "  #", Row(t, 1));
                Equal("star", "   *", Row(t, 2));
            }
            {
                var t = New();
                t.Feed("abcdef\x1b[1;2H\x1b[2P");
                Equal("DCH", "adef", Row(t, 0));
                t.Feed("\x1b[2@");
                Equal("ICH", "a  def", Row(t, 0));
                t.Feed("\x1b[3X");
                Equal("ECH", "a   ef", Row(t, 0));
            }
            {
                var t = New();
                t.Feed("\x1b[41m\x1b[2K\x1b[m");
                Check("EL fills with the background color (BCE)", t.ViewLine(0).Cells[5].Bg == CellColor.Palette(1));
            }

            Console.WriteLine("scrolling");
            {
                var t = New(10, 3);
                t.Feed("1\r\n2\r\n3\r\n4");
                Equal("scrolls up", "2", Row(t, 0));
                Equal("last row", "4", Row(t, 2));
                Equal("one line in the scrollback", 1, t.HistoryCount);
                t.ScrollView(1);
                Equal("scrolled view shows the scrollback", "1", Row(t, 0));
                t.ScrollViewToBottom();
            }
            {
                var t = New(10, 5);
                t.Feed("a\r\nb\r\nc\r\nd\r\ne");
                t.Feed("\x1b[2;4r\x1b[4;1H\n");
                Equal("region: top line stays", "a", Row(t, 0));
                Equal("region: scrolled", "c", Row(t, 1));
                Equal("region: bottom cleared", "", Row(t, 3));
                Equal("region: last line stays", "e", Row(t, 4));
                Equal("region scroll adds no scrollback", 0, t.HistoryCount);
                t.Feed("\x1b[2;1H\x1b[L");
                Equal("IL", "", Row(t, 1));
                Equal("IL pushes down", "c", Row(t, 2));
                t.Feed("\x1b[M");
                Equal("DL", "c", Row(t, 1));
                t.Feed("\x1b[r");
            }
            {
                var t = New(10, 3);
                t.Feed("a\r\nb\r\nc\x1b[1;1H\x1bM");
                Equal("RI at the top scrolls down", "", Row(t, 0));
                Equal("RI moved a", "a", Row(t, 1));
            }

            Console.WriteLine("modes and screens");
            {
                var t = New(10, 3);
                t.Feed("main\x1b[?1049h");
                Check("1049 switches to the alternate screen", t.AltScreen);
                Equal("alternate screen is clear", "", Row(t, 0));
                t.Feed("alt");
                t.Feed("\x1b[?1049l");
                Check("back on the main screen", !t.AltScreen);
                Equal("main screen kept", "main", Row(t, 0));
                Equal("cursor restored", 4, t.CursorX);
            }
            {
                var t = New();
                t.Feed("\x1b[?1h\x1b[?2004h\x1b[?1000h\x1b[?1006h\x1b[?25l\x1b[5 q");
                Check("DECCKM", t.AppCursorKeys);
                Check("bracketed paste", t.BracketedPaste);
                Check("mouse tracking", t.Mouse == MouseTracking.Normal);
                Check("SGR mouse", t.MouseSgr);
                Check("cursor hidden", !t.CursorVisible);
                Check("bar cursor", t.CursorShape == CursorShape.Bar);
                Equal("mouse press, SGR", "\x1b[<0;3;2M", t.EncodeMouse(MouseButton.Left, MouseAction.Press, 2, 1, false, false, false, false));
                Equal("mouse release, SGR", "\x1b[<0;3;2m", t.EncodeMouse(MouseButton.Left, MouseAction.Release, 2, 1, false, false, false, false));
                t.Feed("\x1b[?9001h");
                Check("win32-input-mode is ignored", true);
            }

            Console.WriteLine("attributes and colors");
            {
                var t = New();
                t.Feed("\x1b[1;4;31;42mA\x1b[38;5;123;48;2;1;2;3mB\x1b[38:2::10:20:30mC\x1b[0mD");
                var c = t.ViewLine(0).Cells;
                Check("bold and underline", (c[0].Attr & (Attr.Bold | Attr.Underline)) == (Attr.Bold | Attr.Underline));
                Check("palette fg", c[0].Fg == CellColor.Palette(1));
                Check("palette bg", c[0].Bg == CellColor.Palette(2));
                Check("256-color fg", c[1].Fg == CellColor.Palette(123));
                Check("truecolor bg", CellColor.IsRgb(c[1].Bg) && CellColor.RgbValue(c[1].Bg) == 0x010203);
                Check("colon truecolor fg", CellColor.IsRgb(c[2].Fg) && CellColor.RgbValue(c[2].Fg) == 0x0A141E);
                Check("reset", c[3].Attr == Attr.None && CellColor.IsDefault(c[3].Fg));
            }

            Console.WriteLine("characters");
            {
                var t = New();
                t.Feed("a日b");
                var c = t.ViewLine(0).Cells;
                Check("wide head", (c[1].Attr & Attr.WideHead) != 0);
                Check("wide tail", (c[2].Attr & Attr.WideTail) != 0);
                Equal("after a wide character", 'b', (char)c[3].Ch);
                Equal("text of wide characters", "a日b", Row(t, 0));
                t.Feed("\r\n😀x");
                Equal("emoji outside the BMP", "😀x", Row(t, 1));
                t.Feed("\r\n\x1b(0lqk\x1b(B");
                Equal("DEC special graphics", "┌─┐", Row(t, 2));
            }

            Console.WriteLine("replies and title");
            {
                var replies = new List<string>();
                var t = New(20, 5, replies);
                string title = null;
                t.TitleChanged = s => title = s;
                t.Feed("\x1b[3;7H\x1b[6n\x1b[c\x1b]0;my title\x07\x1b]2;second\x1b\\");
                Equal("DSR cursor position", "\x1b[3;7R", replies.Count > 0 ? replies[0] : "");
                Check("DA1 answered", replies.Count > 1 && replies[1].StartsWith("\x1b[?"));
                Equal("OSC 2 title", "second", title);
            }

            Console.WriteLine("tabs and save/restore");
            {
                var t = New(30, 3);
                t.Feed("a\tb\x1b[1;20H\x1b[I");
                Equal("tab stop", 8, t.ViewLine(0).Text(0, 30, true).IndexOf('b'));
                Equal("CHT", 24, t.CursorX);
                t.Feed("\u001b7\x1b[3;1Hz\u001b8Q");
                Equal("DECSC/DECRC", "Q", Row(t, 0).Substring(24, 1));
            }

            Console.WriteLine("resizing");
            {
                var t = New(10, 4);
                t.Feed("1\r\n2\r\n3\r\n4");
                t.Resize(10, 2);
                Equal("shrinking keeps the cursor's line", "4", Row(t, 1));
                Equal("lines above go to the scrollback", 2, t.HistoryCount);
                t.Resize(5, 6);
                Equal("growing shows the screen", "4", Row(t, 1));
                Check("cursor inside", t.CursorY < t.Rows && t.CursorX < t.Cols);
            }
            {
                var t = New(10, 3);
                t.Feed("\x1b[?1049habc");
                t.Resize(4, 2);
                t.Feed("\x1b[?1049l");
                Check("resize on the alternate screen and back", !t.AltScreen && t.Cols == 4 && t.Rows == 2);
            }

            Console.WriteLine("selection");
            {
                var t = New(20, 3);
                t.Feed("hello world\r\nsecond line");
                long r0 = t.AbsoluteRow(0);
                t.StartSelection(r0, 7, SelectionUnit.Word);
                Equal("word", "world", t.SelectedText());
                t.StartSelection(r0, 3, SelectionUnit.Char);
                t.ExtendSelection(r0 + 1, 5);
                Equal("across lines", "lo world\r\nsecond", t.SelectedText());
                t.StartSelection(r0 + 1, 2, SelectionUnit.Line);
                Equal("line", "second line", t.SelectedText());
            }
            {
                var t = New(5, 3);
                t.Feed("abcdefgh");
                t.StartSelection(t.AbsoluteRow(0), 0, SelectionUnit.Line);
                Equal("a wrapped line is one line", "abcdefgh", t.SelectedText());
            }

            Console.WriteLine("garbage");
            {
                var t = New(10, 3);
                var rnd = new Random(7);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < 20000; i++)
                {
                    int k = rnd.Next(10);
                    sb.Append(k < 3 ? (char)rnd.Next(0x20, 0x7F) : k < 5 ? '\x1b' : k < 6 ? (char)rnd.Next(0, 0x20) :
                              k < 7 ? '[' : k < 8 ? (char)('0' + rnd.Next(10)) : k < 9 ? ';' : (char)rnd.Next(0x40, 0x7F));
                }
                try
                {
                    t.Feed(sb.ToString());
                    t.Resize(3, 7);
                    t.Feed(sb.ToString());
                    Check("random input does not crash", true);
                }
                catch (Exception e)
                {
                    Check("random input does not crash", false, e.GetType().Name + ": " + e.Message);
                }
            }

            Console.WriteLine();
            Console.WriteLine($"{passed} passed, {failed} failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
