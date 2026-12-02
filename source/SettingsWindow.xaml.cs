using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using PredictiveText.Ui;

namespace PredictiveText
{
    internal sealed class SnippetRow : INotifyPropertyChanged
    {
        string trigger, text;
        public event PropertyChangedEventHandler PropertyChanged;
        public string Trigger { get { return trigger; } set { trigger = value; Raise("Trigger"); } }
        public string Text { get { return text; } set { text = value; Raise("Text"); } }
        void Raise(string n) { if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(n)); }
    }

    internal partial class SettingsWindow : Window
    {
        readonly Engine engine;
        readonly Settings s;
        readonly ObservableCollection<string> excluded;
        readonly ObservableCollection<SnippetRow> snippets = new ObservableCollection<SnippetRow>();
        SuggestionWindow preview;
        public static bool DevForcePreview; // screenshots from DevShots: the window may not be active

        public SettingsWindow(Engine engine)
        {
            this.engine = engine;
            s = engine.Settings;
            InitializeComponent();
            DataContext = s;

            var icon = AppIconSource();
            AppIcon.Source = icon;
            BigIcon.Source = icon;
            Icon = icon;
            VersionText.Text = "Beta " + Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            if (string.IsNullOrEmpty(DeveloperMessenger)) ReportMessengerButton.Visibility = Visibility.Collapsed;
            // English or Lao (Settings → General → App language).
            Ui.Localizer.Language = Environment.GetEnvironmentVariable("PT_DEV_LANG") ?? s.UiLanguage; // PT_DEV_LANG: screenshots
            Loaded += delegate { Ui.Localizer.Apply(this); };
            // This beta has no AI helpers: their page isn't shown.
            if (!Features.Ai)
                foreach (var item in Nav.Items.OfType<ListBoxItem>().ToList())
                    if ((string)item.Tag == "Ai") Nav.Items.Remove(item);
            if (Native.HasUiAccess())
            {
                StartSupportTitle.Text = "Start menu support is on";
                StartSupportDesc.Text = "Suggestions also show in Start, Search and admin apps";
            }
            else
            {
                StartSupportTitle.Text = "Start menu support is off";
                StartSupportDesc.Text = "Windows hides other apps' windows behind Start. Run the installer and trust its certificate to turn this on.";
            }

            excluded = new ObservableCollection<string>(s.ExcludedApps);
            ExcludedList.ItemsSource = excluded;
            foreach (var kv in s.Snippets) AddRow(kv.Key, kv.Value);
            SnippetList.ItemsSource = snippets;

            SourceInitialized += delegate { Fluent.EnableMica(this); };
            s.PropertyChanged += OnSettingChanged;
            Activated += delegate { UpdatePreview(); };
            Deactivated += delegate { UpdatePreview(); };
            LocationChanged += delegate { UpdatePreview(); };
            SizeChanged += delegate { UpdatePreview(); };
            StateChanged += delegate
            {
                // WindowChrome windows hang over the screen edge when maximized.
                Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
                UpdatePreview();
            };
            Closed += delegate
            {
                s.PropertyChanged -= OnSettingChanged;
                if (preview != null) preview.Close();
            };
            RefreshLooks();
            InitLaoPage();
        }

        static ImageSource AppIconSource()
        {
            try
            {
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath))
                    return System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            catch { return null; }
        }

        void OnSettingChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "UiLanguage")
            {
                Ui.Localizer.Language = s.UiLanguage;
                Ui.Localizer.Apply(this);
            }
            RefreshLooks();
        }

        void RefreshLooks()
        {
            PositionHint.Text = s.Position == "Above"
                ? "Press ↑ to move into the bar, ← → to pick, Space to insert, ↓ to go back"
                : "Press ↓ to move into the bar, ← → to pick, Space to insert, ↑ to go back";
            var t = Theme.From(s);
            var ghost = new SolidColorBrush(Color.FromArgb(t.Ghost.A, 0xEE, 0xEE, 0xF4));
            GhostSample.Foreground = ghost;
            GhostHint.BorderBrush = ghost;
            GhostHintText.Foreground = ghost;
            GhostSample.Visibility = s.InlineCompletion ? Visibility.Visible : Visibility.Collapsed;
            GhostHint.Visibility = s.InlineCompletion && s.ShowGhostHint ? Visibility.Visible : Visibility.Collapsed;
            GhostHintText.Text = s.AcceptKeyLabel;
            if (preview != null && preview.SelfDrawn != t.SelfDrawn)
            {
                preview.Close(); // different kind of window; UpdatePreview makes the right one
                preview = null;
            }
            if (preview != null) preview.ApplyTheme(t);
            UpdatePreview();
        }

        // ---------- navigation ----------

        void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PageGeneral == null) return;
            string tag = (string)((ListBoxItem)Nav.SelectedItem).Tag;
            foreach (var p in new[] { PageGeneral, PageLanguages, PageAppearance, PageSnippets, PageAi, PageWords, PageLao, PageReport, PageAbout })
            {
                bool show = p.Name == "Page" + tag;
                if (show && p.Visibility != Visibility.Visible) Ui.Motion.Enter(p);
                p.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
            if (tag == "Words") RefreshWords();
            if (tag == "Ai") { RefreshAi(); RefreshCloud(); }
            if (tag == "Lao") RefreshMap();
            // The page that just became visible gets laid out first.
            Dispatcher.BeginInvoke(new Action(UpdatePreview), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ---------- live preview ----------

        void AppearanceScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) { UpdatePreview(); }

        /// <summary>Floats a real suggestion bar over the colorful preview card (only while you can see it).</summary>
        void UpdatePreview()
        {
            bool want = IsLoaded && (IsActive || DevForcePreview) && WindowState != WindowState.Minimized && PageAppearance.Visibility == Visibility.Visible;
            Point at = new Point(24, 70);
            if (want && !PageAppearance.IsAncestorOf(PreviewHost)) want = false;
            if (want)
            {
                var top = PreviewHost.TransformToAncestor(PageAppearance).Transform(at);
                want = top.Y >= 0 && top.Y + 48 <= PageAppearance.ViewportHeight;
            }
            if (!want)
            {
                if (preview != null) preview.HideOverlay();
                return;
            }
            var t = Theme.From(s);
            if (preview == null) preview = engine.CreatePreview(t);
            preview.ApplyTheme(t);
            var p = PreviewHost.PointToScreen(at);
            preview.ShowAtPoint((int)p.X, (int)p.Y);        }

        // ---------- ignored apps ----------

        void SaveExcluded()
        {
            s.ExcludedApps = excluded.ToList();
            s.Changed("ExcludedApps");
        }

        void AddExcluded(string name)
        {
            name = (name ?? "").Trim();
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            if (name.Length == 0 || excluded.Any(x => x.Equals(name, StringComparison.OrdinalIgnoreCase))) return;
            excluded.Add(name);
            SaveExcluded();
        }

        void AddExcluded_Click(object sender, RoutedEventArgs e)
        {
            AddExcluded(ExcludeBox.Text);
            ExcludeBox.Clear();
        }

        void ExcludeBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) AddExcluded_Click(sender, e);
        }

        void BrowseExcluded_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "Programs|*.exe", Title = "Pick an app to ignore" };
            if (dlg.ShowDialog(this) == true) AddExcluded(Path.GetFileNameWithoutExtension(dlg.FileName));
        }

        void RemoveExcluded_Click(object sender, RoutedEventArgs e)
        {
            excluded.Remove((string)((Button)sender).Tag);
            SaveExcluded();
        }

        // ---------- snippets ----------

        void AddRow(string trigger, string text)
        {
            var row = new SnippetRow { Trigger = trigger, Text = text };
            row.PropertyChanged += delegate { SaveSnippets(); };
            snippets.Add(row);
        }

        void SaveSnippets()
        {
            var d = new Dictionary<string, string>();
            foreach (var r in snippets)
                if (!string.IsNullOrWhiteSpace(r.Trigger)) d[r.Trigger.Trim()] = r.Text ?? "";
            s.Snippets = d;
            s.Changed("Snippets");
        }

        void AddSnippet_Click(object sender, RoutedEventArgs e)
        {
            AddRow(";", "");
        }

        void RemoveSnippet_Click(object sender, RoutedEventArgs e)
        {
            snippets.Remove((SnippetRow)((FrameworkElement)sender).DataContext);
            SaveSnippets();
        }

        // ---------- learned words ----------

        void RefreshWords()
        {
            var last = ChatImport.Last();
            ChatStatus.Text = last == null ? "" : "Learned from " + last.Messages.ToString("N0") + " messages in " + last.Threads + " chats: "
                + last.Words.Count.ToString("N0") + " words and " + last.Next.Values.Sum(m => m.Count).ToString("N0") + " word pairs.";
            ChatUndoButton.IsEnabled = last != null;
            WordCount.Text = engine.Model.WordCount.ToString("N0");
            var list = engine.Model.Learned(WordSearch.Text, 200);
            WordList.ItemsSource = list;
            WordsEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void WordSearch_TextChanged(object sender, TextChangedEventArgs e) { RefreshWords(); }

        async void ChatImport_Click(object sender, RoutedEventArgs e)
        {
            var pick = new Microsoft.Win32.OpenFolderDialog { Title = "The folder of your Instagram or Facebook data download" };
            if (pick.ShowDialog(this) != true) return;
            string folder = pick.FolderName;
            ChatImportButton.IsEnabled = false;
            ChatStatus.Text = "Reading your chats…";
            ChatImport.Counts counts = null;
            try
            {
                counts = await System.Threading.Tasks.Task.Run(() => ChatImport.Count(folder,
                    n => Dispatcher.BeginInvoke(new Action(() => ChatStatus.Text = "Reading your chats… " + n.ToString("N0") + " messages"))));
            }
            catch (Exception ex) { ChatStatus.Text = "Couldn't read that folder (" + ex.GetType().Name + ")."; }
            ChatImportButton.IsEnabled = true;
            if (counts == null) return;
            if (counts.Messages == 0) { ChatStatus.Text = "No messages found there. Pick the download's top folder (it has messages\\inbox inside)."; return; }
            ChatImport.Apply(engine.Model, counts);
            RefreshWords();
        }

        // What a backup holds (never the API keys: they only open on the PC and account that saved them).
        static readonly string[] BackupFiles = { "model.json", "lao.json", "chat-import.json", "claude-learned.json", "settings.json" };

        void Backup_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "ຄໍານໍາ backup|*.zip",
                FileName = "ຄໍານໍາ backup " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip",
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                engine.Model.Save();
                engine.LaoMemory.Save();
                s.Save();
                if (File.Exists(dlg.FileName)) File.Delete(dlg.FileName);
                using (var zip = System.IO.Compression.ZipFile.Open(dlg.FileName, System.IO.Compression.ZipArchiveMode.Create))
                    foreach (string f in BackupFiles)
                    {
                        string path = Path.Combine(Paths.Dir, f);
                        if (File.Exists(path)) zip.CreateEntryFromFile(path, f);
                    }
                MessageBox.Show(this, "Saved. On the other PC: Settings → Learned words → Restore…, and pick this file.", "ຄໍານໍາ", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show(this, "Couldn't save the backup: " + ex.Message, "ຄໍານໍາ", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        void Restore_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog { Filter = "ຄໍານໍາ backup|*.zip" };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                using (var zip = System.IO.Compression.ZipFile.OpenRead(dlg.FileName))
                {
                    var entries = zip.Entries.Where(en => BackupFiles.Contains(en.FullName)).ToList();
                    if (entries.Count == 0)
                    {
                        MessageBox.Show(this, "That file isn't a ຄໍານໍາ backup.", "ຄໍານໍາ", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    var r = MessageBox.Show(this, "Replace what it learned on this PC with the backup? ຄໍານໍາ restarts to load it.",
                        "ຄໍານໍາ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                    if (r != MessageBoxResult.Yes) return;
                    // Stop everything that saves, so the old data isn't written back over the restored files.
                    Program.Restoring = true;
                    engine.Model.NoSave = true;
                    engine.LaoMemory.NoSave = true;
                    foreach (var en in entries)
                    {
                        string path = Path.Combine(Paths.Dir, en.FullName);
                        en.ExtractToFile(path + ".restore", true);
                        File.Copy(path + ".restore", path, true);
                        File.Delete(path + ".restore");
                    }
                }
                Process.Start(new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, "--restarted") { UseShellExecute = true }); // through the shell: the Start-menu (uiAccess) build needs it
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Program.Restoring = false;
                engine.Model.NoSave = false;
                engine.LaoMemory.NoSave = false;
                MessageBox.Show(this, "Couldn't restore: " + ex.Message, "ຄໍານໍາ", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        void ChatUndo_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show(this, "Take back the words and word pairs learned from your chats? What it learned from your typing stays.",
                "ຄໍານໍາ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
            ChatImport.Undo(engine.Model);
            RefreshWords();
        }

        void ForgetWord_Click(object sender, RoutedEventArgs e)
        {
            engine.Model.Forget((string)((Button)sender).Tag);
            RefreshWords();
        }

        void Teach_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "Text files|*.txt;*.md;*.csv;*.log;*.srt|All files|*.*",
                Multiselect = true,
                Title = "Pick some of your own writing",
            };
            if (dlg.ShowDialog(this) != true) return;
            var files = dlg.FileNames;
            IsEnabled = false;
            Task.Run(() =>
            {
                foreach (string f in files)
                    try { engine.Model.LearnText(File.ReadAllText(f)); } catch { }
                try { engine.Model.Save(); } catch { }
            }).ContinueWith(_ => Dispatcher.BeginInvoke(new Action(delegate
            {
                IsEnabled = true;
                RefreshWords();
            })));
        }

        void ForgetAll_Click(object sender, RoutedEventArgs e)
        {
            var r = MessageBox.Show(this, "Forget every word and phrase it has learned from you?\nThis can't be undone.",
                "ຄໍານໍາ", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
            engine.Model.Clear();
            RefreshWords();
        }

        // ---------- about ----------

        void OpenData_Click(object sender, RoutedEventArgs e)
        {
            Process.Start("explorer.exe", "\"" + Paths.Dir + "\"");
        }

        // ---------- AI ----------

        // The download outlives this window (you can close Settings while it runs).
        static Task installTask;
        static double installProgress;
        static string installError;
        static System.Threading.CancellationTokenSource installCancel;

        void RefreshAi()
        {
            bool busy = installTask != null && !installTask.IsCompleted;
            AiProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            AiProgress.Value = installProgress;
            AiDownload.Visibility = AiEngine.Installed && !busy ? Visibility.Collapsed : Visibility.Visible;
            AiDownload.Content = busy ? "Cancel" : "Download (about 1 GB)";
            AiRemove.Visibility = AiEngine.Installed && !busy ? Visibility.Visible : Visibility.Collapsed;
            AiToggle.IsEnabled = AiEngine.Installed;
            if (busy)
            {
                AiStatus.Text = "Downloading… " + (int)(installProgress * 100) + "%";
                AiDetail.Text = "You can close this window; the download continues.";
            }
            else if (AiEngine.Installed)
            {
                AiStatus.Text = engine.Ai.Running ? "Installed · running" : "Installed";
                AiDetail.Text = (AiEngine.InstalledBytes / (1024 * 1024)) + " MB in " + AiEngine.Dir;
            }
            else
            {
                AiStatus.Text = installError != null ? "Download failed" : "Not installed";
                AiDetail.Text = installError ?? "Downloads the AI engine (llama.cpp, 19 MB) and the model (940 MB) from GitHub and Hugging Face.";
            }
        }

        async void AiDownload_Click(object sender, RoutedEventArgs e)
        {
            if (installTask != null && !installTask.IsCompleted)
            {
                installCancel.Cancel();
                return;
            }
            installError = null;
            installProgress = 0;
            installCancel = new System.Threading.CancellationTokenSource();
            var progress = new Progress<double>(p => { installProgress = p; if (IsLoaded) RefreshAi(); });
            installTask = AiEngine.Install(progress, installCancel.Token);
            RefreshAi();
            try
            {
                await installTask;
                s.AiEnabled = true;
            }
            catch (OperationCanceledException) { installError = "Cancelled."; }
            catch (Exception ex) { installError = ex.Message; }
            if (IsLoaded) RefreshAi();
        }

        void AiRemove_Click(object sender, RoutedEventArgs e)
        {
            s.AiEnabled = false;
            engine.Ai.Stop();
            AiEngine.Uninstall();
            RefreshAi();
        }

        void Welcome_Click(object sender, RoutedEventArgs e) { Program.ShowWelcome(); }

        void Diagnostics_Click(object sender, RoutedEventArgs e)
        {
            Trace.RecordFor(2);
            DiagButton.IsEnabled = false;
            DiagText.Text = "Recording until " + DateTime.Now.AddMinutes(2).ToShortTimeString() + ". Log: " + Trace.LogFile;
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            t.Tick += delegate
            {
                t.Stop();
                DiagButton.IsEnabled = true;
                DiagText.Text = "Done. Log saved to " + Trace.LogFile;
            };
            t.Start();
        }

        void Quit_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }
    }
}
