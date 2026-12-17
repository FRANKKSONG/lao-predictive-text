using System;
using System.Collections.Generic;
using System.Linq;

namespace PredictiveText
{
    /// <summary>
    /// Lao word suggestions in the order a Lao speaker expects: real, everyday words first (ວຸ້ → ວຸ້ນ, then ວຸ້ນວາຍ),
    /// never made-up ones ahead of them. The word lists come from cut-up news text, so they hold pieces of longer
    /// words (ກິ, ຄວາ, ສະ) and rare spellings; those go last or not at all. Thai and other words keep the model's order.
    /// </summary>
    internal static class LaoSuggest
    {
        static bool IsLao(string w) { return w.Any(c => c >= '຀' && c <= '໿'); }
        static bool IsThai(string w) { return w.Length > 0 && w.All(c => c >= '\u0E01' && c <= '\u0E5B'); }

        static HashSet<string> thaiWords;

        /// <summary>In the Thai word list (PyThaiNLP, about 62,000 words): a real Thai word.</summary>
        internal static bool InThaiDictionary(string w)
        {
            if (thaiWords == null)
            {
                var d = new HashSet<string>();
                try
                {
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    string name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("thai-dictionary.txt.gz"));
                    if (name != null)
                        using (var st = asm.GetManifestResourceStream(name))
                        using (var gz = new System.IO.Compression.GZipStream(st, System.IO.Compression.CompressionMode.Decompress))
                        using (var r = new System.IO.StreamReader(gz, System.Text.Encoding.UTF8))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null) if (line.Length > 0 && line[0] != '#') d.Add(line);
                        }
                }
                catch { }
                thaiWords = d;
            }
            return thaiWords.Contains(w);
        }

        /// <summary>
        /// Thai: 0 what you use, 1 a real word, 2 a piece of a word or a misspelling from the web text (สวัฟ, อยเลอ):
        /// not in the Thai word list and short or uncommon. Common compounds the list lacks (ไม่มี) stay real.
        /// </summary>
        static int ThaiTier(string w, Model model)
        {
            if (model.Uses(w) >= 2) return 0;
            if (InThaiDictionary(w)) return 1;
            int f = model.Lex != null ? model.Lex.Frequency(w) : 0;
            return w.Length <= 4 || f < 200 ? 2 : 1; // short and not listed: a piece (อร์, อร์ด)
        }

        /// <summary>Thai words best first: real ones before pieces; pieces only when there's hardly anything real.</summary>
        static List<string> OrderThai(IEnumerable<string> words, Model model)
        {
            var list = words.Distinct().Select((w, i) => new { w, i, t = IsThai(w) ? ThaiTier(w, model) : 1 })
                            .OrderBy(x => x.t).ThenBy(x => x.i).ToList();
            if (list.Count(x => x.t < 2) >= 2) list = list.Where(x => x.t < 2).ToList();
            return list.Select(x => x.w).ToList();
        }

        /// <summary>0 everyday (taught, chat words, what you often type), 1 a real word, 2 a piece of a longer word or rare.</summary>
        static int Tier(string w, Model model, Karaoke k)
        {
            if (!IsLao(w) || k == null || !k.Ready) return 1;
            if (k.IsEveryday(w) || model.Uses(w) >= 2) return 0;
            if (k.IsFragment(w) || !k.IsRealWord(w)) return 2;
            bool listed = Karaoke.InDictionary(w);
            // Spellings seen only a handful of times in ~50 million words of Lao text are typos, not words (ວຸ້ງ),
            // unless the dictionary has them.
            if (k.Frequency(w) < 20 && !listed) return 2;
            // Not in the dictionary and short or uncommon: a piece of a word or a misspelling from the web text
            // (ນ້, ຖະ, ວາມ). Common compounds the dictionary lacks (ຫຼາຍກວ່າ, ຫຼັງຈາກ) stay.
            if (!listed && (w.Length <= 2 || k.Frequency(w) < 200)) return 2;
            return 1;
        }

        static bool Clean(string w, Karaoke k) { return !IsLao(w) || k == null || !k.Ready || k.IsCleanWord(w); }

        /// <summary>Best first, keeping the given order inside each tier; a word goes before its own compounds (ວຸ້ນ, ວຸ້ນວາຍ).</summary>
        static List<string> Order(IEnumerable<string> words, Model model, Karaoke k)
        {
            var list = words.Distinct().Select((w, i) => new { w, i, t = Tier(w, model, k) })
                            .OrderBy(x => x.t).ThenBy(x => x.i).Select(x => x.w).ToList();
            for (int i = 1; i < list.Count; i++)
            {
                int j = list.FindIndex(0, i, x => x.Length > list[i].Length && x.StartsWith(list[i], StringComparison.Ordinal));
                if (j >= 0 && Tier(list[i], model, k) <= Tier(list[j], model, k))
                {
                    string w = list[i];
                    list.RemoveAt(i);
                    list.Insert(j, w);
                }
            }
            return list;
        }

        /// <summary>
        /// What usually comes right after a word in everyday Lao, best first (Frank, 2026-11-24). Ranked before what the
        /// word lists say; more can be taught in Settings → Lao words (word pairs).
        /// </summary>
        static readonly Dictionary<string, string[]> CommonAfter = new Dictionary<string, string[]>
        {
            { "ສະບາຍດີ", new[] { "ທຸກຄົນ" } },
            { "ເປັນ", new[] { "ແນວໃດ", "ຈັ່ງໃດ", "ແບບນີ້" } },
        };

        /// <summary>The next words you or Frank ranked for <paramref name="w"/>, best first.</summary>
        static List<string> TaughtAfter(Karaoke k, LaoMemory mem, string w)
        {
            var list = new List<string>();
            if (mem != null) list.AddRange(mem.PairOrderOf(w));
            string[] common;
            if (CommonAfter.TryGetValue(w, out common)) list.AddRange(common);
            if (k != null && k.Ready) list.AddRange(k.RankedAfter(w));
            return list.Distinct().ToList();
        }

        /// <summary>
        /// Lao words are mostly two or more syllables: a next word that is usually just the first half of a word
        /// (ທຸກ in ທຸກຄົນ, ແນວ in ແນວໃດ, ປີ in ປີໃໝ່) is offered whole. A word that stands on its own (ທ່ານ) stays.
        /// </summary>
        static string Whole(Model model, Karaoke k, string prev, string next)
        {
            if (k == null || !k.Ready || new System.Globalization.StringInfo(next).LengthInTextElements > 4) return next;
            if (prev != null && (k.IsRealWord(prev + next) || k.IsEveryday(prev + next))) return next; // ທຸກ + ມື້ = ທຸກມື້ already
            int own = Math.Max(1, k.Frequency(next));
            foreach (string n2 in NextWords(model, k, next, prev, 3, null, false))
            {
                string w = next + n2;
                if ((k.IsRealWord(w) || k.IsEveryday(w)) && k.Frequency(w) * 4 >= own) return w;
            }
            return next;
        }

        /// <summary>
        /// Thai/Lao typed without spaces ("ສະບາຍດີທຸກ"): the suggestions for the end of the run. Tries the longest tail
        /// that starts at a word boundary and has completions ("ສະບາຍດີທຸກ" → "ທຸກ" → ທຸກຄົນ), with the words before it
        /// as context (<paramref name="context"/> gives the two words before a position in the run).
        /// <paramref name="prefixStart"/> = where in the run the suggestions start (what a pick replaces).
        /// </summary>
        public static List<string> RunCompletions(Model model, Karaoke k, string run, Func<int, string[]> context, int max, LaoMemory memory, out int prefixStart)
        {
            var bounds = Segmenter.Boundaries(run).ToList();
            prefixStart = bounds[bounds.Count - 1];
            // The splitter can't place the first letters of the next word ("ສະບາຍດີທ"): also start right after any
            // real word that ends in the last few letters (ສະບາຍດີ|ທ → ທຸກ, ທ່ານ ...).
            int[] letters = System.Globalization.StringInfo.ParseCombiningCharacters(run);
            foreach (int cut in letters.Where(c => c > 0 && c >= run.Length - 4))
            {
                if (bounds.Contains(cut)) continue;
                foreach (int start in letters.Where(s => s < cut && cut - s <= 12))
                {
                    string before = run.Substring(start, cut - start);
                    if (model.Knows(before) && (!IsLao(before) || Tier(before, model, k) == 0) && (start == 0 || bounds.Contains(start))) { bounds.Add(cut); break; }
                }
            }
            bounds = bounds.Distinct().OrderBy(b => b).ToList();
            for (int i = Math.Max(0, bounds.Count - 4); i < bounds.Count; i++)
            {
                string prefix = run.Substring(bounds[i]);
                if (prefix.Length > 30 || prefix.Length == 0) continue;
                var c = context(bounds[i]);
                var merged = Completions(model, k, prefix, c[0], c[1], max, memory).Where(w => w != prefix).ToList();
                if (merged.Count == 0) continue;
                prefixStart = bounds[i];
                return merged;
            }
            return new List<string>();
        }

        /// <summary>
        /// Karaoke words read together, not one by one (Frank: "sah jai" is ສະໃຈ; after "lom hai " comes ລົມຫາຍໃຈ).
        /// Tries the likely Lao of the last one or two typed words (and <paramref name="run"/>, the word being typed),
        /// joined, and keeps what is a real Lao word, or the start of one (ລົມ + ຫາຍ → ລົມຫາຍໃຈ). Returns each Lao
        /// word with how many letters at the end of the text it replaces, best first.
        /// </summary>
        internal static bool DebugPhrases;       // dev only: keep the scores behind the last KaraokePhrases
        internal static string LastPhraseScores;

        public static List<KeyValuePair<string, int>> KaraokePhrases(Model model, Karaoke k, string tail, string run, string laoBefore, int max)
        {
            var scored = new Dictionary<string, KeyValuePair<double, int>>();
            var found = System.Text.RegularExpressions.Regex.Matches(tail, "[A-Za-z]+");
            if (found.Count == 0 || k.EnglishShare(tail + " " + run) > 0.5) return new List<KeyValuePair<string, int>>(); // half English ("phik thai") still tries
            Func<string, bool> isWord = w => k.IsEveryday(w) || Karaoke.InDictionary(w) || (k.IsRealWord(w) && k.Frequency(w) >= 50);
            Action<string, double, int> add = (w, sc, span) =>
            {
                KeyValuePair<double, int> old;
                if (!scored.TryGetValue(w, out old) || old.Key < sc) scored[w] = new KeyValuePair<double, int>(sc, span);
            };
            for (int take = Math.Min(3, found.Count); take >= 1; take--)
            {
                var words = new List<string>();
                for (int i = found.Count - take; i < found.Count; i++) words.Add(found[i].Value);
                if (run.Length > 0) words.Add(run);
                if (words.Count < 2 && run.Length > 0) continue; // one word alone: its own options already show
                int span = tail.Length - found[found.Count - take].Index + run.Length;
                if (take == 3)
                {
                    // Three words back: only the whole reading of them ("saeng sa wang" ແສງສະຫວ່າງ), no combinations.
                    double c3;
                    string whole3 = k.Convert(string.Join(" ", words).ToLowerInvariant(), out c3);
                    if (whole3 != null && whole3.IndexOf(' ') < 0 && whole3.Length >= 6 && isWord(whole3)) add(whole3, run.Length > 0 ? 5 : 2.5, span);
                    continue;
                }
                var opts = new List<List<string>>();
                int width = words.Count >= 3 ? 4 : words.Count == 2 ? 6 : 6; // more readings when there are fewer words to combine
                for (int i = 0; i < words.Count; i++)
                {
                    var o = k.WordOptions(words[i], i == 0 ? laoBefore : null, width);
                    // Inside a phrase "ai" can be າຍ too (lom hai → ລົມຫາຍໃຈ, sa bai → ສະບາຍ): its best reading as "aiy" third.
                    if (words[i].EndsWith("ai", StringComparison.OrdinalIgnoreCase))
                    {
                        string alt = k.WordOptions(words[i] + "y", null, 4).FirstOrDefault(x => !o.Contains(x));
                        if (alt != null && !o.Contains(alt)) o.Insert(Math.Min(2, o.Count), alt);
                    }
                    opts.Add(o);
                }
                // A spelling you taught for these words together ("sa bai" ສະບາຍ) is one reading of all of them.
                string together = string.Join(" ", words).ToLowerInvariant();
                // The whole-sentence reading of these words, when it is one common word ("lum phong" ລຳໂພງ, "nam man" ນ້ຳມັນ).
                if (words.Count >= 2)
                {
                    double conf;
                    string whole = k.Convert(together, out conf);
                    if (whole != null && whole.IndexOf(' ') < 0 && whole.Length >= 4 && (isWord(whole) || k.IsRealWord(whole))) add(whole, run.Length > 0 ? 4.5 : 2.5, span);
                }
                foreach (string m in words.Count >= 2 ? k.MeaningsFor(together) : new string[0])
                {
                    if (run.Length > 0 && isWord(m)) add(m, 4, span);
                    foreach (string w in model.Suggest(m, null, null, 4))
                        if (w.Length > m.Length && w.StartsWith(m, StringComparison.Ordinal) && isWord(w)) add(w, 3 + Math.Log(1 + k.Frequency(w)) / 8, span);
                }
                if (opts.Any(o => o.Count == 0)) continue;
                // every combination of the options (3 × 3 × 3 at most), the first options counting most
                var combos = new List<KeyValuePair<string, int>> { new KeyValuePair<string, int>("", 0) };
                foreach (var o in opts)
                    combos = combos.SelectMany(c => o.Select((x, r) => new KeyValuePair<string, int>(c.Key + x, c.Value + r))).ToList();
                foreach (var c in combos)
                {
                    double rank = 0.2 * c.Value + (take == 1 ? 4 : 0); // words read together always beat one word alone
                    // what you're typing completes a real word: "sah jai" → ສະໃຈ
                    if (run.Length > 0 && isWord(c.Key)) add(c.Key, 3 + Math.Log(1 + k.Frequency(c.Key)) / 8 - rank, span);
                    // the words so far start a real word: "lom hai " → ລົມຫາຍໃຈ
                    if (c.Key.Length < 2) continue;
                    foreach (string w in model.Suggest(c.Key, null, null, 16))
                        if (w.Length > c.Key.Length && w.StartsWith(c.Key, StringComparison.Ordinal) && isWord(w))
                            add(w, 2 + Math.Log(1 + k.Frequency(w)) / 8 - rank, span);
                }
            }
            if (DebugPhrases) LastPhraseScores = string.Join(", ", scored.OrderByDescending(kv => kv.Value.Key).Take(8).Select(kv => kv.Key + "=" + kv.Value.Key.ToString("0.00")));
            return scored.OrderByDescending(kv => kv.Value.Key).Take(max).Select(kv => new KeyValuePair<string, int>(kv.Key, kv.Value.Value)).ToList();
        }

        /// <summary>Words that finish <paramref name="prefix"/> (Thai/Lao, no spaces), plus the prefix joined with what usually follows it.</summary>
        public static List<string> Completions(Model model, Karaoke k, string prefix, string p1, string p2, int max, LaoMemory memory = null)
        {
            bool lao = IsLao(prefix) && k != null && k.Ready;
            // Your ranking (Settings → Lao words) counts even before the converter has loaded.
            var mem = IsLao(prefix) ? memory ?? (k != null ? k.Memory : null) : null;
            var words = model.Suggest(prefix, p1, p2, lao || IsThai(prefix) ? max * 4 : max).Where(w => Clean(w, k)).ToList();
            // Thai and Lao have no spaces between words: when what you typed is already a word, also offer it joined
            // with what usually follows it (ความ → ความรู้, ທຸກ → ທຸກຄົນ, ສະບາຍດີ → ສະບາຍດີທ່ານ). In Lao the prefix
            // must be a real word, not a piece of one (ກິ + ພີ), and the next words are real words in context.
            var joined = new List<string>();
            var strong = new List<string>(); // taught follow-ups and whole phrases: before the longer words
            if ((model.Knows(prefix) || (lao && k.IsEveryday(prefix))) && (!lao || Tier(prefix, model, k) < 2))
            {
                var taught = lao ? TaughtAfter(k, mem, prefix) : new List<string>();
                foreach (string next in lao ? NextWords(model, k, prefix, p1, max, mem) : model.Suggest("", prefix, p1, max))
                {
                    if (!Segmenter.IsComplex(next)) continue;
                    string whole = lao && !taught.Contains(next) ? Whole(model, k, prefix, next) : next;
                    string j = prefix + whole;
                    if (joined.Contains(j)) continue;
                    joined.Add(j);
                    if (lao && taught.Contains(next)) strong.Add(j);
                }
            }
            // Nothing longer starts with it and nothing usually follows it: no bar.
            if (words.Count == 0 && joined.Count == 0 && !(mem != null && mem.RankedCompletions(prefix).Count > 0)) return words;
            var merged = new List<string>();
            for (int i = 0; i < Math.Max(joined.Count, words.Count); i++)
            {
                if (i < joined.Count && !merged.Contains(joined[i])) merged.Add(joined[i]);
                if (i < words.Count && !merged.Contains(words[i])) merged.Add(words[i]);
            }
            var ordered = merged;
            if (IsThai(prefix)) ordered = OrderThai(merged, model);
            if (lao)
            {
                // Pieces of words and rare spellings only when there's hardly anything real to offer.
                // Real words first; a word + the next word counts as good too, even when the two together aren't a
                // dictionary word (ສະບາຍດີທ່ານ). Pieces of words and rare spellings only when there's hardly anything else.
                ordered = Order(merged, model, k);
                var good = ordered.Where(w => Tier(w, model, k) < 2 || joined.Contains(w)).ToList();
                if (good.Count >= 2) ordered = good;
                // Taught follow-ups and whole phrases first (ເປັນ → ເປັນແນວໃດ, ສະບາຍດີ → ສະບາຍດີທຸກຄົນ), up to three.
                var first = strong.Take(3).ToList();
                ordered = first.Concat(ordered.Where(w => !first.Contains(w))).ToList();
            }
            // What you ranked for these letters (Settings → Lao words) comes first, in your order; what you removed, never.
            if (mem != null)
            {
                var mine = mem.RankedCompletions(prefix);
                ordered = mine.Concat(ordered.Where(w => !mine.Contains(w) && !mem.CompletionRemoved(prefix, w))).ToList();
            }
            return ordered.Take(max).ToList();
        }

        /// <summary>
        /// Karaoke autocomplete: longer karaoke words you use (from your typing and chats) or that it knows, starting
        /// with what you've typed, each with its Lao (saba → sabaidee → ສະບາຍດີ). Best first, at most 3.
        /// </summary>
        public static List<KeyValuePair<string, string>> KaraokeCompletions(Model model, Karaoke k, string run, string prev, ICollection<string> already)
        {
            var result = new List<KeyValuePair<string, string>>();
            if (k == null || !k.Ready || run.Length < 2) return result;
            string low = run.ToLowerInvariant();
            var candidates = model.Suggest(low, null, null, 12).Select(w => w.ToLowerInvariant())
                                  .Concat(k.SpellingsStartingWith(low))
                                  .Where(w => w.Length > low.Length && w.StartsWith(low, StringComparison.Ordinal) && w.All(ch => ch < 128 && char.IsLetter(ch)))
                                  .Distinct()
                                  .Where(w => k.IsKnownSpelling(w) || (model.Uses(w) >= 3 && k.EnglishShare(w) < 0.5))
                                  .OrderByDescending(w => model.Uses(w)).ThenByDescending(w => k.IsKnownSpelling(w)).ThenBy(w => w.Length)
                                  .Take(6);
            foreach (string w in candidates)
            {
                string lao = k.WordOptions(w, prev, 1).FirstOrDefault();
                if (lao == null || (already != null && already.Contains(lao)) || result.Any(r => r.Value == lao)) continue;
                result.Add(new KeyValuePair<string, string>(w, lao));
                if (result.Count >= 3) break;
            }
            return result;
        }

        // The everyday ໃ words (textbook ch. 13) whose ໄ spelling is almost always a typo. Not the rest of the
        // textbook's 30: ໄຂ່ (egg), ໄຂ້ (fever), ໄຮ່, ໄຫຼ, ໄໝ, ໄຕ, ໄຕ້ are real words with ໄ today.
        public static readonly string[] MaiMuanWords = { "ໃຈ", "ໃນ", "ໃຊ້", "ໃສ່", "ໃສ", "ໃດ", "ໃຜ", "ໃກ້", "ໃຫ້", "ໃຫຍ່", "ໃໝ່", "ໃບ" }; // ໃສ: Frank, ໄສ is a typo

        /// <summary>
        /// ໄ typed in an everyday ໃ word (ໄຈ): the fixed text from that ໄ to the end of <paramref name="run"/> (ໃຈ),
        /// or null. Only once it can't be anything else: ໄດ could still become ໄດ້, so it waits for the next letter;
        /// ຮ້ອງໄຫ້ (to cry) stays. <paramref name="start"/> = where the ໄ is in the run.
        /// </summary>
        public static string MaiMuan(Lexicon lex, string run, string before, out int start, out string word)
        {
            start = -1;
            word = null;
            // The last few ໄ (ໄບໄມ້: the ໄບ one, not the ໄ of ໄມ້), newest first.
            for (int i = run.LastIndexOf('ໄ'); i >= 0 && run.Length - i <= 8; i = i > 0 ? run.LastIndexOf('ໄ', i - 1) : -1)
            {
                string s = run.Substring(i), found = null;
                foreach (string w in MaiMuanWords)
                {
                    string typo = "ໄ" + w.Substring(1);
                    // The whole syllable: ໄດ in ໄດ້ is not ໃດ (a tone mark or vowel after it belongs to it).
                    if (s.StartsWith(typo, StringComparison.Ordinal) && (s.Length == typo.Length || SyllableStart(s[typo.Length]))
                        && (found == null || w.Length > found.Length)) found = w;
                }
                if (found == null || CouldBeMaiMalai(lex, s, found)) continue;
                if (found == "ໃຫ້" && (before + run.Substring(0, i)).EndsWith("ຮ້ອງ")) continue; // ຮ້ອງໄຫ້: to cry
                word = found;
                start = i;
                return "ໃ" + s.Substring(1);
            }
            return null;
        }

        // A syllable written with ໃ/ໄ: the vowel, one consonant (or ຫ + ງ ຍ ນ ມ ລ ວ), maybe ◌ຼ, maybe a tone mark. It has
        // no final consonant, so the next letter (or a space) shows where it ends.
        static readonly System.Text.RegularExpressions.Regex AiSyllable =
            new System.Text.RegularExpressions.Regex(@"\Gໃ(ຫ[ງຍນມລວ]|[ກ-ຮໜໝ])ຼ?[່-໋]?");

        /// <summary>
        /// ໃ typed where ໄ belongs (ໃປ → ໄປ, ໃດ້ → ໄດ້): once the syllable after the ໃ is finished and it isn't one of the
        /// 30 written with ໃ (textbook ch. 13), while its ໄ spelling is a real word. Returns the fixed text from that ໃ
        /// to the end of <paramref name="text"/> (what follows stays), or null. <paramref name="start"/> = where the ໃ is.
        /// </summary>
        public static string MaiMalai(Lexicon lex, string text, out int start, out string word)
        {
            start = -1;
            word = null;
            for (int i = text.LastIndexOf('ໃ'); i >= 0 && text.Length - i <= 10; i = i > 0 ? text.LastIndexOf('ໃ', i - 1) : -1)
            {
                var m = AiSyllable.Match(text, i);
                if (!m.Success) continue;
                string syl = m.Value, after = text.Substring(i + syl.Length);
                if (after.Length == 0 || !SyllableStart(after[0])) continue; // still being typed
                if (syl.EndsWith("ຫ") && "ງຍນມລວ".IndexOf(after[0]) >= 0) continue; // ໃຫ + ຍ: could still be ໃຫຍ່
                if (LaoChecker.IsMaiMuanSyllable(syl)) continue;
                string mai = "ໄ" + syl.Substring(1);
                if (lex.Frequency(mai) < 30) continue; // no ໄ word either: leave it
                word = mai;
                start = i;
                return mai + after;
            }
            return null;
        }

        /// <summary>Starts a new syllable (a consonant, a leading vowel, a space…), not a mark of the one before.</summary>
        static bool SyllableStart(char c) { return !((c >= '\u0EB0' && c <= '\u0EBD') || (c >= '\u0EC8' && c <= '\u0ECD')); }

        /// <summary>Could the letters still become a real word written with ໄ (ໄດ → ໄດ້, ໄຜ → ໄຜ່)?</summary>
        static bool CouldBeMaiMalai(Lexicon lex, string s, string maiMuan)
        {
            string typo = "ໄ" + maiMuan.Substring(1);
            int enough = Math.Max(30, lex.Frequency(maiMuan) / 50);
            foreach (string w in lex.WithPrefix(s))
            {
                if (w == typo) continue; // the typo itself (ໄຈ) is no word
                int f = lex.Frequency(w);
                if (f < enough) continue;
                if (lex.Frequency("ໃ" + w.Substring(1)) * 3 >= f) continue; // a misspelling of a ໃ word (ໄຈດີ)
                return true;
            }
            // Loanwords the word splitter cuts after the ໄ syllable (ໄບ + ເດັນ Biden, ໄບ + ເບິນ Bible, ໄບ + ໂອ bio):
            // wait while what follows could still be one of them.
            // Right after the ໄ syllable that only matters when the ໄ spelling is common itself (ໄບ, a quarter as
            // common as ໃບ); ໄຈ, ໄນ, ໄຊ້ are plain typos and get fixed at once.
            if (s.Length >= typo.Length && s.StartsWith(typo, StringComparison.Ordinal))
            {
                string rest = s.Substring(typo.Length);
                if (rest.Length == 0 && lex.Frequency(typo) * 7 < lex.Frequency(maiMuan)) return false;
                foreach (var kv in lex.Followers(typo))
                    if (kv.Value >= 20 && (kv.Key.StartsWith(rest, StringComparison.Ordinal) || rest.StartsWith(kv.Key, StringComparison.Ordinal))
                        && kv.Value > lex.Follows(maiMuan, kv.Key) + lex.Frequency(maiMuan + kv.Key)) return true; // not ໃບ + ໄມ້ (ໃບໄມ້)
            }
            return false;
        }

        /// <summary>The likely next words after <paramref name="p1"/>; after a Lao word its known pairs and compounds come first (ວຸ້ນ → ວາຍ).</summary>
        public static List<string> NextWords(Model model, Karaoke k, string p1, string p2, int max, LaoMemory memory = null, bool taughtFirst = true)
        {
            bool lao = p1 != null && IsLao(p1) && k != null && k.Ready;
            var mem = p1 != null && IsLao(p1) ? memory ?? (k != null ? k.Memory : null) : null;
            var mine = mem != null ? mem.PairOrderOf(p1).ToList() : new List<string>();
            string[] common;
            if (taughtFirst && lao && CommonAfter.TryGetValue(p1, out common)) mine = mine.Concat(common.Where(c => !mine.Contains(c))).ToList();
            if (!lao && p1 != null && IsThai(p1)) return OrderThai(model.Suggest("", p1, p2, max * 2), model).Take(max).ToList();
            if (!lao) return mine.Concat(model.Suggest("", p1, p2, max).Where(w => !mine.Contains(w))).Take(max).ToList();
            var cand = new List<string>();
            cand.AddRange(k.PairsAfter(p1));
            cand.AddRange(k.Continuations(p1));
            cand.AddRange(model.Suggest("", p1, p2, max * 3));
            // A word the lists only know in parts (ຫຼາຍຄົນ = ຫຼາຍ + ຄົນ): what follows its last part after the one before
            // it (ຫຼາຍ ຄົນ → ເວົ້າ, ມັກ…), then after the last part alone.
            var parts = Segmenter.Words(p1);
            if (parts.Count >= 2)
            {
                string last = parts[parts.Count - 1], before = parts[parts.Count - 2];
                cand.AddRange(model.Suggest("", last, before, max * 3));
                cand.AddRange(k.PairsAfter(last));
                cand.AddRange(model.Suggest("", last, null, max * 2));
            }
            // The ones you ranked come first, in your order; then the rest, everyday words first. Pieces of words and
            // rare spellings aren't next words: they'd make up words (ຄວາມ + ສະ).
            // what you (or Frank) taught counts as is; the rest must be cleanly spelled
            var ranked = mine.Concat(k.RankedAfter(p1).Where(w => Clean(w, k))).Distinct().ToList();
            // A word mostly written as the start of one longer word (ວຸ້ນ in ວຸ້ນວາຍ): that word's rest comes first.
            int own = k.Frequency(p1);
            ranked.AddRange(k.Continuations(p1).Where(x => !ranked.Contains(x) && own > 0 && k.Frequency(p1 + x) * 2 >= own && Clean(x, k)));
            var rest = Order(cand.Where(w => !ranked.Contains(w) && Clean(w, k) && (!IsLao(w) || Tier(w, model, k) < 2)), model, k);
            return ranked.Concat(rest).Take(max).ToList();
        }
    }
}
