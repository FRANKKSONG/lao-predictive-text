using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>
    /// See-through, click-through window over Word's page that draws wavy underlines under the issues (red = mistake,
    /// blue = suggestion). It belongs to Word's window, so it stays with Word and never covers other apps.
    /// </summary>
    public sealed class Overlay : Form
    {
        public sealed class Mark { public Rectangle Rect; public bool Style; public Issue Issue; }

        public List<Mark> Marks = new List<Mark>();
        public IntPtr Owner;
        Rectangle area;
        static readonly Color Key = Color.FromArgb(255, 0, 255);

        public Overlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Key;
            TransparencyKey = Key;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void ShowMarks(Rectangle pageArea, List<Mark> marks, IntPtr owner)
        {
            Marks = marks;
            area = pageArea;
            if (owner != Owner) { Owner = owner; Native.SetOwner(Handle, owner); }
            if (marks.Count == 0) { HideOverlay(); return; }
            Bounds = pageArea;
            if (!Visible) { Native.ShowNoActivate(Handle); Visible = true; }
            Invalidate();
        }

        public void HideOverlay()
        {
            Marks = new List<Mark>();
            if (Visible) Visible = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var red = new Pen(Color.FromArgb(220, 60, 50), 1.6f))
            using (var blue = new Pen(Color.FromArgb(60, 120, 220), 1.6f))
                foreach (var m in Marks)
                {
                    var r = new Rectangle(m.Rect.X - area.X, m.Rect.Y - area.Y, m.Rect.Width, m.Rect.Height);
                    int y = r.Bottom - 2;
                    var pts = new List<PointF>();
                    for (float x = r.Left; x <= r.Right; x += 2f) pts.Add(new PointF(x, y + ((int)((x - r.Left) / 2) % 2 == 0 ? 0 : 2)));
                    if (pts.Count >= 2) e.Graphics.DrawLines(m.Style ? blue : red, pts.ToArray());
                }
        }
    }

    /// <summary>The small card under an underline: the fix (click to apply), why, the book page, and Ignore.</summary>
    public sealed class Card : Form
    {
        public Action<Issue> FixClicked, IgnoreClicked;
        Issue issue;
        readonly Button fix = new Button();
        readonly Button ignore = new Button();
        readonly Label why = new Label();
        static readonly Font LaoFont = new Font("Leelawadee UI", 10f);

        public Card()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.White;
            Padding = new Padding(10);
            Size = new Size(300, 118);
            why.Font = LaoFont;
            why.ForeColor = Color.FromArgb(60, 60, 60);
            why.SetBounds(10, 50, 280, 40);
            fix.Font = new Font("Leelawadee UI", 11f, FontStyle.Bold);
            fix.FlatStyle = FlatStyle.Flat;
            fix.FlatAppearance.BorderSize = 0;
            fix.BackColor = Color.FromArgb(184, 155, 94); // brass
            fix.ForeColor = Color.FromArgb(31, 29, 25);
            fix.SetBounds(10, 10, 190, 34);
            fix.Click += delegate { if (issue != null) FixClicked?.Invoke(issue); };
            ignore.Font = LaoFont;
            ignore.FlatStyle = FlatStyle.Flat;
            ignore.FlatAppearance.BorderColor = Color.FromArgb(200, 200, 200);
            ignore.Text = "ບໍ່ສົນໃຈ";
            ignore.SetBounds(206, 10, 84, 34);
            ignore.Click += delegate { if (issue != null) IgnoreClicked?.Invoke(issue); };
            Controls.Add(fix);
            Controls.Add(ignore);
            Controls.Add(why);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_TOOLWINDOW;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var p = new Pen(Color.FromArgb(210, 210, 210))) e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        public void ShowFor(Issue i, Rectangle under, IntPtr owner)
        {
            issue = i;
            fix.Text = i.Fix == " " ? "ໃສ່ຍະຫວ່າງ" : string.IsNullOrEmpty(i.Fix) ? "ລົບ “" + i.Original + "”" : i.Fix;
            why.Text = i.Lao + (string.IsNullOrEmpty(i.Page) ? "" : "  ·  ປຶ້ມໄວຍາກອນ ໜ້າ " + i.Page);
            var screen = Screen.FromRectangle(under).WorkingArea;
            int x = Math.Max(screen.Left, Math.Min(under.Left, screen.Right - Width));
            int y = under.Bottom + 6;
            if (y + Height > screen.Bottom) y = under.Top - Height - 6;
            Location = new Point(x, y);
            Native.SetOwner(Handle, owner);
            if (!Visible) { Native.ShowNoActivate(Handle); Visible = true; }
            Invalidate();
        }

        public void HideCard()
        {
            issue = null;
            if (Visible) Visible = false;
        }
    }

    static class Native
    {
        public const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80;

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc proc, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")] static extern IntPtr SetWindowLongPtr64(IntPtr h, int i, IntPtr v);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")] static extern int SetWindowLong32(IntPtr h, int i, int v);

        /// <summary>Word's page area (the _WwG window) inside its window, or Zero.</summary>
        public static IntPtr DocumentPane(IntPtr wordWindow)
        {
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(wordWindow, (h, l) =>
            {
                var sb = new System.Text.StringBuilder(32);
                GetClassName(h, sb, 32);
                if (sb.ToString() == "_WwG" && IsWindowVisible(h)) { found = h; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static Rectangle ScreenRect(IntPtr h)
        {
            RECT r;
            GetWindowRect(h, out r);
            return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }

        public static IntPtr TopWindow(IntPtr h) { return GetAncestor(h, 2); }

        /// <summary>Is the app this window belongs to in front (not another app over it)?</summary>
        public static bool IsForeground(IntPtr h) { return GetAncestor(GetForegroundWindow(), 2) == TopWindow(h); }

        public static void SetOwner(IntPtr window, IntPtr owner)
        {
            if (IntPtr.Size == 8) SetWindowLongPtr64(window, -8, owner); else SetWindowLong32(window, -8, owner.ToInt32());
        }

        public static void ShowNoActivate(IntPtr h) { ShowWindow(h, 8); } // SW_SHOWNA
    }
}
