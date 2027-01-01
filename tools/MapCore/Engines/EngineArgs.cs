using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Map.Engines;

/// <summary>The command line of <c>tools/terrain.sh</c>, read strictly: an unknown option, a missing value or a value that starts with a dash is an error.</summary>
public sealed class EngineArgs
{
    private static readonly string[] Values = ["--town", "--radius", "--bbox", "--tiles-file", "--engine", "--data", "--source", "--surface", "--out", "--name", "--jobs", "--max-km2", "--cadastre", "--canton"];
    private static readonly string[] Flags = ["--no-cache", "--download", "--yes"];
    public static readonly string[] Commands = ["plan", "build", "engines", "list", "clean"];

    public string Command { get; private init; } = "";
    public string? Target { get; private set; }
    public List<string> Set { get; } = [];
    private readonly Dictionary<string, string> _values = [];
    private readonly HashSet<string> _flags = [];

    public string? this[string option] => _values.GetValueOrDefault(option);
    public bool Has(string flag) => _flags.Contains(flag);

    public static EngineArgs Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || !Commands.Contains(args[0])) throw new BadArgumentException($"a command first: {string.Join(", ", Commands)}");
        var a = new EngineArgs { Command = args[0] };
        for (int i = 1; i < args.Count; i++)
        {
            string o = args[i];
            if (a.Command == "clean" && a.Target == null && !o.StartsWith('-')) { a.Target = SafePaths.Name(o); continue; }
            if (Flags.Contains(o)) { a._flags.Add(o); continue; }
            if (o != "--set" && !Values.Contains(o)) throw new BadArgumentException($"unknown option {SafePaths.Clean(o)}");
            if (i + 1 >= args.Count || args[i + 1].StartsWith('-') || args[i + 1].Length == 0) throw new BadArgumentException($"{o} wants a value");
            string v = args[++i];
            if (v.Any(char.IsControl)) throw new BadArgumentException($"{o}: control characters");
            if (o == "--set") a.Set.Add(v);
            else if (!a._values.TryAdd(o, v)) throw new BadArgumentException($"{o} is given twice");
        }
        return a;
    }

    public int Int(string option, int fallback, int min, int max) => this[option] is not { } v ? fallback
        : int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int i) && i >= min && i <= max ? i : throw new BadArgumentException($"{option} is a whole number from {min} to {max}");

    /// <summary>The region in LV95 metres and the name it gets when none is typed.</summary>
    public ((int E0, int N0, int E1, int N1) Box, string Name) Region(Func<string, (string Name, double E, double N)?> town)
    {
        if (new[] { "--town", "--bbox", "--tiles-file" }.Count(o => this[o] != null) != 1) throw new BadArgumentException("the region is one of --town NAME [--radius KM], --bbox E0,N0,E1,N1 or --tiles-file FILE");
        if (this["--town"] is { } name)
        {
            if (town(name) is not { } t) throw new BadArgumentException($"no place called {SafePaths.Clean(name)}");
            int r = Int("--radius", 2, 1, 50);
            int e = (int)Math.Round(t.E / 1000), n = (int)Math.Round(t.N / 1000);
            return (((e - r) * 1000, (n - r) * 1000, (e + r) * 1000, (n + r) * 1000), SafePaths.Slug(t.Name));
        }
        if (this["--radius"] != null) throw new BadArgumentException("--radius goes with --town");
        if (this["--bbox"] is { } box)
        {
            var v = box.Split(',');
            var k = new int[4];
            if (v.Length != 4 || !Enumerable.Range(0, 4).All(i => int.TryParse(v[i], NumberStyles.None, CultureInfo.InvariantCulture, out k[i]))) throw new BadArgumentException("--bbox is E0,N0,E1,N1 in LV95 metres");
            return ((k[0], k[1], k[2], k[3]), string.Create(CultureInfo.InvariantCulture, $"{k[0] / 1000}-{k[1] / 1000}"));
        }
        string file = this["--tiles-file"]!;
        if (!File.Exists(file) || new FileInfo(file).Length > 1 << 20) throw new BadArgumentException("--tiles-file is a list of kilometre tiles (E-N), at most 1 MB");
        List<TileId> tiles;
        try { tiles = TileId.ReadList(file).ToList(); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or IndexOutOfRangeException or InvalidDataException) { throw new BadArgumentException("--tiles-file: not a list of E-N tiles"); }
        if (tiles.Count == 0) throw new BadArgumentException("--tiles-file is empty");
        if (tiles.Any(t => t.E is < 2000 or > 3000 || t.N is < 1000 or > 2000)) throw new BadArgumentException("--tiles-file: a tile outside Switzerland");
        int e0 = tiles.Min(t => t.E), n0 = tiles.Min(t => t.N), e1 = tiles.Max(t => t.E) + 1, n1 = tiles.Max(t => t.N) + 1;
        // the stages work on a box: a list with holes would build more than it says
        if (tiles.Distinct().Count() != (e1 - e0) * (n1 - n0)) throw new BadArgumentException("--tiles-file has to fill a rectangle of kilometres");
        return ((e0 * 1000, n0 * 1000, e1 * 1000, n1 * 1000), $"{e0}-{n0}");
    }
}
