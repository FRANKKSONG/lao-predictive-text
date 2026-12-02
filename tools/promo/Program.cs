// The beta ads for ຄໍານໍາ - Lao Predictive Text, drawn frame by frame in the app's look (Ink, Paper, Muted Brass,
// Noto Sans Lao, the ຄຳ|ນຳ wordmark in Saysettha OT). Every demo shows what the app really gives (checked with
// --dev-karaoke / --dev-suggest / --dev-maimuan).
//
//   dotnet run -c Release --project tools\promo -- all <out folder>       story.mp4, story-cover.png, facebook-post.png
//   dotnet run -c Release --project tools\promo -- frames <prefix> 1.5 6  stills of the story at those seconds
//
// All the words shown are in the COPY block below: change them there.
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
    const string Name = "ຄໍານໍາ - Lao Predictive Text";
    const string S2Chip = "KARAOKE → ລາວ", S2Title = "ພິມລາວ ດ້ວຍຕົວອັກສອນອັງກິດ", S2Sub = "Type Lao with English letters";
    const string S3Chip = "ພາສາລາວ", S3Title = "ແນະນຳຄຳ ແລະ ແກ້ຄຳຜິດໃຫ້", S3Sub = "Lao word suggestions & auto-fix", S3Fixed = "ແກ້ໃຫ້ອັດຕະໂນມັດ";
    const string S4Chip = "ENGLISH · ไทย", S4Title = "ຊ່ວຍພິມອັງກິດ ແລະ ໄທ ນຳ", S4Sub = "Also helps you type English and Thai";
    static readonly string[] S5Lines = { "ສຳລັບຄອມພິວເຕີ Windows 10 / 11", "ພິມ karaoke ໄດ້ພາສາລາວ", "ແນະນຳຄຳ ລາວ · English · ไทย", "ໃຊ້ໄດ້ທຸກແອັບ: Messenger, Chrome, Word" };
    const string Cta = "ສົນໃຈລອງໃຊ້? ທັກມາເລີຍ", CtaSmall = "Free beta for Windows · Mac coming later";
    const string ForPc = "ສຳລັບ Windows 10 / 11";
    // the caption under the screen, step by step (time in the demo's own seconds, before slowing down)
    static readonly Step[] Steps2 = { new Step(0.4, "ພິມຕາມສຽງ ດ້ວຍຕົວອັງກິດ"), new Step(1.3, "ຄຳລາວ ຂຶ້ນມາໃຫ້ເລືອກເລີຍ"),
        new Step(2.6, "ກົດ ↑ ແລ້ວ Space ເພື່ອເລືອກ"), new Step(3.45, "✓ ໄດ້ພາສາລາວທັນທີ", true) };
    static readonly Step[] Steps3 = { new Step(0.4, "ພິມພຽງ 3 ຕົວ"), new Step(1.15, "ມັນເດົາຄຳທີ່ທ່ານຈະພິມ"),
        new Step(2.0, "ເລືອກ ສະບາຍດີ ດ້ວຍ ↑ → Space"), new Step(3.45, "ພິມ ໄຈ ຜິດ ກໍບໍ່ເປັນຫຍັງ"), new Step(4.65, "✓ ແກ້ ໄຈ → ໃຈ ໃຫ້ອັດຕະໂນມັດ", true) };
    static readonly Step[] Steps4 = { new Step(0.4, "ພິມອັງກິດ: ສີເທົາ ຄືຄຳທີ່ມັນເດົາ"), new Step(1.85, "ກົດ → ເພື່ອຕື່ມຄຳໃຫ້ເຕັມ"),
        new Step(3.05, "ພິມພາສາໄທ ກໍໄດ້"), new Step(3.95, "ເລືອກ ขอบคุณ ດ້ວຍ ↑ ແລ້ວ Space"), new Step(4.95, "✓ ລາວ · English · ไทย ໃນແອັບດຽວ", true) };

    sealed class Step
    {
        public readonly double At; public readonly string Text; public readonly bool Done;
        public Step(double at, string text, bool done = false) { At = at; Text = text; Done = done; }
    }
    // what the other person wrote in the chat window, per scene
    const string Chat2 = "ສົ່ງເອກະສານໃຫ້ແລ້ວເດີ້", Chat3 = "ສະບາຍດີບໍ່?", Chat4 = "See you at the meeting?";
    const string PostHead = "ພິມລາວ ໄວ ແລະ ງ່າຍກວ່າເກົ່າ", PostSub = "Smart typing for Windows, in Lao, English and Thai";
    static readonly string[,] Tiles = {
        { "Karaoke → ລາວ", "Type Lao with English letters" },
        { "ແນະນຳຄຳລາວ", "Lao words, before you finish typing" },
        { "ແກ້ ໄ / ໃ ໃຫ້ເອງ", "Fixes Lao spelling as you type" },
        { "English · ไทย", "Suggestions in English and Thai too" } };
    static readonly string[] PostBadges = { "ໃຊ້ໄດ້ທຸກແອັບ", "ຮຽນຮູ້ຄຳຂອງທ່ານ", "ຂໍ້ມູນຢູ່ໃນເຄື່ອງທ່ານ" };
    const string PostCta = "ຟຣີ Beta ສຳລັບ Windows · ສົນໃຈທັກມາເລີຍ";
    const string Version = "BETA 0.38.64";

    // ---------------- look ----------------
    const int W = 1080, H = 1920, Fps = 30;
    const double Length = 24.9;
    static FontFamily Ui, Logo;
    static readonly SolidColorBrush Ink = Br(0xF3EFE6), Muted = Br(0xA9A193), Brass = Br(0xC9AE73), PaperB = Br(0xF7F4EE),
        InkDark = Br(0x1F1D19), Yellow = Br(0xF5C842), Green = Br(0x7CCB98);

    static SolidColorBrush Br(uint rgb, byte a = 255)
    {
        var b = new SolidColorBrush(Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        b.Freeze();
        return b;
    }

    [STAThread]
    static int Main(string[] args)
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        if (!File.Exists(Path.Combine(root, "source", "PredictiveText.csproj"))) root = Directory.GetCurrentDirectory();
        Ui = new FontFamily(new Uri(Path.Combine(root, "source", "Ui", "fonts") + "\\"), "Segoe UI Variable Display, ./#Noto Sans Lao, Leelawadee UI");
        string say = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        Logo = File.Exists(Path.Combine(say, "SaysetthaOT.ttf")) ? new FontFamily(new Uri(say + "\\"), "./#Saysettha OT") : new FontFamily("Saysettha OT");
        BuildHello();
        if (LaunchMain(args)) return 0;

        if (args.Length >= 2 && args[0] == "frames")
        {
            for (int i = 2; i < args.Length; i++)
            {
                double t = double.Parse(args[i], CultureInfo.InvariantCulture);
                Save(Render(W, H, dc => Story(dc, t)), args[1] + "-" + args[i] + ".png");
            }
            return 0;
        }
        if (args.Length >= 2 && args[0] == "all")
        {
            Directory.CreateDirectory(args[1]);
            Save(Render(1080, 1350, Post), Path.Combine(args[1], "facebook-post.png"));
            Save(Render(W, H, dc => Story(dc, Length - 1.0)), Path.Combine(args[1], "story-cover.png"));
            Video(Path.Combine(args[1], "story.mp4"));
            return 0;
        }
        Console.WriteLine("promo all <folder> | promo frames <prefix> <seconds>...");
        return 1;
    }

    // ---------------- rendering ----------------

    static RenderTargetBitmap Render(int w, int h, Action<DrawingContext> draw)
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) draw(dc);
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        return bmp;
    }

    static void Save(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(path)) enc.Save(f);
        Console.WriteLine(path);
    }

    static void Video(string path)
    {
        string ffmpeg = File.Exists(@"C:\FFmpeg\bin\ffmpeg.exe") ? @"C:\FFmpeg\bin\ffmpeg.exe" : "ffmpeg";
        var psi = new ProcessStartInfo(ffmpeg, "-y -loglevel error -f rawvideo -pix_fmt bgra -s " + W + "x" + H + " -r " + Fps +
            " -i - -c:v libx264 -preset slow -crf 16 -pix_fmt yuv420p -profile:v high -movflags +faststart \"" + path + "\"")
        { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
        var buf = new byte[W * H * 4];
        using (var p = Process.Start(psi))
        {
            var input = p.StandardInput.BaseStream;
            int frames = (int)(Length * Fps);
            for (int i = 0; i < frames; i++)
            {
                Render(W, H, dc => Story(dc, (double)i / Fps)).CopyPixels(buf, W * 4, 0);
                input.Write(buf, 0, buf.Length);
            }
            input.Close();
            p.WaitForExit();
        }
        Console.WriteLine(path);
    }

    // ---------------- motion ----------------

    static double C01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
    static double Smooth(double v) { v = C01(v); return v * v * (3 - 2 * v); }
    static double Out(double v) { v = 1 - C01(v); return 1 - v * v * v; }
    static double Expo(double v) { v = C01(v); return v >= 1 ? 1 : 1 - Math.Pow(2, -10 * v); }
    static double Back(double v) { v = C01(v); const double c = 1.6; return 1 + (c + 1) * Math.Pow(v - 1, 3) + c * Math.Pow(v - 1, 2); }

    /// <summary>Draws something that fades in while rising into place, starting at <paramref name="start"/>.</summary>
    static void In(DrawingContext dc, double u, double start, Action draw, double rise = 40, double dur = 0.4)
    {
        double p = Expo((u - start) / dur);
        if (p <= 0) return;
        dc.PushOpacity(p);
        dc.PushTransform(new TranslateTransform(0, rise * (1 - p)));
        draw();
        dc.Pop(); dc.Pop();
    }

    /// <summary>A scene: hidden outside [from, to]; it leaves quickly (0.25 s, speeding up) upwards.</summary>
    static void Scene(DrawingContext dc, double t, double from, double to, Action<double> draw)
    {
        if (t < from || t > to) return;
        double lin = C01((t - (to - 0.25)) / 0.25), e = lin * lin * lin;
        dc.PushOpacity(1 - C01(lin / 0.8));
        dc.PushTransform(new TranslateTransform(0, -110 * e));
        draw(t - from);
        dc.Pop(); dc.Pop();
    }

    static string Typed(string s, double u, double start, double perChar)
    {
        if (u < start) return "";
        int n = (int)Math.Floor((u - start) / perChar) + 1;
        return s.Substring(0, Math.Min(s.Length, n));
    }

    // ---------------- drawing pieces ----------------

    static FormattedText Fmt(string s, double size, Brush b, FontWeight w, FontFamily f = null, double maxW = 0, TextAlignment al = TextAlignment.Left)
    {
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(f ?? Ui, FontStyles.Normal, w, FontStretches.Normal), size, b, 1.0);
        if (maxW > 0) { ft.MaxTextWidth = maxW; ft.TextAlignment = al; }
        return ft;
    }

    static double Center(DrawingContext dc, string s, double size, Brush b, FontWeight w, double y, double width = W, double maxW = 940)
    {
        var ft = Fmt(s, size, b, w, null, maxW, TextAlignment.Center);
        dc.DrawText(ft, new Point((width - maxW) / 2, y));
        return ft.Height;
    }

    static void Background(DrawingContext dc, double t, int w, int h)
    {
        var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x1B, 0x19, 0x15), 0));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x22, 0x1F, 0x1A), 0.38));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x2D, 0x25, 0x19), 0.72));
        bg.GradientStops.Add(new GradientStop(Color.FromRgb(0x25, 0x21, 0x3A), 1));
        dc.DrawRectangle(bg, null, new Rect(0, 0, w, h));
        Glow(dc, new Point(w * 0.28 + 90 * Math.Sin(t * 0.45), h * 0.26 + 70 * Math.Cos(t * 0.33)), w * 0.62, Color.FromArgb(0x50, 0xC9, 0xAE, 0x73));
        Glow(dc, new Point(w * 0.82 + 70 * Math.Cos(t * 0.38), h * 0.80 + 80 * Math.Sin(t * 0.29)), w * 0.70, Color.FromArgb(0x48, 0x5B, 0x4B, 0xC4));
    }

    static void Glow(DrawingContext dc, Point c, double r, Color col)
    {
        var g = new RadialGradientBrush(col, Color.FromArgb(0, col.R, col.G, col.B));
        dc.DrawEllipse(g, null, c, r, r);
    }

    static void Chip(DrawingContext dc, string s, double cx, double y, double size = 30)
    {
        var ft = Fmt(s, size, Brass, FontWeights.SemiBold);
        double w = ft.Width + 44, h = ft.Height + 14;
        dc.DrawRoundedRectangle(Br(0xC9AE73, 0x22), new Pen(Br(0xC9AE73, 0x66), 2), new Rect(cx - w / 2, y, w, h), h / 2, h / 2);
        dc.DrawText(ft, new Point(cx - ft.Width / 2, y + 7));
    }

    static void Badge(DrawingContext dc, string s, double cx, double y, double size = 30)
    {
        var ft = Fmt(s, size, InkDark, FontWeights.Bold);
        double w = ft.Width + 36, h = ft.Height + 10;
        dc.DrawRoundedRectangle(Yellow, null, new Rect(cx - w / 2, y, w, h), 14, 14);
        dc.DrawText(ft, new Point(cx - ft.Width / 2, y + 5));
    }

    /// <summary>A text box like a chat's compose box. Returns where the text ends (for the caret or more text).</summary>
    static void Box(DrawingContext dc, Rect r)
    {
        dc.DrawRoundedRectangle(Br(0x000000, 0x38), null, new Rect(r.X, r.Y + 14, r.Width, r.Height), 36, 36); // soft shadow
        dc.DrawRoundedRectangle(Br(0x15130F, 0xF0), new Pen(Br(0xFFFFFF, 0x24), 2), r, 36, 36);
    }

    static void Caret(DrawingContext dc, double x, double y, double h, double t, bool typing)
    {
        if (double.IsNaN(x)) return;
        if (typing || (t * 1.8) % 1 < 0.6) dc.DrawRoundedRectangle(Brass, null, new Rect(x + 4, y, 5, h), 2.5, 2.5);
    }

    /// <summary>The suggestion bar: items in a dark rounded strip, the picked one lit with the brass bar under it.</summary>
    static Rect Bar(DrawingContext dc, double x, double y, string[] items, int pick, double size, double opacity, bool centerX = false, bool above = false, double maxRight = 0)
    {
        if (opacity <= 0) return Rect.Empty;
        var fts = new FormattedText[items.Length];
        double pad = size * 0.62, w = 12, baseline = 0, inkBottom = 0;
        for (int i = 0; i < items.Length; i++)
        {
            bool raw = items.Length > 1 && System.Text.RegularExpressions.Regex.IsMatch(items[i], "^[a-z ]+$"); // the typed karaoke itself
            fts[i] = Fmt(items[i], size, raw ? Muted : Ink, FontWeights.Normal);
            w += fts[i].Width + 2 * pad;
            baseline = Math.Max(baseline, fts[i].Baseline);
        }
        // the lowest ink below the baseline (marks under Lao letters reach further down than the line box says)
        for (int i = 0; i < items.Length; i++)
        {
            var g = fts[i].BuildGeometry(new Point(0, baseline - fts[i].Baseline));
            if (!g.Bounds.IsEmpty) inkBottom = Math.Max(inkBottom, g.Bounds.Bottom);
        }
        w += 12;
        double textTop = size * 0.32, markY = textTop + Math.Max(inkBottom, baseline + size * 0.2) + size * 0.16;
        double h = markY + 5 + size * 0.34;
        if (centerX) x -= w / 2;
        if (above) y -= h;
        if (maxRight > 0 && x + w > maxRight) x = maxRight - w; // kept on screen, as the app does
        dc.PushOpacity(opacity);
        dc.PushTransform(new TranslateTransform(0, 16 * (1 - opacity)));
        dc.DrawRoundedRectangle(Br(0x000000, 0x55), null, new Rect(x + 4, y + 18, w, h), 26, 26);
        dc.DrawRoundedRectangle(Br(0x26231E), new Pen(Br(0xFFFFFF, 0x1E), 2), new Rect(x, y, w, h), 26, 26);
        double ix = x + 12;
        for (int i = 0; i < items.Length; i++)
        {
            double iw = fts[i].Width + 2 * pad;
            if (i == pick)
            {
                dc.DrawRoundedRectangle(Br(0x3D3931), null, new Rect(ix, y + 8, iw, h - 16), 18, 18);
                dc.DrawRoundedRectangle(Brass, null, new Rect(ix + iw / 2 - 22, y + markY, 44, 5), 2.5, 2.5);
            }
            dc.DrawText(fts[i], new Point(ix + pad, y + textTop + baseline - fts[i].Baseline));
            ix += iw;
        }
        dc.Pop(); dc.Pop();
        return new Rect(x, y, w, h);
    }

    static void Key(DrawingContext dc, string s, double x, double y, double size, double opacity)
    {
        if (opacity <= 0) return;
        var ft = Fmt(s, size, Ink, FontWeights.SemiBold);
        double w = Math.Max(ft.Width + 40, size * 2.1), h = ft.Height + 22;
        dc.PushOpacity(opacity);
        dc.DrawRoundedRectangle(Br(0x3D3830), null, new Rect(x, y + 6, w, h), 16, 16);
        dc.DrawRoundedRectangle(Br(0x2A2722), new Pen(Br(0xFFFFFF, 0x22), 1.5), new Rect(x, y, w, h), 16, 16);
        dc.DrawText(ft, new Point(x + (w - ft.Width) / 2, y + 11));
        dc.Pop();
    }

    /// <summary>
    /// The ຄຳ|ນຳ wordmark (as in the app: Saysettha OT, the brass cursor between). Both halves share one scale and
    /// baseline; the cursor is centred on the letters' bodies (ຄ without the ◌ໍ above) and 1.15 times their height.
    /// </summary>
    static double Wordmark(DrawingContext dc, double cx, double cy, double h, Brush letters)
    {
        Geometry a = Raw("ຄຳ"), b = Raw("ນຳ"), body = Raw("ຄ");
        double k = h / a.Bounds.Height;
        double gap = h * 0.11, bar = h * 0.07;
        double total = a.Bounds.Width * k + gap + bar + gap + b.Bounds.Width * k;
        double x = cx - total / 2, top = cy - h / 2;
        Place(dc, a, k, x - a.Bounds.X * k, top - a.Bounds.Y * k, letters);
        double bx = x + a.Bounds.Width * k + gap;
        double mid = top + ((body.Bounds.Top + body.Bounds.Bottom) / 2 - a.Bounds.Top) * k, bh = body.Bounds.Height * k * 1.15;
        dc.DrawRoundedRectangle(Brass, null, new Rect(bx, mid - bh / 2, bar, bh), bar / 2, bar / 2);
        Place(dc, b, k, bx + bar + gap - b.Bounds.X * k, top - a.Bounds.Y * k, letters);
        return total;
    }

    static void Place(DrawingContext dc, Geometry g, double k, double x, double y, Brush fill)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(k, k));
        dc.DrawGeometry(fill, null, g);
        dc.Pop(); dc.Pop();
    }

    static Geometry Raw(string s)
    {
        var g = Fmt(s, 200, Brushes.White, FontWeights.Bold, Logo).BuildGeometry(new Point(0, 0)).GetFlattenedPathGeometry();
        g.Freeze();
        return g;
    }

    // ---------------- ສະບາຍດີ ----------------

    static Geometry hello;
    static double helloDash;

    static void BuildHello()
    {
        var ft = Fmt("ສະບາຍດີ", 250, Brushes.White, FontWeights.Normal);
        var g = ft.BuildGeometry(new Point((W - ft.Width) / 2, 700));
        double longest = 1;
        foreach (PathFigure f in g.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute).Figures)
        {
            double len = 0; Point p = f.StartPoint;
            foreach (PathSegment seg in f.Segments)
            {
                var poly = seg as PolyLineSegment;
                if (poly != null) foreach (Point q in poly.Points) { len += (q - p).Length; p = q; }
                var line = seg as LineSegment;
                if (line != null) { len += (line.Point - p).Length; p = line.Point; }
            }
            len += (f.StartPoint - p).Length;
            longest = Math.Max(longest, len);
        }
        g.Freeze();
        hello = g;
        helloDash = longest / 3.5 + 1;
    }

    // ---------------- the story (9:16) ----------------

    static void Story(DrawingContext dc, double t)
    {
        Background(dc, t, W, H);
        Scene(dc, t, 0, 3.75, u => Hello(dc, u));
        Scene(dc, t, 3.55, 8.75, u => Karaoke(dc, u, t));
        Scene(dc, t, 8.7, 15.1, u => LaoWords(dc, u, t));
        Scene(dc, t, 15.05, 21.75, u => EnglishThai(dc, u, t));
        Footer(dc, t);
        Scene(dc, t, 21.7, Length + 1, u => Ending(dc, u));
    }

    /// <summary>Small wordmark and three dots (which feature this is) under the feature scenes.</summary>
    static void Footer(DrawingContext dc, double t)
    {
        double o = C01((t - 3.7) / 0.4) * (1 - C01((t - 21.5) / 0.25));
        if (o <= 0) return;
        dc.PushOpacity(o);
        Wordmark(dc, W / 2.0, 1580, 44, Br(0xF3EFE6, 0xCC));
        int at = t < 8.75 ? 0 : t < 15.1 ? 1 : 2;
        for (int i = 0; i < 3; i++)
        {
            double w = i == at ? 44 : 12, x = W / 2.0 - 44 + i * 34 + (i > at ? 32 : 0) - (i == at ? 0 : 0);
            dc.DrawRoundedRectangle(i == at ? Brass : Br(0xFFFFFF, 0x40), null, new Rect(x, 1622, w, 10), 5, 5);
        }
        Center(dc, ForPc, 26, Muted, FontWeights.Normal, 1640);
        dc.Pop();
    }

    static void Hello(DrawingContext dc, double u)
    {
        double scale = 0.94 + 0.06 * Out(u / 2.4);
        dc.PushTransform(new ScaleTransform(scale, scale, W / 2.0, 840));
        double draw = Smooth(u / 1.9);
        var pen = new Pen(Brass, 3.5) { LineJoin = PenLineJoin.Round, DashCap = PenLineCap.Round, DashStyle = new DashStyle(new[] { helloDash, helloDash }, helloDash * (1 - draw)) };
        dc.PushOpacity(Smooth((u - 1.3) / 1.0));
        dc.DrawGeometry(Ink, null, hello);
        dc.Pop();
        dc.PushOpacity(1 - Smooth((u - 2.0) / 0.7));
        dc.DrawGeometry(null, pen, hello);
        dc.Pop();
        dc.Pop();
        In(dc, u, 1.9, () => Center(dc, Name, 46, Muted, FontWeights.Normal, 1080));
        In(dc, u, 2.15, () => Badge(dc, Version, W / 2.0, 1170, 28));
        In(dc, u, 2.35, () => Chip(dc, ForPc, W / 2.0, 1250, 30));
    }

    static void Title(DrawingContext dc, double u, string chip, string title, string sub)
    {
        In(dc, u, 0.0, () => Chip(dc, chip, W / 2.0, 300));
        double th = 0;
        In(dc, u, 0.08, () => th = Center(dc, title, 74, Ink, FontWeights.SemiBold, 392));
        if (th == 0) th = Fmt(title, 74, Ink, FontWeights.SemiBold, null, 940, TextAlignment.Center).Height;
        In(dc, u, 0.16, () => Center(dc, sub, 40, Muted, FontWeights.Normal, 400 + th + 10));
    }

    // ---------------- the Windows desktop the demos type on ----------------

    static readonly Rect Scr = new Rect(100, 625, 880, 560); // inside a phone's safe zone (story video)
    const double KeysY = 1468, CapY = 1330;

    /// <summary>The step caption under the screen: the current step fades and rises in; a done step is green.</summary>
    static void Caption(DrawingContext dc, double v, Step[] steps)
    {
        Step cur = null;
        foreach (var s in steps) if (v >= s.At) cur = s;
        if (cur == null) return;
        double p = Expo((v - cur.At) / 0.28);
        var ft = Fmt(cur.Text, 40, cur.Done ? Br(0xBFF0CF) : Ink, FontWeights.SemiBold);
        double w = ft.Width + 64, h = ft.Height + 26, x = (W - w) / 2;
        dc.PushOpacity(p);
        dc.PushTransform(new TranslateTransform(0, 14 * (1 - p)));
        dc.DrawRoundedRectangle(cur.Done ? Br(0x1C2A22) : Br(0xFFFFFF, 0x14), new Pen(cur.Done ? Br(0x3C7A58) : Br(0xC9AE73, 0x70), 2), new Rect(x, CapY, w, h), h / 2, h / 2);
        dc.DrawText(ft, new Point(x + 32, CapY + 13));
        dc.Pop(); dc.Pop();
    }

    /// <summary>How far the screen is zoomed in: a little closer while something important happens.</summary>
    static double Zoom(double v, params double[] spans)
    {
        double z = 0;
        for (int i = 0; i + 1 < spans.Length; i += 2) z = Math.Max(z, Expo((v - spans[i]) / 0.4) * (1 - Expo((v - spans[i + 1]) / 0.4)));
        return 1 + 0.07 * z;
    }

    static void PushZoom(DrawingContext dc, double z) { dc.PushTransform(new ScaleTransform(z, z, W / 2.0, 1130)); }

    /// <summary>
    /// A monitor with a Windows 11-style desktop (wallpaper, taskbar, a chat window with one message received).
    /// Returns the window's message box; the screen clip stays pushed so the bar is cut at the screen edge like
    /// a real popup: the caller Pops it.
    /// </summary>
    static Rect Desktop(DrawingContext dc, string received, string inputLang)
    {
        var bez = new Rect(Scr.X - 18, Scr.Y - 18, Scr.Width + 36, Scr.Height + 36);
        var neck = new StreamGeometry();
        using (var g = neck.Open())
        {
            g.BeginFigure(new Point(W / 2.0 - 70, bez.Bottom - 2), true, true);
            g.LineTo(new Point(W / 2.0 + 70, bez.Bottom - 2), true, false);
            g.LineTo(new Point(W / 2.0 + 95, bez.Bottom + 76), true, false);
            g.LineTo(new Point(W / 2.0 - 95, bez.Bottom + 76), true, false);
        }
        neck.Freeze();
        dc.DrawGeometry(Br(0x3E3831), null, neck);
        dc.DrawRoundedRectangle(Br(0x4C463C), null, new Rect(W / 2.0 - 190, bez.Bottom + 72, 380, 18), 9, 9);
        dc.DrawRoundedRectangle(Br(0x000000, 0x50), null, new Rect(bez.X + 6, bez.Y + 22, bez.Width, bez.Height), 30, 30);
        dc.DrawRoundedRectangle(Br(0x0D0C0A), new Pen(Br(0xFFFFFF, 0x26), 2), bez, 28, 28);

        dc.PushClip(new RectangleGeometry(Scr, 8, 8));
        dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1D, 0x24, 0x3A), Color.FromRgb(0x3A, 0x2C, 0x4A), new Point(0, 0), new Point(1, 1)), null, Scr);
        Glow(dc, new Point(Scr.X + Scr.Width * 0.78, Scr.Y + Scr.Height * 0.3), 420, Color.FromArgb(0x55, 0x6C, 0x8C, 0xFF));
        Glow(dc, new Point(Scr.X + Scr.Width * 0.18, Scr.Y + Scr.Height * 0.85), 380, Color.FromArgb(0x40, 0xC9, 0xAE, 0x73));

        // taskbar: centred app icons (the chat app open), input language and clock on the right
        const double tbH = 54;
        var tb = new Rect(Scr.X, Scr.Bottom - tbH, Scr.Width, tbH);
        dc.DrawRectangle(Br(0x1C1C1C, 0xF2), null, tb);
        dc.DrawRectangle(Br(0xFFFFFF, 0x18), null, new Rect(tb.X, tb.Y, tb.Width, 1.5));
        uint[] icons = { 0xE8E6E1, 0x5B8DEF, 0xF2C14E, 0x4CAF7D, 0xC9AE73, 0x9B7BEA };
        double iw = 30, ig = 18, total = icons.Length * iw + (icons.Length - 1) * ig, ix = Scr.X + (Scr.Width - total) / 2;
        for (int i = 0; i < icons.Length; i++)
        {
            var r = new Rect(ix + i * (iw + ig), tb.Y + (tbH - iw) / 2 - 2, iw, iw);
            dc.DrawRoundedRectangle(Br(icons[i], 0xD8), null, r, 7, 7);
            if (i == 4) dc.DrawRoundedRectangle(Brass, null, new Rect(r.X + 8, tb.Bottom - 7, 14, 4), 2, 2);
        }
        var clock = Fmt("10:24", 20, Ink, FontWeights.Normal);
        var lang = Fmt(inputLang, 20, Ink, FontWeights.Normal);
        dc.DrawText(clock, new Point(tb.Right - 26 - clock.Width, tb.Y + (tbH - clock.Height) / 2));
        dc.DrawText(lang, new Point(tb.Right - 26 - clock.Width - 28 - lang.Width, tb.Y + (tbH - lang.Height) / 2));

        // the chat window: title bar with — ☐ ✕, one message received, the message box
        var win = new Rect(Scr.X + 46, Scr.Y + 30, Scr.Width - 92, Scr.Height - tbH - 56);
        dc.DrawRoundedRectangle(Br(0x000000, 0x60), null, new Rect(win.X, win.Y + 14, win.Width, win.Height), 14, 14);
        dc.DrawRoundedRectangle(Br(0x202020), new Pen(Br(0xFFFFFF, 0x1C), 1.5), win, 12, 12);
        dc.DrawRoundedRectangle(Brass, null, new Rect(win.X + 20, win.Y + 15, 22, 22), 6, 6);
        var title = Fmt("Chat", 22, Ink, FontWeights.Normal);
        dc.DrawText(title, new Point(win.X + 54, win.Y + 26 - title.Height / 2));
        string[] caps = { "—", "☐", "✕" };
        for (int i = 0; i < 3; i++)
        {
            var c = Fmt(caps[i], 20, Muted, FontWeights.Normal);
            dc.DrawText(c, new Point(win.Right - 38 - (2 - i) * 62 - c.Width / 2, win.Y + 26 - c.Height / 2));
        }
        dc.DrawRectangle(Br(0xFFFFFF, 0x12), null, new Rect(win.X, win.Y + 52, win.Width, 1));
        var msg = Fmt(received, 30, Ink, FontWeights.Normal);
        var bub = new Rect(win.X + 26, win.Y + 76, msg.Width + 44, msg.Height + 24);
        dc.DrawRoundedRectangle(Br(0x2F2F2F), null, bub, 22, 22);
        dc.DrawText(msg, new Point(bub.X + 22, bub.Y + 12));
        var box = new Rect(win.X + 22, win.Bottom - 22 - 84, win.Width - 44, 84);
        dc.DrawRoundedRectangle(Br(0x2B2B2B), new Pen(Br(0xFFFFFF, 0x16), 1.5), box, 42, 42);
        return box;
    }

    /// <summary>Text in the message box (on one baseline whatever the script); returns where it ends.</summary>
    static double BoxText(DrawingContext dc, Rect box, string text, Brush b)
    {
        var ft = Fmt(text, 40, b, FontWeights.Normal);
        double x = box.X + 34;
        dc.DrawText(ft, new Point(x, BaseY(box) - ft.Baseline));
        return x + ft.WidthIncludingTrailingWhitespace;
    }

    static double BaseY(Rect box) { return box.Y + 56; }

    static double Width(string s, double size) { return s.Length == 0 ? 0 : Fmt(s, size, Ink, FontWeights.Normal).WidthIncludingTrailingWhitespace; }

    /// <summary>
    /// Text turning from <paramref name="from"/> into <paramref name="to"/> (p 0 → 1), like the app's own motion but a
    /// bit more: what stays the same stays put, the old end fades and slides up, the new letters rise in one after
    /// another (each flashing brass as it lands), and a brass line sweeps under them. Returns where the text ends.
    /// </summary>
    static double SwapText(DrawingContext dc, string from, string to, double x, double baseY, double size, Brush b, double p)
    {
        if (p >= 1)
        {
            var all = Fmt(to, size, b, FontWeights.Normal);
            dc.DrawText(all, new Point(x, baseY - all.Baseline));
            return x + all.WidthIncludingTrailingWhitespace;
        }
        // the unchanged start, cut where a letter (with its marks) begins
        int common = 0;
        while (common < from.Length && common < to.Length && from[common] == to[common]) common++;
        int[] starts = StringInfo.ParseCombiningCharacters(to);
        int keep = common >= to.Length ? to.Length : 0;
        if (keep == 0) foreach (int s in starts) if (s <= common) keep = s;
        string prefix = to.Substring(0, keep);
        if (prefix.Length > 0) { var pf = Fmt(prefix, size, b, FontWeights.Normal); dc.DrawText(pf, new Point(x, baseY - pf.Baseline)); }
        double px = x + Width(prefix, size);

        string oldTail = from.Substring(Math.Min(keep, from.Length));
        double q = Expo(p / 0.3);
        if (oldTail.Length > 0 && q < 1)
        {
            var of = Fmt(oldTail, size, b, FontWeights.Normal);
            dc.PushOpacity(1 - q);
            dc.PushTransform(new TranslateTransform(0, -26 * q));
            dc.DrawText(of, new Point(px, baseY - of.Baseline));
            dc.Pop(); dc.Pop();
        }

        var news = new List<int>();
        foreach (int s in starts) if (s >= keep) news.Add(s);
        for (int i = 0; i < news.Count; i++)
        {
            int s = news[i], e = i + 1 < news.Count ? news[i + 1] : to.Length;
            string c = to.Substring(s, e - s);
            if (c.Trim().Length == 0) continue;
            double st = 0.1 + 0.4 * (news.Count == 1 ? 0 : (double)i / (news.Count - 1));
            double k = C01((p - st) / 0.45);
            if (k <= 0) continue;
            double o = Expo(k), cx = x + Width(to.Substring(0, s), size);
            var cf = Fmt(c, size, b, FontWeights.Normal);
            dc.PushTransform(new TranslateTransform(0, 26 * (1 - o)));
            dc.PushOpacity(o);
            dc.DrawText(cf, new Point(cx, baseY - cf.Baseline));
            dc.Pop(); dc.Pop();
        }

        double newW = Width(to, size) - Width(prefix, size);
        double sweep = Expo((p - 0.15) / 0.55), fade = 1 - C01((p - 0.8) / 0.2);
        if (sweep > 0 && fade > 0 && newW > 0)
        {
            dc.PushOpacity(fade);
            dc.DrawRoundedRectangle(Brass, null, new Rect(px, baseY + size * 0.42, newW * sweep, 4), 2, 2);
            dc.Pop();
        }
        return double.NaN; // still moving: no caret until the letters have landed
    }

    /// <summary>Something finished: the box outline flashes brass for a moment and a green ✓ pops in at its end.</summary>
    static void Done(DrawingContext dc, Rect box, double since)
    {
        if (since < 0) return;
        double flash = 1 - C01(since / 0.45);
        if (flash > 0)
        {
            dc.PushOpacity(flash);
            dc.DrawRoundedRectangle(null, new Pen(Brass, 3), box, box.Height / 2, box.Height / 2);
            dc.Pop();
        }
        double s = Back(since / 0.32);
        if (s <= 0) return;
        var c = new Point(box.Right - 50, box.Y + box.Height / 2);
        dc.PushTransform(new ScaleTransform(s, s, c.X, c.Y));
        dc.DrawEllipse(Br(0x3FA36B), null, c, 22, 22);
        var tick = new StreamGeometry();
        using (var g = tick.Open())
        {
            g.BeginFigure(new Point(c.X - 9, c.Y + 1), false, false);
            g.LineTo(new Point(c.X - 3, c.Y + 7), true, true);
            g.LineTo(new Point(c.X + 10, c.Y - 7), true, true);
        }
        tick.Freeze();
        dc.DrawGeometry(null, new Pen(Brushes.White, 4.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, tick);
        dc.Pop();
    }

    static void Karaoke(DrawingContext dc, double u, double t)
    {
        Title(dc, u, S2Chip, S2Title, S2Sub);
        string typedAll = "khob jai lai lai";
        const double type0 = 0.6, per = 0.1, pick = 2.9, space = 3.4;
        In(dc, u, 0.15, () =>
        {
            PushZoom(dc, Zoom(u, 1.2, 3.95));
            var box = Desktop(dc, Chat2, "ENG");
            double tx = box.X + 34, end;
            if (u >= space) end = SwapText(dc, typedAll, "ຂອບໃຈຫຼາຍໆ", tx, BaseY(box), 40, Ink, C01((u - space) / 0.45));
            else end = BoxText(dc, box, Typed(typedAll, u, type0, per), Ink);
            Caret(dc, end, box.Y + 20, 44, t, u < type0 + per * typedAll.Length);
            Done(dc, box, u - (space + 0.4));
            // the bar follows what's typed so far (the app's real options), above the box
            string[] items; int n = Typed(typedAll, u, type0, per).Length;
            if (n < 4) items = null;
            else if (n < 8) items = new[] { "ຂອບ", "ຄົບ", "ຄອບ", "khob" };
            else if (n < 16) items = new[] { "ຂອບໃຈ", "ຂອບໃຈຫຼາຍ", "khob jai" };
            else items = new[] { "ຂອບໃຈຫຼາຍໆ", "ຂອບໃຈຫຼາຍ", "khob jai lai lai" };
            double bo = items == null ? 0 : u < space ? Expo((u - (type0 + per * 3)) / 0.15) : 1 - C01((u - space) / 0.12);
            if (items != null) Bar(dc, box.X + 10, box.Y - 12, items, u >= pick ? 0 : -1, 32, bo, false, true);
            dc.Pop(); // the screen clip
            dc.Pop(); // the zoom
        });
        Caption(dc, u, Steps2);
    }

    static void LaoWords(DrawingContext dc, double u, double t)
    {
        Title(dc, u, S3Chip, S3Title, S3Sub);
        const double type0 = 0.6, per = 0.15, space = 2.9, type2 = 3.6, per2 = 0.13, fix = 4.6;
        In(dc, u, 0.15, () =>
        {
            PushZoom(dc, Zoom(u, 1.0, 3.35, 4.3, 5.6));
            var box = Desktop(dc, Chat3, "ລາວ");
            double tx = box.X + 34, by = BaseY(box), end;
            // ສະບ → pick ສະບາຍດີ; then ຂອບໄຈ is typed and its ໄຈ becomes ໃຈ by itself
            if (u < space) end = BoxText(dc, box, Typed("ສະບ", u, type0, per), Ink);
            else if (u < type2) end = SwapText(dc, "ສະບ", "ສະບາຍດີ ", tx, by, 40, Ink, C01((u - space) / 0.45));
            else if (u < fix) end = BoxText(dc, box, "ສະບາຍດີ " + Typed("ຂອບໄຈ", u, type2, per2), Ink);
            else
            {
                double hx = tx + Width("ສະບາຍດີ ຂອບ", 40), hw = Width("ໃຈ", 40), o = Expo((u - fix - 0.2) / 0.3);
                dc.DrawRoundedRectangle(Br(0xC9AE73, (byte)(0x2C * o)), null, new Rect(hx - 5, box.Y + 12, hw + 10, 62), 10, 10);
                end = SwapText(dc, "ສະບາຍດີ ຂອບໄຈ", "ສະບາຍດີ ຂອບໃຈ", tx, by, 40, Ink, C01((u - fix) / 0.45));
                dc.DrawRoundedRectangle(Brass, null, new Rect(hx, box.Y + 72, hw * o, 4), 2, 2);
            }
            Caret(dc, end, box.Y + 20, 44, t, u < type2 + per2 * 5);
            Done(dc, box, u - (fix + 0.4));
            string sofar = Typed("ສະບ", u, type0, per);
            double bo = sofar.Length < 3 ? 0 : u < space ? Expo((u - (type0 + per * 3)) / 0.15) : 1 - C01((u - space) / 0.12);
            if (sofar.Length == 3) Bar(dc, box.X + 10, box.Y - 12, new[] { "ສະບາຍ", "ສະບາຍດີ", "ສະບັບ", "ສະບູ" }, u >= 2.55 ? 1 : u >= 2.2 ? 0 : -1, 32, bo, false, true);
            dc.Pop();
            dc.Pop();
        });
        Caption(dc, u, Steps3);
    }

    static void EnglishThai(DrawingContext dc, double u, double t)
    {
        Title(dc, u, S4Chip, S4Title, S4Sub);
        const double type0 = 0.6, per = 0.085, accept = 2.5, thai = 3.1, type2 = 3.2, per2 = 0.13, space = 4.9;
        In(dc, u, 0.15, () =>
        {
            PushZoom(dc, Zoom(u, 1.4, 3.0, 3.5, 5.45));
            var box = Desktop(dc, Chat4, u >= thai ? "ไทย" : "ENG");
            double tx = box.X + 34, by = BaseY(box), end;
            // English: grey completion after the caret, → finishes it; then Thai: ขอบ → ขอบคุณ
            const string en = "See you tomorrow ";
            if (u < accept)
            {
                string typed = Typed("See you tomo", u, type0, per);
                end = BoxText(dc, box, typed, Ink);
                if (typed.Length == 12)
                {
                    var g = Fmt("rrow", 40, Br(0xA9A193, 0xB0), FontWeights.Normal);
                    dc.PushOpacity(Expo((u - (type0 + per * 12)) / 0.2));
                    dc.DrawText(g, new Point(end, by - g.Baseline));
                    dc.Pop();
                    end -= 8;
                }
            }
            else if (u < type2) end = SwapText(dc, "See you tomo", en, tx, by, 40, Ink, C01((u - accept) / 0.45));
            else if (u < space) end = BoxText(dc, box, en + Typed("ขอบ", u, type2, per2), Ink);
            else end = SwapText(dc, en + "ขอบ", en + "ขอบคุณ", tx, by, 40, Ink, C01((u - space) / 0.45));
            Caret(dc, end, box.Y + 20, 44, t, u < type2 + per2 * 3);
            Done(dc, box, u - (space + 0.4));
            double shown = type2 + per2 * 3;
            double bo = u < shown ? 0 : u < space ? Expo((u - shown) / 0.15) : 1 - C01((u - space) / 0.12);
            Bar(dc, tx - 24 + Width(en, 40), box.Y - 12, new[] { "ขอบฟ้า", "ขอบคุณ", "ขอบเขต", "ขอบใจ" }, u >= 4.5 ? 1 : u >= 4.2 ? 0 : -1, 32, bo, false, true, Scr.Right - 14);
            dc.Pop();
            dc.Pop();
        });
        Caption(dc, u, Steps4);
    }

    static void Ending(DrawingContext dc, double u)
    {
        double pop = Back((u - 0.05) / 0.6);
        if (u > 0.05)
        {
            dc.PushOpacity(C01((u - 0.05) / 0.25));
            dc.PushTransform(new ScaleTransform(0.8 + 0.2 * pop, 0.8 + 0.2 * pop, W / 2.0, 620));
            Wordmark(dc, W / 2.0, 620, 190, Ink);
            dc.Pop(); dc.Pop();
        }
        In(dc, u, 0.35, () => Center(dc, "Lao Predictive Text", 56, Ink, FontWeights.SemiBold, 780));
        In(dc, u, 0.5, () => Badge(dc, Version, W / 2.0, 878, 28));
        for (int i = 0; i < S5Lines.Length; i++)
        {
            int k = i;
            In(dc, u, 0.8 + 0.18 * i, () =>
            {
                var ft = Fmt(S5Lines[k], 40, Ink, FontWeights.Normal);
                double x = 150, y = 1010 + k * 82;
                dc.DrawEllipse(Brass, null, new Point(x - 30, y + ft.Height / 2), 9, 9);
                dc.DrawText(ft, new Point(x, y));
            });
        }
        In(dc, u, 1.5, () =>
        {
            var ft = Fmt(Cta, 46, InkDark, FontWeights.SemiBold);
            double w = ft.Width + 100, h = ft.Height + 46, x = (W - w) / 2, y = 1385;
            double breathe = 1 + 0.025 * Math.Sin(Math.Max(0, u - 2.1) * 4.2);
            dc.PushTransform(new ScaleTransform(breathe, breathe, W / 2.0, y + h / 2));
            dc.DrawRoundedRectangle(PaperB, null, new Rect(x, y, w, h), h / 2, h / 2);
            dc.DrawText(ft, new Point(x + 50, y + 23));
            dc.Pop();
        });
        In(dc, u, 1.7, () => Center(dc, CtaSmall, 34, Muted, FontWeights.Normal, 1525));
    }

    // ---------------- the Facebook post (4:5) ----------------

    static void Post(DrawingContext dc)
    {
        const int PW = 1080, PH = 1350;
        Background(dc, 2.0, PW, PH);
        Wordmark(dc, PW / 2.0, 108, 96, Ink);
        var name = Fmt("Lao Predictive Text", 34, Ink, FontWeights.SemiBold);
        var badge = Fmt(Version, 22, InkDark, FontWeights.Bold);
        double rowW = name.Width + 18 + badge.Width + 30, rx = (PW - rowW) / 2;
        dc.DrawText(name, new Point(rx, 172));
        dc.DrawRoundedRectangle(Yellow, null, new Rect(rx + name.Width + 18, 177, badge.Width + 30, badge.Height + 10), 12, 12);
        dc.DrawText(badge, new Point(rx + name.Width + 33, 182));
        var pc = Fmt(ForPc, 24, Brass, FontWeights.SemiBold);
        double pw = pc.Width + 40;
        dc.DrawRoundedRectangle(Br(0xC9AE73, 0x22), new Pen(Br(0xC9AE73, 0x66), 1.5), new Rect((PW - pw) / 2, 250, pw, pc.Height + 12), 18, 18);
        dc.DrawText(pc, new Point((PW - pc.Width) / 2, 256));
        double hh = Center(dc, PostHead, 60, Ink, FontWeights.SemiBold, 298, PW, 980);
        Center(dc, PostSub, 30, Muted, FontWeights.Normal, 304 + hh, PW, 980);

        for (int i = 0; i < 4; i++)
        {
            double x = i % 2 == 0 ? 50 : 555, y = i < 2 ? 452 : 802, w = 475, h = 336;
            dc.DrawRoundedRectangle(Br(0xFFFFFF, 0x10), new Pen(Br(0xFFFFFF, 0x24), 2), new Rect(x, y, w, h), 30, 30);
            var num = Fmt("0" + (i + 1), 22, Brass, FontWeights.Bold);
            dc.DrawText(num, new Point(x + 30, y + 26));
            dc.DrawText(Fmt(Tiles[i, 0], 38, Ink, FontWeights.SemiBold), new Point(x + 30, y + 58));
            dc.DrawText(Fmt(Tiles[i, 1], 24, Muted, FontWeights.Normal, null, w - 60), new Point(x + 30, y + 116));
            Mini(dc, i, new Rect(x + 22, y + 168, w - 44, h - 190));
        }

        double bx = 50;
        var bf = new List<FormattedText>();
        double bw = 0;
        foreach (string s in PostBadges) { var f = Fmt(s, 26, Ink, FontWeights.Normal); bf.Add(f); bw += f.Width + 70; }
        bx = (PW - bw - 20 * (PostBadges.Length - 1)) / 2;
        foreach (var f in bf)
        {
            dc.DrawRoundedRectangle(Br(0xFFFFFF, 0x10), null, new Rect(bx, 1158, f.Width + 70, 54), 27, 27);
            dc.DrawEllipse(Brass, null, new Point(bx + 28, 1185), 7, 7);
            dc.DrawText(f, new Point(bx + 46, 1185 - f.Height / 2));
            bx += f.Width + 70 + 20;
        }
        var cta = Fmt(PostCta, 34, InkDark, FontWeights.SemiBold);
        double cw = cta.Width + 80, cx = (PW - cw) / 2;
        dc.DrawRoundedRectangle(PaperB, null, new Rect(cx, 1240, cw, cta.Height + 34), 36, 36);
        dc.DrawText(cta, new Point(cx + 40, 1257));
    }

    /// <summary>The small picture in each feature tile.</summary>
    static void Mini(DrawingContext dc, int which, Rect r)
    {
        var inner = new Rect(r.X, r.Y, r.Width, 70);
        dc.DrawRoundedRectangle(Br(0x15130F, 0xF0), new Pen(Br(0xFFFFFF, 0x20), 1.5), inner, 20, 20);
        double ty = inner.Y + 35;
        switch (which)
        {
            case 0:
                {
                    var a = Fmt("khob jai lai lai", 30, Ink, FontWeights.Normal);
                    dc.DrawText(a, new Point(inner.X + 24, ty - a.Height / 2));
                    Bar(dc, inner.X, inner.Bottom + 14, new[] { "ຂອບໃຈຫຼາຍໆ", "ຂອບໃຈຫຼາຍ" }, 0, 28, 1);
                    break;
                }
            case 1:
                {
                    var a = Fmt("ສະບ", 32, Ink, FontWeights.Normal);
                    dc.DrawText(a, new Point(inner.X + 24, ty - a.Height / 2));
                    dc.DrawRoundedRectangle(Brass, null, new Rect(inner.X + 28 + a.Width, ty - 18, 3, 36), 1.5, 1.5);
                    Bar(dc, inner.X, inner.Bottom + 14, new[] { "ສະບາຍ", "ສະບາຍດີ", "ສະບັບ" }, 1, 28, 1);
                    break;
                }
            case 2:
                {
                    var a = Fmt("ຂອບໄຈ", 32, Muted, FontWeights.Normal);
                    var arrow = Fmt("→", 30, Brass, FontWeights.SemiBold);
                    var b1 = Fmt("ຂອບ", 32, Ink, FontWeights.Normal);
                    var b2 = Fmt("ໃຈ", 32, Brass, FontWeights.SemiBold);
                    double x = inner.X + 24;
                    dc.DrawText(a, new Point(x, ty - a.Height / 2)); x += a.Width + 24;
                    dc.DrawText(arrow, new Point(x, ty - arrow.Height / 2)); x += arrow.Width + 24;
                    dc.DrawText(b1, new Point(x, ty - b1.Height / 2)); x += b1.WidthIncludingTrailingWhitespace;
                    dc.DrawText(b2, new Point(x, ty - b2.Height / 2));
                    dc.DrawRoundedRectangle(Brass, null, new Rect(x, ty + 22, b2.Width, 4), 2, 2);
                    var note = Fmt("✓ " + S3Fixed, 26, Green, FontWeights.SemiBold);
                    dc.DrawText(note, new Point(inner.X + 4, inner.Bottom + 24));
                    break;
                }
            case 3:
                {
                    var a = Fmt("see you to", 30, Ink, FontWeights.Normal);
                    var g = Fmt("morrow", 30, Br(0xA9A193, 0xB0), FontWeights.Normal);
                    dc.DrawText(a, new Point(inner.X + 24, ty - a.Height / 2));
                    double x = inner.X + 24 + a.WidthIncludingTrailingWhitespace;
                    dc.DrawRoundedRectangle(Brass, null, new Rect(x + 1, ty - 17, 3, 34), 1.5, 1.5);
                    dc.DrawText(g, new Point(x + 6, ty - g.Height / 2));
                    var th = new Rect(inner.X, inner.Bottom + 14, inner.Width, 62);
                    dc.DrawRoundedRectangle(Br(0x15130F, 0xF0), new Pen(Br(0xFFFFFF, 0x20), 1.5), th, 20, 20);
                    var t1 = Fmt("ขอบ", 30, Muted, FontWeights.Normal);
                    var t2 = Fmt("→  ขอบคุณ", 30, Ink, FontWeights.Normal);
                    double my = th.Y + 31;
                    dc.DrawText(t1, new Point(th.X + 24, my - t1.Height / 2));
                    dc.DrawText(t2, new Point(th.X + 44 + t1.Width, my - t2.Height / 2));
                    break;
                }
        }
    }
}
