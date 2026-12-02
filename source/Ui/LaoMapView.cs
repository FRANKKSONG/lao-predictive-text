using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PredictiveText.Ui
{
    /// <summary>
    /// The Lao word map as a tech tree (like Age of Empires 2): columns from left to right. The first column is where you
    /// start (your most used words, or what you searched); click a word and its branches open in a new column to the
    /// right: for a Lao word what comes next and the longer words starting with it, for a spelling the Lao words it
    /// means, for letters what the bar suggests. Keep clicking to go on as far as you like (ຂ້ອຍ → ໄປ → ຕະຫຼາດ → …);
    /// every column stays visible, the older ones greyer, and the path you took glows gold. Scroll left/right with the
    /// mouse wheel (Shift+wheel up/down) or drag. Hover a branch to rank it (▲ ▼) or cut it (✕); "+ add" adds one.
    /// Drawn once and redrawn only when something changes; only the gold path pulses (its own small visual).
    /// </summary>
    internal sealed class LaoMapView : FrameworkElement
    {
        internal sealed class Node
        {
            public string Id, Label;
            public bool Lao;          // a Lao word (else a karaoke spelling)
            public bool BuiltIn;      // only in the built-in table, never used by you
            public double Weight;     // how much you use it
        }

        /// <summary>A connection: spelling A → meaning B, or word pair A before B. Rank: your order (0 = closest), -1 none.</summary>
        internal sealed class LinkData
        {
            public string A, B;
            public bool Pair, Main;
            public double Weight;
            public int Rank = -1;
        }

        /// <summary>What you asked for on the map. Group: "means", "after", "next", "complete", "typed".</summary>
        internal sealed class EditRequest
        {
            public string Action;     // "up", "down", "remove", "add"
            public string Group;
            public Node Root, Child;  // Root: the word the column branches from; Child: null for "add"
            public List<Node> Siblings; // the whole group, in the order shown
        }

        public event Action<EditRequest> EditRequested;

        /// <summary>What the suggestion bar does with some Lao (from the bar's own logic, so the map always matches it).</summary>
        internal sealed class BarInfo
        {
            public List<string> Longer = new List<string>();      // words it offers for these letters, in its order
            public HashSet<string> LongerMine = new HashSet<string>(); // the ones you ranked
            public Dictionary<string, List<string>> Kids = new Dictionary<string, List<string>>(); // each one's longer words
            public List<string> Next = new List<string>();        // words it guesses after this word
            public HashSet<string> NextMine = new HashSet<string>();
        }

        /// <summary>Asked for every Lao word or letters a column branches from.</summary>
        public Func<string, BarInfo> BarFor;

        /// <summary>(Kept for the settings page; the map opens columns itself.)</summary>
        public event Action<string> TypingRequested;

        sealed class Link
        {
            public Node A, B;
            public bool Pair, Main;
            public double Weight;
            public int Rank;
        }

        sealed class Group
        {
            public string Key, Title;
            public bool Rankable;
            public List<Node> All = new List<Node>();
            public HashSet<string> Mine = new HashSet<string>(); // ids you ranked (the top one gets the thick line)
        }

        // One column: the word it branches from, its groups, and which of its words you opened.
        sealed class Column
        {
            public Node Parent;
            public List<Group> Groups = new List<Group>();
            public Node Chosen;
            public double X, Width;
        }

        // A chip on the map.
        sealed class Placed
        {
            public Node Node;         // null for a note or the "+ add" chip
            public string Text, Sub;  // Sub: the second line (karaoke)
            public Rect Box;
            public int Col;
            public Group Group;
            public bool Add, More, Chosen;
            public double Tail;       // room taken by the "3×" after the chip
        }

        readonly Dictionary<string, Node> nodes = new Dictionary<string, Node>();
        readonly Dictionary<Node, List<Link>> outs = new Dictionary<Node, List<Link>>();
        readonly Dictionary<Node, List<Link>> ins = new Dictionary<Node, List<Link>>();
        readonly List<Column> columns = new List<Column>();
        readonly List<Placed> placed = new List<Placed>();
        readonly List<Tuple<string, Point, int>> labels = new List<Tuple<string, Point, int>>();
        Node selected;
        Placed hovered;
        string hoveredTool;
        Point downAt, lastMouse;
        bool panning, moved;
        Size content;

        const int MaxPerGroup = 14;
        const double Row = 48, Top = 34, GroupGap = 22, ColumnGap = 96, Margin0 = 18;

        public Node Selected { get { return selected; } }
        public event Action<Node> SelectedChanged;
        public int Count { get { return nodes.Count; } }
        public bool CanGoBack { get { return columns.Count > 1 && columns[columns.Count - 2].Chosen != null; } }

        // The soft gold pulse on the path you took: its own small visual, so only it is redrawn as it pulses.
        readonly System.Windows.Shapes.Path pulse = new System.Windows.Shapes.Path
        {
            IsHitTestVisible = false, StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Stroke = new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E)),
        };

        public LaoMapView()
        {
            ClipToBounds = true;
            Focusable = true;
            AddVisualChild(pulse);
            IsVisibleChanged += delegate { Pulse(IsVisible); };
        }

        void Pulse(bool on)
        {
            if (!on) { pulse.BeginAnimation(OpacityProperty, null); return; }
            var a = new DoubleAnimation(0.15, 0.9, TimeSpan.FromSeconds(1.3)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() };
            Timeline.SetDesiredFrameRate(a, 24);
            pulse.BeginAnimation(OpacityProperty, a);
        }

        protected override int VisualChildrenCount { get { return 1; } }
        protected override Visual GetVisualChild(int index) { return pulse; }
        protected override Size MeasureOverride(Size availableSize) { pulse.Measure(availableSize); return content; }
        protected override Size ArrangeOverride(Size finalSize) { pulse.Arrange(new Rect(finalSize)); return finalSize; }

        // ---------- data ----------

        /// <summary>Show these words and links. The columns you opened stay open (an edit reloads everything).</summary>
        public void SetData(IList<Node> newNodes, IList<LinkData> newLinks)
        {
            nodes.Clear();
            outs.Clear();
            ins.Clear();
            foreach (var n in newNodes) nodes[n.Id] = n;
            foreach (var l in newLinks)
            {
                Node a, b;
                if (!nodes.TryGetValue(l.A, out a) || !nodes.TryGetValue(l.B, out b) || a == b) continue;
                var link = new Link { A = a, B = b, Pair = l.Pair, Main = l.Main, Weight = l.Weight, Rank = l.Rank };
                List(outs, a).Add(link);
                List(ins, b).Add(link);
            }
            texts.Clear();
            Rebuild();
        }

        static List<Link> List(Dictionary<Node, List<Link>> map, Node n)
        {
            List<Link> l;
            if (!map.TryGetValue(n, out l)) map[n] = l = new List<Link>();
            return l;
        }

        IEnumerable<Link> Out(Node n) { List<Link> l; return outs.TryGetValue(n, out l) ? l : Enumerable.Empty<Link>(); }
        IEnumerable<Link> In(Node n) { List<Link> l; return ins.TryGetValue(n, out l) ? l : Enumerable.Empty<Link>(); }

        Node Find(string id)
        {
            Node n;
            if (id == null) return null;
            if (nodes.TryGetValue(id, out n)) return n;
            if (id.StartsWith("w:")) return new Node { Id = id, Label = id.Substring(2), Lao = true, BuiltIn = true };
            if (id.StartsWith("p:")) return new Node { Id = id, Label = id.Substring(2), Lao = true };
            return null;
        }

        Node WordNode(string w) { return Find("w:" + w); }

        // ---------- columns ----------

        /// <summary>Start from this word (id "s:kh", "w:ຂ້ອຍ"): it's the first column, its branches the second.</summary>
        public void Select(string id, bool center)
        {
            var n = Find(id);
            if (n == null) return;
            StartFrom(n);
        }

        /// <summary>Start from letters you type in Lao (ຫຼ…): the second column is what the bar suggests for them.</summary>
        public void ShowTyping(string letters)
        {
            if (TypingLetters == letters) { Rebuild(); return; } // an edit: same columns, same place
            StartFrom(new Node { Id = "p:" + letters, Label = letters, Lao = true });
        }

        void StartFrom(Node n)
        {
            columns.Clear();
            var first = new Column();
            var g = new Group { Key = "start", Title = n.Id.StartsWith("p:") ? "you type" : n.Lao ? "word" : "spelling" };
            g.All.Add(n);
            first.Groups.Add(g);
            columns.Add(first);
            Open(0, n);
        }

        /// <summary>The letters the map starts from, or null.</summary>
        public string TypingLetters { get { return columns.Count > 0 && columns[0].Chosen != null && columns[0].Chosen.Id.StartsWith("p:") ? columns[0].Chosen.Label : null; } }

        // Open a word: it becomes the chosen one of its column, and its branches the next column.
        void Open(int col, Node n)
        {
            if (columns.Count > col + 1) columns.RemoveRange(col + 1, columns.Count - col - 1);
            columns[col].Chosen = n;
            var next = Branches(n);
            if (next.Groups.Count > 0) columns.Add(next);
            selected = n;
            hovered = null;
            Layout();
            if (SelectedChanged != null) SelectedChanged(n);
            // Show the new column.
            var last = columns[columns.Count - 1];
            Dispatcher.BeginInvoke(new Action(() => BringIntoView(new Rect(Math.Max(0, last.X - 120), 0, last.Width + 160, Math.Min(content.Height, 200)))),
                System.Windows.Threading.DispatcherPriority.Loaded);
        }

        /// <summary>Back: close the last column.</summary>
        public void Back()
        {
            if (columns.Count < 2) { ResetView(); return; }
            columns.RemoveAt(columns.Count - 1);
            var last = columns[columns.Count - 1];
            last.Chosen = null;
            selected = columns.Count >= 2 ? columns[columns.Count - 2].Chosen : null;
            Layout();
            if (SelectedChanged != null) SelectedChanged(selected);
        }

        /// <summary>The start: your most used words.</summary>
        public void ResetView()
        {
            columns.Clear();
            selected = null;
            Rebuild();
            if (SelectedChanged != null) SelectedChanged(null);
        }

        /// <summary>Lay the map out again (what the bar does may have changed).</summary>
        public void Relayout() { Rebuild(); }

        // Recompute every column from its word (data changed), keeping what you opened.
        void Rebuild()
        {
            if (columns.Count == 0)
            {
                // The start: your most used words (spellings and Lao words), or with only built-in ones, those with most meanings.
                var top = nodes.Values.OrderBy(n => n.BuiltIn).ThenByDescending(n => n.Weight).ThenByDescending(n => Out(n).Count())
                               .ThenBy(n => n.Label, StringComparer.Ordinal).Take(40).ToList();
                var start = new Column();
                var g = new Group { Key = "top", Title = "most used" };
                g.All.AddRange(top);
                start.Groups.Add(g);
                if (top.Count > 0) columns.Add(start);
            }
            else
            {
                for (int i = 1; i < columns.Count; i++)
                {
                    var parent = columns[i - 1].Chosen;
                    if (parent == null) { columns.RemoveRange(i, columns.Count - i); break; }
                    var fresh = Branches(parent);
                    var keep = columns[i].Chosen;
                    columns[i] = fresh;
                    if (keep != null) fresh.Chosen = fresh.Groups.SelectMany(gr => gr.All).FirstOrDefault(n => n.Id == keep.Id);
                    if (fresh.Chosen == null && i + 1 < columns.Count) { columns.RemoveRange(i + 1, columns.Count - i - 1); break; }
                }
            }
            Layout();
        }

        // ---------- what a word branches into ----------

        static List<Tuple<Node, Link>> Ranked(IEnumerable<Tuple<Node, Link>> items)
        {
            return items.GroupBy(t => t.Item1).Select(g => g.OrderByDescending(t => t.Item2.Main).First())
                        .OrderBy(t => t.Item2.Rank >= 0 ? 0 : 1).ThenBy(t => t.Item2.Rank)
                        .ThenByDescending(t => t.Item2.Main).ThenByDescending(t => t.Item2.Weight + t.Item1.Weight * 0.1)
                        .ThenBy(t => t.Item1.BuiltIn).ThenBy(t => t.Item1.Label, StringComparer.Ordinal).ToList();
        }

        Column Branches(Node n)
        {
            var col = new Column { Parent = n };
            if (!n.Lao)
            {
                var g = new Group { Key = "means", Title = "means", Rankable = true };
                var m = Ranked(Out(n).Where(l => !l.Pair).Select(l => Tuple.Create(l.B, l)));
                g.All.AddRange(m.Select(t => t.Item1));
                if (m.Count > 0 && m[0].Item2.Main) g.Mine.Add(m[0].Item1.Id);
                col.Groups.Add(g);
                return col;
            }
            var bar = BarFor != null ? BarFor(n.Label) : null;
            bool letters = n.Id.StartsWith("p:");
            // What comes after it: what the bar guesses (your ranking first), plus pairs it knows.
            var next = new List<string>();
            if (bar != null) next.AddRange(bar.Next);
            if (!letters) next.AddRange(Ranked(Out(n).Where(l => l.Pair).Select(l => Tuple.Create(l.B, l))).Select(t => t.Item1.Label).Where(w => !next.Contains(w)));
            var longer = bar != null ? bar.Longer : new List<string>();
            if (letters)
            {
                col.Groups.Add(MakeGroup("complete", "the bar suggests", longer, bar != null ? bar.LongerMine : null));
                if (next.Count > 0) col.Groups.Add(MakeGroup("next", "comes next", next, bar != null ? bar.NextMine : null));
            }
            else
            {
                col.Groups.Add(MakeGroup("after", "comes next", next, bar != null ? bar.NextMine : null));
                if (longer.Count > 0) col.Groups.Add(MakeGroup("complete", "longer words", longer, bar != null ? bar.LongerMine : null));
                var typed = Ranked(In(n).Where(l => !l.Pair).Select(l => Tuple.Create(l.A, l))).Select(t => t.Item1).ToList();
                var tg = new Group { Key = "typed", Title = "you type it" };
                tg.All.AddRange(typed);
                col.Groups.Add(tg);
            }
            return col;
        }

        Group MakeGroup(string key, string title, IEnumerable<string> words, HashSet<string> mine)
        {
            var g = new Group { Key = key, Title = title, Rankable = true };
            foreach (string w in words.Distinct())
            {
                var node = WordNode(w);
                g.All.Add(node);
                if (mine != null && mine.Contains(w) && g.All.Count == 1) g.Mine.Add(node.Id);
            }
            return g;
        }

        // ---------- layout ----------

        static readonly Dictionary<string, string> sayCache = new Dictionary<string, string>();
        static string Say(string lao)
        {
            string s;
            if (sayCache.TryGetValue(lao, out s)) return s;
            var k = LaoIpa.KaraokeOf(lao);
            s = k.Count == 0 ? null : k[0];
            if (sayCache.Count > 5000) sayCache.Clear();
            sayCache[lao] = s;
            return s;
        }

        Placed Chip(Node n, string text, bool small = false)
        {
            var ft = TextOf(text, n != null && n.Lao, false, small);
            double pad = small ? 10 : 13;
            double tail = n != null && n.Weight >= 1 ? TextOf(((int)n.Weight) + "×", false, false, true).Width + 10 : 0;
            string sub = n != null && n.Lao && !small && !n.Id.StartsWith("p:") ? Say(n.Label) : null;
            double w = ft.Width, h = ft.Height;
            if (sub != null) { var st = TextOf(sub, false, false, true); w = Math.Max(w, st.Width); h += st.Height - 2; }
            return new Placed { Node = n, Text = text, Sub = sub, Tail = tail, Box = new Rect(0, 0, w + 2 * pad, h + (small ? 6 : 9)) };
        }

        void Layout()
        {
            placed.Clear();
            labels.Clear();
            hovered = null;
            hoveredTool = null;
            double x = Margin0, height = 0;
            for (int c = 0; c < columns.Count; c++)
            {
                var col = columns[c];
                col.X = x;
                double y = Top, width = 120;
                bool editable = col.Parent != null;
                foreach (var g in col.Groups)
                {
                    labels.Add(Tuple.Create(g.Title, new Point(x, y - 6), c));
                    var shown = g.All.Take(g.Key == "complete" && col.Parent != null && !col.Parent.Id.StartsWith("p:") ? 8 : MaxPerGroup).ToList();
                    foreach (var n in shown)
                    {
                        string text = n.Id.StartsWith("p:") ? n.Label + "…" : n.Label;
                        var p = Chip(n, text);
                        p.Col = c;
                        p.Group = editable && g.Key != "typed" ? g : null;
                        p.Chosen = col.Chosen != null && col.Chosen.Id == n.Id;
                        p.Box = new Rect(x, y + (Row - p.Box.Height) / 2, p.Box.Width, p.Box.Height);
                        placed.Add(p);
                        width = Math.Max(width, p.Box.Width + p.Tail);
                        y += Row;
                    }
                    if (g.All.Count > shown.Count)
                    {
                        var more = Chip(null, "+ " + (g.All.Count - shown.Count) + " more", true);
                        more.Col = c; more.More = true;
                        more.Box = new Rect(x, y + 2, more.Box.Width, more.Box.Height);
                        placed.Add(more);
                        y += 30;
                    }
                    if (editable && g.Rankable)
                    {
                        var add = Chip(null, "+ add", true);
                        add.Col = c; add.Add = true; add.Group = g;
                        add.Box = new Rect(x, y + 2, add.Box.Width, add.Box.Height);
                        placed.Add(add);
                        y += 32;
                    }
                    if (shown.Count == 0 && !(editable && g.Rankable))
                    {
                        var none = Chip(null, "nothing yet", true);
                        none.Col = c;
                        none.Box = new Rect(x, y + 2, none.Box.Width, none.Box.Height);
                        placed.Add(none);
                        y += 30;
                    }
                    y += GroupGap;
                }
                col.Width = width;
                height = Math.Max(height, y);
                x += width + ColumnGap;
            }
            content = new Size(Math.Max(x - ColumnGap + Margin0 + 40, 200), Math.Max(height + 10, 200));
            InvalidateMeasure();
            InvalidateVisual();
        }

        // The hover toolbar over an editable chip: ▲ ▼ ✕ for ranked groups.
        List<Tuple<string, Rect>> Tools(Placed p)
        {
            var list = new List<Tuple<string, Rect>>();
            if (p == null || p.Group == null || p.Add || p.Node == null) return list;
            var names = p.Group.Rankable ? new[] { "up", "down", "remove" } : new[] { "remove" };
            const double w = 22, h = 20;
            double x = p.Box.Right + p.Tail + 2, y = p.Box.Top + (p.Box.Height - h) / 2;
            foreach (string n in names) { list.Add(Tuple.Create(n, new Rect(x, y, w - 2, h))); x += w; }
            return list;
        }

        // ---------- drawing ----------

        readonly Dictionary<string, FormattedText> texts = new Dictionary<string, FormattedText>();
        bool darkMade;

        static Color C(uint argb) { return Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb); }
        static Color A(Color c, byte a) { return Color.FromArgb(a, c.R, c.G, c.B); }
        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        static Pen P(Color c, double w, DashStyle dash = null) { var p = new Pen(B(c), w) { DashStyle = dash ?? DashStyles.Solid, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

        Color ink, laoColor, spellColor, gold;
        SolidColorBrush textBrush, textFaint, laoChip, spellChip, plainChip, hoverChip, chosenChip, toolFill, toolHot, dangerHot;
        Pen linkPen, mainPen, goldPen, laoEdge, spellEdge, chosenEdge, addEdge;

        void MakeBrushes()
        {
            bool dark = Fluent.Dark;
            darkMade = dark;
            laoColor = dark ? C(0xFFE0707F) : C(0xFFB5485A);
            spellColor = dark ? C(0xFFB89BE0) : C(0xFF8E62B5);
            ink = dark ? C(0xFFFFFFFF) : C(0xFF1F1A17);
            gold = C(0xFFF2C14E);
            textBrush = B(ink);
            textFaint = B(A(ink, 140));
            laoChip = B(A(laoColor, dark ? (byte)38 : (byte)30));
            spellChip = B(A(spellColor, dark ? (byte)38 : (byte)30));
            plainChip = B(A(ink, 12));
            hoverChip = B(A(ink, 34));
            chosenChip = B(dark ? C(0xFF3A3528) : C(0xFFFFF4DA));
            toolFill = B(dark ? C(0xFF3A3A40) : C(0xFFF1EEE8));
            toolHot = B(dark ? C(0xFF55555E) : C(0xFFDCD7CE));
            dangerHot = B(A(laoColor, 200));
            linkPen = P(A(ink, 70), 1.1);
            mainPen = P(A(laoColor, 220), 2.2);
            goldPen = P(A(gold, 170), 2.4);
            laoEdge = P(A(laoColor, 150), 1);
            spellEdge = P(A(spellColor, 170), 1.2);
            chosenEdge = P(gold, 2);
            addEdge = P(A(ink, 90), 1, new DashStyle(new double[] { 2, 2 }, 0));
        }

        FormattedText TextOf(string text, bool lao, bool big, bool small)
        {
            string key = (big ? "R" : small ? "S" : "N") + (lao ? "L" : "K") + text;
            FormattedText ft;
            if (!texts.TryGetValue(key, out ft))
            {
                ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI, Leelawadee UI"), FontStyles.Normal, lao ? FontWeights.Normal : FontWeights.SemiBold, FontStretches.Normal),
                    big ? 20 : small ? 12.5 : lao ? 15 : 13.5, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                texts[key] = ft;
            }
            return ft;
        }

        FormattedText IconOf(string tool)
        {
            string key = "I" + tool;
            FormattedText ft;
            if (!texts.TryGetValue(key, out ft))
            {
                string glyph = tool == "up" ? "" : tool == "down" ? "" : "";
                ft = new FormattedText(glyph, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                    10, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                texts[key] = ft;
            }
            return ft;
        }

        // How visible a column is: the last two fully, older ones greyer the further left (never below 35%).
        double Fade(int col) { int back = columns.Count - 2 - col; return back <= 0 ? 1 : Math.Max(0.35, 1 - 0.2 * back); }

        static Geometry Curve(Point a, Point b)
        {
            double mx = (a.X + b.X) / 2;
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(a, false, false);
                c.BezierTo(new Point(mx, a.Y), new Point(mx, b.Y), b, true, false);
            }
            g.Freeze();
            return g;
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (textBrush == null || darkMade != Fluent.Dark) MakeBrushes();
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Math.Max(ActualWidth, content.Width), Math.Max(ActualHeight, content.Height)));
            var gold = new GeometryGroup();
            // Lines: from the word you opened in each column to every branch in the next one.
            for (int c = 0; c + 1 < columns.Count; c++)
            {
                var from = placed.FirstOrDefault(p => p.Col == c && p.Chosen);
                if (from == null) continue;
                var a = new Point(from.Box.Right + from.Tail, from.Box.Top + from.Box.Height / 2);
                dc.PushOpacity(Fade(c + 1) * 0.9);
                foreach (var p in placed.Where(p => p.Col == c + 1 && p.Node != null))
                {
                    var g = Curve(a, new Point(p.Box.Left, p.Box.Top + p.Box.Height / 2));
                    bool top = p.Group != null && p.Group.Mine.Contains(p.Node.Id);
                    dc.DrawGeometry(null, p.Chosen ? goldPen : top ? mainPen : linkPen, g);
                    if (p.Chosen) gold.Children.Add(g);
                }
                dc.Pop();
            }
            // Group names above each group.
            foreach (var l in labels)
            {
                var ft = TextOf(l.Item1.ToUpperInvariant(), false, false, true);
                ft.SetForegroundBrush(textFaint);
                dc.PushOpacity(Fade(l.Item3));
                dc.DrawText(ft, new Point(l.Item2.X, l.Item2.Y - ft.Height));
                dc.Pop();
            }
            // Chips.
            foreach (var p in placed)
            {
                dc.PushOpacity(Fade(p.Col));
                var ft = TextOf(p.Text, p.Node != null && p.Node.Lao, false, p.Node == null);
                bool faint = p.Node == null && !(p.Add && p == hovered) || p.Node != null && p.Node.BuiltIn && !p.Chosen;
                Brush fill = p.Chosen ? chosenChip : p == hovered ? hoverChip : p.Node == null ? (p.Add ? null : plainChip) : p.Node.Lao ? laoChip : spellChip;
                Pen edge = p.Chosen ? chosenEdge : p.Add ? addEdge : p.Node == null ? null : p.Node.Lao ? laoEdge : spellEdge;
                double r = p.Box.Height / 2;
                dc.DrawRoundedRectangle(fill, edge, p.Box, r, r);
                ft.SetForegroundBrush(faint ? textFaint : textBrush);
                if (p.Sub == null) dc.DrawText(ft, new Point(p.Box.X + (p.Box.Width - ft.Width) / 2, p.Box.Y + (p.Box.Height - ft.Height) / 2));
                else
                {
                    var st = TextOf(p.Sub, false, false, true);
                    double top = p.Box.Y + (p.Box.Height - ft.Height - st.Height + 2) / 2;
                    dc.DrawText(ft, new Point(p.Box.X + (p.Box.Width - ft.Width) / 2, top));
                    st.SetForegroundBrush(textFaint);
                    dc.DrawText(st, new Point(p.Box.X + (p.Box.Width - st.Width) / 2, top + ft.Height - 2));
                }
                if (p.Node != null && p.Node.Weight >= 1)
                {
                    var n = TextOf(((int)p.Node.Weight) + "×", false, false, true);
                    n.SetForegroundBrush(textFaint);
                    dc.DrawText(n, new Point(p.Box.Right + 6, p.Box.Y + (p.Box.Height - n.Height) / 2));
                }
                dc.Pop();
            }
            // The hovered chip's toolbar, on top.
            foreach (var t in Tools(hovered))
            {
                bool hot = t.Item1 == hoveredTool;
                dc.DrawRoundedRectangle(hot ? (t.Item1 == "remove" ? dangerHot : toolHot) : toolFill, null, t.Item2, 5, 5);
                var ic = IconOf(t.Item1);
                ic.SetForegroundBrush(textBrush);
                dc.DrawText(ic, new Point(t.Item2.X + (t.Item2.Width - ic.Width) / 2, t.Item2.Y + (t.Item2.Height - ic.Height) / 2));
            }
            pulse.Data = gold;
        }

        /// <summary>For screenshots: click this word in the last column (or its first word with "*").</summary>
        public void DevOpen(string id)
        {
            int last = columns.Count - 1;
            var p = placed.FirstOrDefault(x => x.Col == last && x.Node != null && (id == "*" || x.Node.Id == id));
            if (p != null) Open(last, p.Node);
        }

        /// <summary>For screenshots: show the hover toolbar on this word's branch.</summary>
        public void DevHover(string id)
        {
            hovered = placed.LastOrDefault(p => p.Node != null && p.Node.Id == id && p.Group != null);
            hoveredTool = "up";
            InvalidateVisual();
        }

        // ---------- mouse ----------

        Placed Hit(Point w, out string tool)
        {
            tool = null;
            var tools = Tools(hovered);
            foreach (var t in tools)
                if (t.Item2.Contains(w)) { tool = t.Item1; return hovered; }
            if (tools.Count > 0 && hovered != null)
            {
                var strip = tools.Select(t => t.Item2).Aggregate(Rect.Union);
                strip.Union(hovered.Box);
                strip.Inflate(3, 3);
                if (strip.Contains(w)) return hovered;
            }
            for (int i = placed.Count - 1; i >= 0; i--)
                if ((placed[i].Node != null || placed[i].Add) && placed[i].Box.Contains(w)) return placed[i];
            return null;
        }

        ScrollViewer Scroller
        {
            get
            {
                DependencyObject d = this;
                while (d != null && !(d is ScrollViewer)) d = VisualTreeHelper.GetParent(d);
                return d as ScrollViewer;
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            var sv = Scroller;
            downAt = lastMouse = sv != null ? e.GetPosition(sv) : e.GetPosition(this);
            moved = false;
            panning = true;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            var sv = Scroller;
            var screen = sv != null ? e.GetPosition(sv) : e.GetPosition(this);
            if (panning && e.LeftButton == MouseButtonState.Pressed)
            {
                if ((screen - downAt).Length > 4) moved = true;
                if (moved && sv != null)
                {
                    sv.ScrollToHorizontalOffset(sv.HorizontalOffset - (screen.X - lastMouse.X));
                    sv.ScrollToVerticalOffset(sv.VerticalOffset - (screen.Y - lastMouse.Y));
                }
            }
            else
            {
                string tool;
                var h = Hit(e.GetPosition(this), out tool);
                if (h != hovered || tool != hoveredTool) { hovered = h; hoveredTool = tool; InvalidateVisual(); }
                Cursor = h != null ? Cursors.Hand : Cursors.Arrow;
                ToolTip = tool == "up" ? "Closer: rank it higher" : tool == "down" ? "Further: rank it lower" : tool == "remove" ? "Remove this connection" : null;
            }
            lastMouse = screen;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            panning = false;
            ReleaseMouseCapture();
            if (moved) return;
            string tool;
            var h = Hit(e.GetPosition(this), out tool);
            if (h == null) return;
            if (tool != null || h.Add)
            {
                var col = columns[h.Col];
                if (EditRequested != null && col.Parent != null)
                    EditRequested(new EditRequest { Action = tool ?? "add", Group = h.Group.Key, Root = col.Parent, Child = h.Add ? null : h.Node, Siblings = h.Group.All });
                return;
            }
            if (h.Node != null) Open(h.Col, h.Node);
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            // Like a tech tree: the wheel scrolls left/right; Shift+wheel up/down.
            var sv = Scroller;
            if (sv == null) return;
            if (System.Windows.Input.Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta);
            else sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
            e.Handled = true;
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.XButton1) { Back(); e.Handled = true; }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Back) { Back(); e.Handled = true; }
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            if (hovered != null) { hovered = null; hoveredTool = null; InvalidateVisual(); }
        }
    }
}
