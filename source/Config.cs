using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;
using Microsoft.Win32;

namespace PredictiveText
{
    internal static class Paths
    {
        // PT_DEV_DIR: a copy of the data folder, for the --dev-type check (never your real files)
        public static readonly string Dir = Environment.GetEnvironmentVariable("PT_DEV_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PredictiveText");
        public static string Model { get { return Path.Combine(Dir, "model.json"); } }
        public static string Settings { get { return Path.Combine(Dir, "settings.json"); } }
    }

    /// <summary>Everything the Settings window edits. Saved to settings.json on every change.</summary>
    internal sealed class Settings : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        void Set<T>(ref T field, T value, [CallerMemberName] string name = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return;
            field = value;
            Changed(name);
        }
        public void Changed(string name = "")
        {
            if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name));
        }

        // ----- General -----
        bool enabled = true, tray, nextWord = true, inline = true, fullscreen = true;
        int max = 3;
        string position = "Below";
        public bool Enabled { get { return enabled; } set { Set(ref enabled, value); } }
        public bool ShowTrayIcon { get { return tray; } set { Set(ref tray, value); } }
        public bool PredictNextWord { get { return nextWord; } set { Set(ref nextWord, value); } }
        bool clickSuggestions;
        /// <summary>Clicking or arrowing onto a word opens the bar with its fixes / other tones. Off: the bar only shows while you type.</summary>
        public bool ClickSuggestions { get { return clickSuggestions; } set { Set(ref clickSuggestions, value); } }
        public bool InlineCompletion { get { return inline; } set { Set(ref inline, value); Changed("InlineChoice"); } }
        public bool DisableInFullscreen { get { return fullscreen; } set { Set(ref fullscreen, value); } }
        public int MaxSuggestions { get { return max; } set { Set(ref max, Math.Max(1, Math.Min(5, value))); } }
        /// <summary>Below | Above the text cursor.</summary>
        public string Position { get { return position; } set { Set(ref position, value); } }
        public List<string> ExcludedApps { get; set; } = new List<string> { "KeePass", "KeePassXC", "1Password", "Bitwarden", "mstsc", "vmconnect" };

        // ----- Appearance -----
        string style = "Acrylic", mode = "Auto", tint = "", corners = "Round", accent = "#B89B5E";
        int opacity = 70, ghostOpacity = 50;
        double fontSize = 14;
        /// <summary>Acrylic | Blur | Solid.</summary>
        public string Style { get { return style; } set { Set(ref style, value); } }
        /// <summary>Auto | Light | Dark.</summary>
        public string Mode { get { return mode; } set { Set(ref mode, value); } }
        /// <summary>#RRGGBB, or empty for the Windows default.</summary>
        public string Tint { get { return tint; } set { Set(ref tint, value ?? ""); } }
        /// <summary>How solid the tint is, 0-100.</summary>
        public int Opacity { get { return opacity; } set { Set(ref opacity, Math.Max(0, Math.Min(100, value))); } }
        /// <summary>Square | Small | Round.</summary>
        public string Corners { get { return corners; } set { Set(ref corners, value); } }
        /// <summary>System, or #RRGGBB.</summary>
        public string Accent { get { return accent; } set { Set(ref accent, value ?? "System"); } }
        string uiLanguage = "lo";
        /// <summary>Language of the app's own windows: "en" English or "lo" Lao.</summary>
        public string UiLanguage { get { return uiLanguage; } set { Set(ref uiLanguage, value == "lo" ? "lo" : "en"); } }
        /// <summary>The welcome screen has been shown (and its language choices applied).</summary>
        public int Welcomed { get; set; }
        /// <summary>The app version the welcome screen was last shown for: after each update it shows once more.</summary>
        public string WelcomedVersion { get; set; }
        /// <summary>1 = the ຄຳນຳ look has been applied once (brass accent instead of the Windows accent).</summary>
        public int Brand { get; set; } = 1;
        /// <summary>1 = "Fix English mistakes" was turned off once (it used to be on by default).</summary>
        public int FixOff { get; set; } = 1;
        public double FontSize { get { return fontSize; } set { Set(ref fontSize, Math.Max(10, Math.Min(22, Math.Round(value)))); } }
        string barFont = "Standard";
        /// <summary>Font of the suggestion bar: Standard (Segoe UI, Lao in Leelawadee UI), Noto (Noto Sans Lao) or Serif (Noto Serif Lao).</summary>
        public string BarFont { get { return barFont; } set { Set(ref barFont, value == "Noto" || value == "Serif" ? value : "Standard"); } }
        public int GhostOpacity { get { return ghostOpacity; } set { Set(ref ghostOpacity, Math.Max(15, Math.Min(100, value))); } }
        bool ghostHint = true, autocorrect = false; // "Fix English mistakes": off unless you turn it on (Frank)
        string density = "Standard";
        /// <summary>Offer a "fix sentence" item at the end of the bar (English).</summary>
        public bool Autocorrect { get { return autocorrect; } set { Set(ref autocorrect, value); } }
        string englishSpelling = "en-GB";
        /// <summary>English the checker follows: en-GB British (colour, organise) or en-US American (color, organize).</summary>
        public string EnglishSpelling { get { return englishSpelling; } set { Set(ref englishSpelling, value == "en-US" ? "en-US" : "en-GB"); } }
        /// <summary>Compact | Standard | Roomy — padding inside the bar.</summary>
        public string Density { get { return density; } set { Set(ref density, value); } }
        string inlineMode = "Overlay";
        /// <summary>Overlay (grey text drawn over the app) | Typed (typed into the app, selected, until you press the accept key).</summary>
        public string InlineMode { get { return inlineMode; } set { Set(ref inlineMode, value ?? "Overlay"); Changed("InlineChoice"); } }
        /// <summary>The one switch in Settings: Overlay (ghost text) | Typed (native) | Off.</summary>
        [JsonIgnore]
        public string InlineChoice
        {
            get { return !InlineCompletion ? "Off" : InlineMode; }
            set
            {
                if (value == "Off") InlineCompletion = false;
                else { InlineMode = value; InlineCompletion = true; }
                Changed("InlineChoice");
            }
        }
        string acceptKey = "RightDown";
        /// <summary>
        /// The key that finishes the grey word: RightDown (→, or ↓ when the bar is above the text) | ShiftRight |
        /// Right | Tab.
        /// </summary>
        public string AcceptKey { get { return acceptKey; } set { Set(ref acceptKey, value ?? "RightDown"); } }
        /// <summary>How the accept key is written in hints.</summary>
        [JsonIgnore]
        public string AcceptKeyLabel
        {
            get
            {
                switch (AcceptKey)
                {
                    case "ShiftRight": return "Shift →";
                    case "Right": return "→";
                    case "Tab": return "Tab";
                    default: return Position == "Above" ? "→ / ↓" : "→";
                }
            }
        }
        bool karaokeToLao = true;
        bool laoCheck = true;
        bool laoAutoFix = true;
        /// <summary>Offer to rewrite Lao typed in English letters ("khob jai") in Lao script (ຂອບໃຈ).</summary>
        public bool KaraokeToLao { get { return karaokeToLao; } set { Set(ref karaokeToLao, value); } }
        /// <summary>Check Lao spelling: a "fix" item in the bar for mistakes in Lao text (textbook rules).</summary>
        public bool LaoCheck { get { return laoCheck; } set { Set(ref laoCheck, value); } }
        /// <summary>Fix ໄ → ໃ in the everyday ໃ words right as you type (ໄຈ → ໃຈ).</summary>
        public bool LaoAutoFix { get { return laoAutoFix; } set { Set(ref laoAutoFix, value); } }

        // ---- per language (each also needs the general switch: Predict the next word, Inline completion) ----
        bool englishWords = true;
        /// <summary>English: word suggestions.</summary>
        public bool EnglishWords { get { return englishWords; } set { Set(ref englishWords, value); } }
        bool englishNextWord = true;
        /// <summary>English: the next-word guess.</summary>
        public bool EnglishNextWord { get { return englishNextWord; } set { Set(ref englishNextWord, value); } }
        bool englishInline = true;
        /// <summary>English: the grey inline word.</summary>
        public bool EnglishInline { get { return englishInline; } set { Set(ref englishInline, value); } }
        bool thaiWords = true;
        /// <summary>Thai: word suggestions.</summary>
        public bool ThaiWords { get { return thaiWords; } set { Set(ref thaiWords, value); } }
        bool thaiNextWord = true;
        /// <summary>Thai: the next-word guess.</summary>
        public bool ThaiNextWord { get { return thaiNextWord; } set { Set(ref thaiNextWord, value); } }
        bool thaiInline = true;
        /// <summary>Thai: the grey inline word.</summary>
        public bool ThaiInline { get { return thaiInline; } set { Set(ref thaiInline, value); } }
        string thaiMode = "Lao";
        /// <summary>When you type Thai letters: "Lao" = offer the Lao (อะไร → ຫຍັງ, เฮ็ด → ເຮັດ), "Thai" = predict Thai words.</summary>
        public string ThaiMode { get { return thaiMode; } set { Set(ref thaiMode, value == "Thai" ? "Thai" : "Lao"); } }
        [JsonIgnore]
        public bool ThaiToLao { get { return thaiMode != "Thai"; } }
        /// <summary>Switch to predicting Thai; if every Thai suggestion was off, turns them on (or nothing would show).</summary>
        public void PredictThai()
        {
            ThaiMode = "Thai";
            if (!ThaiWords && !ThaiNextWord && !ThaiInline) ThaiWords = ThaiNextWord = ThaiInline = true;
        }
        bool laoWords = true;
        /// <summary>Lao: word suggestions.</summary>
        public bool LaoWords { get { return laoWords; } set { Set(ref laoWords, value); } }
        bool laoNextWord = true;
        /// <summary>Lao: the next-word guess.</summary>
        public bool LaoNextWord { get { return laoNextWord; } set { Set(ref laoNextWord, value); } }
        bool laoInline = true;
        /// <summary>Lao: the grey inline word.</summary>
        public bool LaoInline { get { return laoInline; } set { Set(ref laoInline, value); } }

        /// <summary>Language of a word or text: 'l' Lao, 't' Thai, 'e' everything else (English).</summary>
        public static char LanguageOf(string s)
        {
            if (string.IsNullOrEmpty(s)) return 'e';
            for (int i = s.Length - 1; i >= 0; i--)
            {
                char ch = s[i];
                if (ch >= '\u0E80' && ch <= '\u0EFF') return 'l';
                if (ch >= '\u0E00' && ch <= '\u0E7F') return 't';
                if (char.IsLetter(ch)) return 'e';
            }
            return 'e';
        }
        public bool WordsFor(char lang) { return lang == 'l' ? LaoWords : lang == 't' ? ThaiWords && !ThaiToLao : EnglishWords; }
        public bool NextWordFor(char lang) { return PredictNextWord && (lang == 'l' ? LaoNextWord : lang == 't' ? ThaiNextWord && !ThaiToLao : EnglishNextWord); }
        public bool InlineFor(char lang) { return InlineCompletion && (lang == 'l' ? LaoInline : lang == 't' ? ThaiInline && !ThaiToLao : EnglishInline); }
        bool greySelection = true;
        /// <summary>Typed mode: turn the Windows selection color grey while the app runs (restored on quit).</summary>
        public bool GreySelection { get { return greySelection; } set { Set(ref greySelection, value); } }

        bool laoMarksRow = true, symbolsPalette = true;
        /// <summary>Lao keyboard: after a consonant, a row of its vowel and tone marks above the bar (ກ່ ກ້ ກິ …).</summary>
        public bool LaoMarksRow { get { return laoMarksRow; } set { Set(ref laoMarksRow, value); } }
        /// <summary>Lao keyboard: hold Shift on its own for the English keyboard's symbols (! @ # …).</summary>
        public bool SymbolsPalette { get { return symbolsPalette; } set { Set(ref symbolsPalette, value); } }

        bool checkForUpdates = true;
        /// <summary>Ask GitHub twice a day whether there's a newer version (asks you before updating).</summary>
        public bool CheckForUpdates { get { return checkForUpdates; } set { Set(ref checkForUpdates, value); } }

        bool countUsage = true;
        /// <summary>Count this PC (once per install, version and week; no name or ID, see UsageCount).</summary>
        public bool CountUsage { get { return countUsage; } set { Set(ref countUsage, value); } }
        /// <summary>What has been counted already, so this PC counts once.</summary>
        public bool CountedInstall { get; set; }
        public string CountedVersion { get; set; }
        public string CountedWeek { get; set; }

        bool aiEnabled;
        string aiScope = "ThaiLao";
        /// <summary>Use the on-device AI model for extra suggestions (once downloaded).</summary>
        public bool AiEnabled { get { return aiEnabled; } set { Set(ref aiEnabled, value); } }

        bool cloudLearning;
        string cloudRank = "", cloudLearnWith = "Opus";
        /// <summary>Learn online (Claude / Jev): ranks the bar's Lao options and learns from your picks. Off unless you turn it on.</summary>
        public bool CloudLearning { get { return cloudLearning; } set { Set(ref cloudLearning, value); } }
        /// <summary>What ranks the bar's options: "Jev", "Haiku" or "Opus" ("" = Jev when there's a Jev key, else Haiku).</summary>
        public string CloudRank { get { return cloudRank; } set { Set(ref cloudRank, value ?? ""); } }
        /// <summary>Which Claude model learns from your picks: "Haiku" or "Opus".</summary>
        public string CloudLearnWith { get { return cloudLearnWith; } set { Set(ref cloudLearnWith, value == "Haiku" ? "Haiku" : "Opus"); } }
        /// <summary>ThaiLao | All — which text the AI is asked about.</summary>
        public string AiScope { get { return aiScope; } set { Set(ref aiScope, value ?? "ThaiLao"); } }

        string shadowStyle = "Soft";
        int barGap = 6;
        /// <summary>None | Soft (our light shadow) | Windows (DWM's big one).</summary>
        public string ShadowStyle { get { return shadowStyle; } set { Set(ref shadowStyle, value ?? "Soft"); } }
        /// <summary>Space between the text line and the bar, in pixels (at 100% scaling).</summary>
        public int BarGap { get { return barGap; } set { Set(ref barGap, Math.Max(0, Math.Min(40, value))); } }
        /// <summary>The little key hint (the accept key) shown after the grey completion.</summary>
        public bool ShowGhostHint { get { return ghostHint; } set { Set(ref ghostHint, value); } }

        // ----- Snippets -----
        public Dictionary<string, string> Snippets { get; set; } = new Dictionary<string, string>
        {
            { ";email", "you@example.com" },
            { ";date", "{date}" },
            { ";time", "{time}" },
            { ";shrug", "¯\\_(ツ)_/¯" },
        };

        static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        public static Settings Load()
        {
            try
            {
                if (File.Exists(Paths.Settings))
                {
                    string json = File.ReadAllText(Paths.Settings);
                    var s = JsonSerializer.Deserialize<Settings>(json, Options) ?? new Settings();
                    // Saved before the ຄຳນຳ look: the Windows accent becomes the brand brass, once.
                    if (!json.Contains("\"Brand\"")) { if (s.Accent == "System") s.Accent = "#B89B5E"; s.Brand = 1; }
                    // "Fix English mistakes" used to be on by default: off once for everyone (they can turn it back on).
                    if (!json.Contains("\"FixOff\"")) { s.Autocorrect = false; s.FixOff = 1; }
                    // A built-in snippet once saved with the wrong text encoding (¯\_(ツ)_/¯ as "ÃƒÆ’…"): put it back.
                    var fresh = new Settings().Snippets;
                    if (s.Snippets != null)
                        foreach (var kv in fresh)
                        {
                            string v;
                            if (s.Snippets.TryGetValue(kv.Key, out v) && v != null && (v.Contains("Ã") || v.Contains("Â"))) s.Snippets[kv.Key] = kv.Value;
                        }
                    return s;
                }
            }
            catch { }
            // First start: Lao, or what was picked in setup.
            var first = new Settings();
            try
            {
                string f = Path.Combine(Path.GetDirectoryName(Paths.Settings), "setup-language.txt");
                if (File.Exists(f)) first.UiLanguage = File.ReadAllText(f).Trim();
            }
            catch { }
            return first;
        }

        public void Save()
        {
            try
            {
                string tmp = Paths.Settings + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
                File.Move(tmp, Paths.Settings, true);
            }
            catch { }
        }

        // ----- Start with Windows (lives in the registry, not the file) -----
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "PredictiveText";

        [JsonIgnore]
        public bool StartWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k != null && k.GetValue(RunName) != null;
            }
            set
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) k.SetValue(RunName, "\"" + Environment.ProcessPath + "\" --background");
                    else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
                }
                Changed();
            }
        }
    }

    /// <summary>The resolved colors and sizes the suggestion bar draws with.</summary>
    internal sealed class Theme
    {
        public string Backdrop;
        public Color Tint, Text, Selected, Accent, Border, Divider, Ghost;
        public double FontSize, CornerRadius;
        public bool Dark, GhostHint, NotoLao, SerifLao;
        public string AcceptLabel = "→";
        public string Density;
        /// <summary>none | soft | windows.</summary>
        public string Shadow;
        /// <summary>We draw the bar ourselves (anything but Windows' own shadow), see SuggestionWindow.</summary>
        public bool SelfDrawn { get { return Shadow != "windows"; } }
        public double Gap;

        public static bool SystemIsDark()
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
            catch { return false; }
        }

        public static Color SystemAccent(bool dark)
        {
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\DWM", "AccentColor", null);
                if (v is int)
                {
                    uint abgr = unchecked((uint)(int)v);
                    var c = Color.FromRgb((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16));
                    return dark ? Mix(c, Colors.White, 0.35) : c;
                }
            }
            catch { }
            return dark ? Color.FromRgb(0x60, 0xCD, 0xFF) : Color.FromRgb(0x00, 0x5F, 0xB8);
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }

        public static Color? Parse(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(hex.StartsWith("#") ? hex : "#" + hex);
                return Color.FromRgb(c.R, c.G, c.B);
            }
            catch { return null; }
        }

        static Color A(Color c, double alpha) { return Color.FromArgb((byte)Math.Round(255 * alpha), c.R, c.G, c.B); }

        public static Theme From(Settings s)
        {
            string mode = (s.Mode ?? "Auto").ToLowerInvariant();
            bool dark = mode == "dark" || (mode != "light" && SystemIsDark());
            Color? custom = Parse(s.Tint);
            Color tint = custom ?? (dark ? Color.FromRgb(0x20, 0x20, 0x20) : Color.FromRgb(0xF3, 0xF3, 0xF3));
            // Text follows the tint's brightness when you pick your own color, otherwise light/dark mode.
            bool darkSurface = custom.HasValue ? (0.299 * tint.R + 0.587 * tint.G + 0.114 * tint.B) < 140 : dark;
            Color text = darkSurface ? Colors.White : Color.FromRgb(0x1A, 0x1A, 0x1A);
            string backdrop = (s.Style ?? "Acrylic").ToLowerInvariant();

            return new Theme
            {
                Dark = darkSurface,
                Backdrop = backdrop,
                Tint = A(tint, backdrop == "solid" ? 1 : s.Opacity / 100.0),
                Text = text,
                Selected = A(text, darkSurface ? 0.12 : 0.07),
                Border = A(text, darkSurface ? 0.16 : 0.10),
                Divider = A(text, darkSurface ? 0.14 : 0.10),
                Ghost = A(Color.FromRgb(0x8A, 0x8A, 0x8A), s.GhostOpacity / 100.0),
                Accent = Parse(s.Accent) ?? SystemAccent(darkSurface),
                GhostHint = s.ShowGhostHint,
                AcceptLabel = s.AcceptKeyLabel,
                Density = s.Density ?? "Standard",
                Shadow = (s.ShadowStyle ?? "Soft").ToLowerInvariant(),
                Gap = s.BarGap,
                FontSize = s.FontSize,
                NotoLao = s.BarFont == "Noto",
                SerifLao = s.BarFont == "Serif",
                CornerRadius = s.Corners == "Square" ? 0 : s.Corners == "Small" ? 4 : 8,
            };
        }
    }
}
