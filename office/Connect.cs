using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace KhamNam.Office
{
    /// <summary>
    /// The add-in Office loads (Word, Excel, PowerPoint): adds the ຄໍານໍາ ribbon tab and side panel and hands the work to
    /// the app's Host. Office calls the ribbon's buttons by name through IDispatch, hence AutoDispatch.
    /// </summary>
    [ComVisible(true)]
    [Guid("7A3F5C21-4B8E-4D2A-9C61-2E8B7D4F1A01")]
    [ProgId("KhamNam.Office")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public class Connect : IDTExtensibility2, IRibbonExtensibility, ICustomTaskPaneConsumer
    {
        dynamic app, ribbon, factory;
        Host host;
        Control ui;
        Timer timer;
        readonly Dictionary<long, dynamic> panes = new Dictionary<long, dynamic>();
        string appName = "";

        // ---------- IDTExtensibility2 ----------

        public void OnConnection(object Application, int ConnectMode, object AddInInst, ref Array custom)
        {
            try
            {
                app = Application;
                appName = (string)app.Name ?? "";
                ui = new Control();
                var unused = ui.Handle; // created here, on Office's own thread
                if (appName.Contains("Word")) host = new WordHost(app, ui);
                else if (appName.Contains("Excel")) host = new ExcelHost(app, ui);
                else if (appName.Contains("PowerPoint")) host = new PowerPointHost(app, ui);
                if (host is WordHost)
                {
                    timer = new Timer { Interval = 350 };
                    timer.Tick += delegate { try { host.Tick(); } catch (Exception ex) { Log("tick: " + ex.Message); } };
                    timer.Start();
                }
                Log("connected to " + appName);
            }
            catch (Exception ex) { Log("connect: " + ex); }
        }

        public void OnDisconnection(int RemoveMode, ref Array custom)
        {
            try
            {
                if (timer != null) timer.Stop();
                if (host != null) host.Dispose();
                foreach (var p in panes.Values) try { p.Delete(); } catch { }
                panes.Clear();
            }
            catch { }
        }

        public void OnAddInsUpdate(ref Array custom) { }
        public void OnStartupComplete(ref Array custom) { }
        public void OnBeginShutdown(ref Array custom) { }

        // ---------- ribbon ----------

        public string GetCustomUI(string RibbonID)
        {
            using (var s = typeof(Connect).Assembly.GetManifestResourceStream("Ribbon.xml"))
            using (var r = new StreamReader(s)) return r.ReadToEnd();
        }

        public void OnRibbonLoad(object ribbonUI) { ribbon = ribbonUI; }

        public void OnCheck(object control)
        {
            Safe(() => { ShowPane(true); host?.Check(); });
        }

        public void OnTogglePane(object control, bool pressed) { Safe(() => ShowPane(pressed)); }

        public bool GetPanePressed(object control)
        {
            try { dynamic p; return panes.TryGetValue(WindowKey(), out p) && (bool)p.Visible; } catch { return false; }
        }

        public void OnFixAll(object control) { Safe(() => host?.FixAll()); }

        public void OnToggleAuto(object control, bool pressed)
        {
            var w = host as WordHost;
            if (w != null) { w.Auto = pressed; if (pressed) w.Check(); }
        }

        public bool GetAutoPressed(object control) { var w = host as WordHost; return w == null || w.Auto; }
        public bool IsWord(object control) { return host is WordHost; }

        // ---------- side panel ----------

        public void CTPFactoryAvailable(object CTPFactoryInst) { factory = CTPFactoryInst; }

        long WindowKey()
        {
            try { return (long)(int)app.ActiveWindow.Hwnd; } catch { return 0; }
        }

        void ShowPane(bool show)
        {
            if (factory == null || host == null) return;
            long key = WindowKey();
            dynamic pane;
            if (!panes.TryGetValue(key, out pane))
            {
                if (!show) return;
                object window = null;
                try { window = app.ActiveWindow; } catch { }
                pane = window != null ? factory.CreateCTP("KhamNam.Pane", "ຄໍານໍາ", window) : factory.CreateCTP("KhamNam.Pane", "ຄໍານໍາ");
                pane.DockPosition = 2; // right
                pane.Width = 340;
                panes[key] = pane;
                var control = pane.ContentControl as Pane;
                if (control != null) control.Bind(host);
            }
            pane.Visible = show;
            try { ribbon?.InvalidateControl("KhamNamPane"); } catch { }
        }

        // ---------- helpers ----------

        void Safe(Action a)
        {
            try { a(); }
            catch (Exception ex) { Log(ex.ToString()); MessageBox.Show(ex.Message, "ຄໍານໍາ"); }
        }

        internal static void Log(string line)
        {
            try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "khamnam-office.log"), DateTime.Now.ToString("HH:mm:ss ") + line + Environment.NewLine); } catch { }
        }
    }
}
