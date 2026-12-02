using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace PredictiveText
{
    /// <summary>
    /// English typed with the Lao keyboard on ("ໄ້ັະ ັພຳ ິນີ" = "what are you"): each Lao letter back to the key it came
    /// from on an English (US) keyboard. The key positions are read from the Lao layout installed on this PC, so it
    /// matches whichever Lao keyboard you use; the standard Windows Lao layout is the fallback.
    /// </summary>
    internal static class WrongKeyboard
    {
        [DllImport("user32.dll")] static extern int GetKeyboardLayoutList(int n, IntPtr[] list);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScanEx(char c, IntPtr hkl);

        static Dictionary<char, char> map;

        // US keyboard: virtual key → (plain, with Shift).
        static readonly Dictionary<int, string> Us = new Dictionary<int, string>
        {
            { 0xBA, ";:" }, { 0xBB, "=+" }, { 0xBC, ",<" }, { 0xBD, "-_" }, { 0xBE, ".>" }, { 0xBF, "/?" }, { 0xC0, "`~" },
            { 0xDB, "[{" }, { 0xDC, "\\|" }, { 0xDD, "]}" }, { 0xDE, "'\"" },
            { '0', "0)" }, { '1', "1!" }, { '2', "2@" }, { '3', "3#" }, { '4', "4$" }, { '5', "5%" }, { '6', "6^" }, { '7', "7&" }, { '8', "8*" }, { '9', "9(" },
        };

        // Standard Windows Lao layout (kbdlao), unshifted keys.
        const string FallbackLao = "ົໄຳພະິີຮນຍບລັຫກດເ້່າສວງຜປແອຶືທມໃຝຢຟໂຖຸູຄຕຈຂຊໍ";
        const string FallbackUs  = "qwertyuiop[]asdfghjkl;'zxcvbnm,./1234567890-=";

        static Dictionary<char, char> Map
        {
            get
            {
                if (map != null) return map;
                var m = new Dictionary<char, char>();
                try
                {
                    var list = new IntPtr[32];
                    int n = GetKeyboardLayoutList(list.Length, list);
                    IntPtr lao = list.Take(Math.Max(0, n)).FirstOrDefault(h => ((long)h & 0xFFFF) == 0x0454);
                    if (lao != IntPtr.Zero)
                        for (char c = '຀'; c <= '໿'; c++)
                        {
                            short r = VkKeyScanEx(c, lao);
                            if (r == -1) continue;
                            int vk = r & 0xFF, shift = (r >> 8) & 0xFF;
                            if (shift > 1) continue; // Ctrl/Alt combinations: not typed by mistake
                            char us = vk >= 'A' && vk <= 'Z' ? (shift == 1 ? (char)vk : char.ToLowerInvariant((char)vk)) : '\0';
                            string pair;
                            if (us == '\0' && Us.TryGetValue(vk, out pair)) us = pair[shift];
                            if (us != '\0' && !m.ContainsKey(c)) m[c] = us;
                        }
                }
                catch { }
                if (m.Count < 30)
                    for (int i = 0; i < FallbackLao.Length && i < FallbackUs.Length; i++) m[FallbackLao[i]] = FallbackUs[i];
                return map = m;
            }
        }

        /// <summary>The English keys for this Lao text (null when a letter has no key, e.g. a Lao digit).</summary>
        public static string ToEnglish(string lao)
        {
            var sb = new StringBuilder(lao.Length);
            foreach (char c in lao)
            {
                if (char.IsWhiteSpace(c) || c < 128) { sb.Append(c); continue; } // spaces, line breaks, punctuation stay
                char e;
                if (!Map.TryGetValue(c, out e)) return null;
                sb.Append(e);
            }
            return sb.ToString();
        }

        /// <summary>What this key types on an English (US) keyboard (null for keys that aren't numbers or symbols).</summary>
        public static string UsKey(int vk, bool shift)
        {
            string pair;
            return Us.TryGetValue(vk, out pair) ? pair[shift ? 1 : 0].ToString() : null;
        }

        /// <summary>--dev-wrongkb: the map as read from this PC.</summary>
        public static string Describe()
        {
            return string.Join(" ", Map.OrderBy(kv => kv.Value).Select(kv => kv.Value + "=" + kv.Key));
        }
    }
}
