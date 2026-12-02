using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PredictiveText.Setup
{
    /// <summary>
    /// Removes the Predictive Text keyboard (tip\PredictiveTip.cpp) that versions 1.9.0 – 1.9.2 installed, and puts back
    /// the English / Thai / Lao keyboards it replaced. The keyboard is retired: most apps didn't show its grey text.
    /// </summary>
    internal static class Keyboard
    {
        const string Clsid = "{5B32111F-169B-486F-9D03-CD66FAA987A6}";
        const string Profile = "{14E2602F-D97E-435D-9153-E6AF6AFA38EA}";
        static readonly Dictionary<string, string> Languages = new Dictionary<string, string> { { "en", "0409" }, { "th", "041E" }, { "lo", "0454" } };
        static readonly string[] Dlls = { "PredictiveTextTip64.dll", "PredictiveTextTip32.dll" };
        static string Backup { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PredictiveText", "keyboards-replaced.txt"); } }

        [DllImport("input.dll", CharSet = CharSet.Unicode)] static extern bool InstallLayoutOrTip(string list, uint flags);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool MoveFileEx(string from, string to, int flags);
        const uint ILOT_UNINSTALL = 1;
        const int MOVEFILE_DELAY_UNTIL_REBOOT = 4;

        static string Regsvr(bool is64)
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            return Path.Combine(win, is64 ? "System32" : "SysWOW64", "regsvr32.exe");
        }

        static int Run(string exe, string args)
        {
            using (var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true }))
            {
                p.WaitForExit(15000);
                return p.HasExited ? p.ExitCode : -1;
            }
        }

        /// <summary>Your keyboards, as "0409:00000409" / "0409:{clsid}{profile}", from the language list in Settings.</summary>
        static List<string> UserKeyboards()
        {
            var list = new List<string>();
            using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile"))
                if (root != null)
                    foreach (string lang in root.GetSubKeyNames())
                        using (var k = root.OpenSubKey(lang))
                            foreach (string v in k.GetValueNames())
                                if (v.Length > 5 && v[4] == ':') list.Add(v);
            return list;
        }

        static IEnumerable<string> OurKeyboards(IEnumerable<string> langIds)
        {
            return langIds.Select(id => id + ":" + Clsid + Profile);
        }

        public static void Uninstall(string dir)
        {
            // Your previous keyboards first, so you're never left without one.
            if (File.Exists(Backup))
            {
                foreach (string k in File.ReadAllLines(Backup)) if (k.Length > 5) InstallLayoutOrTip(k, 0);
                try { File.Delete(Backup); } catch { }
            }
            foreach (string id in OurKeyboards(Languages.Values)) InstallLayoutOrTip(id, ILOT_UNINSTALL);
            // Never leave a language with no keyboard at all.
            if (UserKeyboards().Count == 0) InstallLayoutOrTip("0409:00000409", 0);

            string dll64 = Path.Combine(dir, Dlls[0]), dll32 = Path.Combine(dir, Dlls[1]);
            if (File.Exists(dll64)) Run(Regsvr(true), "/u /s \"" + dll64 + "\"");
            if (File.Exists(dll32) && Environment.Is64BitOperatingSystem) Run(Regsvr(false), "/u /s \"" + dll32 + "\"");
            foreach (string f in Directory.Exists(dir) ? Directory.GetFiles(dir, "PredictiveTextTip*") : new string[0])
                try { File.Delete(f); } catch { MoveFileEx(f, null, MOVEFILE_DELAY_UNTIL_REBOOT); }
        }
    }
}
