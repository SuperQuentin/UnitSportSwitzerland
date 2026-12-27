using System.Globalization;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.LayoutService;

/// <summary>
/// The command line of a custom interior's author (tools/building.sh, docs/notes/tools/custom-interiors.md), no server started:
/// <c>--lookup &lt;egid&gt; &lt;e&gt; &lt;n&gt;</c> (egid 0: whatever is at the point) and <c>--check &lt;file&gt;</c>. Reads
/// <c>LAYOUTS_CHUNKS</c> and <c>LAYOUTS_CUSTOM</c>. Numbers go in and out in the invariant culture, whatever the machine's.
/// </summary>
public static class Cli
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly JsonSerializerOptions Out = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static string Env(string k, string d) => Environment.GetEnvironmentVariable(k) is { Length: > 0 } v ? v : d;

    /// <summary>0 fine, 1 the layout has problems, 2 usage or no such building.</summary>
    public static int Run(string[] args)
    {
        var buildings = new Buildings(Path.GetFullPath(Env("LAYOUTS_CHUNKS", "terrain_chunks")));
        if (args[0] == "--lookup")
        {
            if (args.Length != 4 || !uint.TryParse(args[1], NumberStyles.None, Inv, out var egid)
                || !double.TryParse(args[2], NumberStyles.Float, Inv, out var e) || !double.TryParse(args[3], NumberStyles.Float, Inv, out var n)
                || !double.IsFinite(e) || !double.IsFinite(n))
                return Usage("--lookup <egid, 0 for the one at the point> <e> <n>   (LV95)");
            return Lookup(buildings, new CustomFolder(Path.GetFullPath(Env("LAYOUTS_CUSTOM", "assets/custom_interiors"))), egid, e, n);
        }
        return args.Length == 2 ? Check(buildings, args[1]) : Usage("--check <layout file>");
    }

    private static int Usage(string what) { Console.Error.WriteLine("usage: LayoutService " + what); return 2; }

    private static int Lookup(Buildings buildings, CustomFolder custom, uint egid, double e, double n)
    {
        var b = buildings.Find(egid, e, n);
        if (b == null) { Console.Error.WriteLine("no building there in the tiles (LAYOUTS_CHUNKS)"); return 2; }
        var o = b.Outline;
        double R(double v) => Math.Round(v, 3);
        object? customFrame = null;
        bool exists = b.Building.Egid != 0 && custom.Exists(b.Building.Egid);
        try { if (exists && custom.Read(b.Building.Egid) is { } l) customFrame = new { e = R(l.E), n = R(l.N), yawDeg = R(l.YawDeg) }; }
        catch (JsonException) { }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            egid = b.Building.Egid,
            kind = b.Building.Kind.ToString(),
            floors = b.Building.Floors,
            year = b.Building.YearBuilt,
            height = R(b.Building.MaxY - b.Building.MinY),
            frame = new { e = R(o.CenterE), n = R(o.CenterN), yawDeg = R(o.YawDeg) },
            size = new { length = R(o.Length), width = R(o.Width) },
            rings = o.LocalRings().Select(r => r.Select(p => new[] { R(p.X), R(p.Z) })),
            customFile = exists,
            customFrame,
        }, Out));
        return 0;
    }

    private static int Check(Buildings buildings, string file)
    {
        if (!File.Exists(file)) { Console.Error.WriteLine($"no such file: {file}"); return 2; }
        HouseLayout? l;
        try { l = HouseLayout.FromJson(File.ReadAllText(file)); }
        catch (JsonException ex) { Console.WriteLine($"not a layout: {ex.Message}"); return 1; }
        if (l == null || l.Egid == 0) { Console.WriteLine("not a layout, or it has no EGID"); return 1; }
        var b = buildings.Find(l.Egid, l.E, l.N);
        if (b == null || b.Building.Egid != l.Egid) { Console.Error.WriteLine($"no building with EGID {l.Egid} at {l.E.ToString(Inv)} / {l.N.ToString(Inv)} in the tiles"); return 2; }
        var rings = b.Outline.Rings.Select(r => r.Select(p => BuildingOutline.ToLocal(l.E, l.N, l.YawDeg, p.E, p.N)).ToArray()).ToList();
        var problems = l.Validate(rings, custom: true);
        string name = Path.GetFileNameWithoutExtension(file);
        if (uint.TryParse(name, NumberStyles.None, Inv, out var named) && named != l.Egid)
            problems.Add($"the file is named {named} but holds EGID {l.Egid}: the game ignores it");
        foreach (var p in problems) Console.WriteLine(p);
        if (problems.Count == 0) Console.WriteLine($"ok: EGID {l.Egid}, {l.Floors.Count} floor(s)");
        return problems.Count == 0 ? 0 : 1;
    }
}
