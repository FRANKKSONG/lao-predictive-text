using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static PredictiveText.Native;

namespace PredictiveText
{
    /// <summary>
    /// The app's own letters, copied from the screen. When you type in a box whose font Windows doesn't have (the
    /// Claude box's Anthropic Sans), every letter you type is drawn there by the app in its real font and size. We
    /// capture each letter once (its exact pixels, as an ink mask) and later build the grey suggestion out of those
    /// same letters, so it is the app's font, pixel for pixel, instead of a look-alike.
    /// Kept per text box (app + line height) and saved to %APPDATA%\PredictiveText\glyphs.json.
    /// </summary>
    internal static class GlyphAtlas
    {
        public sealed class Glyph
        {
            public int W, H;
            public byte[] Alpha;     // ink coverage per pixel, 0-255, row by row
            // The letter's soft edges that reach past its own space into the neighbours' (Margin columns each side).
            // Copied only where that neighbour is a space, so they hold this letter's ink and nothing else; until then
            // null (the letter is drawn without them).
            public byte[] Left, Right;
            // How far the next letter starts, in pixels. Apps report letter positions rounded to whole pixels while
            // the real letters sit in between (an "r" may be 8.6 px wide), so one reading can be a pixel off. The
            // average of many readings is the true width; after FreezeAfter readings it no longer changes.
            public double AdvSum;
            public int AdvN;
            public double Advance { get { return AdvN > 0 ? AdvSum / AdvN : W; } }
        }

        const int FreezeAfter = 16;
        public const int Margin = 2;

        static readonly object gate = new object();
        static Dictionary<string, Dictionary<char, Glyph>> boxes;
        static string FilePath { get { return Path.Combine(Paths.Dir, "glyphs3.json"); } }
        static System.Threading.Timer saveTimer;

        /// <summary>Letters worth collecting: plain Latin letters, digits and the punctuation that ends up in words.</summary>
        public static bool Collectable(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || "'’-.,!?".IndexOf(c) >= 0;
        }

        static Dictionary<string, Dictionary<char, Glyph>> Boxes
        {
            get
            {
                if (boxes == null) boxes = Load();
                return boxes;
            }
        }

        /// <summary>Have we started copying this box's letters (enough of them to draw most words)?</summary>
        public static bool HasBox(string box)
        {
            lock (gate)
            {
                Dictionary<char, Glyph> atlas;
                return box != null && Boxes.TryGetValue(box, out atlas) && atlas.Count >= 10;
            }
        }

        /// <summary>The learned width (start to next start) of a letter in this box, or NaN if we don't have it.</summary>
        public static double AdvanceOf(string box, char c)
        {
            lock (gate)
            {
                Dictionary<char, Glyph> atlas;
                Glyph g;
                return box != null && Boxes.TryGetValue(box, out atlas) && atlas.TryGetValue(c, out g) ? g.Advance : double.NaN;
            }
        }

        /// <summary>
        /// Do we still need to look at this letter in this app (not copied yet, or its width not settled yet)? Once
        /// every letter is settled we stop asking the app where letters are.
        /// </summary>
        public static bool NeedsLook(string app, char c)
        {
            lock (gate)
                foreach (var kv in Boxes)
                {
                    Glyph g;
                    if (kv.Key.StartsWith(app + "|", StringComparison.Ordinal) && kv.Value.TryGetValue(c, out g) && g.AdvN >= FreezeAfter) return false;
                }
            return true;
        }

        /// <summary>
        /// Copy the letters in <paramref name="chars"/> (their on-screen boxes, from UI Automation) off the screen.
        /// The line's top and height come from the caret, so every letter of a box shares the same baseline.
        /// </summary>
        public static void Harvest(string box, RECT caret, List<KeyValuePair<char, System.Windows.Rect>> chars, int inkColor)
        {
            if (caret.Height < 6 || caret.Height > 200) return;
            // Each letter runs from its own start to the next letter's start: that's its true spacing (the box an
            // app reports around a single letter is padded by about a pixel) and where its picture is cut. Whether a
            // space sits before / after it decides if its soft edges can be copied cleanly this time.
            var use = new List<Seen>();
            for (int i = 0; i + 1 < chars.Count; i++)
            {
                var a = chars[i].Value;
                var b = chars[i + 1].Value;
                if (a.IsEmpty || b.IsEmpty || !Collectable(chars[i].Key)) continue;
                if (Math.Abs(a.Top - caret.Top) > 3 || Math.Abs(b.Top - a.Top) > 2) continue; // another line
                double adv = b.Left - a.Left;
                if (adv < 1 || adv > a.Width + 2 || b.Left > caret.Left) continue;
                use.Add(new Seen
                {
                    C = chars[i].Key, Start = a.Left, Next = b.Left,
                    SpaceBefore = i > 0 && chars[i - 1].Key == ' ',
                    SpaceAfter = chars[i + 1].Key == ' ',
                });
            }
            if (use.Count == 0) return;

            // Letters we already have: add this reading to their spacing average (until it's settled), and see if
            // there's anything left to copy off the screen (a new letter, or soft edges we don't have yet).
            bool capture = false;
            lock (gate)
            {
                Dictionary<char, Glyph> known;
                Boxes.TryGetValue(box, out known);
                bool changed = false;
                foreach (var s in use)
                {
                    Glyph g = null;
                    if (known == null || !known.TryGetValue(s.C, out g)) { capture = true; continue; }
                    double adv = s.Next - s.Start;
                    // A reading far from the rest is a different situation (kerning, a wrapped line): skip it.
                    if (g.AdvN < FreezeAfter && Math.Abs(adv - g.Advance) <= 1.5)
                    {
                        g.AdvSum += adv;
                        g.AdvN++;
                        changed = true;
                    }
                    if ((s.SpaceBefore && g.Left == null) || (s.SpaceAfter && g.Right == null)) capture = true;
                }
                if (changed) SaveSoon();
            }
            if (!capture) return;

            int left = (int)Math.Floor(use.Min(s => s.Start)) - Margin, right = (int)Math.Ceiling(use.Max(s => s.Next)) + Margin;
            int w = right - left, h = caret.Height;
            if (w <= 0 || w > 3000) return;

            int[] px;
            using (var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
            {
                using (var g = System.Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen(left, caret.Top, 0, 0, bmp.Size);
                var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
                px = new int[w * h];
                for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w, w);
                bmp.UnlockBits(data);
            }

            // Background: the most common color on the top and bottom rows (above / below the letters).
            var counts = new Dictionary<int, int>();
            for (int x = 0; x < w; x++)
                foreach (int c in new[] { px[x] & 0xFFFFFF, px[(h - 1) * w + x] & 0xFFFFFF })
                {
                    int n;
                    counts.TryGetValue(c, out n);
                    counts[c] = n + 1;
                }
            int bg = counts.OrderByDescending(kv => kv.Value).First().Key;
            double bgLum = Lum(bg), inkLum;
            if (inkColor >= 0) inkLum = Lum(inkColor);
            else
            {
                inkLum = bgLum;
                foreach (int c in px) if (Math.Abs(Lum(c) - bgLum) > Math.Abs(inkLum - bgLum)) inkLum = Lum(c);
            }
            double range = inkLum - bgLum;
            if (Math.Abs(range) < 60) return; // can't tell letters from background

            // Ink coverage of columns [x0, x1) of the capture (screen x minus `left`), 0-255 per pixel.
            Func<int, int, byte[]> cut = (x0, x1) =>
            {
                int cw = x1 - x0;
                var alpha = new byte[Math.Max(0, cw) * h];
                for (int y = 0; y < h; y++)
                    for (int x = Math.Max(0, x0); x < Math.Min(w, x1); x++)
                    {
                        int c = px[y * w + x];
                        int r = (c >> 16) & 255, gg = (c >> 8) & 255, b = c & 255;
                        // The red spell-check squiggle sits low in the line and is clearly red. (The faint orange and
                        // blue tints on letter edges are the app's smoothing and belong to the letter.)
                        if (y > h * 0.68 && r - Math.Max(gg, b) > 70) continue;
                        double a = (Lum(c) - bgLum) / range;
                        if (a <= 0.02) continue;
                        alpha[y * cw + (x - x0)] = (byte)Math.Round(255 * Math.Min(1, a));
                    }
                return alpha;
            };

            lock (gate)
            {
                Dictionary<char, Glyph> atlas;
                if (!Boxes.TryGetValue(box, out atlas)) Boxes[box] = atlas = new Dictionary<char, Glyph>();
                bool added = false;
                foreach (var s in use)
                {
                    int x0 = (int)Math.Round(s.Start) - left, x1 = (int)Math.Round(s.Next) - left;
                    if (x1 <= x0 || x0 < Margin || x1 + Margin > w) continue;
                    Glyph glyph;
                    if (!atlas.TryGetValue(s.C, out glyph))
                    {
                        var core = cut(x0, x1);
                        // A letter should have some ink (a missed position doesn't count).
                        if (core.Sum(v => (int)v) < 255 * 2) continue;
                        glyph = new Glyph { AdvSum = s.Next - s.Start, AdvN = 1, W = x1 - x0, H = h, Alpha = core };
                        atlas[s.C] = glyph;
                        added = true;
                    }
                    if (glyph.H != h) continue;
                    if (s.SpaceBefore && glyph.Left == null) { glyph.Left = cut(x0 - Margin, x0); added = true; }
                    if (s.SpaceAfter && glyph.Right == null) { glyph.Right = cut(x1, x1 + Margin); added = true; }
                }
                if (added) SaveSoon();
            }
        }

        sealed class Seen
        {
            public char C;
            public double Start, Next;
            public bool SpaceBefore, SpaceAfter;
        }

        /// <summary>
        /// The suggestion drawn with the box's own letters in <paramref name="color"/>, or null if any letter hasn't
        /// been seen in this box yet.
        /// </summary>
        public static BitmapSource Compose(string box, string text, Color color, double scale)
        {
            if (string.IsNullOrEmpty(box) || string.IsNullOrEmpty(text)) return null;
            Glyph[] glyphs;
            lock (gate)
            {
                Dictionary<char, Glyph> atlas;
                if (!Boxes.TryGetValue(box, out atlas)) return null;
                glyphs = new Glyph[text.Length];
                for (int i = 0; i < text.Length; i++)
                    if (!atlas.TryGetValue(text[i], out glyphs[i])) return null;
            }
            int h = glyphs[0].H;
            if (glyphs.Any(g => g.H != h)) return null;
            // The image starts Margin pixels left of where the first letter begins (room for its soft left edge);
            // the caller places it that much left of the caret.
            double total = glyphs.Sum(g => g.Advance);
            int w = Margin + (int)Math.Ceiling(total) + glyphs.Last().W + Margin + 2;
            var alpha = new double[w * h];
            Action<byte[], int, int> paint = (src, ox, cw) =>
            {
                if (src == null) return;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < cw; x++)
                    {
                        int tx = ox + x;
                        if (tx < 0 || tx >= w) continue;
                        double a = src[y * cw + x] / 255.0, b = alpha[y * w + tx];
                        alpha[y * w + tx] = a + b - a * b; // where two letters' soft edges meet, both count
                    }
            };
            double pos = Margin;
            foreach (var g in glyphs)
            {
                int ox = (int)Math.Round(pos);
                paint(g.Alpha, ox, g.W);
                paint(g.Left, ox - Margin, Margin);
                paint(g.Right, ox + g.W, Margin);
                pos += g.Advance;
            }
            // Premultiplied BGRA in the grey color, the letter's coverage as opacity.
            var pixels = new byte[w * h * 4];
            for (int i = 0; i < alpha.Length; i++)
            {
                double a = alpha[i] * (color.A / 255.0);
                pixels[i * 4] = (byte)(color.B * a);
                pixels[i * 4 + 1] = (byte)(color.G * a);
                pixels[i * 4 + 2] = (byte)(color.R * a);
                pixels[i * 4 + 3] = (byte)(255 * a);
            }
            // Screen pixels 1:1: at 125% scaling the image is 125 dpi, so WPF doesn't stretch it (which doubled
            // some pixel columns and broke the letters up).
            var bmp = BitmapSource.Create(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, pixels, w * 4);
            bmp.Freeze();
            return bmp;
        }

        static double Lum(int c)
        {
            return 0.299 * ((c >> 16) & 255) + 0.587 * ((c >> 8) & 255) + 0.114 * (c & 255);
        }

        // ---------- saved between runs ----------

        sealed class GlyphData
        {
            public double A { get; set; } // sum of width readings
            public int N { get; set; }    // number of readings
            public int W { get; set; }
            public int H { get; set; }
            public string P { get; set; } // alpha, base64
            public string L { get; set; } // soft left edge, base64 (null = not copied yet)
            public string R { get; set; } // soft right edge
        }

        static void SaveSoon()
        {
            if (saveTimer == null) saveTimer = new System.Threading.Timer(_ => Save(), null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
            saveTimer.Change(5000, System.Threading.Timeout.Infinite);
        }

        static void Save()
        {
            try
            {
                Dictionary<string, Dictionary<string, GlyphData>> data;
                lock (gate)
                    data = Boxes.ToDictionary(b => b.Key, b => b.Value.ToDictionary(g => g.Key.ToString(),
                        g => new GlyphData { A = g.Value.AdvSum, N = g.Value.AdvN, W = g.Value.W, H = g.Value.H, P = Convert.ToBase64String(g.Value.Alpha),
                            L = g.Value.Left == null ? null : Convert.ToBase64String(g.Value.Left), R = g.Value.Right == null ? null : Convert.ToBase64String(g.Value.Right) }));
                File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(data));
            }
            catch { }
        }

        static Dictionary<string, Dictionary<char, Glyph>> Load()
        {
            var d = new Dictionary<string, Dictionary<char, Glyph>>();
            try
            {
                if (!File.Exists(FilePath)) return d;
                var data = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, GlyphData>>>(File.ReadAllText(FilePath));
                foreach (var b in data)
                {
                    var atlas = new Dictionary<char, Glyph>();
                    foreach (var g in b.Value)
                        if (g.Key.Length == 1)
                            atlas[g.Key[0]] = new Glyph
                            {
                                // Files from 1.11 stored one width reading as A, with no N.
                                AdvSum = g.Value.A, AdvN = g.Value.N > 0 ? g.Value.N : 1,
                                W = g.Value.W, H = g.Value.H, Alpha = Convert.FromBase64String(g.Value.P),
                                Left = g.Value.L == null ? null : Convert.FromBase64String(g.Value.L),
                                Right = g.Value.R == null ? null : Convert.FromBase64String(g.Value.R),
                            };
                    d[b.Key] = atlas;
                }
            }
            catch { }
            return d;
        }
    }
}