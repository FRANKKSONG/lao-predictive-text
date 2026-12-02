using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace KhamNam.Office
{
    /// <summary>One thing to fix, in the coordinates of the text that was checked.</summary>
    public sealed class Issue
    {
        public int Start, Length;
        public string Fix, Original, Lao, English, Page;
        public bool Style;
        /// <summary>Where it is in the document (set by the host): Word offset, Excel cell, PowerPoint text range…</summary>
        public object Place;
        public string Where; // shown in the list ("B3", "ສະໄລ້ 2")
        public int DocStart; // Word: the issue's start in the document
        public string Context; public int ContextOffset; // a few letters around it, to find it again if the text moved

        public string Key { get { return (Original ?? "") + "\u0001" + (Fix ?? "") + "\u0001" + English; } }
        public string Title
        {
            get
            {
                string from = string.IsNullOrEmpty(Original) ? "(ຍະຫວ່າງ)" : Original.Replace(" ", "·");
                string to = Fix == " " ? "(ຍະຫວ່າງ)" : string.IsNullOrEmpty(Fix) ? "(ລົບ)" : Fix;
                return from + "  →  " + to;
            }
        }
    }

    /// <summary>Asks the running ຄໍານໍາ app to check text (OfficeServer pipe); starts the app when it isn't running.</summary>
    public static class Checker
    {
        const string Pipe = "PredictiveText.Office";
        static DateTime startedAt = DateTime.MinValue;

        /// <summary>The issues in <paramref name="text"/>; null when ຄໍານໍາ can't be reached.</summary>
        public static List<Issue> Check(string text, string mode)
        {
            string reply = Ask("C\t" + mode + "\t" + text, 25000);
            if (reply == null) return null;
            var list = new List<Issue>();
            foreach (string line in reply.Split('\n'))
            {
                if (line.Length == 0) continue;
                string[] f = line.Split('\t');
                if (f.Length < 7) continue;
                int start, length;
                if (!int.TryParse(f[0], out start) || !int.TryParse(f[1], out length)) continue;
                if (start < 0 || length < 0 || start + length > text.Length) continue;
                list.Add(new Issue
                {
                    Start = start, Length = length, Fix = Un(f[2]), Style = f[3] == "1", Lao = Un(f[4]), English = Un(f[5]), Page = Un(f[6]),
                    Original = text.Substring(start, length),
                });
            }
            return list;
        }

        static string Un(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char c = s[++i];
                sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c == 'r' ? '\r' : c);
            }
            return sb.ToString();
        }

        static string Ask(string message, int timeoutMs)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    using (var pipe = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut))
                    {
                        pipe.Connect(attempt == 0 ? 600 : 8000);
                        pipe.ReadMode = PipeTransmissionMode.Message;
                        byte[] bytes = Encoding.Unicode.GetBytes(message);
                        pipe.Write(bytes, 0, bytes.Length);
                        pipe.Flush();
                        var ms = new MemoryStream();
                        var buf = new byte[65536];
                        var clock = Stopwatch.StartNew();
                        do
                        {
                            int n = pipe.Read(buf, 0, buf.Length);
                            if (n == 0) break;
                            ms.Write(buf, 0, n);
                        } while (!pipe.IsMessageComplete && clock.ElapsedMilliseconds < timeoutMs);
                        return Encoding.Unicode.GetString(ms.ToArray());
                    }
                }
                catch (TimeoutException) { if (attempt == 0) StartApp(); }
                catch (IOException) { if (attempt == 0) StartApp(); }
                catch { return null; }
            }
            return null;
        }

        /// <summary>Starts ຄໍານໍາ in the background (it lives one folder up from this add-in).</summary>
        static void StartApp()
        {
            if ((DateTime.Now - startedAt).TotalSeconds < 30) { Thread.Sleep(1500); return; }
            startedAt = DateTime.Now;
            try
            {
                string dir = Path.GetDirectoryName(Path.GetDirectoryName(new Uri(typeof(Checker).Assembly.CodeBase).LocalPath));
                string exe = Path.Combine(dir, "PredictiveText.exe");
                if (!File.Exists(exe)) exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Predictive Text", "PredictiveText.exe");
                if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe, "--background") { UseShellExecute = true });
                Thread.Sleep(2500);
            }
            catch { }
        }
    }
}
