using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>
    /// How a Lao word is said, worked out from its spelling: IPA (Vientiane Lao, with tones) and the karaoke people
    /// type for it. Lao spelling is phonemic, so this needs no dictionary: consonant class + vowel length + final
    /// + tone mark give the tone, by the table in ໄວຍາກອນລາວປັດຈຸບັນ (ch. 4, notes in handoff\lao-grammar-notes.md).
    /// Six tones: ສາມັນ high ˦ / low ˨, ເອກ ˧, ໂທ ˥˩ (high-falling), ຕີ ˧˩ (mid-falling), ຈັດຕະວາ ˨˦ (low-rising).
    /// </summary>
    internal static class LaoIpa
    {
        internal sealed class Syllable
        {
            public string Initial = "", Vowel = "", Final = ""; // IPA pieces
            public bool Long, Live;
            public char Class;                   // 'h' high, 'm' mid, 'l' low
            public char Mark;                    // tone mark or '\0'
            public string Tone = "", ToneName = "";
            public string KInitial = "", KVowel = "", KFinal = ""; // karaoke pieces
            public override string ToString() { return Initial + Vowel + (Long ? "ː" : "") + Final + Tone; }
        }

        // consonant → IPA initial, class, IPA final, karaoke initial, karaoke final
        static readonly Dictionary<string, string[]> Cons = new Dictionary<string, string[]>
        {
            { "ກ", new[] { "k", "m", "k̚", "k", "k" } }, { "ຂ", new[] { "kʰ", "h", "k̚", "kh", "k" } }, { "ຄ", new[] { "kʰ", "l", "k̚", "kh", "k" } },
            { "ງ", new[] { "ŋ", "l", "ŋ", "ng", "ng" } }, { "ຈ", new[] { "tɕ", "m", "t̚", "j", "t" } }, { "ສ", new[] { "s", "h", "t̚", "s", "t" } },
            { "ຊ", new[] { "s", "l", "t̚", "s", "t" } }, { "ຍ", new[] { "ɲ", "l", "j", "ny", "y" } }, { "ດ", new[] { "d", "m", "t̚", "d", "d" } },
            { "ຕ", new[] { "t", "m", "t̚", "t", "t" } }, { "ຖ", new[] { "tʰ", "h", "t̚", "th", "t" } }, { "ທ", new[] { "tʰ", "l", "t̚", "th", "t" } },
            { "ນ", new[] { "n", "l", "n", "n", "n" } }, { "ບ", new[] { "b", "m", "p̚", "b", "b" } }, { "ປ", new[] { "p", "m", "p̚", "p", "p" } },
            { "ຜ", new[] { "pʰ", "h", "p̚", "ph", "p" } }, { "ຝ", new[] { "f", "h", "p̚", "f", "p" } }, { "ພ", new[] { "pʰ", "l", "p̚", "ph", "p" } },
            { "ຟ", new[] { "f", "l", "p̚", "f", "p" } }, { "ມ", new[] { "m", "l", "m", "m", "m" } }, { "ຢ", new[] { "j", "m", "j", "y", "y" } },
            { "ຣ", new[] { "r", "l", "n", "r", "n" } }, { "ລ", new[] { "l", "l", "n", "l", "n" } }, { "ວ", new[] { "w", "l", "w", "w", "w" } },
            { "ຫ", new[] { "h", "h", "", "h", "" } }, { "ອ", new[] { "ʔ", "m", "", "", "" } }, { "ຮ", new[] { "h", "l", "", "h", "" } },
            { "ໜ", new[] { "n", "h", "n", "n", "n" } }, { "ໝ", new[] { "m", "h", "m", "m", "m" } },
            { "ຫງ", new[] { "ŋ", "h", "", "ng", "" } }, { "ຫຍ", new[] { "ɲ", "h", "", "ny", "" } }, { "ຫຼ", new[] { "l", "h", "", "l", "" } },
            { "ຫລ", new[] { "l", "h", "", "l", "" } }, { "ຫວ", new[] { "w", "h", "", "w", "" } },
        };

        const string V = "ະາິີຶືຸູັົໍຽຳ";       // vowel signs
        const string T = "່້໊໋";                 // tone marks
        // One written syllable: lead vowel, first consonant (ຫ + sonorant, or a ວ / ຼ cluster), vowel sign above,
        // tone mark, vowel letters after, final consonant (only when what follows can't make it the next syllable's start).
        static readonly Regex Syl = new Regex(
            "\\G(?<L>[ເແໂໄໃ])?" +
            "(?<C>ຫ[ງຍລ](?=[" + T + "]?[" + V + "ອ])|ຫວ(?=[" + T + "]?[າະັິີຶືຸູົໍຽ])|ຫຼ|[ກ-ຮໜໝ])" +
            "(?<G>ຼ|ວ(?=[" + T + "]?[າະັິີຶືຸູົໍຽ])|(?(L)ວ(?=[" + T + "]?[ກ-ຮ])))?" +
            "(?<A>[ັິີຶືຸູົໍ])?" +
            "(?<T>[" + T + "])?" +
            "(?<B>າະ|າ|ະ|ຳ|ອ(?![" + V + T + "])|ວະ|ວ(?![" + V + T + "])|ຍ(?![" + V + T + "])|ຽ)?" +
            "(?<F>[ກງຍດນບມວສຟລຣ](?![" + V + T + "ຼ]))?");

        /// <summary>The syllables of a Lao word (best effort).</summary>
        public static List<Syllable> Read(string word)
        {
            var list = new List<Syllable>();
            if (string.IsNullOrEmpty(word)) return list;
            string w = PredictiveText.Karaoke.Proper(word).Replace("ໆ", "").Replace("໌", "");
            int i = 0;
            while (i < w.Length)
            {
                var m = Syl.Match(w, i);
                if (!m.Success || m.Length == 0) { i++; continue; }
                string L = m.Groups["L"].Value, C = m.Groups["C"].Value, G = m.Groups["G"].Value, A = m.Groups["A"].Value,
                       Tm = m.Groups["T"].Value, B = m.Groups["B"].Value, F = m.Groups["F"].Value;
                int len = m.Length;
                // Letters that are a vowel only in some places: ວ after ແ ເ or ິ ີ ຸ… is the final w (ແລ້ວ, ຫິວ);
                // ຍ is a vowel letter only in ເ-ຍ; ອ only on its own (ກອງ) or in ເ-ືອ / -ັອ-.
                if ((B == "ວ" || B == "ວະ") && !(L == "" && (A == "" || A == "ົ"))) { if (F == "") { F = "ວ"; } else { len -= F.Length; } B = ""; }
                if (B == "ຍ" && !(L == "ເ" && (A == "" || A == "ັ"))) { if (F == "") F = "ຍ"; else len -= F.Length; B = ""; }
                if (B == "ອ" && !((L == "" && A == "") || A == "ື" || A == "ຶ" || A == "ັ")) { len -= B.Length + F.Length; B = ""; F = ""; }
                // ະ ends its syllable: a consonant after it starts the next one (ອຸປະ|ກອນ)
                if (B.EndsWith("ະ") && F != "") { len -= F.Length; F = ""; }
                list.Add(Build(L, C, G, A, Tm, B, F));
                i += Math.Max(1, len);
            }
            return list;
        }

        static Syllable Build(string L, string C, string G, string A, string Tm, string B, string F)
        {
            string[] c;
            if (!Cons.TryGetValue(C, out c)) c = new[] { "?", "l", "", "", "" };
            var s = new Syllable
            {
                Initial = c[0] + (G == "ວ" ? "ʷ" : G == "ຼ" ? "l" : ""), Class = c[1][0],
                KInitial = c[3] + (G == "ວ" ? "w" : G == "ຼ" ? "l" : ""), Mark = Tm.Length > 0 ? Tm[0] : '\0',
            };
            string q; bool lng;
            string v = A + B;
            switch (L)
            {
                case "ໄ": case "ໃ": q = "aj"; lng = false; break;
                case "ໂ": q = "o"; lng = v != "ະ"; break;
                case "ແ": q = "ɛ"; lng = !(v == "ະ" || v == "ັ"); break;
                case "ເ":
                    if (v == "ົາ") { q = "aw"; lng = false; }
                    else if (v == "າະ") { q = "ɔ"; lng = false; }
                    else if (v == "ິ") { q = "ɤ"; lng = false; }
                    else if (v == "ີ") { q = "ɤ"; lng = true; }
                    else if (v == "ຶອ") { q = "ɯa"; lng = false; }
                    else if (v == "ືອ") { q = "ɯa"; lng = true; }
                    else if (v == "ັຍ") { q = "ia"; lng = false; }
                    else if (v == "ຍ") { q = "ia"; lng = true; }
                    else if (v == "ັ" || v == "ະ") { q = "e"; lng = false; }
                    else { q = "e"; lng = true; }
                    break;
                default:
                    if (v == "ະ" || v == "ັ") { q = "a"; lng = false; }
                    else if (v == "າ") { q = "a"; lng = true; }
                    else if (v == "ຳ") { q = "a"; lng = false; F = "ມ"; }
                    else if (v == "ິ") { q = "i"; lng = false; }
                    else if (v == "ີ") { q = "i"; lng = true; }
                    else if (v == "ຶ") { q = "ɯ"; lng = false; }
                    else if (v == "ື" || v == "ືອ") { q = "ɯ"; lng = true; }
                    else if (v == "ຸ") { q = "u"; lng = false; }
                    else if (v == "ູ") { q = "u"; lng = true; }
                    else if (v == "ົ") { q = "o"; lng = false; }
                    else if (v == "ົວະ" || v == "ວະ") { q = "ua"; lng = false; }
                    else if (v == "ົວ" || v == "ວ") { q = "ua"; lng = true; }
                    else if (v == "ໍ" || v == "ອ") { q = "ɔ"; lng = true; }
                    else if (v == "ັອ") { q = "ɔ"; lng = false; }
                    else if (v == "ຽ") { q = "ia"; lng = true; }
                    else if (v == "າະ") { q = "a"; lng = true; }
                    else { q = F.Length > 0 ? "o" : "a"; lng = false; }   // no vowel written: o between consonants (ສົນ written ສນ), else a
                    break;
            }
            s.Vowel = q;
            s.Long = lng;
            string[] f;
            bool hasF = F.Length > 0 && Cons.TryGetValue(F, out f);
            s.Final = hasF && q != "aj" && q != "aw" ? Cons[F][2] : "";
            s.KFinal = hasF && q != "aj" && q != "aw" ? Cons[F][4] : "";
            bool stop = s.Final == "k̚" || s.Final == "t̚" || s.Final == "p̚";
            s.Live = q == "aj" || q == "aw" || (s.Final.Length > 0 && !stop) || (lng && !stop);
            s.KVowel = KVowel(q, lng, s.Final.Length > 0);
            Tone(s);
            return s;
        }

        static string KVowel(string q, bool lng, bool closed)
        {
            switch (q)
            {
                case "i": return lng ? "ee" : "i";
                case "ɯ": return lng ? "ue" : "eu";
                case "u": return "u";
                case "e": return lng && !closed ? "ay" : "e";       // Frank: an open ເ is "ay" (phay ເພ, thay ເທ)
                case "ɛ": return "ae";
                case "ɔ": return lng && !closed ? "or" : "o";
                case "ɤ": return "er";
                case "ia": return "ia";
                case "ɯa": return "uea";
                case "ua": return "ua";
                case "aj": return "ai";
                case "aw": return "ao";
                default: return q; // a, o
            }
        }

        static void Tone(Syllable s)
        {
            char m = s.Mark, k = s.Class;
            string t;
            if (s.Live)
            {
                if (m == '່') t = "ek";
                else if (m == '້') t = k == 'h' ? "ti" : "tho";
                else if (m == '໊') t = "ti";
                else if (m == '໋') t = "jat";
                else t = k == 'l' ? "samanHigh" : k == 'm' ? "samanLow" : "jat";
            }
            else if (s.Long) t = m == '້' ? "tho" : k == 'l' ? "tho" : "ti";      // ຍາກ ໂທ; ປີກ ສາກ ຕີ
            else t = m == '໊' ? "ti" : k == 'l' ? "ek" : "samanHigh";            // ຄະ ເອກ; ກະ ຂະ ສາມັນສູງ
            switch (t)
            {
                case "samanHigh": s.Tone = "˦"; s.ToneName = "ສາມັນສູງ"; break;
                case "samanLow": s.Tone = "˨"; s.ToneName = "ສາມັນຕ່ຳ"; break;
                case "ek": s.Tone = "˧"; s.ToneName = "ເອກ"; break;
                case "tho": s.Tone = "˥˩"; s.ToneName = "ໂທ"; break;
                case "ti": s.Tone = "˧˩"; s.ToneName = "ຕີ"; break;
                default: s.Tone = "˨˦"; s.ToneName = "ຈັດຕະວາ"; break;
            }
        }

        /// <summary>IPA of a Lao word, syllables joined with "." (ອາການ → ʔaː˨.kaːn˨).</summary>
        public static string Ipa(string word)
        {
            var syl = Read(word);
            return string.Join(".", syl.Select(x => x.ToString()));
        }

        /// <summary>The karaoke people type for a Lao word (ອາການ → akan), and Frank's long-vowel "r" form (arkarn).</summary>
        public static List<string> KaraokeOf(string word)
        {
            var syl = Read(word);
            var list = new List<string>();
            if (syl.Count == 0) return list;
            Func<Syllable, bool, string> one = (s, r) =>
            {
                string vow = s.KVowel;
                // Frank: an "r" after a long a says it's long (par ພາ, harn ຮ້ານ)
                if (r && s.Long && s.Vowel == "a") vow += "r";
                string fin = s.KFinal;
                // -າຍ: "ai" (sabai, lai), Frank's "aiy" as the other form (ອ້າຍ aiy); -າວ: "ao" (lao); -ອຍ: "oy" (khoy)
                if (s.Vowel == "a" && s.Long && fin == "y") { vow = "a"; fin = r ? "iy" : "i"; }
                else if (s.Vowel == "a" && s.Long && fin == "w") { vow = "a"; fin = "o"; }
                else if (s.Vowel == "ɔ" && fin == "y") { vow = "o"; fin = "y"; }
                return s.KInitial + vow + fin;
            };
            string plain = string.Concat(syl.Select(s => one(s, false)));
            string withR = string.Concat(syl.Select(s => one(s, true)));
            list.Add(plain);
            if (withR != plain) list.Add(withR);
            return list;
        }
    }
}
