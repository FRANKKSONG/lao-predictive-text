using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PredictiveText.Ui;

namespace PredictiveText
{
    /// <summary>
    /// First start: what the app does (with a small animation), Light or Dark (dark first), which languages (English
    /// recommended), the keys and a box to try them, how to teach it words, a few cautions, how to report problems
    /// and the privacy promise. English or Lao with the switch at the bottom left.
    /// </summary>
    internal partial class WelcomeWindow : Window
    {
        /// <summary>This app's version (0.38.7): the welcome shows once for every new one, also when updating.</summary>
        public static string AppVersion { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }

        readonly Settings s;
        int step;
        readonly FrameworkElement[] steps;
        bool dark = true;
        // Someone updating (they've seen a welcome before): Skip changes nothing, and Finish only changes what they changed here.
        readonly bool returning;
        readonly bool startDark, startEn, startLo, startTh;

        public WelcomeWindow(Settings settings)
        {
            s = settings;
            InitializeComponent();
            steps = new FrameworkElement[] { Step0, Step1, Step2, Step3, Step4, Step5, Step6 };
            BetaText.Text = "Beta " + AppVersion;
            returning = s.Welcomed > 0 || s.WelcomedVersion != null;
            // Someone already using the app (settings saved before, or the welcome opened again from Settings) starts
            // from what they have; a fresh install starts dark, with English as recommended.
            bool existing = s.Welcomed > 0 || System.IO.File.Exists(Paths.Settings);
            if (existing)
            {
                LangEnglish.IsChecked = s.EnglishWords;
                LangLao.IsChecked = s.LaoWords || s.KaraokeToLao;
                LangThai.IsChecked = s.ThaiWords;
            }
            // A new install starts dark; someone updating starts from the look they see now.
            dark = returning ? (s.Mode == "Dark" || (s.Mode != "Light" && Theme.SystemIsDark())) : s.Mode != "Light";
            startDark = dark;
            startEn = LangEnglish.IsChecked == true; startLo = LangLao.IsChecked == true; startTh = LangThai.IsChecked == true;
            (dark ? LookDark : LookLight).IsChecked = true;
            Paint();
            Localizer.Language = s.UiLanguage;
            (s.UiLanguage == "lo" ? UiLao : UiEnglish).IsChecked = true;
            Loaded += delegate
            {
                Localizer.Apply(this);
                Show(0);
                Motion.FadeIn(Frame, 300);
                StartSplash();
            };
            PreviewKeyDown += delegate (object o, KeyEventArgs e) { if (splashOn) { SkipSplash(); e.Handled = true; } };
            TryBox.GotKeyboardFocus += delegate { Engine.Practice = new WindowInteropHelper(this).Handle; };
            Closed += delegate { Engine.Practice = IntPtr.Zero; demo.Stop(); teach.Stop(); EndSplash(); };
        }

        /// <summary>For screenshots: show step <paramref name="i"/>.</summary>
        internal void DevStep(int i) { EndSplash(); Show(i); }

        /// <summary>For screenshots: the ສະບາຍດີ splash at <paramref name="t"/> seconds.</summary>
        internal void DevSplash(double t)
        {
            demo.Stop(); teach.Stop();
            if (HelloStroke.Data == null) BuildSplash();
            Splash.Visibility = Visibility.Visible;
            SetSplash(t);
        }

        /// <summary>For screenshots: the teaching animation after frame <paramref name="frame"/>.</summary>
        internal void DevTeach(int frame)
        {
            EndSplash();
            Show(4, false);
            teach.Stop();
            Instant = true;
            for (int k = 0; k <= frame; k++) teach.Frames[k](this);
            Instant = false;
        }

        void Drag(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed && !(e.OriginalSource is TextBox)) try { DragMove(); } catch { }
        }

        // ---------- look ----------

        static SolidColorBrush B(uint argb)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
            b.Freeze();
            return b;
        }

        /// <summary>The welcome screen's colors for dark or light (Arc-like soft gradients in the ຄໍານໍາ colors).</summary>
        void Paint()
        {
            var r = Resources;
            var bg = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            uint[] stops = dark ? new uint[] { 0xFF1B1915u, 0xFF221F1Au, 0xFF2D2519u, 0xFF25213Au } : new uint[] { 0xFFFBE7D6u, 0xFFF7F0E3u, 0xFFEFE0BEu, 0xFFE3DAF2u };
            double[] at = { 0, 0.38, 0.72, 1 };
            for (int i = 0; i < 4; i++) bg.GradientStops.Add(new GradientStop(B(stops[i]).Color, at[i]));
            bg.Freeze();
            r["WBg"] = bg;
            r["WFrameBorder"] = B(dark ? 0x33FFFFFFu : 0x1F000000u);
            r["WCard"] = B(dark ? 0x14FFFFFFu : 0x8CFFFFFFu);
            r["WCardBorder"] = B(dark ? 0x22FFFFFFu : 0x66FFFFFFu);
            r["WInk"] = B(dark ? 0xFFF3EFE6u : 0xFF1F1D19u);
            r["WMuted"] = B(dark ? 0xFFA9A193u : 0xFF6B6559u);
            r["WBrass"] = B(dark ? 0xFFC9AE73u : 0xFFB89B5Eu);
            r["WKey"] = B(dark ? 0xFF2A2722u : 0xFFFFFFFFu);
            r["WKeyBorder"] = B(dark ? 0xFF3D3830u : 0xFFD9D2C3u);
            r["WPill"] = B(dark ? 0xFFF3EFE6u : 0xFF1F1D19u);
            r["WPillText"] = B(dark ? 0xFF1F1D19u : 0xFFFFFFFFu);
            r["WSoft"] = B(dark ? 0x1FFFFFFFu : 0x14000000u);
            r["WChoice"] = B(dark ? 0x12FFFFFFu : 0xB3FFFFFFu);
            r["WChoiceBorder"] = B(dark ? 0x2EFFFFFFu : 0x26000000u);
            r["WSwitch"] = B(dark ? 0x1AFFFFFFu : 0x1A000000u);
            r["WSwitchOn"] = B(dark ? 0x33FFFFFFu : 0xFFFFFFFFu);
            r["WInput"] = B(dark ? 0xFF1A1814u : 0xFFFFFFFFu);
            r["WCaution"] = B(dark ? 0xFF2E2615u : 0xFFFFF6E5u);
            r["WCautionBorder"] = B(dark ? 0xFF6B5320u : 0xFFE8C98Au);
            r["WCautionText"] = B(dark ? 0xFFE9D9B0u : 0xFF5A4310u);
            r["WSafe"] = B(dark ? 0xFF1C2A22u : 0xFFEAF6EEu);
            r["WSafeBorder"] = B(dark ? 0xFF2F5A44u : 0xFFA9D8B8u);
            try
            {
                var wm = new BitmapImage(new Uri("pack://application:,,,/Ui/wordmark-" + (dark ? "dark" : "light") + ".png"));
                wm.Freeze();
                Wordmark.Source = wm;
            }
            catch { }
            if (steps != null) Show(step, false);
        }

        void Look_Checked(object sender, RoutedEventArgs e)
        {
            if (s == null) return;
            dark = LookDark.IsChecked == true;
            Paint();
        }

        // ---------- steps ----------

        void Show(int i, bool animate = true)
        {
            int was = step;
            step = Math.Max(0, Math.Min(steps.Length - 1, i));
            for (int k = 0; k < steps.Length; k++) steps[k].Visibility = k == step ? Visibility.Visible : Visibility.Collapsed;
            if (animate && (was != step || !IsLoaded)) Motion.Enter(steps[step], 14, 240);
            uint now = dark ? 0xFFF3EFE6u : 0xFF1F1D19u, done = dark ? 0xFF8F887Bu : 0xFF8A8374u, next = dark ? 0xFF6E685Du : 0xFFA9A293u;
            for (int k = 0; k < StepList.Children.Count; k++)
            {
                var t = (TextBlock)StepList.Children[k];
                t.FontWeight = k == step ? FontWeights.SemiBold : FontWeights.Normal;
                t.Foreground = B(k == step ? now : k < step ? done : next);
            }
            BackButton.Visibility = step == 0 ? Visibility.Collapsed : Visibility.Visible;
            NextButton.Content = Localizer.T(step == steps.Length - 1 ? "Start typing" : "Next");
            // The little animation only runs while its step is showing.
            if (step == 0) demo.Start(this); else demo.Stop();
            if (step == 4) teach.Start(this); else teach.Stop();
            if (step == 3) Dispatcher.BeginInvoke(new Action(() => TryBox.Focus()), DispatcherPriority.Input);
        }

        void Next_Click(object sender, RoutedEventArgs e)
        {
            if (step < steps.Length - 1) Show(step + 1);
            else Finish(false);
        }

        void Back_Click(object sender, RoutedEventArgs e) { Show(step - 1); }

        void Skip_Click(object sender, RoutedEventArgs e)
        {
            if (!returning) { Finish(false); return; } // a new install still gets the recommended setup
            Seen();
            Close();
        }

        void Seen()
        {
            s.Welcomed = 1;
            Version seen;
            if (!Version.TryParse(s.WelcomedVersion ?? "", out seen) || Version.Parse(AppVersion) > seen)
                s.WelcomedVersion = AppVersion; // keeps the newest one you've seen
            s.Save();
        }

        void UiLanguage_Checked(object sender, RoutedEventArgs e)
        {
            if (s == null || steps == null) return;
            s.UiLanguage = UiLao.IsChecked == true ? "lo" : "en";
            Localizer.Language = s.UiLanguage;
            Localizer.Apply(this);
            Show(step, false);
        }

        /// <summary>Apply the look and the languages, remember the welcome was seen, and close.</summary>
        void Finish(bool openSettings)
        {
            bool en = LangEnglish.IsChecked == true, lo = LangLao.IsChecked == true, th = LangThai.IsChecked == true;
            if (!en && !lo && !th) en = true; // nothing picked: English, as recommended
            // Only what was changed here (someone updating keeps their finer choices, like inline completion off).
            if (!returning || en != startEn) { s.EnglishWords = s.EnglishNextWord = s.EnglishInline = en; }
            if (!returning || lo != startLo) { s.LaoWords = s.LaoNextWord = s.LaoInline = lo; s.KaraokeToLao = s.LaoCheck = s.LaoAutoFix = lo; }
            if (!returning || th != startTh) s.ThaiWords = s.ThaiNextWord = s.ThaiInline = th;
            if (!returning || dark != startDark) s.Mode = dark ? "Dark" : "Light";
            Seen();
            Close();
            if (openSettings) Program.OpenSettings();
        }

        // ---------- the little animations (first step, and teaching a word) ----------

        static bool Instant; // screenshots: fades jump to the end

        static void Appear(UIElement e)
        {
            if (Instant) { e.BeginAnimation(UIElement.OpacityProperty, null); e.Opacity = 1; }
            else Motion.FadeIn(e, 220);
        }

        static void Vanish(UIElement e)
        {
            e.BeginAnimation(UIElement.OpacityProperty, null); // a finished fade-in would otherwise keep it visible
            e.Opacity = 0;
        }

        static void Type(List<Action<WelcomeWindow>> f, string word, Func<WelcomeWindow, TextBlock> box)
        {
            for (int i = 1; i <= word.Length; i++)
            {
                string part = word.Substring(0, i);
                f.Add(x => box(x).Text = part);
            }
        }

        static void Wait(List<Action<WelcomeWindow>> f, int n) { for (int i = 0; i < n; i++) f.Add(x => { }); }

        /// <summary>
        /// "khob jai" typed letter by letter, the bar fading in, ↓ and → moving the pick, Space putting ຂອບໃຈ in, and
        /// again.
        /// </summary>
        static List<Action<WelcomeWindow>> FirstStepFrames()
        {
            var f = new List<Action<WelcomeWindow>>();
            string typed = "khob jai";
            f.Add(x => { x.DemoText.Text = ""; Vanish(x.DemoBar); x.DemoKey.Text = ""; Pick(x, 0); });
            for (int i = 1; i <= typed.Length; i++)
            {
                string part = typed.Substring(0, i);
                f.Add(x => x.DemoText.Text = part);
                if (i == 4) f.Add(x => Appear(x.DemoBar));
            }
            Wait(f, 1);
            f.Add(x => { x.DemoKey.Text = "↓"; Pick(x, 1); });
            f.Add(x => { x.DemoKey.Text = "→"; Pick(x, 2); });
            f.Add(x => { x.DemoKey.Text = "←"; Pick(x, 1); });
            f.Add(x => { x.DemoKey.Text = "Space"; });
            f.Add(x => { x.DemoText.Text = "ຂອບໃຈ"; Vanish(x.DemoBar); x.DemoKey.Text = "✓"; });
            Wait(f, 3);
            return f;
        }

        static void Pick(WelcomeWindow x, int which)
        {
            var on = B(0xFF3A372Fu);
            x.DemoPick1.Background = which == 1 ? on : Brushes.Transparent;
            x.DemoPick2.Background = which == 2 ? on : Brushes.Transparent;
        }

        /// <summary>
        /// Teaching one word: "haeng" gives the wrong Lao, it's taught once (haeng → ແຫ້ງ) in Settings, and the next
        /// time ແຫ້ງ comes first.
        /// </summary>
        static List<Action<WelcomeWindow>> TeachFrames()
        {
            var f = new List<Action<WelcomeWindow>>();
            f.Add(x =>
            {
                x.TeachText.Text = ""; Vanish(x.TeachBar); Vanish(x.TeachForm); x.TeachLao.Text = ""; x.TeachDone.Text = "";
                x.TeachPick1.Background = Brushes.Transparent;
                x.TeachCaption.Text = Localizer.T("Type it your way");
            });
            Type(f, "haeng", x => x.TeachText);                                                    // 1-5
            f.Add(x => { x.TeachWord1.Text = "ແຮງ"; x.TeachWord2.Text = "ແຫງ"; Appear(x.TeachBar); x.TeachCaption.Text = Localizer.T("Not the Lao you meant?"); }); // 6
            Wait(f, 3);                                                                             // 7-9
            f.Add(x => { Vanish(x.TeachBar); Appear(x.TeachForm); x.TeachCaption.Text = Localizer.T("Teach it once, in Settings"); }); // 10
            Wait(f, 1);                                                                             // 11
            foreach (string s in new[] { "ແ", "ແຫ", "ແຫ້", "ແຫ້ງ" }) { string t = s; f.Add(x => x.TeachLao.Text = t); } // 12-15
            f.Add(x => x.TeachDone.Text = "✓ " + Localizer.T("Learned"));                          // 16
            Wait(f, 2);                                                                             // 17-18
            f.Add(x => { x.TeachText.Text = ""; x.TeachCaption.Text = Localizer.T("Next time, it comes first"); }); // 19
            Type(f, "haeng", x => x.TeachText);                                                    // 20-24
            f.Add(x => { x.TeachWord1.Text = "ແຫ້ງ"; x.TeachWord2.Text = "ແຮງ"; x.TeachPick1.Background = B(0xFF3A372Fu); Appear(x.TeachBar); }); // 25
            Wait(f, 2);                                                                             // 26-27
            f.Add(x => { x.TeachText.Text = "ແຫ້ງ"; Vanish(x.TeachBar); });                          // 28
            Wait(f, 4);                                                                             // 29-32
            return f;
        }

        readonly Demo demo = new Demo(FirstStepFrames(), 260);
        readonly Demo teach = new Demo(TeachFrames(), 300);

        /// <summary>Plays frames on one small timer, only while its step is showing.</summary>
        sealed class Demo
        {
            DispatcherTimer timer;
            WelcomeWindow w;
            int frame;
            readonly int ms;
            public readonly List<Action<WelcomeWindow>> Frames;

            public Demo(List<Action<WelcomeWindow>> frames, int ms) { Frames = frames; this.ms = ms; }

            public void Start(WelcomeWindow window)
            {
                w = window;
                if (timer == null)
                {
                    timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                    timer.Tick += delegate
                    {
                        Frames[frame](w);
                        frame = (frame + 1) % Frames.Count;
                    };
                }
                if (!timer.IsEnabled) { frame = 0; timer.Start(); }
            }

            public void Stop() { if (timer != null) timer.Stop(); }
        }

        // ---------- ສະບາຍດີ: the word is written in, filled, and the welcome appears ----------

        const double DrawEnd = 1.9, OutStart = 3.1, OutEnd = 3.7;
        readonly System.Diagnostics.Stopwatch splashClock = new System.Diagnostics.Stopwatch();
        double splashJump;
        bool splashOn;

        void BuildSplash()
        {
            var font = new FontFamily(new Uri("pack://application:,,,/"), "./Ui/fonts/#Noto Sans Lao");
            var text = new FormattedText("ສະບາຍດີ", CultureInfo.GetCultureInfo("lo-LA"), FlowDirection.LeftToRight,
                new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 118, Brushes.Black, 1.0);
            Geometry g = text.BuildGeometry(new Point(0, 0));
            // The dash pattern starts again on every outline, so the longest outline sets how long the dash must be.
            double longest = 1;
            foreach (PathFigure fig in g.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute).Figures)
            {
                double len = 0; Point p = fig.StartPoint;
                foreach (PathSegment seg in fig.Segments)
                {
                    var poly = seg as PolyLineSegment;
                    if (poly != null) foreach (Point q in poly.Points) { len += (q - p).Length; p = q; }
                    var line = seg as LineSegment;
                    if (line != null) { len += (line.Point - p).Length; p = line.Point; }
                }
                len += (fig.StartPoint - p).Length;
                longest = Math.Max(longest, len);
            }
            g.Freeze();
            HelloFill.Data = g;
            HelloStroke.Data = g;
            dash = longest / HelloStroke.StrokeThickness + 1;
            HelloStroke.StrokeDashArray = new DoubleCollection { dash, dash };
        }

        double dash;

        static double Clamp01(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        static double Smooth(double v) { v = Clamp01(v); return v * v * (3 - 2 * v); }
        static double Out(double v) { v = 1 - Clamp01(v); return 1 - v * v * v; }

        /// <summary>The splash at <paramref name="t"/> seconds (drawn the same way every frame, so it can be screenshot).</summary>
        void SetSplash(double t)
        {
            HelloStroke.StrokeDashOffset = dash * (1 - Smooth(t / DrawEnd));
            HelloFill.Opacity = Smooth((t - 1.3) / 1.0);
            HelloStroke.Opacity = 1 - Smooth((t - 2.0) / 0.7);
            double sub = Out((t - 1.9) / 0.6);
            HelloSub.Opacity = sub;
            HelloSubMove.Y = 8 * (1 - sub);
            double gone = Smooth((t - OutStart) / (OutEnd - OutStart));
            double scale = (0.94 + 0.06 * Out(t / 2.4)) * (1 + 0.05 * gone);
            HelloBox.RenderTransform = new ScaleTransform(scale, scale);
            Splash.Opacity = 1 - gone;
            Main.Opacity = gone;
        }

        void StartSplash()
        {
            try { BuildSplash(); } catch { return; } // no splash rather than no welcome
            splashOn = true;
            splashJump = 0;
            Main.IsHitTestVisible = false;
            Splash.Visibility = Visibility.Visible;
            SetSplash(0);
            splashClock.Restart();
            CompositionTarget.Rendering += SplashTick;
        }

        void SplashTick(object sender, EventArgs e)
        {
            double t = splashClock.Elapsed.TotalSeconds + splashJump;
            SetSplash(t);
            if (t >= OutEnd) EndSplash();
        }

        void SkipSplash()
        {
            double t = splashClock.Elapsed.TotalSeconds + splashJump;
            if (t < OutStart) splashJump += OutStart - t;
        }

        void Splash_Click(object sender, MouseButtonEventArgs e) { SkipSplash(); e.Handled = true; }

        /// <summary>Stops the splash (its per-frame work ends here) and shows the welcome.</summary>
        void EndSplash()
        {
            CompositionTarget.Rendering -= SplashTick;
            splashClock.Stop();
            splashOn = false;
            Splash.Visibility = Visibility.Collapsed;
            Splash.Opacity = 1;
            Main.Opacity = 1;
            Main.IsHitTestVisible = true;
        }
    }
}
