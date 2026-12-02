using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using static PredictiveText.Native;

namespace PredictiveText
{
    internal sealed class KeyInfo
    {
        public int Vk;
        public string Text;      // characters this key produces, or null
        public bool Shortcut;    // Ctrl/Alt/Win combo (not AltGr text)
        public bool Ctrl;
        public bool RemovedTyped; // Backspace/Delete that only removed a typed-in (selected) suggestion
    }

    /// <summary>
    /// Global keyboard/mouse/focus hooks on their own thread so a busy UI thread can never
    /// make Windows drop the hook. The only logic here is the suggestion-bar key handling,
    /// because whether to swallow a key has to be decided before the hook returns.
    /// </summary>
    internal sealed class InputHooks
    {
        /// <summary>You're holding Shift on the keyboard right now (our own injected Shift doesn't count).</summary>
        public static volatile bool PhysicalShift;
        /// <summary>Our own Shift (selecting a typed-in word, Shift+Enter) is down right now.</summary>
        public static volatile bool OurShift;
        /// <summary>Tags one of your keys we held back and sent again (handled like your own typing).</summary>
        public static readonly UIntPtr Replay = new UIntPtr(0x50544559);
        public static readonly UIntPtr Magic = new UIntPtr(0x50544558); // tags input we inject ourselves

        public Action<KeyInfo> KeyTyped;
        public Action MouseDown;
        /// <summary>The last left click made a selection itself: a drag, or a double/triple click.</summary>
        public bool LastClickSelects;
        /// <summary>Where the last left click was let go (screen pixels).</summary>
        public POINT LastClickPt;
        /// <summary>The mouse wheel turned outside our bar while it showed: the text under it moves.</summary>
        public Action Scrolled;
        POINT downPt;
        uint downTime, prevDownTime;
        POINT prevDownPt;
        [DllImport("user32.dll")] static extern uint GetDoubleClickTime();
        public Action LeftClick;  // a left click (or drag) in some app ended, not on our bar: the caret may sit on a word, or text is selected
        public Action FocusChanged;
        public Action SelectionChanged;
        public Action<int> Accept;
        public Action AcceptGhost;
        public Action Escape;
        public Action KeepTyped;                  // the accept key on a typed-in suggestion: keep it
        public Action<KeyInfo> RemoveTypedThen;   // take the typed-in suggestion out, then do this key (null = just remove)
        public Action<int> RemoveTypedThenClick;  // take it out, then repeat the click (mouse message)

        // Written by the UI thread.
        public volatile bool Enabled = true;
        public volatile bool PopupShown;
        public volatile bool BarBelow = true;   // Down enters a bar below the text, Up a bar above it
        public volatile bool GhostShown;
        public volatile bool TypedShown;          // a completion is typed into the app and selected
        public volatile string AcceptKey = "RightDown"; // see Settings.AcceptKey
        public volatile int Count;
        public Func<POINT, bool> IsOverPopup = delegate { return false; };

        // Owned by the hook thread, read by the UI thread.
        public volatile bool Selecting;
        public volatile int Selected;

        readonly Dispatcher ui;
        readonly HashSet<int> swallowUp = new HashSet<int>();
        readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        HookProc kbProc, msProc;
        WinEventProc winProc;
        Thread thread;
        uint threadId;

        public InputHooks(Dispatcher ui) { this.ui = ui; }

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "InputHooks" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
        }

        public void Stop()
        {
            if (threadId != 0) PostThreadMessage(threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
        }

        void Run()
        {
            threadId = GetCurrentThreadId();
            kbProc = KeyboardProc;
            msProc = MouseProc;
            winProc = WinEvent;
            IntPtr mod = GetModuleHandle(null);
            IntPtr kb = SetWindowsHookEx(WH_KEYBOARD_LL, kbProc, mod, 0);
            IntPtr ms = SetWindowsHookEx(WH_MOUSE_LL, msProc, mod, 0);
            IntPtr fg = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, winProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            IntPtr fo = SetWinEventHook(EVENT_OBJECT_FOCUS, EVENT_OBJECT_FOCUS, IntPtr.Zero, winProc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
            ready.Set();

            MSG msg;
            while (GetMessage(out msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }

            UnhookWindowsHookEx(kb);
            UnhookWindowsHookEx(ms);
            UnhookWinEvent(fg);
            UnhookWinEvent(fo);
        }

        void Post(Action a) { ui.BeginInvoke(a); }

        IntPtr Swallow(int vk)
        {
            swallowUp.Add(vk);
            return new IntPtr(1);
        }

        static bool IsModifier(int vk)
        {
            return vk == VK_SHIFT || vk == VK_LSHIFT || vk == VK_RSHIFT || vk == VK_CONTROL || vk == VK_LCONTROL
                || vk == VK_RCONTROL || vk == VK_MENU || vk == VK_LMENU || vk == VK_RMENU || vk == VK_LWIN
                || vk == VK_RWIN || vk == VK_CAPITAL;
        }

        IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode < 0) return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if (k.dwExtraInfo != Magic && (k.vkCode == VK_SHIFT || k.vkCode == VK_LSHIFT || k.vkCode == VK_RSHIFT))
            {
                int m = wParam.ToInt32();
                PhysicalShift = m == WM_KEYDOWN || m == WM_SYSKEYDOWN; // your own Shift key, not ours
            }
            if (k.dwExtraInfo == Magic)
            {
                if (k.vkCode == VK_SHIFT || k.vkCode == VK_LSHIFT || k.vkCode == VK_RSHIFT)
                {
                    int m = wParam.ToInt32();
                    OurShift = m == WM_KEYDOWN || m == WM_SYSKEYDOWN;
                }
                return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
            }

            int msg = wParam.ToInt32();
            int vk = (int)k.vkCode;
            bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool replayed = k.dwExtraInfo == Replay;
            if (replayed && !down) return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
            // One of your letters arrived while OUR Shift was down (selecting a typed-in word): it would come out
            // as a capital ("theRe"). Hold it back, let go of Shift, then send it again as you typed it.
            if (!replayed && down && !IsModifier(vk) && !PhysicalShift && (OurShift || IsDown(VK_SHIFT)))
            {
                uint scan = k.scanCode;
                bool extended = (k.flags & 1) != 0;
                Trace.Log("key " + vk + " came while our Shift was down: sent again after it");
                Post(delegate { Keyboard.Replay(vk, scan, extended); });
                return new IntPtr(1);
            }
            if (down) Trace.Log("hook got vk=" + vk);
            if (!down)
            {
                if (swallowUp.Remove(vk)) return new IntPtr(1);
                return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
            }
            if (!Enabled || IsModifier(vk)) return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

            bool ctrl = IsDown(VK_CONTROL), alt = IsDown(VK_MENU), shift = IsDown(VK_SHIFT);
            bool win = IsDown(VK_LWIN) || IsDown(VK_RWIN);
            bool plain = !ctrl && !alt && !win && !shift;
            // Like the Windows built-in bar: the arrow pointing at the bar enters it, Left/Right pick,
            // Space/Enter insert, the opposite arrow (or Esc) goes back to the text.
            int enterKey = BarBelow ? VK_DOWN : VK_UP;
            int exitKey = BarBelow ? VK_UP : VK_DOWN;

            // The key you chose to finish an inline (grey) word. Down only counts when the bar is above the text,
            // since Down enters a bar below it.
            bool isAccept;
            switch (AcceptKey)
            {
                case "ShiftRight": isAccept = shift && !ctrl && !alt && !win && vk == VK_RIGHT; break;
                case "Right": isAccept = plain && vk == VK_RIGHT; break;
                case "Tab": isAccept = plain && vk == VK_TAB; break;
                default: isAccept = plain && (vk == VK_RIGHT || (vk == VK_DOWN && !BarBelow)); break;
            }
            if (Selecting)
            {
                if (plain)
                {
                    if (vk == enterKey) return Swallow(vk);
                    if (vk == exitKey)
                    {
                        Selecting = false;
                        Post(SelectionChanged);
                        return Swallow(vk);
                    }
                    switch (vk)
                    {
                        case VK_LEFT:
                            Selected = Math.Max(0, Selected - 1);
                            Post(SelectionChanged);
                            return Swallow(vk);
                        case VK_RIGHT:
                            Selected = Math.Min(Count - 1, Selected + 1);
                            Post(SelectionChanged);
                            return Swallow(vk);
                        case VK_SPACE:
                        case VK_RETURN:
                            Selecting = false;
                            int idx = Selected;
                            Post(delegate { Accept(idx); });
                            return Swallow(vk);
                        case VK_ESCAPE:
                            Selecting = false;
                            Post(Escape);
                            return Swallow(vk);
                    }
                }
                Selecting = false;
                Post(SelectionChanged);
            }
            else if (PopupShown && Count > 0 && plain && vk == enterKey)
            {
                Selecting = true;
                Selected = 0;
                Post(SelectionChanged);
                return Swallow(vk);
            }
            else if (GhostShown && isAccept)
            {
                GhostShown = false;
                Post(AcceptGhost);
                return Swallow(vk);
            }
            else if (TypedShown && !(PopupShown && Count > 0 && plain && vk == enterKey))
            {
                // A completion sits in the app, selected. Keys that naturally replace or keep a selection pass
                // through; anything that would leave it behind (moving the caret, Enter sending a message,
                // shortcuts) first has it taken out, so it never becomes text by accident.
                bool shortcutKey = ctrl || alt || win;
                if (isAccept)
                {
                    // Keep the word by typing it over its own selection (caret ends right after it in every
                    // app, unlike letting the key move the caret or extend the selection).
                    TypedShown = false;
                    Post(KeepTyped);
                    return Swallow(vk);
                }
                if (!shortcutKey && (vk == VK_BACK || vk == VK_DELETE))
                {
                    TypedShown = false; // the app deletes just the selection
                    var removed = new KeyInfo { Vk = vk, RemovedTyped = true };
                    Post(delegate { KeyTyped(removed); });
                    return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                }
                bool moves = vk == VK_LEFT || vk == VK_RIGHT || vk == VK_UP || vk == VK_DOWN || vk == VK_HOME || vk == VK_END
                          || vk == VK_PRIOR || vk == VK_NEXT || vk == VK_TAB || vk == VK_RETURN || vk == VK_ESCAPE;
                if (moves || shortcutKey)
                {
                    TypedShown = false;
                    var then = vk == VK_ESCAPE && plain ? null : new KeyInfo { Vk = vk, Ctrl = ctrl, Shortcut = shortcutKey };
                    Post(delegate { RemoveTypedThen(then); });
                    return Swallow(vk);
                }
                TypedShown = false; // a typed character replaces the selection, as in any editor
            }

            var info = new KeyInfo { Vk = vk, Ctrl = ctrl };
            if (vk == VK_PACKET)
                info.Text = ((char)k.scanCode).ToString();
            else if (win || (ctrl != alt))
                info.Shortcut = true;
            else
            {
                info.Text = Translate(k);
                if (ctrl && alt && (info.Text == null || char.IsControl(info.Text[0]))) info.Shortcut = true; // not AltGr
            }
            Post(delegate { KeyTyped(info); });
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        static readonly int[] StateKeys = { VK_SHIFT, VK_LSHIFT, VK_RSHIFT, VK_CONTROL, VK_LCONTROL, VK_RCONTROL, VK_MENU, VK_LMENU, VK_RMENU };

        static string Translate(KBDLLHOOKSTRUCT k)
        {
            var state = new byte[256];
            foreach (int vk in StateKeys) if (IsDown(vk)) state[vk] = 0x80;
            if ((GetKeyState(VK_CAPITAL) & 1) != 0) state[VK_CAPITAL] = 1;
            uint pid;
            // The layout of the part of the app you type in: in some apps (the new Notepad) that runs on another thread
            // than the window, and asking the window gave English while you typed with the Lao keyboard.
            uint tid = GetWindowThreadProcessId(GetForegroundWindow(), out pid);
            var gti = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            if (GetGUIThreadInfo(tid, ref gti) && gti.hwndFocus != IntPtr.Zero)
                tid = GetWindowThreadProcessId(gti.hwndFocus, out pid);
            IntPtr hkl = GetKeyboardLayout(tid);
            var sb = new StringBuilder(8);
            // Flag 4: don't touch the kernel keyboard state, so dead keys keep working in the target app.
            int n = ToUnicodeEx(k.vkCode, k.scanCode, state, sb, sb.Capacity, 4, hkl);
            return n > 0 ? sb.ToString(0, n) : null;
        }

        IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN || msg == WM_XBUTTONDOWN)
                {
                    var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (m.dwExtraInfo == Magic) return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
                    if (TypedShown && !IsOverPopup(m.pt) && (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN))
                    {
                        // Clicking away would leave the typed-in suggestion in the text: hold the click, take the
                        // suggestion out, then replay the click.
                        TypedShown = false;
                        Selecting = false;
                        Post(delegate { RemoveTypedThenClick(msg); });
                        return new IntPtr(1);
                    }
                    if (msg == WM_LBUTTONDOWN)
                    {
                        prevDownPt = downPt; prevDownTime = downTime;
                        downPt = m.pt; downTime = m.time;
                    }
                    if (!IsOverPopup(m.pt))
                    {
                        Selecting = false;
                        Post(MouseDown);
                    }
                }
                // On release: the caret has moved by now, and a drag or double-click has made its selection.
                else if (msg == WM_LBUTTONUP && LeftClick != null)
                {
                    var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (m.dwExtraInfo != Magic && !IsOverPopup(m.pt))
                    {
                        // You selected text yourself (dragged, or double/triple-clicked a word); a plain click that
                        // lands in a box which selects everything by itself (address bars, search boxes) didn't.
                        bool dragged = Math.Abs(m.pt.X - downPt.X) > 4 || Math.Abs(m.pt.Y - downPt.Y) > 4;
                        bool multi = downTime - prevDownTime <= GetDoubleClickTime()
                                     && Math.Abs(downPt.X - prevDownPt.X) <= 4 && Math.Abs(downPt.Y - prevDownPt.Y) <= 4;
                        LastClickSelects = dragged || multi;
                        LastClickPt = m.pt;
                        Post(LeftClick);
                    }
                }
                else if ((msg == 0x020A || msg == 0x020E) && Scrolled != null && (PopupShown || GhostShown) && !TypedShown) // WM_MOUSEWHEEL / WM_MOUSEHWHEEL
                {
                    var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (m.dwExtraInfo != Magic && !IsOverPopup(m.pt)) Post(Scrolled);
                }
            }
            return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
        }

        IntPtr lastFocusHwnd, lastForeground;
        int lastFocusObject, lastFocusChild;

        void WinEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            // Browsers/Electron re-announce focus on the same text box while you type; only a real move counts.
            if (evt == EVENT_SYSTEM_FOREGROUND)
            {
                if (hwnd == lastForeground) return;
                lastForeground = hwnd;
            }
            else
            {
                if (hwnd == lastFocusHwnd && idObject == lastFocusObject && idChild == lastFocusChild) return;
                lastFocusHwnd = hwnd;
                lastFocusObject = idObject;
                lastFocusChild = idChild;
            }
            Selecting = false;
            Post(FocusChanged);
        }
    }
}
