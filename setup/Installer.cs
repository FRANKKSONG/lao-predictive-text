using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using Microsoft.Win32;

namespace PredictiveText.Setup
{
    /// <summary>
    /// Installs to Program Files (needed for uiAccess), with a Start menu shortcut, an Apps &amp; Features entry,
    /// and optionally a Run value so it starts hidden at sign-in. When the app's certificate is trusted it
    /// installs the uiAccess build, which can show above Start and Search.
    /// </summary>
    internal static class Installer
    {
        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Predictive Text");
        public static string AppExe { get { return Path.Combine(Dir, "PredictiveText.exe"); } }
        static string UninstallExe { get { return Path.Combine(Dir, "Uninstall.exe"); } }
        static string BackgroundLink { get { return Path.Combine(Dir, "Start in background.lnk"); } }
        static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "ຄໍານໍາ - Lao Predictive Text.lnk"); } }
        // Start menu entries under earlier names.
        static readonly string[] OldShortcuts = { "Predictive Text.lnk", "ຄຳນຳ Predictive Text.lnk", "ຄຳນຳ - Lao Predictive Text.lnk" };
        static void RemoveOldShortcuts()
        {
            foreach (string n in OldShortcuts) try { File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), n)); } catch { }
        }
        static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PredictiveText");
        // Where versions up to 1.2.0 were installed (per user).
        static readonly string OldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Predictive Text");

        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\PredictiveText";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "PredictiveText";

        /// <summary>Setup's language: "lo" Lao (the default) or "en" English (when run from the project folder).</summary>
        public static string Language = "lo";
        /// <summary>"--lang=lo" / "--lang=en" on the command line (for checking the window in either language).</summary>
        public static string ForcedLanguage;
        /// <summary>The words for the setup's language.</summary>
        public static string L(string english, string lao) { return Language == "lo" ? lao : english; }

        /// <summary>Started from inside the source project (development on this PC): English.</summary>
        public static bool RunFromProject()
        {
            try
            {
                for (var d = new DirectoryInfo(Path.GetDirectoryName(Me)); d != null; d = d.Parent)
                    if (File.Exists(Path.Combine(d.FullName, "source", "PredictiveText.csproj"))) return true;
            }
            catch { }
            return false;
        }

        public static string Version { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        public static bool IsInstalled { get { return File.Exists(AppExe) || File.Exists(Path.Combine(OldDir, "PredictiveText.exe")); } }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        static X509Certificate2 Certificate()
        {
            using (var s = Resource("cert.cer"))
            using (var m = new MemoryStream())
            {
                s.CopyTo(m);
                return new X509Certificate2(m.ToArray());
            }
        }

        /// <summary>Is the app's signing certificate in this PC's Trusted Root store? (Windows requires it for uiAccess.)</summary>
        public static bool CertificateTrusted()
        {
            try
            {
                string thumb = Certificate().Thumbprint;
                using (var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine))
                {
                    store.Open(OpenFlags.ReadOnly);
                    return store.Certificates.Find(X509FindType.FindByThumbprint, thumb, false).Count > 0;
                }
            }
            catch { return false; }
        }

        /// <summary>Adds the app's certificate to this PC's Trusted Root store (setup runs as admin), for Start menu support.</summary>
        public static void TrustCertificate()
        {
            using (var store = new X509Store(StoreName.Root, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadWrite);
                store.Add(Certificate());
            }
        }

        /// <summary>Opens the certificate in Windows' own viewer, where you can choose Install Certificate.</summary>
        public static void ShowCertificate()
        {
            string path = Path.Combine(Path.GetTempPath(), "PredictiveText-Certificate.cer");
            using (var s = Resource("cert.cer"))
            using (var f = File.Create(path))
                s.CopyTo(f);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }

        /// <summary>Ask a running copy to quit (it saves what it learned), then make sure it's gone.</summary>
        static void StopRunning()
        {
            try
            {
                using (var ev = EventWaitHandle.OpenExisting("PredictiveText.Quit")) ev.Set();
            }
            catch { }
            var deadline = DateTime.Now.AddSeconds(4);
            while (DateTime.Now < deadline && Process.GetProcessesByName("PredictiveText").Length > 0) Thread.Sleep(100);
            foreach (var p in Process.GetProcessesByName("PredictiveText"))
                try { p.Kill(); p.WaitForExit(2000); } catch { }
            RestoreSelectionColor();
            // The optional AI helper (llama-server) normally exits with the app; make sure ours is gone.
            foreach (var p in Process.GetProcessesByName("llama-server"))
                try
                {
                    if (p.MainModule.FileName.StartsWith(AiDir, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(2000); }
                }
                catch { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetSysColors(int count, int[] elements, int[] colors);

        /// <summary>If the app was killed while it had the Windows selection color grey, put the user's color back.</summary>
        static void RestoreSelectionColor()
        {
            string saved = Path.Combine(DataDir, "selection-color.txt");
            try
            {
                if (!File.Exists(saved)) return;
                var parts = File.ReadAllText(saved).Split(' ');
                SetSysColors(2, new[] { 13, 14 }, new[] { int.Parse(parts[0]), int.Parse(parts[1]) });
                File.Delete(saved);
            }
            catch { }
        }

        // Downloaded AI add-on (Settings → AI), about 1 GB.
        static readonly string AiDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PredictiveText");

        /// <summary>This setup program's own file.</summary>
        public static string Me { get { return Process.GetCurrentProcess().MainModule.FileName; } }

        const string RuntimeUrl = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe";

        /// <summary>Is the .NET Desktop Runtime 8 or newer (x64) installed? The app needs it.</summary>
        public static bool HasRuntime()
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(dir)) return false;
            foreach (string v in Directory.GetDirectories(dir))
            {
                int major;
                string name = Path.GetFileName(v);
                int dot = name.IndexOf('.');
                if (int.TryParse(dot > 0 ? name.Substring(0, dot) : name, out major) && major >= 8) return true;
            }
            return false;
        }

        /// <summary>Downloads Microsoft's .NET 8 Desktop Runtime installer (about 55 MB) and runs it quietly.</summary>
        static void InstallRuntime(Action<string> status)
        {
            // A new folder of its own, so nothing already in Temp can stand in for the download.
            string folder = Path.Combine(Path.GetTempPath(), "PredictiveText-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "windowsdesktop-runtime-8-win-x64.exe");
            try
            {
                if (status != null) status(L("Getting .NET from Microsoft…", "ກຳລັງດາວໂຫຼດ .NET ຈາກ Microsoft…"));
                System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
                using (var web = new System.Net.WebClient()) web.DownloadFile(RuntimeUrl, file);
                // Locked against changes from here until it has run, so the file that was checked is the one that runs.
                using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // Only run it if Windows confirms the signature is intact and it's Microsoft's.
                    var signer = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
                    if (!SignatureIntact(file) || !signer.Subject.Contains("O=Microsoft Corporation"))
                        throw new Exception("The .NET download wasn't signed by Microsoft, so it wasn't run. Install the .NET 8 Desktop Runtime from dotnet.microsoft.com, then run setup again.");
                    if (status != null) status(L("Installing .NET…", "ກຳລັງຕິດຕັ້ງ .NET…"));
                    using (var p = Process.Start(new ProcessStartInfo(file, "/install /quiet /norestart") { UseShellExecute = false, CreateNoWindow = true }))
                    {
                        p.WaitForExit();
                        // 3010: installed, a restart is suggested (not needed to run the app).
                        if (p.ExitCode != 0 && p.ExitCode != 3010) throw new Exception(".NET couldn't be installed (code " + p.ExitCode + "). Install the .NET 8 Desktop Runtime from dotnet.microsoft.com, then run setup again.");
                    }
                }
            }
            finally { try { Directory.Delete(folder, true); } catch { } }
        }

        // WinVerifyTrust: Windows' own Authenticode check (the file's hash matches its signature, and the
        // signature chains to a trusted root). Reading the certificate alone doesn't check the file wasn't changed.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct WinTrustFileInfo
        {
            public int cbStruct; public string pcwszFilePath; public IntPtr hFile; public IntPtr pgKnownSubject;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct WinTrustData
        {
            public int cbStruct; public IntPtr pPolicyCallbackData; public IntPtr pSIPClientData; public int dwUIChoice;
            public int fdwRevocationChecks; public int dwUnionChoice; public IntPtr pFile; public int dwStateAction;
            public IntPtr hWVTStateData; public IntPtr pwszURLReference; public int dwProvFlags; public int dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [System.Runtime.InteropServices.DllImport("wintrust.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPStruct)] Guid action, ref WinTrustData data);

        static bool SignatureIntact(string path)
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var fileInfo = new WinTrustFileInfo { cbStruct = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinTrustFileInfo)), pcwszFilePath = path };
            IntPtr pFile = System.Runtime.InteropServices.Marshal.AllocHGlobal(fileInfo.cbStruct);
            try
            {
                System.Runtime.InteropServices.Marshal.StructureToPtr(fileInfo, pFile, false);
                var data = new WinTrustData
                {
                    cbStruct = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinTrustData)),
                    dwUIChoice = 2,          // WTD_UI_NONE
                    fdwRevocationChecks = 0, // WTD_REVOKE_NONE
                    dwUnionChoice = 1,       // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwStateAction = 0,
                    dwProvFlags = 0x80,      // WTD_CACHE_ONLY_URL_RETRIEVAL: no network lookups
                };
                return WinVerifyTrust(new IntPtr(-1), action, ref data) == 0;
            }
            finally
            {
                System.Runtime.InteropServices.Marshal.DestroyStructure(pFile, typeof(WinTrustFileInfo));
                System.Runtime.InteropServices.Marshal.FreeHGlobal(pFile);
            }
        }

        /// <summary>Returns true if the Start-menu (uiAccess) build was installed.</summary>
        public static bool Install(bool startWithWindows, Action<string> status = null, bool word = false, bool excel = false, bool powerPoint = false)
        {
            if (!HasRuntime()) InstallRuntime(status);
            if (status != null) status(L("Installing…", "ກຳລັງຕິດຕັ້ງ…"));
            // The app's own windows start in the language chosen here (until settings exist).
            try { Directory.CreateDirectory(DataDir); File.WriteAllText(Path.Combine(DataDir, "setup-language.txt"), Language); } catch { }
            StopRunning();
            RemoveOldPerUserInstall();
            Directory.CreateDirectory(Dir);

            bool uiAccess = CertificateTrusted();
            using (var res = Resource(uiAccess ? "app-uiaccess.exe" : "app.exe"))
            using (var f = File.Create(AppExe))
                res.CopyTo(f);
            if (!string.Equals(Path.GetFullPath(Me), Path.GetFullPath(UninstallExe), StringComparison.OrdinalIgnoreCase))
                File.Copy(Me, UninstallExe, true);

            // The Predictive Text keyboard (1.9.0 – 1.9.2) is retired: most apps didn't show its grey text. Take it
            // out and give back the keyboards it replaced (ENG / ไทย / ລາວ).
            try { Keyboard.Uninstall(Dir); } catch { }

            RemoveOldShortcuts();
            CreateShortcut(Shortcut, AppExe, "", "Lao Predictive Text settings");
            CreateShortcut(BackgroundLink, AppExe, "--background", "Start Predictive Text without opening settings");

            using (var k = Registry.LocalMachine.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "ຄໍານໍາ - Lao Predictive Text (beta)");
                k.SetValue("DisplayVersion", Version);
                k.SetValue("Publisher", "ຄໍານໍາ");
                k.SetValue("DisplayIcon", AppExe + ",0");
                k.SetValue("InstallLocation", Dir);
                k.SetValue("UninstallString", "\"" + UninstallExe + "\" --uninstall");
                k.SetValue("QuietUninstallString", "\"" + UninstallExe + "\" --uninstall --quiet");
                k.SetValue("EstimatedSize", (int)((new FileInfo(AppExe).Length + new FileInfo(UninstallExe).Length) / 1024), RegistryValueKind.DWord);
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            }

            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (startWithWindows) k.SetValue(RunName, "\"" + AppExe + "\" --background");
                else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
            }

            // The Office add-in is on hold (Frank, 2026-12-02: needs much more polish): take out any earlier one.
            try { OfficeAddin.Uninstall(); } catch { }
            return uiAccess;
        }

        static void RemoveOldPerUserInstall()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { if (Directory.Exists(OldDir)) Directory.Delete(OldDir, true); } catch { }
        }

        /// <summary>
        /// Start the app as you, not as admin: Explorer launches it (a uiAccess app also has to be started
        /// through the shell).
        /// </summary>
        public static void Launch(bool openSettings)
        {
            string target = openSettings ? AppExe : BackgroundLink;
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = false });
        }

        public static void Uninstall(bool deleteData)
        {
            StopRunning();
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (k != null && k.GetValue(RunName) != null) k.DeleteValue(RunName);
            try { Registry.LocalMachine.DeleteSubKeyTree(UninstallKey, false); } catch { }
            try { OfficeAddin.Uninstall(); } catch { }
            try { Keyboard.Uninstall(Dir); } catch { }
            RemoveOldPerUserInstall();
            try { File.Delete(Shortcut); } catch { }
            RemoveOldShortcuts();
            if (deleteData)
            {
                try { Directory.Delete(DataDir, true); } catch { }
                try { Directory.Delete(AiDir, true); } catch { }
            }
            try { File.Delete(AppExe); } catch { }

            // We may be running from the install folder ourselves; remove it once we've exited.
            Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + Dir + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
        }

        static void CreateShortcut(string path, string target, string args, string description)
        {
            // WScript can't save to a file name with Lao letters (ຄຳນຳ became "????"): save it under a plain name
            // next to it, then rename it (renaming handles any letters).
            string temp = Path.Combine(Path.GetDirectoryName(path), "pt-shortcut-" + Guid.NewGuid().ToString("N") + ".lnk");
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            dynamic shell = Activator.CreateInstance(t);
            dynamic lnk = shell.CreateShortcut(temp);
            lnk.TargetPath = target;
            lnk.Arguments = args;
            lnk.WorkingDirectory = Path.GetDirectoryName(target);
            lnk.IconLocation = target + ",0";
            lnk.Description = description;
            lnk.Save();
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        public static bool StartsWithWindows
        {
            get
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    return k == null || k.GetValue(RunName) != null || !IsInstalled;
            }
        }
    }
}
