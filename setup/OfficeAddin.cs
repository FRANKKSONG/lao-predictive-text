using System;
using System.IO;
using Microsoft.Win32;

namespace PredictiveText.Setup
{
    /// <summary>
    /// The ຄໍານໍາ add-in for Word, Excel and PowerPoint (office\KhamNamOffice.dll): copied next to the app and
    /// registered for the current Windows user only (no admin rights needed by Office to load it). Each app can be
    /// switched on or off separately; uninstall removes all of it.
    /// </summary>
    internal static class OfficeAddin
    {
        public static readonly string[] Apps = { "Word", "Excel", "PowerPoint" };
        const string ProgId = "KhamNam.Office", PaneProgId = "KhamNam.Pane";
        const string Clsid = "{7A3F5C21-4B8E-4D2A-9C61-2E8B7D4F1A01}", PaneClsid = "{7A3F5C21-4B8E-4D2A-9C61-2E8B7D4F1A02}";
        const string AssemblyName = "KhamNamOffice, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null";
        const string NetCategory = "{62C8FE65-4EBB-45e7-B440-6E39B2CDBF29}";

        static string Folder { get { return Path.Combine(Installer.Dir, "Office"); } }

        /// <summary>Is Office (this app) on the PC?</summary>
        public static bool OfficeHas(string app)
        {
            string exe = app == "Word" ? "WINWORD.EXE" : app == "Excel" ? "EXCEL.EXE" : "POWERPNT.EXE";
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + exe))
                    if (k != null) return true;
            return false;
        }

        /// <summary>Is the add-in switched on for this app?</summary>
        public static bool IsOn(string app)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office\" + app + @"\Addins\" + ProgId))
                return k != null && Convert.ToInt32(k.GetValue("LoadBehavior", 0)) == 3;
        }

        public static bool AnyInstalled { get { foreach (var a in Apps) if (IsOn(a)) return true; return false; } }

        /// <summary>Copies the add-in and switches it on for the chosen apps (off for the others).</summary>
        public static void Install(bool word, bool excel, bool powerPoint, Func<string, Stream> resource)
        {
            if (!word && !excel && !powerPoint) { Uninstall(); return; }
            Directory.CreateDirectory(Folder);
            string dll = Path.Combine(Folder, "KhamNamOffice.dll");
            // Office may have the old copy open (Word running): then use a new file name; the old one goes next time.
            try { using (var r = resource("office.dll")) using (var f = File.Create(dll)) r.CopyTo(f); }
            catch (IOException)
            {
                dll = Path.Combine(Folder, "KhamNamOffice-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".dll");
                using (var r = resource("office.dll")) using (var f = File.Create(dll)) r.CopyTo(f);
            }
            foreach (string old in Directory.GetFiles(Folder, "KhamNamOffice*.dll"))
                if (!string.Equals(old, dll, StringComparison.OrdinalIgnoreCase)) try { File.Delete(old); } catch { }

            // Plain path, spaces kept: .NET's COM loader doesn't decode "%20" ("Program%20Files" → file not found, and
            // Word switched the add-in off: LoadBehavior 2).
            string codeBase = "file:///" + dll.Replace('\\', '/');
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
                {
                    RegisterClass(hkcu, Clsid, ProgId, "KhamNam.Office.Connect", codeBase);
                    RegisterClass(hkcu, PaneClsid, PaneProgId, "KhamNam.Office.Pane", codeBase);
                }
            Switch("Word", word);
            Switch("Excel", excel);
            Switch("PowerPoint", powerPoint);
        }

        static void RegisterClass(RegistryKey hkcu, string clsid, string progId, string className, string codeBase)
        {
            using (var k = hkcu.CreateSubKey(@"Software\Classes\" + progId))
            {
                k.SetValue("", className);
                using (var c = k.CreateSubKey("CLSID")) c.SetValue("", clsid);
            }
            using (var k = hkcu.CreateSubKey(@"Software\Classes\CLSID\" + clsid))
            {
                k.SetValue("", className);
                using (var p = k.CreateSubKey("ProgId")) p.SetValue("", progId);
                using (var cat = k.CreateSubKey(@"Implemented Categories\" + NetCategory)) { }
                using (var s = k.CreateSubKey("InprocServer32"))
                {
                    s.SetValue("", "mscoree.dll");
                    s.SetValue("ThreadingModel", "Both");
                    s.SetValue("Class", className);
                    s.SetValue("Assembly", AssemblyName);
                    s.SetValue("RuntimeVersion", "v4.0.30319");
                    s.SetValue("CodeBase", codeBase);
                }
            }
        }

        static void Switch(string app, bool on)
        {
            string path = @"Software\Microsoft\Office\" + app + @"\Addins\" + ProgId;
            if (!on) { try { Registry.CurrentUser.DeleteSubKeyTree(path, false); } catch { } return; }
            using (var k = Registry.CurrentUser.CreateSubKey(path))
            {
                k.SetValue("FriendlyName", "ຄໍານໍາ - ກວດພາສາລາວ");
                k.SetValue("Description", "Lao spelling and grammar check (ໄວຍາກອນລາວປັດຈຸບັນ 2022)");
                k.SetValue("LoadBehavior", 3, RegistryValueKind.DWord); // load at start
            }
        }

        public static void Uninstall()
        {
            foreach (var a in Apps) Switch(a, false);
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                using (var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
                    foreach (var key in new[] { @"Software\Classes\" + ProgId, @"Software\Classes\" + PaneProgId, @"Software\Classes\CLSID\" + Clsid, @"Software\Classes\CLSID\" + PaneClsid })
                        try { hkcu.DeleteSubKeyTree(key, false); } catch { }
            try { if (Directory.Exists(Folder)) foreach (string f in Directory.GetFiles(Folder)) try { File.Delete(f); } catch { } } catch { }
        }
    }
}
