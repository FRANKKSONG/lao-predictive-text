using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>
    /// Lao spelling checker, version 1: the mistakes that are certain, from the rules in the official textbook
    /// ໄວຍາກອນລາວປັດຈຸບັນ ພາກອັກຂະຫຼະວິທີ (Ministry of Education and Sports, 2022; notes in handoff\lao-grammar-notes.md),
    /// plus a few the converter's word knowledge can tell (a word that doesn't fit next to its neighbour).
    /// Each issue says what to replace with what; nothing is changed unless you pick the fix.
    /// </summary>
    internal sealed class LaoChecker
    {
        internal sealed class Issue
        {
            public int Start, Length;   // in the checked text
            public string Fix;          // replacement for that span
            public string Why;          // short reason (English)
            public bool Style;          // a suggestion (formal Lao) rather than a sure mistake
            public string Original;     // the span as written
        }

        readonly Karaoke karaoke; // optional: word pairs and tone variants for the "doesn't fit here" check

        public LaoChecker(Karaoke karaoke) { this.karaoke = karaoke; }

        const string Tones = "່້໊໋";        // ່ ້ ໊ ໋
        const string Above = "ິີຶືຸູັົໍ";                           // vowel signs written above/below the consonant
        const string MidClass = "ກຈດຕບປຢອ";

        // The 30 syllables written with ໃ; every other /aj/ uses ໄ (textbook ch. 13).
        static readonly HashSet<string> MaiMuan = new HashSet<string>
        {
            "ໃກ້", "ໃຂ່", "ໃຂ້", "ໃຄ", "ໃຄ່", "ໃຄ້", "ໃຈ", "ໃຈ້", "ໃສ", "ໃສ່", "ໃສ້", "ໃຊ່", "ໃຊ້", "ໃຍ", "ໃດ",
            "ໃຕ", "ໃຕ້", "ໃນ", "ໃບ", "ໃບ້", "ໃຜ", "ໃຝ່", "ໃພ້", "ໃຫ້", "ໃຮ່", "ໃຫງ່", "ໃຫຍ່", "ໃໝ", "ໃໝ່", "ໃຫຼ",
        };

        /// <summary>One of the 30 syllables written with ໃ (ໃຈ, ໃຫ້, ໃຫຍ່ …).</summary>
        public static bool IsMaiMuanSyllable(string s) { return MaiMuan.Contains(s); }

        // Common misspellings, wrong → right (textbook ch. 12), and Thai spellings in Lao.
        static readonly Dictionary<string, string> Misspelled = new Dictionary<string, string>
        {
            {"ກາທິ", "ກະທິ"}, {"ກາຖິນ", "ກະຖິນ"}, {"ຂື້ນ", "ຂຶ້ນ"}, {"ຈາລະຈອນ", "ຈະລາຈອນ"}, {"ເງີນ", "ເງິນ"}, {"ສີລະປະ", "ສິລະປະ"},
            {"ສິນລະປະ", "ສິລະປະ"}, {"ສີນທຳ", "ສິນທຳ"}, {"ຊາລາ", "ຊະລາ"}, {"ເຊ່ນ", "ເຊັ່ນ"}, {"ເຊີ່ງ", "ເຊິ່ງ"}, {"ຊື່ງ", "ຊຶ່ງ"},
            {"ທະນາບັດ", "ທະນະບັດ"}, {"ທະນະຄານ", "ທະນາຄານ"}, {"ນາວະນິຍາຍ", "ນະວະນິຍາຍ"}, {"ປາລະໄນ", "ປະລະໄນ"}, {"ປື້ມ", "ປຶ້ມ"},
            {"ພາລະສຶກສາ", "ພະລະສຶກສາ"}, {"ພາລະກອນ", "ພະລາກອນ"}, {"ພັດຕະຄານ", "ພັດຕາຄານ"}, {"ພຶ້ນຖານ", "ພື້ນຖານ"}, {"ມະຫາກຳ", "ມະຫະກຳ"},
            {"ວັດທະນາທຳ", "ວັດທະນະທຳ"}, {"ໄວຍະກອນ", "ໄວຍາກອນ"}, {"ອານາໄມ", "ອະນາໄມ"}, {"ອານຸລັກ", "ອະນຸລັກ"}, {"ອາດີດ", "ອະດີດ"},
            {"ອານາຄົດ", "ອະນາຄົດ"}, {"ອາວະສານ", "ອະວະສານ"}, {"ອານຸສາວະລີ", "ອະນຸສາວະລີ"}, {"ອານຸວົງ", "ອະນຸວົງ"}, {"ອະວຸໂສ", "ອາວຸໂສ"},
            {"ອິງຕາມ", "ອີງຕາມ"}, {"ອຸດສະຫະກຳ", "ອຸດສາຫະກຳ"}, {"ຫຼີ້ນ", "ຫຼິ້ນ"},
            // Thai spellings (Frank: ໜ້າ is Lao, ນ່າ isn't; ເກ່ງ is Thai orthography)
            {"ນ່າຮັກ", "ໜ້າຮັກ"}, {"ນ່າຈະ", "ໜ້າຈະ"}, {"ເກ່ງ", "ເກັ່ງ"},
            // Frank's answers to the Lao rules check (2026-11-26; Vte9 Life ເວົ້າລາວ-ຮູ້ລາວ reels)
            {"ໃຊ້ໜີ້", "ໄຊ້ໜີ້"}, {"ຊົດໃຊ້", "ຊົດໄຊ້"}, {"ລ່າສຸດ", "ຫຼ້າສຸດ"}, {"ລ່ຳລວຍ", "ລ້ຳລວຍ"}, {"ເລກທີ່", "ເລກທີ"},
            {"ຜ້າຮົ່ມ", "ຜ້າຫົ່ມ"}, {"ຄັນຫົ່ມ", "ຄັນຮົ່ມ"}, {"ຊົ້ນຫົ່ມ", "ຊົ້ນຮົ່ມ"}, {"ເຄື່ອນໄຟຟ້າ", "ເຂື່ອນໄຟຟ້າ"}, {"ເຂື່ອນໄຫວ", "ເຄື່ອນໄຫວ"},
            {"ຂີ້ເຫຍື່ອ", "ຂີ້ເຫຍື້ອ"}, {"ສວດມົນ", "ສູດມົນ"}, {"ຜັກດັນ", "ຊຸກຍູ້"}, {"ພັກດັນ", "ຊຸກຍູ້"}, {"ໃຕ້ໄຟ", "ໄຕ້ໄຟ"},
            {"ໃຕ້ທຽນ", "ໄຕ້ທຽນ"}, {"ຮ້ອງໃຫ້", "ຮ້ອງໄຫ້"}, {"ກໍ່ໄດ້", "ກໍໄດ້"}, {"ກໍ່ຄື", "ກໍຄື"}, {"ກໍ່ຕາມ", "ກໍຕາມ"},
            {"ສະໄພ້", "ສະໃພ້"}, {"ລູກໄພ້", "ລູກໃພ້"}, {"ພຸດທະສີມາ", "ພັດທະສີມາ"}, {"ຂີ້ຕົ້ວ", "ຂີ້ຕົວະ"}, {"ເຈິະ", "ເຈິ"},
            {"ກາລຸນາ", "ກະລຸນາ"}, {"ຕາຫຼາດ", "ຕະຫຼາດ"}, {"ປາເທດ", "ປະເທດ"}, {"ສາບາຍ", "ສະບາຍ"}, {"ທານາຄານ", "ທະນາຄານ"},
            {"ສາຖານທີ່", "ສະຖານທີ່"}, {"ມຶ້", "ມື້"}, {"ຊຶ້", "ຊື້"}, {"ລຶມ", "ລືມ"}, {"ໜື່ງ", "ໜຶ່ງ"},
            {"ຈໍລະຈອນ", "ຈະລາຈອນ"}, {"ເຄືອຄ່າຍ", "ເຄືອຂ່າຍ"}, {"ວິໃຈ", "ວິໄຈ"}, {"ເທດສະບານ", "ເທສະບານ"}, {"ເທດສະການ", "ເທສະການ"},
            {"ສຳຫຼັບ", "ສຳລັບ"}, {"ໄຝ່ຝັນ", "ໃຝ່ຝັນ"}, {"ປັດໃຈ", "ປັດໄຈ"}, {"ປັບໄໝ", "ປັບໃໝ"}, {"ໄຮ່ນາ", "ໃຮ່ນາ"},
            {"ມົງກຸດ", "ມຸງກຸດ"}, {"ໄຫວ້ອາໄລ", "ໄວ້ອາໄລ"}, {"ເພັງ", "ເພງ"},
            // the grammar book (Frank: when unsure, follow the book): ຜູ້ໃຫຍ່, ຜູ້ໃດ
            {"ຜູ່", "ຜູ້"},
        };

        public List<Issue> Check(string text)
        {
            var found = new List<Issue>();
            if (string.IsNullOrEmpty(text) || !text.Any(TextBuffer.IsThaiLao)) return found;
            Action<int, int, string, string, bool> add = (start, length, fix, why, style) =>
                found.Add(new Issue { Start = start, Length = length, Fix = fix, Why = why, Style = style, Original = text.Substring(start, length) });

            // 1) Letters typed in pieces or in the wrong order (the Unicode the app shows the same but searches can't find).
            foreach (Match m in Regex.Matches(text, "ເເ")) add(m.Index, 2, "ແ", "ແ is one letter (not two ເ)", false);
            foreach (Match m in Regex.Matches(text, "ໍ([່້]?)າ")) add(m.Index, m.Length, m.Groups[1].Value + "ຳ", "ຳ is one letter (not ໍ + າ)", false);
            foreach (Match m in Regex.Matches(text, "ຫ([ນມ])")) add(m.Index, 2, m.Groups[1].Value == "ນ" ? "ໜ" : "ໝ", "old spelling: one letter today", false);
            foreach (Match m in Regex.Matches(text, "ຫລ")) add(m.Index, 2, "ຫຼ", "old spelling: ຫຼ today", false);
            foreach (Match m in Regex.Matches(text, "([່້໊໋])([ິີຶືຸູັົ])")) add(m.Index, 2, m.Groups[2].Value + m.Groups[1].Value, "the tone mark goes after the vowel sign", false);
            foreach (Match m in Regex.Matches(text, "ຳ([່້໊໋])")) add(m.Index, 2, m.Groups[1].Value + "ຳ", "the tone mark goes before ຳ", false);
            // ມວ່ນ → ມ່ວນ, ກອ່ນ → ກ່ອນ: the mark goes on the consonant, not on the vowel letter ວ / ອ
            foreach (Match m in Regex.Matches(text, "(?<![ເແໂ])([ກ-ຮໜໝ])([ວອ])([່້])([ກ-ຮ])"))
            {
                string swapped = m.Groups[1].Value + m.Groups[3].Value + m.Groups[2].Value;
                bool wordStart = m.Index == 0 || !TextBuffer.IsThaiLao(text[m.Index - 1]);
                if (karaoke != null ? karaoke.IsRealWord(swapped + m.Groups[4].Value) : wordStart)
                    add(m.Index, 3, swapped, "the tone mark goes on the consonant", false);
            }
            foreach (Match m in Regex.Matches(text, "([່້໊໋])\\1+")) add(m.Index, m.Length, m.Groups[1].Value, "the tone mark is doubled", false);
            foreach (Match m in Regex.Matches(text, "([ະາິີຶືຸູັົໍ])\\1+")) add(m.Index, m.Length, m.Groups[1].Value, "the vowel sign is doubled", false);
            // (still common in loanwords on the web, so only a suggestion)
            foreach (Match m in Regex.Matches(text, "໌")) add(m.Index, 1, "", "ການັນ (໌) isn't used in today's spelling", true);
            foreach (Match m in Regex.Matches(text, "ໆ(\\s*ໆ)+")) add(m.Index, m.Length, "ໆ", "one ໆ is enough", true);

            // 2) ໃ only in its 30 words; everything else is ໄ.
            foreach (Match m in Regex.Matches(text, "ໃ"))
                if (!IsMaiMuan(text.Substring(m.Index, Math.Min(6, text.Length - m.Index)))) add(m.Index, 1, "ໄ", "ໃ is only used in its 30 words", false);

            // 3) Tone marks a syllable can't take (textbook ch. 4): on a syllable ending in ກ ດ ບ only ້ / ໊ after a
            //    mid-class consonant (ຈ້າກ, ກັ໊ກ); ໊ ໋ only with mid-class consonants.
            // Only when ກ ດ ບ surely ends the syllable: what follows can't make it the start of the next one (a vowel
            // sign or mark, or ອ ວ ຍ ລ ຣ ຼ ຽ: in ໃຫ້ດອກ the ດ starts ດອກ); never after ໃ ໄ or in ເ-ົາ, which take no final.
            foreach (Match m in Regex.Matches(text, "(?<![ໃໄ])([ເແໂ]?)(ຫ[ງຍນມລວ]|[ກ-ຮໜໝ]ຼ?)([ິີຶືຸູັົ]*)([່້໊໋])([າອວຽ]?)([ກດບ])(?![ອວຍລຣ\u0EB0-\u0EBD\u0EC8-\u0ECD])"))
            {
                string lead = m.Groups[1].Value, above = m.Groups[3].Value, vowel = m.Groups[5].Value;
                if (lead.Length == 0 && above.Length == 0 && vowel.Length == 0) continue; // no vowel: not a syllable we can read
                if (lead == "ເ" && above.Contains("ົ") && vowel == "າ") continue;           // ເ-ົາ takes no final
                string init = m.Groups[2].Value, tone = m.Groups[4].Value;
                bool mid = init.Length == 1 && MidClass.IndexOf(init[0]) >= 0;
                if (mid && (tone == "້" || tone == "໊")) continue;
                int at = m.Groups[4].Index;
                if (tone != "່") continue; // ້ ໊ ໋ here are loanwords (ເຄ້ກ, ຊ໊ອກ, ກ໋ອດ): "fixing" them makes other words
                add(at, 1, "", "a syllable ending in ກ ດ ບ takes no tone mark", false);
            }
            foreach (Match m in Regex.Matches(text, "(?<=ວັນທີ)່(?=\\s*[0-9໐-໙])")) add(m.Index, 1, "", "a date is ວັນທີ (no tone mark)", false);
            // 4) Known misspellings and Thai spellings (longest first, whole word pieces only).
            foreach (var kv in Misspelled.OrderByDescending(kv => kv.Key.Length))
            {
                int i = 0;
                while ((i = text.IndexOf(kv.Key, i, StringComparison.Ordinal)) >= 0)
                {
                    bool partOfLonger = found.Any(f => i < f.Start + f.Length && f.Start < i + kv.Key.Length);
                    // not in the middle of a syllable (the next letter isn't a mark that belongs to it)
                    bool cut = i + kv.Key.Length < text.Length && (Above.IndexOf(text[i + kv.Key.Length]) >= 0 || Tones.IndexOf(text[i + kv.Key.Length]) >= 0);
                    if (!partOfLonger && !cut) add(i, kv.Key.Length, kv.Value, "common misspelling", false);
                    i += kv.Key.Length;
                }
            }

            // 5) Spacing (textbook ch. 15): a space between Lao and numbers / other scripts; none before punctuation.
            foreach (Match m in Regex.Matches(text, "(?<=[຀-໿])(?=[0-9A-Za-z])|(?<=[0-9A-Za-z])(?=[ກ-ຮເ-ໄໜໝ])"))
                if (!(m.Index > 0 && text[m.Index - 1] == 'ໆ')) add(m.Index, 0, " ", "a space between Lao and numbers or other scripts", true);
            foreach (Match m in Regex.Matches(text, "(?<=[຀-໿]) +(?=[.,!?;:])")) add(m.Index, m.Length, "", "no space before punctuation", true);

            // 6) A question ending in ບໍ / ບໍ່ (textbook ch. 5): ບໍ່ when there's no other negative, ບໍ when there is.
            foreach (Match m in Regex.Matches(text, "(?<=^|[.!?\\n]\\s*)([^.!?\\n]*?)(ບໍ່|ບໍ)(?=\\s*\\?)"))
            {
                string before = m.Groups[1].Value, end = m.Groups[2].Value;
                bool negative = before.Contains("ບໍ່");
                if (end == "ບໍ" && !negative) add(m.Groups[2].Index, end.Length, "ບໍ່", "a question with no other ບໍ່ ends in ບໍ່", true);
                if (end == "ບໍ່" && negative) add(m.Groups[2].Index, end.Length, "ບໍ", "a question that already has ບໍ່ ends in ບໍ", true);
            }

            // 7) A word that doesn't fit next to the one before, when the same sound with another tone/letter does
            //    (ກິນຂ່າວ → ກິນເຂົ້າ, ໄປນຳພໍແມ່ → ໄປນຳພໍ່ແມ່).
            if (karaoke != null) ContextCheck(text, found, add);

            // One fix per place: keep the first issue at each spot, drop overlaps.
            var result = new List<Issue>();
            foreach (var f in found.OrderBy(f => f.Start).ThenByDescending(f => f.Length))
                if (!result.Any(r => f.Start < r.Start + Math.Max(r.Length, 1) && r.Start < f.Start + Math.Max(f.Length, 1))) result.Add(f);
            return result;
        }

        void ContextCheck(string text, List<Issue> found, Action<int, int, string, string, bool> add)
        {
            foreach (Match run in Regex.Matches(text, "[຀-໿]+"))
            {
                var bounds = Segmenter.Boundaries(run.Value);
                var words = new List<KeyValuePair<int, string>>();
                for (int b = 0; b < bounds.Count; b++)
                {
                    int s = bounds[b], e = b + 1 < bounds.Count ? bounds[b + 1] : run.Value.Length;
                    words.Add(new KeyValuePair<int, string>(run.Index + s, run.Value.Substring(s, e - s)));
                }
                for (int w = 1; w < words.Count; w++)
                {
                    string prev = words[w - 1].Value, word = words[w].Value;
                    if (karaoke.IsPair(prev, word) || karaoke.Follows(prev, word) > 0) continue;
                    // Only the same word with another tone mark (ພໍ / ພໍ່, ຊື່ / ຊື້): other look-alikes are too often fine.
                    var better = karaoke.ToneVariants(word).Where(v => SameButTone(v, word) && karaoke.IsRealWord(v) && karaoke.IsPair(prev, v)).FirstOrDefault();
                    // also the word before, read against this one (ພໍ ແມ່ → ພໍ່ ແມ່)
                    if (better != null) { add(words[w].Key, word.Length, better, "doesn't fit after " + prev + ": " + prev + better + "?", true); continue; }
                    var betterPrev = karaoke.ToneVariants(prev).Where(v => SameButTone(v, prev) && karaoke.IsRealWord(v) && karaoke.IsPair(v, word)).FirstOrDefault();
                    if (betterPrev != null && !found.Any(f => f.Start == words[w - 1].Key))
                        add(words[w - 1].Key, prev.Length, betterPrev, "doesn't fit before " + word + ": " + betterPrev + word + "?", true);
                }
            }
        }

        static bool IsMaiMuan(string at)
        {
            string w = Regex.Replace(at, "^ໃຫ([່້])([ງຍມນລ])", "ໃຫ$2$1");
            w = w.Replace("ຫມ", "ໝ").Replace("ຫນ", "ໜ").Replace("ຫລ", "ຫຼ");
            foreach (string m in MaiMuan)
                if (w.StartsWith(m, StringComparison.Ordinal) && (w.Length == m.Length || (Tones + "ຼ").IndexOf(w[m.Length]) < 0
                    && !(m.Length == 2 && m[1] == 'ຫ'))) return true;
            return false;
        }

        static bool SameButTone(string a, string b)
        {
            Func<string, string> bare = w => new string(w.Where(ch => Tones.IndexOf(ch) < 0).ToArray());
            return a != b && bare(a) == bare(b);
        }

        /// <summary>The text with the given fixes applied.</summary>
        public static string Apply(string text, IEnumerable<Issue> issues)
        {
            var s = new System.Text.StringBuilder(text);
            foreach (var f in issues.OrderByDescending(f => f.Start))
            {
                s.Remove(f.Start, f.Length);
                s.Insert(f.Start, f.Fix);
            }
            return s.ToString();
        }

        /// <summary>A short label for the bar: the one change, or how many.</summary>
        public static string Label(List<Issue> issues, string text)
        {
            if (issues.Count == 1)
            {
                var f = issues[0];
                if (f.Original.Trim().Length == 0 || f.Fix.Trim().Length == 0 && f.Original.Trim().Length == 0) return "ແກ້ໄລຍະຫ່າງ";
                // show the whole word around it, before and after
                int s = f.Start, e = f.Start + f.Length;
                while (s > 0 && TextBuffer.IsThaiLao(text[s - 1]) && f.Start - s < 4) s--;
                while (e < text.Length && TextBuffer.IsThaiLao(text[e]) && e - (f.Start + f.Length) < 4) e++;
                string before = text.Substring(s, e - s);
                string after = text.Substring(s, f.Start - s) + f.Fix + text.Substring(f.Start + f.Length, e - f.Start - f.Length);
                return before + " → " + after;
            }
            return "ແກ້ " + issues.Count + " ບ່ອນ";
        }
    }
}
