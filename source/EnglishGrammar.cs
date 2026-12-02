using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>
    /// English grammar beyond spelling, the way checkers worked before AI: rules for common mistakes ("could of",
    /// "a hour", "she go", "they was") and, for words that sound alike (their / there, then / than), the one the words
    /// around it go with in real English text (the built-in word pairs). It only changes what it's sure of, and only in
    /// English sentences (never karaoke Lao).
    /// </summary>
    internal static class EnglishGrammar
    {
        // Words that sound alike: the one the neighbouring words go with wins, when it's far more likely.
        static readonly string[][] SoundAlike =
        {
            new[] { "their", "there", "they're" }, new[] { "your", "you're" }, new[] { "its", "it's" }, new[] { "then", "than" },
            new[] { "to", "too" }, new[] { "lose", "loose" }, new[] { "whose", "who's" }, new[] { "affect", "effect" },
            new[] { "quiet", "quite" }, new[] { "weather", "whether" }, new[] { "piece", "peace" }, new[] { "accept", "except" },
            new[] { "advice", "advise" }, new[] { "breath", "breathe" }, new[] { "passed", "past" }, new[] { "hear", "here" },
            new[] { "were", "we're" }, new[] { "lets", "let's" }, new[] { "wont", "won't" }, new[] { "cloths", "clothes" },
        };
        static readonly Dictionary<string, string[]> AlikeOf = SoundAlike.SelectMany(g => g.Select(w => new { w, g }))
                                                                         .ToDictionary(x => x.w, x => x.g);

        // After these, "he / she / it" is followed by the plain verb ("does she go", "let it go", "make it work").
        static readonly HashSet<string> PlainVerbAfter = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "does", "did", "do", "will", "would", "can", "could", "should", "may", "might", "must", "shall", "to", "let", "lets",
            "make", "makes", "made", "help", "helps", "helped", "see", "saw", "watch", "watched", "hear", "heard", "and", "or",
            "doesn't", "didn't", "don't", "won't", "can't", "couldn't", "shouldn't", "wouldn't", "mustn't", "that", "if", "have",
        };

        static readonly string[] PlainVerbs =
        {
            "go", "do", "have", "want", "like", "need", "know", "think", "say", "make", "take", "come", "get", "work", "live",
            "love", "look", "play", "eat", "feel", "seem", "mean", "try", "cry", "study", "wish", "miss", "use", "call", "tell",
            "give", "find", "become", "leave", "start", "run", "keep", "sleep", "talk", "speak", "read", "write", "drink", "buy",
            "pay", "teach", "learn", "understand", "remember", "forget", "hope", "believe", "ask", "sound", "happen", "smell",
            "taste", "cost", "watch", "fix", "wash", "finish", "teach", "push", "hurt", "belong", "depend", "matter", "stay", "wait", "send", "bring", "sing", "dance", "cook",
        };

        static readonly Dictionary<string, string> IrregularPast = new Dictionary<string, string>
        {
            { "go", "went" }, { "eat", "ate" }, { "see", "saw" }, { "come", "came" }, { "buy", "bought" }, { "have", "had" },
            { "do", "did" }, { "make", "made" }, { "take", "took" }, { "get", "got" }, { "say", "said" }, { "tell", "told" },
            { "give", "gave" }, { "find", "found" }, { "leave", "left" }, { "run", "ran" }, { "sleep", "slept" }, { "read", "read" },
            { "write", "wrote" }, { "drink", "drank" }, { "pay", "paid" }, { "teach", "taught" }, { "think", "thought" },
            { "know", "knew" }, { "meet", "met" }, { "feel", "felt" }, { "speak", "spoke" }, { "sing", "sang" }, { "bring", "brought" },
            { "send", "sent" }, { "forget", "forgot" }, { "lose", "lost" }, { "win", "won" }, { "begin", "began" }, { "swim", "swam" },
            { "become", "became" }, { "sit", "sat" }, { "stand", "stood" }, { "understand", "understood" }, { "catch", "caught" },
            { "fly", "flew" }, { "drive", "drove" }, { "ride", "rode" }, { "wake", "woke" }, { "break", "broke" }, { "choose", "chose" },
            { "hear", "heard" }, { "keep", "kept" }, { "put", "put" }, { "cut", "cut" }, { "hit", "hit" }, { "cost", "cost" },
            { "hurt", "hurt" }, { "spend", "spent" }, { "build", "built" }, { "fall", "fell" }, { "grow", "grew" }, { "throw", "threw" },
            { "wear", "wore" }, { "sell", "sold" }, { "is", "was" }, { "am", "was" }, { "are", "were" }, { "can", "could" },
        };
        static readonly HashSet<string> DoubleLast = new HashSet<string> { "stop", "plan", "shop", "chat", "drop", "hug", "jog", "beg", "skip", "step", "plug", "grab", "rob", "travel" };

        static string PastOf(string v)
        {
            string past;
            if (IrregularPast.TryGetValue(v, out past)) return past;
            if (DoubleLast.Contains(v)) return v + v[v.Length - 1] + "ed";
            if (v.EndsWith("e")) return v + "d";
            if (Regex.IsMatch(v, "[^aeiou]y$")) return v.Substring(0, v.Length - 1) + "ied";
            return v + "ed";
        }

        /// <summary>Present verb forms ("go", "goes", "is") → the plain verb, for the past-tense rule.</summary>
        static readonly Dictionary<string, string> PresentForms = BuildPresentForms();
        static Dictionary<string, string> BuildPresentForms()
        {
            var d = new Dictionary<string, string>();
            foreach (string v in PlainVerbs.Concat(IrregularPast.Keys).Concat(DoubleLast).Concat(new[] { "visit", "watch", "walk", "cook", "clean", "open", "close", "arrive", "move", "finish", "help", "listen" }))
            {
                d[v] = v;
                if (v != "is" && v != "am" && v != "are" && v != "can") d[ThirdPerson(v)] = v;
            }
            return d;
        }

        // A time in the past in the sentence ("yesterday", "last week", "3 days ago") and nothing about now or later.
        static readonly Regex PastTime = new Regex(@"\b(yesterday|last (night|week|month|year|weekend|time|summer|winter|monday|tuesday|wednesday|thursday|friday|saturday|sunday)|ago)\b", RegexOptions.IgnoreCase);
        static readonly Regex NowOrLater = new Regex(@"\b(tomorrow|next|every|now|usually|always|often|will|going to|today)\b", RegexOptions.IgnoreCase);

        static string ThirdPerson(string v)
        {
            if (v == "go") return "goes";
            if (v == "do") return "does";
            if (v == "have") return "has";
            if (Regex.IsMatch(v, "[^aeiou]y$")) return v.Substring(0, v.Length - 1) + "ies";
            if (Regex.IsMatch(v, "(s|sh|ch|x|z)$")) return v + "es";
            return v + "s";
        }

        /// <summary>Does <paramref name="w"/> start with a vowel sound ("an hour", "an apple"; "a user", "a one", "a car")?</summary>
        internal static bool WantsAn(string w)
        {
            w = w.ToLowerInvariant();
            if (Regex.IsMatch(w, "^(hour|honest|honou?r|heir)")) return true;
            if (Regex.IsMatch(w, "^(eu|ewe|one$|ones$|once|uni(?![mnd])|use|usu|uti|ura|uro|ure|ubiq|ufo|uk$|unanim)")) return false;
            return "aeiou".IndexOf(w[0]) >= 0;
        }

        /// <summary>
        /// Fixes <paramref name="s"/> and records each change in <paramref name="fix"/>. <paramref name="pair"/>: how often
        /// two words (lowercase) follow each other in English text; <paramref name="isWord"/>: a real English word.
        /// </summary>
        public static string Apply(Speller.Fix fix, string s, Func<string, string, int> pair, Func<string, bool> isWord)
        {
            var words = Regex.Matches(s, "[A-Za-z']+").Cast<Match>().Select(m => m.Value).ToList();
            if (words.Count < 2 || words.Count(isWord) < 0.8 * words.Count) return s; // not an English sentence
            const RegexOptions I = RegexOptions.IgnoreCase;

            // Fixed mistakes.
            s = Speller.Rule(fix, s, @"\b(could|should|would|must|might|may)(n't| not)? of\b(?! course)", m => m.Groups[1].Value + m.Groups[2].Value + " have", I);
            s = Speller.Rule(fix, s, @"\b(i)n the other hand\b", m => (m.Value[0] == 'I' ? "O" : "o") + "n the other hand", I);
            s = Speller.Rule(fix, s, @"\b(?:more|most) (better|worse|best|worst)\b", m => m.Groups[1].Value, I);
            s = Speller.Rule(fix, s, @"\beach others\b(?!')", m => m.Value.Substring(0, 10), I);
            s = Speller.Rule(fix, s, @"\b(he|she|it) don't\b", m => m.Groups[1].Value + " doesn't", I);
            s = Speller.Rule(fix, s, @"\b(I|you|we|they) doesn't\b", m => m.Groups[1].Value + " don't", I);
            s = Speller.Rule(fix, s, @"\b(he|she|it) are\b", m => m.Groups[1].Value + " is", I);
            s = Speller.Rule(fix, s, @"\b(you|we|they) is\b", m => m.Groups[1].Value + " are", I);
            s = Speller.Rule(fix, s, @"\b(you|we|they) was\b", m => m.Groups[1].Value + " were", I);
            s = Speller.Rule(fix, s, @"\bI (is|are)\b", m => "I am");

            // A time in the past: "I go there yesterday" → "I went there yesterday" (a suggestion like the others).
            if (PastTime.IsMatch(s) && !NowOrLater.IsMatch(s))
            {
                string forms = string.Join("|", PresentForms.Keys.OrderByDescending(k => k.Length));
                s = Speller.Rule(fix, s, @"\b(I|you|he|she|it|we|they) (" + forms + @")\b(?!')", m =>
                {
                    var before = Regex.Match(s.Substring(0, m.Index), @"([A-Za-z']+)[^A-Za-z']*$");
                    if (before.Success && PlainVerbAfter.Contains(before.Groups[1].Value) && !before.Groups[1].Value.Equals("and", StringComparison.OrdinalIgnoreCase)) return m.Value;
                    return m.Groups[1].Value + " " + PastOf(PresentForms[m.Groups[2].Value.ToLowerInvariant()]);
                }, I);
            }

            // "she go" → "she goes" (not after does / can / let / make ... : "does she go", "let it go").
            string verbs = string.Join("|", PlainVerbs);
            s = Speller.Rule(fix, s, @"\b(he|she|it) (" + verbs + @")\b(?!')", m =>
            {
                var before = Regex.Match(s.Substring(0, m.Index), @"([A-Za-z']+)[^A-Za-z']*$");
                if (before.Success && PlainVerbAfter.Contains(before.Groups[1].Value)) return m.Value;
                return m.Groups[1].Value + " " + ThirdPerson(m.Groups[2].Value.ToLowerInvariant());
            }, I);

            // a / an by the sound of the next word (acronyms and non-words left alone: "a UFO", "an FBI").
            s = Speller.Rule(fix, s, @"\b(an?) ([A-Za-z][A-Za-z'-]*)", m =>
            {
                string art = m.Groups[1].Value, w = m.Groups[2].Value;
                if (w.Length < 2 || w.All(char.IsUpper) || !isWord(w)) return m.Value;
                bool an = WantsAn(w), isAn = art.Length == 2;
                if (an == isAn) return m.Value;
                string fixedArt = an ? (art[0] == 'A' ? "An" : "an") : (art[0] == 'A' ? "A" : "a");
                return fixedArt + " " + w;
            }, I);

            return SoundAlikeFix(fix, s, pair);
        }

        /// <summary>
        /// their / there, then / than ...: the one the words before and after go with. The word before can be the start
        /// of the sentence, but there must be a word after ("I want to go too." stays: nothing after "too" to judge by).
        /// </summary>
        static string SoundAlikeFix(Speller.Fix fix, string s, Func<string, string, int> pair)
        {
            var tokens = Regex.Matches(s, @"[A-Za-z']+|[^\sA-Za-z']").Cast<Match>().ToList();
            var edits = new List<KeyValuePair<Match, string>>();
            for (int i = 0; i < tokens.Count; i++)
            {
                string w = tokens[i].Value.ToLowerInvariant();
                string[] group;
                if (!AlikeOf.TryGetValue(w, out group)) continue;
                bool wordBefore = i > 0 && char.IsLetter(tokens[i - 1].Value[0]);
                bool wordAfter = i + 1 < tokens.Count && char.IsLetter(tokens[i + 1].Value[0]);
                if (!wordAfter) continue;
                string p = wordBefore ? tokens[i - 1].Value.ToLowerInvariant() : null, n = tokens[i + 1].Value.ToLowerInvariant();
                Func<string, int> seen = c => (p != null ? pair(p, c) : 0) + pair(c, n);
                Func<string, double> score = c => (p != null ? Math.Log(1 + pair(p, c)) : 0) + Math.Log(1 + pair(c, n));
                string best = group.Where(c => c != w).OrderByDescending(score).First();
                int have = seen(w), alt = seen(best);
                bool sure = have == 0 ? alt >= 5 && pair(best, n) > 0 : alt >= 20 && alt >= 10 * have && score(best) - score(w) >= 2.3;
                // The word after decides on its own when it never follows this one but often follows the other, and the
                // word before goes with the other too ("like there house": "there house" never, "their house" often).
                // At the start there's only the word after to go by; English text has these mistakes too ("its time" is
                // 18 against 83 for "it's time"), so a clear lead is enough ("its own" 390 against 11 stays).
                if (!sure && p == null && alt >= 20 && alt >= 4 * have) sure = true;
                if (!sure && pair(w, n) == 0 && pair(best, n) >= 10 && (p == null || pair(p, best) > 0)) sure = true;
                if (sure) edits.Add(new KeyValuePair<Match, string>(tokens[i], Speller.KeepCase(tokens[i].Value, best)));
            }
            for (int k = edits.Count - 1; k >= 0; k--)
            {
                var m = edits[k].Key;
                s = s.Substring(0, m.Index) + edits[k].Value + s.Substring(m.Index + m.Length);
                fix.Changes.Add(new KeyValuePair<string, string>(m.Value, edits[k].Value));
            }
            return s;
        }
    }
}
