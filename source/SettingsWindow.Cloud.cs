using System;
using System.Windows;
using System.Windows.Controls;

namespace PredictiveText
{
    /// <summary>Settings → AI: "Learn online (Claude, Jev)".</summary>
    internal partial class SettingsWindow
    {
        bool cloudHooked, cloudLoading;
        string keyNote;

        void RefreshCloud()
        {
            if (!cloudHooked)
            {
                cloudHooked = true;
                Action onStatus = () => Dispatcher.BeginInvoke(new Action(RefreshCloud));
                engine.Cloud.StatusChanged += onStatus;
                Closed += delegate { engine.Cloud.StatusChanged -= onStatus; };
            }
            cloudLoading = true;
            string rank = string.IsNullOrEmpty(s.CloudRank) ? (CloudLearner.HasJevKey ? "Jev" : "Haiku") : s.CloudRank;
            RankJev.IsChecked = rank == "Jev";
            RankHaiku.IsChecked = rank == "Haiku";
            RankOpus.IsChecked = rank == "Opus";
            LearnHaiku.IsChecked = s.CloudLearnWith == "Haiku";
            LearnOpus.IsChecked = s.CloudLearnWith != "Haiku";
            cloudLoading = false;
            string keys = "Claude key: " + (CloudLearner.HasKey ? "saved" : "none") + " · Jev key: " + (CloudLearner.HasJevKey ? "saved" : "none") + ".";
            if (rank == "Jev" && !CloudLearner.HasJevKey) keys += " (No Jev key: Haiku ranks.)";
            int learned = engine.Cloud.LearnedCount;
            CloudStatus.Text = (keyNote != null ? keyNote + "  " : "") + keys + "  " + (s.CloudLearning ? engine.Cloud.Status : "Off")
                               + (learned > 0 ? "  ·  " + learned + " things learned so far" : "");
        }

        void Cloud_Toggled(object sender, RoutedEventArgs e) { if (IsLoaded) RefreshCloud(); }

        void Cloud_Choice(object sender, RoutedEventArgs e)
        {
            if (cloudLoading || !IsLoaded) return;
            var parts = ((string)((FrameworkElement)sender).Tag).Split(':');
            if (parts[0] == "rank") s.CloudRank = parts[1]; else s.CloudLearnWith = parts[1];
            RefreshCloud();
        }

        async void CloudKey_Save(object sender, RoutedEventArgs e)
        {
            string slot = (string)((FrameworkElement)sender).Tag;
            var box = slot == CloudLearner.JevSlot ? JevKey : CloudKey;
            if (box.Password.Trim().Length == 0) { keyNote = "Paste the key into the box first."; RefreshCloud(); return; }
            CloudLearner.SaveKey(slot, box.Password);
            box.Clear();
            string name = slot == CloudLearner.JevSlot ? "Jev" : "Claude";
            keyNote = "Checking the " + name + " key…";
            RefreshCloud();
            // A free check (it lists the models): you know right away if the key works.
            string problem = await engine.Cloud.CheckKey(slot);
            keyNote = problem == null ? "The " + name + " key works." : "The " + name + " key: " + problem + ".";
            RefreshCloud();
        }

        void Cloud_Undo(object sender, RoutedEventArgs e)
        {
            int n = engine.Cloud.LearnedCount;
            if (n == 0) { RefreshCloud(); return; }
            var r = MessageBox.Show(this, "Take back the " + n + " things it learned online (spellings and word pairs)? What you taught yourself stays.",
                "ຄໍານໍາ", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r == MessageBoxResult.Yes) engine.Cloud.UndoAll();
            RefreshCloud();
        }
    }
}
