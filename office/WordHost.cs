using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>
    /// Word: checks by itself a moment after you stop typing (only paragraphs that changed are asked about again),
    /// underlines the issues over the page like Grammarly, and shows a small card with the fix when the cursor is in
    /// one. The book is followed strictly here (Frank, 2026-12-02).
    /// </summary>
    public sealed class WordHost : Host
    {
        public bool Auto = true;
        readonly Dictionary<string, List<Issue>> cache = new Dictionary<string, List<Issue>>(); // paragraph text → its issues
        readonly Overlay overlay = new Overlay();
        readonly Card card = new Card();
        string docName;
        int lastLength = -1, lastSelStart = -1, lastSelEnd = -1;
        DateTime changedAt = DateTime.MinValue;
        bool pending;
        string drawnFor = "";
        int version;

        public WordHost(object app, Control ui) : base(app, ui)
        {
            card.FixClicked = i => { Fix(i); card.HideCard(); };
            card.IgnoreClicked = i => { Ignore(i); card.HideCard(); version++; };
        }

        public override string Mode { get { return "word"; } }

        dynamic Doc() { try { return App.Documents.Count > 0 ? App.ActiveDocument : null; } catch { return null; } }

        public override void Tick()
        {
            dynamic doc = Doc();
            if (doc == null) { overlay.HideOverlay(); card.HideCard(); return; }
            string name;
            int length, selStart, selEnd;
            try
            {
                name = (string)doc.FullName;
                length = (int)doc.Content.End;
                dynamic sel = App.Selection;
                selStart = (int)sel.Start;
                selEnd = (int)sel.End;
            }
            catch { return; } // Word is busy (a dialog is open)
            if (name != docName)
            {
                docName = name;
                Issues = new List<Issue>();
                lastLength = length;
                if (Auto) { pending = true; changedAt = DateTime.MinValue; }
                RaiseChanged();
            }
            if (length != lastLength) { lastLength = length; changedAt = DateTime.Now; pending = Auto; card.HideCard(); }
            if (pending && !Checking && (DateTime.Now - changedAt).TotalMilliseconds > 1200) { pending = false; Check(); }

            bool selMoved = selStart != lastSelStart || selEnd != lastSelEnd;
            lastSelStart = selStart; lastSelEnd = selEnd;
            Draw(doc);
            if (selMoved) ShowCardAt(selStart, selEnd);
        }

        public override void Check()
        {
            dynamic doc = Doc();
            if (doc == null || Checking) return;
            string all;
            try { all = (string)doc.Content.Text ?? ""; } catch { return; }
            // Paragraphs, and where each starts in the document (Word ends each with \r).
            var paras = new List<KeyValuePair<int, string>>();
            int at = 0;
            foreach (string p in all.Split('\r'))
            {
                paras.Add(new KeyValuePair<int, string>(at, p));
                at += p.Length + 1;
            }
            // Ask only about paragraphs with Lao that weren't checked before.
            var ask = paras.Select(p => p.Value).Where(t => t.Any(IsLao) && !cache.ContainsKey(t)).Distinct().ToList();
            if (cache.Count > 20000) cache.Clear();
            Action<List<Issue>> finish = found =>
            {
                var issues = new List<Issue>();
                foreach (var p in paras)
                {
                    List<Issue> mine;
                    if (!cache.TryGetValue(p.Value, out mine)) continue;
                    foreach (var i in mine)
                    {
                        if (Ignored.Contains(i.Key)) continue;
                        int cs = Math.Max(0, i.Start - 4), ce = Math.Min(p.Value.Length, i.Start + i.Length + 4);
                        issues.Add(new Issue
                        {
                            Start = i.Start, Length = i.Length, Fix = i.Fix, Original = i.Original, Lao = i.Lao, English = i.English, Page = i.Page,
                            Style = i.Style, DocStart = p.Key + i.Start, Context = p.Value.Substring(cs, ce - cs), ContextOffset = i.Start - cs,
                        });
                        if (issues.Count >= 2000) break;
                    }
                }
                Issues = issues;
                version++;
            };
            if (ask.Count == 0) { finish(null); Status = Issues.Count == 0 ? "ບໍ່ພົບບັນຫາ ✓" : "ພົບ " + Issues.Count + " ບ່ອນ"; RaiseChanged(); return; }
            string request = string.Join("\n", ask);
            CheckInBackground(request, found =>
            {
                // Hand the issues back to their paragraphs.
                int start = 0;
                foreach (string t in ask)
                {
                    int end = start + t.Length;
                    cache[t] = found.Where(i => i.Start >= start && i.Start + i.Length <= end)
                                    .Select(i => { i.Start -= start; return i; }).ToList();
                    start = end + 1;
                }
                finish(found);
            });
        }

        static bool IsLao(char c) { return c >= '຀' && c <= '໿'; }

        /// <summary>The Word range of an issue, checked against what it said (null when the text there changed).</summary>
        dynamic RangeOf(dynamic doc, Issue i)
        {
            dynamic r = doc.Range(i.DocStart, i.DocStart + i.Length);
            string now = (string)r.Text ?? "";
            if (now == (i.Original ?? "") && (i.Length > 0 || ContextMatches(doc, i))) return r;
            // Fields, tables or an edit moved it: look nearby.
            int from = Math.Max(0, i.DocStart - 400);
            dynamic win = doc.Range(from, Math.Min((int)doc.Content.End, i.DocStart + i.Length + 400));
            string text = (string)win.Text ?? "";
            int found = Host.Near(text, i.DocStart - from, i.Original, i.Context, i.ContextOffset);
            if (found < 0) return null;
            return doc.Range(from + found, from + found + i.Length);
        }

        static bool ContextMatches(dynamic doc, Issue i)
        {
            if (string.IsNullOrEmpty(i.Context)) return true;
            int s = i.DocStart - i.ContextOffset;
            if (s < 0) return false;
            try { return (string)doc.Range(s, s + i.Context.Length).Text == i.Context; } catch { return false; }
        }

        public override bool Fix(Issue i)
        {
            dynamic doc = Doc();
            if (doc == null) return false;
            dynamic r = RangeOf(doc, i);
            if (r == null) { Issues.Remove(i); RaiseChanged(); return false; }
            try { App.UndoRecord.StartCustomRecord("ຄໍານໍາ"); } catch { }
            try { r.Text = i.Fix ?? ""; }
            finally { try { App.UndoRecord.EndCustomRecord(); } catch { } }
            Issues.Remove(i);
            version++;
            changedAt = DateTime.Now.AddSeconds(-1); // check again right away
            pending = true;
            RaiseChanged();
            return true;
        }

        public override void Show(Issue i)
        {
            dynamic doc = Doc();
            if (doc == null) return;
            dynamic r = RangeOf(doc, i);
            if (r == null) return;
            try { r.Select(); App.ActiveWindow.ScrollIntoView(r); App.Activate(); } catch { }
        }

        // ---------- underlines ----------

        void Draw(dynamic doc)
        {
            IntPtr pageWnd;
            Rectangle area;
            dynamic win;
            try
            {
                win = App.ActiveWindow;
                pageWnd = Native.DocumentPane((IntPtr)(int)win.Hwnd);
            }
            catch { overlay.HideOverlay(); return; }
            if (pageWnd == IntPtr.Zero || !Native.IsForeground(pageWnd) || Issues.Count == 0) { overlay.HideOverlay(); if (Issues.Count == 0) card.HideCard(); return; }
            area = Native.ScreenRect(pageWnd);
            string sig;
            try
            {
                sig = version + "|" + area + "|" + (double)win.VerticalPercentScrolled + "|" + (double)win.HorizontalPercentScrolled + "|" + (int)win.View.Zoom.Percentage + "|" + lastLength;
            }
            catch { sig = version + "|" + area + "|" + DateTime.Now.Ticks; }
            if (sig == drawnFor && overlay.Visible) return;
            drawnFor = sig;
            // Only what's on screen: the document positions at the pane's corners.
            int top = 0, bottom = int.MaxValue;
            try
            {
                top = (int)win.RangeFromPoint(area.Left + 2, area.Top + 2).Start;
                bottom = (int)win.RangeFromPoint(area.Right - 20, area.Bottom - 4).End;
            }
            catch { }
            var marks = new List<Overlay.Mark>();
            foreach (var i in Issues)
            {
                if (i.DocStart + i.Length < top - 50 || i.DocStart > bottom + 50) continue;
                try
                {
                    dynamic r = doc.Range(i.DocStart, i.DocStart + Math.Max(i.Length, 1));
                    int l = 0, t = 0, w = 0, h = 0;
                    win.GetPoint(out l, out t, out w, out h, r);
                    if (w <= 0 && h <= 0) continue;
                    var rect = new Rectangle(l, t, Math.Max(w, 6), h);
                    if (!area.IntersectsWith(rect)) continue;
                    marks.Add(new Overlay.Mark { Rect = rect, Style = i.Style, Issue = i });
                }
                catch { }
                if (marks.Count > 400) break;
            }
            overlay.ShowMarks(area, marks, Native.TopWindow(pageWnd));
        }

        void ShowCardAt(int selStart, int selEnd)
        {
            if (selEnd - selStart > 0 && selEnd - selStart > 40) { card.HideCard(); return; }
            var hit = overlay.Marks.FirstOrDefault(m => selStart >= m.Issue.DocStart && selStart <= m.Issue.DocStart + Math.Max(m.Issue.Length, 1));
            if (hit == null) { card.HideCard(); return; }
            card.ShowFor(hit.Issue, hit.Rect, overlay.Owner);
        }

        public override void Dispose()
        {
            try { overlay.Close(); card.Close(); } catch { }
        }
    }
}
