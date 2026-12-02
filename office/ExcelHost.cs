using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>
    /// Excel: on "ກວດ", checks the selected cells (or the whole used part of the sheet) that hold Lao text — not
    /// formulas. A fix rewrites just that cell's text.
    /// </summary>
    public sealed class ExcelHost : Host
    {
        sealed class Cell { public string Sheet; public int Row, Col; public string Text; }

        public ExcelHost(object app, Control ui) : base(app, ui) { }
        public override string Mode { get { return "excel"; } }

        public override void Check()
        {
            if (Checking) return;
            dynamic sheet, range;
            try
            {
                sheet = App.ActiveSheet;
                range = App.Selection;
                bool many = false;
                try { many = (long)range.CountLarge > 1; } catch { }
                if (!many) range = sheet.UsedRange;
            }
            catch { Status = "ເລືອກແຜ່ນງານກ່ອນ (open a sheet first)"; RaiseChanged(); return; }

            string sheetName = (string)sheet.Name;
            int row0 = (int)range.Row, col0 = (int)range.Column;
            object values = range.Value2, formulas = range.Formula;
            var cells = new List<Cell>();
            if (values is object[,])
            {
                var v = (object[,])values;
                var f = formulas as object[,];
                for (int r = v.GetLowerBound(0); r <= v.GetUpperBound(0) && cells.Count < 50000; r++)
                    for (int c = v.GetLowerBound(1); c <= v.GetUpperBound(1); c++)
                    {
                        string s = v[r, c] as string;
                        string fs = f != null ? f[r, c] as string : null;
                        if (s != null && s.Any(IsLao) && !(fs != null && fs.StartsWith("=")))
                            cells.Add(new Cell { Sheet = sheetName, Row = row0 + r - v.GetLowerBound(0), Col = col0 + c - v.GetLowerBound(1), Text = s });
                    }
            }
            else if (values is string && ((string)values).Any(IsLao) && !(formulas is string && ((string)formulas).StartsWith("=")))
                cells.Add(new Cell { Sheet = sheetName, Row = row0, Col = col0, Text = (string)values });

            if (cells.Count == 0) { Issues = new List<Issue>(); Status = "ບໍ່ມີໜັງສືລາວ (no Lao text here)"; RaiseChanged(); return; }
            string request = string.Join("\n", cells.Select(c => c.Text.Replace('\n', (char)0x2028)));
            CheckInBackground(request, found =>
            {
                var issues = new List<Issue>();
                int start = 0, k = 0;
                foreach (var cell in cells)
                {
                    int end = start + cell.Text.Length;
                    for (; k < found.Count && found[k].Start < end; k++)
                    {
                        var i = found[k];
                        if (i.Start < start || i.Start + i.Length > end || Ignored.Contains(i.Key)) continue;
                        i.Start -= start;
                        i.Place = cell;
                        i.Where = Address(cell.Row, cell.Col);
                        issues.Add(i);
                    }
                    start = end + 1;
                }
                Issues = issues;
            });
        }

        static bool IsLao(char c) { return c >= '຀' && c <= '໿'; }

        static string Address(int row, int col)
        {
            string letters = "";
            for (int n = col; n > 0; n = (n - 1) / 26) letters = (char)('A' + (n - 1) % 26) + letters;
            return letters + row;
        }

        dynamic CellOf(Cell c)
        {
            dynamic sheet = App.ActiveWorkbook.Worksheets[c.Sheet];
            return sheet.Cells[c.Row, c.Col];
        }

        public override bool Fix(Issue i)
        {
            var c = i.Place as Cell;
            if (c == null) return false;
            dynamic cell = CellOf(c);
            string now = cell.Value2 as string;
            if (now == null || i.Start + i.Length > now.Length || now.Substring(i.Start, i.Length) != (i.Original ?? "")) { Issues.Remove(i); RaiseChanged(); return false; }
            string fixedText = now.Remove(i.Start, i.Length).Insert(i.Start, i.Fix ?? "");
            cell.Value2 = fixedText;
            // Later issues in the same cell move by the change in length.
            int delta = (i.Fix ?? "").Length - i.Length;
            foreach (var o in Issues.Where(o => o.Place == i.Place && o.Start > i.Start)) o.Start += delta;
            Issues.Remove(i);
            RaiseChanged();
            return true;
        }

        public override void Show(Issue i)
        {
            var c = i.Place as Cell;
            if (c == null) return;
            try
            {
                dynamic sheet = App.ActiveWorkbook.Worksheets[c.Sheet];
                sheet.Activate();
                sheet.Cells[c.Row, c.Col].Select();
            }
            catch { }
        }
    }
}
