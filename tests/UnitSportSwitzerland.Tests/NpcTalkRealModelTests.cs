using System.Diagnostics;
using System.Text.Json;
using UnitSport.Adventure.Errands;
using UnitSport.Adventure.Places;
using UnitSport.Core;
using UnitSport.Npc;
using UnitSport.Npc.Model;
using UnitSport.Npc.News;
using UnitSport.Npc.Talk;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>
/// Real conversations with the real model (#2345, <c>docs/notes/npc/conversations.md</c>): not a test, a harness. It runs only when
/// <c>UNITSPORT_NPC_REAL=1</c> with <c>UNITSPORT_NPC_LLAMA</c> (the llama-server) and <c>UNITSPORT_NPC_MODEL_FILE</c> (the .gguf) set; the
/// program listens on 127.0.0.1 only and ends with the test. Every case is a giver of another kind, canton, language, weather and hour;
/// it opens the talk, answers every turn to the goodbye the way a player would (warm, curious, blunt in turn), and records the lines, who wrote
/// them and why not the model, the time the player waited, and every raw request and reply. Some givers follow the news (made-up items, all
/// three answers to the remark) and some are visited a second time, to see what they remember; no request may hold a checked news line. The model
/// runs as the game runs it: in two requests (<see cref="TwoStepNpcModel"/>) and warmed up first (<see cref="WarmedModel"/>), with the
/// shipped patience (<c>UNITSPORT_NPC_PATIENCE</c> for another). Output: <c>test_output/npc-talk/</c> (or <c>UNITSPORT_NPC_OUT</c>).
/// <c>UNITSPORT_NPC_ONLY=3,5</c> runs those cases alone; <c>UNITSPORT_NPC_ROUND</c> names the output files. Two runs side by side, one per card:
/// <c>dotnet test --no-build</c> with another <c>_ONLY</c>, <c>_ROUND</c> and <c>GGML_VK_VISIBLE_DEVICES</c> each.
/// </summary>
public class NpcTalkRealModelTests(ITestOutputHelper output)
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "UnitSportSwitzerland.csproj"))) dir = Path.GetDirectoryName(dir);
        return dir!;
    }

    private sealed record Case(int N, string Canton, GiverKind Kind, string? Weather, int Month, int Hour, bool Prepared, double ReadSeconds, int Elev);

    private static readonly Case[] Cases =
    [
        new(1, "VS", GiverKind.HutWarden, "snow", 1, 9, true, 3, 2600),
        new(2, "BE", GiverKind.Postmaster, "clear", 6, 15, false, 0, 560),
        new(3, "TI", GiverKind.Host, "cloudy", 4, 19, true, 3, 300),
        new(4, "GR", GiverKind.Senn, "clear", 7, 11, false, 0, 1900),
        new(5, "ZH", GiverKind.StationMaster, "overcast", 11, 7, true, 3, 410),
        new(6, "VD", GiverKind.ShipMaster, "clear", 8, 17, false, 0, 372),
        new(7, "LU", GiverKind.Farmer, "cloudy", 10, 10, true, 3, 520),
        new(8, "GE", GiverKind.Dairy, null, 3, 12, false, 0, 380),
        new(9, "UR", GiverKind.HutWarden, "snow", 12, 14, true, 3, 2100),
        new(10, "SG", GiverKind.Farmer, "clear", 5, 8, false, 0, 700),
        new(11, "BS", GiverKind.Postmaster, "overcast", 2, 21, true, 3, 260),
        new(12, "FR", GiverKind.Host, "clear", 9, 13, false, 0, 640),
        new(13, "NE", GiverKind.Senn, "cloudy", 6, 16, true, 3, 1200),
        new(14, "AG", GiverKind.StationMaster, "clear", 1, 6, false, 0, 380),
    ];

    /// <summary>A case whose giver follows the news: the made-up item, its figure (no request may hold it) and the answer to the remark.</summary>
    private sealed record News(NewsKind Kind, string Where, string Line, string Figure, int Answer);

    private static readonly Dictionary<int, News> Following = new()
    {
        [1] = new(NewsKind.Avalanche, "above Zermatt", "The avalanche bulletin puts the danger above Zermatt at considerable above 2250 metres.", "2250", 1),
        [3] = new(NewsKind.Road, "on the A2 near Faido", "The road desk says the A2 near Faido is shut until 17:45 after a rockfall.", "17:45", 0),
        [5] = new(NewsKind.Rail, "between Zurich and Winterthur", "The railway says trains between Zurich and Winterthur run 35 minutes late because of a broken switch.", "35 minutes", 1),
        [9] = new(NewsKind.Weather, "in the Urseren valley", "The weather service expects up to 65 centimetres of new snow in the Urseren valley by Friday.", "65 centimetres", 2),
        [12] = new(NewsKind.Event, "in Bulle", "The town says the autumn market in Bulle opens with 140 stalls.", "140 stalls", 1),
    };

    /// <summary>A model that writes every request and reply down, with the time it took.</summary>
    private sealed class Recording(INpcModel inner, string path) : INpcModel
    {
        private readonly object _gate = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        /// <summary>Every request's body, from the moment it is asked: what the leak check reads.</summary>
        public readonly List<string> Bodies = [];
        public bool Available => inner.Available;

        public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
        {
            long t0 = _clock.ElapsedMilliseconds;
            long first = -1;
            string body = HttpNpcModel.Body(request, "npc");
            lock (_gate) Bodies.Add(body);
            var reply = await inner.Ask(request, s => { if (first < 0) first = _clock.ElapsedMilliseconds - t0; onText?.Invoke(s); }, cancel);
            var row = new
            {
                at = t0, ms = _clock.ElapsedMilliseconds - t0, firstTokenMs = first, state = reply.State.ToString(), error = reply.Error,
                lastMessage = request.Messages[^1].Text, temperature = request.Temperature, body, messages = request.Messages.Count, reply = reply.Text,
                maxTokens = request.MaxTokens,
            };
            lock (_gate) File.AppendAllText(path, JsonSerializer.Serialize(row) + "\n");
            return reply;
        }

        public void Dispose() { }
    }

    /// <summary>Prompt A/B (TalkPromptAb): one row per reply the engine asked for, as the engine sees it (V2: both requests together).</summary>
    private sealed class Metered(INpcModel inner) : INpcModel
    {
        public readonly List<(long Ms, long First, string State)> Rows = [];
        public bool Available => inner.Available;

        public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
        {
            var sw = Stopwatch.StartNew();
            long first = -1;
            var reply = await inner.Ask(request, s => { if (first < 0) first = sw.ElapsedMilliseconds; onText?.Invoke(s); }, cancel);
            if (request.Schema == TalkPrompt.Schema || request.Schema == TalkPrompt.LineSchema) lock (Rows) Rows.Add((sw.ElapsedMilliseconds, first, reply.State.ToString()));
            return reply;
        }

        public void Dispose() { }
    }

    private static long Percentile(IEnumerable<long> values, double p)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * p))];
    }

    /// <summary>MiB in use on the card of <c>UNITSPORT_NPC_GPU</c> (nvidia-smi's number), -1 when unknown.</summary>
    private static int GpuUsedMiB()
    {
        if (Environment.GetEnvironmentVariable("UNITSPORT_NPC_GPU") is not { Length: > 0 } gpu) return -1;
        using var p = Process.Start(new ProcessStartInfo("nvidia-smi", ["-i", gpu, "--query-gpu=memory.used", "--format=csv,noheader,nounits"]) { RedirectStandardOutput = true, UseShellExecute = false })!;
        string said = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return int.TryParse(said.Trim(), out int mib) ? mib : -1;
    }

    /// <summary>The givers visited a second time.</summary>
    private static readonly int[] SecondVisits = [2, 5, 7, 12];

    /// <summary>Of those, the ones where somebody else comes the second time.</summary>
    private const int OtherVisitor = 5;

    [Trait("Reads", "Repo")]
    [Fact]
    public async Task RealConversations()
    {
        if (Environment.GetEnvironmentVariable("UNITSPORT_NPC_REAL") != "1") return;
        string program = Environment.GetEnvironmentVariable("UNITSPORT_NPC_LLAMA")!, file = Environment.GetEnvironmentVariable("UNITSPORT_NPC_MODEL_FILE")!;
        string outDir = Environment.GetEnvironmentVariable("UNITSPORT_NPC_OUT") ?? Path.Combine(Root(), "test_output", "npc-talk");
        string round = Environment.GetEnvironmentVariable("UNITSPORT_NPC_ROUND") ?? "run";
        double patience = double.TryParse(Environment.GetEnvironmentVariable("UNITSPORT_NPC_PATIENCE"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double pat) ? pat : TalkHost.DefaultPatience;
        var only = (Environment.GetEnvironmentVariable("UNITSPORT_NPC_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
        Directory.CreateDirectory(outDir);
        string rawPath = Path.Combine(outDir, $"{round}-raw.jsonl"), textPath = Path.Combine(outDir, $"{round}.txt"), jsonPath = Path.Combine(outDir, $"{round}.json");
        File.Delete(rawPath);
        var tables = NpcTables.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "people.json")));
        var written = TalkWritten.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "talk.json")));
        var pois = PoiCatalogue.Fixture();

        int gpuBefore = GpuUsedMiB();
        using var local = LocalNpcModel.Create(program, file, (l, w) => output.WriteLine((w ? "WARN " : "") + l), new GpuAdapter("NVIDIA GeForce RTX 2080 Ti", AdapterKind.Discrete));
        Assert.True(local is LocalNpcModel, "the local model could not be made");
        var recording = new Recording(local, rawPath);
        var metered = new Metered(new TwoStepNpcModel(recording));
        var sw = Stopwatch.StartNew();
        using var model = new WarmedModel(metered, warm: true);
        await model.Ready.WaitAsync(TimeSpan.FromMinutes(8));
        Assert.True(model.Available, "the model did not warm up");
        double warmedS = sw.Elapsed.TotalSeconds;
        int gpuLoaded = GpuUsedMiB();
        output.WriteLine($"warmed up in {warmedS:0.0} s");
        var text = new System.Text.StringBuilder($"warmed up in {warmedS:0.0} s, patience {patience} s\n\n");
        var json = new List<object>();
        var reasons = new SortedDictionary<string, int>();
        var waits = new List<long>();
        var by = new SortedDictionary<string, int>();
        var leaks = new List<string>();
        int rejected = 0, asks = 0, turns = 0;

        foreach (var c in Cases)
        {
            if (only.Count > 0 && !only.Contains(c.N)) continue;
            var giver = new Giver($"giver:test:{c.N}", c.Kind, PoiCatalogue.FixtureE + c.N * 3, PoiCatalogue.FixtureN, 0f, c.Canton, c.Elev, "Test", "test");
            var moment = new NpcMoment(new DateOnly(2026, c.Month, 3 + c.N), c.Hour);
            var sheet = NpcSheet.ForGiver(giver, pois, moment, tables);
            var item = Following.GetValueOrDefault(c.N);
            // a giver with news is one whose seed follows it: another id until it is
            for (int k = 0; item != null && !TalkNews.Brings(sheet.Seed); k++)
            {
                giver = new Giver($"giver:test:{c.N}:{k}", c.Kind, PoiCatalogue.FixtureE + c.N * 3, PoiCatalogue.FixtureN, 0f, c.Canton, c.Elev, "Test", "test");
                sheet = NpcSheet.ForGiver(giver, pois, moment, tables);
            }
            var book = item == null ? NewsBook.Empty : new NewsBook([new NewsPack(NewsPack.Format, c.Canton, DateTime.UtcNow,
            [
                new(new NewsFact { Id = "harness:" + c.N, Kind = item.Kind, What = item.Line, Where = item.Where, Source = "made up", Numbers = [item.Figure],
                    Published = DateTime.UtcNow, Expires = DateTime.UtcNow.AddDays(1), Cantons = [c.Canton] }, item.Line, NewsWriter.By.Written),
            ])]);
            var ctx = new TalkContext { NpcId = giver.Id, Sheet = sheet, Canton = c.Canton, Kind = GiverCatalogue.Tag(c.Kind), Moment = moment, Weather = c.Weather };
            string visitor = "Lea";
            int before = recording.Bodies.Count;   // the case before has ended: nothing asks now
            using var engine = new TalkEngine(new TalkHost
            {
                News = () => book,
                Context = _ => ctx, Distance = (_, _) => 2, ServerModel = model, Written = written, Now = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency,
                Patience = patience, MinAnswerGap = 0, MaxParallel = 3, Trace = m => { if (m.Contains("rejected") || m.Contains("failed")) lock (text) text.AppendLine("    [trace] " + m); }, NameOf = _ => visitor,
            });
            var shown = new List<(TalkShown S, long At)>();
            var clock = Stopwatch.StartNew();
            engine.Shown += s => { lock (shown) shown.Add((s, clock.ElapsedMilliseconds)); };

            async Task<(TalkShown S, long At)> Next(int after)
            {
                var end = DateTime.UtcNow.AddSeconds(patience + 30);
                while (DateTime.UtcNow < end)
                {
                    lock (shown) if (shown.Count > after) return shown[after];
                    await Task.Delay(10);
                }
                return default;
            }

            void Print(TalkShown s, long waited)
            {
                var turn = s.Turn;
                text.AppendLine($"  {sheet.Name}: {turn.Line}");
                text.AppendLine($"  ? {turn.Question}");
                for (int i = 0; i < 3; i++) text.AppendLine($"    {i + 1}. {turn.Options[i]}");
                text.AppendLine($"  [turn {s.TurnNo} by {turn.By}{(s.Reason.Length > 0 ? ", " + s.Reason : "")}{(turn.Beat.Length > 0 ? ", " + turn.Beat : "")}, waited {waited} ms]");
            }

            if (c.Prepared)
            {
                engine.Prepare(1, giver.Id);
                await Task.Delay(4000);   // the player walks up
            }
            long opened = clock.ElapsedMilliseconds;
            engine.Open(1, giver.Id);
            var rows = new List<object>();
            text.AppendLine($"=== case {c.N}: {c.Canton}, {c.Kind}, {c.Weather ?? "no weather"}, month {c.Month}, {c.Hour}:00, greeting {(c.Prepared ? "prepared" : "not prepared")}, reads {c.ReadSeconds} s");
            text.AppendLine(sheet.ForPrompt());
            text.AppendLine();
            int seen = 0;
            for (int t = 0; t < TalkLimits.MaxTurns; t++)
            {
                var got = await Next(seen);
                if (got.S.Turn == null) { text.AppendLine($"[turn {t}: nothing]"); break; }
                seen++;
                long waited = got.At - opened;
                turns++;
                waits.Add(waited);
                Print(got.S, waited);
                string reason = got.S.Reason.Length == 0 ? "model" : got.S.Reason;
                by[reason] = by.GetValueOrDefault(reason) + 1;
                rows.Add(new { turn = t, by = got.S.Turn.By.ToString(), reason = got.S.Reason, beat = got.S.Turn.Beat, waitedMs = waited, line = got.S.Turn.Line, question = got.S.Turn.Question, options = got.S.Turn.Options });
                await Task.Delay(TimeSpan.FromSeconds(c.ReadSeconds));
                int pick = item != null && got.S.Turn.Beat == "news-lead" ? item.Answer : (c.N + t) % 3;
                text.AppendLine($"  -> {pick + 1}. {got.S.Turn.Options[pick]}");
                opened = clock.ElapsedMilliseconds;
                var a = engine.Answer(1, giver.Id, t, pick);
                if (a != (t == TalkLimits.MaxTurns - 1 ? TalkAnswer.Ended : TalkAnswer.Ok)) { text.AppendLine($"  [answer refused: {a}]"); break; }
            }
            text.AppendLine($"  stats: {engine.Stats}");
            rejected += engine.Stats.Rejected;
            asks += engine.Stats.Asked;
            foreach (var (why, n) in engine.Stats.Reasons) reasons[why] = reasons.GetValueOrDefault(why) + n;
            object? second = null;
            if (SecondVisits.Contains(c.N))
            {
                // the same giver again, the same memory: not counted in the numbers above
                engine.Leave(1, giver.Id);
                if (c.N == OtherVisitor) visitor = "Tom";
                await Task.Delay(500);
                lock (shown) seen = shown.Count;
                opened = clock.ElapsedMilliseconds;
                engine.Open(1, giver.Id);
                var got = await Next(seen);
                if (got.S.Turn != null)
                {
                    var memory = engine.Memory.Of(giver.Id, Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
                    string told = TalkPrompt.Build(ctx, memory, [], visitor).Messages[^1].Text;
                    text.AppendLine($"  --- second visit ({visitor}); the model was told: " + told);
                    Print(got.S, got.At - opened);
                    second = new { told, by = got.S.Turn.By.ToString(), line = got.S.Turn.Line, question = got.S.Turn.Question, options = got.S.Turn.Options };
                }
            }
            // the checked line and its figure are for the player alone: no request of this case, later visit included, may hold them
            if (item != null && recording.Bodies.Skip(before).Any(x => x.Contains(item.Figure, StringComparison.Ordinal) || x.Contains(item.Line, StringComparison.Ordinal)))
                leaks.Add($"case {c.N}");
            if (leaks.Count > 0) text.AppendLine("  LEAK: " + string.Join(", ", leaks));
            text.AppendLine();
            json.Add(new { c.N, c.Canton, kind = c.Kind.ToString(), sheet = sheet.ForPrompt(), turns = rows, secondVisit = second });
            output.WriteLine($"case {c.N}: {engine.Stats}");
            File.WriteAllText(textPath, text.ToString());
        }
        List<(long Ms, long First, string State)> replies;
        lock (metered.Rows) replies = [.. metered.Rows];
        var timed = replies.Where(r => r.State != nameof(NpcReplyState.Cancelled)).Select(r => r.Ms).ToList();
        var metrics = new
        {
            patience, warmedS, gpu = Environment.GetEnvironmentVariable("UNITSPORT_NPC_GPU"), gpuBeforeMiB = gpuBefore, gpuLoadedMiB = gpuLoaded, gpuEndMiB = GpuUsedMiB(),
            turns, turnsBy = by, asks, rejected, reasons, leaks,
            replyMs = new { n = timed.Count, p50 = Percentile(timed, 0.5), p90 = Percentile(timed, 0.9), max = Percentile(timed, 1) },
            waitMs = new { p50 = Percentile(waits, 0.5), p90 = Percentile(waits, 0.9), max = Percentile(waits, 1) },
            replyStates = replies.GroupBy(r => r.State).ToDictionary(g => g.Key, g => g.Count()),
        };
        string summary = JsonSerializer.Serialize(metrics, new JsonSerializerOptions { WriteIndented = true });
        text.AppendLine("TOTAL: " + summary);
        File.WriteAllText(textPath, text.ToString());
        File.WriteAllText(Path.Combine(outDir, $"{round}-metrics.json"), summary);
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine(summary);
        Assert.True(turns > 0);
        Assert.Empty(leaks);
    }
}
