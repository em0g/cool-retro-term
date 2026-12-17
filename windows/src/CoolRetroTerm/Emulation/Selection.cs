// Selecting text with the mouse, and the text that is copied.
using System;
using System.Text;

namespace CoolRetroTerm.Emulation
{
    internal enum SelectionUnit { Char, Word, Line }

    internal sealed partial class Terminal
    {
        bool hasSelection;
        long anchorRow, activeRow;
        int anchorCol, activeCol;
        SelectionUnit selUnit;

        public bool HasSelection => hasSelection;

        public void StartSelection(long row, int col, SelectionUnit unit)
        {
            anchorRow = activeRow = row;
            anchorCol = activeCol = col;
            selUnit = unit;
            hasSelection = true;
            Invalidate();
        }

        public void ExtendSelection(long row, int col)
        {
            if (!hasSelection) return;
            if (row == activeRow && col == activeCol) return;
            activeRow = row;
            activeCol = col;
            Invalidate();
        }

        public void ClearSelection()
        {
            if (!hasSelection) return;
            hasSelection = false;
            Invalidate();
        }

        /// <summary>The selection from its first cell to its last, both included, in reading order.</summary>
        public bool SelectionBounds(out long r0, out int c0, out long r1, out int c1)
        {
            r0 = r1 = 0; c0 = c1 = 0;
            if (!hasSelection) return false;
            bool forward = anchorRow < activeRow || (anchorRow == activeRow && anchorCol <= activeCol);
            r0 = forward ? anchorRow : activeRow;
            c0 = forward ? anchorCol : activeCol;
            r1 = forward ? activeRow : anchorRow;
            c1 = forward ? activeCol : anchorCol;

            long first = FirstAbsoluteRow, last = LastAbsoluteRow;
            if (r1 < first || r0 > last) return false;
            if (r0 < first) { r0 = first; c0 = 0; }
            if (r1 > last) { r1 = last; c1 = Cols - 1; }

            switch (selUnit)
            {
                case SelectionUnit.Word:
                    c0 = WordStart(LineAt(r0), c0);
                    c1 = WordEnd(LineAt(r1), c1);
                    break;
                case SelectionUnit.Line:
                    c0 = 0;
                    c1 = Cols - 1;
                    // a line that wrapped goes on into the next
                    while (r1 < last && LineAt(r1)?.Wrapped == true) r1++;
                    while (r0 > first && LineAt(r0 - 1)?.Wrapped == true) r0--;
                    break;
            }
            c0 = Math.Clamp(c0, 0, Cols - 1);
            c1 = Math.Clamp(c1, 0, Cols - 1);
            return true;
        }

        static bool IsWordChar(int ch) =>
            ch > 0 && ch != ' ' && (char.IsLetterOrDigit(ch < 0x10000 ? (char)ch : 'a') || ":@-./_~?&=%+#\\".IndexOf((char)ch) >= 0 || ch >= 0x10000);

        static int WordStart(Line line, int col)
        {
            if (line == null) return col;
            var cells = line.Cells;
            col = Math.Min(col, cells.Length - 1);
            if (col < 0) return 0;
            bool word = IsWordChar(cells[col].Ch);
            while (col > 0)
            {
                var prev = cells[col - 1];
                bool w = (prev.Attr & Attr.WideTail) != 0 ? word : IsWordChar(prev.Ch);
                if (word ? !w : (prev.Ch != cells[col].Ch && !(prev.Ch == 0 && cells[col].Ch == ' ') && !(prev.Ch == ' ' && cells[col].Ch == 0))) break;
                col--;
            }
            return col;
        }

        static int WordEnd(Line line, int col)
        {
            if (line == null) return col;
            var cells = line.Cells;
            col = Math.Min(col, cells.Length - 1);
            if (col < 0) return 0;
            bool word = IsWordChar(cells[col].Ch);
            while (col < cells.Length - 1)
            {
                var next = cells[col + 1];
                bool w = (next.Attr & Attr.WideTail) != 0 ? word : IsWordChar(next.Ch);
                if (word ? !w : (next.Ch != cells[col].Ch && !(next.Ch == 0 && cells[col].Ch == ' ') && !(next.Ch == ' ' && cells[col].Ch == 0))) break;
                col++;
            }
            return col;
        }

        public bool IsSelected(long row, int col, long r0, int c0, long r1, int c1)
        {
            if (row < r0 || row > r1) return false;
            if (row == r0 && col < c0) return false;
            if (row == r1 && col > c1) return false;
            return true;
        }

        public string SelectedText()
        {
            if (!SelectionBounds(out long r0, out int c0, out long r1, out int c1)) return "";
            var sb = new StringBuilder();
            for (long r = r0; r <= r1; r++)
            {
                var line = LineAt(r);
                if (line == null) continue;
                int from = r == r0 ? c0 : 0;
                int to = r == r1 ? c1 + 1 : line.Cells.Length;
                bool wrapped = line.Wrapped && r != r1;
                sb.Append(line.Text(from, to, trimEnd: !wrapped));
                if (r != r1 && !wrapped) sb.Append("\r\n");
            }
            return sb.ToString();
        }

        public void SelectAll()
        {
            anchorRow = FirstAbsoluteRow;
            anchorCol = 0;
            activeRow = LastAbsoluteRow;
            activeCol = Cols - 1;
            selUnit = SelectionUnit.Char;
            hasSelection = true;
            Invalidate();
        }
    }
}
