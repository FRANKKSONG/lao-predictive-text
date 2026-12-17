using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using static PredictiveText.Native;

namespace PredictiveText
{
    /// <summary>Glue: keys in → buffer → model → suggestion bar / ghost text → text typed back out.</summary>
    internal sealed class Engine
    {
        public readonly Settings Settings;
        public readonly Model Model;
        public Theme Theme { get; private set; }

        readonly TextBuffer buf = new TextBuffer();
        readonly InputHooks hooks;
        readonly CaretLocator caret;
        SuggestionWindow bar;
        readonly GhostWindow ghost;
        readonly FlashWindow flash;
        readonly FadeWindow fade;
        Speller speller;
        /// <summary>What the karaoke converter learned from you and your edits in the Lao word map.</summary>
        public readonly LaoMemory LaoMemory = new LaoMemory(System.IO.Path.Combine(Paths.Dir, "lao.json"));
        /// <summary>The karaoke converter, once built (null until then).</summary>
        public Karaoke Karaoke { get { return karaoke; } }
        public readonly AiEngine Ai = new AiEngine();
        /// <summary>Learn with Claude (online, off unless turned on in Settings → AI).</summary>
        public readonly CloudLearner Cloud;
        // The karaoke word whose Lao options are in the bar, for Claude to rank (null when there's none).
        string cloudTyped, cloudBefore;
        List<string> cloudOptions;
        int cloudSeq;
        readonly System.Windows.Threading.DispatcherTimer cloudTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        string lastSelectedText; // the text you selected, for learning from a sentence you converted
        readonly System.Windows.Threading.DispatcherTimer aiTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        int aiSeq;
        string aiPartial;    // what the AI should complete (null = don't ask), and where it starts in the buffer
        int aiStart;
        CaretResult lastCaret;
        List<Suggestion> current = new List<Suggestion>();
        Suggestion ghostItem;
        Suggestion typedItem;   // completion currently typed into the app (selected), "Typed" inline mode
        // Autocorrect: the text it covers (from buffer index fixStart) and the cached result for it.
        int fixStart;
        string fixFor;
        Speller.Fix fix, cachedFix;
        int seq;
        bool passwordField;
        bool afterComplexAccept; // just inserted a Thai/Lao word: predict the next one without a space
        string finishedWord;     // the word you just finished with the accept key (no completions of it until the next key)
        bool ghostFits = true;   // the top English completion fits the words before it (see Model.TopFitsContext)
        IntPtr fgCache;
        bool fgExcluded;

        public Engine(Settings settings)
        {
            var ui = Application.Current.Dispatcher;
            Settings = settings;
            bool freshInstall = !System.IO.File.Exists(Paths.Model);
            Model = new Model(Paths.Model);
            if (freshInstall) Model.ImportStarterWords(); // a new install starts with the built-in learned words
            Theme = Theme.From(settings);
            System.Threading.Tasks.Task.Run(() =>
            {
                try { Model.Lex = Lexicon.LoadEmbedded(thaiLater: true); } catch { } // suggestions work without it meanwhile; Thai loads when you first type Thai
                // Loading leaves ~30 MB of temporary strings and lists behind; give it back now.
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, true, true);
                Trace.Log("lexicon loaded; managed heap " + GC.GetTotalMemory(false) / (1024 * 1024) + " MB, private " +
                    Process.GetCurrentProcess().PrivateMemorySize64 / (1024 * 1024) + " MB");
            });
            SetUpSpeller();

            bar = NewBar(Theme);
            ghost = new GhostWindow();
            ghost.Init();
            fade = new FadeWindow();
            fade.Init();
            flash = new FlashWindow();
            flash.Init();

            caret = new CaretLocator(ui);
            hooks = new InputHooks(ui)
            {
                KeyTyped = OnKey,
                MouseDown = Reset,
                LeftClick = delegate { youSelected = hooks.LastClickSelects; clickPt = hooks.LastClickPt; CheckWordSoon(true); },
                Scrolled = delegate { Trace.Log("wheel: hide"); Hide(); },
                Undo = UndoConvert,
                FocusChanged = OnFocusChanged,
                SelectionChanged = OnSelectionChanged,
                Accept = Accept,
                AcceptGhost = AcceptGhost,
                Escape = Hide,
                KeepTyped = KeepTyped,
                RemoveTypedThen = RemoveTypedThen,
                RemoveTypedThenClick = msg =>
                {
                    ClearTyped();
                    Keyboard.Send(0, "", deleteSelection: true);
                    Keyboard.Click(msg);
                    Reset();
                },
                Enabled = settings.Enabled,
            };
            CreateHelperBars();
            hooks.ShiftHeld = ShiftHeld;
            hooks.SymbolKey = SymbolKey;
            hooks.SymbolArrow = SymbolArrow;
            hooks.SymbolsRelease = SymbolsRelease;
            hooks.CloseSymbols = CloseSymbols;
            hooks.PickMarkAt = PickMarkAt;
            hooks.IsOverPopup = p => bar.Contains(p) || OverHelperBars(p);
            buf.WordCompleted = OnWordCompleted;

            Watch.Start(ui);
            aiTimer.Tick += delegate { aiTimer.Stop(); RunAi(); };
            Cloud = new CloudLearner(settings, LaoMemory);
            cloudTimer.Tick += delegate { cloudTimer.Stop(); RunCloud(); };
            // After you stop typing for a while, hand unused memory back to Windows (it pages back in on use).
            var trim = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            trim.Tick += delegate
            {
                if (trimmed || Environment.TickCount64 - lastActivity < 20000) return;
                trimmed = true;
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
            };
            trim.Start();
            // The very first time the popups are drawn, WPF/DWM need seconds of one-time setup (fonts, the
            // see-through ghost window). Do it now, off-screen, instead of while you're typing.
            ui.BeginInvoke(new Action(WarmUp), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        /// <summary>--dev-type: true once the word lists and the karaoke converter are ready.</summary>
        internal bool DevReady() { EnsureKaraoke(); return KaraokeReady; }

        /// <summary>--dev-type: types <paramref name="text"/> letter by letter and returns the bar after each letter.</summary>
        internal List<string> DevType(string text)
        {
            var rows = new List<string>();
            karaoke.Explain = new List<string>();
            double dc;
            rows.Add("convert: " + karaoke.Convert(text, out dc));
            rows.AddRange(karaoke.Explain.Take(6).Select(x => "    " + x));
            karaoke.Explain = null;
            buf.Reset();
            foreach (char ch in text)
            {
                typedLao = TextBuffer.IsThaiLao(ch); // as when you type it on the keyboard
                buf.Append(ch.ToString());
                var list = Build();
                PickGhost(list);
                rows.Add("[" + buf.Slice(0) + "]  =>  " + (list.Count == 0 ? "(nothing)" : string.Join(" | ", list.Select(s => s.Text + (s.Kind == SuggestionKind.Replace ? "" : "·" + s.Kind))))
                         + (ghostItem != null ? "   ghost: " + ghostItem.Text.Substring(ghostItem.PrefixLength) : ""));
            }
            return rows;
        }

        void WarmUp()
        {
            Trace.Log("warm-up start");
            Fonts2.Preload();
            var off = new RECT { Left = -30000, Top = -30000, Right = -29999, Bottom = -29980 };
            // Every kind of item the bar can show, so each font it needs (Lao, the icon font, ✦) loads now: the first
            // selection bar once froze the app for 4 s while the icon font loaded.
            bar.SetItems(new[]
            {
                new Suggestion { Kind = SuggestionKind.Word, Text = "warm" },
                new Suggestion { Kind = SuggestionKind.Lao, Text = "ສະບາຍດີ", Ai = true },
                new Suggestion { Kind = SuggestionKind.Fix, Text = "ທຸກຄົນ ✓" },
                new Suggestion { Kind = SuggestionKind.Snippet, Text = "สวัสดี" },
            }, 0);
            bar.ShowAtPoint(off.Left, off.Top); // not ShowAt: that keeps the bar on screen, so it would show in a corner
            ghost.ShowAt(new CaretResult { Rect = off, Exact = true }, "up", "warm", Theme);
            // Let one frame render, then hide them again (unless real typing already took over).
            Application.Current.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (current.Count == 0) bar.HideOverlay();
                if (!hooks.GhostShown) ghost.HideOverlay();
                Trace.Log("warm-up done; managed heap " + GC.GetTotalMemory(false) / (1024 * 1024) + " MB, private " +
                    Process.GetCurrentProcess().PrivateMemorySize64 / (1024 * 1024) + " MB");
            }), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        public void Start() { hooks.AcceptKey = Settings.AcceptKey; hooks.Start(); }
        public void Stop()
        {
            hooks.Stop();
            Ai.Dispose();
        }

        /// <summary>Call after any setting changed.</summary>
        public void Refresh()
        {
            hooks.Enabled = Settings.Enabled;
            hooks.AcceptKey = Settings.AcceptKey;
            fgCache = IntPtr.Zero;
            if (!Settings.AiEnabled) Ai.Stop();
            Theme = Theme.From(Settings);
            if (bar.SelfDrawn != Theme.SelfDrawn)
            {
                // Windows-drawn and self-drawn bars are different kinds of window; swap it.
                var old = bar;
                bar = NewBar(Theme);
                old.Close();
            }
            else bar.ApplyTheme(Theme);
            CreateHelperBars(); // the marks row and symbols follow the new look too
            Reset();
        }

        // ---------- input ----------

        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);
        long lastActivity = Environment.TickCount64;
        bool trimmed;

        /// <summary>Collect everything no longer used (compacting) and hand the unused pages back to Windows.</summary>
        public void FreeMemory()
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1));
        }

        void OnKey(KeyInfo k)
        {
            lastActivity = Environment.TickCount64;
            trimmed = false;
            if (Settings.AiEnabled) using (Watch.At("ai warm")) Ai.Warm(); // loads the model in the background on the first key after a break
            if (k.RemovedTyped)
            {
                // Backspace/Delete only took out the typed-in suggestion; your own text is unchanged.
                ClearTyped();
                typedDismissedFor = buf.Slice(0);
                Update();
                return;
            }
            ClearTyped(); // any other key that reaches here replaced or moved past it
            Trace.Log("key vk=" + k.Vk + " text=[" + k.Text + "] allowed=" + Allowed());
            afterComplexAccept = false;
            finishedWord = null;
            typedLao = false;
            if (!Allowed() || k.Shortcut)
            {
                Reset();
                if (k.Shortcut && k.Vk == 'A') { youSelected = true; CheckWordSoon(); } // Ctrl+A: everything selected, maybe karaoke to rewrite
                return;
            }
            switch (k.Vk)
            {
                case VK_BACK:
                    // Deleting isn't typing: no bar until you type again (in Lao one Backspace often only takes a
                    // tone mark, and the bar kept changing while the word hardly did).
                    buf.Backspace();
                    Hide();
                    return;
                case VK_RETURN:
                    buf.Append("\n");
                    break;
                case VK_ESCAPE:
                    Hide();
                    return;
                case VK_DELETE:
                    Hide(); // it removed the selected text, or text after the caret: what the bar offered no longer fits
                    return;
                case VK_LEFT: case VK_RIGHT: case VK_UP: case VK_DOWN:
                case VK_HOME: case VK_END: case VK_PRIOR: case VK_NEXT:
                    Reset();
                    youSelected = IsDown(VK_SHIFT); // Shift+arrows: you're selecting
                    CheckWordSoon(); // the caret may have landed on a misspelled word
                    return;
                case VK_TAB:
                    Reset();
                    return;
                default:
                    if (k.Text == null || k.Text.Any(char.IsControl)) return; // F-keys, media keys, dead keys...
                    typedLao = k.Text.Any(TextBuffer.IsThaiLao);
                    // A space or punctuation ends the Lao word: ໃ → ໄ first, so the word learned is the right one.
                    if (!typedLao && MaiMalaiAsYouType(k.Text)) break;
                    buf.Append(k.Text);
                    if (typedLao) { AmAsYouType(); MaiMuanAsYouType(); MaiMalaiAsYouType(null); }
                    break;
            }
            Update();
        }

        // ---------- ໄ → ໃ as you type ----------

        int maiFixAt = -1;
        string maiFixWord;
        readonly HashSet<string> maiKept = new HashSet<string>();

        /// <summary>ໄຈ → ໃຈ as you type (LaoSuggest.MaiMuan). A fix you change back by hand stays as you typed it.</summary>
        /// <summary>
        /// ໍ then າ typed (or with a tone mark between) becomes the one letter ຳ, the standard Lao spelling: they look the
        /// same, but search, sorting and spell check treat ໍາ and ຳ as different words. Also ໍ + tone + າ (ນໍ້າ → ນ້ຳ).
        /// </summary>
        void AmAsYouType()
        {
            if (!Settings.LaoAutoFix || hooks.TypedShown) return;
            string run = buf.CurrentRun;
            // the consonant it sits on too: Lao is deleted a whole letter (consonant + its marks) at a time
            var m = System.Text.RegularExpressions.Regex.Match(run, "([\u0E81-\u0EAE\u0EDC\u0EDD]\u0EBC?)([\u0EC8-\u0ECB]?)\u0ECD([\u0EC8-\u0ECB]?)\u0EB2$");
            if (!m.Success) return;
            string fixedText = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + "\u0EB3";
            Trace.Log("ໍາ → ຳ");
            Keyboard.Send(new System.Globalization.StringInfo(m.Value).LengthInTextElements, fixedText, old: m.Value);
            for (int n = 0; n < m.Value.Length; n++) buf.Backspace();
            buf.Append(fixedText);
        }

        void MaiMuanAsYouType()
        {
            if (!Settings.LaoAutoFix || Model.Lex == null || hooks.TypedShown) return;
            string run = buf.CurrentRun;
            int i;
            string word, fixedText = LaoSuggest.MaiMuan(Model.Lex, run, buf.Slice(0).Substring(0, buf.RunStart), out i, out word);
            if (fixedText == null) return;
            int at = buf.RunStart + i;
            string key = at + "|" + word;
            if (maiKept.Contains(key)) return;
            if (maiFixAt == at && maiFixWord == word) { maiKept.Add(key); return; } // you put ໄ back: keep it
            string typed = run.Substring(i);
            Trace.Log("mai muan: " + typed + " -> " + fixedText);
            Keyboard.Send(new System.Globalization.StringInfo(typed).LengthInTextElements, fixedText, old: typed);
            for (int n = 0; n < typed.Length; n++) buf.Backspace();
            buf.Append(fixedText);
            maiFixAt = at;
            maiFixWord = word;
        }

        /// <summary>
        /// ໃປ → ໄປ once the word (syllable) is finished (LaoSuggest.MaiMalai): people unsure which of the two to use
        /// get the right one at once. <paramref name="ending"/>: the space or punctuation just typed (not yet in the
        /// buffer), or null after a Lao letter. A fix you change back by hand stays as you typed it.
        /// </summary>
        bool MaiMalaiAsYouType(string ending)
        {
            if (!Settings.LaoAutoFix || Model.Lex == null || hooks.TypedShown) return false;
            string all = buf.Slice(0);
            if (ending != null && (all.Length == 0 || !TextBuffer.IsThaiLao(all[all.Length - 1]))) return false;
            int from = Math.Max(0, all.Length - 12);
            string tail = all.Substring(from) + (ending ?? "");
            int i;
            string word, fixedText = LaoSuggest.MaiMalai(Model.Lex, tail, out i, out word);
            if (fixedText == null) return false;
            int at = from + i;
            string key = "malai|" + at + "|" + word;
            if (maiKept.Contains(key)) return false;
            if (maiFixAt == at && maiFixWord == word) { maiKept.Add(key); return false; } // you put ໃ back: keep it
            string typed = tail.Substring(i);
            Trace.Log("mai malai: " + typed + " -> " + fixedText);
            Keyboard.Send(new System.Globalization.StringInfo(typed).LengthInTextElements, fixedText, old: typed);
            string inBuf = ending == null ? typed : typed.Substring(0, typed.Length - ending.Length);
            for (int n = 0; n < inBuf.Length; n++) buf.Backspace();
            buf.Append(fixedText); // with the ending, which completes the (fixed) word
            maiFixAt = at;
            maiFixWord = word;
            return true;
        }

        void OnWordCompleted(string word, string prev1, string prev2, int casing)
        {
            if (Allowed()) Model.Learn(word, prev1, prev2, casing);
        }

        void OnFocusChanged()
        {
            Reset();
            passwordField = false;
            // Check the new field right away so we know if it's a password box before you type.
            caret.Request(delegate (CaretResult r) { passwordField = r.IsPassword; });
        }

        void OnSelectionChanged()
        {
            bar.SetSelected(hooks.Selecting && !hooks.InMarks ? hooks.Selected : -1);
            SyncToneRow();
        }

        public void Reset()
        {
            afterComplexAccept = false;
            buf.Reset();
            Hide();
            if (hooks != null && hooks.SymbolsOpen) CloseSymbols();
        }

        void Hide()
        {
            seq++; // drops any caret lookup still on its way
            aiSeq++; // and any AI answer: it was for text you've moved away from
            aiTimer.Stop();
            HideBar();
        }

        /// <summary>The welcome screen's "Try it here" box: the one window of our own the app suggests in.</summary>
        public static IntPtr Practice;

        bool Allowed()
        {
            if (!Settings.Enabled || passwordField) return false;
            IntPtr fg = GetForegroundWindow();
            if (Practice != IntPtr.Zero && fg == Practice) return true;
            if (fg != fgCache)
            {
                fgCache = fg;
                string name = fgName = ProcessName(fg, out fgExcluded);
                fgExcluded = fgExcluded || Settings.ExcludedApps.Any(a => string.Equals(a.Replace(".exe", ""), name, StringComparison.OrdinalIgnoreCase));
                fgShell = ShellProcesses.Contains(name);
            }
            if (fgExcluded) return false;
            // Start / Search cover the whole screen but aren't games.
            return fgShell || !(Settings.DisableInFullscreen && Fullscreen.IsActive(fg));
        }

        bool fgShell;

        /// <summary>
        /// Typing in Start or Search: the box shows its own results list, so it's treated like a browser's address
        /// bar (our bar on the other side of it, beside the caret when that side is the taskbar; Down and Enter stay
        /// with Windows' results).
        /// </summary>
        bool InShellSearch { get { return fgShell && SearchHosts.Contains(fgName); } }

        /// <summary>Apps (process names) that pop up a Bold / Italic toolbar above text you select.</summary>
        static readonly HashSet<string> SelectionToolbarApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WhatsApp", "WhatsApp.Root", "Notion",
        };

        static readonly HashSet<string> SearchHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "StartMenuExperienceHost", "SearchHost", "SearchApp",
        };
        static readonly HashSet<string> ShellProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "StartMenuExperienceHost", "SearchHost", "SearchApp", "ShellExperienceHost", "ShellHost", "explorer", "TextInputHost",
        };

        static string ProcessName(IntPtr hwnd, out bool isSelf)
        {
            isSelf = false;
            try
            {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                isSelf = pid == (uint)Environment.ProcessId;
                return Process.GetProcessById((int)pid).ProcessName;
            }
            catch { return ""; }
        }

        // ---------- the word you clicked on ----------

        System.Windows.Threading.DispatcherTimer wordTimer;
        bool youSelected; // the text now selected was selected by you
        bool wordFromClick; // the word check was started by a click (not an arrow key)
        POINT clickPt;

        /// <summary>
        /// Did the click land on the text the caret is in? Clicking a window's title bar, the taskbar or a button
        /// leaves the caret where it was, in text you didn't touch: no bar over it then.
        /// </summary>
        bool ClickedNearCaret(CaretResult r)
        {
            // A click on text puts the caret at the nearest letter (or at the end of the line, when you click past it):
            // on the same line, never far to the left of the click.
            int h = Math.Max(16, r.Rect.Bottom - r.Rect.Top);
            int mid = (r.Rect.Top + r.Rect.Bottom) / 2;
            return Math.Abs(clickPt.Y - mid) <= h * 1.5 && clickPt.X >= r.Rect.Left - h * 1.5;
        }

        /// <summary>After a click or arrow key, once the caret has settled: offer fixes for the word it's in.</summary>
        void CheckWordSoon(bool fromClick = false)
        {
            wordFromClick = fromClick;
            if (wordTimer == null)
            {
                wordTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                wordTimer.Tick += delegate { wordTimer.Stop(); CheckWordAtCaret(); };
            }
            wordTimer.Stop();
            wordTimer.Start();
        }

        /// <summary>
        /// The caret is in (or right after) a word: a misspelled English word gets spelling fixes, a Lao word its
        /// other tones. Picking one replaces the whole word, the letters after the caret too.
        /// </summary>
        void CheckWordAtCaret() { CheckWordAtCaret(0); }

        void CheckWordAtCaret(int attempt)
        {
            if (!Allowed() || hooks.TypedShown) return;
            EnsureKaraoke();
            int mine = ++seq;
            caret.Request(delegate (CaretResult r)
            {
                Trace.Log("word check " + attempt + ": seq " + mine + "/" + seq + " exact=" + (r != null && r.Exact) + " before=[" + (r == null || r.TextBefore == null ? "null" : r.TextBefore.Substring(Math.Max(0, r.TextBefore.Length - 12))) + "] after=[" + (r == null || r.TextAfter == null ? "null" : r.TextAfter.Substring(0, Math.Min(12, r.TextAfter.Length))) + "] sel=[" + (r == null ? "" : r.Selected) + "]");
                if (mine != seq || r == null || r.IsPassword) return;
                if (InShellSearch) r.OwnList = true;
                if (r.ReadOnly || r.OwnList) { Trace.Log("word check: text you can't edit, or a box with its own list"); return; } // a web page, a PDF: nothing to offer
                // Only a selection you made (drag, double-click, Shift+arrows, Ctrl+A), not one the app made by itself.
                if (!string.IsNullOrWhiteSpace(r.Selected)) { if (youSelected) OfferForSelection(r); return; }
                // Some apps (browsers) take a moment to report the text after a click: look once more.
                if ((!r.Exact || r.TextBefore == null) && attempt == 0)
                {
                    var again = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                    again.Tick += delegate { again.Stop(); if (mine == seq) CheckWordAtCaret(1); };
                    again.Start();
                    return;
                }
                if (!r.Exact || r.TextBefore == null) return;
                string before = r.TextBefore.Replace("\r", ""), after = (r.TextAfter ?? "").Replace("\r", "");
                buf.Resync(before); // typing on from here continues normally
                // Clicking into text only opens the bar if you asked for that (Settings → General); it would cover
                // the text you're reading.
                if (!Settings.ClickSuggestions) return;
                // Text already in a box you only switched to (title bar, taskbar, a button): leave it alone until you
                // click on it or type.
                if (wordFromClick && !ClickedNearCaret(r)) { Trace.Log("word check: the click wasn't on this text"); return; }
                int a = before.Length;
                while (a > 0 && TextBuffer.IsWordChar(before[a - 1])) a--;
                int b = 0;
                while (b < after.Length && TextBuffer.IsWordChar(after[b])) b++;
                string left = before.Substring(a), right = after.Substring(0, b), word = left + right;
                if (word.Length < 2) return;
                var list = new List<Suggestion>();
                int max = Math.Max(Settings.MaxSuggestions, 6);
                if (Segmenter.IsComplex(word))
                {
                    if (!KaraokeReady) return;
                    // The Lao word the caret is in; right between two words, the one before it.
                    var bounds = Segmenter.Boundaries(word);
                    int caretAt = left.Length, start = 0, end = word.Length;
                    foreach (int x in bounds) if (x < caretAt || (x == caretAt && caretAt == 0)) start = x;
                    foreach (int x in bounds) if (x > start) { end = x; break; }
                    string lao = word.Substring(start, end - start);
                    string prevLao = start > 0 ? word.Substring(bounds.Where(x => x < start).DefaultIfEmpty(0).Max(), start - bounds.Where(x => x < start).DefaultIfEmpty(0).Max()) : null;
                    int nextEnd = bounds.Where(x => x > end).DefaultIfEmpty(word.Length).Min();
                    string nextLao = end < word.Length ? word.Substring(end, nextEnd - end) : null;
                    string leftPart = word.Substring(start, Math.Max(0, caretAt - start));
                    string rightPart = caretAt < end ? word.Substring(caretAt, end - caretAt) : "";
                    if (Settings.LaoCheck)
                    {
                        // A mistake in this word (or touching it): the fix rewrites the Lao around the caret.
                        var issues = LaoCheck.Check(word).Where(f => f.Start < end && f.Start + Math.Max(f.Length, 1) > start).ToList();
                        if (issues.Count > 0)
                            list.Add(new Suggestion
                            {
                                Kind = SuggestionKind.Replace, Text = LaoChecker.Label(issues, word), Value = LaoChecker.Apply(word, issues), Complex = true,
                                Old = left, PrefixLength = left.Length, After = new System.Globalization.StringInfo(right).LengthInTextElements, SpellFix = true,
                            });
                    }
                    // A correct word in your text needs nothing: its tones only when it isn't a real word.
                    if (!LaoWordOk(lao))
                    foreach (string v in karaoke.ToneVariants(lao).Take(max - list.Count))
                        list.Add(new Suggestion
                        {
                            Kind = SuggestionKind.Replace, Text = v, Value = v, Complex = true, Old = leftPart, PrefixLength = leftPart.Length,
                            After = new System.Globalization.StringInfo(rightPart).LengthInTextElements,
                            Spelling = karaoke.SpellingOf(lao), Swapped = lao, Prev = prevLao, Next = nextLao,
                        });
                }
                else if (KaraokeReady && word.All(c => c < 128 && char.IsLetter(c)) && LooksKaraoke(word, before, after))
                {
                    // A word of a karaoke sentence: its Lao, all the tones.
                    foreach (string w in karaoke.WordOptions(word, null, max))
                        list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = w, Value = w, Complex = true, Old = left, PrefixLength = left.Length, After = right.Length, Spelling = word });
                }
                // Spelling fixes for English (or karaoke with no Lao match). Always, even with the sentence fixer
                // off: you asked about this word.
                if (list.Count == 0 && !Segmenter.IsComplex(word) && word.All(c => c < 128 && (char.IsLetter(c) || c == '\'')))
                    foreach (string fix in speller.Suggestions(word, max))
                        list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = fix, Value = fix, Old = left, PrefixLength = left.Length, After = right.Length });
                Trace.Log("word check: [" + word + "] -> " + list.Count + " options");
                if (list.Count == 0) return;
                current = list;
                hooks.Count = list.Count;
                hooks.Selecting = false;
                ghostItem = null;
                lastCaret = r;
                bar.SetItems(list, -1);
                ShowPopups(r);
            });
        }

        /// <summary>Other common real words with the same karaoke spelling as <paramref name="lao"/> (ໄດ້ → ໃດ), at most 3.</summary>
        List<string> SoundAlikes(string lao)
        {
            string spelling = karaoke.SpellingOf(lao);
            if (string.IsNullOrEmpty(spelling)) return new List<string>();
            return karaoke.WordOptions(spelling, null, 8)
                          .Where(w => w != lao && RealLao(w) && karaoke.Frequency(w) >= 50)
                          .Take(3).ToList();
        }

        /// <summary>A Lao word that exists (in the word lists or the dictionary), not just a spelling of the sounds.</summary>
        bool RealLao(string w)
        {
            // (the word lists also hold scraps from the web like ອສ, ເຮລ, even common ones: dictionary or everyday words only)
            return karaoke != null && karaoke.Ready && (Karaoke.InDictionary(w) || karaoke.IsEveryday(w));
        }

        /// <summary>A real, correctly spelled Lao word (no need to offer it other tones).</summary>
        bool LaoWordOk(string w)
        {
            if (karaoke == null || !karaoke.Ready) return true;
            return karaoke.IsEveryday(w) || (karaoke.IsRealWord(w) && karaoke.IsCleanWord(w) && karaoke.Frequency(w) >= 20 && !karaoke.IsFragment(w));
        }

        /// <summary>Is this ASCII word karaoke Lao (one of its spellings, or in a line that reads as karaoke)?</summary>
        bool LooksKaraoke(string word, string before, string after)
        {
            if (karaoke.IsKnownSpelling(word) && karaoke.EnglishShare(word) < 0.5) return true;
            // Otherwise it takes other karaoke words around it: a lone "espicially" is an English typo.
            int nl = before.LastIndexOf('\n');
            string line = before.Substring(nl + 1) + after.Split('\n')[0];
            var others = line.Split(new[] { ' ', ',', '.', '!', '?' }, StringSplitOptions.RemoveEmptyEntries)
                             .Where(w => w.All(c => c < 128 && char.IsLetter(c)) && !string.Equals(w, word, StringComparison.OrdinalIgnoreCase)).ToList();
            return others.Count >= 2 && karaoke.EnglishShare(string.Join(" ", others)) < 0.5;
        }

        /// <summary>
        /// You selected text: karaoke gets its Lao (and the next most likely reading), English with mistakes its
        /// fix. Picking one types it over the selection.
        /// </summary>
        void OfferForSelection(CaretResult r)
        {
            string text = r.Selected;
            lastSelectedText = text;
            if (text.Length > 2000 || text.Trim().Length < 2) return;
            var list = new List<Suggestion>();
            // English typed with the Lao keyboard on ("ໄ້ັະ ັພຳ" → what are): the English, nothing else.
            string english = WrongKeyboardSelection(text);
            if (english != null)
                list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = LaoPreview(english, null), Value = english, OverSelection = true });
            else if (text.Any(ThaiLao.IsThai) && ThaiToLao != null)
            {
                var both = thaiLao.Convert(text, 3);
                for (int i = 0; i < both.Count; i++)
                    list.Add(new Suggestion { Kind = SuggestionKind.Lao, Text = LaoPreview(both[i], both[i == 0 ? Math.Min(1, both.Count - 1) : 0]), Value = both[i], OverSelection = true });
            }
            else
            {
            bool latin = text.Any(c => c < 128 && char.IsLetter(c));
            // One word is karaoke only if it's a known spelling ("kh"); a lone "teh" is a typo.
            string[] typedWords = text.Split(new[] { ' ', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool karaokeText = typedWords.Length > 1 ? karaoke != null && karaoke.EnglishShare(text) < 0.5
                                                     : karaoke != null && karaoke.IsKnownSpelling(text.Trim()) && karaoke.EnglishShare(text) < 0.5;
            // One word that isn't a common English word and reads as a real Lao word ("sathanakarn" ສະຖານະການ): karaoke
            // too, with the English spelling fixes after it.
            bool alsoEnglish = false;
            if (!karaokeText && typedWords.Length == 1 && KaraokeReady && karaoke.EnglishShare(text) < 0.5)
            {
                double c1;
                string one = karaoke.Convert(text.Trim(), out c1);
                if (one != null && c1 >= 0.6 && (karaoke.IsRealWord(one) || karaoke.IsEveryday(one) || Karaoke.InDictionary(one))) { karaokeText = true; alsoEnglish = true; }
            }
            // Lao with Latin letters in it ("ສະໃຈ day"): the Latin is karaoke, even when it's also an English word.
            if (karaoke != null && text.Any(c => c >= '\u0E80' && c <= '\u0EFF')) karaokeText = true;
            if (KaraokeReady && latin && karaokeText)
            {
                double confidence;
                string other, lao = ConvertMixed(text, out confidence, out other);
                if (lao != null && confidence >= 0.5 && lao != text && lao.Any(TextBuffer.IsThaiLao))
                {
                    list.Add(new Suggestion { Kind = SuggestionKind.Lao, Text = LaoPreview(lao, other), Value = lao, OverSelection = true });
                    if (other != null && other != lao)
                        list.Add(new Suggestion { Kind = SuggestionKind.Lao, Text = LaoPreview(other, lao), Value = other, OverSelection = true });
                }
                if (alsoEnglish && speller.Available)
                {
                    string word = text.Trim();
                    string lead = text.Substring(0, text.Length - text.TrimStart().Length), trail = text.Substring(text.TrimEnd().Length);
                    foreach (string fix in speller.Suggestions(word, 3))
                        list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = fix, Value = lead + fix + trail, OverSelection = true });
                }
            }
            else if (latin && speller.Available)
            {
                string word = text.Trim();
                if (!word.Contains(' ') && word.All(c => c < 128 && (char.IsLetter(c) || c == '\'')))
                {
                    string lead = text.Substring(0, text.Length - text.TrimStart().Length), trail = text.Substring(text.TrimEnd().Length);
                    foreach (string fix in speller.Suggestions(word, Math.Max(Settings.MaxSuggestions, 6)))
                        list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = fix, Value = lead + fix + trail, OverSelection = true });
                }
                else
                {
                    var f = speller.Correct(text, false);
                    if (f != null) list.AddRange(EnglishFixItems(f, true));
                }
            }
            if (list.Count == 0 && Settings.LaoCheck && text.Any(TextBuffer.IsThaiLao))
            {
                var issues = LaoCheck.Check(text);
                if (issues.Count > 0)
                    list.Add(new Suggestion { Kind = SuggestionKind.Fix, Text = LaoChecker.Label(issues, text), Value = LaoChecker.Apply(text, issues), OverSelection = true });
            }
            }
            if (list.Count == 0) return;
            // The bar goes by the selection (its first line); the caret itself may be hidden while text is selected.
            var at = r.SelectionRect.Width > 0 || r.SelectionRect.Height > 0
                ? new CaretResult { Rect = new RECT { Left = r.SelectionRect.Left, Top = r.SelectionRect.Top, Right = r.SelectionRect.Left + 1, Bottom = r.SelectionRect.Bottom }, Exact = true }
                : new CaretResult { Rect = r.Rect, Exact = r.Exact };
            if (!at.Exact) return;
            // Apps that show their own formatting toolbar right above selected text: when our bar goes above, it goes above
            // that toolbar's place, not on top of it. Everywhere else it stays right by the text.
            if (SelectionToolbarApps.Contains(fgName)) at.Rect.Top -= 52;
            current = list;
            hooks.Count = list.Count;
            hooks.Selecting = false;
            ghostItem = null;
            lastCaret = null;
            bar.SetItems(list, -1);
            ShowPopups(at);
            WatchPlace(at.Rect, false); // the caret may sit at either end of the selection: only that there is one counts
        }

        /// <summary>Types the pick over the selected text (a karaoke rewrite or a spelling fix) and learns from it.</summary>
        void ReplaceSelection(Suggestion s)
        {
            string text = s.Value;
            Keyboard.Send(0, text);
            if (lastSelectedText != null) ArmUndo(text, lastSelectedText);
            buf.Reset();
            if (s.Kind == SuggestionKind.Lao && karaoke != null)
            {
                if (lastSelectedText != null && Allowed())
                    Cloud.Picked(lastSelectedText, text.Trim(), current.Where(x => x.Kind == SuggestionKind.Lao).Select(x => x.Value.Trim()), null);
                karaoke.Remember(text);
                if (Allowed())
                    foreach (string w in Segmenter.Words(text.Trim()))
                        if (TextBuffer.IsLearnable(w) && Segmenter.IsComplex(w)) Model.Learn(w, null, null, 0);
            }
            Hide();
            caret.RequestTextBoxes(new System.Globalization.StringInfo(text.TrimEnd()).LengthInTextElements, 60, boxes =>
            {
                flash.Play(boxes, Theme.Accent);
                Update();
            });
        }

        // ---------- suggestions ----------

        void Update()
        {
            // The old ghost text is now in the wrong place (the letter you typed landed under it): hide it
            // right away and redraw it once we know where the caret went.
            Trace.Log("update start buf=[" + buf.CurrentRun + "]");
            hooks.GhostShown = false;
            using (Watch.At("update: hide ghost")) ghost.HideOverlay();
            using (Watch.At("update: rebuild")) if (!Rebuild()) HideBar();
            Trace.Log("rebuilt " + current.Count);
            // Ask the AI once you pause briefly (any newer key cancels the pending/in-flight request).
            aiSeq++;
            aiTimer.Stop();
            if (AiWanted()) aiTimer.Start();
            cloudSeq++;
            cloudTimer.Stop();
            if (cloudTyped != null && Cloud.Wanted && Allowed()) cloudTimer.Start();

            // Even with nothing to show yet, ask the app for its real text: if we missed keys (or you clicked
            // into existing text) the resync below may turn up suggestions after all.
            int mine = ++seq;
            int tries = 0;
            Action<CaretResult> onCaret = null;
            onCaret = delegate (CaretResult r)
            {
                // The app may not have drawn the letter you just typed yet: its text then lacks our last
                // characters and the caret is one letter behind (the grey text would land on top of that
                // letter). Look again shortly instead of drawing in the wrong place.
                // Same when the text is there but the caret hasn't moved yet: it sits left of the end of the word.
                bool caretBehind = r.Exact && r.WordLength > 0 && r.WordRect.Width > 0
                    && Math.Abs(r.WordRect.Top - r.Rect.Top) < r.WordRect.Height && r.Rect.Left < r.WordRect.Right - 3;
                if (mine == seq && tries < 4 && (caretBehind || (r.TextBefore != null && buf.Length > 0
                    && !r.TextBefore.EndsWith(buf.Slice(Math.Max(0, buf.Length - 2)), StringComparison.Ordinal))))
                {
                    tries++;
                    caret.Request(onCaret);
                    return;
                }
                Trace.Log("caret " + r.Rect.Left + "," + r.Rect.Top + " " + r.Rect.Width + "x" + r.Rect.Height + " word " + r.WordRect.Left + "," + r.WordRect.Top + " " + r.WordRect.Width + "x" + r.WordRect.Height + " font=" + r.FontName + " " + r.FontSizePt + "pt baseline=" + r.BaselineY);
                Trace.Log("caret result seq=" + mine + "/" + seq + " exact=" + r.Exact + (r.Approx ? " approx" : "") + " text=[" + (r.TextBefore == null ? "null" : r.TextBefore.Substring(Math.Max(0, r.TextBefore.Length - 20))) + "] word=" + r.WordLength);
                if (mine != seq) return;
                // No text caret (or read-only text) means you're not typing into a text box: show nothing,
                // rather than a bar floating at the mouse.
                if (!r.Exact) { lastCaret = null; HideBar(); return; }
                // The box has its own suggestion list open (address bar, search box): stay out of its way, or the
                // arrow keys would come to our bar instead of that list.
                // The box has its own suggestion list (address bar, search box): our bar goes on the other side of it
                // and our grey text stays off (the box completes inline itself), so Down always reaches its list.
                if (InShellSearch)
                {
                    r.OwnList = true; // Start / Search: its results list is right under the box
                    // What follows the caret there is Windows filling in its top result ("s|ettings"), not your text.
                    r.TextAfter = "";
                }
                if (r.OwnList) ghostItem = null;
                lastCaret = r;
                passwordField = r.IsPassword;
                if (r.IsPassword)
                {
                    Reset();
                    return;
                }
                if (buf.Resync(r.TextBefore))
                {
                    Trace.Log("resynced buf=[" + buf.CurrentRun + "]");
                    using (Watch.At("callback: rebuild")) if (!Rebuild()) { HideBar(); return; }
                }
                if (current.Count == 0) return;
                // Typing inside Lao text (more of it after the caret) or inside a word: suggestions only at the end of
                // a word, sentence or paragraph. A spelling fix still shows when there's a mistake.
                if (MidText(r) && (InLaoText(r) || InsideWord(r)))
                {
                    var keep = current.Where(x => x.Kind == SuggestionKind.Fix || x.SpellFix).ToList();
                    if (keep.Count == 0) { Trace.Log("inside Lao text: no bar, after=[" + string.Concat((r.TextAfter ?? "").Take(12).Select(ch => ch < 32 || ch > 126 ? "\\u" + ((int)ch).ToString("X4") : ch.ToString())) + "]"); HideBar(); return; }
                    current = keep;
                    hooks.Count = keep.Count;
                    bar.SetItems(keep, -1);
                }
                // You're editing in the middle of text ("this is| an issue", "tele|pathy"): grey letters would land
                // on top of what follows. Show only the bar; a pick replaces the word (see Insert).
                if (MidText(r))
                {
                    Trace.Log("text after the caret: bar only");
                    ghostItem = null;
                }
                // The app still hasn't drawn your last letters (we gave up waiting): its caret is behind, so grey
                // text would land on top of them. Show the bar only, until the next key.
                if (r.TextBefore != null && buf.Length > 0 && !r.TextBefore.EndsWith(buf.Slice(Math.Max(0, buf.Length - 2)), StringComparison.Ordinal))
                {
                    Trace.Log("app behind, no ghost");
                    ghostItem = null;
                }
                ShowPopups(r);
                Trace.Log("callback done");
            };
            caret.Request(onCaret);
        }

        /// <summary>Does a box's own list open downward from here? Yes, unless the box sits in the lower part of the screen.</summary>
        static bool ListOpensDown(RECT caret)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromPoint(new POINT { X = caret.Left, Y = caret.Bottom }, 2), ref mi)) return true;
            return caret.Bottom < mi.rcWork.Top + (mi.rcWork.Bottom - mi.rcWork.Top) * 0.6;
        }

        /// <summary>Draw the bar (and the ghost text, if any) for the current suggestions at caret <paramref name="r"/>.</summary>
        void ShowPopups(CaretResult r)
        {
            // A box with its own list (it opens downward, unless the box is low on the screen): ours on the other side.
            bool preferAbove = r.OwnList ? ListOpensDown(r.Rect) : Settings.Position == "Above";
            lastBarCaret = r.Rect; lastBarPreferAbove = preferAbove; lastBarStrict = r.OwnList;
            using (Watch.At("bar.ShowAt")) hooks.BarBelow = bar.ShowAt(r.Rect, preferAbove, r.OwnList);
            hooks.PopupShown = true;
            // Ghost text needs the real caret; never guess its spot from the mouse.
            if (TipHandles)
            {
                hooks.GhostShown = false;
                ghost.HideOverlay();
            }
            else if (ghostItem != null && r.Exact && !r.Approx && TypedModeFits(ghostItem))
            {
                // "Typed" mode: put the rest of the word into the app itself, selected, so the app draws it in
                // its own font. Shift+Right keeps it; anything else replaces or removes it (see InputHooks).
                ghost.HideOverlay();
                hooks.GhostShown = false;
                if (typedItem == null || typedItem.Text != ghostItem.Text)
                {
                    Keyboard.SendSelected(ghostItem.Text.Substring(ghostItem.PrefixLength));
                    typedItem = ghostItem;
                    hooks.TypedShown = true;
                    FadeTypedSoon(ghostItem, r);
                }
                hooks.TypedShown = true;
            }
            else if (ghostItem != null && r.Exact && !r.Approx && !(Settings.InlineMode == "Typed" && typedDismissedFor == buf.Slice(0)))
            {
                bool drawn;
                using (Watch.At("ghost.ShowAt")) drawn = ghost.ShowAt(r, ghostItem.Text.Substring(ghostItem.PrefixLength), ghostItem.Text.Substring(0, ghostItem.PrefixLength), Theme);
                // The accept key only finishes a word you can actually see.
                hooks.GhostShown = drawn;
                if (drawn && Trace.On) SnapForTrace(r);
            }
            else
            {
                hooks.GhostShown = false;
                ghost.HideOverlay();
            }
            Trace.Log("popups shown, ghost=" + (ghostItem == null ? "none" : ghostItem.Text));
            WatchPlace(r.Rect, true);
            ShowMarksRow();
        }

        // ---------- Lao keyboard helpers: the marks row and the symbols palette ----------

        // Tone marks: a row inside the suggestion bar's own box, opened by the arrow toward the bar a second time.
        // Symbols: one box of their own (grid), in the same look.
        SuggestionWindow symBar;
        List<string> markValues = new List<string>(), markLabels = new List<string>();
        // Last row = nearest the text box: numbers and the most used symbols, so "1" is one arrow press away.
        static readonly string[] SymGrid = { "[]{}\\|`~<>^*_=", "@#$%&()-+/:;'\"", "1234567890.,?!" };
        int symRow = -1, symCol;   // symRow: index in SymGrid (not on screen)
        bool symBelow;             // the box opened below the cursor: rows shown the other way up
        RECT symAnchor;
        const string MidClass = "ກຈດຕບປຢອ";
        RECT lastBarCaret;
        bool lastBarPreferAbove, lastBarStrict;

        void CreateHelperBars()
        {
            if (symBar != null) symBar.Close();
            symBar = new SuggestionWindow(Theme.SelfDrawn);
            symBar.Init(Theme);
            symBar.GridClicked = (r, c) => TypeSymbol(SymGrid[SymRowAt(r)][c].ToString());
            bar.GridClicked = (r, c) => PickMarkAt(c);
        }

        bool OverHelperBars(POINT p) { return symBar != null && symBar.Contains(p); }

        /// <summary>
        /// Typing with the Lao keyboard, right after a consonant (or consonant + vowel): its tone marks are made ready
        /// (ກ່ ກ້, and ກ໊ ກ໋ for mid-class consonants, grammar book p.30–34). They open inside the bar only when you press
        /// the arrow toward the bar a second time; Left/Right and Space pick one.
        /// </summary>
        void ShowMarksRow()
        {
            hooks.MarksCount = 0;
            markValues = new List<string>();
            markLabels = new List<string>();
            if (bar.HasGrid && !hooks.InMarks) bar.SetGrid(null, false, -1, -1, false);
            if (!Settings.LaoMarksRow || !typedLao || !hooks.PopupShown) return;
            string all = buf.Slice(0);
            if (all.Length == 0) return;
            char last = all[all.Length - 1];
            Func<char, bool> isCons = c => (c >= 'ກ' && c <= 'ຮ') || c == 'ໜ' || c == 'ໝ';
            string cons = null, vowel = "";
            if (isCons(last)) cons = last.ToString();
            else if ("ິີຶືັົຸູໍ".IndexOf(last) >= 0 && all.Length >= 2 && isCons(all[all.Length - 2])) { cons = all[all.Length - 2].ToString(); vowel = last.ToString(); }
            if (cons == null) return;
            bool mid = MidClass.IndexOf(cons[0]) >= 0;
            foreach (char tone in "່້" + (mid ? "໊໋" : ""))
            {
                markValues.Add(tone.ToString());
                markLabels.Add(cons + vowel + tone);
            }
            hooks.MarksCount = markValues.Count;
        }

        /// <summary>Opens / updates / closes the tone row as the arrows move into it and out again.</summary>
        void SyncToneRow()
        {
            if (hooks.InMarks && markValues.Count > 0 && bar.IsShown)
            {
                bool opening = !bar.HasGrid;
                bar.SetGrid(new List<IList<string>> { markLabels }, !hooks.BarBelow, 0, hooks.MarksSelected, opening);
                if (opening) PlaceBarAgain();
            }
            else if (bar.HasGrid)
            {
                bar.SetGrid(null, false, -1, -1, false);
                PlaceBarAgain();
            }
        }

        /// <summary>The bar changed height (the tone row opened or closed): put it back by the caret.</summary>
        void PlaceBarAgain()
        {
            if (bar.IsShown) bar.ShowAt(lastBarCaret, lastBarPreferAbove, lastBarStrict);
        }

        void PickMarkAt(int idx)
        {
            if (idx < 0 || idx >= markValues.Count) return;
            string mark = markValues[idx];
            Keyboard.Send(0, mark);
            buf.Append(mark);
            Update();
        }

        System.Windows.Threading.DispatcherTimer shiftTimer;

        /// <summary>
        /// Shift went down on its own: if it's still held a moment later — with the Lao keyboard on (and the keys you
        /// typed last were Lao) and the cursor in a text box — the English keyboard's symbols open in one box in the
        /// suggestion bar's place (the bar hides). While Shift is held: a number/symbol key types its English symbol and
        /// the arrows move through them; letting go of Shift types the one picked with the arrows and closes the box.
        /// </summary>
        void ShiftHeld()
        {
            if (!Settings.SymbolsPalette || !Allowed()) return;
            // Where the cursor is gets looked up right away, while the short wait runs, so the box is up quickly
            // (before the arrow you reach for: Shift + arrow before it opens selects text, as usual).
            // (Not at once: Shift + a letter, the usual case, shouldn't pay for a look-up it doesn't need.)
            ++shiftToken;
            shiftCaret = null; shiftCaretReady = false; shiftDue = false; shiftTicks = 0;
            if (shiftTimer == null)
            {
                shiftTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
                shiftTimer.Tick += delegate
                {
                    if (!hooks.ShiftStillAlone) { shiftTimer.Stop(); return; }
                    if (++shiftTicks == 1)
                    {
                        // 0.12 s: still only Shift — find the cursor now (takes ~0.07 s).
                        if (!InputHooks.LaoLayoutInFront() || !InputHooks.LastKeysLao) { shiftTimer.Stop(); return; }
                        int token = shiftToken;
                        caret.Request(r =>
                        {
                            if (token != shiftToken) return;
                            shiftCaret = r; shiftCaretReady = true;
                            OpenSymbolsIfDue();
                        });
                        return;
                    }
                    // 0.24 s: open (or as soon as the cursor is found).
                    shiftTimer.Stop();
                    shiftDue = true;
                    OpenSymbolsIfDue();
                };
            }
            shiftTimer.Stop();
            shiftTimer.Start();
        }

        int shiftToken, shiftTicks;
        CaretResult shiftCaret;
        bool shiftCaretReady, shiftDue;

        void OpenSymbolsIfDue()
        {
            if (!shiftDue || !shiftCaretReady || hooks.SymbolsOpen) return;
            shiftDue = false;
            var r = shiftCaret;
            if (!hooks.ShiftStillAlone || !InputHooks.LaoLayoutInFront() || !InputHooks.LastKeysLao) return;
            // Only in a text box you're typing in: not on the desktop, a web page, or a password box.
            if (r == null || !r.Exact || r.ReadOnly || r.IsPassword) return;
            Hide();
            symRow = -1; symCol = 0;
            symAnchor = r.Rect;
            RenderSymbols(true);
            hooks.SymbolsOpen = true;
        }

        /// <summary>Row on screen ↔ row in SymGrid (the same both ways): flipped when the box is below the cursor.</summary>
        int SymRowAt(int row) { return row < 0 ? -1 : symBelow ? SymGrid.Length - 1 - row : row; }

        void RenderSymbols(bool opening)
        {
            symBar.SetItems(new List<Suggestion>(), -1);
            if (opening || !symBar.IsShown)
            {
                // Place it first (the size doesn't depend on the row order), then fill it the right way up.
                symBelow = false;
                symBar.SetGrid(SymRows(), false, -1, 0, false);
                int w, h;
                symBar.Measure(out w, out h);
                // Always fully on screen: above the cursor, or below it when there's no room; slid in from the edges.
                var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(symAnchor.Left, symAnchor.Top)).WorkingArea;
                int x = Math.Max(area.Left + 4, Math.Min(symAnchor.Left - 10, area.Right - w - 4));
                int y = symAnchor.Top - h - 6;
                if (y < area.Top + 4) { y = symAnchor.Bottom + 6; symBelow = true; }
                y = Math.Max(area.Top + 4, Math.Min(y, area.Bottom - h - 4));
                if (symBelow || symRow >= 0) symBar.SetGrid(SymRows(), false, SymRowAt(symRow), symCol, false);
                symBar.ShowAtPointFaded(x, y);
            }
            else symBar.SetGrid(SymRows(), false, SymRowAt(symRow), symCol, false);
        }

        /// <summary>The rows as shown: the numbers row always next to the text box.</summary>
        List<IList<string>> SymRows()
        {
            var rows = SymGrid.Select(s => (IList<string>)s.Select(c => c.ToString()).ToList()).ToList();
            if (symBelow) rows.Reverse();
            return rows;
        }

        void SymbolArrow(int vk)
        {
            int last = SymGrid.Length - 1;
            // The first press (any arrow) picks "1": the row next to the text box, first column.
            if (symRow < 0) { symRow = last; symCol = 0; }
            else if (vk == VK_LEFT) symCol = Math.Max(0, symCol - 1);
            else if (vk == VK_RIGHT) symCol = Math.Min(SymGrid[symRow].Length - 1, symCol + 1);
            else
            {
                // Up/Down move on screen; toward the text box = toward the last row.
                bool towardBox = (vk == VK_DOWN) != symBelow;
                symRow = towardBox ? Math.Min(last, symRow + 1) : Math.Max(0, symRow - 1);
            }
            symCol = Math.Min(symCol, SymGrid[symRow].Length - 1);
            RenderSymbols(false);
        }

        void SymbolsRelease()
        {
            if (symRow >= 0) TypeSymbol(SymGrid[symRow][symCol].ToString());
            CloseSymbols();
        }

        void TypeSymbol(string s)
        {
            Keyboard.Send(0, s);
            buf.Append(s);
        }

        /// <summary>A number or symbol key while the symbols are open: the English keyboard's character for it.</summary>
        void SymbolKey(int vk, bool shift)
        {
            string s = WrongKeyboard.UsKey(vk, shift);
            if (s != null) TypeSymbol(s);
        }

        void CloseSymbols()
        {
            hooks.SymbolsOpen = false;
            symRow = -1;
            if (symBar != null) symBar.HideFaded();
        }

        // ---------- the bar keeps to its text box ----------

        System.Windows.Threading.DispatcherTimer placeTimer;
        IntPtr placeWindow;
        RECT placeWindowRect, placeCaret;
        bool placeCaretKnown;
        int placeMisses, placeTicks;

        /// <summary>
        /// While the bar shows: hide it once its text box is gone — another window in front, the window moved or
        /// minimized, or no text caret where it was (the box closed, scrolled away, or you're not typing anymore).
        /// </summary>
        void WatchPlace(RECT caretRect, bool caretKnown)
        {
            placeWindow = GetForegroundWindow();
            GetWindowRect(placeWindow, out placeWindowRect);
            Trace.Log("bar placed in " + fgName + " at " + caretRect.Left + "," + caretRect.Top + (caretKnown ? "" : " (selection)"));
            placeCaret = caretRect;
            placeCaretKnown = caretKnown;
            placeMisses = 0;
            placeTicks = 0;
            if (placeTimer == null)
            {
                placeTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                placeTimer.Tick += delegate { CheckPlace(); };
            }
            placeTimer.Stop();
            placeTimer.Start();
        }

        void CheckPlace()
        {
            if (!hooks.PopupShown && !hooks.GhostShown) { placeTimer.Stop(); return; }
            IntPtr fg = GetForegroundWindow();
            if (fg != placeWindow && fg != Practice) { Trace.Log("place: other window in front, hide"); Hide(); return; }
            RECT wr;
            if (IsIconic(fg) || !GetWindowRect(fg, out wr)
                || wr.Left != placeWindowRect.Left || wr.Top != placeWindowRect.Top || wr.Right != placeWindowRect.Right || wr.Bottom != placeWindowRect.Bottom)
            { Trace.Log("place: window moved or minimized, hide"); Hide(); return; }
            // Is the caret still there? Only while you're not typing or choosing (those keep the bar up to date
            // themselves) and never instead of a lookup the typing is waiting for.
            placeTicks++;
            if (placeTicks % 2 != 0 || hooks.Selecting || hooks.TypedShown || Environment.TickCount64 - lastActivity < 700
                || (wordTimer != null && wordTimer.IsEnabled)) return;
            int mine = seq;
            caret.Check(delegate (CaretResult r)
            {
                if (mine != seq || (!hooks.PopupShown && !hooks.GhostShown)) return;
                bool moved = placeCaretKnown && r.Exact
                    && (Math.Abs(r.Rect.Left - placeCaret.Left) > 12 || Math.Abs(r.Rect.Top - placeCaret.Top) > 12);
                // The bar for selected text: only while that text is still selected (not deleted or clicked away).
                bool selectionGone = !placeCaretKnown && r.Exact && string.IsNullOrWhiteSpace(r.Selected);
                if (selectionGone) Trace.Log("place: the selection is gone");
                if (selectionGone) moved = true;
                if (r.Exact && !moved) { placeMisses = 0; return; }
                // One miss can be the app being slow to answer; two in a row means the caret really is gone.
                if (++placeMisses < 2 && !moved) return;
                Trace.Log("place: " + (moved ? "caret moved to " + r.Rect.Left + "," + r.Rect.Top : "no text caret") + ", hide");
                Hide();
            });
        }

        // ---------- the Predictive Text keyboard (tip\PredictiveTip.cpp) ----------

        // The keyboard shows its own grey text inside the app; while it's handling the window in front, we
        // don't draw ours on top (the bar still shows).
        IntPtr tipWindow;
        long tipSeen;
        bool TipHandles { get { return tipWindow == GetForegroundWindow() && Environment.TickCount64 - tipSeen < 15000; } }

        /// <summary>
        /// For the keyboard: the rest of the word for the text before the cursor ("see you tomo" → "rrow"), or
        /// "" for nothing. Same rules as the grey text we draw ourselves. Runs on the UI thread.
        /// </summary>
        public string PredictRest(string textBefore)
        {
            tipWindow = GetForegroundWindow();
            tipSeen = Environment.TickCount64;
            if (TipHandles && hooks.GhostShown) { hooks.GhostShown = false; ghost.HideOverlay(); }
            if (!Settings.InlineCompletion || !Allowed() || string.IsNullOrEmpty(textBefore)) return "";
            if (Settings.ThaiToLao && ThaiLao.IsThai(textBefore[textBefore.Length - 1])) return "";
            var b = new TextBuffer();
            b.ReplaceTail(0, textBefore.Replace('\u00A0', ' '));
            string run = b.CurrentRun;
            if (run.Length < 2 || run.Any(char.IsDigit)) return "";
            string p1, p2;
            if (Segmenter.IsComplex(run))
            {
                var bounds = Segmenter.Boundaries(run);
                for (int i = Math.Max(0, bounds.Count - 4); i < bounds.Count; i++)
                {
                    string prefix = run.Substring(bounds[i]);
                    if (prefix.Length < 2 || prefix.Length > 30) continue;
                    b.GetContext(b.RunStart + bounds[i], out p1, out p2);
                    var words = Model.Suggest(prefix, p1, p2, 1);
                    if (words.Count > 0 && words[0].Length > prefix.Length && words[0].StartsWith(prefix, StringComparison.Ordinal))
                        return words[0].Substring(prefix.Length);
                }
                return "";
            }
            b.GetContext(b.RunStart, out p1, out p2);
            var list = Model.Suggest(run, p1, p2, 1);
            if (list.Count == 0) return "";
            string w = MatchCase(run, list[0]);
            return w.Length > run.Length ? w.Substring(run.Length) : "";
        }

        int traceShots;

        /// <summary>Troubleshooting: a picture of the line with the ghost text on it, as you saw it.</summary>
        void SnapForTrace(CaretResult r)
        {
            int n = ++traceShots % 20;
            string info = r.FontName + " " + r.FontSizePt + "pt w" + r.FontWeight + " baseline=" + r.BaselineY + " body=" + r.BodyHeight + " ink=" + r.InkColor.ToString("X") + " snapped=" + r.PixelSnapped + " app=" + fgName;
            System.Threading.Tasks.Task.Delay(200).ContinueWith(_ =>
            {
                try
                {
                    int left = Math.Max(0, (r.WordLength > 0 ? r.WordRect.Left : r.Rect.Left) - 150), top = r.Rect.Top - 30;
                    using (var bmp = new System.Drawing.Bitmap(700, r.Rect.Height + 60))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(left, top, 0, 0, bmp.Size);
                        bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pt-ghost-" + n + ".png"));
                    }
                    Trace.Log("ghost shot " + n + ": " + info);
                }
                catch { }
            });
        }

        // ---------- typed-in (selected) completions ----------

        // Terminals don't do text selections. Console windows and Windows Terminal are recognized by their
        // window class (a process name like powershell.exe can also own normal windows); others by name.
        static readonly HashSet<string> TerminalClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ConsoleWindowClass", "CASCADIA_HOSTING_WINDOW_CLASS", "VirtualConsoleClass", "PuTTY", "mintty",
        };
        static readonly HashSet<string> TerminalApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WindowsTerminal", "alacritty", "wezterm-gui", "putty", "mintty",
        };

        bool TypedModeFits(Suggestion s)
        {
            if (Settings.InlineMode != "Typed" || TerminalApps.Contains(fgName)) return false;
            if (typedDismissedFor != null && typedDismissedFor == buf.Slice(0)) return false;
            if (TerminalClasses.Contains(ClassName(GetForegroundWindow()))) return false;
            string rest = s.Text.Substring(s.PrefixLength);
            if (rest.Length == 0) return false;
            // A Thai/Lao vowel or tone mark would merge with the letter before it, and the selection could
            // swallow a letter you typed: keep the grey overlay for those.
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(rest[0]);
            return cat != System.Globalization.UnicodeCategory.NonSpacingMark && cat != System.Globalization.UnicodeCategory.SpacingCombiningMark;
        }

        /// <summary>The typed-in completion is gone (kept, replaced or removed).</summary>
        void ClearTyped()
        {
            typedItem = null;
            fade.HideOverlay();
        }

        /// <summary>
        /// Once the app shows the typed-in rest of the word (selected), fade it: a layer in the box's background
        /// color over exactly that selection. Only while it's still the same typed-in word.
        /// </summary>
        void FadeTypedSoon(Suggestion item, CaretResult at)
        {
            if (!Settings.GreySelection) return; // the same switch as the grey selection color (Settings → General)
            string rest = item.Text.Substring(item.PrefixLength);
            // The box's background as measured from its pixels; unknown: white or dark like the Windows theme.
            var back = at.BackColor >= 0
                ? System.Windows.Media.Color.FromRgb((byte)(at.BackColor >> 16), (byte)(at.BackColor >> 8), (byte)at.BackColor)
                : (PredictiveText.Ui.Fluent.Dark ? System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20) : System.Windows.Media.Colors.White);
            var wait = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
            wait.Tick += delegate
            {
                wait.Stop();
                if (typedItem != item || !hooks.TypedShown) return;
                caret.Request(delegate (CaretResult r)
                {
                    if (typedItem != item || !hooks.TypedShown || r == null || r.Selected == null) return;
                    if (r.Selected.Replace("\n", "") != rest) return; // not (or no longer) exactly our typed-in part
                    fade.Show(r.SelectionRect, back);
                });
            };
            wait.Start();
        }

        /// <summary>Shift+Right was pressed on a typed-in completion: the app kept it, so it's now your text.</summary>
        void KeepTyped()
        {
            var s = typedItem;
            ClearTyped();
            if (s != null) Insert(s, ""); // typed over its own selection: same text, caret after it
        }

        // After you dismiss a typed-in completion, don't put it back until the text changes.
        string typedDismissedFor;

        /// <summary>Take the typed-in completion out (Delete removes just the selection), then replay the key.</summary>
        void RemoveTypedThen(KeyInfo k)
        {
            ClearTyped();
            Keyboard.Send(0, "", deleteSelection: true);
            if (k == null) { typedDismissedFor = buf.Slice(0); Hide(); return; } // Esc: dismissed
            Keyboard.Press(k.Vk);
            OnKey(k);
        }

        // ---------- on-device AI ----------

        /// <summary>'t' Thai, 'l' Lao, 'x' anything else — judged by the last letters of <paramref name="s"/>.</summary>
        static char ScriptOf(string s)
        {
            for (int i = s.Length - 1; i >= 0 && i >= s.Length - 40; i--)
            {
                char c = s[i];
                if (c >= '฀' && c <= '๿') return 't';
                if (c >= '຀' && c <= '໿') return 'l';
                if (char.IsLetter(c)) return 'x';
            }
            return 'x';
        }

        bool AiWanted()
        {
            if (!Features.Ai || !Settings.AiEnabled || !AiEngine.Installed || aiPartial == null) return false;
            // A half-typed Latin word confuses the model (it sees "prope" as a whole word); the word list is
            // better there. Thai/Lao have no such problem.
            if (aiPartial.Length > 0 && !Segmenter.IsComplex(aiPartial)) return false;
            if (Settings.AiScope == "All") return true;
            string text = buf.Slice(Math.Max(0, buf.Length - 30));
            return Segmenter.IsComplex(text); // Thai/Lao only
        }

        /// <summary>Ask the model; when it answers (and you haven't typed since), put its picks first.</summary>
        async void RunAi()
        {
            if (!AiWanted()) return;
            string text = buf.Slice(0);
            int start = Math.Min(aiStart, text.Length);
            int from = Math.Max(0, start - 300);
            string context = text.Substring(from, start - from), partial = aiPartial;
            int mine = aiSeq, mySeq = seq;
            List<string> words;
            try { words = await Ai.Suggest(context, partial, 2); }
            catch { return; }
            Trace.Log("ai: [" + partial + "] -> " + (words.Count == 0 ? "(nothing)" : string.Join(" | ", words)) + (mine != aiSeq || mySeq != seq ? " (stale, dropped)" : ""));
            if (mine != aiSeq || mySeq != seq || hooks.Selecting) return;
            // Lao options and rewrites in the bar stay as they are.
            if (current.Any(s => s.Kind == SuggestionKind.Replace || s.Kind == SuggestionKind.Lao)) return;
            // The model sometimes wanders into another language ("Škoda" while you write Lao) or makes up
            // words. Keep only real words written in the same script as your text.
            char script = ScriptOf(partial.Length > 0 ? partial : context);
            // The model's Lao is weak: there, only accept whole known words (not two words glued together).
            words = words.Where(w => ScriptOf(w) == script && (script == 'l' ? Model.Knows(w) : Segmenter.Words(w).All(Model.Knows))).ToList();
            if (words.Count == 0) return;

            var picks = words.Select(w => new Suggestion
            {
                Kind = partial.Length > 0 ? SuggestionKind.Word : SuggestionKind.NextWord,
                Text = w,
                Value = w,
                PrefixLength = partial.Length,
                Complex = Segmenter.IsComplex(w),
                Ai = true,
            }).ToList();
            var fixItems = current.Where(s => s.Kind == SuggestionKind.Fix).ToList();
            var rest = current.Where(s => s.Kind != SuggestionKind.Fix && !picks.Any(p => string.Equals(p.Text, s.Text, StringComparison.OrdinalIgnoreCase)));
            // Never let the AI take the whole bar: keep at least one regular suggestion.
            var restList = rest.ToList();
            if (restList.Count > 0 && picks.Count >= Settings.MaxSuggestions) picks = picks.Take(Settings.MaxSuggestions - 1).ToList();
            var list = picks.Concat(restList).Take(Settings.MaxSuggestions).ToList();
            list.AddRange(fixItems);

            current = list;
            hooks.Count = list.Count;
            PickGhost(list);
            bar.SetItems(list, -1);
            if (lastCaret != null) ShowPopups(lastCaret);
        }

        /// <summary>Claude's ranking of the Lao options in the bar: the likeliest first (when it's fairly sure), marked ✦.</summary>
        async void RunCloud()
        {
            string typed = cloudTyped, before = cloudBefore;
            var options = cloudOptions;
            if (typed == null || options == null) return;
            int mine = cloudSeq, mySeq = seq;
            List<KeyValuePair<string, double>> ranked;
            try { ranked = await Cloud.Rank(before, typed, options); }
            catch { return; }
            if (ranked == null || ranked.Count == 0 || mine != cloudSeq || mySeq != seq || hooks.Selecting) return;
            var sure = ranked.Where(r => r.Value >= 0.6).Select(r => r.Key).ToList();
            if (sure.Count == 0) return;
            var lao = current.Where(s => s.Kind == SuggestionKind.Replace && options.Contains(s.Value)).ToList();
            if (lao.Count == 0) return;
            var order = lao.OrderBy(s => { int i = sure.IndexOf(s.Value); return i < 0 ? 100 + lao.IndexOf(s) : i; }).ToList();
            if (order[0].Value == lao[0].Value) return; // already first: nothing to change
            order[0].Ai = true;
            int at = current.IndexOf(lao[0]);
            var list = current.Where(s => !lao.Contains(s)).ToList();
            list.InsertRange(Math.Max(0, Math.Min(at, list.Count)), order);
            current = list;
            hooks.Count = list.Count;
            bar.SetItems(list, -1);
            if (lastCaret != null) ShowPopups(lastCaret);
        }

        /// <summary>Recompute the suggestions from the buffer. False when there's nothing to show.</summary>
        bool Rebuild()
        {
            cloudTyped = null;
            List<Suggestion> list;
            using (Watch.At("build")) list = Build();
            current = list;
            hooks.Count = list.Count;
            hooks.Selecting = false;
            PickGhost(list);
            if (list.Count == 0) return false;
            using (Watch.At("bar.SetItems")) bar.SetItems(list, -1);
            return true;
        }

        /// <summary>The grey rest-of-word comes from the first word completion, if any.</summary>
        void PickGhost(List<Suggestion> list)
        {
            var g = list.FirstOrDefault(s => s.Kind == SuggestionKind.Word);
            ghostItem = g != null && Settings.InlineFor(PredictiveText.Settings.LanguageOf(g.Text)) && g.PrefixLength >= 2 && g.Text.Length > g.PrefixLength ? g : null;
            // English: only offer a word inline when it fits after the words before it (otherwise it's just a
            // common word that starts with these letters; it stays in the bar for you to pick).
            if (ghostItem != null && !ghostItem.Complex && !ghostFits) ghostItem = null;
        }

        /// <summary>Hide the popups but keep the request sequence (a resync may still bring them back).</summary>
        void HideBar()
        {
            current = new List<Suggestion>();
            ghostItem = null;
            hooks.Count = 0;
            hooks.Selecting = false;
            hooks.PopupShown = false;
            hooks.GhostShown = false;
            hooks.TypedShown = false;
            ClearTyped();
            bar.HideOverlay();
            ghost.HideOverlay();
            if (hooks != null) { hooks.MarksCount = 0; hooks.InMarks = false; }
            if (bar.HasGrid) bar.SetGrid(null, false, -1, -1, false);
            placeTimer?.Stop();
        }

        string fgName = "";

        /// <summary>
        /// The Lao at the end of what you typed, read back as the English keys it came from — offered when it's broken
        /// as Lao (at least one word with letters in an order Lao never has, none a real Lao word) and the keys spell
        /// English words. Null otherwise.
        /// </summary>
        /// <summary>
        /// Selected text that's English typed with the Lao keyboard on: the English, or null. Every word has to read as
        /// English, at least one has to be broken as Lao, and none may be a real Lao word.
        /// </summary>
        string WrongKeyboardSelection(string text) { string why; return WrongKeyboardSelection(text, out why); }

        /// <summary>--dev-type "sel:…": the English for a selection, or why there's none.</summary>
        internal string DevSelection(string text) { string why; return WrongKeyboardSelection(text, out why) ?? "(none: " + why + ")"; }

        string WrongKeyboardSelection(string text, out string why)
        {
            why = "";
            if (Model.Lex == null || !text.Any(c => c >= '຀' && c <= '໿')) { why = "no Lao"; return null; }
            bool broken = false;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, "[຀-໿]+"))
            {
                string lw = m.Value, ew = (WrongKeyboard.ToEnglish(lw) ?? "").ToLowerInvariant();
                if (ew.Length == 0 || !ew.All(c => char.IsLetter(c) || c == '\'')) { why = lw + " → [" + ew + "] isn't letters"; return null; }
                // One letter (ຮ = "I", ກ = "d") is never decisive: real Lao needs two letters or more here.
                if (lw.Length >= 2 && (Karaoke.InDictionary(lw) || (karaoke != null && karaoke.Ready && karaoke.IsEveryday(lw)))) { why = lw + " is real Lao"; return null; }
                if (!IsEnglishWord(ew)) { why = ew + " isn't English"; return null; }
                if (!Karaoke.WellFormed(lw) || ew.Trim('\'').Contains('\'')) broken = true; // an apostrophe inside a word (don't) is never Lao
            }
            if (!broken) { why = "every word is well-formed Lao"; return null; }
            return CapitalI(WrongKeyboard.ToEnglish(text));
        }

        /// <summary>A real English word: common in the word list, or spelled right (also "i" and "don't").</summary>
        bool IsEnglishWord(string w)
        {
            if (w == "i" || w == "a") return true;
            if (Model.Lex.Frequency(w) >= 30 || speller.IsCorrect(w)) return true;
            // contractions: the word list and the speller may know them with ’ or without the apostrophe
            if (w.Contains('\'')) return Model.Lex.Frequency(w.Replace('\'', '’')) >= 30 || speller.IsCorrect(w.Replace('\'', '’')) || Model.Lex.Frequency(w.Replace("'", "")) >= 30;
            return false;
        }

        /// <summary>"i" on its own is written "I".</summary>
        static string CapitalI(string s) { return s == null ? null : System.Text.RegularExpressions.Regex.Replace(s, "(?<![A-Za-z'])i(?![A-Za-z'])", "I"); }

        Suggestion WrongKeyboardItem()
        {
            string all = buf.Slice(0);
            int start = all.Length;
            while (start > 0 && (all[start - 1] == ' ' || (all[start - 1] >= '຀' && all[start - 1] <= '໿'))) start--;
            string region = all.Substring(start);
            if (region.Trim().Length < 2 || Model.Lex == null) return null;
            // Words from the end back, as long as each reads as English typed on the Lao keys (real Lao before them stays).
            var words = System.Text.RegularExpressions.Regex.Matches(region, "[^ ]+");
            bool endsWithSpace = region.EndsWith(" ");
            int firstKept = words.Count;
            bool broken = false;
            for (int i = words.Count - 1; i >= 0; i--)
            {
                string lw = words[i].Value;
                string ew = (WrongKeyboard.ToEnglish(lw) ?? "").ToLowerInvariant();
                if (ew.Length == 0) break;
                if (lw.Length >= 2 && (Karaoke.InDictionary(lw) || (karaoke != null && karaoke.Ready && karaoke.IsEveryday(lw)))) break; // real Lao
                bool lastBeingTyped = i == words.Count - 1 && !endsWithSpace;
                bool isEnglish = ew.All(c => char.IsLetter(c) || c == '\'') && IsEnglishWord(ew);
                // the word you're still typing only has to be the start of an English word ("don'" → don't)
                string stem = ew.TrimEnd('\'');
                if (!isEnglish && !(lastBeingTyped && stem.Length > 0 && stem.All(char.IsLetter) && (ew.EndsWith("'") || Model.Suggest(stem, null, null, 1).Count > 0))) break;
                if (lw.Length < 2 && !isEnglish) break;
                if (!Karaoke.WellFormed(lw) || ew.Trim('\'').Contains('\'')) broken = true; // an apostrophe inside a word (don't) is never Lao
                firstKept = i;
            }
            if (!broken || firstKept >= words.Count) return null;
            string tail = region.Substring(words[firstKept].Index);
            string english = WrongKeyboard.ToEnglish(tail);
            if (english == null) return null;
            string phrase = CapitalI(english.TrimEnd(' '));
            string trailing = tail.Substring(tail.TrimEnd(' ').Length);
            return new Suggestion
            {
                Kind = SuggestionKind.Replace, Text = phrase, Value = phrase + trailing, PrefixLength = tail.Length, WrongKeyboard = true,
            };
        }

        ThaiLao thaiLao; // made from the karaoke converter's word lists, so after it

        ThaiLao ThaiToLao
        {
            get
            {
                EnsureKaraoke();
                if (!Settings.ThaiToLao || karaoke == null || !karaoke.Ready) return null;
                return thaiLao ?? (thaiLao = new ThaiLao(karaoke));
            }
        }

        /// <summary>The Thai before the cursor (with the spaces in it) as Lao; a pick replaces all of it.</summary>
        List<Suggestion> ThaiItems()
        {
            var none = new List<Suggestion>();
            if (!Settings.ThaiToLao) return none;
            string text = buf.Slice(Math.Max(0, buf.Length - 120));
            var m = System.Text.RegularExpressions.Regex.Match(text, "[\u0E01-\u0E5B][\u0E01-\u0E5B ]*$");
            if (!m.Success || ThaiToLao == null) return none;
            string typed = m.Value;
            if (typed.Length == 120) // a long text: start at a word, never in the middle of one
            {
                int space = typed.IndexOf(' ');
                var cuts = Segmenter.Boundaries(typed);
                typed = typed.Substring(space > 0 && space < 100 ? space + 1 : cuts[Math.Min(2, cuts.Count - 1)]).TrimStart(' ');
            }
            string body = typed.TrimEnd(' ');
            if (body.Length == 0) return none;
            string spaces = typed.Substring(body.Length);
            return thaiLao.Suggest(body, spaces.Length == 0 ? Model : null, Math.Max(Settings.MaxSuggestions, 6))
                          .Select(w => new Suggestion { Kind = SuggestionKind.Replace, Text = w, Value = w + spaces, PrefixLength = typed.Length, Complex = true }).ToList();
        }

        List<Suggestion> Build()
        {
            int max = Settings.MaxSuggestions;
            var list = new List<Suggestion>();
            aiPartial = null;

            string token = buf.CurrentToken;
            if (token.Length >= 2)
                foreach (var kv in Settings.Snippets)
                    if (list.Count < max && kv.Key.Length > 0 && kv.Key.StartsWith(token, StringComparison.OrdinalIgnoreCase))
                        list.Add(new Suggestion { Kind = SuggestionKind.Snippet, Text = Preview(kv.Value), Value = kv.Value });

            // English typed with the Lao keyboard on ("ໄ້ັະ ັພຳ ິນີ" = what are you): the English first.
            var wrongKb = WrongKeyboardItem();
            if (wrongKb != null) { list.Add(wrongKb); return list; } // Lao suggestions for broken Lao would be noise

            // Thai letters: their Lao, and no Thai suggestions.
            var thai = ThaiItems();
            if (thai.Count > 0) { list.AddRange(thai); return list; }

            string run = buf.CurrentRun;
            int runStart = buf.RunStart;
            string p1, p2;
            // No word suggestions right after you finished a word, or in "lai2" / numbers (the end-of-bar items still show).
            // A Lao word never ends with a space: right after one (typed, picked or converted) keep suggesting from it
            // (ກິໂລ → ກິໂລແມັດ, ສະບາຍດີ → ສະບາຍດີທຸກຄົນ).
            bool laoEnd = run.Length > 0 && run[run.Length - 1] >= '\u0E80' && run[run.Length - 1] <= '\u0EFF';
            // Karaoke chat shorthand: a 2 after a word says it twice, written ໆ (thouk2 = ທຸກໆ, lai2 = ຫຼາຍໆ).
            bool repeat = KaraokeReady && run.Length >= 3 && run[run.Length - 1] == '2'
                          && run.Substring(0, run.Length - 1).All(c => c < 128 && char.IsLetter(c));
            // The same in Lao: "ລວຍ2" → ລວຍໆ (only the 2 is replaced).
            string typedSoFar = buf.Slice(0);
            int n2 = typedSoFar.Length;
            bool laoRepeat = n2 >= 2 && typedSoFar[n2 - 1] == '2' && typedSoFar[n2 - 2] >= '຀' && typedSoFar[n2 - 2] <= '໿' && typedSoFar[n2 - 2] != 'ໆ';
            if (laoRepeat)
            {
                int ls = n2 - 1;
                while (ls > 0 && typedSoFar[ls - 1] >= '຀' && typedSoFar[ls - 1] <= '໿') ls--;
                string laoRun = typedSoFar.Substring(ls, n2 - 1 - ls);
                var said = Segmenter.Words(laoRun);
                string last = said.Count > 0 ? said[said.Count - 1] : laoRun;
                list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = last + "ໆ", Value = "ໆ", PrefixLength = 1, Complex = true });
                return list;
            }
            bool noWords = (finishedWord != null && run.EndsWith(finishedWord, StringComparison.Ordinal) && !laoEnd)
                           || (run.Length > 0 && !afterComplexAccept && run.Any(char.IsDigit) && !repeat);
            if (noWords)
            {
                // A number right after karaoke words ("wun t 12"): the whole phrase as Lao, number kept (ວັນທີ 12).
                if (KaraokeReady && run.Length > 0 && run.All(char.IsDigit))
                {
                    string laoBefore, tail = KaraokeTail(runStart, out laoBefore);
                    var words = System.Text.RegularExpressions.Regex.Matches(tail, "[A-Za-z]+");
                    if (words.Count >= 1 && tail.EndsWith(" ") && karaoke.EnglishShare(tail.Trim()) <= 0.5)
                    {
                        int first = words[Math.Max(0, words.Count - 9)].Index;
                        string phrase = tail.Substring(first) + run;
                        double pc;
                        string whole = karaoke.Convert(System.Text.RegularExpressions.Regex.Replace(phrase.Trim(), " +", " "), out pc);
                        if (whole != null && pc >= 0.5 && whole.Any(TextBuffer.IsThaiLao))
                        {
                            whole = System.Text.RegularExpressions.Regex.Replace(whole, "(?<=[຀-໿]) +(?=[຀-໿])", "");
                            list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = whole, Value = whole, PrefixLength = phrase.Length, Complex = true });
                        }
                    }
                }
            }
            else if (run.Length > 0 && (!afterComplexAccept || laoEnd))
            {
                if (Segmenter.IsComplex(run) && !Settings.WordsFor(PredictiveText.Settings.LanguageOf(run))) { } // Thai / Lao suggestions off
                else if (Segmenter.IsComplex(run))
                {
                    // No spaces in Thai/Lao: try the longest tail of the run (at a word boundary) that
                    // starts a known word. "สวัสดีคร" → "คร" → ครับ.
                    var bounds = Segmenter.Boundaries(run);
                    // Right after a Lao word you didn't type letter by letter (converted, picked, or you put the
                    // cursor there): its other tones first, to swap in (ແຮງ → ແຫ່ງ, ແຫ້ງ, ແຮ້ງ).
                    string lastLao = run.Substring(bounds[bounds.Count - 1]);
                    if (!typedLao && KaraokeReady)
                    {
                        string last = lastLao;
                        // A real word gets the other real words that sound the same (ໄດ້ ↔ ໃດ), so a wrong one is one
                        // tap to fix (and the fix is learned, see ReplaceWord); a misspelled one gets its other tones.
                        IEnumerable<string> alts = !LaoWordOk(last) ? karaoke.ToneVariants(last).Take(Math.Max(max, 6)) : SoundAlikes(last);
                        foreach (string v in alts)
                            list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = v, Value = v, PrefixLength = last.Length, Complex = true,
                                                      Spelling = karaoke.SpellingOf(last), Swapped = last,
                                                      Prev = bounds.Count > 1 ? run.Substring(bounds[bounds.Count - 2], bounds[bounds.Count - 1] - bounds[bounds.Count - 2]) : null });
                    }
                    // Completions of the longest known tail of the run, and a finished word joined with what usually
                    // follows it (ความ → ความรู้, ທຸກ → ທຸກຄົນ); in Lao real, everyday words first (LaoSuggest). The AI
                    // completes from the same place.
                    int from;
                    var merged = LaoSuggest.RunCompletions(Model, karaoke, run, pos =>
                    {
                        string c1, c2;
                        buf.GetContext(runStart + pos, out c1, out c2);
                        return new[] { c1, c2 };
                    }, max, LaoMemory, out from);
                    aiStart = runStart + from;
                    aiPartial = run.Substring(from);
                    foreach (string w in merged)
                    {
                        // ັ and ົ always take a final consonant: "ເຫັ" is half of ເຫັນ, not a word to offer.
                        if (w.Length > 0 && (w[w.Length - 1] == 'ັ' || w[w.Length - 1] == 'ົ')) continue;
                        list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = w, Value = w, PrefixLength = run.Length - from, Complex = true });
                    }
                }
                else if (repeat)
                {
                    // The word's Lao options, the ones Lao says twice first, each with ໆ; a pick replaces "thouk2".
                    string word = run.Substring(0, run.Length - 1);
                    int replace;
                    bool englishFirst;
                    List<KeyValuePair<string, string>> completed;
                    var lao = KaraokeWordOptions(word, runStart, max, false, out replace, out completed, out englishFirst);
                    foreach (string w in lao.OrderByDescending(x => karaoke.Repeats(x)).Take(Math.Max(max, 4)))
                        list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = w + "ໆ", Value = w + "ໆ", PrefixLength = replace + 1, Complex = true, Spelling = run });
                    ghostFits = false;
                }
                else
                {
                    aiStart = runStart;
                    aiPartial = run;
                    buf.GetContext(runStart, out p1, out p2);
                    var latin = Settings.EnglishWords ? Model.Suggest(run, p1, p2, max) : new List<string>();
                    ghostFits = Settings.EnglishWords && Model.TopFitsContext;
                    // A word of a karaoke sentence: its Lao (all the tones) first, to pick word by word.
                    int replace;
                    bool englishFirst;
                    List<KeyValuePair<string, string>> completed;
                    var lao = KaraokeWordOptions(run, runStart, max, latin.Any(w => Model.Lex != null && Model.Lex.Frequency(w.ToLowerInvariant()) >= 30), out replace, out completed, out englishFirst);
                    if (!englishFirst && KaraokeReady && run.All(c => c < 128 && char.IsLetter(c)))
                    {
                        string laoBefore, tail = KaraokeTail(runStart, out laoBefore);
                        // The whole karaoke phrase so far as Lao, like selecting it (up to 10 words; not a paragraph):
                        // "kin khao laew bor" → ກິນເຂົ້າແລ້ວບໍ່ in one pick.
                        var phraseWords = System.Text.RegularExpressions.Regex.Matches(tail, "[A-Za-z]+");
                        if (phraseWords.Count >= 1 && karaoke.EnglishShare(tail + " " + run) <= 0.5) // two karaoke words is already a phrase ("phik thai")
                        {
                            int first = phraseWords[Math.Max(0, phraseWords.Count - 9)].Index; // up to 10 words ("sapharb karn ngern br khorng toh parn dh")
                            string phrase = tail.Substring(first) + run;
                            double pc;
                            string whole = karaoke.Convert(System.Text.RegularExpressions.Regex.Replace(phrase.Trim(), " +", " "), out pc);
                            if (whole != null && pc >= 0.5 && whole.Any(TextBuffer.IsThaiLao))
                            {
                                whole = System.Text.RegularExpressions.Regex.Replace(whole, "(?<=[\u0E80-\u0EFF]) +(?=[\u0E80-\u0EFF])", ""); // Lao runs join; a space stays beside English ("ຖ່າຍ content ຢູ່")
                                list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = whole, Value = whole, PrefixLength = phrase.Length, Complex = true });
                            }
                        }
                        if (tail.Trim().Length > 0)
                            foreach (var ph in LaoSuggest.KaraokePhrases(Model, karaoke, tail, run, laoBefore, 2))
                                if (!lao.Contains(ph.Key))
                                    list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = ph.Key, Value = ph.Key, PrefixLength = ph.Value, Complex = true,
                                                              Spelling = System.Text.RegularExpressions.Regex.Replace((tail + run).Trim(), " +", " ").ToLowerInvariant() });
                    }
                    // A real English word ("hello", "s"): its Lao only when that's a real Lao word, not made-up
                    // spellings like ເຮລ / ອສ.
                    if (englishFirst)
                    {
                        lao = lao.Where(RealLao).ToList();
                        completed = completed.Where(cw => RealLao(cw.Value)).ToList();
                    }
                    if (englishFirst && latin.Count > 0)
                    {
                        // Real English (kilo): up to three English words first, then the Lao (ກິໂລ), then the rest.
                        int nEn = Math.Min(3, latin.Count);
                        foreach (string w in latin.Take(nEn))
                            list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = MatchCase(run, w), Value = w, PrefixLength = run.Length });
                        foreach (string w in lao.Take(2))
                            list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = w, Value = w, PrefixLength = replace, Complex = true, Spelling = run });
                        foreach (var cw in completed.Take(1))
                            list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = cw.Value, Value = cw.Value, PrefixLength = replace, Complex = true, Spelling = cw.Key });
                        foreach (string w in latin.Skip(nEn))
                            list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = MatchCase(run, w), Value = w, PrefixLength = run.Length });
                        lao = new List<string>(); completed = new List<KeyValuePair<string, string>>(); latin = new List<string>();
                    }
                    if (lao.Count >= 2)
                    {
                        cloudTyped = run;
                        cloudOptions = lao.ToList();
                        cloudBefore = buf.Slice(Math.Max(0, runStart - 60)).Substring(0, Math.Min(60, runStart)).Trim();
                    }
                    for (int i = 0; i < lao.Count; i++)
                    {
                        list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = lao[i], Value = lao[i], PrefixLength = replace, Complex = true, Spelling = run });
                        // Karaoke autocomplete right after the best exact one: the Lao of longer words you type (saba → ສະບາຍດີ).
                        if (i == 0)
                            foreach (var cw in completed)
                                list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = cw.Value, Value = cw.Value, PrefixLength = replace, Complex = true, Spelling = cw.Key });
                    }
                    if (lao.Count == 0)
                        foreach (var cw in completed)
                            list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = cw.Value, Value = cw.Value, PrefixLength = replace, Complex = true, Spelling = cw.Key });
                    // No grey English word over karaoke, but the grey rest of a karaoke word you use is fine (saba|idee).
                    bool karaokeGhost = latin.Count > 0 && completed.Any(cw => cw.Key == latin[0].ToLowerInvariant());
                    if (lao.Count > 0 && !karaokeGhost) ghostFits = false;
                    foreach (string w in latin)
                        list.Add(new Suggestion { Kind = SuggestionKind.Word, Text = MatchCase(run, w), Value = w, PrefixLength = run.Length });
                }
            }
            else if (Settings.PredictNextWord && (buf.EndsWithSpace || afterComplexAccept))
            {
                aiStart = buf.Length;
                aiPartial = "";
                // "lom hai ": in a karaoke sentence, the Lao words it starts (ລົມຫາຍໃຈ), replacing the typed words.
                if (KaraokeReady && buf.EndsWithSpace)
                {
                    string laoBefore, tail = KaraokeTail(buf.Length, out laoBefore);
                    if (tail.Trim().Length > 0)
                        foreach (var ph in LaoSuggest.KaraokePhrases(Model, karaoke, tail, "", laoBefore, 3))
                            list.Add(new Suggestion { Kind = SuggestionKind.Replace, Text = ph.Key, Value = ph.Key, PrefixLength = ph.Value, Complex = true });
                }
                buf.GetContext(buf.Length, out p1, out p2);
                // After karaoke ("sabai dee "), English next words ("was", "Ford") don't fit; karaoke ones you use do.
                bool karaokeTail = false;
                if (KaraokeReady && buf.EndsWithSpace)
                {
                    string lb, t = KaraokeTail(buf.Length, out lb);
                    karaokeTail = t.Trim().Length > 0 && karaoke.EnglishShare(t.Trim()) <= 0.5;
                }
                if (p1 != null && Settings.NextWordFor(PredictiveText.Settings.LanguageOf(p1)))
                {
                    bool cap = buf.AtSentenceStart(buf.Length);
                    foreach (string w in LaoSuggest.NextWords(Model, karaoke, p1, p2, max, LaoMemory))
                    {
                        bool complex = Segmenter.IsComplex(w);
                        if (karaokeTail && !complex && !(karaoke.IsKnownSpelling(w) && karaoke.EnglishShare(w) < 0.5)) continue;
                        list.Add(new Suggestion { Kind = SuggestionKind.NextWord, Text = cap && !complex ? Capitalize(w) : w, Value = w, Complex = complex });
                    }
                }
            }
            // "tomorrow's" and "tomorrow’s" look the same in the bar: keep one.
            EnsureKaraoke();
            list = list.Where(s => !s.Text.StartsWith("ໆ")) // the Lao repeat mark isn't a word of its own
                       .GroupBy(s => s.Text.Replace('’', '\'')).Select(g => g.First())
                       // Lao word options (all the tones) get room for a few more than usual.
                       .Take(list.Any(s => s.Kind == SuggestionKind.Replace) ? Math.Max(max, 6) : max).ToList();
            // Nothing else to offer (right after "?", ",", ".", "!", a bracket or a space): the karaoke before the cursor
            // as Lao, your punctuation kept ("kin khao lw br?" → ກິນເຂົ້າແລ້ວບໍ່?). The bar shows far more often this way.
            if (list.Count == 0 && KaraokeReady)
            {
                var whole = WholePhraseItem();
                if (whole != null) list.Add(whole);
            }
            var fixes = FixItems();
            if (fixes.Count > 0) list.AddRange(fixes);
            else { var f = LaoFixItem(); if (f != null) list.Add(f); }
            return list;
        }

        /// <summary>The English checker in the spelling chosen in Settings (British or American).</summary>
        void SetUpSpeller()
        {
            speller = new Speller(Settings.EnglishSpelling);
            Model.IsSpelledRight = speller.IsCorrect;
            speller.IsKnownWord = w => Model.Uses(w) >= 3;
            // Among spelling suggestions, prefer the word you use most (ties keep Windows' order).
            speller.Prefer = list => list.OrderByDescending(w => Model.Uses(w)).First();
            speller.Pair = (a, b) => { var lx = Model.Lex; return lx != null ? lx.Follows(a, b) : 0; };
            fixFor = null;
        }

        /// <summary>
        /// English fixes at the end of the bar, each mistake on its own ("could of → could have", "their → there") so you
        /// see what would change and pick only what you want; "Fix all (3)" after them when there are several.
        /// </summary>
        static List<Suggestion> EnglishFixItems(Speller.Fix f, bool overSelection)
        {
            var list = new List<Suggestion>();
            var singles = Speller.Singles(f);
            foreach (var one in singles.Take(3))
                list.Add(new Suggestion { Kind = SuggestionKind.Fix, Text = Speller.Label(one), Value = one.Fixed, FixData = one, OverSelection = overSelection });
            if (singles.Count == 0 || f.Changes.Count > 1)
                list.Add(new Suggestion { Kind = SuggestionKind.Fix, Text = Speller.Label(f), Value = f.Fixed, FixData = f, OverSelection = overSelection });
            return list;
        }

        List<Suggestion> FixItems()
        {
            var none = new List<Suggestion>();
            if (!Settings.Autocorrect) return none;
            if (speller.Wanted != Settings.EnglishSpelling) SetUpSpeller();
            return FixItem() == null ? none : EnglishFixItems(fix, false);
        }

        /// <summary>The English spell/grammar check of the sentence so far (into <c>fix</c>), or null.</summary>
        Suggestion FixItem()
        {
            fix = null;
            if (!Settings.Autocorrect || !speller.Available) return null;
            // Never while you're in the middle of a word ("Proper|ly" must not become "ProperLy").
            if (buf.CurrentRun.Length > 0) return null;
            bool sentenceStart;
            fixStart = buf.SentenceStart(out sentenceStart);
            // Only check finished words; the word you're still typing is left alone (but kept on retype).
            int checkEnd = buf.RunStart;
            if (checkEnd <= fixStart) return null;
            string done = buf.Slice(fixStart).Substring(0, checkEnd - fixStart);
            string key = (sentenceStart ? "1" : "0") + done;
            if (key != fixFor)
            {
                fixFor = key;
                using (Watch.At("speller.Correct")) cachedFix = speller.Correct(done, sentenceStart);
            }
            fix = cachedFix;
            if (fix == null) return null;
            return new Suggestion { Kind = SuggestionKind.Fix, Text = Speller.Label(fix) };
        }

        /// <summary>The Office add-in's check of a document's text (OfficeServer): the issues, serialized.</summary>
        public string CheckDocument(string text, string mode)
        {
            EnsureKaraoke();
            return DocChecker.Serialize(DocChecker.Check(LaoCheck, text, mode));
        }

        /// <summary>--dev-doccheck: the same check, readable.</summary>
        internal static string DescribeDocCheck(LaoChecker checker, string text, string mode)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var i in DocChecker.Check(checker, text, mode))
                sb.Append("  [" + i.Original + "] → [" + i.Fix + "] " + (i.Style ? "(style) " : "") + i.Lao + " | " + i.English + (i.Page.Length > 0 ? " · p." + i.Page : "") + "\n");
            return sb.ToString();
        }

        LaoChecker laoChecker;
        LaoChecker LaoCheck
        {
            get
            {
                // With the converter's word knowledge once it's built (word pairs for "doesn't fit here").
                if (laoChecker == null || (laoCheckerHasWords != (karaoke != null && karaoke.Ready)))
                {
                    laoCheckerHasWords = karaoke != null && karaoke.Ready;
                    laoChecker = new LaoChecker(laoCheckerHasWords ? karaoke : null);
                    laoFixFor = null;
                }
                return laoChecker;
            }
        }
        bool laoCheckerHasWords;
        string laoFixFor, laoFixLabel;
        Speller.Fix laoCachedFix;

        /// <summary>
        /// "Fix" at the end of the bar when the Lao spelling check (textbook rules) finds something in the sentence
        /// you've written. The word you're still typing is left alone.
        /// </summary>
        Suggestion LaoFixItem()
        {
            if (!Settings.LaoCheck) return null;
            bool unused;
            int start = buf.SentenceStart(out unused);
            string text = buf.Slice(start);
            if (!text.Any(TextBuffer.IsThaiLao)) return null;
            // Lao has few full stops: a long line is checked from a space near its last 300 letters.
            if (text.Length > 300)
            {
                int cut = text.IndexOf(' ', text.Length - 300);
                if (cut < 0) return null;
                start += cut + 1;
                text = text.Substring(cut + 1);
            }
            int end = text.Length;
            int run = buf.RunStart - start;
            if (buf.CurrentRun.Length > 0 && !buf.CurrentRun.Any(TextBuffer.IsThaiLao) && run >= 0) end = run; // karaoke / a number you're typing
            else if (typedLao && end > 0 && TextBuffer.IsWordChar(text[end - 1]))
            {
                // the Lao word you're typing: everything up to its start
                int r = end;
                while (r > 0 && TextBuffer.IsWordChar(text[r - 1]) && !(text[r - 1] < 128)) r--;
                var bounds = Segmenter.Boundaries(text.Substring(r, end - r));
                end = r + (bounds.Count > 0 ? bounds[bounds.Count - 1] : 0);
            }
            if (end <= 0) return null;
            string done = text.Substring(0, end);
            if (done != laoFixFor)
            {
                laoFixFor = done;
                List<LaoChecker.Issue> issues;
                using (Watch.At("lao.Check")) issues = LaoCheck.Check(done);
                laoCachedFix = issues.Count == 0 ? null : new Speller.Fix { Original = done, Fixed = LaoChecker.Apply(done, issues) };
                laoFixLabel = issues.Count == 0 ? null : LaoChecker.Label(issues, done);
            }
            if (laoCachedFix == null) return null;
            fix = laoCachedFix;
            fixStart = start;
            return new Suggestion { Kind = SuggestionKind.Fix, Text = laoFixLabel };
        }

        void ApplyFix(Speller.Fix chosen)
        {
            var fix = chosen ?? this.fix; // one fix you picked, or all of them
            if (fix == null) return;
            // The text may have changed since the fix was offered (an app that resets it, like a launcher's search box).
            if (fixStart < 0 || fixStart > buf.Length) { this.fix = null; fixFor = laoFixFor = null; return; }
            string region = buf.Slice(fixStart);
            if (!region.StartsWith(fix.Original, StringComparison.Ordinal)) return;
            string fixedRegion = fix.Fixed + region.Substring(fix.Original.Length);
            // Replace from the start of the first word that changes (never half a word), in one go.
            int same = 0;
            while (same < region.Length && same < fixedRegion.Length && region[same] == fixedRegion[same]) same++;
            while (same > 0 && TextBuffer.IsWordChar(region[same - 1])) same--;
            Keyboard.Send(region.Length - same, fixedRegion.Substring(same), old: region.Substring(same));
            buf.ReplaceTail(region.Length - same, fixedRegion.Substring(same));
            // Typos were learned when you typed them; swap them for the corrected words.
            foreach (var c in fix.Changes)
            {
                if (!TextBuffer.IsLearnable(c.Key) || !TextBuffer.IsLearnable(c.Value)) continue;
                if (string.Equals(c.Key, c.Value, StringComparison.OrdinalIgnoreCase)) continue; // just capitalized
                Model.Unlearn(c.Key);
                if (Allowed()) Model.Learn(c.Value, null, null, 0);
            }
            fixFor = null;
            laoFixFor = null;
            // Show what changed: a shine sweeps over the corrected text, then the suggestions come back.
            Hide();
            int changed = fixedRegion.Length - same;
            caret.RequestTextBoxes(changed, 60, boxes =>
            {
                flash.Play(boxes, Theme.Accent);
                Update();
            });
        }

        // ---------- karaoke Lao → Lao script ----------

        bool typedLao;            // the last key typed a Thai/Lao letter (you're writing Lao yourself)
        string optionsCtx, optionsPrev;

        bool KaraokeReady { get { return Settings.KaraokeToLao && karaoke != null && karaoke.Ready; } }

        /// <summary>
        /// Lao options for the karaoke word you're typing, when the words before it are karaoke (or Lao) too.
        /// <paramref name="replace"/>: how much text before the caret a pick replaces (the word, and the space between
        /// it and Lao right before it: Lao words are joined).
        /// </summary>
        List<string> KaraokeWordOptions(string run, int runStart, int max, bool englishFits, out int replace)
        {
            List<KeyValuePair<string, string>> completed;
            bool englishFirst;
            var lao = KaraokeWordOptions(run, runStart, max, englishFits, out replace, out completed, out englishFirst);
            return englishFirst ? new List<string>() : lao;
        }

        /// <summary>
        /// Karaoke autocomplete: longer karaoke words you use (from your typing and chats) or that it knows, starting
        /// with what you've typed, each with its Lao (saba → sabaidee → ສະບາຍດີ). Best first.
        /// </summary>
        List<KeyValuePair<string, string>> KaraokeCompletions(string run, string prev, ICollection<string> already)
        {
            return LaoSuggest.KaraokeCompletions(Model, karaoke, run, prev, already);
        }

        List<string> KaraokeWordOptions(string run, int runStart, int max, bool englishFits, out int replace, out List<KeyValuePair<string, string>> completed, out bool englishFirst)
        {
            englishFirst = false;
            replace = run.Length;
            completed = new List<KeyValuePair<string, string>>();
            var none = new List<string>();
            if (!KaraokeReady || !run.All(c => c < 128 && char.IsLetter(c))) return none;
            string before = buf.Slice(0).Substring(0, runStart);
            int para = before.LastIndexOf('\n') + 1;
            int sentence = Math.Max(para, before.LastIndexOfAny(new[] { '.', '!', '?' }) + 1);
            string ctx = before.Substring(sentence);
            int lastScript = ctx.Length - 1;
            while (lastScript >= 0 && ctx[lastScript] < 128) lastScript--;
            string karaokeBefore = ctx.Substring(lastScript + 1);
            bool afterLao = lastScript >= 0 && karaokeBefore.Trim().Length == 0;
            // Inside a karaoke sentence, or a word no English word starts like ("haeng", "beb"): the Lao first. A real
            // English word ("kilo", "see") or an English sentence: English first, its Lao after it (Frank: every word
            // you type gets suggestions).
            if (!afterLao)
            {
                if (karaokeBefore.Trim().Length == 0)
                {
                    if (karaoke.EnglishShare(run) >= 0.5 || (!karaoke.IsKnownSpelling(run) && englishFits)) englishFirst = true;
                }
                // Lao earlier in this sentence ("ສະບາຍດີ hen la wa"): you're writing Lao, so the words after it are
                // karaoke unless they're clearly English ("ສະບາຍດີ how are you").
                else if (karaoke.EnglishShare(karaokeBefore) >= (lastScript >= 0 ? 0.8 : 0.5)) englishFirst = true;
            }
            // The Lao word before it, for what fits after it.
            string prev;
            if (afterLao)
            {
                var w = Segmenter.Words(ctx.Substring(0, lastScript + 1).Trim());
                prev = w.Count > 0 ? w[w.Count - 1] : null;
                replace += karaokeBefore.Length;
            }
            else
            {
                if (karaokeBefore != optionsCtx)
                {
                    double confidence;
                    string lao = karaoke.Convert(karaokeBefore, out confidence);
                    var w = lao == null ? new List<string>() : Segmenter.Words(lao.Trim());
                    optionsCtx = karaokeBefore;
                    optionsPrev = w.Count > 0 ? w[w.Count - 1] : null;
                }
                prev = optionsPrev;
            }
            List<string> options;
            using (Watch.At("karaoke.options")) options = karaoke.WordOptions(run, prev, Math.Max(max, 6));
            using (Watch.At("karaoke.complete")) completed = KaraokeCompletions(run, prev, options);
            return options;
        }

        /// <summary>
        /// The karaoke at the end of the sentence before <paramref name="pos"/> (its Latin tail, "lom hai "), and the
        /// Lao word before that, if any.
        /// </summary>
        /// <summary>
        /// The karaoke words before the cursor (up to 10, back to Lao text or the start of the sentence) converted as one
        /// phrase, with what you typed after them (punctuation, brackets, spaces) kept; null when there's nothing to convert.
        /// </summary>
        Suggestion WholePhraseItem()
        {
            string all = buf.Slice(0);
            // what follows the last word: punctuation, brackets, spaces ("?", ", ", ")")
            var trail = System.Text.RegularExpressions.Regex.Match(all, @"[\s.,!?;:()\[\]""'…]*$");
            int end = all.Length - trail.Length;
            if (end <= 0) return null;
            string laoBefore, tail = KaraokeTail(end, out laoBefore);
            var words = System.Text.RegularExpressions.Regex.Matches(tail, "[A-Za-z]+");
            if (words.Count == 0 || karaoke.EnglishShare(tail.Trim()) > 0.5) return null;
            int first = words[Math.Max(0, words.Count - 10)].Index;
            string typed = tail.Substring(first);
            string phrase = typed + trail.Value;
            double pc;
            string lao = karaoke.Convert(System.Text.RegularExpressions.Regex.Replace(phrase.Trim(), " +", " "), out pc);
            if (lao == null || pc < 0.5 || !lao.Any(TextBuffer.IsThaiLao)) return null;
            lao = System.Text.RegularExpressions.Regex.Replace(lao, "(?<=[\u0E80-\u0EFF]) +(?=[\u0E80-\u0EFF])", "");
            // keep the spaces you typed after it (a pick mustn't swallow them)
            string after = phrase.Substring(phrase.TrimEnd().Length);
            return new Suggestion { Kind = SuggestionKind.Replace, Text = lao, Value = lao + after, PrefixLength = phrase.Length, Complex = true };
        }

        string KaraokeTail(int pos, out string laoBefore)
        {
            string before = buf.Slice(0).Substring(0, pos);
            int para = before.LastIndexOf('\n') + 1;
            int sentence = Math.Max(para, before.LastIndexOfAny(new[] { '.', '!', '?' }) + 1);
            string ctx = before.Substring(sentence);
            int lastScript = ctx.Length - 1;
            while (lastScript >= 0 && ctx[lastScript] < 128) lastScript--;
            var w = lastScript >= 0 ? Segmenter.Words(ctx.Substring(0, lastScript + 1).Trim()) : new List<string>();
            laoBefore = w.Count > 0 ? w[w.Count - 1] : null;
            return ctx.Substring(lastScript + 1);
        }

        // ---------- Ctrl+Z after karaoke → Lao ----------

        string undoInserted, undoOld;
        string[] undoLearned; // spelling, Lao, word before it: what the last pick taught

        /// <summary>Karaoke you typed just became Lao: the next key, if it's Ctrl+Z, puts the karaoke back.</summary>
        void ArmUndo(string inserted, string old)
        {
            if (string.IsNullOrEmpty(inserted) || string.IsNullOrEmpty(old) || inserted == old) return;
            if (!old.Any(c => c < 128 && char.IsLetter(c)) || !inserted.Any(TextBuffer.IsThaiLao)) return;
            // Put in as one step (Word, pasted): the app's own Ctrl+Z restores the karaoke exactly; ours would select by
            // letters the app counts differently (in Word it typed karaoke over half the Lao).
            if (Keyboard.LastWasOneStep) return;
            undoInserted = inserted;
            undoOld = old;
            undoLearned = null; // set by the caller after it has learned the pick
            hooks.UndoArmed = true;
        }

        void UndoConvert()
        {
            string inserted = undoInserted, old = undoOld;
            undoInserted = undoOld = null;
            if (inserted == null) return;
            Trace.Log("undo: [" + inserted + "] -> [" + old + "]");
            // You undid it: that reading was wrong here. Forget the use and the pair it just taught.
            var l = undoLearned;
            undoLearned = null;
            if (l != null && karaoke != null)
            {
                LaoMemory.Learned(l[0], l[1], -1);
                if (l[2] != null) LaoMemory.UnlearnPair(l[2], l[1]);
            }
            Hide();
            Keyboard.SelectBackAndType(new System.Globalization.StringInfo(inserted).LengthInTextElements, old);
            buf.Reset();
            buf.Append(old); // typing on continues from the karaoke
        }

        /// <summary>A Lao word picked from the bar: it replaces the karaoke word you typed, or the Lao word before the cursor.</summary>
        void ReplaceWord(Suggestion s)
        {
            string old = s.Old;
            if (old == null)
            {
                int remove = Math.Min(s.PrefixLength, buf.Length);
                old = buf.Slice(buf.Length - remove);
            }
            // The Lao word before it, for word pairs.
            var before = Segmenter.Words(buf.Slice(0).Substring(0, Math.Max(0, buf.Length - old.Length)).TrimEnd());
            string prevWord = before.Count > 0 && Segmenter.IsComplex(before[before.Count - 1]) ? before[before.Count - 1] : null;
            // Shift+Left steps over a whole letter-with-marks in Lao.
            if (s.WrongKeyboard)
            {
                // Broken Lao (marks with no letter under them) is grouped differently by every app: Backspace removes
                // exactly one letter or mark at a time everywhere.
                Keyboard.BackspaceAndType(old.Length, s.Value);
                buf.ReplaceTail(old.Length, s.Value);
                Hide();
                return;
            }
            Keyboard.Send(new System.Globalization.StringInfo(old).LengthInTextElements, s.Value, deleteAfter: s.After, old: old);
            if (s.After == 0) ArmUndo(s.Value, old);
            if (s.Old == null) buf.ReplaceTail(old.Length, s.Value);
            else buf.Reset(); // clicked into the text: the resync below reads it again
            // Learn the pick: this spelling means this word (and not the one swapped out), and it went with the word before.
            if (s.SpellFix)
            {
                Hide();
                caret.RequestTextBoxes(new System.Globalization.StringInfo(s.Value).LengthInTextElements, 60, boxes => { flash.Play(boxes, Theme.Accent); Update(); });
                return;
            }
            if (s.Spelling != null && Segmenter.IsComplex(s.Value) && Allowed())
                Cloud.Picked(s.Spelling, s.Value, current.Where(x => x.Kind == SuggestionKind.Replace).Select(x => x.Value), prevWord);
            if (s.Spelling != null && karaoke != null)
            {
                LaoMemory.Learned(s.Spelling, s.Value);
                if (s.Swapped != null) LaoMemory.Learned(s.Spelling, s.Swapped, -1);
                karaoke.RememberSource(s.Spelling, s.Value);
            }
            if (s.Swapped != null)
            {
                // You fixed a word in context: it goes with the words around it (ກິນ ຫຍັງ ຫັ້ນ, not ກິນ ຍັງ ຫັ້ນ).
                // And the word it replaced does NOT go with them: a wrong pick you accepted before (ອັນ ໄດ້) stops
                // pulling against the right one (ອັນ ໃດ).
                foreach (int pass in new[] { 0, 1 })
                {
                    if (s.Prev != null) { LaoMemory.LearnedPair(s.Prev, s.Value); LaoMemory.UnlearnPair(s.Prev, s.Swapped); }
                    if (s.Next != null) { LaoMemory.LearnedPair(s.Value, s.Next); LaoMemory.UnlearnPair(s.Swapped, s.Next); }
                }
            }
            else if (prevWord != null && Segmenter.IsComplex(s.Value)) LaoMemory.LearnedPair(prevWord, s.Value);
            // If the next key is Ctrl+Z, this pick was wrong: take back what was just learned (see UndoConvert).
            undoLearned = s.Swapped == null && s.Spelling != null ? new[] { s.Spelling, s.Value, prevWord } : null;
            if (Allowed() && TextBuffer.IsLearnable(s.Value))
            {
                string p1, p2;
                buf.GetContext(buf.Length - s.Value.Length, out p1, out p2);
                Model.Learn(s.Value, p1, p2, 0);
            }
            Hide();
            caret.RequestTextBoxes(new System.Globalization.StringInfo(s.Value).LengthInTextElements, 60, boxes =>
            {
                flash.Play(boxes, Theme.Accent);
                Update();
            });
        }

        Karaoke karaoke;          // built in the background once the word lists are loaded
        bool buildingKaraoke;

        /// <summary>Builds the karaoke converter in the background the first time it's needed (about a second).</summary>
        internal void EnsureKaraoke()
        {
            if (karaoke != null || buildingKaraoke || !(Settings.KaraokeToLao || Settings.ThaiToLao)) return;
            var lex = Model.Lex;
            if (lex == null) return;
            buildingKaraoke = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                Trace.Log("karaoke build start");
                var k = new Karaoke(lex) { YouUse = w => Model.Uses(w) > 0, Memory = LaoMemory }; // words you typed, not the whole word list (it has rare and misspelled words)
                Trace.Log("karaoke build done");
                System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => karaoke = k));
            });
        }

        /// <summary>
        /// Karaoke with Lao words already in it ("lod tit ແຫ່ງ lai2", from words picked one by one): the karaoke parts
        /// are converted, the Lao kept, and joined without the spaces between them.
        /// </summary>
        string ConvertMixed(string text, out double confidence, out string alternative)
        {
            confidence = 0;
            alternative = null;
            var pieces = System.Text.RegularExpressions.Regex.Split(text, "([\u0E80-\u0EFF]+)");
            var outParts = new List<string>();
            var altParts = new List<string>();
            double matched = 0;
            int letters = 0;
            for (int i = 0; i < pieces.Length; i++)
            {
                string piece = pieces[i];
                if (i % 2 == 1 || !piece.Any(c => c < 128 && char.IsLetter(c))) { outParts.Add(piece); altParts.Add(piece); continue; }
                double conf;
                string alt, lao = karaoke.Convert(piece, out conf, out alt);
                if (lao == null) return null;
                // Lao on either side: no space between it and the converted words.
                if (i > 0 && pieces[i - 1].Length > 0) { lao = lao.TrimStart(' '); if (alt != null) alt = alt.TrimStart(' '); }
                if (i + 1 < pieces.Length && pieces[i + 1].Length > 0) { lao = lao.TrimEnd(' '); if (alt != null) alt = alt.TrimEnd(' '); }
                int n = piece.Count(c => c < 128 && char.IsLetter(c));
                matched += conf * n;
                letters += n;
                outParts.Add(lao);
                altParts.Add(alt ?? lao);
            }
            if (letters == 0) return null;
            confidence = matched / letters;
            string result = string.Concat(outParts), other = string.Concat(altParts);
            if (other != result) alternative = other;
            return result;
        }

        /// <summary>The Lao to show in the bar: all of it if short, else the part around where it differs from the other reading.</summary>
        static string LaoPreview(string lao, string other)
        {
            const int max = 28;
            // Line breaks of a selection showed as □□ in the bar: one line here.
            lao = System.Text.RegularExpressions.Regex.Replace(lao.Trim(), "[\r\n]+", " ");
            if (other != null) other = System.Text.RegularExpressions.Regex.Replace(other, "[\r\n]+", " ");
            if (lao.Length <= max) return lao;
            int diff = lao.Length;
            if (other != null)
            {
                other = other.Trim();
                diff = 0;
                while (diff < lao.Length && diff < other.Length && lao[diff] == other[diff]) diff++;
            }
            int start = Math.Max(0, Math.Min(lao.Length - max + 1, diff - max / 2));
            if (other == null) start = lao.Length - max + 1;
            string part = lao.Substring(start, Math.Min(max - 1, lao.Length - start));
            return (start > 0 ? "…" : "") + part + (start + part.Length < lao.Length ? "…" : "");
        }

        static string Capitalize(string w) { return w.Length == 0 ? w : char.ToUpper(w[0]) + w.Substring(1); }

        /// <summary>Keep what you typed exactly; finish it in the same style ("BRA" → "BRAVE", "Bra" → "Brave").</summary>
        static string MatchCase(string typed, string word)
        {
            string full;
            if (typed.Length >= 2 && typed.All(c => !char.IsLetter(c) || char.IsUpper(c))) full = word.ToUpperInvariant();
            else if (char.IsUpper(typed[0])) full = Capitalize(word);
            else full = word;
            return typed + full.Substring(typed.Length);
        }

        static string Preview(string snippet)
        {
            string s = Expand(snippet).Replace("\r", "").Replace("\n", " ⏎ ");
            return s.Length > 32 ? s.Substring(0, 31) + "…" : s;
        }

        static string Expand(string snippet)
        {
            string s = snippet.Replace("{date}", DateTime.Now.ToShortDateString()).Replace("{time}", DateTime.Now.ToShortTimeString());
            if (s.Contains("{clipboard}"))
            {
                string clip = "";
                try { clip = Clipboard.GetText(); } catch { }
                s = s.Replace("{clipboard}", clip);
            }
            return s;
        }

        // ---------- inserting ----------

        void Accept(int idx)
        {
            if (idx < 0 || idx >= current.Count) return;
            var s = current[idx];
            hooks.Selecting = false;
            if (typedItem != null && (s.Kind == SuggestionKind.Snippet || s.Kind == SuggestionKind.Fix || s.Kind == SuggestionKind.Lao || s.Kind == SuggestionKind.Replace))
            {
                // These select text themselves; take the typed-in completion out first.
                Keyboard.Send(0, "", deleteSelection: true);
                ClearTyped();
                hooks.TypedShown = false;
            }
            else ClearTyped(); // a word typed over it replaces it
            hooks.TypedShown = false;

            if (s.Kind == SuggestionKind.Snippet)
            {
                Keyboard.Send(buf.CurrentToken.Length, Expand(s.Value), old: buf.CurrentToken);
                Reset();
                return;
            }
            if (s.Kind == SuggestionKind.Fix && !s.OverSelection) // (a fix of selected text types over the selection, below)
            {
                ApplyFix(s.FixData);
                return;
            }
            if (s.OverSelection)
            {
                ReplaceSelection(s);
                return;
            }
            if (s.Kind == SuggestionKind.Replace)
            {
                ReplaceWord(s);
                return;
            }
            Insert(s, s.Complex ? "" : " ");
        }

        void AcceptGhost()
        {
            Trace.Log("accept ghost " + (ghostItem == null ? "(none)" : ghostItem.Text));
            if (ghostItem == null) return;
            // Like a URL bar: once you've finished the word, don't offer longer versions of it (tomorrow → tomorrow's)
            // until you type again.
            finishedWord = ghostItem.Text;
            Insert(ghostItem, "");
        }

        /// <summary>Is the caret inside a word (a letter right after it): editing a word, not typing a new one.</summary>
        static bool InsideWord(CaretResult r) { return !string.IsNullOrEmpty(r.TextAfter) && TextBuffer.IsWordChar(r.TextAfter[0]); }

        /// <summary>Is the caret in Lao text (a Lao letter right before or after it)?</summary>
        static bool InLaoText(CaretResult r)
        {
            string a = (r.TextAfter ?? "").TrimStart(' '), b = (r.TextBefore ?? "").TrimEnd(' ');
            return (a.Length > 0 && TextBuffer.IsThaiLao(a[0]) && a[0] >= '\u0E80') || (b.Length > 0 && b[b.Length - 1] >= '\u0E80' && b[b.Length - 1] <= '\u0EFF');
        }

        /// <summary>Is there more text on this line after the caret (not just spaces)?</summary>
        static bool MidText(CaretResult r)
        {
            if (r == null || string.IsNullOrEmpty(r.TextAfter)) return false;
            foreach (char c in r.TextAfter)
            {
                if (c == '\n') return false;
                // Invisible characters web editors keep after the caret (zero-width space U+200B, U+FEFF, joiners,
                // control codes) aren't text: at the end of "ສະບາຍດີ ທຸກ" the bar must still offer ທຸກຄົນ.
                if (char.IsWhiteSpace(c) || c == '￼' || char.IsControl(c)
                    || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format) continue;
                return true;
            }
            return false;
        }

        void Insert(Suggestion s, string after, bool alreadyTyped = false)
        {
            // Picked from the bar while editing mid-text: replace the whole word you're in (the letters after the
            // caret too, "tele|pathy" → "telegram"), don't add a space when one already follows, and show the
            // same shine as a sentence fix so you see what changed.
            bool mid = !alreadyTyped && MidText(lastCaret);
            if (mid)
            {
                string rest = lastCaret.TextAfter;
                int tail = 0;
                while (tail < rest.Length && TextBuffer.IsWordChar(rest[tail])) tail++;
                if (tail < rest.Length && (char.IsWhiteSpace(rest[tail]) || char.IsPunctuation(rest[tail]))) after = "";
                string word = s.Text.Substring(Math.Min(s.PrefixLength, s.Text.Length)) + after;
                // Delete removes a whole letter-with-marks at a time (Thai/Lao), like the arrow keys.
                Keyboard.Send(0, word, deleteAfter: new System.Globalization.StringInfo(rest.Substring(0, tail)).LengthInTextElements);
                buf.Append(word);
                finishedWord = s.Text; // you chose this word: don't offer longer versions of it right away
                Hide();
                caret.RequestTextBoxes(new System.Globalization.StringInfo(s.Text).LengthInTextElements + after.Length, 60, boxes =>
                {
                    flash.Play(boxes, Theme.Accent);
                    Update();
                });
                return;
            }
            string add = s.Text.Substring(Math.Min(s.PrefixLength, s.Text.Length)) + after;
            if (!alreadyTyped) Keyboard.Send(0, add); // over a typed-in completion this simply replaces it
            buf.Append(add); // a trailing space completes the word, which teaches the model like typing would
            if (s.Complex)
            {
                // Thai/Lao words never get a space, so learn the picked word now.
                string p1, p2;
                buf.GetContext(buf.Length - s.Text.Length, out p1, out p2);
                if (Allowed()) Model.Learn(s.Text, p1, p2, 0);
                afterComplexAccept = true;
            }
            Update(); // chain: show what usually comes next
        }

        // ---------- settings preview ----------

        /// <summary>A separate bar for the Settings window to show the current look.</summary>
        SuggestionWindow NewBar(Theme t)
        {
            var b = new SuggestionWindow(t.SelfDrawn);
            b.Init(t);
            b.Clicked = Accept;
            return b;
        }

        public SuggestionWindow CreatePreview(Theme t)
        {
            var p = new SuggestionWindow(t.SelfDrawn);
            p.Init(t);
            p.SetItems(new[]
            {
                new Suggestion { Kind = SuggestionKind.Word, Text = "tomorrow" },
                new Suggestion { Kind = SuggestionKind.Word, Text = "สวัสดี" },
                new Suggestion { Kind = SuggestionKind.Snippet, Text = "you@example.com" },
                new Suggestion { Kind = SuggestionKind.Fix, Text = "teh → the" },
            }, 0);
            return p;
        }
    }

    /// <summary>
    /// Troubleshooting log (%TEMP%\pt-trace.log): on while %TEMP%\pt-trace.on exists at startup, or for a
    /// couple of minutes after "Record diagnostics" in Settings. It contains what you type, so it's off otherwise.
    /// </summary>
    internal static class Trace
    {
        static readonly string Flag = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pt-trace.on");
        public static readonly string LogFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pt-trace.log");
        public static volatile bool On = System.IO.File.Exists(Flag);
        static readonly Stopwatch Clock = Stopwatch.StartNew();
        static System.Threading.Timer stop;
        static int written;

        /// <summary>Start a fresh log that switches itself off after <paramref name="minutes"/>.</summary>
        public static void RecordFor(double minutes)
        {
            try { System.IO.File.WriteAllText(LogFile, "Predictive Text diagnostics, " + DateTime.Now + Environment.NewLine); } catch { }
            On = true;
            Watch.Begin();
            if (stop != null) stop.Dispose();
            stop = new System.Threading.Timer(_ => { On = false; }, null, TimeSpan.FromMinutes(minutes), System.Threading.Timeout.InfiniteTimeSpan);
        }

        public static void Log(string what)
        {
            if (!On) return;
            try
            {
                // Left on all day to catch a rare problem: keep the newest ~20 MB (the older half in pt-trace.old.log).
                if (++written % 500 == 0 && new System.IO.FileInfo(LogFile).Length > 10_000_000)
                    System.IO.File.Move(LogFile, System.IO.Path.ChangeExtension(LogFile, ".old.log"), true);
                System.IO.File.AppendAllText(LogFile, DateTime.Now.ToString("HH:mm:ss") + " " + Clock.ElapsedMilliseconds.ToString("000000") + " [" +
                    Environment.CurrentManagedThreadId + "] " + what + Environment.NewLine);
            }
            catch { }
        }
    }

    /// <summary>
    /// Troubleshooting (with tracing on): breadcrumbs of what the UI thread is doing, and a watchdog that logs
    /// the breadcrumb whenever the UI thread stops responding for more than a second.
    /// </summary>
    internal static class Watch
    {
        public static volatile string Where = "idle";
        static long lastBeat = Environment.TickCount64;

        public struct Scope : IDisposable
        {
            readonly string prev;
            public Scope(string what) { prev = Where; Where = what; }
            public void Dispose() { Where = prev; }
        }

        public static Scope At(string what) { return new Scope(what); }

        static System.Windows.Threading.Dispatcher dispatcher;
        static int running;

        public static void Start(System.Windows.Threading.Dispatcher ui)
        {
            dispatcher = ui;
            if (Trace.On) Begin();
        }

        /// <summary>Runs only while tracing is on (it wakes the UI thread 10x a second).</summary>
        public static void Begin()
        {
            if (dispatcher == null || System.Threading.Interlocked.Exchange(ref running, 1) == 1) return;
            dispatcher.BeginInvoke(new Action(delegate
            {
                lastBeat = Environment.TickCount64;
                var beat = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(100) };
                beat.Tick += delegate
                {
                    System.Threading.Interlocked.Exchange(ref lastBeat, Environment.TickCount64);
                    if (!Trace.On) { beat.Stop(); running = 0; }
                };
                beat.Start();
            }));
            new System.Threading.Thread(() =>
            {
                long reported = 0;
                while (Trace.On)
                {
                    System.Threading.Thread.Sleep(250);
                    long stall = Environment.TickCount64 - System.Threading.Interlocked.Read(ref lastBeat);
                    if (stall > 1000 && stall - reported >= 1000)
                    {
                        Trace.Log("UI STALL " + stall + " ms in: " + Where);
                        reported = stall;
                    }
                    else if (stall < 1000) reported = 0;
                }
            }) { IsBackground = true, Name = "Watchdog" }.Start();
        }
    }

    internal static class Keyboard
    {
        /// <summary>
        /// Replace the <paramref name="replace"/> characters before the caret with <paramref name="text"/>:
        /// select them (Shift+Left) and type over the selection, all in one burst. Unlike backspacing, the old
        /// text never visibly disappears letter by letter.
        /// </summary>
        public static void Send(int replace, string text, bool deleteSelection = false, int deleteAfter = 0, string old = null)
        {
            Send(replace, text, deleteSelection, deleteAfter, true, old);
        }

        /// <summary>The last Send put the text in as one step (Word, paste), so the app's own undo removes it whole.</summary>
        public static bool LastWasOneStep;

        static void Send(int replace, string text, bool deleteSelection, int deleteAfter, bool mayPaste, string old = null)
        {
            LastWasOneStep = false;
            var inputs = new List<INPUT>();
            if (deleteSelection) Key(inputs, VK_DELETE); // removes just the selected (typed-in) suggestion
            for (int i = 0; i < deleteAfter; i++) Key(inputs, VK_DELETE); // the rest of a word you're editing
            // Plain letters you typed (karaoke, English): Backspace them, one key per letter. Every app takes
            // Backspace in order, while some (Notion, other web-based apps) lose the Shift of a fast Shift+Left
            // burst, so the arrows only moved the cursor and the Lao landed in the middle ("pcປັບn").
            if (replace > 0 && old != null && old.Length == replace && old.All(c => c < 128))
                for (int i = 0; i < replace; i++) Key(inputs, VK_BACK);
            else if (replace > 0)
            {
                ShiftDown(inputs);
                for (int i = 0; i < replace; i++) Key(inputs, VK_LEFT);
                ShiftUp(inputs);
                if (text.Length == 0) Key(inputs, VK_BACK); // nothing to type over it with
            }
            // Google Docs reads typed keys itself and garbles Lao/Thai typed in one burst (ມາແວ່… came out ມະະະະ…):
            // there the text goes in by pasting instead, and your clipboard is put back right after.
            if (mayPaste && text.Length > 1 && Segmenter.IsComplex(text) && PasteHere())
            {
                // Word: straight into its selection (no keys, no clipboard). Only when nothing has to be selected or
                // deleted first: those keys would still be on their way when Word takes the text.
                LastWasOneStep = true; // Word / paste: the app's own Ctrl+Z takes it back in one go
                if (inputs.Count == 0 && ForegroundApp() == "WINWORD" && WordInsert(text.Replace("\r", ""))) return;
                if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
                Paste(text.Replace("\r", ""));
                return;
            }
            foreach (char c in text.Replace("\r", ""))
            {
                if (c == '\n')
                {
                    // Shift+Enter: a new line in chat apps too, instead of sending the message.
                    ShiftDown(inputs);
                    Key(inputs, VK_RETURN);
                    ShiftUp(inputs);
                    continue;
                }
                inputs.Add(Unicode(c, false));
                inputs.Add(Unicode(c, true));
            }
            if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, System.Text.StringBuilder text, int max);

        static string ForegroundApp()
        {
            try
            {
                uint pid;
                GetWindowThreadProcessId(GetForegroundWindow(), out pid);
                return Process.GetProcessById((int)pid).ProcessName.ToUpperInvariant();
            }
            catch { return ""; }
        }

        [DllImport("ole32.dll")] static extern int CLSIDFromProgID([MarshalAs(UnmanagedType.LPWStr)] string progId, out Guid clsid);
        [DllImport("oleaut32.dll")] static extern int GetActiveObject(ref Guid clsid, IntPtr reserved, [MarshalAs(UnmanagedType.IUnknown)] out object obj);

        /// <summary>Replaces a Word selection with the text and puts the cursor after it.</summary>
        internal static void ReplaceWordSelection(dynamic sel, string text)
        {
            sel.Text = text.Replace("\n", "\r"); // Word's new paragraph
            sel.Collapse(0);                      // wdCollapseEnd: the cursor goes after it
        }

        /// <summary>
        /// Puts the text into Word's selection (replacing what's selected) through Word itself, the way Word add-ins
        /// do: no keys, no clipboard, one Ctrl+Z. False if Word can't be reached (then the caller pastes instead).
        /// </summary>
        static bool WordInsert(string text)
        {
            bool done = false, failed = false;
            var th = new System.Threading.Thread(() =>
            {
                object app = null;
                try
                {
                    Guid clsid;
                    if (CLSIDFromProgID("Word.Application", out clsid) != 0 || GetActiveObject(ref clsid, IntPtr.Zero, out app) != 0 || app == null) { failed = true; return; }
                    dynamic word = app;
                    ReplaceWordSelection(word.Selection, text);
                    done = true;
                }
                catch { failed = true; }
                finally { if (app != null) try { Marshal.ReleaseComObject(app); } catch { } }
            });
            th.SetApartmentState(System.Threading.ApartmentState.STA);
            th.IsBackground = true;
            th.Start();
            // Word busy (a dialog open): don't wait long. If it's still working on it, it will finish; don't paste a
            // second copy on top.
            if (!th.Join(2000)) { Trace.Log("word insert: still busy"); return true; }
            Trace.Log("word insert: " + (done ? "ok" : "failed"));
            return done && !failed;
        }

        // Microsoft Office on the PC garbles Lao typed in one burst too (ຕ… came out ແກກກກກກ in Word).
        static readonly HashSet<string> PasteApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "WINWORD", "POWERPNT", "OUTLOOK", "ONENOTE", "EXCEL", "MSPUB", "MSACCESS", "VISIO",
        };

        /// <summary>
        /// Editors that take Lao/Thai only by pasting: Microsoft Office apps, and Google Docs, Sheets, Slides (and
        /// Office files opened in Drive).
        /// </summary>
        static bool PasteHere()
        {
            IntPtr fg = GetForegroundWindow();
            try
            {
                uint pid;
                GetWindowThreadProcessId(fg, out pid);
                if (PasteApps.Contains(Process.GetProcessById((int)pid).ProcessName)) return true;
            }
            catch { }
            var sb = new System.Text.StringBuilder(512);
            GetWindowText(fg, sb, sb.Capacity);
            string title = sb.ToString();
            return title.Contains("Google Docs") || title.Contains("Google Drive") || title.Contains("Google Sheets") || title.Contains("Google Slides");
        }

        static IDataObject pasteSaved;
        static System.Windows.Threading.DispatcherTimer pasteRestore;

        /// <summary>Paste <paramref name="text"/> (Ctrl+V), then put back what was on the clipboard.</summary>
        static void Paste(string text)
        {
            // Keep what you had copied (every format we can read), unless an earlier paste is still waiting to restore it.
            if (pasteRestore == null || !pasteRestore.IsEnabled)
            {
                pasteSaved = null;
                try
                {
                    var now = Clipboard.GetDataObject();
                    if (now != null)
                    {
                        var copy = new DataObject();
                        foreach (string f in now.GetFormats(false))
                            try { object d = now.GetData(f, false); if (d != null) copy.SetData(f, d); } catch { }
                        pasteSaved = copy;
                    }
                }
                catch { }
            }
            var data = new DataObject();
            data.SetText(text, TextDataFormat.UnicodeText);
            // Keep it out of Windows clipboard history (Win+V).
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new System.IO.MemoryStream(new byte[] { 1, 0, 0, 0 }));
            data.SetData("CanIncludeInClipboardHistory", new System.IO.MemoryStream(new byte[] { 0, 0, 0, 0 }));
            try { Clipboard.SetDataObject(data, true); }
            catch { Send(0, text, false, 0, false); return; } // clipboard busy: type it after all
            var inputs = new List<INPUT>();
            inputs.Add(Vk(VK_CONTROL, false));
            Key(inputs, 'V');
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
            // Let go of Ctrl a moment later: a busy app (Word) checks whether Ctrl is held only when it gets to the V,
            // and with Ctrl already up it typed "v".
            var up = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            up.Tick += delegate
            {
                up.Stop();
                var release = new[] { Vk(VK_CONTROL, true) };
                SendInput(1, release, Marshal.SizeOf<INPUT>());
            };
            up.Start();
            if (pasteRestore == null)
            {
                pasteRestore = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
                pasteRestore.Tick += delegate
                {
                    pasteRestore.Stop();
                    try { if (pasteSaved != null) Clipboard.SetDataObject(pasteSaved, true); else Clipboard.Clear(); } catch { }
                    pasteSaved = null;
                };
            }
            pasteRestore.Stop();
            pasteRestore.Start();
        }

        /// <summary>
        /// Undo of our karaoke → Lao: select the <paramref name="count"/> letters before the caret and type
        /// <paramref name="text"/> over them. One Shift+Left at a time, each sent on its own, so apps that drop the
        /// Shift of a fast burst (Notion) still select instead of only moving the caret.
        /// </summary>
        public static void SelectBackAndType(int count, string text)
        {
            for (int i = 0; i < count; i++)
            {
                var step = new List<INPUT>();
                ShiftDown(step);
                Key(step, VK_LEFT);
                ShiftUp(step);
                SendInput((uint)step.Count, step.ToArray(), Marshal.SizeOf<INPUT>());
                System.Threading.Thread.Sleep(4);
            }
            System.Threading.Thread.Sleep(15);
            Send(0, text, false, 0, false);
        }

        /// <summary>Backspace <paramref name="count"/> times, then type <paramref name="text"/>.</summary>
        public static void BackspaceAndType(int count, string text)
        {
            var inputs = new List<INPUT>();
            for (int i = 0; i < count; i++) Key(inputs, VK_BACK);
            if (inputs.Count > 0) SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
            Send(0, text, false, 0, false);
        }

        /// <summary>Type <paramref name="text"/> and select it (Shift+Left over it), all in one burst.</summary>
        public static void SendSelected(string text)
        {
            var inputs = new List<INPUT>();
            foreach (char c in text)
            {
                inputs.Add(Unicode(c, false));
                inputs.Add(Unicode(c, true));
            }
            // Editors move the caret by whole characters (a letter plus its marks), not by UTF-16 units.
            int stops = new System.Globalization.StringInfo(text).LengthInTextElements;
            ShiftDown(inputs);
            for (int i = 0; i < stops; i++) Key(inputs, VK_LEFT);
            ShiftUp(inputs);
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        }

        /// <summary>
        /// Our Shift (to select with Shift+Left, or Shift+Enter): left out while you hold Shift yourself (it's already
        /// down, and letting go of it for you would lower your next letter), and after it a check that Windows didn't
        /// keep it down: a Shift stuck down turned the next letter you typed into a capital ("caPital").
        /// </summary>
        /// <summary>Let go of a Shift you aren't holding, then send your held-back key (tagged so it counts as yours).</summary>
        public static void Replay(int vk, uint scan, bool extended)
        {
            var inputs = new List<INPUT>();
            if (IsDown(VK_SHIFT) && !InputHooks.PhysicalShift)
                foreach (int s in new[] { VK_SHIFT, VK_LSHIFT, VK_RSHIFT }) inputs.Add(Vk(s, true));
            uint ext = extended ? 1u : 0u;
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)scan, dwFlags = ext, dwExtraInfo = InputHooks.Replay } } });
            inputs.Add(new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = (ushort)scan, dwFlags = ext | KEYEVENTF_KEYUP, dwExtraInfo = InputHooks.Replay } } });
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        }

        static void ShiftDown(List<INPUT> inputs)
        {
            if (!InputHooks.PhysicalShift) inputs.Add(Vk(VK_SHIFT, false));
        }

        static void ShiftUp(List<INPUT> inputs)
        {
            if (InputHooks.PhysicalShift) return;
            inputs.Add(Vk(VK_SHIFT, true));
            CheckShiftSoon();
        }

        static System.Windows.Threading.DispatcherTimer shiftCheck;

        static void CheckShiftSoon()
        {
            if (shiftCheck == null)
            {
                shiftCheck = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
                shiftCheck.Tick += delegate
                {
                    shiftCheck.Stop();
                    if (IsDown(VK_SHIFT) && !InputHooks.PhysicalShift)
                    {
                        Trace.Log("Shift was left down: releasing it");
                        foreach (int vk in new[] { VK_SHIFT, VK_LSHIFT, VK_RSHIFT })
                            SendInput(1, new[] { Vk(vk, true) }, Marshal.SizeOf<INPUT>());
                    }
                };
            }
            shiftCheck.Stop();
            shiftCheck.Start();
        }

        /// <summary>Press and release one key (modifiers you're physically holding still apply).</summary>
        public static void Press(int vk)
        {
            var inputs = new List<INPUT>();
            Key(inputs, vk);
            SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>());
        }

        /// <summary>Replay a held-back mouse button press where the pointer is (the release comes from you).</summary>
        public static void Click(int mouseMessage)
        {
            uint down = mouseMessage == WM_RBUTTONDOWN ? 0x0008u : 0x0002u; // MOUSEEVENTF_RIGHTDOWN / LEFTDOWN
            var input = new INPUT { type = 0 /* INPUT_MOUSE */, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = down, dwExtraInfo = InputHooks.Magic } } };
            SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
        }

        static void Key(List<INPUT> list, int vk)
        {
            list.Add(Vk(vk, false));
            list.Add(Vk(vk, true));
        }

        static INPUT Vk(int vk, bool up)
        {
            // Arrows are "extended" keys; without the flag Shift+Left can act like the number pad's 4.
            bool extended = (vk >= VK_PRIOR && vk <= VK_DOWN) || vk == VK_DELETE;
            uint flags = (up ? KEYEVENTF_KEYUP : 0) | (extended ? 1u /* KEYEVENTF_EXTENDEDKEY */ : 0);
            // With the key's scan code too, like a real keyboard: Word ignores a Ctrl without one (Ctrl+V came out "v").
            ushort scan = (ushort)MapVirtualKey((uint)vk, 0 /* MAPVK_VK_TO_VSC */);
            return new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = scan, dwFlags = flags, dwExtraInfo = InputHooks.Magic } } };
        }

        [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);

        static INPUT Unicode(char c, bool up)
        {
            return new INPUT { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = c, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0), dwExtraInfo = InputHooks.Magic } } };
        }
    }

    internal static class Fullscreen
    {
        public static bool IsActive(IntPtr fg)
        {
            int state;
            if (SHQueryUserNotificationState(out state) == 0 && (state == 3 || state == 4)) return true; // D3D fullscreen / presentation
            if (fg == IntPtr.Zero || fg == GetDesktopWindow() || fg == GetShellWindow()) return false;
            string cls = ClassName(fg);
            if (cls == "WorkerW" || cls == "Progman") return false;

            RECT r;
            if (!GetWindowRect(fg, out r)) return false;
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(MonitorFromWindow(fg, 2), ref mi)) return false;
            var m = mi.rcMonitor;
            if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return false;
            // A normal maximized window (title bar and all) can also cover the screen when the taskbar auto-hides.
            long style = GetWindowLongPtr(fg, GWL_STYLE).ToInt64();
            return !(IsZoomed(fg) && (style & WS_CAPTION) == WS_CAPTION);
        }
    }
}
