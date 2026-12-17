using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PredictiveText.Ui;

namespace PredictiveText
{
    /// <summary>The "Lao words" page: the map of your karaoke spellings and Lao words, and editing them.</summary>
    internal partial class SettingsWindow
    {
        bool mapQueued;

        void PredictThai_Click(object sender, RoutedEventArgs e) { engine.Settings.PredictThai(); }

        void InitLaoPage()
        {
            engine.LaoMemory.Changed += OnLaoMemoryChanged;
            Closed += delegate { engine.LaoMemory.Changed -= OnLaoMemoryChanged; };
            Map.SelectedChanged += delegate { RefreshDetail(); };
            Map.EditRequested += OnMapEdit;
            Map.TypingRequested += letters => ShowTyping(letters);
            Map.BarFor = BarFor;
            // Back from typing somewhere else: what it learned there shows here too.
            Activated += delegate { if (PageLao.Visibility == Visibility.Visible) RefreshMap(); };
        }

        void OnLaoMemoryChanged()
        {
            // Learned while you type (or edited here): redraw once, if the page is open.
            if (mapQueued || PageLao.Visibility != Visibility.Visible) return;
            mapQueued = true;
            Dispatcher.BeginInvoke(new Action(delegate { mapQueued = false; RefreshMap(); }), System.Windows.Threading.DispatcherPriority.Background);
        }

        static readonly Dictionary<string, string[]> builtInSpellings = Karaoke.BuiltInSpellings.ToDictionary(kv => kv.Key, kv => kv.Value);

        /// <summary>A spelling's meanings, usual first (yours if you changed them).</summary>
        string[] MeaningsOf(string spelling)
        {
            if (engine.Karaoke != null) return engine.Karaoke.MeaningsFor(spelling);
            string[] m = engine.LaoMemory.MeaningsOf(spelling);
            if (m != null) return m;
            return builtInSpellings.TryGetValue(spelling, out m) ? m : new string[0];
        }

        /// <summary>Meanings in the order the converter weighs them: your order, nudged by how often you picked each.</summary>
        List<string> RankedMeanings(string spelling, IEnumerable<string> extra)
        {
            var mem = engine.LaoMemory;
            var list = MeaningsOf(spelling).ToList();
            foreach (string w in extra) if (!list.Contains(w)) list.Add(w);
            return list.Select((w, i) => new { w, score = -0.5 * i + 0.5 * Math.Log(1 + mem.Uses(spelling, w)) })
                       .OrderByDescending(x => x.score).Select(x => x.w).ToList();
        }

        void RefreshMap()
        {
            var mem = engine.LaoMemory;
            bool builtIn = MapBuiltIn.IsChecked == true;
            bool spellings = true, pairs = true; // the map shows both (the old Everything / Spellings / Word pairs tabs are gone)
            var nodes = new Dictionary<string, LaoMapView.Node>();
            var links = new List<LaoMapView.LinkData>();
            Func<string, bool, LaoMapView.Node> node = (label, lao) =>
            {
                string id = (lao ? "w:" : "s:") + label;
                LaoMapView.Node n;
                if (!nodes.TryGetValue(id, out n)) nodes[id] = n = new LaoMapView.Node { Id = id, Label = label, Lao = lao, BuiltIn = true };
                return n;
            };

            if (spellings)
            {
                var used = new Dictionary<string, HashSet<string>>();
                foreach (var kv in mem.UsedSpellings())
                {
                    if (!used.ContainsKey(kv.Key)) used[kv.Key] = new HashSet<string>();
                    used[kv.Key].Add(kv.Value);
                }
                var all = new HashSet<string>(used.Keys.Concat(mem.EditedSpellings()));
                if (builtIn) foreach (var kv in builtInSpellings) all.Add(kv.Key);
                var edited = new HashSet<string>(mem.EditedSpellings());
                foreach (string sp in all)
                {
                    HashSet<string> mine;
                    used.TryGetValue(sp, out mine);
                    var meanings = RankedMeanings(sp, mine ?? Enumerable.Empty<string>());
                    if (meanings.Count == 0) continue;
                    var s = node(sp, false);
                    bool yours = mine != null || edited.Contains(sp);
                    s.BuiltIn = !yours;
                    for (int i = 0; i < meanings.Count; i++)
                    {
                        int uses = mem.Uses(sp, meanings[i]);
                        var w = node(meanings[i], true);
                        s.Weight += uses;
                        w.Weight += uses;
                        if (yours) w.BuiltIn = false;
                        links.Add(new LaoMapView.LinkData { A = s.Id, B = w.Id, Main = i == 0, Weight = uses, Rank = i });
                    }
                }
            }
            if (pairs)
            {
                var seen = new HashSet<string>();
                Action<string, double, bool> pair = (key, weight, yours) =>
                {
                    if (!seen.Add(key)) return;
                    int bar = key.IndexOf('|');
                    string a = key.Substring(0, bar), b = key.Substring(bar + 1);
                    if (mem.RemovedPair(a, b)) return;
                    var na = node(a, true);
                    var nb = node(b, true);
                    if (yours) { na.BuiltIn = nb.BuiltIn = false; na.Weight += weight * 0.5; nb.Weight += weight * 0.5; }
                    links.Add(new LaoMapView.LinkData { A = na.Id, B = nb.Id, Pair = true, Weight = weight, Rank = mem.PairRank(a, b) });
                };
                foreach (var kv in mem.UsedPairList()) if (kv.Value >= 1) pair(kv.Key, kv.Value, true);
                foreach (string key in mem.AddedPairs()) pair(key, 1, true);
                if (builtIn) foreach (string key in Karaoke.BuiltInPairs) pair(key, 0, false);
            }
            Map.SetData(nodes.Values.ToList(), links);
            MapEmpty.Visibility = nodes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            RefreshDetail();
        }

        void MapFilter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) RefreshMap(); }


        // ---------- editing on the tree ----------

        void OnMapEdit(LaoMapView.EditRequest r)
        {
            var mem = engine.LaoMemory;
            string root = r.Root.Label;
            var order = r.Siblings.Select(n => n.Label).ToList();
            Action<int> move = step =>
            {
                int i = order.IndexOf(r.Child.Label), j = i + step;
                if (i < 0 || j < 0 || j >= order.Count) return;
                order.RemoveAt(i);
                order.Insert(j, r.Child.Label);
            };
            switch (r.Group)
            {
                case "next": // words after the root word (the typing view): your ranking of them
                    if (r.Action == "remove") mem.RemovePair(root, r.Child.Label);
                    else if (r.Action == "add") Ask("A word that comes after " + root, true, x => mem.SetPairOrder(root, order.Concat(new[] { x })));
                    else { move(r.Action == "up" ? -1 : 1); mem.SetPairOrder(root, order); }
                    break;
                case "complete": // root is letters you type; the branches what the bar offers for them
                    if (r.Action == "remove") mem.RemoveCompletion(root, r.Child.Label);
                    else if (r.Action == "add")
                        Ask("A word that starts with " + root, true, x => mem.SetCompletionOrder(root, order.Concat(new[] { x })),
                            x => x.StartsWith(root, StringComparison.Ordinal) && x.Length > root.Length ? null : "It has to start with " + root);
                    else { move(r.Action == "up" ? -1 : 1); mem.SetCompletionOrder(root, order); }
                    break;
                case "means": // root is a spelling, the branches its meanings
                    if (r.Action == "remove") mem.RemoveMeaning(root, r.Child.Label);
                    else if (r.Action == "add") Ask("Another meaning of " + root + " (Lao)", true, w => mem.SetMeanings(root, order.Concat(new[] { w }), false));
                    else { move(r.Action == "up" ? -1 : 1); mem.SetMeanings(root, order, true); }
                    break;
                case "after": // words after the root Lao word
                    if (r.Action == "remove") mem.RemovePair(root, r.Child.Label);
                    else if (r.Action == "add") Ask("A word that comes after " + root, true, w => mem.SetPairOrder(root, mem.PairOrderOf(root).Concat(new[] { w })));
                    else { move(r.Action == "up" ? -1 : 1); mem.SetPairOrder(root, order); }
                    break;
                case "before":
                    if (r.Action == "remove") mem.RemovePair(r.Child.Label, root);
                    else if (r.Action == "add") Ask("A word that comes before " + root, true, w => mem.AddPair(w, root));
                    break;
                case "typed": // spellings that mean the root Lao word
                    if (r.Action == "remove") mem.RemoveMeaning(r.Child.Label, root);
                    else if (r.Action == "add")
                        Ask("How you type " + root + " (English letters)", false, sp =>
                        {
                            sp = sp.ToLowerInvariant();
                            var m = MeaningsOf(sp).ToList();
                            if (!m.Contains(root)) m.Add(root);
                            mem.SetMeanings(sp, m, false);
                        });
                    break;
            }
        }

        /// <summary>A small box at the mouse; Enter gives the text to <paramref name="done"/>, Esc or clicking away cancels.</summary>
        void Ask(string prompt, bool lao, Action<string> done, Func<string, string> check = null)
        {
            var box = new TextBox { Width = 240, Tag = prompt, Style = (Style)FindResource(typeof(TextBox)) };
            var hint = new TextBlock { Text = prompt, Style = (Style)FindResource("CardDesc"), Margin = new Thickness(0, 0, 0, 6) };
            var panel = new StackPanel();
            panel.Children.Add(hint);
            panel.Children.Add(box);
            var pop = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = Map, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true,
                Child = new Border { Background = Res("WindowFill"), BorderBrush = Res("CardStroke"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Child = panel },
            };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape) { pop.IsOpen = false; e.Handled = true; return; }
                if (e.Key != Key.Enter) return;
                string t = box.Text.Trim();
                bool ok = t.Length > 0 && (lao ? t.Any(TextBuffer.IsThaiLao) : t.Any(ch => ch < 128 && char.IsLetter(ch)) && !t.Any(TextBuffer.IsThaiLao));
                if (!ok) { hint.Text = lao ? "Type it in Lao" : "Type it in English letters"; return; }
                string value = lao ? Karaoke.Proper(t.Replace(" ", "")) : t;
                string problem = check != null ? check(value) : null;
                if (problem != null) { hint.Text = problem; return; }
                pop.IsOpen = false;
                done(value);
            };
            pop.Opened += delegate { box.Focus(); System.Windows.Input.Keyboard.Focus(box); };
            pop.IsOpen = true;
        }

        void MapCenter_Click(object sender, RoutedEventArgs e) { Map.ResetView(); }

        /// <summary>The typing view: these Lao letters and what the bar offers for them (your ranking first).</summary>
        void ShowTyping(string letters)
        {
            engine.EnsureKaraoke(); // the converter's word knowledge, once it has loaded
            Map.ShowTyping(Karaoke.Proper(letters));
        }

        bool barRetry;

        /// <summary>What the bar does with this Lao (the same code the bar uses), for the tree.</summary>
        LaoMapView.BarInfo BarFor(string letters)
        {
            var mem = engine.LaoMemory;
            var k = engine.Karaoke;
            bool ready = k != null && k.Ready;
            var info = new LaoMapView.BarInfo();
            info.Longer = LaoSuggest.Completions(engine.Model, k, letters, null, null, 12, mem);
            info.LongerMine = new HashSet<string>(mem.RankedCompletions(letters));
            // Each word's own longer words, one step on (ຫຼາຍ → ຫຼາຍຂຶ້ນ).
            foreach (string w in info.Longer.Take(8)) info.Kids[w] = LaoSuggest.Completions(engine.Model, k, w, null, null, 3, mem);
            // A whole word (not just its first letters): also what comes after it. A word the lists only know in parts
            // counts when every part is a real word (ຫຼາຍຄົນ = ຫຼາຍ + ຄົນ).
            Func<string, bool> real = w => ready ? (k.IsRealWord(w) && !k.IsFragment(w)) || k.IsEveryday(w) : engine.Model.Knows(w) && w.Length >= 3;
            var parts = Segmenter.Words(letters);
            bool word = real(letters) || (parts.Count >= 2 && parts.All(real)) || engine.Model.Uses(letters) > 0 || mem.PairOrderOf(letters).Count > 0
                        || mem.EditedSpellings().Any(sp => (mem.MeaningsOf(sp) ?? new string[0]).Contains(letters));
            if (word) info.Next = LaoSuggest.NextWords(engine.Model, k, letters, null, 12, mem);
            info.NextMine = new HashSet<string>(mem.PairOrderOf(letters));
            // The converter loads in the background: lay the tree out again once it can tell words from pieces of words.
            if (!ready && !barRetry)
            {
                barRetry = true;
                var again = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                int tries = 0;
                again.Tick += delegate
                {
                    var kk = engine.Karaoke;
                    if (++tries > 60) { again.Stop(); barRetry = false; return; } // never ready (it can be turned off)
                    if (kk == null || !kk.Ready) return;
                    again.Stop();
                    barRetry = false;
                    Map.Relayout();
                };
                again.Start();
            }
            return info;
        }

        /// <summary>For screenshots: the typing view for these letters.</summary>
        internal void DevTyping(string letters) { ShowTyping(letters); }

        void MapSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Lao letters: show what the bar offers for them as you type.
            string q = MapSearch.Text.Trim();
            if (IsLoaded && q.Length > 0 && q.All(ch => TextBuffer.IsThaiLao(ch) || ch == ' ') && q.Any(TextBuffer.IsThaiLao)) ShowTyping(q.Replace(" ", ""));
        }

        void MapSearch_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            string q = MapSearch.Text.Trim();
            if (q.Length == 0) return;
            if (q.Any(TextBuffer.IsThaiLao)) { ShowTyping(q.Replace(" ", "")); return; }
            string id = (Segmenter.IsComplex(q) ? "w:" : "s:") + (Segmenter.IsComplex(q) ? q : q.ToLowerInvariant());
            Map.Select(id, true);
            if (Map.Selected == null && MapBuiltIn.IsChecked != true)
            {
                // Not one of yours: look in everything it knows.
                MapBuiltIn.IsChecked = true;
                Map.Select(id, true);
            }
        }

        void TeachLao_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Teach_Add_Click(sender, e); }

        void Teach_Add_Click(object sender, RoutedEventArgs e)
        {
            string typed = TeachSpelling.Text.Trim(), lao = TeachLao.Text.Trim();
            if (typed.Length == 0 || lao.Length == 0 || !typed.Any(c => c < 128 && char.IsLetter(c)) || !lao.Any(TextBuffer.IsThaiLao)) return;
            var mem = engine.LaoMemory;
            var spellings = typed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant().Trim('?', '!', '.', ',')).Where(w => w.Length > 0).ToList();
            var words = Segmenter.Words(lao.Replace(" ", "")).Where(Segmenter.IsComplex).ToList();
            if (spellings.Count == 1 && !typed.Contains(' ')) words = new List<string> { lao.Replace(" ", "") };
            string note;
            if (words.Count == 1 && spellings.Count > 1)
            {
                // Several typed words, one Lao word ("ka jai" → ກະຈາຍ): one spelling.
                string key = string.Join(" ", spellings);
                var meanings = MeaningsOf(key).ToList();
                meanings.Remove(words[0]);
                meanings.Insert(0, words[0]);
                mem.SetMeanings(key, meanings, true);
                note = "Learned \"" + key + "\" → " + words[0] + ".";
                spellings = new List<string> { key };
            }
            else if (spellings.Count == words.Count)
            {
                // Word by word: each spelling means its word (added to its meanings, first if it's a single word).
                for (int i = 0; i < words.Count; i++)
                {
                    var meanings = MeaningsOf(spellings[i]).ToList();
                    if (spellings.Count == 1) { meanings.Remove(words[i]); meanings.Insert(0, words[i]); mem.SetMeanings(spellings[i], meanings, true); }
                    else if (!meanings.Contains(words[i])) { meanings.Add(words[i]); mem.SetMeanings(spellings[i], meanings, false); }
                    mem.Learned(spellings[i], words[i], 3);
                }
                note = "Learned " + string.Join(", ", spellings.Select((sp, i) => sp + " → " + words[i])) + ".";
            }
            else note = "Learned which words go together (it couldn't match each of the " + spellings.Count + " typed words to the " + words.Count + " Lao words).";
            for (int i = 0; i + 1 < words.Count; i++) mem.AddPair(words[i], words[i + 1]);
            if (engine.Karaoke != null)
            {
                double c;
                note += "\nNow \"" + typed + "\" gives: " + engine.Karaoke.Convert(typed, out c);
            }
            TeachResult.Text = note;
            TeachResult.Visibility = Visibility.Visible;
            TeachSpelling.Clear();
            TeachLao.Clear();
            RefreshMap();
            Map.Select(spellings.Count == 1 ? "s:" + spellings[0] : "w:" + words.FirstOrDefault(), true);
        }

        /// <summary>"Doesn't mean it": what you type is not that Lao (a meaning it learned wrongly). The tree updates too.</summary>
        void Unteach_Click(object sender, RoutedEventArgs e)
        {
            string typed = TeachSpelling.Text.Trim(), lao = TeachLao.Text.Trim();
            if (typed.Length == 0 || lao.Length == 0 || !typed.Any(c => c < 128 && char.IsLetter(c)) || !lao.Any(TextBuffer.IsThaiLao)) return;
            var mem = engine.LaoMemory;
            var spellings = typed.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.ToLowerInvariant().Trim('?', '!', '.', ',')).Where(w => w.Length > 0).ToList();
            var words = Segmenter.Words(lao.Replace(" ", "")).Where(Segmenter.IsComplex).ToList();
            if (spellings.Count == 1 && !typed.Contains(' ')) words = new List<string> { Karaoke.Proper(lao.Replace(" ", "")) };
            var undone = new List<string>();
            if (words.Count == 1 && spellings.Count > 1) { mem.RemoveMeaning(string.Join(" ", spellings), words[0]); undone.Add(string.Join(" ", spellings) + " ≠ " + words[0]); }
            else if (spellings.Count == words.Count)
                for (int i = 0; i < words.Count; i++) { mem.RemoveMeaning(spellings[i], words[i]); undone.Add(spellings[i] + " ≠ " + words[i]); }
            else { TeachResult.Text = "Type one spelling and the one Lao word it doesn't mean (or the same number of each)."; TeachResult.Visibility = Visibility.Visible; return; }
            string note = "Unlearned " + string.Join(", ", undone) + ".";
            if (engine.Karaoke != null)
            {
                double c;
                note += "\nNow \"" + typed + "\" gives: " + engine.Karaoke.Convert(typed, out c);
            }
            TeachResult.Text = note;
            TeachResult.Visibility = Visibility.Visible;
            RefreshMap();
            Map.Select("s:" + (words.Count == 1 && spellings.Count > 1 ? string.Join(" ", spellings) : spellings[0]), true);
        }

        void MapForget_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show(this, "Forget what it learned from your picks and every change you made on this page?\nThis can't be undone.",
                "ຄໍານໍາ", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r == MessageBoxResult.Yes) engine.LaoMemory.Clear();
        }

        // ---------- the panel under the map ----------

        void RefreshDetail()
        {
            var n = Map.Selected;
            MapDetailBody.Children.Clear();
            MapDetail.Visibility = n == null ? Visibility.Collapsed : Visibility.Visible;
            if (n == null) return;
            var mem = engine.LaoMemory;
            if (n.Id.StartsWith("p:"))
            {
                MapDetailBody.Children.Add(new TextBlock { Text = n.Label + "…", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimary") });
                MapDetailBody.Children.Add(Desc("What the bar suggests while you type " + n.Label + ". Hover a word: ▲ ranks it higher, ▼ lower, ✕ removes it; + add puts in a word of your own. Your order also leads when you've typed more letters of it."));
                return;
            }
            MapDetailBody.Children.Add(new TextBlock { Text = n.Label, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimary") });

            if (!n.Lao)
            {
                string sp = n.Label;
                var meanings = RankedMeanings(sp, mem.UsedSpellings().Where(kv => kv.Key == sp).Select(kv => kv.Value));
                int total = meanings.Sum(m => mem.Uses(sp, m));
                MapDetailBody.Children.Add(Desc("Spelling you type" + (total > 0 ? " · picked " + total + "×" : "")));
                MapDetailBody.Children.Add(Section("Means (usual first)"));
                for (int i = 0; i < meanings.Count; i++)
                {
                    string m = meanings[i];
                    int uses = mem.Uses(sp, m);
                    var row = Row();
                    row.Children.Add(Word(m, () => Map.Select("w:" + m, true)));
                    if (uses > 0) row.Children.Add(Desc(uses + "×", 10));
                    if (i == 0) row.Children.Add(Desc("usual", 10));
                    else row.Children.Add(Small("Make usual", () =>
                    {
                        var list = new List<string> { m };
                        list.AddRange(meanings.Where(x => x != m));
                        mem.SetMeanings(sp, list, true);
                    }));
                    row.Children.Add(Small("", () =>
                        mem.RemoveMeaning(sp, m), icon: true, tip: "Not a meaning of " + sp));
                    MapDetailBody.Children.Add(row);
                }
                var add = Row();
                var box = new TextBox { Width = 200, Tag = "Another meaning (Lao)" };
                Action doAdd = () =>
                {
                    string w = box.Text.Trim();
                    if (w.Length == 0 || !w.Any(TextBuffer.IsThaiLao)) return;
                    mem.SetMeanings(sp, meanings.Concat(new[] { w }), false);
                };
                box.KeyDown += (s, e) => { if (e.Key == Key.Enter) doAdd(); };
                add.Children.Add(box);
                add.Children.Add(Small("Add", doAdd));
                add.Margin = new Thickness(0, 10, 0, 0);
                MapDetailBody.Children.Add(add);
            }
            else
            {
                string w = n.Label;
                var typedAs = mem.UsedSpellings().Where(kv => kv.Value == w).Select(kv => kv.Key).Distinct().ToList();
                int uses = typedAs.Sum(sp => mem.Uses(sp, w));
                MapDetailBody.Children.Add(Desc("Lao word" + (uses > 0 ? " · picked " + uses + "×" : "")));
                var syl = LaoIpa.Read(w);
                if (syl.Count > 0)
                    MapDetailBody.Children.Add(Desc("Said /" + LaoIpa.Ipa(w) + "/ (" + string.Join(" · ", syl.Select(x => x.ToneName)) + ")  ·  typed " + string.Join(" or ", LaoIpa.KaraokeOf(w))));
                if (typedAs.Count > 0)
                {
                    MapDetailBody.Children.Add(Section("You type it as"));
                    var row = Row();
                    foreach (string sp in typedAs) row.Children.Add(Small(sp + "  " + mem.Uses(sp, w) + "×", () => Map.Select("s:" + sp, true)));
                    MapDetailBody.Children.Add(row);
                }
                // Word pairs with it: yours and built-in.
                var pairKeys = mem.UsedPairList().Select(kv => kv.Key).Concat(mem.AddedPairs()).Concat(Karaoke.BuiltInPairs)
                                  .Distinct().Where(k => k.StartsWith(w + "|") || k.EndsWith("|" + w)).ToList();
                var shown = pairKeys.Where(k => { int b = k.IndexOf('|'); return !mem.RemovedPair(k.Substring(0, b), k.Substring(b + 1)); }).ToList();
                MapDetailBody.Children.Add(Section("Goes with"));
                if (shown.Count == 0) MapDetailBody.Children.Add(Desc("Nothing yet."));
                foreach (string key in shown)
                {
                    int b = key.IndexOf('|');
                    string a = key.Substring(0, b), c = key.Substring(b + 1);
                    var row = Row();
                    row.Children.Add(Word(a + c, null));
                    int times = mem.PairUses(a, c);
                    if (times > 0) row.Children.Add(Desc(times + "×", 10));
                    row.Children.Add(Small("", () => mem.RemovePair(a, c), icon: true, tip: "They don't go together"));
                    MapDetailBody.Children.Add(row);
                }
                var add = Row();
                add.Margin = new Thickness(0, 10, 0, 0);
                var box = new TextBox { Width = 200, Tag = "A word that goes with it" };
                add.Children.Add(box);
                add.Children.Add(Small("Before it", () => { string x = box.Text.Trim(); if (x.Any(TextBuffer.IsThaiLao)) mem.AddPair(x, w); }));
                add.Children.Add(Small("After it", () => { string x = box.Text.Trim(); if (x.Any(TextBuffer.IsThaiLao)) mem.AddPair(w, x); }));
                MapDetailBody.Children.Add(add);
                if (engine.Karaoke != null)
                {
                    var tones = engine.Karaoke.ToneVariants(w).Take(8).ToList();
                    if (tones.Count > 0)
                    {
                        MapDetailBody.Children.Add(Section("Other tones"));
                        MapDetailBody.Children.Add(Desc(string.Join("   ", tones), 15));
                    }
                }
            }
        }

        Brush Res(string key) { return (Brush)FindResource(key); }

        TextBlock Desc(string text, double gap = 0)
        {
            return new TextBlock { Text = text, Style = (Style)FindResource("CardDesc"), Margin = new Thickness(gap, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        }

        TextBlock Section(string text)
        {
            return new TextBlock { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("TextPrimary"), Margin = new Thickness(0, 14, 0, 6) };
        }

        static WrapPanel Row() { return new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) }; }

        FrameworkElement Word(string text, Action click)
        {
            var t = new TextBlock { Text = text, FontSize = 17, Foreground = Res("TextPrimary"), VerticalAlignment = VerticalAlignment.Center, MinWidth = 90 };
            if (click == null) return t;
            t.Cursor = Cursors.Hand;
            t.MouseLeftButtonUp += delegate { click(); };
            return t;
        }

        Button Small(string text, Action click, bool icon = false, string tip = null)
        {
            var b = new Button { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = tip };
            if (icon)
            {
                b.Style = (Style)FindResource("SubtleButton");
                b.Content = new TextBlock { Text = text, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11 };
            }
            else b.Content = text;
            b.Click += delegate { click(); };
            return b;
        }
    }
}
