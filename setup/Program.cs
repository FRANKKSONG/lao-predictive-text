using System;
using System.IO;
using System.Linq;
using System.Windows;
using PredictiveText.Ui;

namespace PredictiveText.Setup
{
    internal static class Program
    {
        /// <summary>
        /// Installer by default; uninstaller when started as Uninstall.exe or with --uninstall
        /// (add --quiet to skip the window, e.g. from scripts).
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {
            var lang = args.FirstOrDefault(a => a == "--lang=lo" || a == "--lang=en");
            if (lang != null) Installer.ForcedLanguage = lang.Substring(7);
            bool uninstall = args.Contains("--uninstall") || Path.GetFileName(Installer.Me).StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase);
            if (args.Contains("--quiet"))
            {
                if (uninstall) Installer.Uninstall(args.Contains("--delete-data"));
                else Installer.Install(!args.Contains("--no-startup"));
                return;
            }
            var app = new Application();
            Fluent.Install(app);
            // "--dev-render out.png": draws the window to a picture and quits (checks it opens on this Windows).
            int r = Array.IndexOf(args, "--dev-render");
            if (r >= 0 && r + 1 < args.Length)
            {
                var win = new SetupWindow(uninstall) { ShowActivated = false, Left = -10000, Top = -10000 };
                win.ContentRendered += delegate
                {
                    var fe = (FrameworkElement)win.Content;
                    var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)fe.ActualWidth, (int)fe.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    bmp.Render(fe);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                    using (var f = File.Create(args[r + 1])) enc.Save(f);
                    File.WriteAllText(args[r + 1] + ".txt", "runtime installed: " + Installer.HasRuntime());
                    app.Shutdown();
                };
                app.Run(win);
                return;
            }
            app.Run(new SetupWindow(uninstall));
        }
    }
}
