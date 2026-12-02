using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace PredictiveText.Ui
{
    /// <summary>
    /// English or Lao for the app's windows. The English stays in the XAML; <c>Ui\lao-ui.tsv</c> (embedded) holds
    /// "English TAB Lao" lines. <see cref="Apply"/> swaps every label of a window it finds in that list, and back.
    /// </summary>
    internal static class Localizer
    {
        static Dictionary<string, string> lao;
        static readonly ConditionalWeakTable<object, Dictionary<string, string>> originals = new ConditionalWeakTable<object, Dictionary<string, string>>();

        /// <summary>"en" or "lo".</summary>
        public static string Language = "en";

        static Dictionary<string, string> Lao
        {
            get
            {
                if (lao != null) return lao;
                var d = new Dictionary<string, string>();
                try
                {
                    var asm = System.Reflection.Assembly.GetExecutingAssembly();
                    string name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("lao-ui.tsv"));
                    if (name != null)
                        using (var s = asm.GetManifestResourceStream(name))
                        using (var r = new StreamReader(s, System.Text.Encoding.UTF8))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null)
                            {
                                if (line.StartsWith("#")) continue;
                                int tab = line.IndexOf('\t');
                                if (tab > 0) d[line.Substring(0, tab)] = line.Substring(tab + 1);
                            }
                        }
                }
                catch { }
                return lao = d;
            }
        }

        static string LaoOf(string english)
        {
            string t;
            return Lao.TryGetValue(english, out t) ? t : english;
        }

        /// <summary>The text in the current language (English when there's no Lao for it).</summary>
        public static string T(string english)
        {
            string t;
            return Language == "lo" && english != null && Lao.TryGetValue(english, out t) ? t : english;
        }

        /// <summary>Show <paramref name="root"/> (a window and everything in it) in the current language.</summary>
        public static void Apply(DependencyObject root)
        {
            // The switches' On / Off are inside their template, out of the walk's reach: they read these.
            if (Application.Current != null)
            {
                Application.Current.Resources["SwitchOnText"] = T("On");
                Application.Current.Resources["SwitchOffText"] = T("Off");
            }
            var seen = new HashSet<DependencyObject>();
            Walk(root, seen);
        }

        static void Walk(DependencyObject o, HashSet<DependencyObject> seen)
        {
            if (o == null || !seen.Add(o)) return;
            // Tag="keep": shown the same in every language (the language switch itself: English | ລາວ).
            if (o is FrameworkElement && (string)((FrameworkElement)o).Tag as string == "keep") return;
            var w = o as Window;
            if (w != null) w.Title = Swap(w, "Title", w.Title);
            var tb = o as TextBlock;
            if (tb != null && tb.Inlines.Count <= 1 && !string.IsNullOrEmpty(tb.Text) && !BindingOperations_IsBound(tb, TextBlock.TextProperty))
                tb.Text = Swap(tb, "Text", tb.Text);
            var cc = o as ContentControl;
            if (cc != null && cc.Content is string) cc.Content = Swap(cc, "Content", (string)cc.Content);
            var fe = o as FrameworkElement;
            if (fe != null && fe.ToolTip is string) fe.ToolTip = Swap(fe, "ToolTip", (string)fe.ToolTip);
            var box = o as TextBox;
            if (box != null && box.Tag is string) box.Tag = Swap(box, "Tag", (string)box.Tag); // placeholder text

            foreach (object child in LogicalTreeHelper.GetChildren(o))
            {
                var d = child as DependencyObject;
                if (d != null) Walk(d, seen);
            }
        }

        static bool BindingOperations_IsBound(DependencyObject o, DependencyProperty p)
        {
            return System.Windows.Data.BindingOperations.GetBindingExpressionBase(o, p) != null;
        }

        /// <summary>The text for <paramref name="key"/> of <paramref name="owner"/> in the current language, remembering its English.</summary>
        static string Swap(object owner, string key, string current)
        {
            var map = originals.GetOrCreateValue(owner);
            string english;
            if (!map.TryGetValue(key, out english))
            {
                // First visit: what's there now is the English, unless it's already one of our Lao texts.
                english = current;
                foreach (var kv in Lao) if (kv.Value == current) { english = kv.Key; break; }
                map[key] = english;
            }
            else if (current != english && current != LaoOf(english))
            {
                // The app changed it since (a status line): that's the new English.
                english = current;
                map[key] = english;
            }
            return T(english);
        }
    }
}
