using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using PredictiveText.Ui;

namespace PredictiveText
{
    /// <summary>
    /// Settings → Report a problem: Export report saves a Markdown file in Documents\ຄໍານໍາ reports (version, Windows,
    /// what happened if written, settings without snippets, the app's error log) and shows it in its folder; the
    /// user sends it to the developer themselves. Nothing is sent by the app, and nothing typed is in it.
    /// </summary>
    internal partial class SettingsWindow
    {
        const string DeveloperEmail = "anousone.singsouvong@gmail.com";

        static string ReportsFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ຄໍານໍາ reports"); }
        }

        string BuildReport()
        {
            var sb = new StringBuilder();
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            sb.AppendLine("# ຄໍານໍາ - Lao Predictive Text: problem report");
            sb.AppendLine();
            sb.AppendLine("- When: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine("- Version: Beta " + version);
            sb.AppendLine("- Windows: " + Environment.OSVersion.VersionString + (Environment.Is64BitOperatingSystem ? " (64-bit)" : ""));
            sb.AppendLine("- App language: " + (s.UiLanguage == "lo" ? "Lao" : "English"));
            sb.AppendLine();
            sb.AppendLine("## What happened");
            sb.AppendLine();
            sb.AppendLine(string.IsNullOrWhiteSpace(ReportWhat.Text) ? "(not written)" : ReportWhat.Text.Trim());
            sb.AppendLine();
            sb.AppendLine("## Settings");
            sb.AppendLine();
            sb.AppendLine("```json");
            sb.AppendLine(SafeSettings());
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("## Error log (last 150 lines)");
            sb.AppendLine();
            string errors = Path.Combine(Paths.Dir, "errors.log");
            sb.AppendLine("```");
            if (File.Exists(errors)) foreach (string l in Tail(errors, 150)) sb.AppendLine(l);
            else sb.AppendLine("(no errors noted)");
            sb.AppendLine("```");
            return sb.ToString();
        }

        /// <summary>The settings file without snippets (they can hold personal text). Keys are never in it.</summary>
        static string SafeSettings()
        {
            try
            {
                var node = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Paths.Settings)) as System.Text.Json.Nodes.JsonObject;
                if (node == null) return "{}";
                node.Remove("Snippets");
                return node.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            }
            catch { return "(couldn't read the settings)"; }
        }

        static string[] Tail(string path, int lines)
        {
            try
            {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Encoding.UTF8))
                {
                    var all = r.ReadToEnd().Replace("\r\n", "\n").Split('\n');
                    return all.Skip(Math.Max(0, all.Length - lines)).ToArray();
                }
            }
            catch { return new[] { "(couldn't read " + Path.GetFileName(path) + ")" }; }
        }

        /// <summary>A Messenger chat with the developer (m.me link). Empty = no Messenger button.</summary>
        const string DeveloperMessenger = "";

        /// <summary>Saves the report and shows it in its folder; null if that failed (the reason is in ReportStatus).</summary>
        string SaveReport()
        {
            try
            {
                Directory.CreateDirectory(ReportsFolder);
                string path = Path.Combine(ReportsFolder, "report-" + DateTime.Now.ToString("yyyy-MM-dd-HHmmss") + ".md");
                File.WriteAllText(path, BuildReport(), new UTF8Encoding(false));
                try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = false }); } catch { }
                return path;
            }
            catch (Exception ex) { ReportStatus.Text = ex.Message; return null; }
        }

        void ReportExport_Click(object sender, RoutedEventArgs e)
        {
            string path = SaveReport();
            if (path != null) ReportStatus.Text = "✓ " + Localizer.T("Saved. Send this file to the developer") + ": " + path;
        }

        /// <summary>One click for testers: save the report, show the file, open a Messenger chat with the developer.</summary>
        void ReportMessenger_Click(object sender, RoutedEventArgs e)
        {
            string path = SaveReport();
            if (path == null) return;
            try { Process.Start(new ProcessStartInfo(DeveloperMessenger) { UseShellExecute = true }); } catch { }
            ReportStatus.Text = "✓ " + Localizer.T("Drag the report file into the Messenger chat that opened, and say what happened.");
        }

        async void UpdateCheck_Click(object sender, RoutedEventArgs e) { await Updater.CheckAsync(true); }

        void ReportCopyEmail_Click(object sender, RoutedEventArgs e)
        {
            try { Clipboard.SetText(DeveloperEmail); ReportStatus.Text = "✓ " + Localizer.T("Email address copied"); }
            catch (Exception ex) { ReportStatus.Text = ex.Message; }
        }
    }
}
