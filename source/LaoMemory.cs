using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PredictiveText
{
    /// <summary>
    /// What the karaoke converter has learned from you and what you've told it in Settings (the Lao word map):
    /// which spelling you turned into which Lao word, which Lao words you put side by side, and your own edits
    /// (meanings in your order, word pairs added or removed). Kept in lao.json next to the other data; only words
    /// and counts, never your sentences.
    /// </summary>
    internal sealed class LaoMemory
    {
        sealed class Data
        {
            public Dictionary<string, List<string>> Spellings { get; set; } = new Dictionary<string, List<string>>(); // your meanings, in your order
            public List<string> Pairs { get; set; } = new List<string>();          // word pairs you added ("ໂຮງ|ຮຽນ")
            public List<string> RemovedPairs { get; set; } = new List<string>();   // built-in pairs you took out
            public List<string> RemovedMeanings { get; set; } = new List<string>(); // "haeng\tແຫ່ງ": not a meaning of that spelling
            public Dictionary<string, int> Used { get; set; } = new Dictionary<string, int>();      // "haeng\tແຫ້ງ" → times
            public Dictionary<string, int> UsedPairs { get; set; } = new Dictionary<string, int>(); // "ລົດ|ຕິດ" → times
            public Dictionary<string, List<string>> PairOrder { get; set; } = new Dictionary<string, List<string>>(); // "ຂ້ອຍ" → words after it, closest first
            public Dictionary<string, List<string>> CompletionOrder { get; set; } = new Dictionary<string, List<string>>(); // "ຫຼ" → words the bar offers, yours first
            public Dictionary<string, List<string>> CompletionRemoved { get; set; } = new Dictionary<string, List<string>>(); // "ຫຼ" → words never offered for it
            public int BuiltIn { get; set; } // version of the built-in teachings already merged in
        }

        Data d = new Data();
        readonly string path;
        System.Windows.Threading.DispatcherTimer saveTimer;

        /// <summary>Something changed (learned or edited): the map redraws.</summary>
        public event Action Changed;

        public LaoMemory(string path)
        {
            this.path = path;
            try { if (File.Exists(path)) d = JsonSerializer.Deserialize<Data>(File.ReadAllText(path)) ?? new Data(); }
            catch { d = new Data(); }
            bool merged = MergeBuiltIn();
            if (CleanSpellings())
            {
                // One spelling per word now (ເເ → ແ, ນໍາ → ນຳ): keep the old file once, then save the clean one.
                try { File.Copy(path, path + ".before-cleanup", true); } catch { }
                Save();
            }
            else if (merged) Save();
        }

        /// <summary>
        /// Adds the teachings that ship with the app (what Frank taught: spellings, word pairs, rankings) once per
        /// version. Your own choices win: a spelling you set, a pair you removed or a ranking you made stays yours.
        /// </summary>
        bool MergeBuiltIn()
        {
            Data b = null;
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                string name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("lao-teachings.json"));
                if (name != null)
                    using (var s = asm.GetManifestResourceStream(name))
                    using (var r = new StreamReader(s, System.Text.Encoding.UTF8))
                        b = JsonSerializer.Deserialize<Data>(r.ReadToEnd());
            }
            catch { }
            if (b == null || b.BuiltIn <= d.BuiltIn) return false;
            // Once, for copies that learned these by accepting a wrong conversion (Frank, 2026-12-02): "un dh" is ອັນໃດ,
            // "nae num" is ແນະນຳ. What you learn afterwards stays.
            if (d.BuiltIn < 5) { d.UsedPairs.Remove("ຂຶ້ນ|ນີ້"); d.UsedPairs.Remove("ເຈົ້າ|ວາງ"); d.UsedPairs.Remove("ວາງ|ບໍ່"); }
            if (d.BuiltIn < 4)
            {
                d.UsedPairs.Remove("ອັນ|ໄດ້");
                d.UsedPairs.Remove("ແນ່|ນຳ");
                foreach (string sp in new[] { "nae num", "naenum" })
                {
                    List<string> m;
                    if (d.Spellings.TryGetValue(sp, out m)) m.Remove("ແນ່ນຳ");
                    d.Used.Remove(sp + "\tແນ່ນຳ");
                }
            }
            foreach (var kv in b.Spellings)
                if (!d.Spellings.ContainsKey(kv.Key)) d.Spellings[kv.Key] = kv.Value.Where(w => !d.RemovedMeanings.Contains(kv.Key + "\t" + w)).ToList();
            foreach (string p in b.Pairs)
                if (!d.Pairs.Contains(p) && !d.RemovedPairs.Contains(p)) d.Pairs.Add(p);
            foreach (string p in b.RemovedPairs)
                if (!d.RemovedPairs.Contains(p) && !d.Pairs.Contains(p)) d.RemovedPairs.Add(p);
            foreach (string rm in b.RemovedMeanings)
            {
                int t = rm.IndexOf('\t');
                List<string> mine;
                bool yours = t > 0 && d.Spellings.TryGetValue(rm.Substring(0, t), out mine) && mine.Contains(rm.Substring(t + 1));
                if (!yours && !d.RemovedMeanings.Contains(rm)) d.RemovedMeanings.Add(rm);
            }
            foreach (var kv in b.PairOrder)
                if (!d.PairOrder.ContainsKey(kv.Key)) d.PairOrder[kv.Key] = kv.Value.Where(w => !d.RemovedPairs.Contains(kv.Key + "|" + w)).ToList();
            foreach (var kv in b.CompletionOrder)
                if (!d.CompletionOrder.ContainsKey(kv.Key)) d.CompletionOrder[kv.Key] = kv.Value.ToList();
            foreach (var kv in b.CompletionRemoved)
                if (!d.CompletionRemoved.ContainsKey(kv.Key)) d.CompletionRemoved[kv.Key] = kv.Value.ToList();
            // Karaoke picks that ship with the app: a head start for which Lao a spelling usually means.
            if (b.Used != null) foreach (var kv in b.Used) if (!d.Used.ContainsKey(kv.Key) && !d.RemovedMeanings.Contains(kv.Key)) d.Used[kv.Key] = kv.Value;
            if (b.UsedPairs != null) foreach (var kv in b.UsedPairs) if (!d.UsedPairs.ContainsKey(kv.Key) && !d.RemovedPairs.Contains(kv.Key)) d.UsedPairs[kv.Key] = kv.Value;
            d.BuiltIn = b.BuiltIn;
            return true;
        }

        /// <summary>Words saved as ເເ or ໍ + າ get the proper spelling, so they match the same word typed ແ / ຳ.</summary>
        bool CleanSpellings()
        {
            bool changed = false;
            Func<string, string> pair = k => { int b = k.IndexOf('|'); return b < 0 ? Karaoke.Proper(k) : Karaoke.Proper(k.Substring(0, b)) + "|" + Karaoke.Proper(k.Substring(b + 1)); };
            foreach (var key in d.Spellings.Keys.ToList())
            {
                var clean = d.Spellings[key].Select(Karaoke.Proper).Distinct().ToList();
                // taught by mistake (Frank, 2026-11-26): luk sout is ຫຼັກສູດ
                if (key == "luk sout") clean = clean.Select(w => w == "ຫຼັກການ" ? "ຫຼັກສູດ" : w).Distinct().ToList();
                if (!clean.SequenceEqual(d.Spellings[key])) { d.Spellings[key] = clean; changed = true; }
            }
            Func<List<string>, List<string>> list = l => l.Select(pair).Distinct().ToList();
            var p = list(d.Pairs); if (!p.SequenceEqual(d.Pairs)) { d.Pairs = p; changed = true; }
            var r = list(d.RemovedPairs); if (!r.SequenceEqual(d.RemovedPairs)) { d.RemovedPairs = r; changed = true; }
            Func<Dictionary<string, int>, Func<string, string>, Dictionary<string, int>> merge = (dict, f) =>
                dict.GroupBy(kv => f(kv.Key)).ToDictionary(g => g.Key, g => g.Sum(kv => kv.Value));
            var u = merge(d.Used, k => { int t = k.IndexOf('\t'); return t < 0 ? k : k.Substring(0, t) + "\t" + Karaoke.Proper(k.Substring(t + 1)); });
            if (u.Count != d.Used.Count || u.Keys.Except(d.Used.Keys).Any()) { d.Used = u; changed = true; }
            var up = merge(d.UsedPairs, pair);
            if (up.Count != d.UsedPairs.Count || up.Keys.Except(d.UsedPairs.Keys).Any()) { d.UsedPairs = up; changed = true; }
            return changed;
        }

        // ---------- what the converter asks ----------

        /// <summary>Your own meanings for a spelling (in your order), or null to use the built-in ones.</summary>
        public string[] MeaningsOf(string spelling)
        {
            List<string> m;
            return d.Spellings.TryGetValue(spelling, out m) ? m.ToArray() : null;
        }

        public bool RemovedMeaning(string spelling, string lao) { return d.RemovedMeanings.Contains(spelling + "\t" + lao); }

        /// <summary>This Lao word isn't a meaning of this spelling (✕ in the map): never offer it for it.</summary>
        public void RemoveMeaning(string spelling, string lao)
        {
            spelling = spelling.Trim().ToLowerInvariant();
            List<string> mine;
            if (d.Spellings.TryGetValue(spelling, out mine)) mine.Remove(lao);
            d.Used.Remove(spelling + "\t" + lao);
            string key = spelling + "\t" + lao;
            if (!d.RemovedMeanings.Contains(key)) d.RemovedMeanings.Add(key);
            Dirty(true);
        }

        public int Uses(string spelling, string lao)
        {
            int n;
            return d.Used.TryGetValue(spelling + "\t" + lao, out n) ? n : 0;
        }

        public int PairUses(string a, string b)
        {
            int n;
            return d.UsedPairs.TryGetValue(a + "|" + b, out n) ? n : 0;
        }

        public bool HasPair(string a, string b) { return d.Pairs.Contains(a + "|" + b); }

        /// <summary>The words you ranked after <paramref name="a"/>, closest first (empty if you didn't).</summary>
        public IList<string> PairOrderOf(string a)
        {
            List<string> l;
            return a != null && d.PairOrder != null && d.PairOrder.TryGetValue(a, out l) ? (IList<string>)l : new string[0];
        }

        /// <summary>Where <paramref name="b"/> is in your ranking after <paramref name="a"/> (0 = closest), or -1.</summary>
        public int PairRank(string a, string b) { return PairOrderOf(a).IndexOf(b); }
        public bool RemovedPair(string a, string b) { return d.RemovedPairs.Contains(a + "|" + b); }

        // ---------- learning from what you pick ----------

        public void Learned(string spelling, string lao, int times = 1)
        {
            if (string.IsNullOrEmpty(spelling) || string.IsNullOrEmpty(lao)) return;
            string key = spelling.ToLowerInvariant() + "\t" + lao;
            int n;
            d.Used.TryGetValue(key, out n);
            n += times;
            if (n <= 0) d.Used.Remove(key); else d.Used[key] = n;
            Dirty();
        }

        public void LearnedPair(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b) return;
            string key = a + "|" + b;
            int n;
            d.UsedPairs.TryGetValue(key, out n);
            d.UsedPairs[key] = n + 1;
            Dirty();
        }

        public void UnlearnPair(string a, string b)
        {
            string key = a + "|" + b;
            int n;
            if (!d.UsedPairs.TryGetValue(key, out n)) return;
            if (n <= 1) d.UsedPairs.Remove(key); else d.UsedPairs[key] = n - 1;
            Dirty();
        }

        // ---------- your edits (Settings) ----------

        /// <summary>
        /// Your meanings for a spelling, usual first. <paramref name="freshStart"/>: forget which ones you picked before,
        /// so your order counts as is ("make usual").
        /// </summary>
        public void SetMeanings(string spelling, IEnumerable<string> meanings, bool freshStart)
        {
            spelling = spelling.Trim().ToLowerInvariant();
            if (spelling.Length == 0) return;
            d.Spellings[spelling] = meanings.Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => Karaoke.Proper(m.Trim())).Distinct().ToList();
            d.RemovedMeanings.RemoveAll(k => d.Spellings[spelling].Any(w => k == spelling + "\t" + w)); // added back
            if (freshStart)
                foreach (string key in d.Used.Keys.Where(k => k.StartsWith(spelling + "\t", StringComparison.Ordinal)).ToList())
                    d.Used.Remove(key);
            Dirty(true);
        }

        public void AddPair(string a, string b)
        {
            a = Karaoke.Proper(a); b = Karaoke.Proper(b);
            string key = a + "|" + b;
            d.RemovedPairs.Remove(key);
            if (!d.Pairs.Contains(key)) d.Pairs.Add(key);
            Dirty(true);
        }

        /// <summary>
        /// The words you ranked for what you've typed (closest first): from your ranking for these letters, and for
        /// shorter starts of them (ranked for ຫຼ, they also lead for ຫຼາ). Only words that still fit what you typed.
        /// </summary>
        public List<string> RankedCompletions(string typed)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(typed) || d.CompletionOrder == null) return result;
            foreach (var kv in d.CompletionOrder.Where(kv => typed.StartsWith(kv.Key, StringComparison.Ordinal)).OrderByDescending(kv => kv.Key.Length))
                foreach (string w in kv.Value)
                    if (w.Length > typed.Length && w.StartsWith(typed, StringComparison.Ordinal) && !result.Contains(w)) result.Add(w);
            return result.Where(w => !CompletionRemoved(typed, w)).ToList();
        }

        /// <summary>You removed this word from what the bar offers for these letters (or a shorter start of them).</summary>
        public bool CompletionRemoved(string typed, string word)
        {
            if (d.CompletionRemoved == null || string.IsNullOrEmpty(typed)) return false;
            return d.CompletionRemoved.Any(kv => typed.StartsWith(kv.Key, StringComparison.Ordinal) && kv.Value.Contains(word));
        }

        /// <summary>Your order for what the bar offers when you've typed <paramref name="prefix"/>, closest first.</summary>
        public void SetCompletionOrder(string prefix, IEnumerable<string> order)
        {
            prefix = Karaoke.Proper(prefix);
            var list = order.Select(Karaoke.Proper).Where(w => w.Length > prefix.Length && w.StartsWith(prefix, StringComparison.Ordinal)).Distinct().ToList();
            if (d.CompletionOrder == null) d.CompletionOrder = new Dictionary<string, List<string>>();
            d.CompletionOrder[prefix] = list;
            // Ranked again: no longer removed.
            if (d.CompletionRemoved != null)
                foreach (var kv in d.CompletionRemoved) if (prefix.StartsWith(kv.Key, StringComparison.Ordinal) || kv.Key.StartsWith(prefix, StringComparison.Ordinal)) kv.Value.RemoveAll(list.Contains);
            Dirty(true);
        }

        /// <summary>Never offer <paramref name="word"/> when you've typed <paramref name="prefix"/> (or more of it).</summary>
        public void RemoveCompletion(string prefix, string word)
        {
            prefix = Karaoke.Proper(prefix);
            if (d.CompletionRemoved == null) d.CompletionRemoved = new Dictionary<string, List<string>>();
            List<string> l;
            if (!d.CompletionRemoved.TryGetValue(prefix, out l)) d.CompletionRemoved[prefix] = l = new List<string>();
            if (!l.Contains(word)) l.Add(word);
            if (d.CompletionOrder != null && d.CompletionOrder.TryGetValue(prefix, out l)) l.Remove(word);
            Dirty(true);
        }

        /// <summary>Your ranking of the words that go after <paramref name="a"/>, closest first (they become your pairs).</summary>
        public void SetPairOrder(string a, IEnumerable<string> order)
        {
            a = Karaoke.Proper(a);
            var list = order.Select(Karaoke.Proper).Where(b => b.Length > 0 && b != a).Distinct().ToList();
            if (d.PairOrder == null) d.PairOrder = new Dictionary<string, List<string>>();
            d.PairOrder[a] = list;
            foreach (string b in list)
            {
                string key = a + "|" + b;
                d.RemovedPairs.Remove(key);
                if (!d.Pairs.Contains(key)) d.Pairs.Add(key);
            }
            Dirty(true);
        }

        public void RemovePair(string a, string b)
        {
            string key = a + "|" + b;
            List<string> order;
            if (d.PairOrder != null && d.PairOrder.TryGetValue(a, out order)) order.Remove(b);
            d.Pairs.Remove(key);
            d.UsedPairs.Remove(key);
            if (!d.RemovedPairs.Contains(key)) d.RemovedPairs.Add(key);
            Dirty(true);
        }

        /// <summary>Forget that you ever turned this spelling into this word (and stop offering it there).</summary>
        public void ForgetUse(string spelling, string lao)
        {
            d.Used.Remove(spelling + "\t" + lao);
            Dirty(true);
        }

        public void Clear()
        {
            d = new Data();
            Dirty(true);
        }

        // ---------- for the map ----------

        public IEnumerable<KeyValuePair<string, string>> UsedSpellings()
        {
            foreach (var kv in d.Used)
            {
                int tab = kv.Key.IndexOf('\t');
                yield return new KeyValuePair<string, string>(kv.Key.Substring(0, tab), kv.Key.Substring(tab + 1));
            }
        }

        public IEnumerable<string> EditedSpellings() { return d.Spellings.Keys; }
        public IEnumerable<KeyValuePair<string, int>> UsedPairList() { return d.UsedPairs; }
        public IEnumerable<string> AddedPairs() { return d.Pairs; }
        public bool IsEmpty { get { return d.Used.Count == 0 && d.Spellings.Count == 0 && d.Pairs.Count == 0 && d.UsedPairs.Count == 0; } }

        // ---------- saving ----------

        void Dirty(bool now = false)
        {
            if (Changed != null) Changed();
            if (now) { Save(); return; }
            if (saveTimer == null)
            {
                saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                saveTimer.Tick += delegate { saveTimer.Stop(); Save(); };
            }
            saveTimer.Stop();
            saveTimer.Start();
        }

        /// <summary>For screenshots with made-up data: never write the file.</summary>
        public bool NoSave;

        public void Save()
        {
            if (saveTimer != null) saveTimer.Stop();
            if (NoSave) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                File.Copy(tmp, path, true);
                File.Delete(tmp);
            }
            catch { }
        }
    }
}
