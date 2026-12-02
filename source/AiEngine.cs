using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PredictiveText
{
    /// <summary>
    /// Optional on-device AI (a small language model run by llama.cpp's llama-server). It reads the text before
    /// the caret and proposes how the current word ends, or which word comes next. Runs as a hidden child
    /// process on a random local port with a secret key, at below-normal priority; started on first use and
    /// stopped after a few idle minutes so its ~1 GB of memory isn't held while you're not typing.
    /// </summary>
    internal sealed class AiEngine : IDisposable
    {
        // Pinned downloads (offered from Settings → AI; nothing is downloaded until you click).
        public const string EngineUrl = "https://github.com/ggml-org/llama.cpp/releases/download/b11575/llama-b11575-bin-win-cpu-x64.zip";
        public const string ModelUrl = "https://huggingface.co/itlwas/SeaLLMs-v3-1.5B-Q4_K_M-GGUF/resolve/main/seallms-v3-1.5b-q4_k_m.gguf";
        public const long EngineSize = 19_500_000, ModelSize = 986_000_000;

        public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PredictiveText", "ai");
        static string ServerExe { get { return Path.Combine(Dir, "engine", "llama-server.exe"); } }
        static string ModelFile { get { return Path.Combine(Dir, "model.gguf"); } }
        public static bool Installed { get { return File.Exists(ServerExe) && File.Exists(ModelFile); } }

        // Only ever talks to our own server on this PC: no proxy (Windows' proxy auto-detection can block the
        // calling thread for seconds on the first request).
        static readonly HttpClient Http = new HttpClient(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };

        readonly object gate = new object();
        Process server;
        int port;
        string key;
        Task<bool> starting;
        long lastUse;
        Timer idleTimer;
        CancellationTokenSource inFlight;

        public bool Running { get { lock (gate) return server != null && !server.HasExited; } }

        public AiEngine()
        {
            idleTimer = new Timer(_ => { if (Running && Environment.TickCount64 - Interlocked.Read(ref lastUse) > 5 * 60 * 1000) Stop(); },
                null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }

        Task<bool> EnsureStarted()
        {
            lock (gate)
            {
                if (server != null && !server.HasExited && starting != null) return starting;
                if (!Installed) return Task.FromResult(false);
                port = FreePort();
                key = Guid.NewGuid().ToString("N");
                int threads = Math.Max(2, Environment.ProcessorCount / 2);
                var psi = new ProcessStartInfo(ServerExe,
                    "-m \"" + ModelFile + "\" --host 127.0.0.1 --port " + port + " --api-key " + key +
                    " -c 1024 -np 2 -t " + threads + " --no-webui")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(ServerExe),
                };
                try
                {
                    server = Process.Start(psi);
                    server.BeginOutputReadLine();
                    server.BeginErrorReadLine();
                    try { server.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                }
                catch (Exception ex)
                {
                    Trace.Log("ai start failed: " + ex.Message);
                    server = null;
                    return starting = Task.FromResult(false);
                }
                Trace.Log("ai server starting on port " + port);
                return starting = WaitHealthy();
            }
        }

        async Task<bool> WaitHealthy()
        {
            for (int i = 0; i < 120; i++) // model load takes a few seconds
            {
                try
                {
                    var r = await Http.GetAsync("http://127.0.0.1:" + port + "/health");
                    if (r.IsSuccessStatusCode) { Trace.Log("ai ready"); return true; }
                }
                catch { }
                if (!Running) return false;
                await Task.Delay(250);
            }
            return false;
        }

        static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int p = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return p;
        }

        public void Stop()
        {
            lock (gate)
            {
                if (server != null)
                {
                    try { if (!server.HasExited) server.Kill(); } catch { }
                    server.Dispose();
                    Trace.Log("ai server stopped");
                }
                server = null;
                starting = null;
            }
        }

        public void Dispose()
        {
            idleTimer.Dispose();
            Stop();
        }

        /// <summary>Starts the model in the background so the first suggestion isn't slow (e.g. when you start typing).</summary>
        public void Warm()
        {
            Interlocked.Exchange(ref lastUse, Environment.TickCount64);
            if (Installed) EnsureStarted();
        }

        /// <summary>
        /// Up to <paramref name="max"/> words: how <paramref name="partial"/> (the word being typed, may be empty)
        /// ends, given <paramref name="context"/> (the text before it). Cancels any earlier request.
        /// </summary>
        public async Task<List<string>> Suggest(string context, string partial, int max)
        {
            Interlocked.Exchange(ref lastUse, Environment.TickCount64);
            CancellationTokenSource cts;
            lock (gate)
            {
                if (inFlight != null) inFlight.Cancel();
                inFlight = cts = new CancellationTokenSource();
            }
            if (!await EnsureStarted() || cts.IsCancellationRequested) return new List<string>();

            string prompt = context + partial;
            // The most likely continuation plus one gently sampled alternative, in parallel (~0.4 s on a CPU).
            var tasks = new[] { Complete(prompt, 0.0, 1, cts.Token), Complete(prompt, 0.5, 7, cts.Token) };
            string[] outs;
            try { outs = await Task.WhenAll(tasks); }
            catch { return new List<string>(); }

            var words = new List<string>();
            foreach (string o in outs)
            {
                string w = FirstWord(partial, o);
                if (w != null && w.Length > partial.Length && !words.Contains(w)) words.Add(w);
            }
            return words.Take(max).ToList();
        }

        async Task<string> Complete(string prompt, double temperature, int seed, CancellationToken ct)
        {
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                { "prompt", prompt },
                { "n_predict", 6 },
                { "temperature", temperature },
                { "top_k", 20 },
                { "seed", seed },
                { "cache_prompt", true },
                { "stop", new[] { "\n" } },
            });
            var req = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:" + port + "/completion")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            req.Headers.Add("Authorization", "Bearer " + key);
            var res = await Http.SendAsync(req, ct);
            string json = await res.Content.ReadAsStringAsync(ct);
            using (var doc = JsonDocument.Parse(json))
            {
                JsonElement c;
                return doc.RootElement.TryGetProperty("content", out c) ? c.GetString() ?? "" : "";
            }
        }

        /// <summary>The word that <paramref name="partial"/> becomes when followed by the model's text.</summary>
        static string FirstWord(string partial, string generated)
        {
            if (string.IsNullOrEmpty(generated)) return null;
            string text = partial + generated;
            if (partial.Length == 0) text = text.TrimStart(' ');
            if (text.Length == 0) return null;
            // Up to the first character that isn't part of a word.
            int end = 0;
            while (end < text.Length && TextBuffer.IsWordChar(text[end])) end++;
            string run = text.Substring(0, end);
            if (run.Length == 0) return null;
            // Thai/Lao have no spaces: the first dictionary word of the run (but at least the typed part).
            if (Segmenter.IsComplex(run))
            {
                var parts = Segmenter.Words(run);
                string w = parts[0];
                int i = 1;
                while (w.Length < partial.Length && i < parts.Count) w += parts[i++];
                // What you typed is already a whole word: offer it joined with the model's next word
                // (ไหม + คะ → ไหมคะ), like the word list's joined suggestions.
                if (w.Length == partial.Length && i < parts.Count) w += parts[i];
                run = w;
            }
            return TextBuffer.IsLearnable(run) ? run : null;
        }

        // ---------------- installing ----------------

        /// <summary>Download the engine and the model into %LOCALAPPDATA%\PredictiveText\ai, reporting 0..1.</summary>
        public static async Task Install(IProgress<double> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Dir);
            string zip = Path.Combine(Dir, "engine.zip");
            await Download(EngineUrl, zip, p => progress.Report(p * EngineSize / (EngineSize + ModelSize)), ct);
            string engineDir = Path.Combine(Dir, "engine");
            if (Directory.Exists(engineDir)) Directory.Delete(engineDir, true);
            ZipFile.ExtractToDirectory(zip, engineDir);
            File.Delete(zip);
            // Some releases put the files in a subfolder.
            if (!File.Exists(ServerExe))
            {
                var found = Directory.GetFiles(engineDir, "llama-server.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (found == null) throw new IOException("llama-server.exe not found in the download");
                foreach (var f in Directory.GetFiles(Path.GetDirectoryName(found)))
                    File.Move(f, Path.Combine(engineDir, Path.GetFileName(f)), true);
            }
            string part = ModelFile + ".part";
            await Download(ModelUrl, part, p => progress.Report((EngineSize + p * ModelSize) / (EngineSize + ModelSize)), ct);
            File.Move(part, ModelFile, true);
            progress.Report(1);
        }

        static async Task Download(string url, string path, Action<double> report, CancellationToken ct)
        {
            using (var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            using (var res = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                long total = res.Content.Headers.ContentLength ?? -1, done = 0;
                using (var src = await res.Content.ReadAsStreamAsync(ct))
                using (var dst = File.Create(path))
                {
                    var buf = new byte[1 << 16];
                    int n;
                    while ((n = await src.ReadAsync(buf, 0, buf.Length, ct)) > 0)
                    {
                        await dst.WriteAsync(buf, 0, n, ct);
                        done += n;
                        if (total > 0) report((double)done / total);
                    }
                }
            }
        }

        public static void Uninstall()
        {
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch { }
        }

        public static long InstalledBytes
        {
            get
            {
                try { return Directory.Exists(Dir) ? Directory.GetFiles(Dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0; }
                catch { return 0; }
            }
        }
    }
}
