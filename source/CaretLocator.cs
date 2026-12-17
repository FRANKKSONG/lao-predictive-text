using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows.Threading;
using static PredictiveText.Native;

namespace PredictiveText
{
    internal sealed class CaretResult
    {
        public RECT Rect;        // screen pixels
        public bool Exact;       // false = we fell back to the mouse position
        public bool Approx;      // only the text box is known, not the caret in it (the bar goes under the box, no ghost text)
        public bool IsPassword;
        // Text you can't edit (a web page, a PDF, a read-only document): no suggestions, not even for a selection.
        public bool ReadOnly;
        // The box shows its own suggestion list (a browser's address bar, a search box, a combo box): ours stays
        // out of the way, so the arrow keys reach that list.
        public bool OwnList;
        // The text's font where the caret is, when the app tells us (UI Automation). 0/null = unknown.
        public string FontName;
        public double FontSizePt;
        public int FontWeight;
        public bool Italic;
        // Colors measured from the typed word's pixels (0xRRGGBB, -1 = unknown), so ghost text can be a faded
        // version of the app's own text color on its own background.
        public int InkColor = -1, BackColor = -1;
        // The app draws text pixel-snapped like classic Windows controls (not a browser/Electron app).
        public bool PixelSnapped;
        // The real text just before the caret (null = the app doesn't expose it), and the on-screen box of
        // the word you're typing (WordLength = 0 when unknown).
        public string TextBefore;
        // Up to 40 characters right after the caret ("" = end of the text, null = the app doesn't say).
        public string TextAfter;
        // Text you've selected (null = none), and the screen box of its first line.
        public string Selected;
        public RECT SelectionRect;
        public RECT WordRect;
        public int WordLength;
        // Screen row the typed letters sit on, measured from the pixels (0 = unknown).
        public int BaselineY;
        // Measured height of the word's "short" letters (Latin x-height / Thai-Lao consonant height), in
        // pixels, and which reference letter that corresponds to ('x', 'ก' or 'ກ'). 0 = unknown.
        public int BodyHeight;
        public char BodyRef;
        // Measured thickness of the typed letters' strokes, in pixels (0 = unknown), so a stand-in font can be
        // drawn at the weight that looks the same.
        public double StrokePx;
        // Which text box this is (app + line height), for GlyphAtlas, and the screen boxes of letters before the
        // caret we haven't copied yet.
        public string BoxKey;
        public string App = "";
        // The letter right before the caret and its on-screen box (Empty = unknown): where the next letter really
        // starts is that letter's start plus its width, more exact than the caret the app reports.
        public char PrevChar;
        public System.Windows.Rect PrevBox = System.Windows.Rect.Empty;
        public System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<char, System.Windows.Rect>> CharBoxes
            = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<char, System.Windows.Rect>>();
    }

    /// <summary>
    /// Finds the text caret on screen. Tries, in order: the Win32 caret, the MSAA caret object
    /// (Chromium/Brave expose this), UI Automation's text selection, and finally the mouse.
    /// Accessibility calls can be slow, so they run on a worker thread; only the newest request is served.
    /// </summary>
    internal sealed class CaretLocator
    {
        static readonly Guid IID_IAccessible = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
        const uint OBJID_CARET = 0xFFFFFFF8;

        readonly Dispatcher ui;
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly object gate = new object();
        Action pending; // work for the worker thread; only the newest is kept

        public CaretLocator(Dispatcher ui)
        {
            this.ui = ui;
            var t = new Thread(Loop) { IsBackground = true, Name = "CaretLocator" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        void Queue(Action work)
        {
            lock (gate) pending = work;
            signal.Set();
        }

        public void Request(Action<CaretResult> callback)
        {
            Queue(delegate
            {
                Thread.Sleep(15); // the hook sees a key before the app does; let the caret move first
                CaretResult r;
                try
                {
                    r = Locate();
                    if (r.Exact)
                    {
                        MeasureBaseline(r);
                        r.BoxKey = r.App + "|" + r.Rect.Height;
                        // Copy the app's own letters (only where we'd otherwise draw a look-alike font).
                        if (r.CharBoxes.Count > 0 && !Fonts2.HasExact(r.FontName))
                            try { GlyphAtlas.Harvest(r.BoxKey, r.Rect, r.CharBoxes, r.InkColor); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    Trace.Log("caret lookup failed: " + ex.GetType().Name + ": " + ex.Message + " @ " + (ex.StackTrace ?? "").Split('\n').FirstOrDefault());
                    r = MouseFallback(new CaretResult());
                }
                ui.BeginInvoke(callback, r);
            });
        }

        /// <summary>Only where the caret is now (no measuring, no copying letters): is there still one to show the bar at?</summary>
        /// Never pushes out a real lookup that's waiting (only the newest work is kept).
        public void Check(Action<CaretResult> callback)
        {
            lock (gate)
            {
                if (pending != null) return;
                pending = delegate
                {
                    CaretResult r;
                    try { r = Locate(); } catch { r = new CaretResult(); }
                    ui.BeginInvoke(callback, r);
                };
            }
            signal.Set();
        }

        /// <summary>Screen boxes (one per line) of the <paramref name="chars"/> characters before the caret.</summary>
        public void RequestTextBoxes(int chars, int delayMs, Action<System.Collections.Generic.List<RECT>> callback)
        {
            Queue(delegate
            {
                Thread.Sleep(delayMs); // let the app finish drawing the new text
                var boxes = new System.Collections.Generic.List<RECT>();
                try
                {
                    var el = AutomationElement.FocusedElement;
                    object pat;
                    if (el != null && el.TryGetCurrentPattern(TextPattern.Pattern, out pat))
                    {
                        var sel = ((TextPattern)pat).GetSelection();
                        if (sel.Length > 0)
                        {
                            var range = sel[0].Clone();
                            range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -chars);
                            foreach (var r in range.GetBoundingRectangles())
                                if (r.Width > 0 && r.Height > 0)
                                    boxes.Add(new RECT { Left = (int)r.Left, Top = (int)r.Top, Right = (int)r.Right, Bottom = (int)r.Bottom });
                        }
                    }
                }
                catch { }
                ui.BeginInvoke(callback, boxes);
            });
        }

        void Loop()
        {
            while (true)
            {
                signal.WaitOne();
                Action work;
                lock (gate) { work = pending; pending = null; }
                if (work != null) work();
            }
        }

        /// <summary>Developer check: the full caret lookup for whatever window is in front, as text.</summary>
        public static string Describe()
        {
            try
            {
                var r = Locate();
                if (r.Exact) MeasureBaseline(r);
                return "exact=" + r.Exact + " caret=" + r.Rect.Left + "," + r.Rect.Top + " " + r.Rect.Width + "x" + r.Rect.Height
                    + " font=" + r.FontName + " " + r.FontSizePt + "pt text=[" + r.TextBefore + "] after=[" + r.TextAfter + "] snapped=" + r.PixelSnapped;
            }
            catch (Exception ex) { return "failed: " + ex; }
        }

        /// <summary>
        /// The element with the keyboard inside a WinUI 3 island (its InputSiteWindowClass window), where a web page's
        /// text boxes live; null when there's none. Only asked when the app reports its frame as focused.
        /// </summary>
        static AutomationElement FocusInsideIsland(IntPtr fg)
        {
            try
            {
                // The box found last time, while it still has the keyboard (one quick question instead of a search).
                var last = islandFocus;
                if (last != null && islandWindow == fg)
                    try { if (last.Current.HasKeyboardFocus) return last; } catch { }
                IntPtr site = FindChildOfClass(fg, "InputSiteWindowClass");
                if (site == IntPtr.Zero) return null;
                // The text box with the keyboard (its frames and the page say they have it too, so ask for the box
                // itself); else the page, and the editable box at its caret.
                var root = AutomationElement.FromHandle(site);
                var focusedCond = new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true);
                // This search also reaches other apps' windows, and every web app (Claude, Notion...) says its own box
                // "has the keyboard" even in the background: only a box inside this window counts.
                AutomationElement box = null;
                foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new AndCondition(focusedCond,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit))))
                    if (InWindow(e, fg)) { box = e; break; }
                if (box == null)
                {
                    AutomationElement page = null;
                    foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new AndCondition(focusedCond,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document))))
                        if (InWindow(e, fg)) { page = e; break; }
                    if (page != null) box = EditAtCaret(page) ?? page;
                }
                if (Trace.On) Trace.Log("island box: " + (box == null ? "none" : box.Current.ControlType.ProgrammaticName + " [" + box.Current.Name + "]"));
                islandFocus = box;
                islandWindow = fg;
                return box;
            }
            catch { return null; }
        }
        static AutomationElement islandFocus;
        static IntPtr islandWindow;

        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        /// <summary>
        /// Is this element part of the app in window <paramref name="top"/>? Its nearest real window is inside
        /// <paramref name="top"/>, or belongs to a helper the app started itself (WhatsApp's page runs in its own
        /// msedgewebview2 process, in a window of its own).
        /// </summary>
        static bool InWindow(AutomationElement e, IntPtr top)
        {
            try
            {
                var walker = TreeWalker.RawViewWalker;
                for (var x = e; x != null; x = walker.GetParent(x))
                {
                    int h = x.Current.NativeWindowHandle;
                    if (h == 0) continue;
                    IntPtr root = GetAncestor(new IntPtr(h), 2 /* GA_ROOT */);
                    if (root == top) return true;
                    uint rootPid, topPid;
                    GetWindowThreadProcessId(root, out rootPid);
                    GetWindowThreadProcessId(top, out topPid);
                    return rootPid == topPid || ParentPid(rootPid) == topPid;
                }
            }
            catch { }
            return false;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_BASIC_INFORMATION { public IntPtr Reserved1, PebBaseAddress, Reserved2a, Reserved2b, UniqueProcessId, InheritedFromUniqueProcessId; }
        [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int cls, ref PROCESS_BASIC_INFORMATION info, int size, out int returned);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, uint> parents = new System.Collections.Concurrent.ConcurrentDictionary<uint, uint>();

        /// <summary>The process that started process <paramref name="pid"/> (0 = unknown). Remembered per process.</summary>
        static uint ParentPid(uint pid)
        {
            return parents.GetOrAdd(pid, p =>
            {
                IntPtr h = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, p);
                if (h == IntPtr.Zero) return 0;
                try
                {
                    var info = new PROCESS_BASIC_INFORMATION();
                    int got;
                    return NtQueryInformationProcess(h, 0, ref info, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out got) == 0
                        ? (uint)info.InheritedFromUniqueProcessId.ToInt64() : 0;
                }
                finally { CloseHandle(h); }
            });
        }

        static CaretResult Locate()
        {
            var res = new CaretResult();
            uint pid;
            IntPtr fg = GetForegroundWindow();
            var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            GetGUIThreadInfo(GetWindowThreadProcessId(fg, out pid), ref gti);
            try { res.App = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }
            string cls = ClassName(gti.hwndFocus != IntPtr.Zero ? gti.hwndFocus : fg);
            res.PixelSnapped = !cls.StartsWith("Chrome_", StringComparison.Ordinal) && !cls.StartsWith("Mozilla", StringComparison.Ordinal);

            AutomationElement focused = null;
            bool readOnly = false;
            var stepClock = System.Diagnostics.Stopwatch.StartNew();
            Action<string> step = s => { if (Trace.On && stepClock.ElapsedMilliseconds > 150) Trace.Log("slow caret step: " + s + " at " + stepClock.ElapsedMilliseconds + " ms"); };
            try
            {
                focused = AutomationElement.FocusedElement;
                // WinUI 3 apps that show a web page inside (the new WhatsApp): Windows reports the focus on the app's
                // frame (a pane), not on the message box inside it. Look inside for what really has the keyboard.
                if (focused != null && focused.Current.ControlType == ControlType.Pane
                    && focused.Current.ClassName == "Microsoft.UI.Content.DesktopChildSiteBridge")
                {
                    var inner = FocusInsideIsland(fg);
                    if (Trace.On) Trace.Log("island focus: " + (inner == null ? "none" : inner.Current.ControlType.ProgrammaticName));
                    if (inner != null) focused = inner;
                }
                if (focused != null)
                {
                    res.IsPassword = focused.Current.IsPassword;
                    // Read-only text (a web page, a document viewer) isn't a text box. Only trusted when the app shows
                    // no real text cursor: browsers often report the whole page as the focused (read-only) element
                    // while you type in a search box on it.
                    object vp;
                    readOnly = focused.TryGetCurrentPattern(ValuePattern.Pattern, out vp) && ((ValuePattern)vp).Current.IsReadOnly;
                    // A text box drawn inside the page (an extension's floating search box): the page says it's the
                    // focused element, but its caret sits in an editable box. Use that box.
                    if (readOnly && focused.Current.ControlType == ControlType.Document)
                    {
                        var box = EditAtCaret(focused);
                        if (box != null) { focused = box; readOnly = false; res.IsPassword = box.Current.IsPassword; }
                    }
                    step("before read");
                    if (!res.IsPassword) ReadText(focused, res);
                    step("read text");
                }
            }
            catch { }

            // Typing with no text box in front of you (a web page, a file list, a button): no bar, even if the
            // app reports a text cursor somewhere.
            bool win32Caret = gti.hwndCaret != IntPtr.Zero;
            if (focused != null && NotATextBox(focused, win32Caret)) { res.ReadOnly = true; return MouseFallback(res); }
            step("text box check");
            // Read-only, and no real text cursor to say otherwise (browsers report the page as read-only while you
            // type in a box on it, but then there is a cursor).
            if (readOnly && !win32Caret) res.ReadOnly = true;
            if (focused != null && HasOwnList(focused)) res.OwnList = true;
            step("own list");

            if (gti.hwndCaret != IntPtr.Zero && (gti.rcCaret.Width > 0 || gti.rcCaret.Height > 0))
            {
                var a = new POINT { X = gti.rcCaret.Left, Y = gti.rcCaret.Top };
                var b = new POINT { X = gti.rcCaret.Right, Y = gti.rcCaret.Bottom };
                ClientToScreen(gti.hwndCaret, ref a);
                ClientToScreen(gti.hwndCaret, ref b);
                res.Rect = new RECT { Left = a.X, Top = a.Y, Right = b.X, Bottom = b.Y };
                res.Exact = true;
                RECT box, window;
                if (GetWindowRect(gti.hwndCaret, out box)
                    && GetWindowRect(GetAncestor(gti.hwndCaret, 2 /* GA_ROOT */), out window)
                    && FromParkedBox(ref res.Rect, box, window))
                {
                    res.Approx = true;
                    // It says it's empty while you type in it (Quick): believing that forgot the word halfway
                    // ("sbai" became "i"). Unknown, so go by the keys.
                    if (string.IsNullOrEmpty(res.TextBefore)) { res.TextBefore = null; res.TextAfter = null; }
                    Trace.Log("text box parked outside its window: using the window instead");
                }
                return res;
            }

            bool msaa = TryMsaa(gti.hwndFocus != IntPtr.Zero ? gti.hwndFocus : fg, out res.Rect);
            step("msaa");
            if (msaa)
            {
                res.Exact = true;
                return res;
            }

            bool uia = focused != null && !readOnly && TryUia(focused, out res.Rect);
            step("uia");
            if (uia)
            {
                res.Exact = true;
                return res;
            }

            // Some search boxes (Raycast, web-based launchers) say where the box is but not where the caret is in it:
            // the bar goes under the box rather than nowhere.
            if (focused != null && !readOnly && TryBox(focused, out res.Rect))
            {
                res.Exact = true;
                res.Approx = true;
                return res;
            }

            // Apps drawn with Zed's GPUI (Quiet, Zed) tell Windows nothing: no text cursor, no text box, only the
            // window. The text cursor is where you last clicked in it, so the bar goes there (like a box we only
            // know roughly: no grey text).
            if (cls == "Zed::Window" || ClassName(fg) == "Zed::Window")
            {
                var click = lastClick;
                if (click.Window == fg)
                {
                    res.Rect = new RECT { Left = click.Pt.X, Top = click.Pt.Y - 11, Right = click.Pt.X + 1, Bottom = click.Pt.Y + 11 };
                    res.Exact = true;
                    res.Approx = true;
                    return res;
                }
            }

            return MouseFallback(res);
        }

        /// <summary>
        /// Some launchers (Quick) draw the text themselves and keep the real text box just outside their window, where
        /// you can't see it. Its caret is out there too, so the bar would float beside the window: move the caret the
        /// same distance into the window itself. Only roughly right (the app may draw the text further in).
        /// </summary>
        internal static bool FromParkedBox(ref RECT caret, RECT box, RECT window)
        {
            if (window.Right <= window.Left || window.Bottom <= window.Top) return false;
            bool besides = box.Right <= window.Left || box.Left >= window.Right;
            bool aboveOrBelow = box.Bottom <= window.Top || box.Top >= window.Bottom;
            if (!besides && !aboveOrBelow) return false;
            int w = caret.Right - caret.Left, h = caret.Bottom - caret.Top;
            int x = besides ? window.Left + (caret.Left - box.Left) : caret.Left;
            int y = aboveOrBelow ? window.Top + (caret.Top - box.Top) : caret.Top;
            x = Math.Max(window.Left, Math.Min(x, window.Right - w));
            y = Math.Max(window.Top, Math.Min(y, window.Bottom - h));
            caret = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
            return true;
        }

        sealed class Click { public POINT Pt; public IntPtr Window; }
        static Click lastClick = new Click();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);

        /// <summary>A left click by you (not ours): remembered for apps that don't say where their text cursor is.</summary>
        public static void NoteClick(POINT pt)
        {
            lastClick = new Click { Pt = pt, Window = GetAncestor(WindowFromPoint(pt), 2 /* GA_ROOT */) };
        }

        /// <summary>
        /// Find where the typed word's letters actually sit on screen: capture that strip and look for the
        /// lowest row that is still solidly "ink" (rows below it are only descenders: g, p, y, Thai ุ ู).
        /// Works the same in every app, whatever it reports about fonts and boxes.
        /// </summary>
        static void MeasureBaseline(CaretResult res)
        {
            if (res.WordLength < 2 || res.WordRect.Width < 4) return;
            int top = Math.Min(res.WordRect.Top, res.Rect.Top), bottom = Math.Max(res.WordRect.Bottom, res.Rect.Bottom);
            if (Math.Abs(res.WordRect.Top - res.Rect.Top) > res.WordRect.Height) { top = res.WordRect.Top; bottom = res.WordRect.Bottom; }
            int w = res.WordRect.Width - 3, h = bottom - top;   // leave out the caret at the right edge
            if (w <= 0 || h < 6 || h > 300 || w > 2000) return;
            try
            {
                using (var bmp = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(res.WordRect.Left, top, 0, 0, bmp.Size);
                    if (Trace.On) try { bmp.Save(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pt-strip.png")); } catch { }
                    var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
                    var px = new int[w * h];
                    for (int y = 0; y < h; y++) Marshal.Copy(data.Scan0 + y * data.Stride, px, y * w, w);
                    bmp.UnlockBits(data);

                    // Background: the most common color along the top and bottom rows.
                    var counts = new System.Collections.Generic.Dictionary<int, int>();
                    for (int x = 0; x < w; x++)
                        foreach (int c in new[] { px[x], px[(h - 1) * w + x] })
                        {
                            int n;
                            counts.TryGetValue(c & 0xFFFFFF, out n);
                            counts[c & 0xFFFFFF] = n + 1;
                        }
                    int bg = counts.OrderByDescending(kv => kv.Value).First().Key;
                    double bgLum = Lum(bg);

                    // For each pixel column: the highest and lowest "ink" pixel. ClearType draws thin strokes
                    // (especially Thai/Lao) as blue/orange fringes, so colored pixels count; only clearly red
                    // ones (spell-check squiggles) are skipped.
                    var bottoms = new System.Collections.Generic.List<int>();
                    var tops = new System.Collections.Generic.List<int>();
                    for (int x = 0; x < w; x++)
                    {
                        int low = -1, high = -1;
                        for (int y = 0; y < h; y++)
                        {
                            int c = px[y * w + x];
                            int r = (c >> 16) & 255, gg = (c >> 8) & 255, b = c & 255;
                            bool squiggleRed = r - Math.Max(gg, b) > 90;
                            if (Math.Abs(Lum(c) - bgLum) > 60 && !squiggleRed)
                            {
                                low = y;
                                if (high < 0) high = y;
                            }
                        }
                        if (low >= 0) { bottoms.Add(low); tops.Add(high); }
                    }
                    if (bottoms.Count < 3) return;

                    // The text color: the solid cores of the strokes, i.e. the pixels that differ most from the
                    // background (averaged, so one odd ClearType pixel doesn't decide it).
                    double most = 0;
                    foreach (int c in px) if (Math.Abs(Lum(c) - bgLum) > most) most = Math.Abs(Lum(c) - bgLum);
                    long sr = 0, sg = 0, sb = 0, cnt = 0;
                    foreach (int c in px)
                        if (Math.Abs(Lum(c) - bgLum) >= most - 12)
                        {
                            int r = (c >> 16) & 255, gg = (c >> 8) & 255, b = c & 255;
                            if (r - Math.Max(gg, b) > 90) continue;
                            sr += r; sg += gg; sb += b; cnt++;
                        }
                    if (cnt > 0 && most > 60)
                    {
                        res.InkColor = (int)(sr / cnt) << 16 | (int)(sg / cnt) << 8 | (int)(sb / cnt);
                        res.BackColor = bg;
                    }

                    // Letters that hang below the line (g, p, y, Thai ุ ู ...) end lower than the baseline. If the
                    // word has some, ignore the deepest columns and use where the other letters end.
                    string word = res.TextBefore.Substring(res.TextBefore.Length - res.WordLength);
                    bool hasTails = word.Any(IsTail);
                    bool allTails = word.All(c => IsTail(c) || !char.IsLetter(c));
                    int deepest = bottoms.Max();
                    var pool = hasTails && !allTails
                        ? bottoms.Where(b => b < deepest - Math.Max(2, h * 0.12)).ToList()
                        : bottoms;
                    if (pool.Count < 2) pool = bottoms;

                    // Most columns of a regular letter end right on the baseline (±1 px of anti-aliasing):
                    // take the most common bottom, preferring the deeper one on ties.
                    int best = -1, bestCount = -1;
                    foreach (int b in pool.Distinct())
                    {
                        int n = pool.Count(v => Math.Abs(v - b) <= 1);
                        if (n > bestCount || (n == bestCount && b > best)) { best = b; bestCount = n; }
                    }
                    int baseline = pool.Where(v => Math.Abs(v - best) <= 1).Max();
                    if (allTails) baseline = deepest - (int)Math.Round(h * 0.2); // only tails: estimate
                    if (baseline > 0) res.BaselineY = top + baseline + 1;

                    // Body height: where the short letters (a, e, o... / most Thai-Lao consonants) start. Tall
                    // letters (b, d, l, capitals, i's dot / marks above) start higher, so if the word has some,
                    // ignore the highest columns, then take the most common top.
                    char kind = word.Any(c => c >= '຀' && c <= '໿') ? 'ກ' : word.Any(c => c >= '฀' && c <= '๿') ? 'ก' : 'x';
                    bool hasShort = word.Any(c => IsShort(c, kind));
                    if (hasShort && baseline > 0)
                    {
                        // g p q y hang below but start at body height like a, o: they aren't tall.
                        bool hasTall = word.Any(c => char.IsLetter(c) && !IsShort(c, kind) && !(kind == 'x' && "gpqy".IndexOf(c) >= 0) || IsMarkAbove(c));
                        int highest = tops.Min();
                        var tpool = hasTall ? tops.Where(t => t > highest + Math.Max(2, h * 0.1)).ToList() : tops;
                        tpool = tpool.Where(t => t < baseline - 1).ToList();
                        if (tpool.Count >= 2)
                        {
                            int bt = -1, bc = -1;
                            foreach (int t in tpool.Distinct())
                            {
                                int n = tpool.Count(v => Math.Abs(v - t) <= 1);
                                if (n > bc || (n == bc && t < bt)) { bt = t; bc = n; }
                            }
                            int xTop = tpool.Where(v => Math.Abs(v - bt) <= 1).Min();
                            if (baseline - xTop >= 3) { res.BodyHeight = baseline - xTop + 1; res.BodyRef = kind; }
                        }
                    }
                    if (baseline > 0 && res.BodyHeight >= 5 && most > 60)
                        res.StrokePx = StrokeWidth(px, w, baseline - res.BodyHeight * 7 / 10, baseline - res.BodyHeight * 3 / 10, c => Math.Abs(Lum(c) - bgLum) / most);
                }
            }
            catch { }
        }

        /// <summary>
        /// How thick strokes are: across each pixel row in the middle of the short letters, the width of every ink
        /// run (anti-aliased edge pixels count partly). The median run is a vertical stem's width. Shared with the
        /// ghost text, which measures its own letters the same way.
        /// </summary>
        public static double StrokeWidth(int[] px, int w, int y0, int y1, Func<int, double> ink)
        {
            var runs = new System.Collections.Generic.List<double>();
            int h = px.Length / w;
            for (int y = Math.Max(0, y0); y <= Math.Min(h - 1, y1); y++)
            {
                double run = 0;
                for (int x = 0; x <= w; x++)
                {
                    double a = x < w ? Math.Max(0, Math.Min(1, ink(px[y * w + x]))) : 0;
                    if (a > 0.08) run += a;
                    else if (run > 0) { if (run >= 0.5) runs.Add(run); run = 0; }
                }
            }
            if (runs.Count < 3) return 0;
            runs.Sort();
            // The lower quarter: upright stems (n, m, u, o sides) are the thinnest runs; crossbars and curves
            // (the bar of an "e", the top of an "s") show up as much longer runs and would make text look bold.
            return runs[runs.Count / 4];
        }

        /// <summary>Letters that are exactly "body" height: no ascender, no descender, no mark above.</summary>
        static bool IsShort(char c, char kind)
        {
            if (kind == 'x') return "acemnorsuvwxz".IndexOf(c) >= 0;
            if (kind == 'ก') return c >= 'ก' && c <= 'ฮ' && "ปฝฟฬญฎฏฐฤฦ".IndexOf(c) < 0;   // Thai consonants without tails
            return c >= 'ກ' && c <= 'ຮ' && "ປຝຟ".IndexOf(c) < 0;                         // Lao consonants without tails
        }

        /// <summary>Vowels and tone marks written above the letter (Thai/Lao).</summary>
        static bool IsMarkAbove(char c)
        {
            return (c >= '็' && c <= '๎') || c == 'ั' || (c >= 'ิ' && c <= 'ื')
                || (c >= '່' && c <= 'ໍ') || c == 'ັ' || (c >= 'ິ' && c <= 'ື') || c == 'ົ';
        }

        /// <summary>Letters with a part below the baseline (Latin descenders, Thai/Lao below-marks and tails).</summary>
        static bool IsTail(char c)
        {
            return "gjpqyQ,;".IndexOf(c) >= 0
                || c == 'ญ' || c == 'ฎ' || c == 'ฏ' || c == 'ฐ'      // ญ ฎ ฏ ฐ
                || c == 'ุ' || c == 'ู' || c == 'ฺ'                        // ุ ู ฺ
                || c == 'ຸ' || c == 'ູ' || c == 'ຼ';                       // ຸ ູ ຼ
        }

        static double Lum(int c)
        {
            return 0.299 * ((c >> 16) & 255) + 0.587 * ((c >> 8) & 255) + 0.114 * (c & 255);
        }

        /// <summary>
        /// Some apps report an empty box's grey hint ("Aa" in Messenger, "Message #general", "Search") as its text.
        /// It is the box's name or help text, or the box says its value is empty.
        /// </summary>
        static bool IsHint(AutomationElement el, string text)
        {
            try
            {
                string t = (text ?? "").Trim();
                if (t.Length == 0 || t.Length > 40) return false; // hints are short
                object vp;
                if (el.TryGetCurrentPattern(ValuePattern.Pattern, out vp) && string.IsNullOrEmpty(((ValuePattern)vp).Current.Value)) return true;
                string name = (el.Current.Name ?? "").Trim(), help = (el.Current.HelpText ?? "").Trim();
                return (name.Length > 0 && string.Equals(t, name, StringComparison.OrdinalIgnoreCase))
                    || (help.Length > 0 && string.Equals(t, help, StringComparison.OrdinalIgnoreCase));
            }
            catch { return false; }
        }

        /// <summary>Everything in the text box itself, or null when the app's answer doesn't even contain the caret.</summary>
        static TextPatternRange BoxRange(TextPattern pattern, TextPatternRange caret)
        {
            try
            {
                var all = pattern.DocumentRange;
                return caret.CompareEndpoints(TextPatternRangeEndpoint.Start, all, TextPatternRangeEndpoint.Start) >= 0
                    && caret.CompareEndpoints(TextPatternRangeEndpoint.End, all, TextPatternRangeEndpoint.End) <= 0 ? all : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// From UI Automation: the text before the caret (so we can resync if we missed keys), the screen box
        /// of the word being typed, and its font (so ghost text can match).
        /// </summary>
        static void ReadText(AutomationElement el, CaretResult res)
        {
            try
            {
                object pat;
                if (!el.TryGetCurrentPattern(TextPattern.Pattern, out pat)) return;
                var sel = ((TextPattern)pat).GetSelection();
                if (sel.Length == 0) return;
                var caretRange = sel[0];
                // With text selected, typing replaces it: just note what's selected and where.
                if (caretRange.CompareEndpoints(TextPatternRangeEndpoint.Start, caretRange, TextPatternRangeEndpoint.End) != 0)
                {
                    res.Selected = (caretRange.GetText(4000) ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\u00A0', ' ');
                    if (IsHint(el, res.Selected)) { res.Selected = null; return; }
                    var boxes = caretRange.GetBoundingRectangles();
                    if (boxes.Length > 0)
                        res.SelectionRect = new RECT { Left = (int)boxes[0].Left, Top = (int)boxes[0].Top, Right = (int)boxes[0].Right, Bottom = (int)boxes[0].Bottom };
                    return;
                }

                var before = caretRange.Clone();
                before.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -120);
                // Chat boxes inside a page (Codex, Claude): the range walks out of the box into the page around it, so
                // an empty box seemed to say "... Latest response" and "ok" became "responseok". Stop at the box's edges.
                var box = BoxRange((TextPattern)pat, caretRange);
                if (box != null && before.CompareEndpoints(TextPatternRangeEndpoint.Start, box, TextPatternRangeEndpoint.Start) < 0)
                    before.MoveEndpointByRange(TextPatternRangeEndpoint.Start, box, TextPatternRangeEndpoint.Start);
                string text = before.GetText(240);
                if (text == null) return;
                // Browsers report a trailing space as a non-breaking one.
                res.TextBefore = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace(' ', ' ');

                var after = caretRange.Clone();
                after.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, 40);
                if (box != null && after.CompareEndpoints(TextPatternRangeEndpoint.End, box, TextPatternRangeEndpoint.End) > 0)
                    after.MoveEndpointByRange(TextPatternRangeEndpoint.End, box, TextPatternRangeEndpoint.End);
                res.TextAfter = (after.GetText(40) ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
                if (IsHint(el, res.TextBefore + res.TextAfter)) { res.TextBefore = ""; res.TextAfter = ""; return; }

                int n = 0;
                while (n < text.Length && n < 40 && TextBuffer.IsWordChar(text[text.Length - 1 - n])) n++;
                var word = caretRange.Clone();
                word.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -Math.Max(1, n));
                if (n > 0)
                {
                    var rects = word.GetBoundingRectangles();
                    if (rects.Length > 0)
                    {
                        double l = rects.Min(x => x.Left), t = rects.Min(x => x.Top), r = rects.Max(x => x.Right), b = rects.Max(x => x.Bottom);
                        // One line only: a word wrapped across lines would give a useless box.
                        if (b - t < 3 * rects[rects.Length - 1].Height && r > l)
                        {
                            var last = rects[rects.Length - 1];
                            res.WordRect = new RECT { Left = (int)l, Top = (int)last.Top, Right = (int)last.Right, Bottom = (int)last.Bottom };
                            res.WordLength = n;
                        }
                    }
                }

                object size = word.GetAttributeValue(TextPattern.FontSizeAttribute);
                if (size is double) res.FontSizePt = (double)size;
                object name = word.GetAttributeValue(TextPattern.FontNameAttribute);
                if (name is string) res.FontName = (string)name;
                object weight = word.GetAttributeValue(TextPattern.FontWeightAttribute);
                if (weight is int) res.FontWeight = (int)weight;
                object italic = word.GetAttributeValue(TextPattern.IsItalicAttribute);
                if (italic is bool) res.Italic = (bool)italic;

                // The letters just before the caret, for GlyphAtlas: where each one is on screen, in order, so each
                // letter's spacing is measured from its start to the next letter's start. (The box an app reports
                // around one letter is padded by about a pixel, which made copied letters spread out.) Only while
                // some letter here still needs looking at; once all are learned we stop asking.
                if (text.Length > 0 && text[text.Length - 1] != '\n' && text[text.Length - 1] != '\r')
                {
                    var prev = caretRange.Clone();
                    prev.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
                    var pb = prev.GetText(2) == text[text.Length - 1].ToString() ? prev.GetBoundingRectangles() : new System.Windows.Rect[0];
                    if (pb.Length == 1) { res.PrevChar = text[text.Length - 1]; res.PrevBox = pb[0]; }
                }

                int span = 0;
                bool needed = false;
                while (span < Math.Min(14, text.Length))
                {
                    char c = text[text.Length - 1 - span];
                    if (c == '\n' || c == '\r') break; // only this line
                    if (GlyphAtlas.Collectable(c) && GlyphAtlas.NeedsLook(res.App, c)) needed = true;
                    span++;
                }
                if (needed)
                    for (int d = span; d >= 1; d--)
                    {
                        char c = text[text.Length - d];
                        var one = caretRange.Clone();
                        one.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -d);
                        one.MoveEndpointByUnit(TextPatternRangeEndpoint.End, TextUnit.Character, -(d - 1));
                        var boxes = one.GetText(2) == c.ToString() ? one.GetBoundingRectangles() : new System.Windows.Rect[0];
                        // A gap in the sequence (the app counts characters differently here) breaks the chain.
                        res.CharBoxes.Add(new System.Collections.Generic.KeyValuePair<char, System.Windows.Rect>(c, boxes.Length == 1 ? boxes[0] : System.Windows.Rect.Empty));
                    }
            }
            catch { }
        }

        static bool TryMsaa(IntPtr hwnd, out RECT rect)
        {
            rect = new RECT();
            try
            {
                Guid iid = IID_IAccessible;
                Accessibility.IAccessible acc;
                if (AccessibleObjectFromWindow(hwnd, OBJID_CARET, ref iid, out acc) != 0 || acc == null) return false;
                int l, t, w, h;
                acc.accLocation(out l, out t, out w, out h, 0);
                Marshal.ReleaseComObject(acc);
                if (l == 0 && t == 0 && w == 0 && h == 0) return false;
                rect = new RECT { Left = l, Top = t, Right = l + Math.Max(w, 1), Bottom = t + Math.Max(h, 1) };
                return true;
            }
            catch { return false; }
        }

        static bool TryUia(AutomationElement el, out RECT rect)
        {
            rect = new RECT();
            try
            {
                object pat;
                if (!el.TryGetCurrentPattern(TextPattern.Pattern, out pat)) return false;
                var sel = ((TextPattern)pat).GetSelection();
                if (sel.Length == 0) return false;
                var range = sel[0].Clone();
                var rects = range.GetBoundingRectangles();
                if (rects.Length > 0 && rects[0].Height > 0)
                {
                    var r = rects[0];
                    rect = new RECT { Left = (int)r.Left, Top = (int)r.Top, Right = (int)r.Left + 1, Bottom = (int)r.Bottom };
                    return true;
                }
                // An empty selection has no box; measure the character just before the caret instead.
                range.MoveEndpointByUnit(TextPatternRangeEndpoint.Start, TextUnit.Character, -1);
                rects = range.GetBoundingRectangles();
                if (rects.Length == 0 || rects[rects.Length - 1].Height <= 0) return false;
                var last = rects[rects.Length - 1];
                rect = new RECT { Left = (int)last.Right, Top = (int)last.Top, Right = (int)last.Right + 1, Bottom = (int)last.Bottom };
                return true;
            }
            catch { return false; }
        }

        /// <summary>The editable text box holding the page's caret (not a selection of page text), or null.</summary>
        static AutomationElement EditAtCaret(AutomationElement page)
        {
            try
            {
                object pat;
                if (!page.TryGetCurrentPattern(TextPattern.Pattern, out pat)) return null;
                var sel = ((TextPattern)pat).GetSelection();
                if (sel.Length != 1) return null;
                var range = sel[0];
                if (range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) != 0) return null;
                var el = range.GetEnclosingElement();
                for (int up = 0; el != null && up < 4; up++)
                {
                    var cur = el.Current;
                    if (cur.ControlType == ControlType.Edit)
                    {
                        object vp;
                        bool ro = el.TryGetCurrentPattern(ValuePattern.Pattern, out vp) && ((ValuePattern)vp).Current.IsReadOnly;
                        return ro ? null : el;
                    }
                    if (cur.ControlType == ControlType.Document) return null;
                    el = TreeWalker.RawViewWalker.GetParent(el);
                }
            }
            catch { }
            return null;
        }

        /// <summary>A one-line text box you're typing in (not a whole page or a big editor): its left edge, full height.</summary>
        static bool TryBox(AutomationElement el, out RECT rect)
        {
            rect = new RECT();
            try
            {
                var cur = el.Current;
                if (cur.ControlType != ControlType.Edit || !cur.HasKeyboardFocus) return false;
                var b = cur.BoundingRectangle;
                if (b.IsEmpty || b.Width < 40 || b.Height < 12 || b.Height > 80) return false;
                rect = new RECT { Left = (int)b.Left + 4, Top = (int)b.Top, Right = (int)b.Left + 5, Bottom = (int)b.Bottom };
                return true;
            }
            catch { return false; }
        }

        // What you can't type into, whatever caret the app reports.
        static readonly ControlType[] NotText =
        {
            ControlType.Button, ControlType.SplitButton, ControlType.CheckBox, ControlType.RadioButton, ControlType.Hyperlink,
            ControlType.List, ControlType.ListItem, ControlType.Tree, ControlType.TreeItem, ControlType.DataGrid, ControlType.DataItem,
            ControlType.Table, ControlType.Menu, ControlType.MenuItem, ControlType.MenuBar, ControlType.Tab, ControlType.TabItem,
            ControlType.Image, ControlType.Slider, ControlType.ScrollBar, ControlType.TitleBar, ControlType.ToolBar, ControlType.StatusBar,
            ControlType.Header, ControlType.HeaderItem, ControlType.ProgressBar,
        };

        /// <summary>
        /// The focused thing is clearly not a place to type: a button, list, menu…, or a page/document you can only
        /// read (a web page with nothing clicked: no editable value and no real text cursor).
        /// </summary>
        static bool NotATextBox(AutomationElement el, bool win32Caret)
        {
            try
            {
                var type = el.Current.ControlType;
                // A spreadsheet cell you're typing in (Excel) is a table cell with a real text cursor.
                if (win32Caret && (type == ControlType.DataItem || type == ControlType.DataGrid || type == ControlType.Table)) return false;
                if (Array.IndexOf(NotText, type) >= 0) return true;
                if (type == ControlType.Document && !win32Caret)
                {
                    object vp;
                    return !el.TryGetCurrentPattern(ValuePattern.Pattern, out vp) || ((ValuePattern)vp).Current.IsReadOnly;
                }
                return false;
            }
            catch { return false; }
        }

        /// <summary>
        /// Does the box show a suggestion list of its own? A box with a dropdown that is open (Windows reports it as
        /// expanded), or a browser's address bar (its list opens as you type).
        /// </summary>
        static bool HasOwnList(AutomationElement el)
        {
            try
            {
                object p;
                if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p))
                {
                    var state = ((ExpandCollapsePattern)p).Current.ExpandCollapseState;
                    if (state == ExpandCollapseState.Expanded || state == ExpandCollapseState.PartiallyExpanded) return true;
                }
                if (el.Current.ControlType == ControlType.ComboBox) return true;
                string name = el.Current.Name ?? "";
                return name.IndexOf("Address and search bar", StringComparison.OrdinalIgnoreCase) >= 0
                    || name.IndexOf("Search or enter address", StringComparison.OrdinalIgnoreCase) >= 0   // Firefox
                    || name.IndexOf("Address bar", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch { return false; }
        }

        static CaretResult MouseFallback(CaretResult res)
        {
            POINT p;
            GetCursorPos(out p);
            res.Rect = new RECT { Left = p.X, Top = p.Y, Right = p.X + 1, Bottom = p.Y + 20 };
            res.Exact = false;
            return res;
        }
    }
}
