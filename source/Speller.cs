using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>One spelling mistake in a text: where it is and what the checker would do about it.</summary>
    internal struct SpellError
    {
        public int Start, Length;
        public int Action;          // 0 none, 1 get suggestions, 2 replace, 3 delete (a repeated word)
        public string Replacement;  // for Action 2
    }

    /// <summary>
    /// A spell checker for one English: the one built into Windows here; the Mac version plugs in its own
    /// (set <see cref="Speller.EngineFactory"/> before making a Speller).
    /// </summary>
    internal interface ISpellEngine
    {
        bool IsCorrect(string word);
        List<SpellError> Check(string text);
        List<string> Suggest(string word, int max);
    }

    /// <summary>
    /// English spelling + a few grammar rules, using the spell checker built into Windows
    /// (the same one Edge and the touch keyboard use; offline, Windows 8+).
    /// </summary>
    internal sealed class Speller
    {
        /// <summary>Makes the spell checker for a language tag (en-US...), or null when there's none.</summary>
        public static Func<string, ISpellEngine> EngineFactory = WindowsSpellEngine.Create;

        /// <summary>The Windows Spell Checking API behind <see cref="ISpellEngine"/>.</summary>
        sealed class WindowsSpellEngine : ISpellEngine
        {
            readonly ISpellChecker checker;
            WindowsSpellEngine(ISpellChecker c) { checker = c; }

            public static ISpellEngine Create(string tag)
            {
                try
                {
                    var factory = (ISpellCheckerFactory)new SpellCheckerFactory();
                    return factory.IsSupported(tag) ? new WindowsSpellEngine(factory.CreateSpellChecker(tag)) : null;
                }
                catch { return null; }
            }

            public bool IsCorrect(string word)
            {
                ISpellingError e;
                return checker.Check(word).Next(out e) != 0;
            }

            public List<SpellError> Check(string text)
            {
                var list = new List<SpellError>();
                var en = checker.Check(text);
                ISpellingError e;
                while (en.Next(out e) == 0)
                    list.Add(new SpellError { Start = (int)e.StartIndex, Length = (int)e.Length, Action = e.CorrectiveAction, Replacement = e.CorrectiveAction == 2 ? e.Replacement : null });
                return list;
            }

            public List<string> Suggest(string word, int max)
            {
                var list = new List<string>();
                var s = checker.Suggest(word);
                var buf = new string[1];
                IntPtr fetched = Marshal.AllocCoTaskMem(4);
                try
                {
                    while (list.Count < max && s.Next(1, buf, fetched) == 0) list.Add(buf[0]);
                }
                finally { Marshal.FreeCoTaskMem(fetched); }
                return list;
            }
        }

        #region Windows Spell Checking API (spellcheck.h)
        [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellCheckerFactory
        {
            IEnumString SupportedLanguages { get; }
            [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
            ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
        }

        [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellChecker
        {
            string LanguageTag { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
            IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
            IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
            void Add([MarshalAs(UnmanagedType.LPWStr)] string word);
            void Ignore([MarshalAs(UnmanagedType.LPWStr)] string word);
            void AutoCorrect([MarshalAs(UnmanagedType.LPWStr)] string from, [MarshalAs(UnmanagedType.LPWStr)] string to);
            byte GetOptionValue([MarshalAs(UnmanagedType.LPWStr)] string optionId);
            IEnumString OptionIds { get; }
            string Id { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
            string LocalizedName { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
            uint add_SpellCheckerChanged(IntPtr handler);
            void remove_SpellCheckerChanged(uint cookie);
            IntPtr GetOptionDescription([MarshalAs(UnmanagedType.LPWStr)] string optionId);
            IEnumSpellingError ComprehensiveCheck([MarshalAs(UnmanagedType.LPWStr)] string text);
        }

        [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumSpellingError
        {
            [PreserveSig] int Next(out ISpellingError value);
        }

        [ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISpellingError
        {
            uint StartIndex { get; }
            uint Length { get; }
            int CorrectiveAction { get; } // 0 none, 1 get suggestions, 2 replace, 3 delete
            string Replacement { [return: MarshalAs(UnmanagedType.LPWStr)] get; }
        }

        [ComImport, Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC")]
        class SpellCheckerFactory { }
        #endregion

        public sealed class Fix
        {
            public string Original, Fixed;   // whole checked text, before and after
            public List<KeyValuePair<string, string>> Changes = new List<KeyValuePair<string, string>>();
        }

        readonly ISpellEngine checker;
        readonly Dictionary<string, bool> wordCache = new Dictionary<string, bool>();

        /// <summary>Your own vocabulary: words you've typed often enough are never "misspelled".</summary>
        public Func<string, bool> IsKnownWord = delegate { return false; };
        /// <summary>Picks between spelling suggestions (e.g. by how often you use them).</summary>
        public Func<IList<string>, string> Prefer = list => list[0];
        /// <summary>How often two English words (lowercase) follow each other (the built-in word pairs), for grammar.</summary>
        public Func<string, string, int> Pair = (a, b) => 0;

        public bool Available { get { return checker != null; } }
        /// <summary>The English asked for (en-GB British, en-US American) and the one Windows had (another if that one isn't installed).</summary>
        public readonly string Wanted;
        public string Language { get; private set; }

        public Speller(string preferred = "en-US")
        {
            Wanted = preferred;
            foreach (string tag in new[] { preferred, "en-US", "en-GB", "en-AU", "en-CA" })
            {
                try { checker = EngineFactory(tag); } catch { checker = null; }
                if (checker != null) { Language = tag; break; }
            }
        }

        /// <summary>
        /// Each change of <paramref name="f"/> on its own: the original text with just that one fixed, so the bar can show
        /// what it would change and you pick only what you want. A change that only exists after another (a typo fixed,
        /// then capitalized) is left out; it shows once the other is done.
        /// </summary>
        public static List<Fix> Singles(Fix f)
        {
            var list = new List<Fix>();
            foreach (var c in f.Changes)
            {
                bool caps = string.Equals(c.Key, c.Value, StringComparison.OrdinalIgnoreCase);
                int at = Find(f.Original, c.Key, caps);
                if (at < 0) continue;
                string one = f.Original.Substring(0, at) + c.Value + f.Original.Substring(at + c.Key.Length);
                if (one == f.Original || list.Any(x => x.Fixed == one)) continue;
                var single = new Fix { Original = f.Original, Fixed = one };
                single.Changes.Add(c);
                list.Add(single);
            }
            return list;
        }

        /// <summary>Where <paramref name="key"/> is in <paramref name="text"/> as whole words; <paramref name="sentenceStart"/>: only where a sentence starts (a capital letter fix).</summary>
        static int Find(string text, string key, bool sentenceStart)
        {
            if (key.Length == 0) return -1;
            for (int i = text.IndexOf(key, StringComparison.Ordinal); i >= 0; i = i + 1 < text.Length ? text.IndexOf(key, i + 1, StringComparison.Ordinal) : -1)
            {
                int end = i + key.Length;
                if (char.IsLetterOrDigit(key[0]) && i > 0 && (char.IsLetterOrDigit(text[i - 1]) || text[i - 1] == '\'')) continue;
                if (char.IsLetterOrDigit(key[key.Length - 1]) && end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '\'')) continue;
                if (sentenceStart && key != "i")
                {
                    string before = text.Substring(0, i).TrimEnd();
                    if (before.Length > 0 && ".!?".IndexOf(before[before.Length - 1]) < 0) continue;
                }
                return i;
            }
            return -1;
        }

        /// <summary>Is this single English word spelled right? (Cached; anything non-Latin counts as fine.)</summary>
        public bool IsCorrect(string word)
        {
            if (checker == null || word.Length < 2 || Segmenter.IsComplex(word)) return true;
            bool ok;
            if (wordCache.TryGetValue(word, out ok)) return ok;
            try { ok = checker.IsCorrect(word); }
            catch { ok = true; }
            if (wordCache.Count > 20000) wordCache.Clear();
            return wordCache[word] = ok;
        }

        /// <summary>Spelling fixes for one misspelled word (in its case), best first; empty if it's fine or unknown.</summary>
        public List<string> Suggestions(string word, int max)
        {
            var list = new List<string>();
            // Even a word you use a lot: you asked about it.
            if (checker == null || IsCorrect(word)) return list;
            string contraction;
            if (Contractions.TryGetValue(word, out contraction)) list.Add(KeepCase(word, contraction));
            try
            {
                foreach (var x in checker.Suggest(word, max + 1 - list.Count)) list.Add(KeepCase(word, x));
            }
            catch { }
            return list.Where(x => !string.Equals(x, word, StringComparison.OrdinalIgnoreCase)).Distinct().Take(max).ToList();
        }

        static readonly Dictionary<string, string> Contractions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "dont", "don't" }, { "doesnt", "doesn't" }, { "didnt", "didn't" }, { "cant", "can't" }, { "couldnt", "couldn't" },
            { "wouldnt", "wouldn't" }, { "shouldnt", "shouldn't" }, { "isnt", "isn't" }, { "arent", "aren't" }, { "wasnt", "wasn't" },
            { "werent", "weren't" }, { "havent", "haven't" }, { "hasnt", "hasn't" }, { "hadnt", "hadn't" }, { "im", "I'm" },
            { "ive", "I've" }, { "youre", "you're" }, { "theyre", "they're" }, { "thats", "that's" }, { "whats", "what's" },
            { "theres", "there's" }, { "youve", "you've" }, { "weve", "we've" }, { "theyve", "they've" }, { "youll", "you'll" },
            { "itll", "it'll" }, { "wouldve", "would've" }, { "couldve", "could've" }, { "shouldve", "should've" },
        };

        internal static string KeepCase(string original, string replacement)
        {
            if (original.Length > 1 && original.All(c => !char.IsLetter(c) || char.IsUpper(c))) return replacement.ToUpperInvariant();
            if (char.IsUpper(original[0])) return char.ToUpper(replacement[0]) + replacement.Substring(1);
            return replacement;
        }

        /// <summary>
        /// Corrects <paramref name="text"/> (English only). <paramref name="atSentenceStart"/>: the text begins a
        /// sentence, so its first letter may be capitalized. Returns null when there's nothing to fix.
        /// </summary>
        public Fix Correct(string text, bool atSentenceStart)
        {
            // With no spell checker (none installed), the spelling step is skipped but the rules below still run.
            if (text.Trim().Length == 0 || Segmenter.IsComplex(text)) return null;
            var fix = new Fix { Original = text };
            var sb = new StringBuilder(text);

            // 1) Spelling, right to left so indexes stay valid.
            var errors = new List<SpellError>();
            if (checker != null)
                try { errors = checker.Check(text); }
                catch { }
            foreach (var e in errors.OrderByDescending(x => x.Start))
            {
                int start = e.Start, len = e.Length;
                if (start + len > text.Length) continue;
                string word = text.Substring(start, len);
                if (IsKnownWord(word)) continue;
                string rep = null;
                string contraction;
                if (Contractions.TryGetValue(word, out contraction)) rep = KeepCase(word, contraction);
                else if (e.Action == 2) rep = e.Replacement;
                else if (e.Action == 3)
                {
                    // Repeated word ("is is"): drop this copy and the space before it.
                    if (start > 0 && text[start - 1] == ' ') { start--; len++; }
                    sb.Remove(start, len);
                    fix.Changes.Insert(0, new KeyValuePair<string, string>(word + " " + word, word));
                    continue;
                }
                else if (e.Action == 1)
                {
                    var list = new List<string>();
                    try { list = checker.Suggest(word, 6); }
                    catch { }
                    list.RemoveAll(x => string.Equals(x, word, StringComparison.OrdinalIgnoreCase));
                    if (list.Count > 0) rep = KeepCase(word, Prefer(list));
                }
                // Capitals alone are the rules' job (sentence starts, "I"); a spelling fix must change letters.
                if (rep == null || string.Equals(rep, word, StringComparison.OrdinalIgnoreCase)) continue;
                sb.Remove(start, len).Insert(start, rep);
                fix.Changes.Insert(0, new KeyValuePair<string, string>(word, rep));
            }

            string s2 = sb.ToString();
            // 2) Contractions the spell checker accepted as words ("cant" is a word, but rarely meant).
            s2 = Regex.Replace(s2, @"\b(dont|doesnt|didnt|isnt|wasnt|havent|im|ive|youre|theyre|thats|whats)\b", m =>
            {
                string rep = KeepCase(m.Value, Contractions[m.Value]);
                fix.Changes.Add(new KeyValuePair<string, string>(m.Value, rep));
                return rep;
            }, RegexOptions.IgnoreCase);
            // 3) Grammar-ish rules.
            s2 = Rule(fix, s2, @"(?<![\w'])i(?=('m|'ve|'ll|'d)?(?![\w']))", m => "I");
            s2 = Rule(fix, s2, @"\b(\w+) \1\b", m => m.Groups[1].Value, RegexOptions.IgnoreCase);
            s2 = Rule(fix, s2, @" +([,.!?;:])", m => m.Groups[1].Value);
            s2 = Rule(fix, s2, @"(?<=\S)  +(?=\S)", m => " ");
            // 4) Grammar: common mistakes and words that sound alike (EnglishGrammar).
            s2 = EnglishGrammar.Apply(fix, s2, Pair, w => IsCorrect(w) || IsKnownWord(w));
            s2 = Rule(fix, s2, @"(?<=[.!?] +)([a-z][\w']*)", m => char.ToUpper(m.Value[0]) + m.Value.Substring(1));
            if (atSentenceStart) s2 = Rule(fix, s2, @"(?<=^\s*)([a-z][\w']*)", m => char.ToUpper(m.Value[0]) + m.Value.Substring(1));

            if (s2 == text) return null;
            fix.Fixed = s2;
            return fix;
        }

        internal static string Rule(Fix fix, string s, string pattern, MatchEvaluator eval, RegexOptions opt = RegexOptions.None)
        {
            return Regex.Replace(s, pattern, m =>
            {
                string r = eval(m);
                if (r == m.Value) return r;
                // A word that was already corrected ("teh" → "the") and is now capitalized is still one fix.
                int prev = fix.Changes.FindIndex(c => c.Value == m.Value);
                if (prev >= 0) fix.Changes[prev] = new KeyValuePair<string, string>(fix.Changes[prev].Key, r);
                else fix.Changes.Add(new KeyValuePair<string, string>(m.Value, r));
                return r;
            }, opt);
        }

        /// <summary>Short text for the bar: "teh → the", "Fix spacing", or "Fix 3 mistakes".</summary>
        public static string Label(Fix f)
        {
            if (f.Changes.Count != 1) return "Fix all (" + f.Changes.Count + ")";
            string a = f.Changes[0].Key.Trim(), b = f.Changes[0].Value.Trim();
            return a == b || a.Length == 0 ? "Fix spacing" : a + " → " + b;
        }
    }
}
