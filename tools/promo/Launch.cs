// The launch story (9:16, 45 s), on paper: the beta story's structure and motion (the ສະບາຍດີ opening, the monitor,
// the step captions) drawn in ink on a cream paper with grain and fibres, Noto Serif Lao titles. Everything sits inside
// a phone's safe zone (Facebook / Instagram / TikTok: nothing important in the top 250 px, the bottom 350 px or under
// the right edge's buttons). Every demo shows what the app really gives: the bars are the app's own lists
// (--dev-type), the conversions its own results (--dev-karaoke / --dev-maimuan, 0.38.64).
//
//   dotnet run -c Release --project tools\promo -- launch <out.mp4>
//   dotnet run -c Release --project tools\promo -- launch-frames <prefix> 3 9.5        stills at those seconds
//
// All the words are in the COPY block below: change them there.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static partial class Promo
{
    // ---------------- COPY ----------------
    // 1. karaoke → Lao: ລາບ, then a whole sentence
    const string KaraChip = "KARAOKE → ລາວ";
    const string LarbTitle = "ພິມ karaoke ໄດ້ພາສາລາວ", LarbSub = "Type Lao with English letters";
    const string CtxTitle = "ມັນເຂົ້າໃຈທັງປະໂຫຍກ", CtxSub = "It reads the whole sentence, not just the word";
    const string LarbChat = "ມື້ນີ້ກິນຫຍັງດີ?";
    static readonly Step[] KaraSteps = { new Step(0.45, "ພິມຕາມສຽງ: larb"), new Step(1.75, "ກົດ ↑ ແລ້ວ Space"), new Step(2.35, "✓ ລາບ!", true),
        new Step(5.5, "khuen ຢ່າງດຽວ = ຂຶ້ນ"), new Step(6.3, "khuen nee = ຄືນນີ້"), new Step(7.2, "warng = ຫວ່າງ ບໍ່ແມ່ນ ວາງ"),
        new Step(8.45, "✓ ເລືອກຕາມຄວາມໝາຍ", true) };
    // 2. the Lao keyboard: words found for you
    const string LaoChip = "ແປ້ນພິມລາວ", LaoTitle = "ບໍ່ຕ້ອງຊອກຄຳໃຫ້ຍາກ", LaoSub = "Lao words suggested as you type";
    const string LaoChat = "ຢາກໄປທ່ຽວໃສ?";
    static readonly Step[] LaoSteps = { new Step(0.45, "ພິມພຽງ 4 ຕົວ: ປະເທ"), new Step(2.0, "ເລືອກຄຳດ້ວຍ ↑ → Space"), new Step(2.95, "✓ ພິມ 4 ຕົວ ໄດ້ 8 ຕົວ", true),
        new Step(3.75, "ຄຳສີເທົາ ຄືຄຳທີ່ມັນເດົາ"), new Step(4.85, "ກົດ → ເພື່ອຕື່ມຄຳໃຫ້ເຕັມ"), new Step(5.95, "✓ ຂອບໃຈຫຼາຍ", true),
        new Step(6.45, "↑ ↑ ເລືອກໄມ້ເອກ ໄມ້ໂທ"), new Step(7.9, "✓ ບໍ → ບໍ່", true),
        new Step(8.45, "ກົດ Shift ຄ້າງ: ຕົວເລກ ແລະ ເຄື່ອງໝາຍ"), new Step(9.75, "✓ ↑ ເທື່ອດຽວ ໄດ້ເລກ 1", true) };
    // 3. ໄ / ໃ, then spelling
    const string MaiChip = "ໄ ຫຼື ໃ ?", MaiTitle = "ໄ ຫຼື ໃ? ມັນແກ້ໃຫ້ທັນທີ", MaiSub = "Mixed up ໄ and ໃ? Fixed the moment you type the word";
    const string SpellChip = "ແກ້ຄຳຜິດ", SpellTitle = "ຂຽນຜິດ? ມັນບອກຄຳທີ່ຖືກ", SpellSub = "Lao spelling fixes, offered as you type";
    const string MaiChat = "ສົ່ງເອກະສານໃຫ້ແລ້ວເດີ້";
    static readonly Step[] MaiSteps = { new Step(0.4, "ພິມ ໄຈ ຜິດ ກໍບໍ່ເປັນຫຍັງ"), new Step(1.7, "✓ ໄຈ → ໃຈ ທັນທີ", true),
        new Step(2.6, "ພິມ ໃປ ຜິດ ກໍແກ້ໃຫ້"), new Step(4.15, "✓ ໃປ → ໄປ ທັນທີ", true),
        new Step(5.45, "ພິມ ຜູ່ໃຫຍ່ (ຜິດ)"), new Step(6.2, "ມັນສະເໜີຄຳທີ່ຖືກ"), new Step(7.3, "✓ ຜູ່ໃຫຍ່ → ຜູ້ໃຫຍ່", true) };
    // 4. the bento
    const string MoreTitle = "ແລະ ອີກຫຼາຍຢ່າງ", MoreSub = "And much more";
    const string TileWrongKb = "ລືມປ່ຽນແປ້ນພິມ?", TileWrongKbSub = "English typed on the Lao keyboard, fixed";
    const string TileRepeat = "ໄມ້ຍົກ ງ່າຍໆ", TileRepeatSub = "Type 2 for ໆ";
    const string TileLangs = "ພາສາອັງກິດ ແລະ ໄທ ນຳ", TileLangsSub = "Suggestions in English and Thai too";
    const string TilePrivate = "ຂໍ້ມູນຢູ່ໃນເຄື່ອງທ່ານ", TilePrivateSub = "Nothing you type leaves your PC";
    const string TileApps = "ໃຊ້ໄດ້ທຸກແອັບ", TileAppsSub = "Works wherever you type";
    static readonly string[] AppNames = { "Messenger", "WhatsApp", "Facebook", "Chrome", "Word", "Notion", "Telegram", "Excel", "Gmail", "LINE" };
    const string TileFree = "ຟຣີ", TileFreeLine = "ທົດລອງໃຊ້ Beta ຟຣີ", TileFreeSub = "Free beta for Windows";
    // 5. coming soon
    const string SoonBig = "ກຳລັງມາ", SoonEn = "Coming soon";
    const string SoonPhones = "ຄີບອດ ຄໍານໍາ ສຳລັບ iOS ແລະ Android", SoonMac = "ເວີຊັນ Mac ຈະມາໄວໆນີ້";
    // 6. the end
    const string EndFree = "ຟຣີ · ສຳລັບ Windows 10 / 11";
    const string EndGet = "ດາວໂຫຼດຟຣີໄດ້ແລ້ວ";
    const string EndHelp = "ມາຊ່ວຍທົດລອງ Beta";
    const string EndJoin = "ແລະ ມາຮ່ວມກັນປ່ຽນການພິມພາສາລາວ";

    // ---------------- paper and ink ----------------
    static readonly SolidColorBrush PInk = Br(0x2A231A), PMuted = Br(0x7B6F5E), PBrass = Br(0x9A7536),
        PGreen = Br(0x2F7A4C), PaperBase = Br(0xF1EADB), Card = Br(0xFBF7EE);

    // ---------------- film ----------------
    const int LFps = 60;
    const double LLen = 43.2;
    // when each part starts: hello, karaoke (ລາບ + a sentence), the Lao keyboard, ໄ/ໃ + spelling, bento, soon, end
    static readonly double[] Cut = { 0, 3.4, 12.8, 23.0, 31.2, 37.6, 40.2 };
    const double Leave = 0.5; // a part fades out over this, while the next one rises in
    static FontFamily Serif;

    static bool LaunchMain(string[] args)
    {
        if (args.Length < 2 || (args[0] != "launch" && args[0] != "launch-frames")) return false;
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        if (!File.Exists(Path.Combine(root, "source", "PredictiveText.csproj"))) root = Directory.GetCurrentDirectory();
        Serif = new FontFamily(new Uri(Path.Combine(root, "source", "Ui", "fonts") + "\\"), "./#Noto Serif Lao, Georgia");
        BuildConfetti();
        if (args[0] == "launch-frames")
        {
            for (int i = 2; i < args.Length; i++)
            {
                double t = double.Parse(args[i], CultureInfo.InvariantCulture);
                Save(Render(W, H, dc => Film(dc, t)), args[1] + "-" + args[i] + ".png");
            }
            return true;
        }
        string ffmpeg = File.Exists(@"C:\FFmpeg\bin\ffmpeg.exe") ? @"C:\FFmpeg\bin\ffmpeg.exe" : "ffmpeg";
        var psi = new ProcessStartInfo(ffmpeg, "-y -loglevel error -f rawvideo -pix_fmt bgra -s " + W + "x" + H + " -r " + LFps +
            " -i - -c:v libx264 -preset slow -crf 16 -pix_fmt yuv420p -profile:v high -movflags +faststart \"" + args[1] + "\"")
        { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
        var buf = new byte[W * H * 4];
        var clock = Stopwatch.StartNew();
        using (var p = Process.Start(psi))
        {
            var input = p.StandardInput.BaseStream;
            int frames = (int)(LLen * LFps);
            for (int i = 0; i < frames; i++)
            {
                Render(W, H, dc => Film(dc, (double)i / LFps)).CopyPixels(buf, W * 4, 0);
                input.Write(buf, 0, buf.Length);
                if (i % 600 == 0) Console.WriteLine("frame " + i + "/" + frames + " (" + clock.Elapsed.TotalSeconds.ToString("0") + " s)");
            }
            input.Close();
            p.WaitForExit();
        }
        Console.WriteLine(args[1]);
        return true;
    }

    static void Film(DrawingContext dc, double t)
    {
        Paper(dc, new Rect(0, 0, W, H));
        Part(dc, t, Cut[0], Cut[1], u => PaperHello(dc, u));
        Part(dc, t, Cut[1], Cut[2], u => KaraPart(dc, u, t));
        Part(dc, t, Cut[2], Cut[3], u => LaoKbPart(dc, u, t));
        Part(dc, t, Cut[3], Cut[4], u => MaiPart(dc, u, t));
        Part(dc, t, Cut[4], Cut[5], u => BentoPart(dc, u, t));
        Part(dc, t, Cut[5], Cut[6], u => SoonPart(dc, u, t));
        Part(dc, t, Cut[6], LLen + 1, u => EndPart(dc, u));
    }

    /// <summary>
    /// A part: its pieces rise in one after another (In); at its end it drifts up a little while it fades out, eased
    /// both ways, as the next part's pieces rise in under it.
    /// </summary>
    static void Part(DrawingContext dc, double t, double from, double to, Action<double> draw)
    {
        if (t < from || t > to + Leave) return;
        double k = Smooth((t - to) / Leave);
        dc.PushOpacity(1 - k);
        dc.PushTransform(new TranslateTransform(0, -36 * k));
        draw(t - from);
        dc.Pop(); dc.Pop();
    }

    // ---------------- paper ----------------

    static ImageBrush grain;
    static RadialGradientBrush vignette;

    /// <summary>Fine grain, soft blotches and a few fibres, tiled over the paper colour.</summary>
    static ImageBrush Grain()
    {
        if (grain != null) return grain;
        const int N = 512, G = 16;
        var rnd = new Random(7);
        var lf = new double[G, G];
        for (int y = 0; y < G; y++) for (int x = 0; x < G; x++) lf[y, x] = rnd.NextDouble() - 0.5;
        var px = new byte[N * N * 4];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                double gx = x * (double)G / N, gy = y * (double)G / N;
                int x0 = (int)gx, y0 = (int)gy, x1 = (x0 + 1) % G, y1 = (y0 + 1) % G;
                double fx = Smooth(gx - x0), fy = Smooth(gy - y0);
                double blotch = (lf[y0, x0] * (1 - fx) + lf[y0, x1] * fx) * (1 - fy) + (lf[y1, x0] * (1 - fx) + lf[y1, x1] * fx) * fy;
                double n = blotch * 14 + (rnd.NextDouble() - 0.5) * 18;
                int i = (y * N + x) * 4;
                byte a = (byte)Math.Min(255, Math.Abs(n) * 2.2);
                if (n > 0) { px[i] = (byte)(0x30 * a / 255); px[i + 1] = (byte)(0x44 * a / 255); px[i + 2] = (byte)(0x5A * a / 255); }
                else { px[i] = a; px[i + 1] = a; px[i + 2] = a; }
                px[i + 3] = a;
            }
        var noise = BitmapSource.Create(N, N, 96, 96, PixelFormats.Pbgra32, null, px, N * 4);
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            d.DrawImage(noise, new Rect(0, 0, N, N));
            var fibre = new Pen(Br(0x5A4430, 0x16), 0.8);
            for (int k = 0; k < 70; k++)
            {
                var a = new Point(rnd.NextDouble() * N, rnd.NextDouble() * N);
                double ang = rnd.NextDouble() * Math.PI * 2, len = 10 + rnd.NextDouble() * 40;
                var b = new Point(a.X + Math.Cos(ang) * len, a.Y + Math.Sin(ang) * len);
                var c = new Point((a.X + b.X) / 2 + (rnd.NextDouble() - 0.5) * 12, (a.Y + b.Y) / 2 + (rnd.NextDouble() - 0.5) * 12);
                var g = new StreamGeometry();
                using (var s = g.Open()) { s.BeginFigure(a, false, false); s.QuadraticBezierTo(c, b, true, true); }
                g.Freeze();
                d.DrawGeometry(null, fibre, g);
            }
        }
        var bmp = new RenderTargetBitmap(N, N, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        grain = new ImageBrush(bmp) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, N, N), Opacity = 0.6 };
        grain.Freeze();
        return grain;
    }

    static ImageBrush texture;

    /// <summary>
    /// The background: Frank's paper texture (promo\paper-texture.png), turned upright for 9:16 and scaled to fill
    /// the frame. Falls back to the drawn paper if the picture is missing.
    /// </summary>
    static void Paper(DrawingContext dc, Rect r)
    {
        if (texture == null)
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            if (!File.Exists(Path.Combine(root, "source", "PredictiveText.csproj"))) root = Directory.GetCurrentDirectory();
            string file = Path.Combine(root, "promo", "paper-texture.png");
            if (File.Exists(file))
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.UriSource = new Uri(file);
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.EndInit();
                BitmapSource src = img;
                if (src.PixelWidth > src.PixelHeight) src = new TransformedBitmap(src, new RotateTransform(90)); // landscape picture, portrait film
                src.Freeze();
                texture = new ImageBrush(src) { Stretch = Stretch.UniformToFill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, W, H) };
                texture.Freeze();
            }
        }
        if (texture != null) { dc.DrawRectangle(texture, null, r); return; }
        dc.DrawRectangle(PaperBase, null, r);
        dc.DrawRectangle(Grain(), null, r);
    }

    /// <summary>A soft shadow on the paper under something (layers of warm brown).</summary>
    static void PaperShadow(DrawingContext dc, Rect r, double radius, int layers = 4, byte alpha = 0x12)
    {
        for (int i = 0; i < layers; i++)
            dc.DrawRoundedRectangle(Br(0x4A3A22, alpha), null, new Rect(r.X - i * 3, r.Y + 6 + i * 8, r.Width + i * 6, r.Height + i * 3), radius + i * 3, radius + i * 3);
    }

    // ---------------- type on paper ----------------

    static void PaperChip(DrawingContext dc, string s, double cx, double y, double size = 28)
    {
        var ft = Fmt(s, size, PBrass, FontWeights.SemiBold);
        double w = ft.Width + 44, h = ft.Height + 14;
        dc.DrawRoundedRectangle(Br(0x9A7536, 0x14), new Pen(Br(0x9A7536, 0x80), 1.6), new Rect(cx - w / 2, y, w, h), h / 2, h / 2);
        dc.DrawText(ft, new Point(cx - ft.Width / 2, y + 7));
    }

    static void PaperCenter(DrawingContext dc, string s, double size, Brush b, FontWeight w, double y, FontFamily f = null)
    {
        var ft = Fmt(s, size, b, w, f, 900, TextAlignment.Center);
        dc.DrawText(ft, new Point((W - 900) / 2.0, y));
    }

    /// <summary>The part's chip, title (Noto Serif Lao, ink) and English line. Returns the bottom.</summary>
    static double SerifTitle(DrawingContext dc, double u, string chip, string title, string sub, double top = 268)
    {
        In(dc, u, 0.0, () => PaperChip(dc, chip, W / 2.0, top));
        var ft = Fmt(title, 68, PInk, FontWeights.Normal, Serif, 900, TextAlignment.Center);
        In(dc, u, 0.1, () => dc.DrawText(ft, new Point((W - 900) / 2.0, top + 72)));
        double y = top + 72 + ft.Height + 6;
        var st = Fmt(sub, 32, PMuted, FontWeights.Normal, null, 900, TextAlignment.Center);
        In(dc, u, 0.2, () => dc.DrawText(st, new Point((W - 900) / 2.0, y)));
        return y + st.Height;
    }

    /// <summary>The step caption under the screen, as a paper tag: the step before fades up, the new one rises in.</summary>
    static void PaperCaption(DrawingContext dc, double v, Step[] steps)
    {
        Step cur = null, prev = null;
        foreach (var s in steps) if (v >= s.At) { prev = cur; cur = s; }
        if (cur == null) return;
        // the old tag lifts away quickly, then the new one rises in: never two texts on top of each other
        double dt = v - cur.At, p = Expo((dt - 0.12) / 0.45);
        if (prev != null && dt < 0.2) DrawTag(dc, prev, 1 - Smooth(dt / 0.16), -16 * Smooth(dt / 0.16));
        DrawTag(dc, cur, Smooth((dt - 0.12) / 0.28), 16 * (1 - p));
    }

    static void DrawTag(DrawingContext dc, Step s, double o, double dy)
    {
        if (o <= 0) return;
        var ft = Fmt(s.Text, 38, s.Done ? PGreen : PInk, FontWeights.SemiBold);
        double w = ft.Width + 64, h = ft.Height + 24, x = (W - w) / 2;
        dc.PushOpacity(o);
        dc.PushTransform(new TranslateTransform(0, dy));
        PaperShadow(dc, new Rect(x, CapY, w, h), h / 2, 3, 0x10);
        dc.DrawRoundedRectangle(s.Done ? Br(0xE6F0E4) : Card, new Pen(s.Done ? Br(0x2F7A4C, 0x70) : Br(0x2A231A, 0x26), 1.6), new Rect(x, CapY, w, h), h / 2, h / 2);
        dc.DrawText(ft, new Point(x + 32, CapY + 12));
        dc.Pop(); dc.Pop();
    }

    /// <summary>The monitor laid on the paper: a soft warm shadow first, then the desktop.</summary>
    static Rect DeskOnPaper(DrawingContext dc, string received, string inputLang)
    {
        PaperShadow(dc, new Rect(Scr.X - 18, Scr.Y - 6, Scr.Width + 36, Scr.Height + 30), 30, 5, 0x10);
        return Desktop(dc, received, inputLang);
    }

    // ---------------- 0. ສະບາຍດີ ----------------

    /// <summary>The beta story's opening, in ink: ສະບາຍດີ written in brass ink, then filled dark.</summary>
    static void PaperHello(DrawingContext dc, double u)
    {
        double scale = 0.94 + 0.06 * Out(u / 2.4);
        dc.PushTransform(new ScaleTransform(scale, scale, W / 2.0, 840));
        double draw = Smooth(u / 1.9);
        var pen = new Pen(PBrass, 3.5) { LineJoin = PenLineJoin.Round, DashCap = PenLineCap.Round, DashStyle = new DashStyle(new[] { helloDash, helloDash }, helloDash * (1 - draw)) };
        dc.PushOpacity(Smooth((u - 1.3) / 1.0));
        dc.DrawGeometry(PInk, null, hello);
        dc.Pop();
        dc.PushOpacity(1 - Smooth((u - 2.0) / 0.7));
        dc.DrawGeometry(null, pen, hello);
        dc.Pop();
        dc.Pop();
        In(dc, u, 1.9, () => PaperCenter(dc, Name, 46, PMuted, FontWeights.Normal, 1080));
        In(dc, u, 2.15, () => Badge(dc, Version, W / 2.0, 1170, 28));
        In(dc, u, 2.35, () => PaperChip(dc, ForPc, W / 2.0, 1250, 30));
    }

    // ---------------- shared pieces for the demos ----------------

    /// <summary>The chip; with <paramref name="leaveAt"/> it lifts away then (another chip comes next).</summary>
    static void ChipAt(DrawingContext dc, double u, string chip, double leaveAt = double.NaN, double top = 268)
    {
        double k = double.IsNaN(leaveAt) ? 0 : Smooth((u - leaveAt) / 0.3);
        if (k >= 1) return;
        dc.PushOpacity(1 - k);
        dc.PushTransform(new TranslateTransform(0, -14 * k));
        In(dc, u, 0.0, () => PaperChip(dc, chip, W / 2.0, top));
        dc.Pop(); dc.Pop();
    }

    /// <summary>The title (Noto Serif Lao) and English line under the chip; with <paramref name="leaveAt"/> they lift away then.</summary>
    static void TitleLines(DrawingContext dc, double u, string title, string sub, double leaveAt = double.NaN, double top = 268)
    {
        double k = double.IsNaN(leaveAt) ? 0 : Smooth((u - leaveAt) / 0.3);
        if (k >= 1 || u < 0) return;
        dc.PushOpacity(1 - k);
        dc.PushTransform(new TranslateTransform(0, -18 * k));
        var ft = Fmt(title, 68, PInk, FontWeights.Normal, Serif, 900, TextAlignment.Center);
        In(dc, u, 0.1, () => dc.DrawText(ft, new Point((W - 900) / 2.0, top + 72)));
        double y = top + 72 + ft.Height + 6;
        var st = Fmt(sub, 32, PMuted, FontWeights.Normal, null, 900, TextAlignment.Center);
        In(dc, u, 0.2, () => dc.DrawText(st, new Point((W - 900) / 2.0, y)));
        dc.Pop(); dc.Pop();
    }

    /// <summary>Lao typed one letter (with its marks) at a time.</summary>
    static string TypedG(string s, double u, double start, double per)
    {
        if (u < start) return "";
        int[] g = StringInfo.ParseCombiningCharacters(s);
        int n = Math.Min(g.Length, (int)((u - start) / per) + 1);
        return n >= g.Length ? s : s.Substring(0, g[n]);
    }

    /// <summary>A message just sent: rises from the message box into the chat, on the right.</summary>
    static void Sent(DrawingContext dc, string text, double since)
    {
        if (since < 0) return;
        double k = Expo(since / 0.55);
        var ft = Fmt(text, 30, Ink, FontWeights.Normal);
        double right = Scr.Right - 46 - 26, y = Scr.Y + 30 + 150;
        var r = new Rect(right - ft.Width - 44, y, ft.Width + 44, ft.Height + 24);
        dc.PushOpacity(Smooth(since / 0.3));
        dc.PushTransform(new TranslateTransform(0, 150 * (1 - k)));
        dc.DrawRoundedRectangle(Br(0x5C4C2C), null, r, 22, 22);
        dc.DrawText(ft, new Point(r.X + 22, r.Y + 12));
        dc.Pop(); dc.Pop();
    }

    /// <summary>The grey completion after the caret (the app's ghost text).</summary>
    static void Ghost(DrawingContext dc, Rect box, double x, string s, double since)
    {
        if (since < 0 || double.IsNaN(x)) return;
        var g = Fmt(s, 40, Br(0xA9A193, 0xA8), FontWeights.Normal);
        dc.PushOpacity(Expo(since / 0.25));
        dc.DrawText(g, new Point(x + 8, BaseY(box) - g.Baseline));
        dc.Pop();
    }

    sealed class Row
    {
        public string[] Cells; public int Sel; public bool Grid; public double Size;
        public Row(int sel, bool grid, double size, params string[] cells) { Sel = sel; Grid = grid; Size = size; Cells = cells; }
    }

    /// <summary>
    /// The suggestion box with rows (the tone marks above the words, or the symbols grid), in the bar's look: the
    /// picked cell lit with the brass mark. A fix ("ຜູ່ → ຜູ້") is written in brass. Bottom edge at <paramref name="bottom"/>.
    /// </summary>
    static void SuggestBox(DrawingContext dc, double x, double bottom, Row[] rows, double opacity, double topOpen = 1, double maxRight = 0)
    {
        if (opacity <= 0 || rows.Length == 0) return;
        var widths = new double[rows.Length][];
        var fts = new FormattedText[rows.Length][];
        var heights = new double[rows.Length];
        double boxW = 0, boxH = 0;
        for (int r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            double pad = row.Size * (row.Grid ? 0.5 : 0.62), maxW = 0, sum = 0;
            fts[r] = new FormattedText[row.Cells.Length];
            widths[r] = new double[row.Cells.Length];
            for (int c = 0; c < row.Cells.Length; c++)
            {
                fts[r][c] = Fmt(row.Cells[c], row.Size, row.Cells[c].Contains("→") ? Brass : Ink, FontWeights.Normal);
                maxW = Math.Max(maxW, fts[r][c].Width);
            }
            for (int c = 0; c < row.Cells.Length; c++)
            {
                widths[r][c] = row.Grid ? Math.Max(row.Size * 1.8, maxW + 2 * pad) : fts[r][c].Width + 2 * pad;
                sum += widths[r][c];
            }
            boxW = Math.Max(boxW, sum + 24);
            heights[r] = row.Size * (row.Grid ? 1.7 : 1.95) * (r == 0 && rows.Length > 1 ? topOpen : 1);
            boxH += heights[r];
        }
        boxH += 16;
        // a grid row (the tone marks) spans the whole box in equal cells, over the words, as in the app
        for (int r = 0; r < rows.Length; r++)
            if (rows[r].Grid && rows.Length > 1)
            {
                double cw = (boxW - 24) / rows[r].Cells.Length;
                for (int c = 0; c < rows[r].Cells.Length; c++) widths[r][c] = cw;
            }
        if (maxRight > 0 && x + boxW > maxRight) x = maxRight - boxW;
        double y = bottom - boxH;
        dc.PushOpacity(opacity);
        dc.PushTransform(new TranslateTransform(0, 16 * (1 - opacity)));
        dc.DrawRoundedRectangle(Br(0x000000, 0x55), null, new Rect(x + 4, y + 18, boxW, boxH), 26, 26);
        dc.DrawRoundedRectangle(Br(0x26231E), new Pen(Br(0xFFFFFF, 0x1E), 2), new Rect(x, y, boxW, boxH), 26, 26);
        dc.PushClip(new RectangleGeometry(new Rect(x, y, boxW, boxH), 26, 26));
        double ry = y + 8;
        var hair = new Pen(Br(0xFFFFFF, 0x16), 1.2);
        for (int r = 0; r < rows.Length; r++)
        {
            var row = rows[r];
            double rh = heights[r], cx = x + 12;
            if (r > 0) dc.DrawLine(hair, new Point(x + 14, ry), new Point(x + boxW - 14, ry));
            dc.PushOpacity(r == 0 && rows.Length > 1 ? topOpen : 1);
            for (int c = 0; c < row.Cells.Length; c++)
            {
                double cw = widths[r][c];
                if (c == row.Sel)
                {
                    dc.DrawRoundedRectangle(Br(0x3D3931), null, new Rect(cx, ry + 3, cw, Math.Max(0, rh - 6)), 16, 16);
                    double mw = row.Grid ? 26 : 44;
                    dc.DrawRoundedRectangle(Brass, null, new Rect(cx + cw / 2 - mw / 2, ry + rh - 10, mw, 4.5), 2.25, 2.25);
                }
                if (row.Grid && c > 0) dc.DrawLine(hair, new Point(cx, ry + 8), new Point(cx, ry + rh - 8));
                var ft = fts[r][c];
                dc.DrawText(ft, new Point(cx + (cw - ft.Width) / 2, ry + (rh - ft.Height) / 2));
                cx += cw;
            }
            dc.Pop();
            ry += rh;
        }
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    /// <summary>How visible a phase of a part is: in over 0.2 s from <paramref name="from"/>, out over 0.2 s before <paramref name="to"/>.</summary>
    static double Phase(double u, double from, double to)
    {
        return (from <= 0 ? 1 : Smooth((u - from) / 0.2)) * (1 - Smooth((u - (to - 0.2)) / 0.2));
    }

    // ---------------- 1. karaoke → Lao ----------------

    sealed class Bit { public double Ang, Speed, Spin, W, H, Delay, Drift; public SolidColorBrush Fill; }
    static readonly List<Bit> confetti = new List<Bit>();

    /// <summary>Confetti in the flag's red and blue, with brass, gold and a herb green: all clear on paper.</summary>
    static void BuildConfetti()
    {
        if (confetti.Count > 0) return;
        var rnd = new Random(11);
        SolidColorBrush[] cols = { Br(0xCE1126), Br(0x2E5BD8), Br(0x002868), Br(0xC9AE73), Br(0x9A7536), Br(0x4E9A57), Br(0xCE1126) };
        for (int i = 0; i < 90; i++)
            confetti.Add(new Bit
            {
                Ang = -Math.PI / 2 + (rnd.NextDouble() - 0.5) * 2.3,
                Speed = 700 + rnd.NextDouble() * 900,
                Spin = (rnd.NextDouble() - 0.5) * 18,
                W = 9 + rnd.NextDouble() * 9,
                H = 14 + rnd.NextDouble() * 14,
                Delay = rnd.NextDouble() * 0.12,
                Drift = (rnd.NextDouble() - 0.5) * 120,
                Fill = cols[rnd.Next(cols.Length)],
            });
    }

    static void Confetti(DrawingContext dc, Point from, double since)
    {
        foreach (var b in confetti)
        {
            double s = since - b.Delay;
            if (s <= 0 || s > 2.4) continue;
            double drag = 1 - Math.Exp(-2.6 * s);
            double x = from.X + Math.Cos(b.Ang) * b.Speed / 2.6 * drag + b.Drift * s + 18 * Math.Sin(s * 7 + b.Spin);
            double y = from.Y + Math.Sin(b.Ang) * b.Speed / 2.6 * drag + 240 * s * s;
            double o = 1 - Smooth((s - 1.6) / 0.8);
            dc.PushOpacity(o);
            dc.PushTransform(new TranslateTransform(x, y));
            dc.PushTransform(new RotateTransform(b.Spin * 40 * s));
            dc.PushTransform(new ScaleTransform(Math.Cos(s * b.Spin), 1));
            dc.DrawRoundedRectangle(b.Fill, null, new Rect(-b.W / 2, -b.H / 2, b.W, b.H), 2.5, 2.5);
            dc.Pop(); dc.Pop(); dc.Pop(); dc.Pop();
        }
    }

    /// <summary>
    /// larb → ລາບ (a sticker and confetti), sent; then in the same chat a whole sentence:
    /// khuen nee jao warng br → ຄືນນີ້ເຈົ້າຫວ່າງບໍ່ (ຂຶ້ນ becomes ຄືນນີ້, ວາງ becomes ຫວ່າງ). Bars: the app's own lists.
    /// </summary>
    static void KaraPart(DrawingContext dc, double u, double t)
    {
        ChipAt(dc, u, KaraChip);
        TitleLines(dc, u, LarbTitle, LarbSub, 5.05);
        TitleLines(dc, u - 5.3, CtxTitle, CtxSub);
        const string first = "larb", sent = "ລາບ";
        const double type0 = 0.9, per = 0.14, up = 1.85, space = 2.35, burst = 2.5, send = 4.95;
        const string ctx = "khuen nee jao warng br", ctxLao = "ຄືນນີ້ເຈົ້າຫວ່າງບໍ່";
        const double type3 = 5.5, per3 = 0.088, up3 = 7.8, space3 = 8.15;
        Point burstAt = new Point();
        In(dc, u, 0.2, () =>
        {
            PushZoom(dc, Zoom(u, 0.9, 3.0, 5.5, 9.0));
            var box = DeskOnPaper(dc, LarbChat, "ENG");
            double tx = box.X + 34, by = BaseY(box), end;
            Sent(dc, sent, u - send);
            if (u < space) end = BoxText(dc, box, Typed(first, u, type0, per), Ink);
            else if (u < send) end = SwapText(dc, first, "ລາບ", tx, by, 40, Ink, C01((u - space) / 0.45));
            else if (u < space3) end = BoxText(dc, box, Typed(ctx, u, type3, per3), Ink);
            else end = SwapText(dc, ctx, ctxLao, tx, by, 40, Ink, C01((u - space3) / 0.45));
            bool typing = (u > type0 && u < type0 + per * 4) || (u > type3 && u < type3 + per3 * ctx.Length);
            Caret(dc, end, box.Y + 20, 44, t, typing);
            if (u < send) Done(dc, box, u - (space + 0.4));
            else if (u > space3) Done(dc, box, u - (space3 + 0.4));
            // lar → ຫຼ້າ ຫຼານ ລ້າງ ລາບ, larb → ລາບ ຫຼາບ ລັບ
            int n = Typed(first, u, type0, per).Length;
            double bo = u < space ? (n >= 3 ? Expo((u - (type0 + per * 2)) / 0.15) : 0) : 1 - C01((u - space) / 0.12);
            if (n >= 3) Bar(dc, box.X + 10, box.Y - 12, n >= 4 ? new[] { "ລາບ", "ຫຼາບ", "ລັບ" } : new[] { "ຫຼ້າ", "ຫຼານ", "ລ້າງ", "ລາບ" }, u >= up ? 0 : -1, 32, bo, false, true);
            // the sentence: khuen → ຂຶ້ນ ... warng → ຫວ່າງ
            string now = Typed(ctx, u, type3, per3);
            string[] steps = { "khuen", "khuen nee", "khuen nee jao", "khuen nee jao warng", ctx };
            string[][] bars = {
                new[] { "ຂຶ້ນ", "ຄືນ", "ຄື້ນ" },
                new[] { "ຄືນນີ້", "ນີ້", "ໜີ" },
                new[] { "ຄືນນີ້ເຈົ້າ", "ເຈົ້າ", "ຈະ" },
                new[] { "ຄືນນີ້ເຈົ້າຫວ່າງ", "ຫວ່າງ", "ວາງ" },
                new[] { "ຄືນນີ້ເຈົ້າຫວ່າງບໍ່", "ບໍ່", "ບອກ" } };
            int at = -1;
            for (int i = 0; i < steps.Length; i++) if (now.Length >= steps[i].Length) at = i;
            double bo3 = at < 0 ? 0 : u < space3 ? Expo((u - (type3 + per3 * 5)) / 0.15) : 1 - C01((u - space3) / 0.12);
            if (at >= 0) Bar(dc, box.X + 10, box.Y - 12, bars[at], u >= up3 ? 0 : -1, 32, bo3, false, true, Scr.Right - 14);
            burstAt = new Point(tx + 40, box.Y + 10);
            dc.Pop(); // the screen clip
            if (u > burst) Confetti(dc, burstAt, u - burst);
            dc.Pop(); // the zoom
        });
        PaperCaption(dc, u, KaraSteps);

        // ລາບ, big: a paper card pops up over the screen like a sticker (a little tilt that settles), a brass ring
        // spreads from it, then it drops back down into the message box
        double k = u - (burst + 0.05);
        if (k > 0 && k < 2.4)
        {
            double pop = Back(k / 0.6), leave = Smooth((k - 1.85) / 0.5);
            double s = (0.6 + 0.4 * pop) * (1 - 0.55 * leave);
            var c = new Point(W / 2.0, 870 + 230 * leave);
            dc.PushOpacity(Smooth(k / 0.18) * (1 - leave));
            double ring = Out(k / 1.1);
            if (ring < 1)
            {
                dc.PushOpacity(0.8 * (1 - ring));
                dc.DrawEllipse(null, new Pen(PBrass, 4), c, 220 + 260 * ring, 220 + 260 * ring);
                dc.Pop();
            }
            dc.PushTransform(new ScaleTransform(s, s, c.X, c.Y));
            dc.PushTransform(new RotateTransform(-4 * (1 - Out(k / 0.8)) - 2, c.X, c.Y));
            var big = Fmt("ລາບ", 230, PInk, FontWeights.Normal, Serif);
            var card = new Rect(c.X - big.Width / 2 - 70, c.Y - 150, big.Width + 140, 300);
            PaperShadow(dc, card, 36, 6, 0x1A);
            dc.DrawRoundedRectangle(Card, new Pen(Br(0x2A231A, 0x22), 1.5), card, 36, 36);
            dc.PushClip(new RectangleGeometry(card, 36, 36));
            dc.DrawRectangle(Grain(), null, card);
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(Br(0x9A7536, 0x60), 2), new Rect(card.X + 14, card.Y + 14, card.Width - 28, card.Height - 28), 26, 26);
            dc.DrawText(big, new Point(c.X - big.Width / 2, c.Y - big.Height / 2 - 18));
            dc.Pop(); dc.Pop();
            dc.Pop();
        }
    }

    // ---------------- 2. the Lao keyboard ----------------

    /// <summary>
    /// Typing with the Lao keyboard (all from the app's own lists): ປະເທ → pick ປະເທດລາວ; ຂອບ + grey ໃຈ, → , grey ຫຼາຍ, →;
    /// then quickly the tone marks (↑ ↑ on ບໍ) and Shift's numbers (one ↑ = 1).
    /// </summary>
    static void LaoKbPart(DrawingContext dc, double u, double t)
    {
        SerifTitle(dc, u, LaoChip, LaoTitle, LaoSub);
        In(dc, u, 0.2, () =>
        {
            PushZoom(dc, Zoom(u, 0.6, 9.9));
            var box = DeskOnPaper(dc, LaoChat, "ລາວ");
            double tx = box.X + 34, by = BaseY(box), end = double.NaN;
            bool typing = false;
            if (u < 3.45)
            {
                // 1. four letters, a whole word: ປ → ປະເທດ ປີໃໝ່ ປັດຈຸບັນ … ປະເທ → ປະເທດ ປະເທດຊາດ ປະເທດລາວ
                const double t0 = 0.8, per = 0.24, up = 2.0, r1 = 2.3, r2 = 2.55, space = 2.85;
                dc.PushOpacity(Phase(u, 0, 3.45));
                string now = TypedG("ປະເທ", u, t0, per);
                end = u < space ? BoxText(dc, box, now, Ink) : SwapText(dc, "ປະເທ", "ປະເທດລາວ", tx, by, 40, Ink, C01((u - space) / 0.45));
                typing = u > t0 && u < t0 + per * 4;
                int n = now.Length == 0 ? 0 : StringInfo.ParseCombiningCharacters(now).Length;
                string[][] lists = { new[] { "ປະເທດ", "ປີໃໝ່", "ປັດຈຸບັນ" }, new[] { "ປະເທດ", "ປະເສີດ", "ປະເດັນ" },
                    new[] { "ປະເສີດ", "ປະເທດ", "ປະເດັນ" }, new[] { "ປະເທດ", "ປະເທດຊາດ", "ປະເທດລາວ" } };
                int sel = u >= r2 ? 2 : u >= r1 ? 1 : u >= up ? 0 : -1;
                double bo = n == 0 ? 0 : u < space ? Expo((u - t0) / 0.15) : 1 - C01((u - space) / 0.12);
                if (n > 0) Bar(dc, box.X + 10, box.Y - 12, lists[n - 1], sel, 32, bo, false, true, Scr.Right - 14);
                Done(dc, box, u - (space + 0.4));
                dc.Pop();
            }
            else if (u < 6.35)
            {
                // 2. the grey completion: ຂອບ + ໃຈ, → ; ຂອບໃຈ + ຫຼາຍ, →
                const double t0 = 3.75, per = 0.22, a1 = 4.95, a2 = 5.6;
                dc.PushOpacity(Phase(u, 3.45, 6.35));
                string now = TypedG("ຂອບ", u, t0, per);
                double ghostAt = t0 + per * 3;
                if (u < a1) { end = BoxText(dc, box, now, Ink); if (now == "ຂອບ") Ghost(dc, box, end, "ໃຈ", u - ghostAt); }
                else if (u < a1 + 0.35) end = SwapText(dc, "ຂອບ", "ຂອບໃຈ", tx, by, 40, Ink, (u - a1) / 0.35);
                else if (u < a2) { end = BoxText(dc, box, "ຂອບໃຈ", Ink); Ghost(dc, box, end, "ຫຼາຍ", u - (a1 + 0.35)); }
                else end = SwapText(dc, "ຂອບໃຈ", "ຂອບໃຈຫຼາຍ", tx, by, 40, Ink, C01((u - a2) / 0.35));
                typing = u > t0 && u < ghostAt;
                // the bar too (ຂ → ຂ້ອຍ ຂອງ ຂຶ້ນ; ຂອ → ຂອງ ຂອບ ຂອບໃຈ; ຂອບ → ຂອບໃຈ ຂອບໃຈຫຼາຍ ຂອບເຂດ; ຂອບໃຈ → ຂອບໃຈຫຼາຍ ຂອບໃຈທີ່ ຂອບໃຈຕໍ່)
                int n = now.Length == 0 ? 0 : StringInfo.ParseCombiningCharacters(now).Length;
                string[] list = u >= a1 + 0.35 ? new[] { "ຂອບໃຈຫຼາຍ", "ຂອບໃຈທີ່", "ຂອບໃຈຕໍ່" } : n == 1 ? new[] { "ຂ້ອຍ", "ຂອງ", "ຂຶ້ນ" }
                    : n == 2 ? new[] { "ຂອງ", "ຂອບ", "ຂອບໃຈ" } : new[] { "ຂອບໃຈ", "ຂອບໃຈຫຼາຍ", "ຂອບເຂດ" };
                double bo = n == 0 ? 0 : u < a2 ? Expo((u - t0) / 0.15) : 1 - C01((u - a2) / 0.12);
                if (n > 0) Bar(dc, box.X + 10, box.Y - 12, list, -1, 32, bo, false, true, Scr.Right - 14);
                Done(dc, box, u - (a2 + 0.4));
                dc.Pop();
            }
            else if (u < 8.35)
            {
                // 3. tone marks: ↑ into the bar, ↑ again opens ບໍ່ ບໍ້ ບໍ໊ ບໍ໋ in the same box, Space types ່
                const double t0 = 6.35, up1 = 6.95, up2 = 7.3, space = 7.75;
                const string before = "ເຈົ້າຫວ່າງບໍ";
                dc.PushOpacity(Phase(u, t0, 8.35));
                end = u < space ? BoxText(dc, box, before, Ink) : SwapText(dc, before, before + "່", tx, by, 40, Ink, C01((u - space) / 0.4));
                var marks = new Row(u >= up2 ? 0 : -1, true, 32, "ບໍ່", "ບໍ້", "ບໍ໊", "ບໍ໋");
                var words = new Row(u >= up1 && u < up2 ? 0 : -1, false, 32, "ບໍ່", "ບໍ່ທັນ", "ບໍລິສັດ");
                double bo = u < space ? Expo((u - (t0 + 0.15)) / 0.2) : 1 - C01((u - space) / 0.15);
                SuggestBox(dc, tx - 24 + Width("ເຈົ້າຫວ່າງ", 40), box.Y - 12, u >= up2 ? new[] { marks, words } : new[] { words }, bo, Expo((u - up2) / 0.3), Scr.Right - 14);
                Done(dc, box, u - (space + 0.4));
                dc.Pop();
            }
            else
            {
                // 4. Shift held: the English symbols, numbers next to the text box; one ↑ picks 1, letting go types it
                const double t0 = 8.35, open = 8.75, up = 9.2, release = 9.65;
                const string before = "ບົດທີ ";
                dc.PushOpacity(Phase(u, t0, 99));
                end = u < release ? BoxText(dc, box, before, Ink) : SwapText(dc, before, before + "1", tx, by, 40, Ink, C01((u - release) / 0.4));
                var rows = new[] {
                    new Row(-1, true, 26, "[", "]", "{", "}", "\\", "|", "`", "~", "<", ">", "^", "*", "_", "="),
                    new Row(-1, true, 26, "@", "#", "$", "%", "&", "(", ")", "-", "+", "/", ":", ";", "'", "\""),
                    new Row(u >= up ? 0 : -1, true, 26, "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", ".", ",", "?", "!") };
                double bo = u < release ? Expo((u - open) / 0.2) : 1 - C01((u - release) / 0.15);
                SuggestBox(dc, box.X + 10, box.Y - 12, rows, bo, 1, Scr.Right - 14);
                Done(dc, box, u - (release + 0.4));
                dc.Pop();
            }
            Caret(dc, end, box.Y + 20, 44, t, typing);
            dc.Pop();
            dc.Pop();
        });
        PaperCaption(dc, u, LaoSteps);
    }

    // ---------------- 3. ໄ / ໃ, then spelling ----------------

    /// <summary>ຂອບໄຈ → ຂອບໃຈ, ຂ້ອຍໃປ → ຂ້ອຍໄປ as you type; then ຜູ່ໃຫຍ່ with the app's fix ຜູ່ໃຫຍ່ → ຜູ້ໃຫຍ່ in the bar.</summary>
    static void MaiPart(DrawingContext dc, double u, double t)
    {
        const double swap = 5.15;
        ChipAt(dc, u, MaiChip, swap);
        ChipAt(dc, u - swap - 0.15, SpellChip);
        TitleLines(dc, u, MaiTitle, MaiSub, swap);
        TitleLines(dc, u - swap - 0.25, SpellTitle, SpellSub);
        const string part1 = "ຂອບໄຈ", fix1 = "ຂອບໃຈ", part2 = " ຂ້ອຍໃປກ", fix2 = " ຂ້ອຍໄປກ", rest = "່ອນ";
        const double t0 = 0.6, per = 0.16, gap = 1.0;
        int[] g1 = StringInfo.ParseCombiningCharacters(part1), g2 = StringInfo.ParseCombiningCharacters(part2), g3 = StringInfo.ParseCombiningCharacters(rest);
        double end1 = t0 + per * g1.Length, f1 = end1 + 0.2;
        double s2 = f1 + gap, end2 = s2 + per * g2.Length, f2 = end2 + 0.2;
        double s3 = f2 + 0.4;
        In(dc, u, 0.2, () =>
        {
            PushZoom(dc, Zoom(u, 0.6, 7.9));
            var box = DeskOnPaper(dc, MaiChat, "ລາວ");
            double tx = box.X + 34, by = BaseY(box), end;
            bool typing;
            if (u < swap + 0.15)
            {
                dc.PushOpacity(Phase(u, 0, swap + 0.15));
                string a = u < f1 ? TypedG(part1, u, t0, per) : fix1;
                string b = u < s2 ? "" : u < f2 ? TypedG(part2, u, s2, per) : fix2;
                string c = u < s3 ? "" : TypedG(rest, u, s3, per);
                if (u >= f1 && u < f1 + 0.45) end = SwapText(dc, part1, fix1, tx, by, 40, Ink, (u - f1) / 0.45);
                else if (u >= f2 && u < f2 + 0.45) end = SwapText(dc, fix1 + part2, fix1 + fix2, tx, by, 40, Ink, (u - f2) / 0.45);
                else end = BoxText(dc, box, a + b + c, Ink);
                Mark(dc, box, "ຂອບ", "ໄ", u, end1 - per * 0.5, f1);
                Mark(dc, box, fix1 + " ຂ້ອຍ", "ໃ", u, s2 + per * 4.5, f2);
                typing = u < s3 + per * g3.Length;
                Done(dc, box, u - (u < s2 ? f1 + 0.4 : f2 + 0.4));
                dc.Pop();
            }
            else
            {
                // ຜູ່ໃຫຍ່ typed; the bar shows the next words and the fix ຜູ່ໃຫຍ່ → ຜູ້ໃຫຍ່ (the app's own list); pick the fix
                const double s0 = 5.45, sp = 0.14, show = 6.2, space = 7.25;
                dc.PushOpacity(Phase(u, swap + 0.15, 99));
                string typed = TypedG("ຜູ່ໃຫຍ່ ", u, s0, sp);
                end = u < space ? BoxText(dc, box, typed, Ink) : SwapText(dc, "ຜູ່ໃຫຍ່ ", "ຜູ້ໃຫຍ່ ", tx, by, 40, Ink, C01((u - space) / 0.45));
                typing = u > s0 && u < s0 + sp * 5;
                int sel = u >= 7.0 ? 3 : u >= 6.85 ? 2 : u >= 6.7 ? 1 : u >= 6.55 ? 0 : -1;
                double bo = u < show ? 0 : u < space ? Expo((u - show) / 0.2) : 1 - C01((u - space) / 0.15);
                SuggestBox(dc, tx - 24 + Width("ຜູ່ໃຫຍ່ ", 40), box.Y - 12, new[] { new Row(sel, false, 32, "ຫຼວງ", "ໂຕ", "ຂອງ", "ຜູ່ໃຫຍ່ → ຜູ້ໃຫຍ່") }, bo, 1, Scr.Right - 14);
                Done(dc, box, u - (space + 0.4));
                dc.Pop();
            }
            Caret(dc, end, box.Y + 20, 44, t, typing);
            dc.Pop();
            dc.Pop();
        });
        PaperCaption(dc, u, MaiSteps);
    }

    /// <summary>The letter after <paramref name="before"/>: red underline from <paramref name="wrongAt"/>, brass glow after <paramref name="fixAt"/>.</summary>
    static void Mark(DrawingContext dc, Rect box, string before, string letter, double u, double wrongAt, double fixAt)
    {
        if (u < wrongAt) return;
        double x = box.X + 34 + Width(before, 40), w = Width(letter, 40);
        if (u < fixAt + 0.1)
        {
            double k = Expo((u - wrongAt) / 0.2);
            dc.DrawRoundedRectangle(Br(0xE06C6C), null, new Rect(x - 2, box.Y + 66, (w + 4) * k, 4), 2, 2);
            return;
        }
        double g = 1 - Smooth((u - fixAt - 0.5) / 0.6);
        if (g <= 0) return;
        dc.PushOpacity(g);
        dc.DrawRoundedRectangle(Br(0xC9AE73, 0x38), new Pen(Br(0xC9AE73, 0xB0), 2), new Rect(x - 6, box.Y + 12, w + 12, 60), 10, 10);
        dc.Pop();
    }

    // ---------------- 4. the bento ----------------

    const double BentoX = 90, BentoW = 900, BentoGap = 20;

    static void BentoPart(DrawingContext dc, double u, double t)
    {
        In(dc, u, 0.0, () => PaperCenter(dc, MoreTitle, 68, PInk, FontWeights.Normal, 270, Serif));
        In(dc, u, 0.1, () => PaperCenter(dc, MoreSub, 30, PMuted, FontWeights.Normal, 368));
        double y = 430, wide = BentoW * 0.6 - BentoGap / 2, narrow = BentoW - wide - BentoGap;
        Tile(dc, u, 0.3, new Rect(BentoX, y, wide, 280), r => WrongKbTile(dc, r, u - 0.3));
        Tile(dc, u, 0.4, new Rect(BentoX + wide + BentoGap, y, narrow, 280), r => RepeatTile(dc, r, u - 0.4));
        y += 280 + BentoGap;
        Tile(dc, u, 0.5, new Rect(BentoX, y, BentoW, 230), r => LangsTile(dc, r, u - 0.5, t));
        y += 230 + BentoGap;
        Tile(dc, u, 0.6, new Rect(BentoX, y, narrow, 270), r => PrivateTile(dc, r, u - 0.6, t));
        Tile(dc, u, 0.7, new Rect(BentoX + narrow + BentoGap, y, wide, 270), r => AppsTile(dc, r, u - 0.7, t));
        y += 270 + BentoGap;
        FreeTile(dc, u, 0.85, new Rect(BentoX, y, BentoW, 240), t);
    }

    /// <summary>A bento card: a sheet of lighter paper with a soft shadow, rising in.</summary>
    static void Tile(DrawingContext dc, double u, double start, Rect r, Action<Rect> inside)
    {
        double p = Expo((u - start) / 0.7);
        if (p <= 0) return;
        dc.PushOpacity(Smooth((u - start) / 0.4));
        dc.PushTransform(new TranslateTransform(0, 36 * (1 - p)));
        PaperShadow(dc, r, 28);
        dc.DrawRoundedRectangle(Card, new Pen(Br(0x2A231A, 0x1A), 1.2), r, 28, 28);
        dc.PushClip(new RectangleGeometry(r, 28, 28));
        inside(r);
        dc.Pop();
        dc.Pop(); dc.Pop();
    }

    static void TileHead(DrawingContext dc, Rect r, string title, string sub, double size = 38)
    {
        var a = Fmt(title, size, PInk, FontWeights.Normal, Serif, r.Width - 56);
        dc.DrawText(a, new Point(r.X + 28, r.Y + 22));
        var b = Fmt(sub, 20, PMuted, FontWeights.Normal, null, r.Width - 56);
        dc.DrawText(b, new Point(r.X + 28, r.Y + 28 + a.Height));
    }

    /// <summary>A small text field inside a card.</summary>
    static Rect MiniBox(DrawingContext dc, Rect r)
    {
        var box = new Rect(r.X + 22, r.Bottom - 22 - 76, r.Width - 44, 76);
        dc.DrawRoundedRectangle(Br(0xFFFFFF, 0xC8), new Pen(Br(0x2A231A, 0x22), 1.4), box, 38, 38);
        return box;
    }

    static void WrongKbTile(DrawingContext dc, Rect r, double v)
    {
        TileHead(dc, r, TileWrongKb, TileWrongKbSub);
        var box = MiniBox(dc, r);
        const string wrong = "ຮ ກນືງະ າືນໄ ທັື", right = "I don't know man";
        double fix = 1.6, y = box.Y + box.Height / 2;
        if (v < fix)
        {
            var f = Fmt(wrong, 30, PMuted, FontWeights.Normal);
            dc.DrawText(f, new Point(box.X + 26, y - f.Height / 2));
        }
        else SwapText(dc, wrong, right, box.X + 26, box.Y + 50, 30, PInk, C01((v - fix) / 0.5));
        Done(dc, new Rect(box.X, box.Y, box.Width + 6, box.Height), v - (fix + 0.5));
    }

    static double SerifWidth(string s, double size) { return s.Length == 0 ? 0 : Fmt(s, size, PInk, FontWeights.Normal, Serif).WidthIncludingTrailingWhitespace; }

    static void RepeatTile(DrawingContext dc, Rect r, double v)
    {
        TileHead(dc, r, TileRepeat, TileRepeatSub);
        double fix = 1.8, cy = r.Bottom - 70;
        var key = Fmt("2", 26, PaperB, FontWeights.Bold);
        double kp = Back((v - 1.2) / 0.3) * (1 - Smooth((v - 2.2) / 0.3));
        if (kp > 0)
        {
            dc.PushOpacity(C01(kp));
            dc.DrawRoundedRectangle(PInk, null, new Rect(r.Right - 76, r.Y + 26, 48, 48), 10, 10);
            dc.DrawText(key, new Point(r.Right - 52 - key.Width / 2, r.Y + 50 - key.Height / 2));
            dc.Pop();
        }
        var whole = Fmt("ລວຍໆ", 64, PInk, FontWeights.Normal, Serif);
        double x = r.X + (r.Width - whole.Width) / 2, top = cy - whole.Height / 2;
        if (v < fix)
        {
            var a = Fmt("ລວຍ2", 64, PInk, FontWeights.Normal, Serif);
            dc.DrawText(a, new Point(r.X + (r.Width - a.Width) / 2, cy - a.Height / 2));
        }
        else
        {
            dc.DrawText(Fmt("ລວຍ", 64, PInk, FontWeights.Normal, Serif), new Point(x, top));
            var mai = Fmt("ໆ", 64, PBrass, FontWeights.Normal, Serif);
            double k = Expo((v - fix) / 0.45);
            dc.PushOpacity(k);
            dc.DrawText(mai, new Point(x + SerifWidth("ລວຍ", 64), top + 20 * (1 - k)));
            dc.Pop();
        }
    }

    static void LangsTile(DrawingContext dc, Rect r, double v, double t)
    {
        TileHead(dc, r, TileLangs, TileLangsSub);
        double y = r.Bottom - 60, x = r.X + 28;
        var typed = Fmt("See you tomo", 32, PInk, FontWeights.Normal);
        dc.DrawText(typed, new Point(x, y - typed.Height / 2));
        var ghost = Fmt("rrow", 32, v < 2.0 ? Br(0x7B6F5E, 0x90) : PInk, FontWeights.Normal);
        dc.DrawText(ghost, new Point(x + typed.WidthIncludingTrailingWhitespace, y - ghost.Height / 2));
        if (v < 2.0 && (t * 1.8) % 1 < 0.6) dc.DrawRoundedRectangle(PBrass, null, new Rect(x + typed.WidthIncludingTrailingWhitespace + 1, y - 20, 3, 40), 1.5, 1.5);
        double tx = r.X + r.Width * 0.58;
        dc.DrawLine(new Pen(Br(0x2A231A, 0x1C), 1.5), new Point(tx - 30, y - 34), new Point(tx - 30, y + 34));
        if (v < 2.6)
        {
            var th = Fmt("ขอบ", 32, PInk, FontWeights.Normal);
            dc.DrawText(th, new Point(tx, y - th.Height / 2));
        }
        else SwapText(dc, "ขอบ", "ขอบคุณ", tx, y + 11, 32, PInk, C01((v - 2.6) / 0.45));
        var lang = Fmt("EN · ไทย", 18, PBrass, FontWeights.SemiBold);
        dc.DrawText(lang, new Point(r.Right - 28 - lang.Width, r.Y + 30));
    }

    static void PrivateTile(DrawingContext dc, Rect r, double v, double t)
    {
        TileHead(dc, r, TilePrivate, TilePrivateSub, 34);
        var c = new Point(r.X + r.Width / 2, r.Bottom - 70);
        double close = Back((v - 0.9) / 0.4), pulse = 0.5 + 0.5 * Math.Sin(t * 2.4);
        Glow(dc, c, 90, Color.FromArgb((byte)(0x28 + 0x18 * pulse), 0xC9, 0xAE, 0x73));
        var body = new Rect(c.X - 34, c.Y - 18, 68, 52);
        var shackle = new StreamGeometry();
        double lift = 14 * (1 - C01(close));
        using (var g = shackle.Open())
        {
            g.BeginFigure(new Point(c.X - 22, c.Y - 18 - lift * 0.2), false, false);
            g.LineTo(new Point(c.X - 22, c.Y - 36 - lift), true, false);
            g.ArcTo(new Point(c.X + 22, c.Y - 36 - lift), new Size(22, 22), 0, false, SweepDirection.Clockwise, true, false);
            g.LineTo(new Point(c.X + 22, c.Y - 18 - lift), true, false);
        }
        shackle.Freeze();
        dc.DrawGeometry(null, new Pen(PBrass, 8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, shackle);
        dc.DrawRoundedRectangle(PBrass, null, body, 10, 10);
        dc.DrawEllipse(Card, null, new Point(c.X, c.Y + 4), 6, 6);
        dc.DrawRectangle(Card, null, new Rect(c.X - 2.5, c.Y + 6, 5, 14));
    }

    static void AppsTile(DrawingContext dc, Rect r, double v, double t)
    {
        TileHead(dc, r, TileApps, TileAppsSub);
        uint[] dots = { 0x5B8DEF, 0x3FA36B, 0x4F7CFF, 0xE0A93A, 0x2B6CD8, 0x2A231A, 0x38A9E0, 0x3FA36B, 0xE06C6C, 0x3FBF5F };
        for (int row = 0; row < 2; row++)
        {
            double y = r.Bottom - 118 + row * 56, dir = row == 0 ? -1 : 1, x = r.X + 20 + dir * ((t * 40) % 260) - 130;
            for (int i = 0; i < AppNames.Length * 2; i++)
            {
                int k = (i + row * 5) % AppNames.Length;
                var f = Fmt(AppNames[k], 20, PInk, FontWeights.Normal);
                double w = f.Width + 46;
                if (x > r.Right) break;
                if (x + w > r.X)
                {
                    dc.DrawRoundedRectangle(Br(0xFFFFFF, 0xB0), new Pen(Br(0x2A231A, 0x1E), 1), new Rect(x, y, w, 42), 21, 21);
                    dc.DrawEllipse(Br(dots[k]), null, new Point(x + 18, y + 21), 6, 6);
                    dc.DrawText(f, new Point(x + 32, y + 21 - f.Height / 2));
                }
                x += w + 10;
            }
        }
    }

    /// <summary>Free: a gold card with a light sweeping across it and sparkles.</summary>
    static void FreeTile(DrawingContext dc, double u, double start, Rect r, double t)
    {
        double p = Expo((u - start) / 0.7);
        if (p <= 0) return;
        double v = u - start, pop = Back(v / 0.7);
        dc.PushOpacity(Smooth(v / 0.35));
        dc.PushTransform(new TranslateTransform(0, 36 * (1 - p)));
        dc.PushTransform(new ScaleTransform(0.95 + 0.05 * pop, 0.95 + 0.05 * pop, r.X + r.Width / 2, r.Y + r.Height / 2));
        PaperShadow(dc, r, 28, 5, 0x16);
        var gold = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        gold.GradientStops.Add(new GradientStop(Color.FromRgb(0xE8, 0xD2, 0x98), 0));
        gold.GradientStops.Add(new GradientStop(Color.FromRgb(0xCF, 0xB2, 0x72), 0.5));
        gold.GradientStops.Add(new GradientStop(Color.FromRgb(0xA8, 0x83, 0x42), 1));
        dc.DrawRoundedRectangle(gold, null, r, 28, 28);
        dc.PushClip(new RectangleGeometry(r, 28, 28));
        dc.DrawRectangle(Grain(), null, r);
        double sweep = ((v - 0.4) % 2.6) / 1.1;
        if (v > 0.4 && sweep < 1)
        {
            double sx = r.X - 200 + (r.Width + 400) * Smooth(sweep);
            var shine = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0x78, 255, 255, 255), 0.5));
            shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
            dc.PushTransform(new SkewTransform(-20, 0, sx, r.Y));
            dc.DrawRectangle(shine, null, new Rect(sx - 90, r.Y, 180, r.Height));
            dc.Pop();
        }
        var big = Fmt(TileFree, 150, InkDark, FontWeights.Normal, Serif);
        double bx = r.X + 50, by = r.Y + r.Height / 2 - big.Height / 2 - 6;
        dc.DrawText(big, new Point(bx, by));
        var line = Fmt(TileFreeLine, 40, InkDark, FontWeights.SemiBold);
        var sub = Fmt(TileFreeSub, 22, Br(0x3A2E1A), FontWeights.Normal);
        double lx = bx + big.Width + 44;
        dc.DrawText(line, new Point(lx, r.Y + r.Height / 2 - line.Height + 4));
        dc.DrawText(sub, new Point(lx, r.Y + r.Height / 2 + 12));
        double[,] sp = { { 0.86, 0.22, 0.0 }, { 0.93, 0.62, 0.7 }, { 0.42, 0.18, 1.3 }, { 0.7, 0.8, 0.4 }, { 0.12, 0.8, 1.0 } };
        for (int i = 0; i < sp.GetLength(0); i++)
        {
            double tw = Math.Max(0, Math.Sin((t + sp[i, 2]) * 3.1));
            if (tw <= 0.05) continue;
            Sparkle(dc, new Point(r.X + r.Width * sp[i, 0], r.Y + r.Height * sp[i, 1]), 14 * tw, Br(0xFFFFFF, (byte)(230 * tw)));
        }
        dc.Pop();
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    static void Sparkle(DrawingContext dc, Point c, double s, Brush b)
    {
        var g = new StreamGeometry();
        using (var x = g.Open())
        {
            x.BeginFigure(new Point(c.X, c.Y - s), true, true);
            x.QuadraticBezierTo(c, new Point(c.X + s, c.Y), true, false);
            x.QuadraticBezierTo(c, new Point(c.X, c.Y + s), true, false);
            x.QuadraticBezierTo(c, new Point(c.X - s, c.Y), true, false);
            x.QuadraticBezierTo(c, new Point(c.X, c.Y - s), true, false);
        }
        g.Freeze();
        dc.DrawGeometry(b, null, g);
    }

    // ---------------- 5. coming soon ----------------

    static readonly string[][] LaoKeys = {
        new[] { "ຢ", "ຟ", "ໂ", "ຖ", "ຄ", "ຕ", "ຈ", "ຂ", "ຊ" },
        new[] { "ໄ", "ຳ", "ພ", "ະ", "ຮ", "ນ", "ຍ", "ບ", "ລ" },
        new[] { "ຫ", "ກ", "ດ", "ເ", "າ", "ສ", "ວ", "ງ" },
        new[] { "ຜ", "ປ", "ແ", "ອ", "ທ", "ມ", "ໃ" } };

    /// <summary>A phone with a chat and the Lao keyboard (ຄໍານໍາ's suggestions above the keys).</summary>
    static void Phone(DrawingContext dc, double cx, double cy, bool island, string label, double t)
    {
        const double pw = 300, ph = 620;
        var r = new Rect(cx - pw / 2, cy - ph / 2, pw, ph);
        PaperShadow(dc, r, 46, 5, 0x14);
        dc.DrawRoundedRectangle(Br(0x161412), new Pen(Br(0x000000, 0x40), 2), r, 46, 46);
        var scr = new Rect(r.X + 12, r.Y + 12, r.Width - 24, r.Height - 24);
        dc.PushClip(new RectangleGeometry(scr, 36, 36));
        dc.DrawRectangle(Br(0x1A1A1A), null, scr);
        if (island) dc.DrawRoundedRectangle(Brushes.Black, null, new Rect(cx - 45, scr.Y + 12, 90, 26), 13, 13);
        else dc.DrawEllipse(Brushes.Black, null, new Point(cx, scr.Y + 22), 9, 9);
        var m1 = Fmt("ມື້ນີ້ກິນຫຍັງດີ?", 17, Ink, FontWeights.Normal);
        dc.DrawRoundedRectangle(Br(0x2E2E2E), null, new Rect(scr.X + 14, scr.Y + 66, m1.Width + 26, m1.Height + 14), 14, 14);
        dc.DrawText(m1, new Point(scr.X + 27, scr.Y + 73));
        var m2 = Fmt("ລາບອາຫານລາວ", 17, Ink, FontWeights.Normal);
        dc.DrawRoundedRectangle(Br(0x5C4C2C), null, new Rect(scr.Right - 14 - m2.Width - 26, scr.Y + 118, m2.Width + 26, m2.Height + 14), 14, 14);
        dc.DrawText(m2, new Point(scr.Right - 14 - m2.Width - 13, scr.Y + 125));
        double ky = scr.Bottom - 250;
        dc.DrawRectangle(Br(0x262422), null, new Rect(scr.X, ky, scr.Width, 250));
        string[] sug = { "ລາບ", "ອາຫານ", "ລາວ" };
        double sw = scr.Width / 3;
        for (int i = 0; i < 3; i++)
        {
            var f = Fmt(sug[i], 16, i == 0 ? Brass : Ink, i == 0 ? FontWeights.SemiBold : FontWeights.Normal);
            dc.DrawText(f, new Point(scr.X + i * sw + (sw - f.Width) / 2, ky + 10));
            if (i > 0) dc.DrawLine(new Pen(Br(0xFFFFFF, 0x20), 1), new Point(scr.X + i * sw, ky + 10), new Point(scr.X + i * sw, ky + 30));
        }
        double keyW = (scr.Width - 12) / 9.0;
        for (int row = 0; row < LaoKeys.Length; row++)
        {
            var keys = LaoKeys[row];
            double rx = scr.X + 6 + (9 - keys.Length) * keyW / 2;
            for (int i = 0; i < keys.Length; i++)
            {
                var kr = new Rect(rx + i * keyW + 2, ky + 44 + row * 44, keyW - 4, 38);
                bool lit = ((int)(t * 3.2) + row * 3) % 23 == i + row;
                dc.DrawRoundedRectangle(lit ? Br(0xC9AE73, 0x90) : Br(0x3B3834), null, kr, 6, 6);
                var f = Fmt(keys[i], 16, Ink, FontWeights.Normal);
                dc.DrawText(f, new Point(kr.X + (kr.Width - f.Width) / 2, kr.Y + (kr.Height - f.Height) / 2));
            }
        }
        dc.DrawRoundedRectangle(Br(0x3B3834), null, new Rect(scr.X + 60, ky + 44 + 4 * 44, scr.Width - 120, 26), 6, 6);
        dc.Pop();
        var lab = Fmt(label, 28, PInk, FontWeights.SemiBold);
        dc.DrawText(lab, new Point(cx - lab.Width / 2, r.Bottom + 22));
    }

    static void Laptop(DrawingContext dc, double cx, double cy)
    {
        const double lw = 520, lh = 330;
        var r = new Rect(cx - lw / 2, cy - lh / 2, lw, lh);
        PaperShadow(dc, r, 18, 5, 0x14);
        dc.DrawRoundedRectangle(Br(0x161412), null, r, 18, 18);
        var scr = new Rect(r.X + 14, r.Y + 14, r.Width - 28, r.Height - 28);
        dc.PushClip(new RectangleGeometry(scr, 8, 8));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x22, 0x1E, 0x3A), Color.FromRgb(0x3A, 0x2C, 0x22), 30), null, scr);
        dc.DrawRectangle(Br(0xFFFFFF, 0x18), null, new Rect(scr.X, scr.Y, scr.Width, 18));
        Wordmark(dc, cx, scr.Y + scr.Height / 2 + 4, 70, Ink);
        dc.Pop();
        var bas = new StreamGeometry();
        using (var g = bas.Open())
        {
            g.BeginFigure(new Point(r.X - 40, r.Bottom + 4), true, true);
            g.LineTo(new Point(r.Right + 40, r.Bottom + 4), true, false);
            g.LineTo(new Point(r.Right + 20, r.Bottom + 22), true, false);
            g.LineTo(new Point(r.X - 20, r.Bottom + 22), true, false);
        }
        bas.Freeze();
        dc.DrawGeometry(Br(0x3A3631), null, bas);
        var lab = Fmt("Mac", 28, PInk, FontWeights.SemiBold);
        dc.DrawText(lab, new Point(cx - lab.Width / 2, r.Bottom + 38));
    }

    static void SoonPart(DrawingContext dc, double u, double t)
    {
        In(dc, u, 0.0, () => PaperCenter(dc, SoonBig, 92, PBrass, FontWeights.Normal, 262, Serif));
        In(dc, u, 0.1, () => PaperCenter(dc, SoonEn, 30, PMuted, FontWeights.Normal, 392));
        In(dc, u, 0.3, () =>
        {
            dc.PushTransform(new ScaleTransform(0.8, 0.8, 330, 730));
            Phone(dc, 330, 730, true, "iOS", t);
            dc.Pop();
        }, 50, 0.7);
        In(dc, u, 0.45, () =>
        {
            dc.PushTransform(new ScaleTransform(0.8, 0.8, 750, 730));
            Phone(dc, 750, 730, false, "Android", t);
            dc.Pop();
        }, 50, 0.7);
        In(dc, u, 0.7, () => PaperCenter(dc, SoonPhones, 32, PInk, FontWeights.SemiBold, 1030), 24, 0.6);
        In(dc, u, 0.85, () =>
        {
            dc.PushTransform(new ScaleTransform(0.72, 0.72, W / 2.0, 1270));
            Laptop(dc, W / 2.0, 1270);
            dc.Pop();
        }, 50, 0.7);
        In(dc, u, 1.05, () => PaperCenter(dc, SoonMac, 32, PInk, FontWeights.SemiBold, 1460), 24, 0.6);
    }

    // ---------------- 6. the end ----------------

    static void EndPart(DrawingContext dc, double u)
    {
        double pop = Back((u - 0.05) / 0.7);
        if (u > 0.05)
        {
            dc.PushOpacity(Smooth((u - 0.05) / 0.35));
            dc.PushTransform(new ScaleTransform(0.85 + 0.15 * pop, 0.85 + 0.15 * pop, W / 2.0, 560));
            Wordmark(dc, W / 2.0, 560, 190, PInk);
            dc.Pop(); dc.Pop();
        }
        In(dc, u, 0.35, () => PaperCenter(dc, "Lao Predictive Text", 56, PInk, FontWeights.SemiBold, 712));
        In(dc, u, 0.5, () => Badge(dc, Version, W / 2.0, 806, 28));
        In(dc, u, 0.7, () => PaperCenter(dc, EndFree, 40, PInk, FontWeights.Normal, 890));
        In(dc, u, 1.0, () =>
        {
            var ft = Fmt(EndGet, 48, PaperB, FontWeights.SemiBold);
            double w = ft.Width + 110, h = ft.Height + 48, x = (W - w) / 2, y = 990;
            double breathe = 1 + 0.02 * Math.Sin(Math.Max(0, u - 1.6) * 3.6);
            dc.PushTransform(new ScaleTransform(breathe, breathe, W / 2.0, y + h / 2));
            PaperShadow(dc, new Rect(x, y, w, h), h / 2, 4, 0x18);
            dc.DrawRoundedRectangle(PInk, null, new Rect(x, y, w, h), h / 2, h / 2);
            dc.DrawText(ft, new Point(x + 55, y + 24));
            dc.Pop();
        });
        In(dc, u, 1.25, () => PaperCenter(dc, EndHelp, 40, PInk, FontWeights.Normal, 1150));
        In(dc, u, 1.45, () => PaperCenter(dc, EndJoin, 52, PBrass, FontWeights.Normal, 1220, Serif));
    }
}
