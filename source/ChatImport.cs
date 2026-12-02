using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PredictiveText
{
    /// <summary>
    /// "Learn from your chats": reads an Instagram or Facebook (Messenger) data download on this PC and counts which
    /// words you and your friends use and which word follows which. Only those counts go into your word model; the
    /// messages themselves are never stored or sent anywhere. A word needs 3 uses (a pair 2) to count, so one-off
    /// typos stay out. The counts are kept in chat-import.json so the import can be taken back.
    /// </summary>
    internal static class ChatImport
    {
        internal sealed class Counts
        {
            public int Messages { get; set; }
            public int Threads { get; set; }
            public Dictionary<string, int> Words { get; set; } = new Dictionary<string, int>();
            public Dictionary<string, Dictionary<string, int>> Next { get; set; } = new Dictionary<string, Dictionary<string, int>>();
            public Dictionary<string, Dictionary<string, int>> Next2 { get; set; } = new Dictionary<string, Dictionary<string, int>>();
        }

        static readonly Regex InstagramMessage = new Regex(
            "<h2 class=\"_3-95 _2pim _a6-h _a6-i\">(.*?)</h2><div class=\"_3-95 _a6-p\"><div><div></div><div>(.*?)</div>", RegexOptions.Singleline);

        /// <summary>Every message text in a data download (Instagram HTML or Facebook JSON), with its chat.</summary>
        static IEnumerable<KeyValuePair<string, string>> Messages(string folder)
        {
            foreach (string f in Directory.EnumerateFiles(folder, "message_*.*", SearchOption.AllDirectories))
            {
                string chat = Path.GetFileName(Path.GetDirectoryName(f));
                if (f.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                {
                    string page;
                    try { page = File.ReadAllText(f, Encoding.UTF8); } catch { continue; }
                    foreach (Match m in InstagramMessage.Matches(page))
                    {
                        string text = WebUtility.HtmlDecode(Regex.Replace(m.Groups[2].Value, "<[^>]+>", " ")).Trim();
                        if (text.Length > 0) yield return new KeyValuePair<string, string>(chat, text);
                    }
                }
                else if (f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    List<string> texts = new List<string>();
                    try
                    {
                        using (var doc = JsonDocument.Parse(File.ReadAllText(f, Encoding.UTF8)))
                        {
                            JsonElement list;
                            if (doc.RootElement.TryGetProperty("messages", out list))
                                foreach (var msg in list.EnumerateArray())
                                {
                                    JsonElement c;
                                    if (msg.TryGetProperty("content", out c) && c.ValueKind == JsonValueKind.String) texts.Add(FixFacebookText(c.GetString()));
                                }
                        }
                    }
                    catch { continue; }
                    foreach (string text in texts) if (text.Trim().Length > 0) yield return new KeyValuePair<string, string>(chat, text.Trim());
                }
            }
        }

        // Facebook's JSON writes UTF-8 bytes as if they were Latin-1 letters (ພ comes out as "àºž"): undo that.
        static string FixFacebookText(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Any(ch => ch > 255)) return s;
            try { return Encoding.UTF8.GetString(Encoding.Latin1.GetBytes(s)); } catch { return s; }
        }

        static readonly char[] Spaces = { ' ', '\t', '\r', ',', '"', '(', ')', '[', ']', '“', '”' };

        /// <summary>Count words and word pairs in the download (the same way typing is learned), keeping only repeated ones.</summary>
        public static Counts Count(string folder, Action<int> progress = null)
        {
            var words = new Dictionary<string, int>();
            var next = new Dictionary<string, Dictionary<string, int>>();
            var next2 = new Dictionary<string, Dictionary<string, int>>();
            var chats = new HashSet<string>();
            int messages = 0;
            Action<Dictionary<string, Dictionary<string, int>>, string, string> bump = (map, key, w) =>
            {
                Dictionary<string, int> m;
                if (!map.TryGetValue(key, out m)) map[key] = m = new Dictionary<string, int>();
                int c;
                m.TryGetValue(w, out c);
                m[w] = c + 1;
            };
            foreach (var kv in Messages(folder))
            {
                chats.Add(kv.Key);
                if (++messages % 2000 == 0 && progress != null) progress(messages);
                foreach (string sentence in kv.Value.Split('.', '!', '?', '\n', ';', ':'))
                {
                    string p1 = null, p2 = null;
                    foreach (string raw in sentence.Split(Spaces, StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (raw.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { p1 = p2 = null; continue; } // links aren't words
                        foreach (string part in Segmenter.Words(raw.Trim('\'', '’', '-')))
                        {
                            if (!TextBuffer.IsLearnable(part)) { p1 = p2 = null; continue; }
                            string w = part.ToLowerInvariant();
                            int c;
                            words.TryGetValue(w, out c);
                            words[w] = c + 1;
                            if (p1 != null)
                            {
                                bump(next, p1, w);
                                if (p2 != null) bump(next2, p2 + " " + p1, w);
                            }
                            p2 = p1;
                            p1 = w;
                        }
                    }
                }
            }
            // Only what repeats: a word 3+ times, a pair 2+ times (one-off typos and rare sequences stay out).
            var keep = words.Where(kv => kv.Value >= 3).ToDictionary(kv => kv.Key, kv => kv.Value);
            Func<Dictionary<string, Dictionary<string, int>>, Dictionary<string, Dictionary<string, int>>> prune = map =>
                map.Select(kv => new KeyValuePair<string, Dictionary<string, int>>(kv.Key, kv.Value.Where(x => x.Value >= 2 && keep.ContainsKey(x.Key)).ToDictionary(x => x.Key, x => x.Value)))
                   .Where(kv => kv.Value.Count > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
            return new Counts { Messages = messages, Threads = chats.Count, Words = keep, Next = prune(next), Next2 = prune(next2) };
        }

        static string SavedPath { get { return Path.Combine(Paths.Dir, "chat-import.json"); } }

        public static bool Imported { get { return File.Exists(SavedPath); } }

        /// <summary>Add the counts to your word model (and remember them, to take back later).</summary>
        public static void Apply(Model model, Counts counts)
        {
            if (Imported) Undo(model); // a new download replaces the old one
            model.Import(counts.Words, counts.Next, counts.Next2, +1);
            File.WriteAllText(SavedPath, JsonSerializer.Serialize(counts));
        }

        /// <summary>Take the imported counts back out.</summary>
        public static void Undo(Model model)
        {
            if (!Imported) return;
            try
            {
                var counts = JsonSerializer.Deserialize<Counts>(File.ReadAllText(SavedPath));
                if (counts != null) model.Import(counts.Words, counts.Next, counts.Next2, -1);
            }
            catch { }
            File.Delete(SavedPath);
        }

        public static Counts Last()
        {
            try { return Imported ? JsonSerializer.Deserialize<Counts>(File.ReadAllText(SavedPath)) : null; } catch { return null; }
        }
    }
}
