using System;
using System.IO.Pipes;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Threading;

namespace PredictiveText
{
    /// <summary>
    /// Answers the ຄໍານໍາ add-in for Word, Excel and PowerPoint (office\). One message per connection, UTF-16:
    ///   "C\t&lt;mode&gt;\t&lt;text&gt;" → the issues in the text (DocChecker.Serialize); mode = word | excel | powerpoint
    ///   "V\t"                    → the app's version
    /// Only for this Windows user (Office runs as you). Nothing leaves the PC.
    /// </summary>
    internal static class OfficeServer
    {
        public const string Name = "PredictiveText.Office";
        static Engine engine;
        static Dispatcher ui;

        public static void Start(Engine e)
        {
            engine = e;
            ui = Dispatcher.CurrentDispatcher;
            for (int i = 0; i < 2; i++) new Thread(Serve) { IsBackground = true, Name = "OfficeServer" }.Start();
        }

        static PipeSecurity Security()
        {
            var s = new PipeSecurity();
            s.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
            return s;
        }

        static void Serve()
        {
            var buffer = new byte[65536];
            while (true)
            {
                try
                {
                    using (var pipe = NamedPipeServerStreamAcl.Create(Name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Message, PipeOptions.None, 65536, 65536, Security()))
                    {
                        pipe.WaitForConnection();
                        var bytes = new System.IO.MemoryStream();
                        do
                        {
                            int n = pipe.Read(buffer, 0, buffer.Length);
                            if (n == 0) break;
                            bytes.Write(buffer, 0, n);
                            if (bytes.Length > 8 * 1024 * 1024) break; // a document of more than 4 million letters: not in one go
                        } while (!pipe.IsMessageComplete);
                        string reply = Handle(Encoding.Unicode.GetString(bytes.ToArray()));
                        byte[] outBytes = Encoding.Unicode.GetBytes(reply);
                        pipe.Write(outBytes, 0, outBytes.Length);
                        pipe.Flush();
                        try { pipe.WaitForPipeDrain(); } catch { }
                    }
                }
                catch (Exception ex)
                {
                    Trace.Log("office server: " + ex.Message);
                    Thread.Sleep(200);
                }
            }
        }

        static string Handle(string msg)
        {
            if (msg.Length < 2 || msg[1] != '\t') return "";
            if (msg[0] == 'V') return Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            if (msg[0] != 'C') return "";
            string body = msg.Substring(2);
            int tab = body.IndexOf('\t');
            if (tab < 0) return "";
            string mode = body.Substring(0, tab), text = body.Substring(tab + 1);
            try
            {
                // The converter's word knowledge lives on the UI thread; a long document waits a little, never forever.
                return ui.Invoke(() => engine.CheckDocument(text, mode), DispatcherPriority.Background, CancellationToken.None, TimeSpan.FromSeconds(20)) ?? "";
            }
            catch (Exception ex)
            {
                Trace.Log("office check failed: " + ex.Message);
                return "";
            }
        }
    }
}
