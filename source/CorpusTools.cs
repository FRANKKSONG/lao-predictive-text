using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace PredictiveText
{
    /// <summary>
    /// Developer tools that turn raw text sources into "id TAB sentence" files for <see cref="Lexicon.Build"/>.
    /// Not used by the app at runtime.
    /// </summary>
    internal static class CorpusTools
    {
        /// <summary>Wikipedia pages-articles XML → plain sentences (article text only, markup removed).</summary>
        public static string Wikipedia(string xmlPath, string outPath, int maxSentences)
        {
            int pages = 0, written = 0;
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = true };
            using (var reader = XmlReader.Create(xmlPath, settings))
            using (var w = new StreamWriter(outPath, false, new UTF8Encoding(false)))
            {
                string ns = null;
                while (written < maxSentences && reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element) continue;
                    if (reader.LocalName == "ns") ns = reader.ReadElementContentAsString();
                    else if (reader.LocalName == "text" && ns == "0")
                    {
                        string text = reader.ReadElementContentAsString();
                        if (text.StartsWith("#", StringComparison.Ordinal)) continue; // #REDIRECT
                        pages++;
                        foreach (string s in Sentences(StripWiki(text)))
                        {
                            w.Write(written++);
                            w.Write('\t');
                            w.WriteLine(s);
                            if (written >= maxSentences) break;
                        }
                    }
                }
            }
            return Path.GetFileName(xmlPath) + ": " + pages + " articles -> " + written + " sentences";
        }

        static readonly Regex Ref = new Regex(@"<ref[^>/]*/>|<ref[^>]*>.*?</ref>", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        static readonly Regex Comment = new Regex(@"<!--.*?-->", RegexOptions.Singleline);
        static readonly Regex Tag = new Regex(@"<[^>]+>");
        static readonly Regex FileLink = new Regex(@"\[\[(?:File|Image|ไฟล์|ภาพ|ຮູບ|ໄຟລ໌|Category|หมวดหมู่|ໝວດ)[^\[\]]*(?:\[\[[^\]]*\]\][^\[\]]*)*\]\]", RegexOptions.IgnoreCase);
        static readonly Regex Link = new Regex(@"\[\[(?:[^|\]]*\|)?([^\]]*)\]\]");
        static readonly Regex ExtLink = new Regex(@"\[https?://\S+\s*([^\]]*)\]");
        static readonly Regex Heading = new Regex(@"^=+.*?=+\s*$", RegexOptions.Multiline);
        static readonly Regex Quotes = new Regex(@"'{2,}");

        /// <summary>Crude wikitext → plain text: enough for word statistics, not for display.</summary>
        static string StripWiki(string t)
        {
            t = Comment.Replace(t, " ");
            t = Ref.Replace(t, " ");
            t = RemoveNested(t, "{{", "}}");   // templates / infoboxes
            t = RemoveNested(t, "{|", "|}");   // tables
            t = FileLink.Replace(t, " ");
            t = Link.Replace(t, "$1");
            t = ExtLink.Replace(t, "$1");
            t = Heading.Replace(t, "\n");
            t = Tag.Replace(t, " ");
            t = Quotes.Replace(t, "");
            return System.Net.WebUtility.HtmlDecode(t);
        }

        static string RemoveNested(string t, string open, string close)
        {
            var sb = new StringBuilder(t.Length);
            int depth = 0;
            for (int i = 0; i < t.Length; i++)
            {
                if (string.CompareOrdinal(t, i, open, 0, open.Length) == 0) { depth++; i += open.Length - 1; continue; }
                if (depth > 0 && string.CompareOrdinal(t, i, close, 0, close.Length) == 0) { depth--; i += close.Length - 1; continue; }
                if (depth == 0) sb.Append(t[i]);
            }
            return sb.ToString();
        }

        /// <summary>Split plain text into sentence-ish lines; drop list markers and very short or very long bits.</summary>
        static IEnumerable<string> Sentences(string text)
        {
            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim().TrimStart('*', '#', ':', ';', '|', '!').Trim();
                if (line.Length < 12) continue;
                foreach (string part in Regex.Split(line, @"(?<=[.!?])\s+"))
                {
                    string s = part.Trim();
                    if (s.Length >= 12 && s.Length <= 600) yield return s;
                }
            }
        }

        /// <summary>JSON-lines file → one sentence per line, taking the given string field of each record.</summary>
        public static string JsonLines(string jsonlPath, string outPath, string field, int startId)
        {
            int n = 0;
            using (var w = new StreamWriter(outPath, true, new UTF8Encoding(false)))
                foreach (string line in File.ReadLines(jsonlPath, Encoding.UTF8))
                {
                    if (line.Trim().Length == 0) continue;
                    try
                    {
                        using (var doc = JsonDocument.Parse(line))
                        {
                            JsonElement v;
                            if (!doc.RootElement.TryGetProperty(field, out v) || v.ValueKind != JsonValueKind.String) continue;
                            foreach (string s in v.GetString().Split('\n'))
                                if (s.Trim().Length >= 4)
                                {
                                    w.Write(startId + n++);
                                    w.Write('\t');
                                    w.WriteLine(s.Trim());
                                }
                        }
                    }
                    catch (JsonException) { }
                }
            return Path.GetFileName(jsonlPath) + ": " + n + " lines";
        }
    }
}
