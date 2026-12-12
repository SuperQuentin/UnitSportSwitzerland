using System.Globalization;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Measured traffic for a region built from open data (#2229, Ontario P7a): GeoJSON road stretches with an AADT into
/// <c>traffic_counts.tsv</c> beside the leaves (<see cref="TrafficCountFormat"/>), which the game spreads its cars by
/// (<c>World.TrafficCounts</c>).
///
/// <code>
/// --cube-counts --cube-out REGION --counts "FILE|AADT_FIELD|SOURCE|YEAR[|ROAD_FIELD]" [--counts ...] [--cube-geo-box S,W,N,E]
/// </code>
/// London: the City of London's "Traffic Volumes" (OpenData_Transportation layer 21, <c>VolumeCount</c>, refreshed
/// 2023) and MTO's iCorridor Historical AADT for the 401 and 402 (<c>AADT19</c>). Lines and multilines in WGS84; a stretch
/// is kept when any of its points is in the box. A neighbourhood street counted over <see cref="NeighbourhoodMax"/> is a
/// typo in the source (Cheapside St reads 110,000) and is left out, logged.
/// </summary>
public static class GeoCountStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-counts");

    /// <summary>The most a street the City classes as a neighbourhood street or connector carries (its collectors run 5–15k; Adelaide St N, an arterial it classes so, 26k).</summary>
    public const int NeighbourhoodMax = 40_000;

    public static int Run(IReadOnlyList<string> args)
    {
        string? region = null;
        var specs = new List<string>();
        (double S, double W, double N, double E)? box = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-counts": break;
                case "--cube-out": region = args[++i]; break;
                case "--counts": specs.Add(args[++i]); break;
                case "--cube-geo-box":
                    var g = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (g.Length != 4) { Console.Error.WriteLine("--cube-geo-box S,W,N,E (degrees)"); return 2; }
                    box = (g[0], g[1], g[2], g[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-counts: unknown option {args[i]}"); return 2;
            }
        }
        if (region == null || specs.Count == 0)
        {
            Console.Error.WriteLine("--cube-counts --cube-out REGION --counts \"FILE|AADT_FIELD|SOURCE|YEAR[|ROAD_FIELD]\" ... [--cube-geo-box S,W,N,E]");
            return 2;
        }
        var rows = new List<TrafficCount>();
        var sources = new List<string>();
        foreach (var spec in specs)
        {
            var parts = spec.Split('|');
            if (parts.Length is < 4 or > 5) { Console.Error.WriteLine($"--counts {spec}: \"FILE|AADT_FIELD|SOURCE|YEAR[|ROAD_FIELD]\""); return 2; }
            string file = parts[0], field = parts[1], source = parts[2];
            int year = int.Parse(parts[3], CultureInfo.InvariantCulture);
            string? roadField = parts.Length == 5 ? parts[4] : null;
            var (kept, dropped, outside) = Read(file, field, source, year, roadField, box, rows);
            Console.WriteLine($"  {Path.GetFileName(file)}: {kept:N0} stretches kept ({source} {year}), {dropped:N0} dropped, {outside:N0} outside the box");
            sources.Add($"{source}={Path.GetFileName(file)}");
        }
        string path = Path.Combine(region, TrafficCountFormat.FileName);
        using (var w = new StreamWriter(path, false, new System.Text.UTF8Encoding(false)))
            TrafficCountFormat.Write(w, string.Join(' ', sources), rows);
        List<TrafficCount> back;
        using (var r = new StreamReader(path)) back = TrafficCountFormat.Read(r);
        bool ok = back.Count == rows.Count && back.Zip(rows).All(p => p.First.Aadt == p.Second.Aadt && p.First.Line.Length == p.Second.Line.Length);
        var a = rows.Select(r => r.Aadt).OrderBy(x => x).ToList();
        if (a.Count > 0)
            Console.WriteLine($"  AADT p10/p50/p90/max {a[a.Count / 10]:N0}/{a[a.Count / 2]:N0}/{a[a.Count * 9 / 10]:N0}/{a[^1]:N0}");
        Console.WriteLine($"  written: {rows.Count:N0} counted stretches to {path}; read back {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    /// <summary>One GeoJSON file's stretches into <paramref name="into"/>: kept, dropped (no count, a typo), outside the box.</summary>
    public static (int Kept, int Dropped, int Outside) Read(string file, string field, string source, int year, string? roadField,
        (double S, double W, double N, double E)? box, List<TrafficCount> into)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        int kept = 0, dropped = 0, outside = 0;
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var props = f.GetProperty("properties");
            int aadt = props.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number ? (int)Math.Round(v.GetDouble()) : 0;
            string road = roadField != null && props.TryGetProperty(roadField, out var rv) ? rv.ToString() : "";
            string cls = props.TryGetProperty("StreetClassification", out var cv) && cv.ValueKind == JsonValueKind.String ? cv.GetString()! : "";
            string id = props.TryGetProperty("OBJECTID", out var idv) ? idv.ToString() : props.TryGetProperty("ID", out var idv2) ? idv2.ToString() : $"{kept + dropped + outside}";
            if (aadt <= 0 || (cls.StartsWith("Neighbourhood", StringComparison.Ordinal) && aadt > NeighbourhoodMax))
            {
                if (aadt > 0) Console.WriteLine($"    dropped {source} {id} {road} ({cls}): {aadt:N0} is no neighbourhood street's");
                dropped++;
                continue;
            }
            foreach (var line in Lines(f.GetProperty("geometry")))
            {
                if (line.Length == 0) continue;
                if (box is { } b && !line.Any(p => p.Lat >= b.S && p.Lat <= b.N && p.Lon >= b.W && p.Lon <= b.E)) { outside++; continue; }
                into.Add(new TrafficCount($"{source}:{id}", aadt, year, source, road, line));
                kept++;
            }
        }
        return (kept, dropped, outside);
    }

    private static IEnumerable<GeoPoint[]> Lines(JsonElement g)
    {
        string type = g.GetProperty("type").GetString() ?? "";
        var c = g.GetProperty("coordinates");
        GeoPoint[] Line(JsonElement l) => l.EnumerateArray().Select(p => new GeoPoint(p[1].GetDouble(), p[0].GetDouble(), 0)).ToArray();
        if (type == "LineString") yield return Line(c);
        else if (type == "MultiLineString") foreach (var l in c.EnumerateArray()) yield return Line(l);
        else if (type == "Point") yield return [new GeoPoint(c[1].GetDouble(), c[0].GetDouble(), 0)];
    }
}
