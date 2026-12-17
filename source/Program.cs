using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using PredictiveText.Ui;
using Drawing = System.Drawing;

namespace PredictiveText
{
    /// <summary>
    /// One background process. Started with --background at sign-in (no window). Starting the exe
    /// again (Start menu) just asks the running copy to show Settings; --quit asks it to exit.
    /// </summary>
    internal static class Program
    {
        static Engine engine;
        static Settings settings;
        static SettingsWindow window;
        static Tray tray;
        static DispatcherTimer applyTimer;

        /// <summary>Errors go to %APPDATA%\PredictiveText\errors.log (what went wrong and where, never what you typed).</summary>
        static void LogError(Exception ex)
        {
            if (ex == null) return;
            try
            {
                string path = Path.Combine(Paths.Dir, "errors.log");
                if (File.Exists(path) && new FileInfo(path).Length > 200000) File.Delete(path);
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + ex.GetType().Name + "\r\n" + ex.StackTrace + "\r\n\r\n");
            }
            catch { }
        }

        /// <summary>Dev: suggestions for Thai/Lao typed without spaces, the way the engine finds them (LaoSuggest.RunCompletions), shown as "replaced part → word".</summary>
        internal static System.Collections.Generic.List<string> DevRun(Model model, Karaoke karaoke, string run)
        {
            var b = Segmenter.Boundaries(run);
            int from;
            var got = LaoSuggest.RunCompletions(model, karaoke, run, pos =>
            {
                int j = b.IndexOf(pos);
                string c1 = j >= 1 ? run.Substring(b[j - 1], pos - b[j - 1]) : null;
                string c2 = j >= 2 ? run.Substring(b[j - 2], b[j - 1] - b[j - 2]) : null;
                return new[] { c1, c2 };
            }, 6, null, out from);
            return got;
        }

        [STAThread] // WPF needs it: keep it right on Main
        static void Main(string[] args)
        {
            if (args.Length >= 1 && args[0].StartsWith("--dev-")) { DevShots.Run(args); return; }

            bool background = args.Contains("--background");
            bool quit = args.Contains("--quit");
            // A test copy with its own data folder (PT_DEV_DIR) runs beside the installed one and leaves it alone.
            string copy = Environment.GetEnvironmentVariable("PT_DEV_DIR") == null ? "" : ".Dev";
            var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "PredictiveText.ShowSettings" + copy);
            var quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "PredictiveText.Quit" + copy);

            bool created;
            using (var mutex = new Mutex(true, "PredictiveText.SingleInstance" + copy, out created))
            {
                // Started again by itself (after restoring a backup): wait for the old copy to finish quitting.
                if (!created && args.Contains("--restarted"))
                {
                    try { created = mutex.WaitOne(15000); } catch (AbandonedMutexException) { created = true; }
                }
                if (!created)
                {
                    if (quit) quitEvent.Set();
                    else if (!background) showEvent.Set();
                    return;
                }
                if (quit) return;

                Directory.CreateDirectory(Paths.Dir);
                settings = Settings.Load();
                Ui.Localizer.Language = settings.UiLanguage;
                Fluent.Mode = settings.Mode;
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                // A mistake in handling one key or one pick must not close the app: note it and carry on.
                app.DispatcherUnhandledException += (s, e) => { LogError(e.Exception); e.Handled = true; };
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError(e.ExceptionObject as Exception);
                Fluent.Install(app);
                // Our popups are tiny; drawing them on the CPU avoids a GPU (Direct3D) setup worth ~50 MB.
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

                engine = new Engine(settings);
                engine.Start();
                TipServer.Start(engine);
                OfficeServer.Start(engine);
                Updater.Start(settings);
                UsageCount.Start(settings);
                ApplySelectionColor();
                settings.PropertyChanged += delegate { applyTimer.Stop(); applyTimer.Start(); };
                settings.PropertyChanged += (o, e) =>
                {
                    if (e.PropertyName != "Mode" || Fluent.Mode == settings.Mode) return;
                    Fluent.Mode = settings.Mode;
                    Fluent.Apply(app.Resources); // Settings and the welcome screen follow the app's Light/Dark choice
                };
                applyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                applyTimer.Tick += delegate
                {
                    applyTimer.Stop();
                    settings.Save();
                    engine.Refresh();
                    ApplySelectionColor();
                    UpdateTray();
                };
                UpdateTray();

                SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color) return;
                    app.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        Fluent.Apply(app.Resources);
                        engine.Refresh();
                    }));
                };

                var listener = new Thread(() =>
                {
                    while (true)
                    {
                        int which = WaitHandle.WaitAny(new WaitHandle[] { showEvent, quitEvent });
                        if (which == 0) app.Dispatcher.BeginInvoke(new Action(OpenSettings));
                        else { app.Dispatcher.BeginInvoke(new Action(app.Shutdown)); return; }
                    }
                }) { IsBackground = true };
                listener.Start();

                var save = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                save.Tick += delegate { Task.Run(() => SafeSave()); };
                save.Start();

                app.Exit += delegate
                {
                    engine.Stop();
                    SelectionColor.Restore();
                    if (!Restoring) settings.Save();
                    if (!Restoring) SafeSave();
                    if (tray != null) tray.Dispose();
                };
                // The very first start shows the welcome screen (languages, how it works); after that, Settings as before.
                // Only for a newer version than the one you last saw it in: an older copy starting (a test build ran
                // in between, or you went back a version) mustn't greet you again at every sign-in.
                Version seen;
                bool newer = !Version.TryParse(settings.WelcomedVersion ?? "", out seen)
                             || Version.Parse(WelcomeWindow.AppVersion) > seen;
                if (newer) app.Dispatcher.BeginInvoke(new Action(ShowWelcome));
                else if (!background) app.Dispatcher.BeginInvoke(new Action(OpenSettings));
                app.Run();
            }
        }

        /// <summary>Grey Windows selection color only matters (and only stays on) while suggestions are typed in.</summary>
        static void ApplySelectionColor()
        {
            SelectionColor.Apply(settings.GreySelection && settings.Enabled && settings.InlineCompletion && settings.InlineMode == "Typed");
        }

        /// <summary>A backup is being restored: quit without saving over the restored files.</summary>
        public static bool Restoring;

        static void SafeSave()
        {
            try { engine.Model.Save(); } catch { }
        }

        static WelcomeWindow welcome;

        public static void ShowWelcome()
        {
            if (welcome == null)
            {
                welcome = new WelcomeWindow(settings);
                welcome.Closed += delegate
                {
                    welcome = null;
                    // Give the welcome screen's memory (pictures, animation) back once it's gone.
                    var free = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    free.Tick += delegate { free.Stop(); engine.FreeMemory(); };
                    free.Start();
                };
                welcome.Show();
            }
            welcome.Activate();
        }

        public static void OpenSettings()
        {
            if (window == null)
            {
                window = new SettingsWindow(engine);
                window.Closed += delegate
                {
                    window = null;
                    // The Settings window (pages, the Lao map, pictures) is the biggest thing the app ever shows:
                    // once it's closed, give all of it back to Windows.
                    var free = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    free.Tick += delegate { free.Stop(); engine.FreeMemory(); };
                    free.Start();
                };
                window.Show();
            }
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        static void UpdateTray()
        {
            if (settings.ShowTrayIcon && tray == null) tray = new Tray(engine, OpenSettings);
            else if (!settings.ShowTrayIcon && tray != null)
            {
                tray.Dispose();
                tray = null;
            }
            if (tray != null) tray.Refresh();
        }
    }

    /// <summary>Optional tray icon (WinForms is only loaded if you turn it on).</summary>
    internal sealed class Tray : IDisposable
    {
        readonly System.Windows.Forms.NotifyIcon icon;
        readonly System.Windows.Forms.ToolStripMenuItem pause;
        readonly Engine engine;

        public Tray(Engine engine, Action open)
        {
            this.engine = engine;
            var menu = new System.Windows.Forms.ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
            menu.Font = new Drawing.Font("Segoe UI", 9.5f);
            menu.Items.Add("Settings", null, delegate { open(); });
            pause = new System.Windows.Forms.ToolStripMenuItem("Pause", null, delegate { engine.Settings.Enabled = !engine.Settings.Enabled; });
            menu.Items.Add(pause);
            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("Quit", null, delegate { Application.Current.Shutdown(); });
            icon = new System.Windows.Forms.NotifyIcon
            {
                Icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath),
                Text = "ຄໍານໍາ - Lao Predictive Text",
                ContextMenuStrip = menu,
                Visible = true,
            };
            icon.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) open(); };
        }

        public void Refresh()
        {
            pause.Checked = !engine.Settings.Enabled;
            icon.Text = engine.Settings.Enabled ? "ຄໍານໍາ - Lao Predictive Text" : "ຄໍານໍາ (paused)";
        }

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
        }
    }

    /// <summary>Developer aid: render the bar / Settings pages to PNGs to check the design.</summary>
    internal static class DevShots
    {
        public static void Run(string[] args)
        {
            if (args[0] == "--dev-wiki") // --dev-wiki pages.xml out.txt maxSentences log.txt
            {
                File.AppendAllText(args[4], CorpusTools.Wikipedia(args[1], args[2], int.Parse(args[3])) + Environment.NewLine);
                return;
            }
            if (args[0] == "--dev-jsonl") // --dev-jsonl in.jsonl out.txt field startId log.txt
            {
                File.AppendAllText(args[5], CorpusTools.JsonLines(args[1], args[2], args[3], int.Parse(args[4])) + Environment.NewLine);
                return;
            }
            if (args[0] == "--dev-lexicon") // --dev-lexicon lang out.tsv.gz maxWords minCount followers log.txt sentences.txt...
            {
                string report = Lexicon.Build(args[1], args[2], args.Skip(7), int.Parse(args[3]), int.Parse(args[4]), int.Parse(args[5]));
                File.AppendAllText(args[6], report + Environment.NewLine);
                return;
            }
            if (args[0] == "--dev-karaoke") // --dev-karaoke out.txt "khob jai" "bor pen nyang" ...
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var k = new Karaoke(Lexicon.LoadEmbedded());
                var lines = new System.Collections.Generic.List<string> { "built in " + sw.ElapsedMilliseconds + " ms" };
                // "--test=karaoke-tests.txt": lines "karaoke => expected | also fine"; passes if the reading or the
                // second option matches (spaces ignored). Writes PASS / FAIL lines and a summary.
                if (args.Length > 2 && args[2].StartsWith("--test="))
                {
                    var rows = new System.Collections.Generic.List<string>();
                    int pass = 0, total = 0;
                    Func<string, string> bare = x => (x ?? "").Replace(" ", "");
                    foreach (string line in File.ReadAllLines(args[2].Substring(7)))
                    {
                        int arrow = line.IndexOf("=>");
                        if (line.TrimStart().StartsWith("#") || arrow < 0) continue;
                        string q = line.Substring(0, arrow).Trim();
                        var want = line.Substring(arrow + 2).Split('|').Select(w => bare(w.Trim())).ToList();
                        double c;
                        string alt, lao = k.Convert(q, out c, out alt);
                        bool ok = want.Contains(bare(lao)) || (alt != null && want.Contains(bare(alt)));
                        total++;
                        if (ok) pass++;
                        rows.Add((ok ? "PASS  " : "FAIL  ") + q + "  =>  " + lao + (alt != null ? "   (or " + alt + ")" : "") + (ok ? "" : "   wanted: " + line.Substring(arrow + 2).Trim()));
                    }
                    rows.Insert(0, pass + " / " + total + " pass");
                    File.WriteAllLines(args[1], rows);
                    return;
                }
                // "--thaitest=thai-tests.txt": lines "thai => ລາວ | also fine" for the first option; "--thai=file": every
                // line's options.
                if (args.Length > 2 && (args[2].StartsWith("--thaitest=") || args[2].StartsWith("--thai=") || args[2].StartsWith("--thaibar=")))
                {
                    var blank = !args[2].StartsWith("--thaibar=") ? null // "--thaibar=": the whole bar, with the words it may become
                        : new Model(Path.Combine(Path.GetTempPath(), "pt-dev-model-" + Guid.NewGuid() + ".json")) { Lex = Lexicon.LoadEmbedded() };
                    bool test = args[2].StartsWith("--thaitest=");
                    var tl = new ThaiLao(k);
                    var rows = new System.Collections.Generic.List<string>();
                    int pass = 0, total = 0;
                    var time = System.Diagnostics.Stopwatch.StartNew();
                    foreach (string line in File.ReadAllLines(args[2].Substring(args[2].IndexOf('=') + 1)))
                    {
                        int arrow = line.IndexOf("=>");
                        if (line.TrimStart().StartsWith("#") || line.Trim().Length == 0 || (test && arrow < 0)) continue;
                        string q = (arrow < 0 ? line : line.Substring(0, arrow)).Trim();
                        bool sure;
                        var got = tl.Convert(q, 4, out sure);
                        if (blank != null) got = tl.Suggest(q, blank, 6);
                        bool ok = !test || (got.Count > 0 && line.Substring(arrow + 2).Split('|').Select(w => w.Trim()).Contains(got[0]));
                        total++;
                        if (ok) pass++;
                        rows.Add((test ? ok ? "PASS  " : "FAIL  " : "") + q + "  =>  " + string.Join(" | ", got) + (sure ? "" : "  (guess)") + (ok ? "" : "   wanted: " + line.Substring(arrow + 2).Trim()));
                    }
                    rows.Insert(0, pass + " / " + total + " pass, " + time.ElapsedMilliseconds + " ms");
                    File.WriteAllLines(args[1], rows, System.Text.Encoding.UTF8);
                    return;
                }
                // "--laotest=laocheck-tests.txt": lines "text => fixed" ("=" = no change); the Lao spelling checker.
                // "--laoscan=file": every line (or what's after "=>", up to "|") checked; lists what it would change.
                if (args.Length > 2 && (args[2].StartsWith("--laotest=") || args[2].StartsWith("--laoscan=")))
                {
                    var rows = new System.Collections.Generic.List<string>();
                    var checker = new LaoChecker(k);
                    bool scan = args[2].StartsWith("--laoscan=");
                    int pass = 0, total = 0;
                    foreach (string line in File.ReadAllLines(args[2].Substring(10)))
                    {
                        if (line.TrimStart().StartsWith("#") || line.Trim().Length == 0) continue;
                        int arrow = line.IndexOf("=>");
                        string text = scan ? (arrow < 0 ? line : line.Substring(arrow + 2).Split('|')[0]).Trim() : arrow < 0 ? null : line.Substring(0, arrow).Trim();
                        if (text == null) continue;
                        var issues = checker.Check(text);
                        string got = LaoChecker.Apply(text, issues);
                        string why = string.Join("; ", issues.Select(f => "[" + f.Original + "→" + f.Fix + "] " + f.Why + (f.Style ? " (style)" : "")));
                        if (scan) { if (issues.Count > 0) rows.Add(text + "  =>  " + got + "   " + why); continue; }
                        string want = line.Substring(arrow + 2).Trim();
                        if (want == "=") want = text;
                        bool ok = got == want;
                        total++;
                        if (ok) pass++;
                        rows.Add((ok ? "PASS  " : "FAIL  ") + text + "  =>  " + got + (ok ? "" : "   wanted: " + want) + (why.Length > 0 ? "   " + why : ""));
                    }
                    if (!scan) rows.Insert(0, pass + " / " + total + " pass");
                    else rows.Insert(0, rows.Count + " lines with changes");
                    File.WriteAllLines(args[1], rows, System.Text.Encoding.UTF8);
                    return;
                }
                // "--ipa=out.tsv": every Lao word it knows (word lists + taught), most common first: word, IPA, tones, karaoke.
                if (args.Length > 2 && args[2].StartsWith("--ipa="))
                {
                    var lexi = Lexicon.LoadEmbedded();
                    var words = lexi.All().Where(kv => kv.Value >= 3 && kv.Key.Length >= 2 && kv.Key.All(ch => ch >= '\u0E80' && ch <= '\u0EFF') && !k.IsFragment(kv.Key) && k.IsCleanWord(kv.Key))
                                    .OrderByDescending(kv => kv.Value).Select(kv => kv.Key)
                                    .Concat(Karaoke.BuiltInSpellings.SelectMany(kv => kv.Value)).Select(Karaoke.Proper).Distinct().ToList();
                    var rows = new System.Collections.Generic.List<string> { "lao\tipa\ttones\tkaraoke" };
                    foreach (string w in words)
                    {
                        var syl = LaoIpa.Read(w);
                        if (syl.Count == 0) continue;
                        rows.Add(w + "\t" + LaoIpa.Ipa(w) + "\t" + string.Join(" ", syl.Select(x => x.ToneName)) + "\t" + string.Join(" | ", LaoIpa.KaraokeOf(w)));
                    }
                    File.WriteAllLines(args[2].Substring(6), rows, new System.Text.UTF8Encoding(false));
                    File.WriteAllLines(args[1], new[] { (rows.Count - 1) + " words" });
                    return;
                }
                // "--audit=N": the N most common Lao words, each from its own plain spelling (word \t spelling \t rank \t weight \t top options).
                if (args.Length > 2 && args[2].StartsWith("--audit3="))
                {
                    File.WriteAllLines(args[1], k.AuditSyllables(int.Parse(args[2].Substring(9))));
                    return;
                }
                if (args.Length > 2 && args[2].StartsWith("--audit2="))
                {
                    File.WriteAllLines(args[1], k.AuditCompounds(int.Parse(args[2].Substring(9))));
                    return;
                }
                if (args.Length > 2 && args[2].StartsWith("--audit="))
                {
                    File.WriteAllLines(args[1], k.Audit(int.Parse(args[2].Substring(8))));
                    return;
                }
                // "--from=messages.txt": one query per line from a file (out: query \t lao \t confidence \t english \t alternative).
                if (args.Length > 2 && args[2].StartsWith("--from="))
                {
                    var rows = new System.Collections.Generic.List<string>();
                    foreach (string q in File.ReadAllLines(args[2].Substring(7)))
                    {
                        double c;
                        string alt, lao = k.Convert(q, out c, out alt);
                        rows.Add(q + "\t" + lao + "\t" + c.ToString("0.00") + "\t" + k.EnglishShare(q).ToString("0.00") + "\t" + alt);
                    }
                    File.WriteAllLines(args[1], rows);
                    return;
                }
                foreach (string q in args.Skip(2))
                {
                    // "--mem=copy-of-lao.json": use what you taught it (give it a copy: it's cleaned up and saved).
                    if (q.StartsWith("--mem="))
                    {
                        k.Memory = new LaoMemory(q.Substring(6));
                        lines.Add("(with " + q.Substring(6) + ")");
                        continue;
                    }
                    // "--you=ເຂົາ,ນ້ອງ": pretend these are words you type yourself.
                    if (q.StartsWith("--you="))
                    {
                        var mine = new System.Collections.Generic.HashSet<string>(q.Substring(6).Split(','));
                        k.YouUse = w => mine.Contains(w);
                        lines.Add("(you use: " + q.Substring(6) + ")");
                        continue;
                    }
                    // "?haeng" / "?haeng|ລົດຕິດ": the bar's options for one typed word (after that Lao word);
                    // "~ແຮງ": the other tones of a Lao word.
                    if (q.StartsWith("%")) { lines.Add(q + "  =>  " + Karaoke.Hear(q.Substring(1))); continue; }
                    if (q.StartsWith("!")) { k.Explain = new System.Collections.Generic.List<string>(); double xc; k.Convert(q.Substring(1), out xc); lines.Add(q); lines.AddRange(k.Explain.Select(x => "    " + x)); k.Explain = null; continue; }
                    if (q.StartsWith("/")) { lines.Add(q + "  =>  " + string.Join(" | ", Karaoke.Syllables(q.Substring(1)))); continue; }
                    if (q == "&time") { var tw = System.Diagnostics.Stopwatch.StartNew(); int nc = k.SplitCompounds().Count; lines.Add("split compounds: " + nc + " in " + tw.ElapsedMilliseconds + " ms"); tw.Restart(); for (int r = 0; r < 20000; r++) Karaoke.Hear("saengsawang" + r % 7); lines.Add("20000 sound readings: " + tw.ElapsedMilliseconds + " ms"); continue; }
                    // "+ລຳ ໂພງ": how often the second word follows the first in Lao text, and the joined word in the dictionary?
                    if (q.StartsWith("+")) { var ab = q.Substring(1).Split(' '); lines.Add(q + "  =>  follows " + k.Follows(ab[0], ab[1]) + ", in dictionary " + Karaoke.InDictionary(ab[0] + ab[1]) + ", freq " + k.Frequency(ab[0] + ab[1])); continue; }
                    if (q.StartsWith("?"))
                    {
                        var p = q.Substring(1).Split('|');
                        lines.Add(q + "  =>  " + string.Join("  ", k.WordOptions(p[0], p.Length > 1 ? p[1] : null, 8)));
                        continue;
                    }
                    if (q.StartsWith("="))
                    {
                        lines.Add(q + "  =>  " + k.Describe(q.Substring(1)));
                        continue;
                    }
                    // "@ອາການ": how it's said (IPA with tones, tone names) and the karaoke for it.
                    if (q.StartsWith("@"))
                    {
                        var syl = LaoIpa.Read(q.Substring(1));
                        lines.Add(q.Substring(1) + "\t" + LaoIpa.Ipa(q.Substring(1)) + "\t" + string.Join(" ", syl.Select(x => x.ToneName)) + "\t" + string.Join(" | ", LaoIpa.KaraokeOf(q.Substring(1))));
                        continue;
                    }
                    // "!ລາວ text": what the Lao spelling checker would change.
                    if (q.StartsWith("!"))
                    {
                        var issues = new LaoChecker(k).Check(q.Substring(1));
                        lines.Add(q + "  =>  " + LaoChecker.Apply(q.Substring(1), issues) + "   " + string.Join("; ", issues.Select(f => "[" + f.Original + "→" + f.Fix + "] " + f.Why)));
                        continue;
                    }
                    // "--clash": karaoke spellings that are also common English words (they make English look like karaoke).
                    if (q == "--clash")
                    {
                        var lexicon = Lexicon.LoadEmbedded();
                        foreach (var kv in Karaoke.BuiltInSpellings.Where(kv => !kv.Key.Contains(' ')).Select(kv => new { kv.Key, F = lexicon.Frequency(kv.Key), V = string.Join("|", kv.Value) })
                                                                   .Where(x => x.F >= 30).OrderByDescending(x => x.F))
                            lines.Add(kv.Key + "\t" + kv.F + "\t" + kv.V);
                        continue;
                    }
                    if (q.StartsWith("~"))
                    {
                        lines.Add(q + "  =>  " + string.Join("  ", k.ToneVariants(q.Substring(1))));
                        continue;
                    }
                    sw.Restart();
                    double conf;
                    string alt, lao = k.Convert(q, out conf, out alt);
                    lines.Add(q + "  =>  " + lao + "   (" + (conf * 100).ToString("0") + "%, english " + (k.EnglishShare(q) * 100).ToString("0") + "%, " + sw.Elapsed.TotalMilliseconds.ToString("0") + " ms)" + (alt != null ? "   or: " + alt : ""));
                }
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-caret") // --dev-caret out.txt delayMs : caret lookup on the window in front
            {
                Thread.Sleep(int.Parse(args[2]));
                File.WriteAllText(args[1], CaretLocator.Describe());
                return;
            }
            if (args[0] == "--dev-type") // --dev-type out.txt "text" ... : the real bar after each letter (set PT_DEV_DIR to a data copy)
            {
                if (Environment.GetEnvironmentVariable("PT_DEV_DIR") == null) { File.WriteAllText(args[1], "set PT_DEV_DIR to a copy of the data folder"); return; }
                var devApp = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var settings = Settings.Load();
                var engine = new Engine(settings);
                var rows = new System.Collections.Generic.List<string>();
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                int waited = 0;
                t.Tick += delegate
                {
                    if (!engine.DevReady() && ++waited < 240) return;
                    t.Stop();
                    // "sel:text" = what selecting that text offers as English-typed-on-the-Lao-keyboard (with the reason)
                    foreach (string q in args.Skip(2))
                    {
                        if (q.StartsWith("sel:")) rows.Add("[sel " + q.Substring(4) + "]  =>  " + engine.DevSelection(q.Substring(4)));
                        else rows.AddRange(engine.DevType(q));
                        rows.Add("");
                    }
                    File.WriteAllLines(args[1], rows, System.Text.Encoding.UTF8);
                    devApp.Shutdown();
                };
                t.Start();
                devApp.Run();
                return;
            }
            if (args[0] == "--dev-english") // --dev-english out.txt "--test=tools/english-tests.txt" | "sentence" ...: the English fix
            {
                var lex = Lexicon.LoadEmbedded();
                string tag = args.FirstOrDefault(x => x.StartsWith("--lang=")) ?? "--lang=en-GB";
                var sp = new Speller(tag.Substring(7)) { Pair = (a, b) => lex.Follows(a, b) };
                var rows = new System.Collections.Generic.List<string> { "checker: " + sp.Language };
                args = args.Where(x => !x.StartsWith("--lang=")).ToArray();
                if (args.Length > 2 && args[2].StartsWith("--test="))
                {
                    // lines "typed => fixed" ("=" = no change)
                    int pass = 0, total = 0;
                    foreach (string line in File.ReadAllLines(args[2].Substring(7)))
                    {
                        int arrow = line.IndexOf("=>");
                        if (line.TrimStart().StartsWith("#") || arrow < 0) continue;
                        string q = line.Substring(0, arrow).Trim(), want = line.Substring(arrow + 2).Trim();
                        if (want == "=") want = q;
                        var f = sp.Correct(q, false);
                        string got = f == null ? q : f.Fixed;
                        bool ok = got == want;
                        total++;
                        if (ok) pass++;
                        rows.Add((ok ? "PASS  " : "FAIL  ") + q + "  =>  " + got + (ok ? "" : "   wanted: " + want));
                    }
                    rows.Insert(0, pass + " / " + total + " pass");
                }
                else
                    foreach (string q in args.Skip(2))
                    {
                        var f = sp.Correct(q, false);
                        rows.Add(q + "  =>  " + (f == null ? "(no change)" : f.Fixed + "   bar: " + string.Join(" | ", Speller.Singles(f).Take(3).Select(Speller.Label))
                                 + (f.Changes.Count > 1 || Speller.Singles(f).Count == 0 ? " | " + Speller.Label(f) : "")));
                    }
                File.WriteAllLines(args[1], rows, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-suggest") // --dev-suggest out.txt "prefix|prev1|prev2" ...  (blank model + lexicon)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var lex = Lexicon.LoadEmbedded();
                long loadMs = sw.ElapsedMilliseconds;
                var model = new Model(Path.Combine(Path.GetTempPath(), "pt-dev-model-" + Guid.NewGuid() + ".json")) { Lex = lex };
                var karaoke = new Karaoke(lex);
                var lines = new System.Collections.Generic.List<string>
                {
                    "lexicon: " + lex.Count + " words, loaded in " + loadMs + " ms, memory " + GC.GetTotalMemory(true) / (1024 * 1024) + " MB",
                };
                // "--test=laosuggest-tests.txt": lines "typed => first, second" (or "|prev => next, ..."): the bar must
                // start with these words, in this order; "!word" = must not appear at all.
                if (args.Length > 2 && args[2].StartsWith("--test="))
                {
                    int pass = 0, total = 0;
                    var rows = new System.Collections.Generic.List<string>();
                    foreach (string line in File.ReadAllLines(args[2].Substring(7)))
                    {
                        int arrow = line.IndexOf("=>");
                        if (line.TrimStart().StartsWith("#") || arrow < 0) continue;
                        string query = line.Substring(0, arrow).Trim();
                        var want = line.Substring(arrow + 2).Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        var qp = query.Split('|');
                        var got = query.StartsWith("^") ? LaoSuggest.KaraokePhrases(model, karaoke, qp[0].Substring(1), qp.Length > 1 ? qp[1] : "", null, 6).Select(x => x.Key).ToList()
                                : qp[0].StartsWith("~") ? Program.DevRun(model, karaoke, qp[0].Substring(1))
                                : qp[0].Length > 0 ? LaoSuggest.Completions(model, karaoke, qp[0], qp.Length > 1 ? qp[1] : null, null, 6)
                                                   : LaoSuggest.NextWords(model, karaoke, qp[1], null, 6);
                        var first = want.Where(x => !x.StartsWith("!")).ToList();
                        bool ok = got.Take(first.Count).SequenceEqual(first) && want.Where(x => x.StartsWith("!")).All(x => !got.Contains(x.Substring(1)));
                        total++;
                        if (ok) pass++;
                        rows.Add((ok ? "PASS  " : "FAIL  ") + query + "  =>  " + string.Join(", ", got) + (ok ? "" : "   wanted: " + string.Join(", ", want)));
                    }
                    rows.Insert(0, pass + " / " + total + " pass");
                    File.WriteAllLines(args[1], rows, System.Text.Encoding.UTF8);
                    return;
                }
                foreach (string q in args.Skip(2))
                {
                    // "--rank=ຫຼ:ຫຼັງ,ຫຼາຍ" / "--drop=ຫຼ:ຫຼື": your ranking or removal for those letters (made-up, never saved).
                    if (q.StartsWith("--rank=") || q.StartsWith("--drop="))
                    {
                        if (karaoke.Memory == null) karaoke.Memory = new LaoMemory(Path.Combine(Path.GetTempPath(), "pt-dev-lao-" + Guid.NewGuid() + ".json")) { NoSave = true };
                        var kv = q.Substring(7).Split(':');
                        if (q.StartsWith("--rank=")) karaoke.Memory.SetCompletionOrder(kv[0], kv[1].Split(','));
                        else karaoke.Memory.RemoveCompletion(kv[0], kv[1]);
                        lines.Add("(" + q + ")");
                        continue;
                    }
                    if (q.StartsWith("^")) // "^lom hai |" or "^sah |jai": karaoke words read together (tail | word being typed)
                    {
                        LaoSuggest.DebugPhrases = true;
                        var kp = q.Substring(1).Split('|');
                        var ph = LaoSuggest.KaraokePhrases(model, karaoke, kp[0], kp.Length > 1 ? kp[1] : "", null, 4);
                        lines.Add(q + "  =>  " + string.Join(", ", ph.Select(x => x.Key + " (" + x.Value + ")")) + "   [" + LaoSuggest.LastPhraseScores + "]");
                        continue;
                    }
                    var p = q.Split('|');
                    sw.Restart();
                    string q1 = p.Length > 1 && p[1] != "" ? p[1] : null, q2 = p.Length > 2 && p[2] != "" ? p[2] : null;
                    // Thai/Lao the way the engine does it (LaoSuggest); "|ວຸ້ນ" = the next words after ວຸ້ນ.
                    var res = p[0].StartsWith("~") ? Program.DevRun(model, karaoke, p[0].Substring(1))
                            : Segmenter.IsComplex(p[0]) ? LaoSuggest.Completions(model, karaoke, p[0], q1, q2, 6)
                            : p[0].Length == 0 && q1 != null && Segmenter.IsComplex(q1) ? LaoSuggest.NextWords(model, karaoke, q1, q2, 6)
                            : model.Suggest(p[0], q1, q2, 5);
                    lines.Add(q + "  =>  " + string.Join(", ", res) + (model.TopFitsContext ? "" : "   [not inline]") +"   (" + sw.Elapsed.TotalMilliseconds.ToString("0.0") + " ms)");
                }
                File.WriteAllLines(args[1], lines);
                return;
            }
            if (args[0] == "--dev-chats") // --dev-chats out.txt folder: count a chat download (totals only, nothing else written)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var counts = ChatImport.Count(args[2]);
                int pairs = counts.Next.Values.Sum(m => m.Count), triples = counts.Next2.Values.Sum(m => m.Count);
                long size = System.Text.Json.JsonSerializer.Serialize(counts).Length;
                File.WriteAllLines(args[1], new[]
                {
                    counts.Messages + " messages in " + counts.Threads + " chats, counted in " + sw.ElapsedMilliseconds + " ms",
                    counts.Words.Count + " words used 3+ times; " + pairs + " word pairs and " + triples + " word triples used 2+ times",
                    "as counts: " + (size / 1024) + " KB",
                });
                return;
            }
            if (args[0] == "--dev-wrongkb") // --dev-wrongkb out.txt "ໄ້ັະ ັພຳ" ... : the Lao keyboard → English keys
            {
                var rows = new System.Collections.Generic.List<string> { WrongKeyboard.Describe() };
                foreach (string a in args.Skip(2)) rows.Add(a + "  =>  " + (WrongKeyboard.ToEnglish(a) ?? "(no keys)") + "   well-formed Lao: " + string.Join(",", a.Split(' ').Select(w => Karaoke.WellFormed(w) ? "yes" : "no")));
                File.WriteAllLines(args[1], rows);
                return;
            }
            if (args[0] == "--dev-doccheck") // --dev-doccheck out.txt [--mode=word|excel|powerpoint] "text" | @file.txt ... : the Office add-in's check
            {
                var lex = Lexicon.LoadEmbedded();
                var k = new Karaoke(lex);
                var checker = new LaoChecker(k);
                string mode = "word";
                var rows = new System.Collections.Generic.List<string>();
                foreach (string a in args.Skip(2))
                {
                    if (a.StartsWith("--mode=")) { mode = a.Substring(7); rows.Add("mode: " + mode); continue; }
                    string text = a.StartsWith("@") ? File.ReadAllText(a.Substring(1)) : a;
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    string found = Engine.DescribeDocCheck(checker, text, mode);
                    rows.Add(text.Length > 120 ? text.Substring(0, 120) + "… (" + text.Length + " letters, " + sw.ElapsedMilliseconds + " ms)" : text);
                    rows.Add(found.Length == 0 ? "  (no issues)" : found.TrimEnd('\n'));
                }
                File.WriteAllLines(args[1], rows);
                return;
            }
            if (args[0] == "--dev-maimuan") // --dev-maimuan out.txt ໄຈດີ ໄດ້ຍິນ … : types each letter by letter, as the app would fix ໄ → ໃ
            {
                var lex = Lexicon.LoadEmbedded();
                var lines = new System.Collections.Generic.List<string>();
                Func<string, string> typeIt = q =>
                {
                    string text = "";
                    foreach (char ch in q)
                    {
                        text += ch;
                        int start;
                        string word, fixedText = LaoSuggest.MaiMuan(lex, text, "", out start, out word);
                        if (fixedText != null) text = text.Substring(0, start) + fixedText;
                        fixedText = LaoSuggest.MaiMalai(lex, text, out start, out word);
                        if (fixedText != null) text = text.Substring(0, start) + fixedText;
                    }
                    return text;
                };
                // "--test=tools\maimuan-tests.txt": lines "typed  =>  expected".
                if (args.Length > 2 && args[2].StartsWith("--test="))
                {
                    int pass = 0, total = 0;
                    foreach (string line in File.ReadAllLines(args[2].Substring(7)))
                    {
                        int arrow = line.IndexOf("=>");
                        if (line.TrimStart().StartsWith("#") || arrow < 0) continue;
                        string q = line.Substring(0, arrow).Trim(), want = line.Substring(arrow + 2).Trim(), got = typeIt(q);
                        total++;
                        if (got == want) pass++;
                        lines.Add((got == want ? "PASS  " : "FAIL  ") + q + "  =>  " + got + (got == want ? "" : "   wanted: " + want));
                    }
                    lines.Insert(0, pass + " / " + total + " pass");
                    File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                    return;
                }
                foreach (string q in args.Skip(2))
                {
                    string text = "", steps = "";
                    foreach (char ch in q)
                    {
                        text += ch;
                        int start;
                        string word, fixedText = LaoSuggest.MaiMuan(lex, text, "", out start, out word);
                        if (fixedText != null) { text = text.Substring(0, start) + fixedText; steps += " [" + (text.Length) + ": " + word + "]"; }
                        fixedText = LaoSuggest.MaiMalai(lex, text, out start, out word);
                        if (fixedText != null) { text = text.Substring(0, start) + fixedText; steps += " [" + (text.Length) + ": " + word + "]"; }
                    }
                    lines.Add(q + "  =>  " + text + (text == q ? "   (unchanged)" : "") + steps);
                }
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-wordtest") // --dev-wordtest out.txt : in a hidden new Word document, select karaoke and replace it with Lao
            {
                var lines = new System.Collections.Generic.List<string>();
                dynamic word = Activator.CreateInstance(Type.GetTypeFromProgID("Word.Application"));
                int before = word.Documents.Count;
                lines.Add("documents already open in this Word: " + before);
                dynamic doc = null;
                try
                {
                    doc = word.Documents.Add();
                    doc.Content.Text = "barng thee hao ard jerk kun y khong dh jer dh jer";
                    dynamic sel = doc.ActiveWindow.Selection;
                    sel.SetRange(0, 38);
                    lines.Add("selected: [" + (string)sel.Text + "]");
                    string lao = "ບາງທີເຮົາອາດເລີກກັນຍັງຄົງໄດ້";
                    Keyboard.ReplaceWordSelection(sel, lao);
                    string result = ((string)doc.Content.Text).TrimEnd('\r');
                    lines.Add("result:   [" + result + "]");
                    lines.Add("correct:  " + (result == lao + " jer dh jer"));
                    lines.Add("cursor at end of the Lao: " + ((int)sel.Start == lao.Length));
                }
                catch (Exception ex) { lines.Add("error: " + ex.Message); }
                finally
                {
                    if (doc != null) try { doc.Close(0); } catch { }
                    if (before == 0) try { word.Quit(0); lines.Add("test Word closed"); } catch (Exception ex) { lines.Add("quit failed: " + ex.Message); }
                }
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-memory") // --dev-memory out.txt [model.json copy] : how much memory each part takes
            {
                var lines = new System.Collections.Generic.List<string>();
                Func<long> heap = () => { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); GC.Collect(); return GC.GetTotalMemory(true); };
                long last = heap();
                Action<string> note = what =>
                {
                    long now = heap();
                    var pr = System.Diagnostics.Process.GetCurrentProcess(); pr.Refresh();
                    lines.Add(what.PadRight(34) + "+" + ((now - last) / (1024 * 1024.0)).ToString("0.0").PadLeft(6) + " MB managed   (total managed " + (now / (1024 * 1024)) + " MB, private " + (pr.PrivateMemorySize64 / (1024 * 1024)) + " MB)");
                    last = now;
                };
                note("start");
                var lex = Lexicon.LoadEmbedded(thaiLater: args.Contains("--thai-later")); note("word lists (Lexicon)");
                bool starter = args.Contains("--starter");
                string modelPath = args.Length > 2 && !args[2].StartsWith("--") ? args[2] : Path.Combine(Path.GetTempPath(), "pt-mem-" + Guid.NewGuid() + ".json");
                var model = new Model(modelPath) { Lex = lex }; note("learned words (Model)");
                if (starter) { model.ImportStarterWords(); note("starter words (" + model.WordCount + " words)"); }
                var k = new Karaoke(lex); note("karaoke converter");
                k.Memory = new LaoMemory(Path.Combine(Path.GetTempPath(), "pt-mem-lao-" + Guid.NewGuid() + ".json")) { NoSave = true }; note("Lao teachings (LaoMemory)");
                Karaoke.InDictionary("ກ"); note("Lao dictionary");
                LaoSuggest.Completions(model, k, "ສະບ", null, null, 6); note("Thai dictionary + first suggestion");
                GC.KeepAlive(lex); GC.KeepAlive(model); GC.KeepAlive(k);
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-welcome") // --dev-welcome out-prefix en|lo : each welcome step as out-prefix-N.png (made-up settings, never saved)
            {
                var wapp = new Application();
                Ui.Fluent.Install(wapp);
                var st = new Settings { UiLanguage = args.Length > 2 ? args[2] : "en", Mode = args.Length > 3 && args[3] == "light" ? "Light" : "Dark" };
                var w = new WelcomeWindow(st);
                w.Show();
                // each step, then the splash at a few moments, then the teaching animation at a few frames
                var shots = new System.Collections.Generic.List<Tuple<Action, string>>();
                for (int i = 0; i < 7; i++) { int k = i; shots.Add(Tuple.Create<Action, string>(() => w.DevStep(k), args[1] + "-" + k + ".png")); }
                foreach (double t in new[] { 0.6, 1.2, 1.8, 2.6, 3.4 }) { double tt = t; shots.Add(Tuple.Create<Action, string>(() => w.DevSplash(tt), args[1] + "-splash-" + tt.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ".png")); }
                foreach (int f in new[] { 7, 16, 26, 30 }) { int ff = f; shots.Add(Tuple.Create<Action, string>(() => w.DevTeach(ff), args[1] + "-teach-" + ff + ".png")); }
                int n = 0;
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                timer.Tick += delegate
                {
                    if (n > 0) Render((FrameworkElement)w.Content, shots[n - 1].Item2);
                    if (n == shots.Count) { timer.Stop(); wapp.Shutdown(); return; }
                    shots[n].Item1();
                    n++;
                };
                timer.Start();
                wapp.Run();
                return;
            }
            if (args[0] == "--dev-complete") // --dev-complete out.txt [--chats=folder] saba khob ... : karaoke autocomplete on a blank model (+ chat counts)
            {
                var lex = Lexicon.LoadEmbedded();
                var model = new Model(Path.Combine(Path.GetTempPath(), "pt-dev-model-" + Guid.NewGuid() + ".json")) { Lex = lex };
                var k = new Karaoke(lex);
                var lines = new System.Collections.Generic.List<string>();
                foreach (string q in args.Skip(2))
                {
                    if (q.StartsWith("--chats="))
                    {
                        var counts = ChatImport.Count(q.Substring(8));
                        model.Import(counts.Words, counts.Next, counts.Next2, +1);
                        lines.Add("(with the counts from " + counts.Messages + " messages)");
                        continue;
                    }
                    var done = LaoSuggest.KaraokeCompletions(model, k, q, null, new string[0]);
                    var english = model.Suggest(q, null, null, 4);
                    lines.Add(q + "  =>  " + string.Join("   ", done.Select(x => x.Key + " " + x.Value)) + "      (word list: " + string.Join(", ", english) + ")");
                }
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-cloud") // --dev-cloud out.txt [--send]: the Claude ranking request for "kin khao" (sent only with --send)
            {
                var cloud = new CloudLearner(new Settings { CloudLearning = true }, new LaoMemory(Path.Combine(Path.GetTempPath(), "pt-dev-lao-" + Guid.NewGuid() + ".json")) { NoSave = true });
                var options = new System.Collections.Generic.List<string> { "ຂາວ", "ເຂົ້າ", "ເຂົາ", "ຂ່າວ" };
                var lines = new System.Collections.Generic.List<string> { args.Contains("--jev") ? cloud.DescribeJev("ກິນ", "khao", options) : cloud.DescribeRank("ກິນ", "khao", options) };
                if (args.Contains("--send"))
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var r = cloud.RankNow("ກິນ", "khao", options).GetAwaiter().GetResult();
                    lines.Add("answer in " + sw.ElapsedMilliseconds + " ms: " + (r == null ? "(none) " + cloud.Status : string.Join(", ", r.Select(x => x.Key + " " + x.Value.ToString("0.00")))));
                }
                File.WriteAllLines(args[1], lines, System.Text.Encoding.UTF8);
                return;
            }
            if (args[0] == "--dev-fix") // --dev-fix out.txt "sentence" "sentence" ...
            {
                var sp = new Speller();
                var lines = args.Skip(2).Select(t =>
                {
                    var f = sp.Correct(t, true);
                    return t + "  =>  " + (f == null ? "(no change)" : f.Fixed + "   [" + string.Join(", ", f.Changes.Select(c => c.Key + "→" + c.Value)) + "]");
                });
                File.WriteAllLines(args[1], new[] { "available=" + sp.Available }.Concat(lines));
                return;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            Fluent.Install(app);
            string outPng = args[args.Length - 1];
            if (args[0] == "--dev-bar") // --dev-bar Style Mode x y out.png
            {
                var s = new Settings { Style = args[1], Mode = args[2], Corners = args.Contains("square") ? "Square" : "Round",
                                       ShadowStyle = args.Contains("winshadow") ? "Windows" : args.Contains("noshadow") ? "None" : "Soft",
                                       BarFont = args.Contains("serif") ? "Serif" : args.Contains("noto") ? "Noto" : "Standard" };
                // Plain white page behind the bar, so its edges and shadow are easy to judge.
                var backdrop = new Window
                {
                    WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, ShowInTaskbar = false,
                    Background = System.Windows.Media.Brushes.White, Width = 600, Height = 200,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                backdrop.Show();
                Native.SetWindowPos(new WindowInteropHelper(backdrop).Handle, Native.HWND_TOPMOST, int.Parse(args[3]) - 80, int.Parse(args[4]) - 60, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                var bar = new SuggestionWindow(Theme.From(s).SelfDrawn);
                bar.Init(Theme.From(s));
                bar.SetItems(new[]
                {
                    new Suggestion { Kind = SuggestionKind.Word, Text = "tomorrow" },
                    new Suggestion { Kind = SuggestionKind.Word, Text = "ສະບາຍດີ ຂອບໃຈ" },
                    new Suggestion { Kind = SuggestionKind.Word, Text = "สวัสดีครับ" },
                    new Suggestion { Kind = SuggestionKind.Snippet, Text = "you@example.com" },
                }, 1);
                // "measure": the bar's height before and after the tone row opens while it's showing (must grow).
                if (args.Contains("measure"))
                {
                    bar.ShowAtPoint(int.Parse(args[3]), int.Parse(args[4]));
                    int w1, h1, w2, h2;
                    bar.Measure(out w1, out h1);
                    bar.SetGrid(new System.Collections.Generic.List<System.Collections.Generic.IList<string>> { new[] { "ກ່", "ກ້" } }, true, 0, 0, true);
                    bar.Measure(out w2, out h2);
                    File.WriteAllText(outPng + ".txt", "before " + w1 + "x" + h1 + ", after " + w2 + "x" + h2);
                }
                // "tones": the tone row opened inside the bar; "symbols": the symbols box on its own.
                if (args.Contains("tones"))
                {
                    bar.SetItems(new[] { new Suggestion { Kind = SuggestionKind.Word, Text = "ກັນ" }, new Suggestion { Kind = SuggestionKind.Word, Text = "ກິນ" }, new Suggestion { Kind = SuggestionKind.Word, Text = "ການ" } }, -1);
                    bar.SetGrid(new System.Collections.Generic.List<System.Collections.Generic.IList<string>> { new[] { "ກ່", "ກ້", "ກ໊", "ກ໋" } }, true, 0, 1, false);
                }
                if (args.Contains("symbols"))
                {
                    bar.SetItems(new Suggestion[0], -1);
                    bar.SetGrid(new System.Collections.Generic.List<System.Collections.Generic.IList<string>>
                    {
                        "[]{}\\|`~<>^*_=".Select(c => c.ToString()).ToList(), "@#$%&()-+/:;'\"".Select(c => c.ToString()).ToList(),
                        "1234567890.,?!".Select(c => c.ToString()).ToList(),
                    }, false, 2, 0, false);
                }
                bar.ShowAtPoint(int.Parse(args[3]), int.Parse(args[4]));
                Later(app, 900, () => Capture(new WindowInteropHelper(bar).Handle, 70, outPng));
            }
            else // --dev-settings Page out.png
            {
                var settings = new Settings();
                var engine = new Engine(settings);
                SettingsWindow.DevForcePreview = true;
                var w = new SettingsWindow(engine) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 40, Top = 40 };
                w.Show();
                w.Activate();
                // "--dev-settings Lao demo [select-id] out.png": the Lao word map after some made-up karaoke chats.
                if (args.Length > 3 && args[2] == "demo")
                {
                    engine.LaoMemory.NoSave = true;
                    engine.LaoMemory.Clear();
                    var k = new Karaoke(Lexicon.LoadEmbedded()) { Memory = engine.LaoMemory };
                    foreach (string q in new[] { "kin khao y", "kh huk ph der", "lod tit haeng lai", "pai sh war", "kin khao num kun nc", "hg hn", "kh y bah hrd barn",
                                                 "man ph ka br hu", "me fan la wa?", "jao h y yu", "br pen y", "khob jai lai lai", "kin khao la war babii", "ph yu sh", "kin khao y" })
                    {
                        double c;
                        k.Remember(k.Convert(q, out c));
                    }
                }
                foreach (ListBoxItem item in w.Nav.Items)
                    if ((string)item.Tag == args[1]) item.IsSelected = true;
                // "w:ເຂົ້າ>w:ຍັງ": that word in the middle, and the hover toolbar on ຍັງ's branch; "p:ຫຼ": the typing view.
                if (args.Length > 4) Later(app, 2500, () =>
                {
                    var ids = args[3].Split('>');
                    // "p:ຫຼ+p:ຫຼາຍ+p:ຫຼາຍຄົນ": one step after another (for the trail).
                    var steps = ids[0].Split('+');
                    if (steps[0].StartsWith("p:")) w.DevTyping(steps[0].Substring(2)); else w.Map.Select(steps[0], false);
                    foreach (string id in steps.Skip(1)) w.Map.DevOpen(id); // then click on, column after column
                    if (ids.Length > 1) w.Map.DevHover(ids[1]);
                }, false);
                if (args.Length > 3 && args[2] == "full") { Later(app, 2500, () => Render((FrameworkElement)w.PageGeneral.Content, outPng)); app.Run(); return; }
                // "--dev-settings Lao demo <steps> map.png" with "map" in the name: the whole map (all its columns), not the page.
                if (args.Length > 4 && Path.GetFileName(outPng).StartsWith("map")) { Later(app, 4500, () => Render(w.Map, outPng)); app.Run(); return; }
                Later(app, 4500, () => Render(args.Length > 4 ? (FrameworkElement)w.PageLao.Content : (FrameworkElement)w.Content, outPng));
            }
            app.Run();
        }

        static void Later(Application app, int ms, Action a, bool thenQuit = true)
        {
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { t.Stop(); a(); if (thenQuit) app.Shutdown(); };
            t.Start();
        }

        /// <summary>Draws the window's content into a PNG (whatever covers it on screen doesn't matter).</summary>
        static void Render(FrameworkElement el, string path)
        {
            int w = (int)el.ActualWidth, h = (int)el.ActualHeight;
            var dv = new System.Windows.Media.DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle((System.Windows.Media.Brush)el.FindResource("WindowFill"), null, new Rect(0, 0, w, h));
                dc.DrawRectangle(new System.Windows.Media.VisualBrush(el), null, new Rect(0, 0, w, h));
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(dv);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        static void Capture(IntPtr hwnd, int pad, string path)
        {
            Native.RECT r;
            Native.GetWindowRect(hwnd, out r);
            using (var bmp = new Drawing.Bitmap(r.Width + pad * 2, r.Height + pad * 2))
            {
                using (var g = Drawing.Graphics.FromImage(bmp))
                    g.CopyFromScreen(r.Left - pad, r.Top - pad, 0, 0, bmp.Size);
                bmp.Save(path, Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
}
