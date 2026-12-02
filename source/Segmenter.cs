using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace PredictiveText
{
    /// <summary>
    /// Splits text into words. Thai, Lao (and Khmer/Myanmar) are written without spaces, so those runs
    /// go through Windows' own ICU dictionary word breaker (icu.dll, Windows 10 1703+).
    /// </summary>
    internal static class Segmenter
    {
        [DllImport("icu.dll", CharSet = CharSet.Unicode)] static extern IntPtr ubrk_open(int type, string locale, string text, int len, ref int status);
        [DllImport("icu.dll")] static extern int ubrk_first(IntPtr bi);
        [DllImport("icu.dll")] static extern int ubrk_next(IntPtr bi);
        [DllImport("icu.dll")] static extern void ubrk_close(IntPtr bi);

        static bool icuMissing;

        /// <summary>Thai, Lao, Myanmar, Khmer.</summary>
        public static bool IsComplexChar(char c)
        {
            return (c >= '฀' && c <= '໿') || (c >= 'က' && c <= '႟') || (c >= 'ក' && c <= '៿');
        }

        public static bool IsComplex(string s)
        {
            foreach (char c in s) if (IsComplexChar(c)) return true;
            return false;
        }

        /// <summary>Word start offsets inside <paramref name="run"/>, ascending, always starting with 0.</summary>
        public static List<int> Boundaries(string run)
        {
            var list = new List<int> { 0 };
            if (run.Length == 0 || !IsComplex(run) || icuMissing) return list;
            try
            {
                int status = 0;
                IntPtr bi = ubrk_open(1 /* UBRK_WORD */, "th", run, run.Length, ref status);
                if (status > 0 || bi == IntPtr.Zero) return list;
                ubrk_first(bi);
                int b;
                while ((b = ubrk_next(bi)) != -1)
                    if (b < run.Length) list.Add(b);
                ubrk_close(bi);
            }
            catch (DllNotFoundException) { icuMissing = true; }
            catch (EntryPointNotFoundException) { icuMissing = true; }
            return list;
        }

        /// <summary>The words of a run of letters (a Latin run is just one word).</summary>
        public static List<string> Words(string run)
        {
            var b = Boundaries(run);
            var words = new List<string>(b.Count);
            for (int i = 0; i < b.Count; i++)
                words.Add(run.Substring(b[i], (i + 1 < b.Count ? b[i + 1] : run.Length) - b[i]));
            return words;
        }
    }
}
