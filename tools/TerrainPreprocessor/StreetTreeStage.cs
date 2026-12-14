using System.Diagnostics;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Street trees (#2289, street life S5): every OSM <c>natural=tree</c> point and every <c>natural=tree_row</c> way sampled every
/// <see cref="StreetTreeFormat.RowSpacing"/> (a sample within <see cref="RowClear"/> of a mapped point is dropped: the row's own
/// trees are often mapped too), written to <c>street_trees.tsv.gz</c>, which the game embeds (<c>src/Terrain/StreetTrees.cs</c>).
/// swissTLM3D's surveyed trees are already in the tiles (<c>.trees</c> kind 3); the game drops an OSM tree that stands on one.
/// </summary>
public static class StreetTreeStage
{
    private static readonly HashSet<string> Keys = new()
    {
        "natural", "genus", "species", "taxon", "genus:de", "species:de", "species:fr", "taxon:de", "leaf_type", "height", "denotation", "highway",
    };

    /// <summary>The streets a street tree stands beside: OSM maps a million trees in Switzerland, most of them in fields and parks.</summary>
    private static readonly HashSet<string> Streets = new()
    {
        "primary", "secondary", "tertiary", "residential", "living_street", "pedestrian", "unclassified", "primary_link", "secondary_link",
        "tertiary_link",
    };

    /// <summary>A tree further than this from a street's centreline is no street tree (half a wide street, a sidewalk and a strip).</summary>
    public const float StreetReach = 14f;

    /// <summary>A row's sample this close to a mapped tree is that tree.</summary>
    public const float RowClear = 4f;

    public static int Run(string? chunkDir, string pbf, string outFile, int jobs)
    {
        var sw = Stopwatch.StartNew();
        static bool IsTree(Dictionary<string, string> t) => t.GetValueOrDefault("natural") == "tree";
        static bool IsRow(Dictionary<string, string> t) => t.GetValueOrDefault("natural") == "tree_row";
        static bool IsStreet(Dictionary<string, string> t) => t.GetValueOrDefault("highway") is { } h && Streets.Contains(h);
        var first = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = t => IsRow(t) || IsStreet(t), WayTags = Keys,
            KeepTaggedNode = IsTree, NodeTags = Keys, TaggedNodesAnywhere = true,
        });
        var refs = first.Ways.SelectMany(w => w.Refs).ToHashSet();
        var nodes = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepNodeId = refs.Contains, KeepWay = _ => false, WayTags = Keys,
        }).Nodes;
        var rowWays = first.Ways.Where(w => IsRow(w.Tags)).ToList();
        Console.WriteLine($"street trees: {first.TaggedNodes.Count} points, {rowWays.Count} rows, {first.Ways.Count - rowWays.Count} streets read ({sw.Elapsed.TotalSeconds:F0} s)");

        var geo = GeoInput.Over(chunkDir);
        // the streets' segments in LV95, hashed for "is a street this close"
        const double cellM = 20;
        var streets = new Dictionary<(long, long), List<(double AE, double AN, double BE, double BN)>>();
        foreach (var w in first.Ways)
        {
            if (!IsStreet(w.Tags)) continue;
            (double E, double N)? prev = null;
            foreach (var r in w.Refs)
            {
                if (!nodes.TryGetValue(r, out var ll)) { prev = null; continue; }
                var p = geo.ToLv95(ll.Lat, ll.Lon);
                if (prev is { } a)
                {
                    long c0 = (long)Math.Floor((Math.Min(a.E, p.E) - StreetReach) / cellM), c1 = (long)Math.Floor((Math.Max(a.E, p.E) + StreetReach) / cellM);
                    long r0 = (long)Math.Floor((Math.Min(a.N, p.N) - StreetReach) / cellM), r1 = (long)Math.Floor((Math.Max(a.N, p.N) + StreetReach) / cellM);
                    if ((c1 - c0 + 1) * (r1 - r0 + 1) <= 400)
                        for (long cr = r0; cr <= r1; cr++)
                            for (long cc = c0; cc <= c1; cc++)
                            {
                                if (!streets.TryGetValue((cc, cr), out var l)) streets[(cc, cr)] = l = new();
                                l.Add((a.E, a.N, p.E, p.N));
                            }
                }
                prev = p;
            }
        }
        bool BesideStreet(double e, double n)
        {
            if (!streets.TryGetValue(((long)Math.Floor(e / cellM), (long)Math.Floor(n / cellM)), out var l)) return false;
            foreach (var (ae, an, be, bn) in l)
            {
                double dx = be - ae, dn = bn - an, l2 = dx * dx + dn * dn;
                double t = l2 > 0 ? Math.Clamp(((e - ae) * dx + (n - an) * dn) / l2, 0, 1) : 0;
                double fx = ae + dx * t - e, fn = an + dn * t - n;
                if (fx * fx + fn * fn <= StreetReach * StreetReach) return true;
            }
            return false;
        }
        int away = 0;
        static bool InSwitzerland(double e, double n) => e is >= 2480000 and <= 2840000 && n is >= 1070000 and <= 1300000;
        var raw = new List<(double E, double N, StreetTreeSpecies Species, float Height, bool Row)>();
        var grid = new Dictionary<(long, long), List<(double E, double N)>>();
        foreach (var n in first.TaggedNodes)
        {
            var (e, nn) = geo.ToLv95(n.Lat, n.Lon);
            if (!InSwitzerland(e, nn)) continue;
            if (!BesideStreet(e, nn)) { away++; continue; }
            raw.Add((e, nn, StreetTreeFormat.SpeciesOf(k => n.Tags.GetValueOrDefault(k)), StreetTreeFormat.HeightOf(n.Tags.GetValueOrDefault("height")), false));
            var key = ((long)Math.Floor(e / 10), (long)Math.Floor(nn / 10));
            if (!grid.TryGetValue(key, out var cell)) grid[key] = cell = new();
            cell.Add((e, nn));
        }
        int points = raw.Count, dropped = 0;
        bool NearPoint(double e, double n)
        {
            long cx = (long)Math.Floor(e / 10), cz = (long)Math.Floor(n / 10);
            for (long dx = -1; dx <= 1; dx++)
                for (long dz = -1; dz <= 1; dz++)
                    if (grid.TryGetValue((cx + dx, cz + dz), out var cell))
                        foreach (var p in cell)
                            if ((p.E - e) * (p.E - e) + (p.N - n) * (p.N - n) < RowClear * RowClear) return true;
            return false;
        }
        foreach (var w in rowWays)
        {
            var line = new List<(double E, double N)>();
            foreach (var r in w.Refs)
                if (nodes.TryGetValue(r, out var ll)) line.Add(geo.ToLv95(ll.Lat, ll.Lon));
            if (line.Count < 2 || !InSwitzerland(line[0].E, line[0].N)) continue;
            var species = StreetTreeFormat.SpeciesOf(k => w.Tags.GetValueOrDefault(k));
            float height = StreetTreeFormat.HeightOf(w.Tags.GetValueOrDefault("height"));
            double length = 0;
            for (int i = 1; i < line.Count; i++) length += Dist(line[i - 1], line[i]);
            // samples evenly over the row, its two ends a half spacing in
            int count = Math.Max(1, (int)Math.Round(length / StreetTreeFormat.RowSpacing));
            double step = length / count;
            int seg = 1;
            double done = 0;
            for (int k = 0; k < count; k++)
            {
                double at = (k + 0.5) * step;
                while (seg < line.Count - 1 && done + Dist(line[seg - 1], line[seg]) < at) { done += Dist(line[seg - 1], line[seg]); seg++; }
                double d = Dist(line[seg - 1], line[seg]), t = d > 0 ? (at - done) / d : 0;
                double e = line[seg - 1].E + (line[seg].E - line[seg - 1].E) * t, nn = line[seg - 1].N + (line[seg].N - line[seg - 1].N) * t;
                if (NearPoint(e, nn)) { dropped++; continue; }
                if (!BesideStreet(e, nn)) { away++; continue; }
                raw.Add((e, nn, species, height, true));
            }
        }

        var rows = new StreetTreeRecord[raw.Count];
        Parallel.For(0, raw.Count, new ParallelOptions { MaxDegreeOfParallelism = jobs }, i =>
        {
            double h = geo.Ground(raw[i].E, raw[i].N) is var g && double.IsFinite(g) ? g : SwissGeodesy.GroundH - 50;
            rows[i] = new StreetTreeRecord(GeoPoint.FromLv95(raw[i].E, raw[i].N, h), raw[i].Species, raw[i].Height, raw[i].Row);
        });
        var list = rows.OrderBy(r => Math.Round(r.Geo.Lat, 7)).ThenBy(r => Math.Round(r.Geo.Lon, 7)).ThenBy(r => r.Species).ToList();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outFile))!);
        using (var fs = File.Create(outFile))
            StreetTreeFormat.Write(fs, $"osm={Path.GetFileName(pbf)}", list);

        Console.WriteLine($"street trees: {list.Count} trees ({points} points, {list.Count - points} row samples, {dropped} samples on a mapped point, {away} further than {StreetReach} m from a street) -> {outFile} ({new FileInfo(outFile).Length / 1024} KB, {sw.Elapsed.TotalSeconds:F0} s)");
        Console.WriteLine("street trees by species: " + string.Join(", ", list.GroupBy(r => r.Species).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}")));
        Console.WriteLine($"street trees with a height: {list.Count(r => r.Height > 0)}");
        return 0;

        static double Dist((double E, double N) a, (double E, double N) b) => Math.Sqrt((a.E - b.E) * (a.E - b.E) + (a.N - b.N) * (a.N - b.N));
    }
}
