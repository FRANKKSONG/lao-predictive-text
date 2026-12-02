using System;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace PredictiveText
{
    /// <summary>
    /// Answers the Predictive Text keyboard (tip\PredictiveTip.cpp), which runs inside every app you type in.
    /// One message per connection, UTF-16:
    ///   "P\t&lt;text before the cursor&gt;" → the rest of the word to show grey ("" = nothing)
    ///   "K\t&lt;letters&gt;"                 → you kept a suggestion (reply "")
    /// </summary>
    internal static class TipServer
    {
        const string Name = "PredictiveText.Tip";

        // Search boxes and launchers act on every letter in the box, so unfinished suggested letters would make
        // them search for the wrong thing ("brave" + "ry" → bravery).
        static readonly System.Collections.Generic.HashSet<string> NoSuggestions = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SearchHost", "SearchApp", "SearchUI", "StartMenuExperienceHost", "ShellExperienceHost", "explorer",
            "PowerToys.PowerLauncher", "PowerToys.CmdPal", "Microsoft.CmdPal.UI", "Raycast", "Flow.Launcher", "Everything", "Wox",
        };

        // Their text editors don't show the keyboard's grey color, so the suggestion would look like real text.
        static readonly System.Collections.Generic.HashSet<string> OwnGhostApps = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Claude",
        };
        static Engine engine;
        static Dispatcher ui;

        public static void Start(Engine e)
        {
            engine = e;
            ui = Dispatcher.CurrentDispatcher;
            for (int i = 0; i < 4; i++) new Thread(Serve) { IsBackground = true, Name = "TipServer" }.Start();
        }

        static PipeSecurity Security()
        {
            var s = new PipeSecurity();
            // Every app you type in, including Store apps (AppContainers), must be able to ask.
            s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            s.AddAccessRule(new PipeAccessRule(new SecurityIdentifier("S-1-15-2-1"), PipeAccessRights.ReadWrite, AccessControlType.Allow));
            s.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            return s;
        }

        static void Serve()
        {
            var buffer = new byte[4096];
            while (true)
            {
                try
                {
                    using (var pipe = NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Message, PipeOptions.None, 4096, 4096, Security()))
                    {
                        pipe.WaitForConnection();
                        var msg = new StringBuilder();
                        do
                        {
                            int n = pipe.Read(buffer, 0, buffer.Length);
                            if (n == 0) break;
                            msg.Append(Encoding.Unicode.GetString(buffer, 0, n));
                        } while (!pipe.IsMessageComplete);

                        string reply = Handle(msg.ToString());
                        byte[] outBytes = Encoding.Unicode.GetBytes(reply);
                        pipe.Write(outBytes, 0, outBytes.Length);
                        pipe.Flush();
                        try { pipe.WaitForPipeDrain(); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    Trace.Log("tip server: " + ex.Message);
                    Thread.Sleep(200);
                }
            }
        }

        static string Handle(string msg)
        {
            if (msg.Length < 2 || msg[1] != '\t') return "";
            string body = msg.Substring(2);
            if (msg[0] == 'P')
            {
                // "P\t<program.exe>\t<text before the cursor>"
                int tab = body.IndexOf('\t');
                string exe = tab < 0 ? "" : System.IO.Path.GetFileNameWithoutExtension(body.Substring(0, tab));
                if (tab >= 0) body = body.Substring(tab + 1);
                if (NoSuggestions.Contains(exe)) return "";
                // These apps' editors drop the keyboard's grey styling: leave them to the grey text we draw ourselves.
                if (OwnGhostApps.Contains(exe)) return "";
                string rest = "";
                try
                {
                    // The keyboard waits for us while you type, so never hang on a busy UI thread.
                    rest = ui.Invoke(() => engine.PredictRest(body), DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromMilliseconds(60));
                }
                catch { }
                Trace.Log("tip: [" + (body.Length > 20 ? body.Substring(body.Length - 20) : body) + "] -> [" + rest + "]");
                return rest ?? "";
            }
            if (msg[0] == 'K') Trace.Log("tip kept [" + body + "]");
            return "";
        }
    }
}
