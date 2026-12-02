using System;
using System.IO;
using System.Runtime.InteropServices;

namespace PredictiveText
{
    /// <summary>
    /// Makes the Windows selection color (Control Panel → Colors → Hilight) grey while the app runs, so a typed-in
    /// suggestion looks like pending grey text in every app that uses the system color. Session only (SetSysColors,
    /// never the registry): a crash or sign-out brings the old color back on its own. The old color is kept in a file
    /// so a restart after a crash still knows what to put back.
    /// </summary>
    internal static class SelectionColor
    {
        const int COLOR_HIGHLIGHT = 13, COLOR_HIGHLIGHTTEXT = 14;
        // COLORREF is 0x00BBGGRR.
        const int Grey = 0x7A7A7A, GreyText = 0xFFFFFF;
        static string Saved { get { return Path.Combine(Paths.Dir, "selection-color.txt"); } }
        static bool applied;

        [DllImport("user32.dll")] static extern int GetSysColor(int index);
        [DllImport("user32.dll")] static extern bool SetSysColors(int count, int[] elements, int[] colors);

        public static void Apply(bool grey)
        {
            try
            {
                if (grey) MakeGrey();
                else Restore();
            }
            catch { }
        }

        static void MakeGrey()
        {
            if (applied) return;
            int hl = GetSysColor(COLOR_HIGHLIGHT), ht = GetSysColor(COLOR_HIGHLIGHTTEXT);
            // Remember the real colors, unless the screen is already grey from a run that crashed.
            if (hl != Grey || !File.Exists(Saved)) File.WriteAllText(Saved, hl + " " + ht);
            SetSysColors(2, new[] { COLOR_HIGHLIGHT, COLOR_HIGHLIGHTTEXT }, new[] { Grey, GreyText });
            applied = true;
        }

        public static void Restore()
        {
            if (!File.Exists(Saved)) { applied = false; return; }
            try
            {
                var parts = File.ReadAllText(Saved).Split(' ');
                int hl = int.Parse(parts[0]), ht = int.Parse(parts[1]);
                SetSysColors(2, new[] { COLOR_HIGHLIGHT, COLOR_HIGHLIGHTTEXT }, new[] { hl, ht });
                File.Delete(Saved);
            }
            catch { }
            applied = false;
        }
    }
}
