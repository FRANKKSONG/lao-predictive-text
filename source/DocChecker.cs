using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>
    /// Checks a document's text for the Office add-in (Word, Excel, PowerPoint): the spelling checker's rules
    /// (LaoChecker) plus the book's punctuation and spacing rules that only make sense in finished text, each with a
    /// message in Lao and English and the page of ໄວຍາກອນລາວປັດຈຸບັນ (2022) it comes from.
    /// Mode "word": the book strictly (Frank, 2026-12-02). "excel" / "powerpoint": Frank's own rule for questions
    /// (ກິນເຂົ້າແລ້ວບໍ? is fine).
    /// </summary>
    internal static class DocChecker
    {
        internal sealed class DocIssue
        {
            public int Start, Length;
            public string Fix, Original, Lao, English, Page;
            public bool Style; // a suggestion rather than a sure mistake
        }

        // LaoChecker's reasons (English) → Lao message and book page.
        static readonly Dictionary<string, string[]> Messages = new Dictionary<string, string[]>
        {
            { "ແ is one letter (not two ເ)", new[] { "ແ ແມ່ນຕົວດຽວ, ບໍ່ແມ່ນ ເ ສອງຕົວ", "" } },
            { "ຳ is one letter (not ໍ + າ)", new[] { "ຳ ແມ່ນຕົວດຽວ, ບໍ່ແມ່ນ ໍ + າ", "" } },
            { "old spelling: one letter today", new[] { "ການຂຽນແບບເກົ່າ: ປັດຈຸບັນໃຊ້ ໜ / ໝ", "10" } },
            { "old spelling: ຫຼ today", new[] { "ການຂຽນແບບເກົ່າ: ປັດຈຸບັນໃຊ້ ຫຼ", "10" } },
            { "the tone mark goes after the vowel sign", new[] { "ວັນນະຍຸດຂຽນໄວ້ເທິງສະຫຼະ", "28" } },
            { "the tone mark goes before ຳ", new[] { "ວັນນະຍຸດຂຽນກ່ອນ ຳ", "28" } },
            { "the tone mark goes on the consonant", new[] { "ວັນນະຍຸດຂຽນໄວ້ເທິງພະຍັນຊະນະ", "29" } },
            { "the tone mark is doubled", new[] { "ວັນນະຍຸດຊ້ຳກັນ", "28" } },
            { "the vowel sign is doubled", new[] { "ສະຫຼະຊ້ຳກັນ", "16" } },
            { "ການັນ (໌) isn't used in today's spelling", new[] { "ປັດຈຸບັນບໍ່ໃຊ້ການັນ (໌) ແລ້ວ", "50" } },
            { "one ໆ is enough", new[] { "ໃຊ້ໝາຍຊ້ຳ (ໆ) ພຽງອັນດຽວ", "43–44" } },
            { "ໃ is only used in its 30 words", new[] { "ໃ ໃຊ້ສະເພາະ 30 ຄຳ, ນອກນັ້ນໃຊ້ ໄ", "117–118" } },
            { "a syllable ending in ກ ດ ບ takes no tone mark", new[] { "ພະຍາງທີ່ລົງທ້າຍດ້ວຍ ກ ດ ບ ບໍ່ໃສ່ໄມ້ເອກ", "30–34" } },
            { "a date is ວັນທີ (no tone mark)", new[] { "ບອກວັນທີ ຂຽນ ວັນທີ (ບໍ່ມີໄມ້ເອກ)", "" } },
            { "common misspelling", new[] { "ຄຳທີ່ມັກຂຽນຜິດ", "114–115" } },
            { "a space between Lao and numbers or other scripts", new[] { "ຍະຫວ່າງລະຫວ່າງໜັງສືລາວ ກັບ ຕົວເລກ ຫຼື ໜັງສືອື່ນ", "138" } },
            { "no space before punctuation", new[] { "ບໍ່ຍະຫວ່າງກ່ອນເຄື່ອງໝາຍວັກຕອນ", "36" } },
            { "a question with no other ບໍ່ ends in ບໍ່", new[] { "ຄຳຖາມທີ່ບໍ່ມີ ບໍ່ ຢູ່ກ່ອນ ລົງທ້າຍດ້ວຍ ບໍ່", "40" } },
            { "a question that already has ບໍ່ ends in ບໍ", new[] { "ຄຳຖາມທີ່ມີ ບໍ່ ແລ້ວ ລົງທ້າຍດ້ວຍ ບໍ", "40" } },
        };

        /// <summary>The issues in <paramref name="text"/>, in order, without overlaps.</summary>
        public static List<DocIssue> Check(LaoChecker checker, string text, string mode)
        {
            var list = new List<DocIssue>();
            if (string.IsNullOrEmpty(text) || !text.Any(TextBuffer.IsThaiLao)) return list;
            bool book = mode != "excel" && mode != "powerpoint";

            foreach (var i in checker.Check(text))
            {
                // Excel / PowerPoint: Frank's rule, ບໍ right after ແລ້ວ is fine (ກິນເຂົ້າແລ້ວບໍ?).
                if (!book && i.Why == "a question with no other ບໍ່ ends in ບໍ່" && text.Substring(0, i.Start).TrimEnd().EndsWith("ແລ້ວ", StringComparison.Ordinal))
                    continue;
                string[] m;
                string why = i.Why ?? "";
                if (!Messages.TryGetValue(why, out m))
                    m = why.StartsWith("doesn't fit") ? new[] { "ຄຳນີ້ບໍ່ເຂົ້າກັບຄຳທີ່ຢູ່ຂ້າງ: " + why.Substring(why.LastIndexOf(':') + 1).Trim(), "" } : new[] { why, "" };
                list.Add(new DocIssue { Start = i.Start, Length = i.Length, Fix = i.Fix, Original = i.Original, Lao = m[0], English = why, Page = m[1], Style = i.Style });
            }
            BookPunctuation(text, list);
            OldR(text, list);

            // One issue per place.
            var result = new List<DocIssue>();
            foreach (var f in list.OrderBy(f => f.Start).ThenByDescending(f => f.Length))
                if (!result.Any(r => f.Start < r.Start + Math.Max(r.Length, 1) && r.Start < f.Start + Math.Max(f.Length, 1))) result.Add(f);
            return result;
        }

        static void Add(List<DocIssue> list, string text, int start, int length, string fix, string lao, string english, string page, bool style)
        {
            list.Add(new DocIssue { Start = start, Length = length, Fix = fix, Original = text.Substring(start, length), Lao = lao, English = english, Page = page, Style = style });
        }

        /// <summary>Book ch. 5 and 15: punctuation is stuck to the word before it, then a space; ໆ likewise.</summary>
        static void BookPunctuation(string text, List<DocIssue> list)
        {
            // A space after . , ? ! ; : before the next Lao word (not in abbreviations like ສ.ປ.ປ or ປ.1).
            foreach (Match m in Regex.Matches(text, "(?<=[຀-໿])([.,!?;:…])(?=[ກ-ຮເ-ໄໜໝ])"))
            {
                int dot = m.Index;
                if (m.Value == "." && IsAbbreviation(text, dot)) continue;
                Add(list, text, dot + 1, 0, " ", "ຍະຫວ່າງຫຼັງເຄື່ອງໝາຍວັກຕອນ", "a space after punctuation", "36, 139", false);
            }
            // ໆ is written stuck to its word, then a space (ຂາວໆ ແລ້ວ…).
            foreach (Match m in Regex.Matches(text, "ໆ(?=[ກ-ຮເ-ໄໜໝ])"))
                Add(list, text, m.Index + 1, 0, " ", "ຂຽນ ໆ ຕິດກັບຄຳ ແລ້ວຍະຫວ່າງ", "a space after ໆ", "43", true);
            // Nothing inside brackets and quotes: "( ຄຳ )" → "(ຄຳ)".
            foreach (Match m in Regex.Matches(text, "(?<=[(\\[“])[ \\u00A0]+|[ \\u00A0]+(?=[)\\]”])"))
                Add(list, text, m.Index, m.Length, "", "ບໍ່ຍະຫວ່າງຢູ່ໃນວົງເລັບ ຫຼື ວົງຢືມ", "no space inside brackets or quotes", "45–47", true);
            // At most three dots for ສາມຈ້ຳ.
            foreach (Match m in Regex.Matches(text, "(?<=[຀-໿])\\.{4,}"))
                Add(list, text, m.Index, m.Length, "...", "ສາມຈ້ຳ ໃຊ້ພຽງ 3 ຈ້ຳ", "at most three dots", "42", true);
        }

        /// <summary>"ສ.ປ.ປ", "ປ.1", "ມ.5": a dot after a single Lao letter is an abbreviation.</summary>
        static bool IsAbbreviation(string text, int dot)
        {
            if (dot < 1) return false;
            int start = dot - 1;
            while (start > 0 && "ະາິີຶືຸູັົໍ່້໊໋ຼ".IndexOf(text[start]) >= 0) start--;
            bool single = start == 0 || !TextBuffer.IsThaiLao(text[start - 1]) || text[start - 1] == '.';
            bool nextShort = dot + 2 >= text.Length || text[dot + 2] == '.' || !TextBuffer.IsThaiLao(text[dot + 2]);
            return single || nextShort;
        }

        /// <summary>Book ch. 14 [131]: Pali–Sanskrit words are written with ລ (or ຮ), not ຣ, when the ລ form is the word.</summary>
        static void OldR(string text, List<DocIssue> list)
        {
            foreach (Match m in Regex.Matches(text, "ຣ"))
            {
                int best = -1, bestLen = 0;
                for (int a = Math.Max(0, m.Index - 6); a <= m.Index; a++)
                    for (int len = Math.Max(2, m.Index - a + 1); len <= 12 && a + len <= text.Length; len++)
                    {
                        string w = text.Substring(a, len);
                        if (!w.All(TextBuffer.IsThaiLao)) break;
                        if (len > bestLen && !Karaoke.InDictionary(w) && Karaoke.InDictionary(w.Replace('ຣ', 'ລ'))) { best = a; bestLen = len; }
                    }
                if (best >= 0)
                    Add(list, text, best, bestLen, text.Substring(best, bestLen).Replace('ຣ', 'ລ'),
                        "ຄຳຢືມປາລີ-ສັນສະກິດ ຂຽນດ້ວຍ ລ ແທນ ຣ", "write ລ for ຣ in Pali–Sanskrit words", "131", true);
            }
        }

        /// <summary>One line per issue: start, length, fix, style(0/1), Lao, English, page (tabs and line breaks escaped).</summary>
        public static string Serialize(List<DocIssue> issues)
        {
            var sb = new StringBuilder();
            foreach (var i in issues)
                sb.Append(i.Start).Append('\t').Append(i.Length).Append('\t').Append(Esc(i.Fix)).Append('\t').Append(i.Style ? 1 : 0)
                  .Append('\t').Append(Esc(i.Lao)).Append('\t').Append(Esc(i.English)).Append('\t').Append(Esc(i.Page)).Append('\n');
            return sb.ToString();
        }

        static string Esc(string s) { return (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n").Replace("\r", "\\r"); }
    }
}
