using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace PredictiveText
{
    /// <summary>
    /// Built-in word knowledge for English, Thai and Lao: how common each word is and which words usually
    /// follow it. Made once from the Leipzig Corpora Collection (CC BY) by <see cref="Build"/>, shipped
    /// compressed inside the exe, and read-only at runtime. Your own typing (the Model) is layered on top.
    /// </summary>
    /// <summary>
    /// Built-in word knowledge for English, Thai and Lao (see <see cref="LexiconPart"/>), one part per language: every
    /// word goes to the part for its script. Thai loads only once you type Thai (it's the biggest part), so the app
    /// stays lighter for everyone who mostly writes English and Lao; the same lookups, the same answers.
    /// </summary>
    internal sealed class Lexicon
    {
        ILexiconPart en, lo;
        volatile ILexiconPart th;
        int thaiLoading;
        long thaiTotal;   // Thai's word counts added up even before it loads (GoesWith compares against all of them)

        static bool IsThaiName(string n) { return n.Contains("-th."); }
        static bool IsLaoName(string n) { return n.Contains("-lo."); }

        /// <summary>Loads the word lists (a second or so; call off the UI thread). <paramref name="thaiLater"/>: Thai on first use.</summary>
        public static Lexicon LoadEmbedded(bool thaiLater = false)
        {
            var lex = new Lexicon
            {
                en = Part("en", n => !IsThaiName(n) && !IsLaoName(n)),
                lo = Part("lo", IsLaoName),
            };
            // Mapped from its file Thai costs nothing until it's used, so open it now if it's there; otherwise
            // build it the first time you type Thai.
            var cached = thaiLater ? Cached("th") : null;
            if (!thaiLater || cached != null) { lex.th = cached ?? Part("th", IsThaiName); lex.thaiLoading = 1; }
            else lex.thaiTotal = ThaiTotal();
            return lex;
        }

        /// <summary>Where the ready-to-map word lists live (one file per language, per app build).</summary>
        static string CachePath(string lang)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PredictiveText", "lexicon");
            string build = typeof(Lexicon).Module.ModuleVersionId.ToString("N").Substring(0, 12);
            return Path.Combine(dir, "lexicon-" + lang + "-" + build + ".bin");
        }

        static ILexiconPart Cached(string lang)
        {
            try { string path = CachePath(lang); return File.Exists(path) ? MappedLexiconPart.Open(path) : null; }
            catch { return null; }
        }

        /// <summary>
        /// A language's list, mapped from its file (written once from the embedded list the first time, about a
        /// second). If the file can't be written or read, the list stays in memory as before.
        /// </summary>
        static ILexiconPart Part(string lang, Func<string, bool> pick)
        {
            var mapped = Cached(lang);
            if (mapped != null) return mapped;
            var built = LexiconPart.Load(pick);
            try
            {
                string path = CachePath(lang), dir = Path.GetDirectoryName(path);
                Directory.CreateDirectory(dir);
                string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                built.WriteTo(tmp);
                // overwrite: a file that's here but failed the checks (damaged) gets replaced
                try { File.Move(tmp, path, true); } catch { try { File.Delete(tmp); } catch { } }
                // Files from earlier app versions aren't needed any more.
                foreach (string f in Directory.GetFiles(dir, "lexicon-" + lang + "-*.bin"))
                    if (!string.Equals(f, path, StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch { }
                mapped = MappedLexiconPart.Open(path);
            }
            catch { }
            return mapped ?? (ILexiconPart)built;
        }

        /// <summary>The Thai list's counts added up, read straight from the file without keeping anything.</summary>
        static long ThaiTotal()
        {
            long sum = 0;
            var asm = System.Reflection.Assembly.GetExecutingAssembly();
            foreach (string name in asm.GetManifestResourceNames().Where(n => n.EndsWith(".tsv.gz") && IsThaiName(n)))
                using (var s = asm.GetManifestResourceStream(name))
                using (var gz = new GZipStream(s, CompressionMode.Decompress))
                using (var r = new StreamReader(gz, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (!line.StartsWith("W\t")) continue;
                        int a = line.IndexOf('\t', 2), b = a < 0 ? -1 : line.IndexOf('\t', a + 1);
                        int c;
                        if (b > a && int.TryParse(line.Substring(a + 1, b - a - 1), out c)) sum += c;
                    }
                }
            return sum;
        }

        /// <summary>The part for a word (or prefix) by its first letter: Thai, Lao or English and the rest.</summary>
        ILexiconPart PartOf(string w)
        {
            if (!string.IsNullOrEmpty(w))
            {
                char c = w[0];
                if (c >= '\u0E00' && c <= '\u0E7F') return Thai();
                if (c >= '\u0E80' && c <= '\u0EFF') return lo;
            }
            return en;
        }

        static readonly ILexiconPart Empty = LexiconPart.Load(n => false);

        /// <summary>Thai, loading it in the background the first time it's asked for (empty until then, about a second).</summary>
        ILexiconPart Thai()
        {
            var t = th;
            if (t != null) return t;
            if (System.Threading.Interlocked.CompareExchange(ref thaiLoading, 1, 0) == 0)
                System.Threading.Tasks.Task.Run(() =>
                {
                    try { th = Part("th", IsThaiName); } catch { }
                    System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                    GC.Collect(2, GCCollectionMode.Forced, true, true);
                });
            return Empty;
        }

        public int Count { get { var t = th; return en.Count + lo.Count + (t != null ? t.Count : 0); } }
        public int Frequency(string w) { return PartOf(w).Frequency(w); }
        public bool Contains(string w) { return PartOf(w).Contains(w); }
        public bool IsCapitalized(string w) { return PartOf(w).IsCapitalized(w); }
        public IEnumerable<string> WithPrefix(string p) { return PartOf(p).WithPrefix(p); }
        public int Follows(string a, string b) { return PartOf(a).Follows(a, b); }
        public int Follows2(string ab, string c) { return PartOf(ab).Follows2(ab, c); }
        public bool Knows2(string ab) { return ab != null && PartOf(ab).Knows2(ab); }
        public IEnumerable<KeyValuePair<string, int>> Followers2(string ab) { return PartOf(ab).Followers2(ab); }
        public IEnumerable<KeyValuePair<string, int>> Followers(string a) { return PartOf(a).Followers(a); }

        /// <summary>Every word with how often it was seen (Thai only once it has loaded).</summary>
        public IEnumerable<KeyValuePair<string, int>> All()
        {
            var t = th;
            return t != null ? en.All().Concat(lo.All()).Concat(t.All()) : en.All().Concat(lo.All());
        }

        long total = -1;

        /// <summary>
        /// Does <paramref name="b"/> really go with <paramref name="a"/> before it: seen together at least half as
        /// often as two unrelated words that common would be by chance? (All languages' counts, as before the split.)
        /// </summary>
        public bool GoesWith(string a, string b)
        {
            int c = Follows(a, b);
            if (c == 0) return false;
            if (total < 0)
            {
                var t = th;
                total = en.Total + lo.Total + (t != null ? t.Total : thaiTotal);
            }
            double expected = (double)Frequency(a) * Frequency(b) / Math.Max(1, total);
            return c >= 0.5 * expected;
        }

        public static string Build(string lang, string outFile, IEnumerable<string> files, int maxWords, int minCount, int followers)
        {
            return LexiconPart.Build(lang, outFile, files, maxWords, minCount, followers);
        }
    }

    /// <summary>One language's word list (see <see cref="Lexicon"/>).</summary>
    internal sealed class LexiconPart : ILexiconPart
    {
        string[] words = new string[0];        // sorted (ordinal), lowercase
        int[] counts = new int[0];
        bool[] cap;                            // usually written Capitalized ("I", "Monday")
        // Top followers of each word, packed (few big arrays use far less memory than one small array per word):
        // word i's followers are nextId[nextStart[i] .. nextStart[i + 1]), with how often in nextCount.
        int[] nextStart = new int[1], nextId = new int[0], nextCount = new int[0];
        Dictionary<string, int> index = new Dictionary<string, int>();
        // English: top followers of common two-word contexts ("i have" → been, a, to, ...), keyed by the two word ids.
        Dictionary<long, KeyValuePair<int, int>[]> after2 = new Dictionary<long, KeyValuePair<int, int>[]>();

        public int Count { get { return words.Length; } }

        /// <summary>Loads the embedded lexicon-*.tsv.gz files <paramref name="pick"/> chooses (call off the UI thread).</summary>
        public static LexiconPart Load(Func<string, bool> pick)
        {
            var w = new Dictionary<string, int>();
            var caps = new HashSet<string>();
            var next = new List<Tuple<string, string, int>>();
            var next2 = new List<Tuple<string, string, int>>();
            var asm = Assembly.GetExecutingAssembly();
            foreach (string name in asm.GetManifestResourceNames().Where(n => n.EndsWith(".tsv.gz") && pick(n)))
            {
                using (var s = asm.GetManifestResourceStream(name))
                using (var gz = new GZipStream(s, CompressionMode.Decompress))
                using (var r = new StreamReader(gz, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        var p = line.Split('\t');
                        if (p[0] == "W" && p.Length >= 4)
                        {
                            int c = int.Parse(p[2]);
                            int old;
                            w[p[1]] = w.TryGetValue(p[1], out old) ? Math.Max(old, c) : c;
                            if (p[3] == "1") caps.Add(p[1]);
                        }
                        else if (p[0] == "N" && p.Length >= 4)
                            next.Add(Tuple.Create(p[1], p[2], int.Parse(p[3])));
                        else if (p[0] == "T" && p.Length >= 4)
                            next2.Add(Tuple.Create(p[1], p[2], int.Parse(p[3])));
                    }
                }
            }

            var lex = new LexiconPart();
            lex.words = w.Keys.ToArray();
            Array.Sort(lex.words, StringComparer.Ordinal);
            lex.counts = new int[lex.words.Length];
            lex.cap = new bool[lex.words.Length];
            for (int i = 0; i < lex.words.Length; i++)
            {
                lex.index[lex.words[i]] = i;
                lex.counts[i] = w[lex.words[i]];
                lex.cap[i] = caps.Contains(lex.words[i]);
            }
            // Pack the followers: count them per word, then fill one array in word order (stable, so each word's
            // followers keep the file's order, best first).
            int n = lex.words.Length;
            var from = new int[next.Count];
            var to = new int[next.Count];
            var per = new int[n + 1];
            for (int t = 0; t < next.Count; t++)
            {
                int a, b;
                if (!lex.index.TryGetValue(next[t].Item1, out a) || !lex.index.TryGetValue(next[t].Item2, out b)) { from[t] = -1; continue; }
                from[t] = a; to[t] = b;
                per[a + 1]++;
            }
            for (int i = 0; i < n; i++) per[i + 1] += per[i];
            lex.nextStart = (int[])per.Clone();
            lex.nextId = new int[per[n]];
            lex.nextCount = new int[per[n]];
            var fill = new int[n];
            for (int t = 0; t < next.Count; t++)
            {
                if (from[t] < 0) continue;
                int at = lex.nextStart[from[t]] + fill[from[t]]++;
                lex.nextId[at] = to[t];
                lex.nextCount[at] = next[t].Item3;
            }
            next.Clear();
            foreach (var g in next2.GroupBy(t => t.Item1))
            {
                long key = lex.Key2(g.Key);
                if (key < 0) continue;
                lex.after2[key] = g.Where(t => lex.index.ContainsKey(t.Item2))
                                   .Select(t => new KeyValuePair<int, int>(lex.index[t.Item2], t.Item3)).ToArray();
            }
            return lex;
        }

        /// <summary>Writes the file <see cref="MappedLexiconPart"/> reads: the same words, counts and followers.</summary>
        public void WriteTo(string path)
        {
            int n = words.Length;
            var keys = after2.Keys.OrderBy(k => k).ToArray();
            int entries = keys.Sum(k => after2[k].Length);
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(f))
            {
                w.Write(MappedLexiconPart.Magic); w.Write(MappedLexiconPart.Version);
                w.Write(n); w.Write(nextId.Length); w.Write(keys.Length); w.Write(entries);
                w.Write(Total);
                foreach (long k in keys) w.Write(k);
                int at = 0;
                for (int i = 0; i < n; i++) { w.Write(at); at += words[i].Length; }
                w.Write(at);
                foreach (int c in counts) w.Write(c);
                foreach (int s in nextStart) w.Write(s);
                foreach (int x in nextId) w.Write(x);
                foreach (int x in nextCount) w.Write(x);
                int e = 0;
                foreach (long k in keys) { w.Write(e); e += after2[k].Length; }
                w.Write(e);
                foreach (long k in keys) foreach (var kv in after2[k]) w.Write(kv.Key);
                foreach (long k in keys) foreach (var kv in after2[k]) w.Write(kv.Value);
                foreach (bool b in cap) w.Write((byte)(b ? 1 : 0));
                if ((f.Position & 1) != 0) w.Write((byte)0);
                foreach (string s in words) foreach (char ch in s) w.Write((ushort)ch);
            }
        }

        /// <summary>The two-word context "a b" as one number (both word ids), or -1 if either word is unknown.</summary>
        long Key2(string ab)
        {
            if (ab == null) return -1;
            int sp = ab.IndexOf(' ');
            int a, b;
            if (sp <= 0 || !index.TryGetValue(ab.Substring(0, sp), out a) || !index.TryGetValue(ab.Substring(sp + 1), out b)) return -1;
            return ((long)a << 32) | (uint)b;
        }

        public int Frequency(string w)
        {
            int i;
            return index.TryGetValue(w, out i) ? counts[i] : 0;
        }

        public bool Contains(string w) { return index.ContainsKey(w); }

        /// <summary>Every word with how often it was seen.</summary>
        public IEnumerable<KeyValuePair<string, int>> All()
        {
            for (int i = 0; i < words.Length; i++) yield return new KeyValuePair<string, int>(words[i], counts[i]);
        }

        public bool IsCapitalized(string w)
        {
            int i;
            return index.TryGetValue(w, out i) && cap[i];
        }

        public IEnumerable<string> WithPrefix(string p)
        {
            int lo = 0, hi = words.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (string.CompareOrdinal(words[mid], p) < 0) lo = mid + 1; else hi = mid;
            }
            for (int i = lo; i < words.Length && words[i].StartsWith(p, StringComparison.Ordinal); i++) yield return words[i];
        }

        /// <summary>How often <paramref name="b"/> follows <paramref name="a"/> (0 if not among a's top followers).</summary>
        public int Follows(string a, string b)
        {
            int i, j;
            if (!index.TryGetValue(a, out i) || !index.TryGetValue(b, out j)) return 0;
            for (int k = nextStart[i]; k < nextStart[i + 1]; k++) if (nextId[k] == j) return nextCount[k];
            return 0;
        }

        /// <summary>How often <paramref name="c"/> follows the two words "<paramref name="ab"/>" ("i have"); 0 if not a top follower.</summary>
        public int Follows2(string ab, string c)
        {
            KeyValuePair<int, int>[] list;
            int j;
            if (!after2.TryGetValue(Key2(ab), out list) || !index.TryGetValue(c, out j)) return 0;
            foreach (var kv in list) if (kv.Key == j) return kv.Value;
            return 0;
        }

        long total = -1;

        /// <summary>All the word counts added up.</summary>
        public long Total { get { if (total < 0) total = counts.Sum(x => (long)x); return total; } }

        /// <summary>
        /// Does <paramref name="b"/> really go with <paramref name="a"/> before it: seen together at least half as
        /// often as two unrelated words that common would be by chance? A handful of stray "is would" in millions
        /// of words doesn't count; "the computer" or "was awesome" do.
        /// </summary>
        public bool GoesWith(string a, string b)
        {
            int c = Follows(a, b);
            if (c == 0) return false;
            if (total < 0) total = counts.Sum(x => (long)x);
            double expected = (double)Frequency(a) * Frequency(b) / Math.Max(1, total);
            return c >= 0.5 * expected;
        }

        /// <summary>Do we know what usually follows the two words "<paramref name="ab"/>"?</summary>
        public bool Knows2(string ab) { long k = Key2(ab); return k >= 0 && after2.ContainsKey(k); }

        public IEnumerable<KeyValuePair<string, int>> Followers2(string ab)
        {
            KeyValuePair<int, int>[] list;
            if (!after2.TryGetValue(Key2(ab), out list)) yield break;
            foreach (var kv in list) yield return new KeyValuePair<string, int>(words[kv.Key], kv.Value);
        }

        public IEnumerable<KeyValuePair<string, int>> Followers(string a)
        {
            int i;
            if (!index.TryGetValue(a, out i)) yield break;
            for (int k = nextStart[i]; k < nextStart[i + 1]; k++) yield return new KeyValuePair<string, int>(words[nextId[k]], nextCount[k]);
        }

        // ---------------- building (developer tool, run once) ----------------

        static bool InScript(string w, string lang)
        {
            foreach (char c in w)
            {
                if (!char.IsLetter(c)) continue;
                bool thai = c >= '฀' && c <= '๿', lao = c >= '຀' && c <= '໿';
                if (lang == "th" ? !thai : lang == "lo" ? !lao : (thai || lao || c > 'ɏ')) return false;
            }
            return true;
        }

        /// <summary>
        /// Count words and word pairs in Leipzig "*-sentences.txt" files (id TAB sentence) and write a
        /// compressed lexicon. Thai/Lao sentences are split into words with the Windows ICU word breaker.
        /// </summary>
        public static string Build(string lang, string outFile, IEnumerable<string> files, int maxWords, int minCount, int followers)
        {
            var ids = new Dictionary<string, int>();
            var names = new List<string>();
            var uni = new List<int>();
            var capMid = new List<int>();
            var lowMid = new List<int>();
            var pairs = new Dictionary<long, int>();
            // Three-word patterns (English only: Thai/Lao word splitting is too rough for them to help).
            bool triples = lang == "en";
            var tri = new Dictionary<(int, int, int), int>();
            var seen = new HashSet<int>();
            long sentences = 0, tokens = 0;

            Func<string, int> Id = w =>
            {
                int id;
                if (!ids.TryGetValue(w, out id))
                {
                    ids[w] = id = names.Count;
                    names.Add(w);
                    uni.Add(0); capMid.Add(0); lowMid.Add(0);
                }
                return id;
            };

            // "path@5" counts that source 5 times (e.g. casual chat text over formal Wikipedia).
            foreach (string spec in files)
            {
                int at = spec.LastIndexOf('@');
                int weight = 1;
                string file = spec;
                if (at > 2 && int.TryParse(spec.Substring(at + 1), out weight)) file = spec.Substring(0, at);
                else weight = 1;
                foreach (string raw in File.ReadLines(file, Encoding.UTF8))
                {
                    int tab = raw.IndexOf('\t');
                    string s = tab >= 0 ? raw.Substring(tab + 1) : raw;
                    if (!seen.Add(s.GetHashCode())) continue; // same sentence in two corpora
                    sentences++;

                    int prev = -1, prev2 = -1;
                    bool sentenceStart = true;
                    int i = 0;
                    while (i < s.Length)
                    {
                        char c = s[i];
                        if (!TextBuffer.IsWordChar(c))
                        {
                            if (!char.IsWhiteSpace(c)) prev = prev2 = -1; // punctuation breaks the chain
                            if (".!?".IndexOf(c) >= 0) sentenceStart = true;
                            i++;
                            continue;
                        }
                        int start = i;
                        while (i < s.Length && TextBuffer.IsWordChar(s[i])) i++;
                        string run = s.Substring(start, i - start).Trim('\'', '’');
                        foreach (string part in Segmenter.Words(run))
                        {
                            if (!TextBuffer.IsLearnable(part) || !InScript(part, lang)) { prev = prev2 = -1; sentenceStart = false; continue; }
                            string key = part.ToLowerInvariant();
                            int id = Id(key);
                            uni[id] += weight;
                            tokens++;
                            if (!sentenceStart && char.IsUpper(part[0]) && !(part.Length > 1 && char.IsUpper(part[1]))) capMid[id]++;
                            else if (char.IsLower(part[0])) lowMid[id]++;
                            if (prev >= 0)
                            {
                                long k = ((long)prev << 32) | (uint)id;
                                int pc;
                                pairs.TryGetValue(k, out pc);
                                pairs[k] = pc + weight;
                                if (triples && prev2 >= 0)
                                {
                                    var t = (prev2, prev, id);
                                    int tc;
                                    tri.TryGetValue(t, out tc);
                                    tri[t] = tc + weight;
                                }
                            }
                            prev2 = prev;
                            prev = id;
                            sentenceStart = false;
                        }
                    }
                }
            }

            // Keep the most common words, and for each the most common followers among them.
            var keep = Enumerable.Range(0, names.Count).Where(x => uni[x] >= minCount)
                                 .OrderByDescending(x => uni[x]).Take(maxWords).ToList();
            var kept = new HashSet<int>(keep);
            var follow = new Dictionary<int, List<KeyValuePair<int, int>>>();
            foreach (var kv in pairs)
            {
                if (kv.Value < 2) continue;
                int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xFFFFFFFF);
                if (!kept.Contains(a) || !kept.Contains(b)) continue;
                List<KeyValuePair<int, int>> l;
                if (!follow.TryGetValue(a, out l)) follow[a] = l = new List<KeyValuePair<int, int>>();
                l.Add(new KeyValuePair<int, int>(b, kv.Value));
            }

            int pairCount = 0, triCount = 0;
            using (var f = File.Create(outFile))
            using (var gz = new GZipStream(f, CompressionLevel.Optimal))
            using (var w = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                w.WriteLine("# Predictive Text lexicon (" + lang + "), built from the Leipzig Corpora Collection (CC BY), https://wortschatz.uni-leipzig.de"
                            + (lang == "lo" ? ", Lao Wikipedia (CC BY-SA) and SEA-CommonCrawl by Sailor2 (ODC-BY), https://huggingface.co/datasets/sailor2/sea-commoncrawl" : ""));
                foreach (int x in keep)
                    w.WriteLine("W\t" + names[x] + "\t" + uni[x] + "\t" + (capMid[x] > lowMid[x] ? "1" : "0"));
                foreach (var kv in follow)
                    foreach (var b in kv.Value.OrderByDescending(p => p.Value).Take(followers))
                    {
                        w.WriteLine("N\t" + names[kv.Key] + "\t" + names[b.Key] + "\t" + b.Value);
                        pairCount++;
                    }
                // "T  w1 w2  w3  count": the most common words after each common two-word context.
                foreach (var g in tri.Where(kv => kv.Value >= 3 && kept.Contains(kv.Key.Item1) && kept.Contains(kv.Key.Item2) && kept.Contains(kv.Key.Item3))
                                     .GroupBy(kv => (kv.Key.Item1, kv.Key.Item2)))
                    foreach (var t in g.OrderByDescending(kv => kv.Value).Take(Math.Min(followers, 60)))
                    {
                        w.WriteLine("T\t" + names[t.Key.Item1] + " " + names[t.Key.Item2] + "\t" + names[t.Key.Item3] + "\t" + t.Value);
                        triCount++;
                    }
            }
            return lang + ": " + sentences + " sentences, " + tokens + " words read, " + names.Count + " distinct; kept "
                + keep.Count + " words, " + pairCount + " word pairs and " + triCount + " three-word patterns -> " + new FileInfo(outFile).Length / 1024 + " KB";
        }
    }
}
