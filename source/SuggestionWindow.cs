using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using static PredictiveText.Native;

namespace PredictiveText
{
    internal enum SuggestionKind { Word, NextWord, Snippet, Fix, Lao, Replace }

    internal sealed class Suggestion
    {
        public SuggestionKind Kind;
        public string Text;      // what's shown (for words: the whole word, cased like you typed it)
        public string Value;     // word, or snippet expansion
        public int PrefixLength; // how much of Text you've already typed
        public bool Complex;     // Thai/Lao: no space after it
        public bool Ai;          // proposed by the on-device AI model
        // Replace: swaps the word at the caret (a Lao word or tone for karaoke, a spelling fix). PrefixLength is
        // then how much text before the caret it replaces; Old is that text when it isn't in the typing buffer
        // (you clicked into the word), After the letters after the caret that go too.
        public string Old;
        public int After;
        public string Spelling;  // the karaoke you typed for it (to learn from your pick)
        public string Swapped;   // the Lao word it replaces, for a tone swap
        public string Prev, Next; // the Lao words around it (a swap there teaches which words go together)
        public bool OverSelection; // typed over the text you selected (a rewrite of it)
        public bool WrongKeyboard; // English typed with the Lao keyboard on: Backspace the Lao letter by letter, type the English
        public bool SpellFix;      // a Lao spelling fix of the words around the caret: nothing to learn from it
        public Speller.Fix FixData; // Fix: the English change(s) this item makes (one mistake, or all of them)
    }

    /// <summary>
    /// Shared setup for our popups: a borderless tool window that never takes focus, with DWM
    /// drawing the blur and the (anti-aliased, native) rounded corners.
    /// </summary>
    internal abstract class OverlayWindow : Window
    {
        protected IntPtr Hwnd;
        public volatile bool IsShown;

        protected OverlayWindow()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            Focusable = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            Left = -32000;
            Top = -32000;
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        }

        protected void CreateHandle(bool clickThrough)
        {
            Hwnd = new WindowInteropHelper(this).EnsureHandle();
            var src = HwndSource.FromHwnd(Hwnd);
            src.AddHook(WndProc);
            if (!AllowsTransparency) src.CompositionTarget.BackgroundColor = Colors.Transparent;
            uint ex = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
            if (clickThrough) ex |= 0x20; // WS_EX_TRANSPARENT
            SetWindowLongPtr(Hwnd, GWL_STYLE, new IntPtr((long)WS_POPUP));
            SetWindowLongPtr(Hwnd, GWL_EXSTYLE, new IntPtr(ex | (AllowsTransparency ? 0x80000u : 0)));
            SetWindowPos(Hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }

        static IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            }
            return IntPtr.Zero;
        }

        protected void MoveTo(int x, int y)
        {
            SetWindowPos(Hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
        }

        protected double Scale { get { return VisualTreeHelper.GetDpi(this).DpiScaleX; } }

        public void HideOverlay()
        {
            if (!IsShown) return;
            IsShown = false;
            // Park it off-screen so the next Show() doesn't flash at the old spot before moving.
            SetWindowPos(Hwnd, IntPtr.Zero, -32000, -32000, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            Hide();
        }

        protected void EnsureShown()
        {
            if (IsShown) return;
            Show();
            IsShown = true;
        }
    }

    /// <summary>
    /// The glass suggestion bar, in one of two modes fixed at creation:
    ///  - Windows-drawn (shadow "Windows"): DWM blurs and rounds it, and adds its big drop shadow.
    ///  - Self-drawn (shadow "Soft"/"None"): a see-through window where we draw everything: a blurred copy of
    ///    the screen behind it, the tint, rounded corners of any size and (optionally) a light shadow.
    ///    Windows can't give rounded glass without its heavy shadow, so this is how we get both.
    /// </summary>
    internal sealed class SuggestionWindow : OverlayWindow
    {
        public Action<int> Clicked;
        public readonly bool SelfDrawn;

        Theme theme;
        readonly Grid root = new Grid();                  // whole window (incl. room for the soft shadow)
        readonly Grid face = new Grid();                  // the bar itself, clipped to its rounded shape
        readonly Canvas backdrop = new Canvas();          // blurred screen copy (self-drawn glass)
        readonly Image backdropImage = new Image { Stretch = Stretch.Fill };
        readonly Border noise = new Border();             // acrylic grain
        readonly Border tintLayer = new Border();
        readonly Border edge = new Border { BorderThickness = new Thickness(1), IsHitTestVisible = false };
        readonly StackPanel row = new StackPanel { Orientation = Orientation.Horizontal };
        readonly StackPanel stack = new StackPanel();     // the row, and the grid rows (tone marks, symbols) when shown
        IList<Suggestion> items = new List<Suggestion>();
        // Grid rows inside the same box: the Lao tone marks under/over the suggestions, or the symbols palette.
        IList<IList<string>> gridRows;
        bool gridOnTop;
        int gridRow = -1, gridCol = -1;
        FrameworkElement gridView;
        public Action<int, int> GridClicked;
        int selected = -1;
        int lastCaretBottom;
        double pad;                                       // DIPs around the bar for the soft shadow
        RECT captured;                                    // screen area of the current backdrop copy
        bool hasCapture;

        // Read by the mouse hook thread.
        volatile int left, top, right, bottom;

        static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        /// <summary>The bar's usual font (Lao falls back to Windows' Leelawadee UI).</summary>
        static readonly FontFamily StandardFont = new FontFamily("Segoe UI Variable Text, Segoe UI, Leelawadee UI");

        public SuggestionWindow(bool selfDrawn)
        {
            SelfDrawn = selfDrawn;
            AllowsTransparency = selfDrawn;
            Background = Brushes.Transparent;
            backdrop.Children.Add(backdropImage);
            backdrop.ClipToBounds = true;
            face.Children.Add(backdrop);
            face.Children.Add(noise);
            face.Children.Add(tintLayer);
            stack.Children.Add(row);
            face.Children.Add(stack);
            face.Children.Add(edge);
            face.SizeChanged += delegate { ClipFace(); };
            root.Children.Add(face);
            Content = root;
        }

        public void Init(Theme t)
        {
            CreateHandle(false);
            ApplyTheme(t);
        }

        public bool Contains(POINT p)
        {
            return IsShown && p.X >= left && p.X < right && p.Y >= top && p.Y < bottom;
        }

        /// <summary>Where the bar is on screen (pixels).</summary>
        public RECT Bounds { get { return new RECT { Left = left, Top = top, Right = right, Bottom = bottom }; } }

        static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            var cr = new CornerRadius(t.CornerRadius);
            tintLayer.Background = B(t.Tint);
            tintLayer.CornerRadius = cr;
            edge.CornerRadius = cr;
            if (SelfDrawn)
            {
                bool glass = t.Backdrop != "solid";
                backdrop.Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
                backdropImage.Effect = glass ? new BlurEffect { Radius = t.Backdrop == "blur" ? 14 : 28, RenderingBias = RenderingBias.Performance } : null;
                noise.Background = t.Backdrop == "acrylic" ? NoiseBrush : null;
                edge.BorderBrush = B(Color.FromArgb((byte)Math.Min(255, t.Border.A * 2), t.Border.R, t.Border.G, t.Border.B));
                pad = t.Shadow == "soft" ? 14 : 0;
                root.Margin = new Thickness(pad);
                face.Effect = t.Shadow == "soft"
                    ? new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = t.Dark ? 0.35 : 0.16, RenderingBias = RenderingBias.Performance }
                    : null;
                ClipFace();
            }
            else
            {
                backdrop.Visibility = Visibility.Collapsed;
                noise.Background = null;
                edge.BorderBrush = null;
                pad = 0;
            }
            TextElement.SetFontFamily(this, t.SerifLao ? Ui.Fluent.LaoSerifFont : t.NotoLao ? Ui.Fluent.LaoUiFont : StandardFont);
            TextElement.SetFontSize(this, t.FontSize);
            ApplyBackdrop();
            Rebuild();
        }

        void ClipFace()
        {
            if (!SelfDrawn || theme == null) return;
            face.Clip = new RectangleGeometry(new Rect(0, 0, face.ActualWidth, face.ActualHeight), theme.CornerRadius, theme.CornerRadius);
        }

        /// <summary>Faint grain like Windows acrylic, made once.</summary>
        static readonly Brush NoiseBrush = MakeNoise();

        static Brush MakeNoise()
        {
            const int n = 64;
            var px = new byte[n * n * 4];
            var rnd = new Random(7);
            for (int i = 0; i < n * n; i++)
            {
                byte v = (byte)rnd.Next(256);
                px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = v;
                px[i * 4 + 3] = 10; // ~4% opacity
            }
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
            bmp.Freeze();
            var brush = new ImageBrush(bmp) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, n, n), ViewportUnits = BrushMappingMode.Absolute };
            brush.Freeze();
            return brush;
        }

        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        /// <summary>
        /// Self-drawn glass: copy the screen behind where the bar will be (plus a margin to blur into and room
        /// for the bar to grow) while the bar isn't covering it.
        /// </summary>
        void CaptureBehind(int x, int y, int w, int h)
        {
            int m = (int)Math.Round(40 * Scale);
            // Extra room above and below: when the bar grows a row (tone marks) it stays inside this copy, so it doesn't
            // have to hide for a moment to take a new one (that blink made the opening look jittery).
            int v = (int)Math.Round(140 * Scale);
            var area = new RECT { Left = x - m, Top = y - v, Right = x + Math.Max(w, (int)(900 * Scale)) + m, Bottom = y + h + v };
            try
            {
                using (var bmp = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                        g.CopyFromScreen(area.Left, area.Top, 0, 0, bmp.Size);
                    var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
                    var src = System.Windows.Media.Imaging.BitmapSource.Create(bmp.Width, bmp.Height, 96, 96, PixelFormats.Bgr32, null,
                        data.Scan0, data.Stride * bmp.Height, data.Stride);
                    bmp.UnlockBits(data);
                    src.Freeze();
                    backdropImage.Source = src;
                }
                captured = area;
                hasCapture = true;
            }
            catch { hasCapture = false; }
        }

        /// <summary>Line the screen copy up with where the bar is now.</summary>
        void PlaceBackdrop(int barX, int barY)
        {
            double s = Scale;
            backdropImage.Width = captured.Width / s;
            backdropImage.Height = captured.Height / s;
            Canvas.SetLeft(backdropImage, (captured.Left - barX) / s);
            Canvas.SetTop(backdropImage, (captured.Top - barY) / s);
        }

        void ApplyBackdrop()
        {
            if (Hwnd == IntPtr.Zero) return;
            if (SelfDrawn) return; // we draw everything ourselves; DWM rounding/blur don't apply to see-through windows
            var m = new MARGINS { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(Hwnd, ref m);

            int dark = theme.Dark ? 1 : 0;
            DwmSetWindowAttribute(Hwnd, 20, ref dark, 4);                     // DWMWA_USE_IMMERSIVE_DARK_MODE
            int corner = theme.CornerRadius <= 0 ? 1 : theme.CornerRadius <= 4 ? 3 : 2;
            DwmSetWindowAttribute(Hwnd, 33, ref corner, 4);                   // DWMWA_WINDOW_CORNER_PREFERENCE

            // DWM borders are opaque, so pre-mix the translucent border over the tint.
            var bc = Theme.Mix(Color.FromRgb(theme.Tint.R, theme.Tint.G, theme.Tint.B), Color.FromRgb(theme.Border.R, theme.Border.G, theme.Border.B), theme.Border.A / 255.0);
            int border = bc.R | bc.G << 8 | bc.B << 16;
            DwmSetWindowAttribute(Hwnd, 34, ref border, 4);                   // DWMWA_BORDER_COLOR

            // Undocumented accent API: unlike Mica/system backdrops it keeps blurring while the window
            // is inactive, which this window always is.
            var accent = new AccentPolicy();
            switch (theme.Backdrop)
            {
                case "blur": accent.AccentState = 3; break;                    // ACCENT_ENABLE_BLURBEHIND
                case "solid": accent.AccentState = 0; break;
                default: accent.AccentState = 4; accent.GradientColor = 0x01000000; break; // ACRYLICBLURBEHIND
            }
            int size = Marshal.SizeOf(accent);
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, p, false);
                var data = new WindowCompositionAttribData { Attribute = 19, Data = p, SizeOfData = size }; // WCA_ACCENT_POLICY
                SetWindowCompositionAttribute(Hwnd, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        // ---------- content ----------

        public void SetItems(IList<Suggestion> list, int sel)
        {
            items = list;
            selected = sel;
            Rebuild();
        }

        public void SetSelected(int sel)
        {
            if (sel == selected) return;
            selected = sel;
            Rebuild();
        }

        /// <summary>
        /// Rows of equal cells drawn inside the bar's box, with faint grid lines: on the far side of the suggestions
        /// (<paramref name="onTop"/>), or alone (no suggestions set). Null removes them. <paramref name="animate"/>: they
        /// open with a short unfold.
        /// </summary>
        public void SetGrid(IList<IList<string>> rows, bool onTop, int selRow, int selCol, bool animate)
        {
            gridRows = rows;
            gridOnTop = onTop;
            gridRow = selRow;
            gridCol = selCol;
            BuildGrid();
            if (animate && gridView != null)
            {
                // A short fade with a small slide toward its place: light to draw (no stretching), so it stays smooth
                // even on the see-through window, which is drawn without the graphics card.
                var slide = new TranslateTransform(0, onTop ? 6 : -6);
                gridView.RenderTransform = slide;
                gridView.Opacity = 0;
                var ease = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
                var time = TimeSpan.FromMilliseconds(140);
                var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, time) { EasingFunction = ease };
                var move = new System.Windows.Media.Animation.DoubleAnimation(onTop ? 6 : -6, 0, time) { EasingFunction = ease };
                System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(fade, 60);
                System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(move, 60);
                slide.BeginAnimation(TranslateTransform.YProperty, move);
                gridView.BeginAnimation(OpacityProperty, fade);
            }
        }

        public bool HasGrid { get { return gridRows != null && gridRows.Count > 0; } }

        void BuildGrid()
        {
            if (gridView != null) { stack.Children.Remove(gridView); gridView = null; InvalidateSize(); }
            row.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (theme == null || !HasGrid) return;
            int cols = gridRows.Max(r => r.Count);
            var g = new Grid { Margin = new Thickness(4) };
            for (int c = 0; c < cols; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int r = 0; r < gridRows.Count; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var line = B(Color.FromArgb((byte)Math.Max(18, theme.Divider.A / 2), theme.Divider.R, theme.Divider.G, theme.Divider.B));
            var textBrush = B(theme.Text);
            var selBrush = B(theme.Selected);
            var hoverBrush = B(Color.FromArgb((byte)(theme.Selected.A * 0.6), theme.Selected.R, theme.Selected.G, theme.Selected.B));
            var radius = new CornerRadius(Math.Max(0, theme.CornerRadius - 4));
            for (int r = 0; r < gridRows.Count; r++)
                for (int c = 0; c < gridRows[r].Count; c++)
                {
                    int rr = r, cc = c;
                    bool isSel = r == gridRow && c == gridCol;
                    var cell = new Border
                    {
                        // barely-visible grid: a hairline on the right and bottom of each cell, none on the outer edge
                        BorderBrush = line,
                        BorderThickness = new Thickness(0, 0, c < gridRows[r].Count - 1 ? 0.6 : 0, r < gridRows.Count - 1 ? 0.6 : 0),
                        Background = Brushes.Transparent,
                        Cursor = Cursors.Hand,
                        Child = new Border
                        {
                            CornerRadius = radius, Margin = new Thickness(2), Padding = new Thickness(6, 3, 6, 4), MinWidth = 30,
                            Background = isSel ? selBrush : Brushes.Transparent,
                            Child = new TextBlock { Text = gridRows[r][c], Foreground = textBrush, HorizontalAlignment = HorizontalAlignment.Center, FontSize = theme.FontSize + 1 },
                        },
                    };
                    var inner = (Border)cell.Child;
                    cell.MouseEnter += delegate { if (!(rr == gridRow && cc == gridCol)) inner.Background = hoverBrush; };
                    cell.MouseLeave += delegate { if (!(rr == gridRow && cc == gridCol)) inner.Background = Brushes.Transparent; };
                    cell.MouseLeftButtonUp += delegate { GridClicked?.Invoke(rr, cc); };
                    Grid.SetRow(cell, r);
                    Grid.SetColumn(cell, c);
                    g.Children.Add(cell);
                }
            FrameworkElement view = g;
            if (items.Count > 0)
            {
                // a hairline between the suggestions and the grid: one box, two parts
                var sep = new Border { BorderBrush = line, BorderThickness = new Thickness(0, gridOnTop ? 0 : 0.8, 0, gridOnTop ? 0.8 : 0), Child = g };
                view = sep;
            }
            gridView = view;
            if (gridOnTop && items.Count > 0) stack.Children.Insert(0, view); else stack.Children.Add(view);
            InvalidateSize();
        }

        /// <summary>
        /// The content changed size: make the next Measure really measure. Otherwise WPF hands back the size from before
        /// (the tone row opened, but the bar was placed as one row tall and covered the text box until the next key).
        /// </summary>
        void InvalidateSize()
        {
            stack.InvalidateMeasure();
            row.InvalidateMeasure();
            face.InvalidateMeasure();
            root.InvalidateMeasure();
        }

        void Rebuild()
        {
            if (theme == null) return;
            BuildGrid();
            row.Children.Clear();
            // Spacing presets: cell padding, minimum cell width, outer margin, divider inset.
            Thickness pad;
            double minWidth, margin, divInset;
            switch (theme.Density)
            {
                case "Compact": pad = new Thickness(9, 3, 9, 4); minWidth = 36; margin = 2; divInset = 6; break;
                case "Roomy": pad = new Thickness(18, 9, 18, 10); minWidth = 80; margin = 5; divInset = 10; break;
                default: pad = new Thickness(14, 6, 14, 7); minWidth = 64; margin = 4; divInset = 8; break;
            }
            row.Margin = new Thickness(margin);
            var cellRadius = new CornerRadius(Math.Max(0, theme.CornerRadius - margin + 1));
            var textBrush = B(theme.Text);
            var dividerBrush = B(theme.Divider);
            var selBrush = B(theme.Selected);
            var hoverBrush = B(Color.FromArgb((byte)(theme.Selected.A * 0.6), theme.Selected.R, theme.Selected.G, theme.Selected.B));
            var accentBrush = B(theme.Accent);

            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0)
                {
                    bool nextToSel = i == selected || i - 1 == selected;
                    row.Children.Add(new Rectangle
                    {
                        Width = 1,
                        Margin = new Thickness(1, divInset, 1, divInset),
                        Fill = nextToSel ? Brushes.Transparent : dividerBrush,
                    });
                }

                var s = items[i];
                bool isSel = i == selected;
                var content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                if (s.Kind == SuggestionKind.Snippet || s.Kind == SuggestionKind.Fix || s.Kind == SuggestionKind.Lao)
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = s.Kind == SuggestionKind.Lao ? "\uE8C1" /* Translate */ : s.Kind == SuggestionKind.Fix ? "" : "",
                        FontFamily = IconFont,
                        FontSize = theme.FontSize - 2,
                        Foreground = accentBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 1, 6, 0),
                    });
                }
                if (s.Ai)
                {
                    content.Children.Add(new TextBlock
                    {
                        Text = "✦",
                        FontSize = theme.FontSize - 4,
                        Foreground = accentBrush,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 5, 0),
                    });
                }
                content.Children.Add(new TextBlock
                {
                    Text = s.Text,
                    Foreground = textBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 260,
                });

                var grid = new Grid();
                grid.Children.Add(content);
                if (isSel)
                {
                    grid.Children.Add(new Border
                    {
                        Width = 16,
                        Height = 3,
                        CornerRadius = new CornerRadius(1.5),
                        Background = accentBrush,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, -4),
                    });
                }

                var cell = new Border
                {
                    CornerRadius = cellRadius,
                    Padding = pad,
                    MinWidth = minWidth,
                    Child = grid,
                    Background = isSel ? selBrush : Brushes.Transparent,
                    Cursor = Cursors.Hand,
                };
                int idx = i;
                cell.MouseEnter += delegate { if (idx != selected) cell.Background = hoverBrush; };
                cell.MouseLeave += delegate { if (idx != selected) cell.Background = Brushes.Transparent; };
                cell.MouseLeftButtonUp += delegate { if (Clicked != null) Clicked(idx); };
                row.Children.Add(cell);
            }
            InvalidateSize();
        }

        // ---------- placement ----------

        /// <summary>Places the bar above or below the caret. Returns true if it ended up below.</summary>
        /// <summary>
        /// Shows the bar above or below the caret (whichever fits; <paramref name="preferAbove"/> first) and returns
        /// whether it went below. <paramref name="strict"/>: the other side is taken (a box's own suggestion list),
        /// so if the preferred side has no room the bar goes beside the caret on its line instead.
        /// </summary>
        public bool ShowAt(RECT caret, bool preferAbove, bool strict = false)
        {
            bool wasShown = IsShown;
            double scale = Scale;
            int w, h;
            using (Watch.At("bar.measure")) MeasureBar(out w, out h);

            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(MonitorFromPoint(new POINT { X = caret.Left, Y = caret.Bottom }, 2), ref mi);
            var work = mi.rcWork;
            int gap = (int)Math.Round(theme.Gap * scale);

            int x = caret.Left - (int)(10 * scale);
            // Still typing on the same line under the bar? Keep it still instead of chasing every letter.
            if (wasShown && Math.Abs(caret.Bottom - lastCaretBottom) < 4 * scale && caret.Left >= left && caret.Left <= right) x = left;
            lastCaretBottom = caret.Bottom;

            int below = caret.Bottom + gap, above = caret.Top - h - gap;
            // The taskbar is always on top of us. Windows doesn't always leave it out of the work area (a taskbar
            // moved to the top by a mod, or one that auto-hides), so check where it really is.
            RECT bar;
            bool hasBar = TaskbarRect(mi.rcMonitor, out bar);
            Func<int, bool> clear = top => !hasBar || top + h <= bar.Top || top >= bar.Bottom || x + w <= bar.Left || x >= bar.Right;
            bool fitsAbove = above >= work.Top && clear(above), fitsBelow = below + h <= work.Bottom && clear(below);
            // A box with its own list right under a taskbar at the top (Start / Search): over the taskbar, not beside the
            // caret where Windows fills in its own result. The installed app may draw above the taskbar (UI Access).
            if (strict && preferAbove && !fitsAbove && hasBar && above >= mi.rcMonitor.Top && bar.Bottom <= caret.Top + 2)
            {
                x = Math.Max(work.Left + gap, Math.Min(x, work.Right - w - gap));
                Place(x, above, w, h);
                return false;
            }
            if (strict && !(preferAbove ? fitsAbove : fitsBelow))
            {
                // No room on our side and the other side is the box's own list: beside the caret on its line, in
                // the empty part of the box (covers neither the text you typed nor the list).
                int bx = caret.Right + 3 * gap, by = (caret.Top + caret.Bottom) / 2 - h / 2;
                bx = Math.Max(work.Left + gap, Math.Min(bx, work.Right - w - gap));
                by = Math.Max(work.Top, Math.Min(by, work.Bottom - h));
                Place(bx, by, w, h);
                return false; // keys as for a bar above: Down stays with the list
            }
            bool isBelow = preferAbove ? !fitsAbove && fitsBelow : fitsBelow || !fitsAbove;
            int y = isBelow ? below : above;
            x = Math.Max(work.Left + gap, Math.Min(x, work.Right - w - gap));
            y = Math.Max(work.Top, Math.Min(y, work.Bottom - h));

            Place(x, y, w, h);
            return isBelow;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);

        /// <summary>The visible taskbar on this monitor (main or secondary), if any.</summary>
        static bool TaskbarRect(RECT monitor, out RECT found)
        {
            found = new RECT();
            foreach (string cls in new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd" })
            {
                IntPtr h = IntPtr.Zero;
                while ((h = FindWindowEx(IntPtr.Zero, h, cls, null)) != IntPtr.Zero)
                {
                    RECT r;
                    if (!IsWindowVisible(h) || !Native.GetWindowRect(h, out r)) continue;
                    // On this monitor, and really showing (an auto-hidden one leaves only a sliver).
                    if (r.Right <= monitor.Left || r.Left >= monitor.Right || r.Bottom <= monitor.Top || r.Top >= monitor.Bottom) continue;
                    if (Math.Min(r.Right - r.Left, r.Bottom - r.Top) < 8) continue;
                    found = r;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Size of the bar itself (without the room for the soft shadow), in screen pixels.</summary>
        void MeasureBar(out int w, out int h)
        {
            double scale = Scale;
            root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            w = (int)Math.Ceiling((root.DesiredSize.Width - 2 * pad) * scale);
            h = (int)Math.Ceiling((root.DesiredSize.Height - 2 * pad) * scale);
        }

        /// <summary>Show the bar with its top-left at (x, y) on screen.</summary>
        void Place(int x, int y, int w, int h)
        {
            if (SelfDrawn && theme.Backdrop != "solid")
            {
                // Our glass is a blurred copy of what's behind; take it while we're not covering that spot.
                int m = (int)Math.Round(30 * Scale);
                bool covered = hasCapture && x - m >= captured.Left && y - m >= captured.Top && x + w + m <= captured.Right && y + h + m <= captured.Bottom;
                if (!covered)
                {
                    if (IsShown)
                    {
                        HideOverlay();
                        using (Watch.At("bar.dwmflush"))
                        {
                            DwmFlush(); // let the screen redraw without us before copying it
                            DwmFlush();
                        }
                    }
                    using (Watch.At("bar.capture")) CaptureBehind(x, y, w, h);
                }
                PlaceBackdrop(x, y);
            }
            using (Watch.At("bar.show")) EnsureShown();
            using (Watch.At("bar.layout")) UpdateLayout();
            int p = (int)Math.Round(pad * Scale);
            MoveTo(x - p, y - p);
            left = x; top = y; right = x + w; bottom = y + h;
        }

        /// <summary>The screen behind changed under us (e.g. Settings preview): take a fresh copy next time.</summary>
        public void ForgetBackdrop() { hasCapture = false; }

        /// <summary>For the Settings preview: put the bar's top-left at a screen point.</summary>
        public void ShowAtPoint(int x, int y)
        {
            int w, h;
            MeasureBar(out w, out h);
            Place(x, y, w, h);
        }

        /// <summary>The bar's size for its current items (screen pixels), before showing it.</summary>
        public void Measure(out int w, out int h) { MeasureBar(out w, out h); }

        int fadeToken;

        /// <summary>
        /// Shows the box with one short fade of the whole box (not only its contents, which looked like an empty box
        /// first). It was hidden see-through (HideFaded), so it never shows the old picture from last time.
        /// </summary>
        public void ShowAtPointFaded(int x, int y)
        {
            fadeToken++;
            root.BeginAnimation(OpacityProperty, null);
            root.Opacity = 0;
            ShowAtPoint(x, y);
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(110))
            {
                EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
            };
            System.Windows.Media.Animation.Timeline.SetDesiredFrameRate(fade, 60);
            root.BeginAnimation(OpacityProperty, fade);
        }

        /// <summary>
        /// Goes see-through at once, then hides once that has been drawn (two frames later): a window shown again
        /// starts from its last picture, so the last picture must be an empty one.
        /// </summary>
        public void HideFaded()
        {
            if (!IsShown) return;
            int token = ++fadeToken;
            root.BeginAnimation(OpacityProperty, null);
            root.Opacity = 0;
            int frames = 0;
            EventHandler tick = null;
            tick = delegate
            {
                if (token != fadeToken) { CompositionTarget.Rendering -= tick; return; }   // opened again meanwhile
                if (++frames < 3) return;
                CompositionTarget.Rendering -= tick;
                HideOverlay();
            };
            CompositionTarget.Rendering += tick;
        }
    }

    /// <summary>
    /// "This got fixed": a soft accent-colored shine sweeps left to right over the corrected text, then the
    /// highlight dissolves away. Click-through and never takes focus.
    /// </summary>
    /// <summary>
    /// A see-through layer in the text box's own background color laid over the typed-in rest of a word, so its
    /// letters look faded (not yours yet), in every app, browsers too (they draw their own selection color).
    /// Clicks go through it.
    /// </summary>
    internal sealed class FadeWindow : OverlayWindow
    {
        readonly Border fill = new Border();

        public FadeWindow()
        {
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.Manual;
            Content = fill;
        }

        public void Init() { CreateHandle(true); }

        public void Show(RECT box, Color back)
        {
            if (box.Right - box.Left < 2 || box.Bottom - box.Top < 4) return;
            double s = Scale;
            var brush = new SolidColorBrush(Color.FromArgb(140, back.R, back.G, back.B)); // about half: still readable
            brush.Freeze();
            fill.Background = brush;
            Width = (box.Right - box.Left) / s;
            Height = (box.Bottom - box.Top) / s;
            EnsureShown();
            MoveTo(box.Left, box.Top);
        }
    }

    internal sealed class FlashWindow : OverlayWindow
    {
        readonly Canvas canvas = new Canvas();
        System.Windows.Threading.DispatcherTimer done;

        public FlashWindow()
        {
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.Manual;
            Content = canvas;
        }

        public void Init() { CreateHandle(true); }

        public void Play(IList<RECT> boxes, Color accent)
        {
            if (boxes == null || boxes.Count == 0) return;
            double s = Scale;
            int l = boxes.Min(b => b.Left) - 6, t = boxes.Min(b => b.Top) - 3;
            int r = boxes.Max(b => b.Right) + 6, btm = boxes.Max(b => b.Bottom) + 3;
            canvas.Children.Clear();
            Width = (r - l) / s;
            Height = (btm - t) / s;

            // Merge the boxes into one strip per line (boxes overlapping vertically are on the same line).
            var lines = new List<RECT>();
            foreach (var b in boxes.OrderBy(b => b.Top))
            {
                int k = lines.FindIndex(x => Math.Min(x.Bottom, b.Bottom) - Math.Max(x.Top, b.Top) > (b.Bottom - b.Top) / 2);
                if (k < 0) lines.Add(b);
                else lines[k] = new RECT { Left = Math.Min(lines[k].Left, b.Left), Top = Math.Min(lines[k].Top, b.Top), Right = Math.Max(lines[k].Right, b.Right), Bottom = Math.Max(lines[k].Bottom, b.Bottom) };
            }
            int i = 0;
            foreach (var line in lines)
            {
                var begin = TimeSpan.FromMilliseconds(70 * i++);
                double x = (line.Left - l - 4) / s, y = (line.Top - t - 1) / s, w = (line.Width + 8) / s, h = (line.Height + 2) / s;

                // The wash: fades in quickly, then dissolves.
                var wash = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(60, accent.R, accent.G, accent.B)), Opacity = 0 };
                var fade = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames { BeginTime = begin };
                fade.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(1, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
                fade.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(700)),
                    new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }));

                // The shine: a bright band that sweeps across.
                var shift = new TranslateTransform(-1, 0);
                var shine = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0), RelativeTransform = shift };
                shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 0.25));
                shine.GradientStops.Add(new GradientStop(Color.FromArgb(110, accent.R, accent.G, accent.B), 0.5));
                shine.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 0.75));
                var band = new Border { Width = w, Height = h, CornerRadius = new CornerRadius(4), Background = shine };
                var sweep = new System.Windows.Media.Animation.DoubleAnimation(-1, 1, TimeSpan.FromMilliseconds(520))
                {
                    BeginTime = begin,
                    EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut },
                };

                foreach (var e in new UIElement[] { wash, band })
                {
                    Canvas.SetLeft(e, x);
                    Canvas.SetTop(e, y);
                    canvas.Children.Add(e);
                }
                wash.BeginAnimation(OpacityProperty, fade);
                shift.BeginAnimation(TranslateTransform.XProperty, sweep);
            }

            EnsureShown();
            SetWindowPos(Hwnd, HWND_TOPMOST, l, t, r - l, btm - t, SWP_NOACTIVATE);
            if (done != null) done.Stop();
            done = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(760 + 70 * lines.Count) };
            done.Tick += delegate { done.Stop(); HideOverlay(); };
            done.Start();
        }
    }

    /// <summary>
    /// Maps the font an app reports to one Windows can draw. Web apps often use fonts embedded in the
    /// page (not installed), so try the installed family under shorter names, then a look-alike.
    /// </summary>
    internal static class Fonts2
    {
        // Listing every installed font can take seconds the first time, so it's built on a worker thread
        // (at startup and every 10 minutes to notice new fonts); until then we use the name as reported.
        static volatile HashSet<string> installed;
        static DateTime loaded;
        static int loading;
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static void Preload()
        {
            if (System.Threading.Interlocked.Exchange(ref loading, 1) == 1) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try
                {
                    foreach (var f in Fonts.SystemFontFamilies)
                        foreach (var n in f.FamilyNames.Values) set.Add(n);
                }
                catch { }
                Trace.Log("fonts listed: " + set.Count);
                installed = set;
                loaded = DateTime.Now;
                loading = 0;
            });
        }

        static bool IsInstalled(string name)
        {
            var set = installed;
            return set != null && set.Contains(name);
        }

        /// <summary>Is the exact font the app reported installed (so we draw the very same letters)?</summary>
        public static bool HasExact(string reported)
        {
            return !string.IsNullOrWhiteSpace(reported) && IsInstalled(reported.Split(',')[0].Trim().Trim('"', '\''));
        }

        public static string Resolve(string reported)
        {
            if (string.IsNullOrWhiteSpace(reported)) return "Segoe UI Variable Text";
            string first = reported.Split(',')[0].Trim().Trim('"', '\'');
            if (installed == null || (DateTime.Now - loaded).TotalMinutes > 10)
            {
                Preload();
                if (installed == null) return first; // not ready yet: let WPF try the name itself
                lock (cache) cache.Clear();
            }
            string hit;
            lock (cache) if (cache.TryGetValue(first, out hit)) return hit;

            hit = null;
            // "Anthropic Sans Variable Text" → "Anthropic Sans Text" → "Anthropic Sans" ...
            var words = first.Split(' ').ToList();
            var candidates = new List<string> { first, string.Join(" ", words.Where(w => w != "Variable")) };
            for (int n = words.Count - 1; n >= 1; n--) candidates.Add(string.Join(" ", words.Take(n)));
            foreach (string c in candidates)
                if (IsInstalled(c)) { hit = c; break; }

            if (hit == null)
            {
                string l = first.ToLowerInvariant();
                if (l.Contains("mono") || l.Contains("code") || l.Contains("consol") || l.Contains("courier")) hit = "Cascadia Mono, Consolas";
                else if (l.Contains("serif") && !l.Contains("sans")) hit = "Georgia";
                else if (l.Contains("times") || l.Contains("georgia") || l.Contains("garamond")) hit = "Times New Roman";
                else if (l.Contains("arial") || l.Contains("helvetica") || l.Contains("inter") || l.Contains("roboto")) hit = "Arial";
                else hit = "Segoe UI Variable Text";
            }
            lock (cache) cache[first] = hit;
            return hit;
        }
    }

    /// <summary>The grey rest-of-the-word shown right after the caret ("dinos|aur"). Click-through.</summary>
    internal sealed class GhostWindow : OverlayWindow
    {
        readonly TextBlock text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        readonly Border hint = new Border
        {
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3, 0, 3, 1),
            Margin = new Thickness(5, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = "Shift →", FontSize = 9 },
        };
        readonly StackPanel panel = new StackPanel { Orientation = Orientation.Horizontal };

        // The suggestion made of the app's own letters (GlyphAtlas), shown 1:1 in screen pixels instead of `text`.
        readonly Image glyphs = new Image { Stretch = Stretch.None, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };

        public GhostWindow()
        {
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            RenderOptions.SetBitmapScalingMode(glyphs, BitmapScalingMode.NearestNeighbor);
            panel.Children.Add(glyphs);
            panel.Children.Add(text);
            panel.Children.Add(hint);
            Content = panel;
        }

        public void Init()
        {
            CreateHandle(true);
        }

        static bool IsMark(char c)
        {
            var cat = System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c);
            return cat == System.Globalization.UnicodeCategory.NonSpacingMark || cat == System.Globalization.UnicodeCategory.SpacingCombiningMark;
        }

        /// <summary>
        /// Show <paramref name="rest"/> just right of the caret, sized to the caret's height.
        /// <paramref name="typed"/> is what's already typed of the word: if the rest starts with a vowel or
        /// tone mark (Thai/Lao), the last typed letter is drawn invisibly in front so the mark sits on it
        /// instead of on a dotted circle.
        /// </summary>
        public bool ShowAt(CaretResult at, string rest, string typed, Theme theme)
        {
            RECT caret = at.Rect;
            // A faded version of the app's own text color on its own background (works in light, dark and
            // colored boxes alike); our fixed grey only when we couldn't measure them.
            Color ghostColor = theme.Ghost;
            if (at.InkColor >= 0 && at.BackColor >= 0)
            {
                Color ink = Color.FromRgb((byte)(at.InkColor >> 16), (byte)(at.InkColor >> 8), (byte)at.InkColor);
                Color back = Color.FromRgb((byte)(at.BackColor >> 16), (byte)(at.BackColor >> 8), (byte)at.BackColor);
                ghostColor = Theme.Mix(back, ink, theme.Ghost.A / 255.0);
            }
            var brush = new SolidColorBrush(ghostColor);
            brush.Freeze();
            string carrier = "";
            if (rest.Length > 0 && IsMark(rest[0]) && typed.Length > 0)
            {
                int i = typed.Length - 1;
                while (i > 0 && IsMark(typed[i])) i--;
                carrier = typed.Substring(i);
            }
            // Best: build the suggestion out of the app's own letters, copied from what you typed in this box. It's
            // then exactly the app's font, size, weight and spacing; no look-alike font to size or guess.
            if (carrier.Length == 0 && at.BoxKey != null && !Fonts2.HasExact(at.FontName))
            {
                double s = Scale;
                var own = GlyphAtlas.Compose(at.BoxKey, rest, ghostColor, s);
                if (own != null)
                {
                    glyphs.Source = own;
                    glyphs.Width = own.PixelWidth / s;
                    glyphs.Height = own.PixelHeight / s;
                    glyphs.Visibility = Visibility.Visible;
                    text.Visibility = Visibility.Collapsed;
                    hint.Visibility = Visibility.Collapsed;
                    panel.Height = double.NaN;
                    EnsureShown();
                    UpdateLayout();
                    // The letters were copied with the line's top at the caret's top, starting where each letter's
                    // box starts: the next one starts right at the caret.
                    // Where the next letter really starts: your last letter's start plus its learned width (the
                    // same measure the grey letters are spaced by). The caret the app reports can sit a pixel or two
                    // off, which left a gap between what you typed and the suggestion.
                    int startX = caret.Left;
                    double adv = at.PrevBox.IsEmpty ? double.NaN : GlyphAtlas.AdvanceOf(at.BoxKey, at.PrevChar);
                    if (!double.IsNaN(adv) && Math.Abs(at.PrevBox.Top - caret.Top) <= 3)
                    {
                        int pen = (int)Math.Round(at.PrevBox.Left + adv);
                        if (Math.Abs(pen - caret.Left) <= 4) startX = pen; // same line, sensible: use it
                    }
                    Trace.Log("ghost starts at " + startX + " (caret " + caret.Left + ", after '" + at.PrevChar + "' at " + at.PrevBox.Left + " + " + adv.ToString("0.00") + ")");
                    MoveTo(startX - GlyphAtlas.Margin, caret.Top);
                    Trace.Log("ghost from the app's own letters: [" + rest + "]");
                    return true;
                }
                // This box's letters are being copied, but one of these hasn't been seen yet (a capital, an
                // apostrophe). Showing it in a look-alike font would make this word look different from the rest;
                // show no grey text this time (the bar still has the word) until that letter has been typed once.
                // Not for Lao/Thai: letters stack with vowels and tone marks in so many ways that most combinations
                // are never all copied, and the grey text would almost never show. A matching Lao font draws it.
                if (GlyphAtlas.HasBox(at.BoxKey) && !rest.Any(TextBuffer.IsThaiLao))
                {
                    Trace.Log("ghost skipped, letter not learned yet: [" + rest + "]");
                    HideOverlay();
                    return false;
                }
            }
            glyphs.Visibility = Visibility.Collapsed;
            glyphs.Source = null;
            text.Visibility = Visibility.Visible;

            text.Inlines.Clear();
            if (carrier.Length > 0) text.Inlines.Add(new System.Windows.Documents.Run(carrier) { Foreground = Brushes.Transparent });
            text.Inlines.Add(new System.Windows.Documents.Run(rest) { Foreground = brush });
            hint.BorderBrush = brush;
            ((TextBlock)hint.Child).Foreground = brush;
            ((TextBlock)hint.Child).Text = theme.AcceptLabel;
            hint.Visibility = theme.GhostHint ? Visibility.Visible : Visibility.Collapsed;
            EnsureShown();
            double scale = Scale;
            // The app's own box around the word you're typing beats the caret: exact line top/height, and it
            // ends exactly where the word ends.
            bool box = at.WordLength > 0 && at.WordRect.Height > 0;
            // Some apps report the word box as just the letter height and the caret as the full line (or the
            // other way round); when they're on the same line, the line is the union of the two.
            int lineTop = caret.Top, lineBottom = caret.Bottom;
            if (box)
            {
                if (Math.Abs(at.WordRect.Top - caret.Top) < at.WordRect.Height)
                {
                    lineTop = Math.Min(at.WordRect.Top, caret.Top);
                    lineBottom = Math.Max(at.WordRect.Bottom, caret.Bottom);
                }
                else
                {
                    lineTop = at.WordRect.Top;
                    lineBottom = at.WordRect.Bottom;
                }
            }
            double lineDip = Math.Max(8, (lineBottom - lineTop) / scale);

            // Apps don't always answer the same: the Claude box says 10.5 pt, but now and then 10 pt (its empty-box
            // placeholder) or nothing at all. Remember what this box usually reports (same window, same line height)
            // and use that every time, so the grey text never changes size from one key to the next.
            // Keyed by app + font + line height (not the window), so it's right from the first letter next time,
            // in a new chat or after the app restarts.
            string boxId = ForegroundApp() + "|" + (at.FontName ?? "") + "|" + caret.Height;
            BoxFont known;
            if (!boxFonts.TryGetValue(boxId, out known)) boxFonts[boxId] = known = new BoxFont();
            if (at.FontSizePt > 0) { known.Sizes.Add(at.FontSizePt); if (known.Sizes.Count > 15) known.Sizes.RemoveAt(0); }
            if (!string.IsNullOrEmpty(at.FontName)) known.Name = at.FontName;
            if (at.FontWeight > 0) known.Weight = at.FontWeight;
            if (known.Sizes.Count > 0)
                at.FontSizePt = known.Sizes.GroupBy(v => v).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
            if (string.IsNullOrEmpty(at.FontName)) at.FontName = known.Name;
            if (at.FontWeight <= 0) at.FontWeight = known.Weight;

            var font = new FontFamily(Fonts2.Resolve(at.FontName) + ", Segoe UI, Leelawadee UI");
            var weight = at.FontWeight >= 100 && at.FontWeight <= 950 ? FontWeight.FromOpenTypeWeight(at.FontWeight) : FontWeights.Normal;
            var style = at.Italic ? FontStyles.Italic : FontStyles.Normal;
            var face = new Typeface(font, style, weight, FontStretches.Normal);
            // Classic Windows controls snap letters to whole pixels (GDI); browsers place them freely. Draw the
            // same way as the app so letter shapes and spacing match.
            mode = at.PixelSnapped ? TextFormattingMode.Display : TextFormattingMode.Ideal;
            double size = lineDip * 0.74;
            double reported = at.FontSizePt * 96 / 72;
            bool sizeKnown = reported >= lineDip * 0.4 && reported <= lineDip * 1.15; // ignore nonsense / zoomed pages
            if (sizeKnown) size = reported;

            // Measurements of your typed letters in this box, kept and averaged (median) so one word's odd reading
            // can't change anything: how tall the short letters are, and how thick the strokes.
            bool learned = false;
            if (at.BodyHeight > 0 && typed.Length >= 2) { Remember(known.Bodies, at.BodyRef, at.BodyHeight); learned = true; }
            if (at.StrokePx > 0 && typed.Length >= 3) { known.Strokes.Add(at.StrokePx); if (known.Strokes.Count > 15) known.Strokes.RemoveAt(0); learned = true; }
            if (learned) SaveBoxFontsSoon();
            // The average, not the middle value: letters 10.5 px tall measure as 10 or 11, and picking one or the
            // other made the grey text jump a size; the average settles on 10.5 and stays there.
            // A word without short letters to measure ("the", "do") uses what this box taught us before.
            char bodyRef = at.BodyRef != '\0' ? at.BodyRef : known.Bodies.Count > 0 ? known.Bodies.OrderByDescending(kv => kv.Value.Count).First().Key : 'x';
            double body = Mean(known.Bodies, bodyRef);

            // With the app's exact font installed, its reported size is right as is. Otherwise we draw a stand-in
            // (Segoe UI for Claude's Anthropic Sans, for example) whose letters are shorter or taller at the same
            // size: size it so its short letters are as tall as yours, and pick the weight whose strokes are as
            // thick as yours, so it reads as the same text.
            bool standIn = !Fonts2.HasExact(at.FontName);
            // Lao: always from the height of the Lao letters you typed in this box. What the app reports doesn't match
            // what's on screen (Word at 60% with DokChampa: the grey letters came out 1.5× too tall).
            bool lao = rest.Any(c => c >= '຀' && c <= '໿');
            if (lao && known.Bodies.ContainsKey('ກ')) { bodyRef = 'ກ'; body = Mean(known.Bodies, 'ກ'); }
            if ((standIn || !sizeKnown || (lao && bodyRef == 'ກ')) && body > 0)
            {
                double perPoint = BodyHeightPerSize(face, bodyRef);
                if (perPoint > 0)
                {
                    double measured = body / scale / perPoint;
                    double lo = sizeKnown && !lao ? size * 0.75 : size * 0.4, hi = sizeKnown && !lao ? size * 1.35 : size * 2;
                    // Half-steps: tiny measurement wobbles (17.4 vs 17.5) can't nudge the text.
                    if (measured > lo && measured < hi) size = Math.Round(measured * 2) / 2;
                    Trace.Log("ghost size from typed letters: ref " + bodyRef + " body " + body.ToString("0.0") + "px, per dip " + perPoint.ToString("0.000") + " → " + measured.ToString("0.0"));
                }
            }
            size = Math.Max(7, Math.Min(72, size));
            // Weight: only after a few readings, and then it sticks; it changes only if the typical stroke moves
            // by more than a fifth (a new box, a zoom), never back and forth between words.
            if (standIn && known.Strokes.Count >= 4)
            {
                double theirs = known.Strokes.OrderBy(v => v).ElementAt(known.Strokes.Count / 2);
                if (known.ChosenWeight == 0 || Math.Abs(theirs - known.ChosenFor) > known.ChosenFor * 0.2)
                {
                    FontWeight best = weight;
                    double bestDiff = double.MaxValue;
                    foreach (var candidate in new[] { FontWeights.Light, FontWeight.FromOpenTypeWeight(350), FontWeights.Normal, FontWeights.SemiBold, FontWeights.Bold })
                    {
                        double ours = StrokeOf(new Typeface(font, style, candidate, FontStretches.Normal), size, scale, bodyRef);
                        if (ours <= 0) continue;
                        double diff = Math.Abs(ours - theirs);
                        if (diff < bestDiff) { bestDiff = diff; best = candidate; }
                    }
                    known.ChosenWeight = best.ToOpenTypeWeight();
                    known.ChosenFor = theirs;
                }
                weight = FontWeight.FromOpenTypeWeight(known.ChosenWeight);
                face = new Typeface(font, style, weight, FontStretches.Normal);
            }

            Trace.Log("ghost font " + font.Source + " " + size.ToString("0.0") + "dip w" + weight.ToOpenTypeWeight() + (standIn ? " stand-in" : "")
                + " body=" + body + " stroke=" + at.StrokePx.ToString("0.00") + " typical=" + (known.Strokes.Count > 0 ? known.Strokes.OrderBy(v => v).ElementAt(known.Strokes.Count / 2).ToString("0.00") : "-"));
            text.FontFamily = font;
            text.FontWeight = weight;
            text.FontStyle = style;
            text.FontSize = size;
            TextOptions.SetTextFormattingMode(text, mode);
            int y;
            if (at.BaselineY > 0)
            {
                // Best case: we measured the row your letters sit on; put our baseline exactly there.
                text.VerticalAlignment = VerticalAlignment.Top;
                panel.Height = double.NaN;
                UpdateLayout();
                double ourBaseline = new FormattedText(carrier + rest, System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, face, size, Brushes.Black, null, mode, scale).Baseline;
                y = at.BaselineY - (int)Math.Round(ourBaseline * scale);
            }
            else
            {
                // Otherwise center in the app's line box (CSS half-leading / GDI cell), which is close.
                text.VerticalAlignment = VerticalAlignment.Center;
                panel.Height = lineDip;
                UpdateLayout();
                y = lineTop;
            }

            double carrierWidth = carrier.Length > 0 ? Measure(carrier, face, size, scale) : 0;
            // Start at the caret: some controls (rich text) report the word box a little too wide.
            int x = at.Exact ? caret.Left + (int)Math.Round(scale) : box ? at.WordRect.Right : caret.Right;
            MoveTo(x - (int)Math.Round(carrierWidth * scale), y);
            return true;
        }

        static readonly Dictionary<string, double> bodyCache = new Dictionary<string, double>();

        /// <summary>What a text box has reported about its font, kept so one odd answer doesn't change the grey text.</summary>
        sealed class BoxFont
        {
            public readonly List<double> Sizes = new List<double>();
            public readonly Dictionary<char, List<int>> Bodies = new Dictionary<char, List<int>>();
            public readonly List<double> Strokes = new List<double>();
            public string Name;
            public int Weight;
            public int ChosenWeight;   // the stand-in font's weight we settled on (0 = not yet)
            public double ChosenFor;   // the typical stroke it was chosen for
        }

        static string ForegroundApp()
        {
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out pid);
                return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
            }
            catch { return ""; }
        }
        static readonly Dictionary<string, BoxFont> boxFonts = LoadBoxFonts();

        static void Remember(Dictionary<char, List<int>> d, char key, int v)
        {
            List<int> l;
            if (!d.TryGetValue(key, out l)) d[key] = l = new List<int>();
            l.Add(v);
            if (l.Count > 30) l.RemoveAt(0);
        }

        static double Mean(Dictionary<char, List<int>> d, char key)
        {
            List<int> l;
            if (!d.TryGetValue(key, out l) || l.Count == 0) return 0;
            // Ignore the odd reading far from the rest (a squiggle under the word, a capital letter).
            var sorted = l.OrderBy(v => v).ToList();
            int median = sorted[sorted.Count / 2];
            var near = sorted.Where(v => Math.Abs(v - median) <= Math.Max(1, median / 8)).ToList();
            return near.Average();
        }

        // What each box has taught us, kept in %APPDATA%\PredictiveText\boxes.json so the grey text is the right
        // size from the first letter next time too.
        static string BoxFile { get { return System.IO.Path.Combine(Paths.Dir, "boxes.json"); } }
        static System.Windows.Threading.DispatcherTimer saveTimer;

        sealed class BoxFontData
        {
            public List<double> Sizes { get; set; }
            public Dictionary<string, List<int>> Bodies { get; set; }
            public List<double> Strokes { get; set; }
            public string Name { get; set; }
            public int Weight { get; set; }
            public int ChosenWeight { get; set; }
            public double ChosenFor { get; set; }
        }

        static void SaveBoxFontsSoon()
        {
            if (saveTimer == null)
            {
                saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                saveTimer.Tick += delegate
                {
                    saveTimer.Stop();
                    try
                    {
                        var data = boxFonts.ToDictionary(kv => kv.Key, kv => new BoxFontData
                        {
                            Sizes = kv.Value.Sizes,
                            Bodies = kv.Value.Bodies.ToDictionary(b => b.Key.ToString(), b => b.Value),
                            Strokes = kv.Value.Strokes,
                            Name = kv.Value.Name,
                            Weight = kv.Value.Weight,
                            ChosenWeight = kv.Value.ChosenWeight,
                            ChosenFor = kv.Value.ChosenFor,
                        });
                        System.IO.File.WriteAllText(BoxFile, System.Text.Json.JsonSerializer.Serialize(data));
                    }
                    catch { }
                };
            }
            saveTimer.Stop();
            saveTimer.Start();
        }

        static Dictionary<string, BoxFont> LoadBoxFonts()
        {
            var d = new Dictionary<string, BoxFont>();
            try
            {
                if (!System.IO.File.Exists(BoxFile)) return d;
                var data = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, BoxFontData>>(System.IO.File.ReadAllText(BoxFile));
                foreach (var kv in data)
                {
                    var b = new BoxFont { Name = kv.Value.Name, Weight = kv.Value.Weight, ChosenWeight = kv.Value.ChosenWeight, ChosenFor = kv.Value.ChosenFor };
                    if (kv.Value.Sizes != null) b.Sizes.AddRange(kv.Value.Sizes);
                    if (kv.Value.Strokes != null) b.Strokes.AddRange(kv.Value.Strokes);
                    if (kv.Value.Bodies != null) foreach (var x in kv.Value.Bodies) if (x.Key.Length == 1) b.Bodies[x.Key[0]] = x.Value;
                    d[kv.Key] = b;
                }
            }
            catch { }
            return d;
        }

        static readonly Dictionary<string, double> strokeCache = new Dictionary<string, double>();

        /// <summary>
        /// Stroke thickness of our own letters in this face and size, in screen pixels, measured the same way as
        /// the app's (CaretLocator.StrokeWidth) on a few rendered short letters.
        /// </summary>
        static double StrokeOf(Typeface face, double size, double scale, char reference)
        {
            string key = face.FontFamily.Source + "|" + face.Weight + "|" + face.Style + "|" + Math.Round(size * scale, 1) + "|" + reference;
            double v;
            if (strokeCache.TryGetValue(key, out v)) return v;
            string sample = reference == 'ก' ? "กนมอ" : reference == 'ກ' ? "ກນມອ" : "nmuo";
            double px = size * scale;
            var ft = new FormattedText(sample, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, px, Brushes.Black, 1.0);
            int w = Math.Max(4, (int)Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + 4), h = Math.Max(4, (int)Math.Ceiling(ft.Height) + 4);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h));
                dc.DrawText(ft, new Point(2, 2));
            }
            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var pixels = new int[w * h];
            rtb.CopyPixels(pixels, w * 4, 0);
            double baseline = 2 + ft.Baseline;
            double body = BodyHeightPerSize(face, reference) * px;
            v = body >= 3 ? CaretLocator.StrokeWidth(pixels, w, (int)(baseline - body * 0.7), (int)(baseline - body * 0.3),
                                                       c => 1 - (((c >> 16) & 255) * 0.299 + ((c >> 8) & 255) * 0.587 + (c & 255) * 0.114) / 255.0) : 0;
            strokeCache[key] = v;
            return v;
        }

        /// <summary>Ink height of the reference letter ('x', 'ก', 'ກ') per 1 unit of font size, for this font.</summary>
        static double BodyHeightPerSize(Typeface face, char reference)
        {
            string key = face.FontFamily.Source + "|" + face.Weight + "|" + reference;
            double v;
            if (bodyCache.TryGetValue(key, out v)) return v;
            var ft = new FormattedText(reference.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, face, 100, Brushes.Black, 1.0);
            var bounds = ft.BuildGeometry(new Point(0, 0)).Bounds;
            v = bounds.IsEmpty ? 0 : bounds.Height / 100;
            bodyCache[key] = v;
            return v;
        }

        TextFormattingMode mode = TextFormattingMode.Ideal;

        double Measure(string s, Typeface face, double size, double scale)
        {
            return new FormattedText(s, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                face, size, Brushes.Black, null, mode, scale).WidthIncludingTrailingWhitespace;
        }
    }
}
