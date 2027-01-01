using System.Globalization;
using System.Text.Json;

namespace UnitSport.Map.Engines;

/// <summary>One option of a pass: a number in a range, or one of a few words.</summary>
public sealed record PassOption(string Name, string Default, double Min, double Max, string Help, string[]? Words = null)
{
    public string Check(string pass, string value)
    {
        if (Words != null) return Words.Contains(value) ? value : throw new BadArgumentException($"{pass}.{Name} is one of {string.Join(", ", Words)}");
        return double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double d) && d >= Min && d <= Max
            ? d.ToString(CultureInfo.InvariantCulture)
            : throw new BadArgumentException(string.Create(CultureInfo.InvariantCulture, $"{pass}.{Name} is a number from {Min} to {Max}"));
    }
}

public sealed record PassRun(Pass Pass, IReadOnlyDictionary<string, string> Options);

/// <summary>
/// An engine (#3565): which passes, in which order, with which options. Read from JSON that can say nothing else: a pass not in
/// <see cref="Passes.All"/>, an unknown option or a value out of its range is an error, and no field holds a program, a path or an address.
/// </summary>
public sealed record TerrainEngine(string Name, string Summary, IReadOnlyList<PassRun> Runs)
{
    private const int MaxJson = 64 * 1024;

    public static readonly string[] BuiltIn = ["classic", "realistic"];

    public static TerrainEngine Load(string name)
    {
        if (!BuiltIn.Contains(name)) throw new BadArgumentException($"no engine of that name: {string.Join(", ", BuiltIn)}");
        using var s = typeof(TerrainEngine).Assembly.GetManifestResourceStream($"engine.{name}.json") ?? throw new InvalidOperationException($"engine.{name}.json is not embedded");
        using var r = new StreamReader(s);
        return Parse(r.ReadToEnd());
    }

    public static TerrainEngine Parse(string json)
    {
        if (json.Length > MaxJson) throw new BadArgumentException("an engine file is at most 64 KB");
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 6 });
            string? name = null, summary = null;
            var runs = new List<PassRun>();
            foreach (var p in doc.RootElement.EnumerateObject())
                switch (p.Name)
                {
                    case "name": name = SafePaths.Name(p.Value.GetString() ?? ""); break;
                    case "summary": summary = SafePaths.Clean(p.Value.GetString() ?? ""); break;
                    case "passes":
                        foreach (var e in p.Value.EnumerateArray())
                        {
                            Pass? pass = null;
                            var set = new Dictionary<string, string>();
                            foreach (var q in e.EnumerateObject())
                                switch (q.Name)
                                {
                                    case "pass": pass = Passes.Find(q.Value.GetString() ?? ""); break;
                                    case "set":
                                        foreach (var o in q.Value.EnumerateObject())
                                            set[o.Name] = o.Value.ValueKind == JsonValueKind.Number ? o.Value.GetRawText() : o.Value.GetString() ?? "";
                                        break;
                                    default: throw new BadArgumentException($"an engine's pass has no \"{SafePaths.Clean(q.Name)}\"");
                                }
                            if (pass == null) throw new BadArgumentException("an engine's pass has no name");
                            runs.Add(new PassRun(pass, Filled(pass, set)));
                        }
                        break;
                    default: throw new BadArgumentException($"an engine has no \"{SafePaths.Clean(p.Name)}\"");
                }
            if (name == null || summary == null) throw new BadArgumentException("an engine has a name, a summary and passes");
            var engine = new TerrainEngine(name, summary, runs);
            engine.CheckOrder();
            return engine;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { throw new BadArgumentException("not an engine file: " + SafePaths.Clean(e.Message)); }
    }

    private static Dictionary<string, string> Filled(Pass pass, IReadOnlyDictionary<string, string> set)
    {
        foreach (var k in set.Keys)
            if (pass.Options.All(o => o.Name != k)) throw new BadArgumentException($"{pass.Id} has no option \"{SafePaths.Clean(k)}\"" + (pass.Options.Length == 0 ? "" : $": {string.Join(", ", pass.Options.Select(o => o.Name))}"));
        return pass.Options.ToDictionary(o => o.Name, o => set.TryGetValue(o.Name, out var v) ? o.Check(pass.Id, v) : o.Default);
    }

    /// <summary><c>--set pass.option=value</c>.</summary>
    public TerrainEngine With(string assignment)
    {
        int eq = assignment.IndexOf('='), dot = assignment.IndexOf('.');
        if (dot <= 0 || eq <= dot) throw new BadArgumentException("--set is pass.option=value");
        var pass = Passes.Find(assignment[..dot]);
        int at = Runs.ToList().FindIndex(r => r.Pass == pass);
        if (at < 0) throw new BadArgumentException($"{Name} has no pass {pass.Id}");
        var set = new Dictionary<string, string>(Runs[at].Options) { [assignment[(dot + 1)..eq]] = assignment[(eq + 1)..] };
        var runs = Runs.ToList();
        runs[at] = new PassRun(pass, Filled(pass, set));
        return this with { Runs = runs };
    }

    private void CheckOrder()
    {
        var ids = Runs.Select(r => r.Pass.Id).ToList();
        if (ids.Distinct().Count() != ids.Count) throw new BadArgumentException("an engine runs a pass once");
        if (ids.Count == 0 || ids[0] != "heights" || ids[^1] != "check") throw new BadArgumentException("an engine starts with heights and ends with check");
        for (int i = 0; i < ids.Count; i++)
        {
            foreach (var need in Runs[i].Pass.Needs)
                if (ids.IndexOf(need) is var k && (k < 0 || k > i)) throw new BadArgumentException($"{ids[i]} goes after {need}");
            foreach (var later in Runs[i].Pass.Before)
                if (ids.IndexOf(later) is var k and >= 0 && k < i) throw new BadArgumentException($"{ids[i]} goes before {later}");
        }
    }

    public bool NeedsSurface => Runs.Any(r => r.Pass.Id == "surfacecover" || r.Pass.Id == "trees" && r.Options["source"] == "canopy");
}
