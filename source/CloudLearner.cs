using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace PredictiveText
{
    /// <summary>
    /// "Learn with Claude" (Settings → AI, off unless you turn it on, only when online):
    /// 1) ranks the Lao options the bar offers for a karaoke word, with a confidence, so the likeliest one leads;
    /// 2) learns from your picks in batches (other spellings of the words you chose, words that go together) and
    ///    saves what it's sure of into your Lao words (lao.json), logged so it can all be undone.
    /// Sent: only the karaoke word, the Lao options and the words just before it. Never English text, passwords or
    /// ignored apps (the engine checks before asking). Your own teachings always win over what it adds.
    /// </summary>
    internal sealed class CloudLearner
    {
        readonly Settings settings;
        readonly LaoMemory mem;
        AnthropicClient client;
        string clientKey;
        DateTime pauseUntil = DateTime.MinValue;
        readonly List<Pick> picks = new List<Pick>();
        DateTime lastFlush = DateTime.Now;
        bool flushing;
        readonly Dictionary<string, List<KeyValuePair<string, double>>> rankCache = new Dictionary<string, List<KeyValuePair<string, double>>>();

        public string Status { get; private set; } = "Off";
        public event Action StatusChanged;

        sealed class Pick { public string Typed, Chosen, Before; public List<string> Rejected; }

        public CloudLearner(Settings settings, LaoMemory mem)
        {
            this.settings = settings;
            this.mem = mem;
        }

        // ---------- the key: encrypted for your Windows account (DPAPI), never stored as plain text ----------

        public const string ClaudeSlot = "claude", JevSlot = "jev";
        static string KeyPath(string slot) { return Path.Combine(Paths.Dir, slot + ".key"); }

        /// <summary>Save (or, with an empty key, forget) the key for "claude" or "jev".</summary>
        public static void SaveKey(string slot, string key)
        {
            if (string.IsNullOrWhiteSpace(key)) { try { File.Delete(KeyPath(slot)); } catch { } return; }
            byte[] sealedKey = ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(KeyPath(slot), sealedKey);
        }

        static string LoadKey(string slot = ClaudeSlot)
        {
            try
            {
                if (File.Exists(KeyPath(slot)))
                    return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(KeyPath(slot)), null, DataProtectionScope.CurrentUser));
            }
            catch { }
            return Environment.GetEnvironmentVariable(slot == JevSlot ? "TYPESAFE_API_KEY" : "ANTHROPIC_API_KEY");
        }

        public static bool HasKey { get { return !string.IsNullOrEmpty(LoadKey(ClaudeSlot)); } }
        public static bool HasJevKey { get { return !string.IsNullOrEmpty(LoadKey(JevSlot)); } }

        /// <summary>Does the saved key work? A free call (it lists the models). Null = yes, else what's wrong.</summary>
        public async Task<string> CheckKey(string slot)
        {
            if (string.IsNullOrEmpty(LoadKey(slot))) return "no key saved";
            try
            {
                if (slot == JevSlot)
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, JevBase + "/v1/models");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", LoadKey(JevSlot));
                    var resp = await Http.SendAsync(req);
                    return resp.IsSuccessStatusCode ? null : (int)resp.StatusCode == 401 ? "the key was refused" : "TypeSafe answered " + (int)resp.StatusCode;
                }
                var c = Client();
                await c.Models.List();
                return null;
            }
            catch (AnthropicUnauthorizedException) { return "the key was refused"; }
            catch (Exception e) { return "couldn't check it (" + e.GetType().Name + ")"; }
        }

        AnthropicClient Client()
        {
            string key = LoadKey();
            if (string.IsNullOrEmpty(key)) return null;
            if (client == null || key != clientKey)
            {
                client = new AnthropicClient { ApiKey = key, Timeout = TimeSpan.FromSeconds(30), MaxRetries = 1 };
                clientKey = key;
            }
            return client;
        }

        // What ranks the bar's options: "Jev", "Haiku" or "Opus"; what learns from your picks: a Claude model.
        string RankBy { get { string r = settings.CloudRank; return r == "Jev" && !HasJevKey ? "Haiku" : string.IsNullOrEmpty(r) ? (HasJevKey ? "Jev" : "Haiku") : r; } }
        public const string Haiku = "claude-haiku-5-5", Opus = "claude-opus-5-5";
        string LearnModel { get { return settings.CloudLearnWith == "Haiku" ? Haiku : Opus; } }

        bool Online { get { return settings.CloudLearning && DateTime.Now >= pauseUntil && NetworkInterface.GetIsNetworkAvailable(); } }

        /// <summary>On, online, not paused after an error, and a key for what ranks.</summary>
        public bool Wanted { get { return Features.Ai && Online && (RankBy == "Jev" ? HasJevKey : HasKey); } }

        /// <summary>Learning needs the Claude key.</summary>
        bool LearnWanted { get { return Features.Ai && Online && HasKey; } }

        void SetStatus(string s) { Status = s; if (StatusChanged != null) StatusChanged(); }

        // ---------- what Claude is told (the same every time, so it's cached) ----------

        const string Rules = @"You help a predictive-text app for Lao. People type Lao in English letters (""karaoke Lao"") and the app turns it into Lao script.
How people type karaoke (the user's own style, ground truth):
- Shortcuts: kh = ຂ້ອຍ (I) normally, ເຂົາ when talking to a partner with pet names (babii, baby); ph = ເພິ່ນ; br = ບໍ່/ບໍ; y = ຍັງ/ຫຍັງ; j = ຈະ; c = ຊິ; dh = ດຽວນີ້-type shortcuts; t = ທີ່; khj = ຂອບໃຈ; jmz = ຈັກໜ່ອຍ.
- ph is the soft p (ພ/ຜ), never ປ/ບ; plain p is ປ or ພ/ຜ by context; b is ບ.
- An r after a vowel marks a long vowel (par ພາ, war ຫວາ, harn ຮ້ານ); ah at the end is short; a consonant + ay/ey at the end of a word is the open ເ vowel (phay ເພ, tha lay ທະເລ); aiy is -າຍ (ອ້າຍ); uay is -ວຍ (ສວຍ).
- A final d is a final t (khued ຄຶດ); a final f is a final p; Lao words never end in ຟ/ຝ.
- ka/ga (casual) = ກະ, kor/gor = ກໍ; thum = ທຳ; the ending particles ຫວາ ຫວະ ແຫຼະ ນຶ ເບາະ ຕີ້ end sentences; ບໍ? ends a question that already has ບໍ່, else ບໍ່?.
- ໜ້າ is Lao (ນ່າຮັກ is Thai spelling); ຄັບ and ຈ້າ are Thai and never used; English words stay as typed.
- Formal Lao puts no tone mark on syllables ending in ກ ດ ບ; tones follow the plain → ່ → ້ order when nothing else decides.
Judge by what a native Lao speaker chatting casually would mean, using the words before it. Never invent Lao words that weren't offered when ranking.";

        static readonly JsonSerializerOptions Json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        // What we send: Lao as Lao letters, not escape codes (clearer for the model, fewer tokens).
        static readonly JsonSerializerOptions Plain = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        MessageCreateParams Request(string model, string task, string input, Dictionary<string, JsonElement> schema, string effort)
        {
            var p = new MessageCreateParams
            {
                Model = model,
                MaxTokens = 8000,
                System = new List<BetaTextBlockParam> { new() { Text = Rules, CacheControl = new BetaCacheControlEphemeral() } },
                Messages = [new() { Role = Role.User, Content = task + "\n\n" + input }],
                OutputConfig = new BetaOutputConfig { Effort = effort, Format = new BetaJsonOutputFormat { Schema = schema } },
            };
            if (model == Opus)
            {
                // A refused request is answered by another model inside the same call (server-side fallback; Haiku has none).
                p = p with { Betas = ["server-side-fallback-2026-07-01"], Fallbacks = new Default() };
            }
            return p;
        }

        /// <summary>For testing: the ranking request as it would be sent (nothing is sent).</summary>
        public string DescribeRank(string before, string typed, IList<string> options)
        {
            if (RankBy == "Jev") return JevBody(before, typed, options);
            return Request(RankBy == "Opus" ? Opus : Haiku, RankTask, JsonSerializer.Serialize(new { words_before = before ?? "", typed, options }, Plain), RankSchema, "low").ToString();
        }

        /// <summary>For testing: ask for real (needs a key; costs a little).</summary>
        public Task<List<KeyValuePair<string, double>>> RankNow(string before, string typed, IList<string> options)
        {
            pauseUntil = DateTime.MinValue;
            rankCache.Clear();
            return Rank(before, typed, options, true);
        }

        async Task<string> Ask(string model, string task, string input, Dictionary<string, JsonElement> schema, string effort)
        {
            var c = Client();
            if (c == null) return null;
            var parameters = Request(model, task, input, schema, effort);
            try
            {
                BetaMessage reply = await c.Beta.Messages.Create(parameters);
                if (reply.StopReason == "refusal") return null;
                foreach (var block in reply.Content)
                    if (block.TryPickText(out BetaTextBlock text)) return text.Text;
                return null;
            }
            catch (AnthropicUnauthorizedException) { Pause(TimeSpan.FromHours(1), "The API key was refused: check it in Settings → AI"); }
            catch (AnthropicRateLimitException) { Pause(TimeSpan.FromMinutes(2), "Busy (rate limit): trying again in 2 minutes"); }
            catch (Anthropic5xxException) { Pause(TimeSpan.FromMinutes(1), "Claude is having trouble: trying again in a minute"); }
            catch (AnthropicIOException) { Pause(TimeSpan.FromMinutes(1), "Offline: working on this PC only"); }
            catch (AnthropicApiException e) { Pause(TimeSpan.FromMinutes(5), "Error " + e.GetType().Name.Replace("Anthropic", "").Replace("Exception", "") + ": paused 5 minutes"); }
            catch (Exception) { Pause(TimeSpan.FromMinutes(1), "Couldn't reach Claude: working on this PC only"); }
            return null;
        }

        void Pause(TimeSpan t, string why) { pauseUntil = DateTime.Now + t; SetStatus(why); }

        static Dictionary<string, JsonElement> Schema(object properties, string[] required)
        {
            return new Dictionary<string, JsonElement>
            {
                ["type"] = JsonSerializer.SerializeToElement("object"),
                ["properties"] = JsonSerializer.SerializeToElement(properties),
                ["required"] = JsonSerializer.SerializeToElement(required),
                ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
            };
        }

        // ---------- 1) rank the bar's options ----------

        static readonly Dictionary<string, JsonElement> RankSchema = Schema(new
        {
            ranked = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new { lao = new { type = "string" }, confidence = new { type = "number" } },
                    required = new[] { "lao", "confidence" },
                    additionalProperties = false,
                },
            },
        }, new[] { "ranked" });

        sealed class RankReply { public List<RankItem> Ranked { get; set; } }
        sealed class RankItem { public string Lao { get; set; } public double Confidence { get; set; } }

        /// <summary>The options, likeliest first, each with Claude's confidence (0–1); null when it can't say.</summary>
        const string RankTask = "Rank the Lao options for the karaoke word the user just typed, most likely first, using the words before it. "
                                + "Give each a confidence from 0 to 1 that it's what they mean. Only use the options given.";

        public Task<List<KeyValuePair<string, double>>> Rank(string before, string typed, IList<string> options) { return Rank(before, typed, options, false); }

        async Task<List<KeyValuePair<string, double>>> Rank(string before, string typed, IList<string> options, bool test)
        {
            string by = RankBy;
            if (!(test ? (by == "Jev" ? HasJevKey : HasKey) : Wanted) || options.Count < 2) return null;
            string key = by + "|" + (before ?? "") + "|" + typed + "|" + string.Join(",", options);
            List<KeyValuePair<string, double>> cached;
            if (rankCache.TryGetValue(key, out cached)) return cached;
            if (by == "Jev")
            {
                var jev = await JevRank(before, typed, options);
                if (jev == null) return null;
                if (rankCache.Count > 500) rankCache.Clear();
                rankCache[key] = jev;
                SetStatus("On · Jev ranked \"" + typed + "\"");
                return jev;
            }
            string input = JsonSerializer.Serialize(new { words_before = before ?? "", typed, options }, Plain);
            string json = await Ask(by == "Opus" ? Opus : Haiku, RankTask, input, RankSchema, "low");
            if (json == null) return null;
            try
            {
                var reply = JsonSerializer.Deserialize<RankReply>(json, Json);
                var list = (reply?.Ranked ?? new List<RankItem>()).Where(r => options.Contains(r.Lao))
                           .Select(r => new KeyValuePair<string, double>(r.Lao, Math.Max(0, Math.Min(1, r.Confidence)))).ToList();
                if (rankCache.Count > 500) rankCache.Clear();
                rankCache[key] = list;
                SetStatus("On · Claude " + by + " ranked \"" + typed + "\"");
                return list;
            }
            catch { return null; }
        }

        // ---------- Jev (TypeSafe): a "choice" question over the options, answered with a probability for each ----------

        const string JevBase = "https://api.typesafe.ai";
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };

        string JevBody(string before, string typed, IList<string> options)
        {
            // Each option with how it sounds (karaoke), since Jev may not read Lao well.
            var criteria = new Dictionary<string, string>();
            foreach (string o in options.Distinct())
            {
                var k = LaoIpa.KaraokeOf(o);
                string ipa = LaoIpa.Ipa(o), tones = string.Join(" ", LaoIpa.Read(o).Select(x => x.ToneName));
                criteria[o] = k.Count > 0 ? "typed \"" + string.Join("\" or \"", k) + "\", said /" + ipa + "/ (tone " + tones + ")" : null;
            }
            var body = new
            {
                model = "jev-latest",
                state = "Casual Lao chat, typed in English letters (karaoke Lao). Words just before: " + (string.IsNullOrEmpty(before) ? "(none)" : before)
                        + ". The word just typed: \"" + typed + "\".",
                questions = new Dictionary<string, object>
                {
                    ["meaning"] = new
                    {
                        type = "choice",
                        instructions = "Which Lao word does the person mean by the karaoke word they just typed, given the words before it? " + Rules,
                        criteria,
                    },
                },
            };
            return JsonSerializer.Serialize(body, Plain);
        }

        /// <summary>For testing: the Jev request as it would be sent (nothing is sent).</summary>
        public string DescribeJev(string before, string typed, IList<string> options) { return JevBody(before, typed, options); }

        async Task<List<KeyValuePair<string, double>>> JevRank(string before, string typed, IList<string> options)
        {
            string apiKey = LoadKey(JevSlot);
            if (string.IsNullOrEmpty(apiKey)) return null;
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Post, JevBase + "/v1/systemone") { Content = new StringContent(JevBody(before, typed, options), Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                var resp = await Http.SendAsync(req);
                int code = (int)resp.StatusCode;
                if (code == 401) { Pause(TimeSpan.FromHours(1), "The Jev key was refused: check it in Settings → AI"); return null; }
                if (code == 429 || code == 529) { Pause(TimeSpan.FromMinutes(2), "Jev is busy: trying again in 2 minutes"); return null; }
                if (!resp.IsSuccessStatusCode) { Pause(TimeSpan.FromMinutes(5), "Jev answered " + code + ": paused 5 minutes"); return null; }
                using (var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync()))
                {
                    JsonElement answers, meaning, probs;
                    if (!doc.RootElement.TryGetProperty("answers", out answers) || !answers.TryGetProperty("meaning", out meaning)
                        || !meaning.TryGetProperty("probabilities", out probs)) return null;
                    return probs.EnumerateObject().Where(x => options.Contains(x.Name) && x.Value.ValueKind == JsonValueKind.Number)
                                .Select(x => new KeyValuePair<string, double>(x.Name, x.Value.GetDouble())).OrderByDescending(x => x.Value).ToList();
                }
            }
            catch (TaskCanceledException) { Pause(TimeSpan.FromMinutes(1), "Jev took too long: working on this PC only"); }
            catch (HttpRequestException) { Pause(TimeSpan.FromMinutes(1), "Offline: working on this PC only"); }
            catch (Exception) { Pause(TimeSpan.FromMinutes(1), "Couldn't read Jev's answer"); }
            return null;
        }

        // ---------- 2) learn from your picks ----------

        /// <summary>You picked this Lao for what you typed (the engine calls this after each pick).</summary>
        public void Picked(string typed, string chosen, IEnumerable<string> rejected, string before)
        {
            if (!settings.CloudLearning || string.IsNullOrWhiteSpace(typed) || string.IsNullOrWhiteSpace(chosen)) return;
            picks.Add(new Pick { Typed = typed.Trim().ToLowerInvariant(), Chosen = chosen.Trim(), Before = before, Rejected = rejected?.Where(r => r != chosen).Take(6).ToList() ?? new List<string>() });
            if (picks.Count > 200) picks.RemoveRange(0, picks.Count - 200);
            if (picks.Count >= 10 || (picks.Count > 0 && DateTime.Now - lastFlush > TimeSpan.FromMinutes(5))) _ = Learn();
        }

        static readonly Dictionary<string, JsonElement> LearnSchema = Schema(new
        {
            spellings = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new { typed = new { type = "string" }, lao = new { type = "string" }, confidence = new { type = "number" } },
                    required = new[] { "typed", "lao", "confidence" },
                    additionalProperties = false,
                },
            },
            pairs = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    properties = new { first = new { type = "string" }, second = new { type = "string" }, confidence = new { type = "number" } },
                    required = new[] { "first", "second", "confidence" },
                    additionalProperties = false,
                },
            },
        }, new[] { "spellings", "pairs" });

        sealed class LearnReply { public List<Spell> Spellings { get; set; } public List<Pair> Pairs { get; set; } }
        sealed class Spell { public string Typed { get; set; } public string Lao { get; set; } public double Confidence { get; set; } }
        sealed class Pair { public string First { get; set; } public string Second { get; set; } public double Confidence { get; set; } }

        const double Sure = 0.85;

        async Task Learn()
        {
            if (flushing || !LearnWanted || picks.Count == 0) return;
            flushing = true;
            var batch = picks.ToList();
            try
            {
                SetStatus("On · learning from " + batch.Count + " picks…");
                string input = JsonSerializer.Serialize(batch.Select(p => new { typed = p.Typed, chosen = p.Chosen, not_these = p.Rejected, words_before = p.Before ?? "" }), Plain);
                string json = await Ask(LearnModel, "These are the user's latest picks: what they typed in karaoke, the Lao they chose, the options they passed over, and the "
                    + "words before. Learn from them: (1) spellings: the karaoke they typed → the Lao they chose, plus other common karaoke spellings of the "
                    + "same Lao word in this user's style; (2) pairs: two Lao words that go together, in order, as seen here. Give a confidence from 0 to 1 for "
                    + "each. Leave out anything you aren't sure is right.", input, LearnSchema, "medium");
                if (json == null) return;
                var reply = JsonSerializer.Deserialize<LearnReply>(json, Json);
                int saved = Apply(reply);
                picks.RemoveRange(0, Math.Min(batch.Count, picks.Count));
                lastFlush = DateTime.Now;
                SetStatus("On · learned " + saved + " things from " + batch.Count + " picks (" + DateTime.Now.ToShortTimeString() + ")");
            }
            catch { SetStatus("On · couldn't read Claude's answer; will try again"); }
            finally { flushing = false; }
        }

        // What it saved, so "Undo" can take it all back.
        sealed class LogItem { public string Kind { get; set; } public string A { get; set; } public string B { get; set; } public bool AddedMeaning { get; set; } }
        static string LogPath { get { return Path.Combine(Paths.Dir, "claude-learned.json"); } }

        List<LogItem> ReadLog()
        {
            try { return File.Exists(LogPath) ? JsonSerializer.Deserialize<List<LogItem>>(File.ReadAllText(LogPath)) ?? new List<LogItem>() : new List<LogItem>(); }
            catch { return new List<LogItem>(); }
        }

        static Dictionary<string, string[]> builtIn;
        static string[] BuiltIn(string typed)
        {
            if (builtIn == null) builtIn = Karaoke.BuiltInSpellings.GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            string[] m;
            return builtIn.TryGetValue(typed, out m) ? m : null;
        }

        int Apply(LearnReply reply)
        {
            if (reply == null) return 0;
            var log = ReadLog();
            int n = 0;
            foreach (var s in reply.Spellings ?? new List<Spell>())
            {
                string typed = (s.Typed ?? "").Trim().ToLowerInvariant(), lao = Karaoke.Proper((s.Lao ?? "").Trim());
                if (s.Confidence < Sure || typed.Length == 0 || lao.Length == 0 || !typed.All(ch => ch < 128) || !lao.Any(TextBuffer.IsThaiLao)) continue;
                if (mem.RemovedMeaning(typed, lao)) continue; // you said it doesn't mean that
                var mine = mem.MeaningsOf(typed) ?? BuiltIn(typed);
                bool added = false;
                // A new meaning goes after yours and the built-in ones (they keep leading); a known one gets a little more weight.
                if (mine == null) { mem.SetMeanings(typed, new[] { lao }, false); added = true; }
                else if (!mine.Contains(lao)) { mem.SetMeanings(typed, mine.Concat(new[] { lao }), false); added = true; }
                mem.Learned(typed, lao, 1);
                log.Add(new LogItem { Kind = "spelling", A = typed, B = lao, AddedMeaning = added });
                n++;
            }
            foreach (var p in reply.Pairs ?? new List<Pair>())
            {
                string a = Karaoke.Proper((p.First ?? "").Trim()), b = Karaoke.Proper((p.Second ?? "").Trim());
                if (p.Confidence < Sure || !a.Any(TextBuffer.IsThaiLao) || !b.Any(TextBuffer.IsThaiLao) || mem.RemovedPair(a, b)) continue;
                mem.LearnedPair(a, b);
                log.Add(new LogItem { Kind = "pair", A = a, B = b });
                n++;
            }
            try { File.WriteAllText(LogPath, JsonSerializer.Serialize(log)); } catch { }
            return n;
        }

        /// <summary>How many things Claude added (for Settings).</summary>
        public int LearnedCount { get { return ReadLog().Count; } }

        /// <summary>Take back everything Claude added.</summary>
        public int UndoAll()
        {
            var log = ReadLog();
            foreach (var item in log.AsEnumerable().Reverse())
            {
                if (item.Kind == "spelling")
                {
                    mem.Learned(item.A, item.B, -1);
                    if (item.AddedMeaning) mem.RemoveMeaning(item.A, item.B);
                }
                else if (item.Kind == "pair") mem.UnlearnPair(item.A, item.B);
            }
            try { File.Delete(LogPath); } catch { }
            SetStatus(settings.CloudLearning ? "On · undid " + log.Count + " things it had learned" : "Off");
            return log.Count;
        }
    }
}
