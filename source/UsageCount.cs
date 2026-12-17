using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace PredictiveText
{
    /// <summary>
    /// Counts how many PCs use the app, without knowing who. It downloads a tiny file from the project's GitHub page,
    /// and GitHub's own download counter goes up by one: install.txt once per PC, version-X.txt once per version and
    /// week-YYYY-WNN.txt once in a week the app runs. The requests carry no name, no ID and nothing typed.
    /// Off: Settings → General → Count this PC. tools\usage.ps1 shows the numbers.
    /// </summary>
    internal static class UsageCount
    {
        /// <summary>The first version whose welcome screen tells you about the counting: nothing is counted before you've seen it.</summary>
        static readonly Version Told = new Version(0, 38, 72);
        const string Tag = "usage-count";

        static DispatcherTimer timer;
        static bool busy;

        public static void Start(Settings settings)
        {
            if (Environment.GetEnvironmentVariable("PT_DEV_DIR") != null) return; // test copies don't count
            timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
            timer.Tick += async delegate { await TickAsync(settings); };
            timer.Start();
        }

        public static string Week(DateTime day)
        {
            return ISOWeek.GetYear(day).ToString("0000", CultureInfo.InvariantCulture) + "-W" + ISOWeek.GetWeekOfYear(day).ToString("00", CultureInfo.InvariantCulture);
        }

        static async Task TickAsync(Settings s)
        {
            Version seen;
            if (busy || !s.CountUsage || !Version.TryParse(s.WelcomedVersion ?? "", out seen) || seen < Told) return;
            busy = true;
            try
            {
                string version = Updater.Current.ToString(3), week = Week(DateTime.Now);
                if (!s.CountedInstall && await HitAsync("install.txt")) { s.CountedInstall = true; s.Save(); }
                if (s.CountedVersion != version && await HitAsync("version-" + version + ".txt")) { s.CountedVersion = version; s.Save(); }
                if (s.CountedWeek != week && await HitAsync("week-" + week + ".txt")) { s.CountedWeek = week; s.Save(); }
            }
            catch (Exception ex)
            {
                // Offline, or GitHub is busy: again in a while.
                Trace.Log("usage count failed: " + ex.Message);
                timer.Interval = TimeSpan.FromHours(1);
            }
            finally { busy = false; }
        }

        /// <summary>One download of a counter file. False: no such file (a test build that was never released).</summary>
        internal static async Task<bool> HitAsync(string file)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PredictiveText");
                foreach (string repo in Updater.Repos)
                    using (var r = await http.GetAsync("https://github.com/" + repo + "/releases/download/" + Tag + "/" + file))
                    {
                        if (r.IsSuccessStatusCode) return true;
                        if (r.StatusCode != HttpStatusCode.NotFound) r.EnsureSuccessStatusCode();
                    }
            }
            timer.Interval = TimeSpan.FromHours(12); // not there: no need to ask every few minutes
            return false;
        }
    }
}
