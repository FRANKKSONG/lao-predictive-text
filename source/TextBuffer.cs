using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PredictiveText
{
    /// <summary>
    /// Mirror of what you've typed since the caret last jumped (click, arrow keys, app switch).
    /// It's our only view of the text, so anything we can't follow resets it.
    /// A "run" is an unbroken stretch of letters; in Thai/Lao one run can hold many words.
    /// </summary>
    internal sealed class TextBuffer
    {
        readonly StringBuilder line = new StringBuilder();

        /// <summary>word, prev1, prev2, casing (+1 Capitalized mid-sentence, -1 lowercase, 0 unknown).</summary>
        public Action<string, string, string, int> WordCompleted;

        public static bool IsWordChar(char c)
        {
            if (char.IsLetterOrDigit(c) || c == '\'' || c == '’') return true;
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            return cat == UnicodeCategory.NonSpacingMark || cat == UnicodeCategory.SpacingCombiningMark || cat == UnicodeCategory.EnclosingMark;
        }

        static bool IsSentenceEnd(char c) { return c == '.' || c == '!' || c == '?' || c == '\n'; }

        public static bool IsLearnable(string w)
        {
            if (w.Length == 0) return false;
            if (w.Length == 1) return w == "I" || w == "i" || w == "a" || w == "A"; // matter as context ("I think")
            if (w.Length > 30 || !char.IsLetter(w[0])) return false;
            foreach (char c in w)
                if (char.IsDigit(c) || !IsWordChar(c)) return false;
            return true;
        }

        public void Reset() { line.Clear(); }

        public int Length { get { return line.Length; } }
        public bool EndsWithSpace { get { return line.Length > 0 && line[line.Length - 1] == ' '; } }

        public int RunStart
        {
            get
            {
                // Karaoke typed right after Lao ("ແຫ່ງlod") is a run of its own.
                int i = line.Length;
                bool lao = i > 0 && IsThaiLao(line[i - 1]);
                while (i > 0 && IsWordChar(line[i - 1]) && IsThaiLao(line[i - 1]) == lao) i--;
                return i;
            }
        }

        public static bool IsThaiLao(char c) { return c >= '\u0E00' && c <= '\u0EFF'; }

        public string CurrentRun { get { int s = RunStart; return line.ToString(s, line.Length - s); } }

        /// <summary>Everything since the last whitespace — used to match snippet triggers like ";addr".</summary>
        public string CurrentToken
        {
            get
            {
                int i = line.Length;
                while (i > 0 && !char.IsWhiteSpace(line[i - 1])) i--;
                return line.ToString(i, line.Length - i);
            }
        }

        /// <summary>The (up to) two words that end right before <paramref name="pos"/>, within the same sentence.</summary>
        public void GetContext(int pos, out string prev1, out string prev2)
        {
            var words = new List<string>(2);
            int i = pos;
            bool first = true;
            while (words.Count < 2 && i > 0)
            {
                int end = i;
                // pos can sit inside a Thai run (the prefix starts mid-run); then the run's left part counts.
                if (!(first && IsWordChar(line[i - 1])))
                {
                    while (i > 0 && (line[i - 1] == ' ' || line[i - 1] == ',')) i--;
                    if (i == 0 || !IsWordChar(line[i - 1])) break; // sentence end or other punctuation
                    end = i;
                }
                first = false;
                while (i > 0 && IsWordChar(line[i - 1])) i--;
                var parts = Segmenter.Words(line.ToString(i, end - i));
                for (int k = parts.Count - 1; k >= 0 && words.Count < 2; k--)
                {
                    if (!IsLearnable(parts[k])) { i = 0; break; }
                    words.Add(parts[k]);
                }
            }
            prev1 = words.Count > 0 ? words[0] : null;
            prev2 = words.Count > 1 ? words[1] : null;
        }

        /// <summary>True right after ". " / "!" / "?" / Enter (only if we actually saw it).</summary>
        public bool AtSentenceStart(int pos)
        {
            int i = pos;
            while (i > 0 && line[i - 1] == ' ') i--;
            return i > 0 && IsSentenceEnd(line[i - 1]);
        }

        public void Append(string text)
        {
            foreach (char c in text)
            {
                if (c == '\r') continue;
                if (!IsWordChar(c)) CompleteRun();
                line.Append(c == '\t' ? ' ' : c);
            }
            if (line.Length > 400)
            {
                int cut = line.ToString().IndexOf(' ', line.Length - 250);
                line.Remove(0, cut < 0 ? line.Length - 250 : cut + 1);
            }
        }

        void CompleteRun()
        {
            if (WordCompleted == null) return;
            int start = RunStart;
            if (start == line.Length) return;
            string run = line.ToString(start, line.Length - start);
            string p1, p2;
            GetContext(start, out p1, out p2);

            var words = Segmenter.Words(run);
            if (words.Count == 1 && !Segmenter.IsComplex(run))
            {
                string w = run;
                if (!IsLearnable(w)) return;
                int casing = 0;
                if (char.IsLower(w[0])) casing = -1;
                else if (p1 != null && !(w.Length > 1 && char.IsUpper(w[1]))) casing = 1;
                WordCompleted(w, p1, p2, casing);
                return;
            }
            foreach (string w in words)
            {
                if (!IsLearnable(w)) { p1 = p2 = null; continue; }
                WordCompleted(w, p1, p2, 0);
                p2 = p1;
                p1 = w;
            }
        }

        public void Backspace()
        {
            if (line.Length > 0) line.Length--;
        }

        public string Slice(int start) { return line.ToString(start, line.Length - start); }

        /// <summary>
        /// Line up with the app's real text before the caret (read through UI Automation). The app's text wins
        /// (it may have cleared the box after sending a message, or you clicked elsewhere) — except when it's
        /// simply a key or two behind us because it hasn't drawn what you just typed or deleted yet.
        /// Returns true if anything changed. Never learns anything.
        /// </summary>
        public bool Resync(string real)
        {
            if (real == null) return false;
            real = real.Replace("\r", "").Replace('\t', ' ');
            if (real.Length > 400) real = real.Substring(real.Length - 400);
            string mine = line.ToString();
            if (real == mine) return false;
            // The app only shows its last ~120 characters, so compare how the texts *end*, not their lengths.
            for (int k = 1; k <= 2; k++)
            {
                // We're k characters ahead: you typed them, the app hasn't drawn them yet.
                if (mine.Length >= k && SameEnding(mine.Substring(0, mine.Length - k), real)) return false;
                // The app is k characters ahead: you deleted them, the app hasn't caught up yet.
                if (real.Length >= k && SameEnding(mine, real.Substring(0, real.Length - k))) return false;
            }
            line.Clear();
            line.Append(real);
            return true;
        }

        /// <summary>Do the two texts end the same way (over their last 20 characters; two empty texts match)?</summary>
        static bool SameEnding(string a, string b)
        {
            if (a.Length == 0 || b.Length == 0) return a.Length == b.Length;
            int n = Math.Min(20, Math.Min(a.Length, b.Length));
            return string.CompareOrdinal(a, a.Length - n, b, b.Length - n, n) == 0;
        }

        /// <summary>Swap the last <paramref name="remove"/> characters for <paramref name="text"/> without learning anything.</summary>
        public void ReplaceTail(int remove, string text)
        {
            line.Length = Math.Max(0, line.Length - remove);
            line.Append(text.Replace("\r", ""));
        }

        /// <summary>
        /// Where the sentence to autocorrect starts: the current one, or the one you just ended with ". ".
        /// <paramref name="sentenceStart"/> = we saw the previous sentence end, so capitalizing is safe.
        /// </summary>
        public int SentenceStart(out bool sentenceStart)
        {
            int i = line.Length;
            while (i > 0 && line[i - 1] == ' ') i--;
            while (i > 0 && (line[i - 1] == '.' || line[i - 1] == '!' || line[i - 1] == '?')) i--;
            while (i > 0 && !IsSentenceEnd(line[i - 1])) i--;
            sentenceStart = i > 0;
            while (i < line.Length && (line[i] == ' ' || line[i] == '\n')) i++;
            return i;
        }
    }
}
