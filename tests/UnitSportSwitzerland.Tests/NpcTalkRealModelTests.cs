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
/// it opens the talk, answers three turns the way a player would (warm, curious, blunt in turn), and records the lines, who wrote them, the
/// time the player waited, and every raw request and reply. Output: <c>test_output/npc-talk/</c> (or <c>UNITSPORT_NPC_OUT</c>).
/// <c>UNITSPORT_NPC_ONLY=3,5</c> runs those cases alone; <c>UNITSPORT_NPC_ROUND</c> names the output files.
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

    /// <summary>A model that writes every request and reply down, with the time it took.</summary>
    private sealed class Recording(INpcModel inner, string path) : INpcModel
    {
        private readonly object _gate = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        public bool Available => inner.Available;

        public async Task<NpcReply> Ask(NpcRequest request, Action<string>? onText = null, CancellationToken cancel = default)
        {
            long t0 = _clock.ElapsedMilliseconds;
            long first = -1;
            var reply = await inner.Ask(request, s => { if (first < 0) first = _clock.ElapsedMilliseconds - t0; onText?.Invoke(s); }, cancel);
            var row = new
            {
                at = t0, ms = _clock.ElapsedMilliseconds - t0, firstTokenMs = first, state = reply.State.ToString(), error = reply.Error,
                lastMessage = request.Messages[^1].Text, messages = request.Messages.Count, reply = reply.Text,
            };
            lock (_gate) File.AppendAllText(path, JsonSerializer.Serialize(row) + "\n");
            return reply;
        }

        public void Dispose() { }
    }

    [Fact]
    public async Task RealConversations()
    {
        if (Environment.GetEnvironmentVariable("UNITSPORT_NPC_REAL") != "1") return;
        string program = Environment.GetEnvironmentVariable("UNITSPORT_NPC_LLAMA")!, file = Environment.GetEnvironmentVariable("UNITSPORT_NPC_MODEL_FILE")!;
        string outDir = Environment.GetEnvironmentVariable("UNITSPORT_NPC_OUT") ?? Path.Combine(Root(), "test_output", "npc-talk");
        string round = Environment.GetEnvironmentVariable("UNITSPORT_NPC_ROUND") ?? "run";
        var only = (Environment.GetEnvironmentVariable("UNITSPORT_NPC_ONLY") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToHashSet();
        Directory.CreateDirectory(outDir);
        string rawPath = Path.Combine(outDir, $"{round}-raw.jsonl"), textPath = Path.Combine(outDir, $"{round}.txt"), jsonPath = Path.Combine(outDir, $"{round}.json");
        File.Delete(rawPath);
        var tables = NpcTables.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "people.json")));
        var written = TalkWritten.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "npc", "talk.json")));
        var pois = PoiCatalogue.Fixture();

        using var local = LocalNpcModel.Create(program, file, (l, w) => output.WriteLine((w ? "WARN " : "") + l), new GpuAdapter("NVIDIA GeForce RTX 2080 Ti", AdapterKind.Discrete));
        Assert.True(local is LocalNpcModel, "the local model could not be made");
        var model = new Recording(local, rawPath);

        // the first request starts the program: how long a player with a cold model waits for nothing
        var sw = Stopwatch.StartNew();
        var warm = await model.Ask(new NpcRequest("You answer in one short sentence.", [NpcMessage.User("hello")]) { MaxTokens = 8, Timeout = TimeSpan.FromMinutes(3) });
        output.WriteLine($"warm-up: {warm.State} in {sw.Elapsed.TotalSeconds:0.0} s");
        var text = new System.Text.StringBuilder($"warm-up: {warm.State} in {sw.Elapsed.TotalSeconds:0.0} s\n\n");
        var json = new List<object>();
        var stats = new List<string>();
        int rejected = 0, fell = 0, asks = 0, turns = 0;

        foreach (var c in Cases)
        {
            if (only.Count > 0 && !only.Contains(c.N)) continue;
            var giver = new Giver($"giver:test:{c.N}", c.Kind, PoiCatalogue.FixtureE + c.N * 3, PoiCatalogue.FixtureN, 0f, c.Canton, c.Elev, "Test", "test");
            var moment = new NpcMoment(new DateOnly(2026, c.Month, 3 + c.N), c.Hour);
            var sheet = NpcSheet.ForGiver(giver, pois, moment, tables);
            var ctx = new TalkContext { NpcId = giver.Id, Sheet = sheet, Canton = c.Canton, Kind = GiverCatalogue.Tag(c.Kind), Moment = moment, Weather = c.Weather };
            using var engine = new TalkEngine(new TalkHost
            {
                Context = _ => ctx, Distance = (_, _) => 2, ServerModel = model, Written = written, Now = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency,
                Patience = 3.5, MinAnswerGap = 0, MaxParallel = 3, Trace = m => { if (m.Contains("rejected") || m.Contains("failed")) lock (text) text.AppendLine("    [trace] " + m); }, NameOf = _ => "Visitor",
            });
            var shown = new List<(TalkShown S, long At)>();
            var clock = Stopwatch.StartNew();
            engine.Shown += s => { lock (shown) shown.Add((s, clock.ElapsedMilliseconds)); };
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
            for (int t = 0; t < 4; t++)
            {
                var end = DateTime.UtcNow.AddSeconds(30);
                while (true)
                {
                    lock (shown) if (shown.Any(x => x.S.TurnNo == t)) break;
                    if (DateTime.UtcNow > end) break;
                    await Task.Delay(10);
                }
                (TalkShown S, long At) got;
                lock (shown) got = shown.LastOrDefault(x => x.S.TurnNo == t);
                if (got.S.Turn == null) { text.AppendLine($"[turn {t}: nothing in 30 s]"); break; }
                long waited = got.At - opened;
                turns++;
                text.AppendLine($"  {sheet.Name}: {got.S.Turn.Line}");
                text.AppendLine($"  ? {got.S.Turn.Question}");
                for (int i = 0; i < 3; i++) text.AppendLine($"    {i + 1}. {got.S.Turn.Options[i]}");
                text.AppendLine($"  [turn {t} by {got.S.Turn.By}, waited {waited} ms]");
                rows.Add(new { turn = t, by = got.S.Turn.By.ToString(), waitedMs = waited, line = got.S.Turn.Line, question = got.S.Turn.Question, options = got.S.Turn.Options, beat = got.S.Turn.Beat });
                if (t == 3) break;
                await Task.Delay(TimeSpan.FromSeconds(c.ReadSeconds));
                int pick = (c.N + t) % 3;
                text.AppendLine($"  -> {pick + 1}. {got.S.Turn.Options[pick]}");
                opened = clock.ElapsedMilliseconds;
                var a = engine.Answer(1, giver.Id, t, pick);
                if (a != TalkAnswer.Ok) { text.AppendLine($"  [answer refused: {a}]"); break; }
            }
            text.AppendLine($"  stats: {engine.Stats}");
            text.AppendLine();
            json.Add(new { c.N, c.Canton, kind = c.Kind.ToString(), sheet = sheet.ForPrompt(), turns = rows, stats = engine.Stats.ToString() });
            rejected += engine.Stats.Rejected;
            fell += engine.Stats.Fallback;
            asks += engine.Stats.Asked;
            stats.Add($"case {c.N}: {engine.Stats}");
            output.WriteLine($"case {c.N}: {engine.Stats}");
            File.WriteAllText(textPath, text.ToString());
        }
        text.AppendLine($"TOTAL: {turns} turns, {asks} model asks, {rejected} rejected, {fell} falls to written lines");
        File.WriteAllText(textPath, text.ToString());
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true }));
        output.WriteLine($"TOTAL: {turns} turns, {asks} asks, {rejected} rejected, {fell} falls");
        Assert.True(turns > 0);
    }
}
