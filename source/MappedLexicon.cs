using System;
using System.Collections.Generic;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace PredictiveText
{
    /// <summary>What a language's word list answers (built in memory, or read straight from a mapped file).</summary>
    internal interface ILexiconPart
    {
        int Count { get; }
        long Total { get; }
        int Frequency(string w);
        bool Contains(string w);
        bool IsCapitalized(string w);
        IEnumerable<string> WithPrefix(string p);
        int Follows(string a, string b);
        int Follows2(string ab, string c);
        bool Knows2(string ab);
        IEnumerable<KeyValuePair<string, int>> Followers2(string ab);
        IEnumerable<KeyValuePair<string, int>> Followers(string a);
        IEnumerable<KeyValuePair<string, int>> All();
    }

    /// <summary>
    /// A language's word list read straight from a file mapped into memory: the same words, counts and followers as
    /// <see cref="LexiconPart"/> (it is written from one), but Windows only pages in what's used, can drop it again,
    /// and doesn't count it as the app's own memory. Words are found by binary search (they're sorted).
    /// File: header, then the arrays <see cref="LexiconPart.WriteTo"/> writes, in that order.
    /// </summary>
    internal sealed unsafe class MappedLexiconPart : ILexiconPart
    {
        public const int Magic = 0x584C5450, Version = 1; // "PTLX"

        MemoryMappedFile file;
        MemoryMappedViewAccessor view;
        int n, pairs, keys2, entries2;
        long total;
        int* wordStart, counts, nextStart, nextId, nextCount, start2, e2id, e2count;
        long* keys;
        byte* cap;
        char* blob;

        MappedLexiconPart() { }

        /// <summary>Maps <paramref name="path"/> (kept open for the app's lifetime), or null if it isn't a valid file.</summary>
        public static MappedLexiconPart Open(string path)
        {
            var m = new MappedLexiconPart();
            try
            {
                long length = new FileInfo(path).Length;
                if (length < 40) return null;
                m.file = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
                m.view = m.file.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                byte* p = null;
                m.view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
                p += m.view.PointerOffset;
                int* h = (int*)p;
                if (h[0] != Magic || h[1] != Version) { m.Close(); return null; }
                m.n = h[2]; m.pairs = h[3]; m.keys2 = h[4]; m.entries2 = h[5];
                m.total = *(long*)(p + 24);
                // Sizes that can't be right (a damaged or foreign file): don't even compute offsets from them.
                const int Max = 50000000;
                if (m.n < 0 || m.pairs < 0 || m.keys2 < 0 || m.entries2 < 0 || m.n > Max || m.pairs > Max || m.keys2 > Max || m.entries2 > Max
                    || 32L + 8L * m.keys2 + 4L * (3L * m.n + 2 + 2L * m.pairs + m.keys2 + 1 + 2L * m.entries2) + m.n > length) { m.Close(); return null; }
                byte* q = p + 32;
                m.keys = (long*)q; q += 8L * m.keys2;               // 8-byte values first, so they stay aligned
                m.wordStart = (int*)q; q += 4L * (m.n + 1);
                m.counts = (int*)q; q += 4L * m.n;
                m.nextStart = (int*)q; q += 4L * (m.n + 1);
                m.nextId = (int*)q; q += 4L * m.pairs;
                m.nextCount = (int*)q; q += 4L * m.pairs;
                m.start2 = (int*)q; q += 4L * (m.keys2 + 1);
                m.e2id = (int*)q; q += 4L * m.entries2;
                m.e2count = (int*)q; q += 4L * m.entries2;
                m.cap = q; q += m.n;
                if (((q - p) & 1) != 0) q++;
                m.blob = (char*)q;
                long blobChars = (length - (q - p)) / 2;
                if (!m.Valid(blobChars)) { m.Close(); return null; }  // damaged: the lists stay in memory instead
                long end = (q - p) + 2L * (m.n > 0 ? m.wordStart[m.n] : 0);
                if (end != length) { m.Close(); return null; }   // cut short or not ours
                return m;
            }
            catch { m.Close(); return null; }
        }

        /// <summary>
        /// Every offset and word number points inside the file: word starts and follower ranges only go up and end
        /// where the counts say, and every follower is a real word. Checked once when the file is opened (a few ms),
        /// so a damaged file can never make a lookup read outside it.
        /// </summary>
        bool Valid(long blobChars)
        {
            if (wordStart[0] != 0 || nextStart[0] != 0 || start2[0] != 0) return false;
            for (int i = 0; i < n; i++)
                if (wordStart[i + 1] < wordStart[i] || nextStart[i + 1] < nextStart[i]) return false;
            if (wordStart[n] > blobChars || nextStart[n] != pairs) return false;
            for (int k = 0; k < pairs; k++) if ((uint)nextId[k] >= (uint)n) return false;
            for (int g = 0; g < keys2; g++)
            {
                if (start2[g + 1] < start2[g]) return false;
                if (g > 0 && keys[g] < keys[g - 1]) return false; // sorted, for the binary search
            }
            if (start2[keys2] != entries2) return false;
            for (int k = 0; k < entries2; k++) if ((uint)e2id[k] >= (uint)n) return false;
            return true;
        }

        void Close()
        {
            try { if (view != null) { view.SafeMemoryMappedViewHandle.ReleasePointer(); view.Dispose(); } } catch { }
            try { if (file != null) file.Dispose(); } catch { }
            view = null; file = null;
        }

        public int Count { get { return n; } }
        public long Total { get { return total; } }

        /// <summary>Ordinal comparison of word <paramref name="i"/> with <paramref name="s"/> (as string.CompareOrdinal).</summary>
        int Compare(int i, string s)
        {
            char* a = blob + wordStart[i];
            int la = wordStart[i + 1] - wordStart[i], m = Math.Min(la, s.Length);
            for (int k = 0; k < m; k++)
                if (a[k] != s[k]) return a[k] - s[k];
            return la - s.Length;
        }

        bool StartsWith(int i, string p)
        {
            int la = wordStart[i + 1] - wordStart[i];
            if (la < p.Length) return false;
            char* a = blob + wordStart[i];
            for (int k = 0; k < p.Length; k++) if (a[k] != p[k]) return false;
            return true;
        }

        string Word(int i) { return new string(blob, wordStart[i], wordStart[i + 1] - wordStart[i]); }

        /// <summary>First word ≥ <paramref name="s"/> (ordinal).</summary>
        int LowerBound(string s)
        {
            int lo = 0, hi = n;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (Compare(mid, s) < 0) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        int Find(string w)
        {
            if (w == null) return -1;
            int i = LowerBound(w);
            return i < n && Compare(i, w) == 0 ? i : -1;
        }

        public int Frequency(string w) { int i = Find(w); return i < 0 ? 0 : counts[i]; }
        public bool Contains(string w) { return Find(w) >= 0; }
        public bool IsCapitalized(string w) { int i = Find(w); return i >= 0 && cap[i] != 0; }

        public IEnumerable<string> WithPrefix(string p)
        {
            var list = new List<string>();
            for (int i = LowerBound(p); i < n && StartsWith(i, p); i++) list.Add(Word(i));
            return list;
        }

        public int Follows(string a, string b)
        {
            int i = Find(a), j = Find(b);
            if (i < 0 || j < 0) return 0;
            for (int k = nextStart[i]; k < nextStart[i + 1]; k++) if (nextId[k] == j) return nextCount[k];
            return 0;
        }

        public IEnumerable<KeyValuePair<string, int>> Followers(string a)
        {
            var list = new List<KeyValuePair<string, int>>();
            int i = Find(a);
            if (i < 0) return list;
            for (int k = nextStart[i]; k < nextStart[i + 1]; k++) list.Add(new KeyValuePair<string, int>(Word(nextId[k]), nextCount[k]));
            return list;
        }

        /// <summary>Where the two-word context "a b" is among the sorted keys, or -1.</summary>
        int FindKey2(string ab)
        {
            if (ab == null) return -1;
            int sp = ab.IndexOf(' ');
            if (sp <= 0) return -1;
            int a = Find(ab.Substring(0, sp)), b = Find(ab.Substring(sp + 1));
            if (a < 0 || b < 0) return -1;
            long key = ((long)a << 32) | (uint)b;
            int lo = 0, hi = keys2;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (keys[mid] < key) lo = mid + 1; else hi = mid;
            }
            return lo < keys2 && keys[lo] == key ? lo : -1;
        }

        public int Follows2(string ab, string c)
        {
            int g = FindKey2(ab), j = Find(c);
            if (g < 0 || j < 0) return 0;
            for (int k = start2[g]; k < start2[g + 1]; k++) if (e2id[k] == j) return e2count[k];
            return 0;
        }

        public bool Knows2(string ab) { return FindKey2(ab) >= 0; }

        public IEnumerable<KeyValuePair<string, int>> Followers2(string ab)
        {
            var list = new List<KeyValuePair<string, int>>();
            int g = FindKey2(ab);
            if (g < 0) return list;
            for (int k = start2[g]; k < start2[g + 1]; k++) list.Add(new KeyValuePair<string, int>(Word(e2id[k]), e2count[k]));
            return list;
        }

        public IEnumerable<KeyValuePair<string, int>> All()
        {
            var list = new List<KeyValuePair<string, int>>(n);
            for (int i = 0; i < n; i++) list.Add(new KeyValuePair<string, int>(Word(i), counts[i]));
            return list;
        }
    }
}
