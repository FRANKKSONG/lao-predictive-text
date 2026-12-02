using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace PredictiveText.Ui
{
    /// <summary>Windows 11 colors (from the WinUI palette) and Mica for plain WPF windows.</summary>
    public static class Fluent
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static bool Dark { get; private set; }

        /// <summary>"Auto" (follow Windows), "Light" or "Dark": the app's own choice (Settings → Appearance, the welcome screen).</summary>
        public static string Mode = "Auto";

        /// <summary>Segoe UI with Noto Sans Lao (packed in the app) for Lao letters.</summary>
        // Made on first use: a pack:// address only works once WPF has registered "pack" (reading
        // PackUriHelper.UriSchemePack does that); building it at startup crashed the app before it opened.
        static FontFamily laoUiFont;
        public static FontFamily LaoUiFont
        {
            get
            {
                if (laoUiFont == null)
                {
                    string unused = System.IO.Packaging.PackUriHelper.UriSchemePack;
                    laoUiFont = new FontFamily(new Uri("pack://application:,,,/"), "Segoe UI Variable Text, Segoe UI, ./Ui/fonts/#Noto Sans Lao, Leelawadee UI");
                }
                return laoUiFont;
            }
        }

        /// <summary>Segoe UI with Noto Serif Lao (packed in the app) for Lao letters: the bar's serif choice.</summary>
        static FontFamily laoSerifFont;
        public static FontFamily LaoSerifFont
        {
            get
            {
                if (laoSerifFont == null)
                {
                    string unused = System.IO.Packaging.PackUriHelper.UriSchemePack;
                    laoSerifFont = new FontFamily(new Uri("pack://application:,,,/"), "Segoe UI Variable Text, Segoe UI, ./Ui/fonts/#Noto Serif Lao, Leelawadee UI");
                }
                return laoSerifFont;
            }
        }

        /// <summary>Load the control styles and the current palette into the app's resources.</summary>
        public static void Install(Application app)
        {
            string asm = typeof(Fluent).Assembly.GetName().Name;
            app.Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(new Uri("/" + asm + ";component/Ui/Fluent.xaml", UriKind.Relative)));
            Apply(app.Resources);
        }

        public static bool SystemIsDark()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
            catch { return false; }
        }

        // ຄຳນຳ brand: Muted Brass on Ink and Paper (design option A; option B Antique Gold is #A88446).
        public static readonly Color Brass = Color.FromRgb(0xB8, 0x9B, 0x5E);
        public static readonly Color Ink = Color.FromRgb(0x1F, 0x1D, 0x19);
        public static readonly Color Paper = Color.FromRgb(0xF7, 0xF4, 0xEE);

        static Color SystemAccent()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
                if (v is int)
                {
                    uint abgr = unchecked((uint)(int)v);
                    return Color.FromRgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));
                }
            }
            catch { }
            return Color.FromRgb(0x00, 0x78, 0xD4);
        }

        static Color Mix(Color a, Color b, double t)
        {
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        static void Put(ResourceDictionary r, string key, uint argb)
        {
            Put(r, key, Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        }

        static void Put(ResourceDictionary r, string key, Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            r[key] = b;
        }

        /// <summary>Fill <paramref name="r"/> with the light or dark palette (call again when Windows switches).</summary>
        public static void Apply(ResourceDictionary r)
        {
            bool dark = Dark = Mode == "Dark" || (Mode != "Light" && SystemIsDark());
            // The brand brass; a touch lighter on dark, a touch deeper on paper so it holds its contrast.
            Color acc = dark ? Mix(Brass, Colors.White, 0.10) : Mix(Brass, Colors.Black, 0.12);
            Put(r, "Accent", acc);
            Put(r, "AccentHover", dark ? Mix(acc, Colors.Black, 0.10) : Mix(acc, Colors.White, 0.10));
            Put(r, "AccentPressed", dark ? Mix(acc, Colors.Black, 0.20) : Mix(acc, Colors.White, 0.20));
            Put(r, "AccentStroke", dark ? Mix(acc, Colors.White, 0.08) : Mix(acc, Colors.Black, 0.12));
            Put(r, "OnAccent", Ink); // ink letters on brass, in both modes
            Put(r, "WindowsAccent", SystemAccent()); // for the "Windows accent" choice in Appearance
            try
            {
                var wm = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Ui/wordmark-" + (dark ? "dark" : "light") + ".png"));
                wm.Freeze();
                r["Wordmark"] = wm;
            }
            catch { }

            if (dark)
            {
                Put(r, "WindowFill", Ink);
                Put(r, "TextPrimary", 0xFFFFFFFF);
                Put(r, "TextSecondary", 0xC8FFFFFF);
                Put(r, "TextTertiary", 0x8BFFFFFF);
                Put(r, "CardFill", 0x0DFFFFFF);
                Put(r, "CardStroke", 0x19000000);
                Put(r, "ControlFill", 0x0FFFFFFF);
                Put(r, "ControlFillHover", 0x15FFFFFF);
                Put(r, "ControlFillPressed", 0x08FFFFFF);
                Put(r, "ControlStroke", 0x12FFFFFF);
                Put(r, "SegmentFill", 0x08FFFFFF);
                Put(r, "SegmentSelected", 0x18FFFFFF);
                Put(r, "InputFill", 0x0FFFFFFF);
                Put(r, "InputFillHover", 0x15FFFFFF);
                Put(r, "InputFillFocused", 0xFF1C1C1C);
                Put(r, "InputUnderline", 0x8BFFFFFF);
                Put(r, "SwitchOffFill", 0x00000000);
                Put(r, "SwitchOffFillHover", 0x0FFFFFFF);
                Put(r, "SwitchOffStroke", 0xC8FFFFFF);
                Put(r, "SliderTrack", 0x8BFFFFFF);
                Put(r, "ThumbFill", 0xFF454545);
                Put(r, "ScrollThumb", 0x8BFFFFFF);
                Put(r, "NavHover", 0x0FFFFFFF);
                Put(r, "NavSelected", 0x0FFFFFFF);
                Put(r, "Divider", 0x15FFFFFF);
                Put(r, "Danger", 0xFFFF99A4);
            }
            else
            {
                Put(r, "WindowFill", Paper);
                Put(r, "TextPrimary", 0xE4000000);
                Put(r, "TextSecondary", 0x9E000000);
                Put(r, "TextTertiary", 0x72000000);
                Put(r, "CardFill", 0xB3FFFFFF);
                Put(r, "CardStroke", 0x0F000000);
                Put(r, "ControlFill", 0xB3FFFFFF);
                Put(r, "ControlFillHover", 0x80F9F9F9);
                Put(r, "ControlFillPressed", 0x4DF9F9F9);
                Put(r, "ControlStroke", 0x1A000000);
                Put(r, "SegmentFill", 0x06000000);
                Put(r, "SegmentSelected", 0xFFFFFFFF);
                Put(r, "InputFill", 0xB3FFFFFF);
                Put(r, "InputFillHover", 0x80F9F9F9);
                Put(r, "InputFillFocused", 0xFFFFFFFF);
                Put(r, "InputUnderline", 0x72000000);
                Put(r, "SwitchOffFill", 0x06000000);
                Put(r, "SwitchOffFillHover", 0x0F000000);
                Put(r, "SwitchOffStroke", 0x9E000000);
                Put(r, "SliderTrack", 0x72000000);
                Put(r, "ThumbFill", 0xFFFFFFFF);
                Put(r, "ScrollThumb", 0x72000000);
                Put(r, "NavHover", 0x09000000);
                Put(r, "NavSelected", 0x09000000);
                Put(r, "Divider", 0x0F000000);
                Put(r, "Danger", 0xFFC42B1C);
            }
        }

        /// <summary>
        /// Mica behind the whole window (Windows 11 22H2+). Needs a WindowChrome with GlassFrameThickness=-1
        /// and a transparent Background; falls back to the solid window color elsewhere.
        /// </summary>
        public static void EnableMica(Window w)
        {
            var hwnd = new WindowInteropHelper(w).EnsureHandle();
            int dark = Dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref dark, 4); // DWMWA_USE_IMMERSIVE_DARK_MODE
            int mica = 2;                                 // DWMSBT_MAINWINDOW
            bool ok = Environment.OSVersion.Version.Build >= 22621 && DwmSetWindowAttribute(hwnd, 38, ref mica, 4) == 0;
            if (ok)
            {
                HwndSource.FromHwnd(hwnd).CompositionTarget.BackgroundColor = Colors.Transparent;
                w.Background = Brushes.Transparent;
            }
            else
            {
                w.SetResourceReference(Control.BackgroundProperty, "WindowFill");
            }
        }
    }

    /// <summary>Binds a RadioButton to "property == parameter" (segmented controls, swatches).</summary>
    public sealed class EqualsConverter : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c)
        {
            return string.Equals(value == null ? "" : value.ToString(), p == null ? "" : p.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        public object ConvertBack(object value, Type t, object p, CultureInfo c)
        {
            return value is bool && (bool)value ? p : Binding.DoNothing;
        }
    }
}
