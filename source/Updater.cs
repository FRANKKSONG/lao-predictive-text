using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PredictiveText.Ui;

namespace PredictiveText
{
    /// <summary>
    /// Updates from the project's GitHub releases. A while after start and then twice a day it asks GitHub for the
    /// newest release (nothing about you is sent: one request with the app's version). When there's a newer one it
    /// asks you; on yes it downloads the setup, checks that it's signed with the same certificate as this app and
    /// unchanged, and runs it (Windows asks for admin, setup does the rest).
    /// </summary>
    internal static class Updater
    {
        /// <summary>
        /// owner/repo on GitHub, checked in this order; the newest release found wins. The first is a public repo that
        /// only holds installers (so the code repo can go private later); the second is the code repo, where releases
        /// were published before. A repo that doesn't exist (yet) or is private just answers "not found" and is skipped.
        /// </summary>
        public static readonly string[] Repos = { "FRANKKSONG/lao-predictive-text-releases", "FRANKKSONG/lao-predictive-text" };

        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        static DispatcherTimer timer;
        static string skipped; // a version you said "not now" to: not asked again until the next start
        static bool busy;

        public static void Start(Settings settings)
        {
            if (Repos.Length == 0) return;
            timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            timer.Tick += async delegate
            {
                timer.Interval = TimeSpan.FromHours(12);
                if (settings.CheckForUpdates) await CheckAsync(false);
            };
            timer.Start();
        }

        sealed class Release { public Version Version; public string Url, Name, Notes; }

        /// <summary>The newest release in any of <see cref="Repos"/>. Throws only when none could be asked (offline).</summary>
        static async Task<Release> LatestAsync()
        {
            Release best = null;
            Exception last = null;
            bool any = false;
            foreach (string repo in Repos)
            {
                try
                {
                    var r = await LatestAsync(repo);
                    any = true;
                    if (r != null && (best == null || r.Version > best.Version)) best = r;
                }
                catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound) { any = true; }
                catch (Exception ex) { last = ex; Trace.Log("update check (" + repo + ") failed: " + ex.Message); }
            }
            if (!any && last != null) throw last;
            return best;
        }

        static async Task<Release> LatestAsync(string repo)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PredictiveText-Updater/" + Current.ToString(3));
                http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                string json = await http.GetStringAsync("https://api.github.com/repos/" + repo + "/releases/latest");
                using (var doc = JsonDocument.Parse(json))
                {
                    var root = doc.RootElement;
                    string tag = root.GetProperty("tag_name").GetString() ?? "";
                    Version v;
                    if (!Version.TryParse(tag.TrimStart('v', 'V').Split('-')[0], out v)) return null;
                    foreach (var a in root.GetProperty("assets").EnumerateArray())
                    {
                        string name = a.GetProperty("name").GetString() ?? "";
                        if (name.StartsWith("PredictiveText-Setup-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            return new Release
                            {
                                Version = v, Name = name, Url = a.GetProperty("browser_download_url").GetString(),
                                Notes = root.TryGetProperty("body", out var b) ? b.GetString() : null,
                            };
                    }
                    return null;
                }
            }
        }

        /// <summary>Look for a newer version. <paramref name="manual"/>: you asked (Settings), so also say when there's none.</summary>
        public static async Task CheckAsync(bool manual)
        {
            if (busy || Repos.Length == 0) return;
            busy = true;
            try
            {
                Release r;
                try { r = await LatestAsync(); }
                catch (Exception ex)
                {
                    Trace.Log("update check failed: " + ex.Message);
                    if (manual) Say(Localizer.T("Couldn't check for updates. Are you online?"));
                    return;
                }
                if (r == null || r.Version.ToString(3) == Current.ToString(3) || r.Version < Current)
                {
                    if (manual) Say(Localizer.T("You have the newest version") + " (" + Current.ToString(3) + ")");
                    return;
                }
                if (!manual && skipped == r.Version.ToString()) return;
                string question = Localizer.T("A new version of ຄໍານໍາ is ready") + ": " + r.Version.ToString(3)
                    + "\n" + Localizer.T("You have") + " " + Current.ToString(3) + ".\n\n" + Localizer.T("Update now?");
                if (MessageBox.Show(question, "ຄໍານໍາ", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                {
                    skipped = r.Version.ToString();
                    return;
                }
                string file;
                try { file = await DownloadAsync(r); }
                catch (Exception ex) { Say(Localizer.T("The download didn't work") + ": " + ex.Message); return; }
                if (!SignedLikeMe(file))
                {
                    try { File.Delete(file); } catch { }
                    Say(Localizer.T("The downloaded setup isn't signed by the developer, so it wasn't run."));
                    return;
                }
                // Setup asks for admin, closes this app and installs over it.
                try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
                catch (Exception ex) { Say(ex.Message); }
            }
            finally { busy = false; }
        }

        static async Task<string> DownloadAsync(Release r)
        {
            string dir = Path.Combine(Path.GetTempPath(), "PredictiveText-Update");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, Path.GetFileName(r.Name));
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("PredictiveText-Updater/" + Current.ToString(3));
                using (var s = await http.GetStreamAsync(r.Url))
                using (var f = File.Create(file))
                    await s.CopyToAsync(f);
            }
            return file;
        }

        static void Say(string text) { MessageBox.Show(text, "ຄໍານໍາ", MessageBoxButton.OK, MessageBoxImage.Information); }

        // ---------- is the download really the developer's, and unchanged? ----------

        /// <summary>
        /// Signed with the same certificate as this app, and the file matches its signature. The certificate is
        /// self-made, so Windows may not trust it as a publisher (that's fine here: we compare it with our own).
        /// </summary>
        static bool SignedLikeMe(string file)
        {
            try
            {
                string mine = new X509Certificate2(X509Certificate.CreateFromSignedFile(Environment.ProcessPath)).Thumbprint;
                string theirs = new X509Certificate2(X509Certificate.CreateFromSignedFile(file)).Thumbprint;
                if (!string.Equals(mine, theirs, StringComparison.OrdinalIgnoreCase)) return false;
                uint result = (uint)Verify(file);
                // 0 = trusted; CERT_E_UNTRUSTEDROOT / CERT_E_CHAINING = intact but the self-made certificate isn't in
                // this PC's trusted list. Anything else (a changed file: TRUST_E_BAD_DIGEST) is refused.
                return result == 0 || result == 0x800B0109 || result == 0x800B010A;
            }
            catch { return false; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WinTrustFileInfo { public int cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WinTrustData
        {
            public int cbStruct; public IntPtr pPolicyCallbackData, pSIPClientData; public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile; public uint dwStateAction; public IntPtr hWVTStateData; public string pwszURLReference;
            public uint dwProvFlags, dwUIContext; public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", CharSet = CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref WinTrustData data);

        static int Verify(string path)
        {
            var info = new WinTrustFileInfo { cbStruct = Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = path };
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            try
            {
                Marshal.StructureToPtr(info, pFile, false);
                var data = new WinTrustData
                {
                    cbStruct = Marshal.SizeOf<WinTrustData>(),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwProvFlags = 0x1000,    // WTD_CACHE_ONLY_URL_RETRIEVAL: no network
                };
                return WinVerifyTrust(new IntPtr(-1), new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"), ref data);
            }
            finally
            {
                Marshal.DestroyStructure<WinTrustFileInfo>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }
}
