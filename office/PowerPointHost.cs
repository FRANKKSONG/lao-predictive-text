using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>
    /// PowerPoint: on "ກວດ", checks the text of every slide (text boxes, placeholders, tables, grouped shapes).
    /// A fix rewrites just those letters, keeping the formatting.
    /// </summary>
    public sealed class PowerPointHost : Host
    {
        sealed class Box { public int Slide; public dynamic Range; public string Text; }

        public PowerPointHost(object app, Control ui) : base(app, ui) { }
        public override string Mode { get { return "powerpoint"; } }

        public override void Check()
        {
            if (Checking) return;
            var boxes = new List<Box>();
            try
            {
                dynamic pres;
                try { pres = App.ActivePresentation; }
                catch { pres = App.Presentations[1]; } // open without a window (or none in front)
                int n = (int)pres.Slides.Count;
                for (int s = 1; s <= n && boxes.Count < 5000; s++)
                {
                    dynamic slide = pres.Slides[s];
                    foreach (dynamic shape in slide.Shapes) Collect(shape, s, boxes);
                }
            }
            catch { Status = "ເປີດງານນຳສະເໜີກ່ອນ (open a presentation first)"; RaiseChanged(); return; }

            if (boxes.Count == 0) { Issues = new List<Issue>(); Status = "ບໍ່ມີໜັງສືລາວ (no Lao text here)"; RaiseChanged(); return; }
            string request = string.Join("\n", boxes.Select(b => b.Text.Replace('\n', (char)0x2028)));
            CheckInBackground(request, found =>
            {
                var issues = new List<Issue>();
                int start = 0, k = 0;
                foreach (var box in boxes)
                {
                    int end = start + box.Text.Length;
                    for (; k < found.Count && found[k].Start < end; k++)
                    {
                        var i = found[k];
                        if (i.Start < start || i.Start + i.Length > end || Ignored.Contains(i.Key)) continue;
                        i.Start -= start;
                        i.Place = box;
                        i.Where = "ສະໄລ້ " + box.Slide;
                        issues.Add(i);
                    }
                    start = end + 1;
                }
                Issues = issues;
            });
        }

        static void Collect(dynamic shape, int slide, List<Box> boxes)
        {
            try
            {
                if ((int)shape.Type == 6) // msoGroup
                {
                    foreach (dynamic inner in shape.GroupItems) Collect(inner, slide, boxes);
                    return;
                }
                if ((int)shape.HasTable == -1)
                {
                    dynamic table = shape.Table;
                    for (int r = 1; r <= (int)table.Rows.Count; r++)
                        for (int c = 1; c <= (int)table.Columns.Count; c++)
                            Add(table.Cell(r, c).Shape, slide, boxes);
                    return;
                }
                Add(shape, slide, boxes);
            }
            catch { }
        }

        static void Add(dynamic shape, int slide, List<Box> boxes)
        {
            try
            {
                if ((int)shape.HasTextFrame != -1 || (int)shape.TextFrame.HasText != -1) return;
                dynamic range = shape.TextFrame.TextRange;
                string text = (string)range.Text ?? "";
                if (text.Any(c => c >= '຀' && c <= '໿')) boxes.Add(new Box { Slide = slide, Range = range, Text = text });
            }
            catch { }
        }

        public override bool Fix(Issue i)
        {
            var b = i.Place as Box;
            if (b == null) return false;
            string now = (string)b.Range.Text ?? "";
            if (i.Start + i.Length > now.Length || now.Substring(i.Start, i.Length) != (i.Original ?? "")) { Issues.Remove(i); RaiseChanged(); return false; }
            if (i.Length > 0) b.Range.Characters(i.Start + 1, i.Length).Text = i.Fix ?? "";
            else if (i.Start > 0) b.Range.Characters(i.Start, 1).InsertAfter(i.Fix ?? "");
            else b.Range.Characters(1, 1).InsertBefore(i.Fix ?? "");
            int delta = (i.Fix ?? "").Length - i.Length;
            foreach (var o in Issues.Where(o => o.Place == i.Place && o.Start > i.Start)) o.Start += delta;
            b.Text = (string)b.Range.Text ?? "";
            Issues.Remove(i);
            RaiseChanged();
            return true;
        }

        public override void Show(Issue i)
        {
            var b = i.Place as Box;
            if (b == null) return;
            try
            {
                App.ActiveWindow.View.GotoSlide(b.Slide);
                b.Range.Characters(i.Start + 1, Math.Max(i.Length, 1)).Select();
            }
            catch { }
        }
    }
}
