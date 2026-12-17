using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PredictiveText
{
    internal sealed class WordInfo
    {
        public int C { get; set; }    // times used
        public int Up { get; set; }   // times written Capitalized mid-sentence
        public int Low { get; set; }  // times written lowercase mid-sentence
        public long T { get; set; }   // last used, unix seconds (0 = built-in seed word)
    }

    internal sealed class ModelData
    {
        public Dictionary<string, WordInfo> Words { get; set; } = new Dictionary<string, WordInfo>();
        public Dictionary<string, Dictionary<string, int>> Next { get; set; } = new Dictionary<string, Dictionary<string, int>>();
        public Dictionary<string, Dictionary<string, int>> Next2 { get; set; } = new Dictionary<string, Dictionary<string, int>>();
    }

    /// <summary>
    /// Learns which words you use and which words follow which (1- and 2-word context).
    /// Prefix lookups use a sorted index (binary search) plus a small list of words added since
    /// the last rebuild, so suggestions stay instant even with a big vocabulary.
    /// </summary>
    internal sealed class Model
    {
        readonly string path;
        readonly object gate = new object();
        ModelData d = new ModelData();
        bool dirty;
        string[] sorted = new string[0];
        readonly List<string> recent = new List<string>();

        /// <summary>Built-in English/Thai/Lao word knowledge; null until it has loaded in the background.</summary>
        public volatile Lexicon Lex;

        /// <summary>Spell check hook: a word the checker rejects is only suggested once you've used it 3+ times.</summary>
        public Func<string, bool> IsSpelledRight = delegate { return true; };

        bool Suggestable(string w, WordInfo info)
        {
            return info.T == 0 || info.C >= 3 || IsSpelledRight(w);
        }

        /// <summary>Is this a known word (built-in list or yours)?</summary>
        public bool Knows(string word)
        {
            string w = word.ToLowerInvariant();
            var lex = Lex;
            if (lex != null && lex.Contains(w)) return true;
            lock (gate) return d.Words.ContainsKey(w);
        }

        /// <summary>How many times you've typed <paramref name="word"/> (0 for built-in or unknown words).</summary>
        public int Uses(string word)
        {
            WordInfo info;
            lock (gate) return d.Words.TryGetValue(word.ToLowerInvariant(), out info) && info.T != 0 ? info.C : 0;
        }

        /// <summary>Undo one learning of a word (used when a typo gets autocorrected).</summary>
        public void Unlearn(string word)
        {
            string w = word.ToLowerInvariant();
            WordInfo info;
            lock (gate)
            {
                if (!d.Words.TryGetValue(w, out info) || info.T == 0) return;
                if (--info.C > 0) { dirty = true; return; }
            }
            Forget(w);
        }

        public Model(string path)
        {
            this.path = path;
            try
            {
                if (File.Exists(path)) d = JsonSerializer.Deserialize<ModelData>(File.ReadAllText(path)) ?? new ModelData();
            }
            catch
            {
                try { File.Copy(path, path + ".broken", true); } catch { }
                d = new ModelData();
            }
            Seed();
            ForgetPageWords();
            Reindex();
        }

        /// <summary>
        /// Up to 0.38.69 the page's own words around a chat box ("Latest response", "Add files and more", "Work with
        /// Codex") were glued to the first word typed in it ("responseok", "morei"). Nobody typed those: forget them.
        /// </summary>
        void ForgetPageWords()
        {
            foreach (var label in new[] { new[] { "latest", "response" }, new[] { "and", "more" }, new[] { "with", "codex" } })
            {
                Dictionary<string, int> after;
                if (!d.Next.TryGetValue(label[0], out after)) continue;
                foreach (string w in after.Keys.Where(k => k.Length > label[1].Length && k.StartsWith(label[1], StringComparison.Ordinal)
                    && k != "moreover" && d.Words.ContainsKey(k.Substring(label[1].Length))).ToList())
                {
                    d.Words.Remove(w);
                    d.Next.Remove(w);
                    foreach (var m in d.Next.Values) m.Remove(w);
                    foreach (var m in d.Next2.Values) m.Remove(w);
                    foreach (string k in d.Next2.Keys.Where(k => k.Split(' ').Contains(w)).ToList()) d.Next2.Remove(k);
                    dirty = true;
                }
            }
        }

        static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }

        /// <summary>Adds any built-in words that are missing (also brings new languages to old data files).</summary>
        void Seed()
        {
            foreach (string list in new[] { SeedWords.English, SeedWords.Thai, SeedWords.Lao })
                foreach (string w in list.Split(new[] { ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                    if (!d.Words.ContainsKey(w))
                    {
                        d.Words[w] = new WordInfo { C = 1 };
                        dirty = true;
                    }
        }

        void Reindex()
        {
            sorted = d.Words.Keys.ToArray();
            Array.Sort(sorted, StringComparer.Ordinal);
            recent.Clear();
        }

        /// <param name="casing">+1 written Capitalized mid-sentence, -1 lowercase mid-sentence, 0 unknown.</param>
        public void Learn(string word, string prev1, string prev2, int casing)
        {
            string w = word.ToLowerInvariant();
            lock (gate)
            {
                WordInfo info;
                if (!d.Words.TryGetValue(w, out info))
                {
                    d.Words[w] = info = new WordInfo();
                    recent.Add(w);
                    if (recent.Count > 256) Reindex();
                }
                info.C++;
                info.T = Now;
                if (casing > 0) info.Up++;
                else if (casing < 0) info.Low++;
                if (prev1 != null)
                {
                    string k1 = prev1.ToLowerInvariant();
                    Bump(d.Next, k1, w);
                    if (prev2 != null) Bump(d.Next2, prev2.ToLowerInvariant() + " " + k1, w);
                }
                dirty = true;
            }
        }

        static void Bump(Dictionary<string, Dictionary<string, int>> map, string key, string w)
        {
            Dictionary<string, int> m;
            if (!map.TryGetValue(key, out m)) map[key] = m = new Dictionary<string, int>();
            int c;
            m.TryGetValue(w, out c);
            m[w] = c + 1;
        }

        /// <summary>All known words starting with <paramref name="p"/> (lowercase).</summary>
        IEnumerable<string> WithPrefix(string p)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (string.CompareOrdinal(sorted[mid], p) < 0) lo = mid + 1; else hi = mid;
            }
            for (int i = lo; i < sorted.Length && sorted[i].StartsWith(p, StringComparison.Ordinal); i++) yield return sorted[i];
            foreach (string w in recent) if (w.StartsWith(p, StringComparison.Ordinal)) yield return w;
        }

        /// <summary>Words to finish <paramref name="prefix"/>, or (empty prefix) the likely next words.</summary>
        public List<string> Suggest(string prefix, string prev1, string prev2, int max)
        {
            string p = prefix.ToLowerInvariant();
            string k1 = prev1 == null ? null : prev1.ToLowerInvariant();
            string k2 = prev2 == null || k1 == null ? null : prev2.ToLowerInvariant() + " " + k1;
            long now = Now;
            var scores = new Dictionary<string, double>();
            var fits = new HashSet<string>(); // words seen after the words before them
            var lex = Lex;

            // Scoring: your own use counts most (and fades over ~3 days unless repeated); the built-in lexicon adds
            // general frequency and "what usually comes next" at a lower weight, so it fills gaps without
            // overriding how you write.
            lock (gate)
            {
                Dictionary<string, int> bi = null, tri = null;
                if (k1 != null) d.Next.TryGetValue(k1, out bi);
                if (k2 != null) d.Next2.TryGetValue(k2, out tri);

                if (p.Length == 0)
                {
                    if (bi != null) foreach (var kv in bi) scores[kv.Key] = 2.5 * Math.Log(1 + kv.Value);
                    if (tri != null) foreach (var kv in tri)
                    {
                        double s;
                        scores.TryGetValue(kv.Key, out s);
                        scores[kv.Key] = s + 4 * Math.Log(1 + kv.Value);
                    }
                    if (lex != null && k1 != null)
                        foreach (var kv in lex.Followers(k1))
                        {
                            double s;
                            scores.TryGetValue(kv.Key, out s);
                            scores[kv.Key] = s + 0.6 * Math.Log(1 + kv.Value);
                        }
                    if (lex != null && k2 != null)
                        foreach (var kv in lex.Followers2(k2))
                        {
                            double s;
                            scores.TryGetValue(kv.Key, out s);
                            scores[kv.Key] = s + 1.5 * Math.Log(1 + kv.Value);
                        }
                    foreach (string w in scores.Keys) fits.Add(w); // all of these come from what you wrote before
                    foreach (string w in scores.Keys.ToList())
                    {
                        WordInfo info;
                        bool known = d.Words.TryGetValue(w, out info);
                        bool inLex = lex != null && lex.Contains(w);
                        if (!inLex && (!known || !Suggestable(w, info))) { scores.Remove(w); continue; }
                        if (known) scores[w] += 0.3 * Math.Log(1 + info.C) + Recency(info, now);
                    }
                }
                else
                {
                    var candidates = new HashSet<string>(WithPrefix(p));
                    if (lex != null) foreach (string w in lex.WithPrefix(p)) candidates.Add(w);
                    foreach (string w in candidates)
                    {
                        if (w.Length <= p.Length || w.Length < 3) continue;
                        WordInfo info;
                        d.Words.TryGetValue(w, out info);
                        int baseCount = lex != null ? lex.Frequency(w) : 0;
                        if (baseCount == 0 && (info == null || !Suggestable(w, info))) continue;
                        double s = 0.25 * Math.Log(1 + baseCount);
                        if (info != null) s += (info.T == 0 ? 0.3 : Math.Log(1 + info.C)) + Recency(info, now);
                        int c;
                        bool fit = false;
                        if (bi != null && bi.TryGetValue(w, out c)) { s += 2.5 * Math.Log(1 + c); fit = true; }
                        if (tri != null && tri.TryGetValue(w, out c)) { s += 4 * Math.Log(1 + c); fit = true; }
                        // Built-in English: going with the last word (more than by chance), or seen after the last two
                        // words, counts as fitting.
                        if (lex != null && k1 != null && (c = lex.Follows(k1, w)) > 0) { s += 0.6 * Math.Log(1 + c); if (lex.GoesWith(k1, w)) fit = true; }
                        if (lex != null && k2 != null && (c = lex.Follows2(k2, w)) > 0) { s += 1.5 * Math.Log(1 + c); fit = true; }
                        if (fit) fits.Add(w);
                        scores[w] = s;
                    }
                }

                // "a" / "an": a apple, an car read wrong (rough rule by first letter; a few words like "an hour",
                // "a university" are exceptions).
                if (k1 == "a" || k1 == "an")
                    foreach (string w in scores.Keys.ToList())
                        if (w.Length > 0 && char.IsLetter(w[0]) && ((k1 == "a") == StartsWithVowelSound(w))) scores[w] -= 6;

                var ranked = scores.OrderByDescending(kv => kv.Value).ToList();
                // Grammar check against the words before (what the inline grey word should be):
                //  - the top word was seen after them: fine;
                //  - another of the top few was and the top one wasn't: that one goes first;
                //  - none were but we know this context well ("this is"): nothing fits, so no inline word;
                //  - we know nothing about the context: nothing to go on either way, keep the top word.
                if (ranked.Count > 0 && k1 != null && !fits.Contains(ranked[0].Key))
                {
                    int best = ranked.FindIndex(0, Math.Min(10, ranked.Count), kv => fits.Contains(kv.Key));
                    if (best > 0)
                    {
                        var pick = ranked[best];
                        ranked.RemoveAt(best);
                        ranked.Insert(0, pick);
                    }
                }
                // "Know this context well" = we know what follows these two words (built-in English or your own writing).
                bool wellKnown = (lex != null && lex.Knows2(k2)) || tri != null;
                TopFitsContext = ranked.Count > 0 && (k1 == null || fits.Contains(ranked[0].Key) || !wellKnown);                return ranked.Take(max).Select(kv => Display(kv.Key)).ToList();
            }
        }

        /// <summary>
        /// After the last <see cref="Suggest"/>: was the top word ever seen after the words before it (in your writing
        /// or the built-in English patterns)? If not it's just a common word with these letters, which may not fit
        /// the sentence, so it isn't offered as inline grey text.
        /// </summary>
        public bool TopFitsContext { get; private set; }
        static bool StartsWithVowelSound(string w)
        {
            string l = w.ToLowerInvariant();
            foreach (string s in new[] { "hour", "honest", "honor", "honour", "heir" }) if (l.StartsWith(s, StringComparison.Ordinal)) return true;
            foreach (string s in new[] { "uni", "use", "usu", "uti", "eu", "one", "once", "ur" }) if (l.StartsWith(s, StringComparison.Ordinal)) return false;
            return "aeiou".IndexOf(l[0]) >= 0;
        }

        static double Recency(WordInfo info, long now)
        {
            if (info.T == 0) return 0;
            double hours = (now - info.T) / 3600.0;
            return 0.6 * Math.Exp(-hours / 72);
        }

        /// <summary>The way the word is usually written ("brave" vs "Brave").</summary>
        string Display(string w)
        {
            WordInfo info;
            bool known = d.Words.TryGetValue(w, out info) && (info.Up > 0 || info.Low > 0);
            var lex = Lex;
            bool capital = known ? info.Up > info.Low : lex != null && lex.IsCapitalized(w);
            return capital ? char.ToUpper(w[0]) + w.Substring(1) : w;
        }

        /// <summary>Your own words (not the built-in ones) for the Words page, most used first.</summary>
        public List<KeyValuePair<string, int>> Learned(string filter, int max)
        {
            string f = (filter ?? "").Trim().ToLowerInvariant();
            lock (gate)
            {
                IEnumerable<string> pool = f.Length > 0 ? WithPrefix(f) : d.Words.Keys;
                return pool.Select(w => new KeyValuePair<string, WordInfo>(w, d.Words[w]))
                           .Where(kv => kv.Value.T != 0)
                           .OrderByDescending(kv => kv.Value.C)
                           .Take(max)
                           .Select(kv => new KeyValuePair<string, int>(Display(kv.Key), kv.Value.C))
                           .ToList();
            }
        }

        public void LearnText(string text)
        {
            foreach (string sentence in text.Split('.', '!', '?', '\n', ';', ':'))
            {
                string prev1 = null, prev2 = null;
                foreach (string raw in sentence.Split(new[] { ' ', '\t', '\r', ',', '"', '(', ')', '[', ']', '“', '”' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    foreach (string part in Segmenter.Words(raw.Trim('\'', '’', '-')))
                    {
                        if (!TextBuffer.IsLearnable(part)) { prev1 = prev2 = null; continue; }
                        Learn(part, prev1, prev2, 0);
                        prev2 = prev1;
                        prev1 = part;
                    }
                }
            }
        }

        /// <summary>
        /// Add (sign +1) or take back (-1) counted words and pairs in one go, e.g. from your chats. Added words count as
        /// yours but not as just typed (no recency boost).
        /// </summary>
        /// <summary>
        /// A new install (no words learned yet) starts with the words built into the app: the ones the app's maker
        /// uses (2+ times), with which words follow which. Only counts; they show in Learned words and can be forgotten.
        /// </summary>
        public void ImportStarterWords()
        {
            try
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                string name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("starter-words.json.gz"));
                if (name == null) return;
                StarterData data;
                using (var s = asm.GetManifestResourceStream(name))
                using (var gz = new System.IO.Compression.GZipStream(s, System.IO.Compression.CompressionMode.Decompress))
                    data = JsonSerializer.Deserialize<StarterData>(gz);
                if (data == null || data.Words == null) return;
                Import(data.Words, data.Next ?? new Dictionary<string, Dictionary<string, int>>(), data.Next2 ?? new Dictionary<string, Dictionary<string, int>>(), +1);
            }
            catch { }
        }

        sealed class StarterData
        {
            public Dictionary<string, int> Words { get; set; }
            public Dictionary<string, Dictionary<string, int>> Next { get; set; }
            public Dictionary<string, Dictionary<string, int>> Next2 { get; set; }
        }

        public void Import(Dictionary<string, int> words, Dictionary<string, Dictionary<string, int>> next, Dictionary<string, Dictionary<string, int>> next2, int sign)
        {
            long when = Now - 30L * 24 * 3600;
            Action<Dictionary<string, Dictionary<string, int>>, Dictionary<string, Dictionary<string, int>>> merge = (into, from) =>
            {
                foreach (var kv in from)
                {
                    Dictionary<string, int> m;
                    if (!into.TryGetValue(kv.Key, out m))
                    {
                        if (sign < 0) continue;
                        into[kv.Key] = m = new Dictionary<string, int>();
                    }
                    foreach (var w in kv.Value)
                    {
                        int c;
                        m.TryGetValue(w.Key, out c);
                        c += sign * w.Value;
                        if (c > 0) m[w.Key] = c; else m.Remove(w.Key);
                    }
                    if (m.Count == 0) into.Remove(kv.Key);
                }
            };
            lock (gate)
            {
                foreach (var kv in words)
                {
                    WordInfo info;
                    if (!d.Words.TryGetValue(kv.Key, out info))
                    {
                        if (sign < 0) continue;
                        d.Words[kv.Key] = info = new WordInfo();
                    }
                    info.C += sign * kv.Value;
                    if (info.C <= 0) { d.Words.Remove(kv.Key); continue; }
                    if (sign > 0 && info.T < when) info.T = when;
                }
                merge(d.Next, next);
                merge(d.Next2, next2);
                Reindex();
                dirty = true;
            }
            Save();
        }

        public void Forget(string word)
        {
            string w = word.ToLowerInvariant();
            lock (gate)
            {
                d.Words.Remove(w);
                d.Next.Remove(w);
                foreach (var m in d.Next.Values) m.Remove(w);
                foreach (var m in d.Next2.Values) m.Remove(w);
                Reindex();
                dirty = true;
            }
        }

        public void Clear()
        {
            lock (gate)
            {
                d = new ModelData();
                Seed();
                Reindex();
                dirty = true;
            }
            Save();
        }

        public int WordCount { get { lock (gate) return d.Words.Values.Count(v => v.T != 0); } }

        /// <summary>Set while a backup is restored: the old words must not be written over the restored file.</summary>
        public bool NoSave;

        public void Save()
        {
            if (NoSave) return;
            string json;
            lock (gate)
            {
                if (!dirty) return;
                json = JsonSerializer.Serialize(d);
                dirty = false;
            }
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, path, true);
        }
    }
}
