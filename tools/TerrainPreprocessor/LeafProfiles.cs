using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A rules profile's territory (#2216): rings of latitude and longitude, inside by the even-odd rule (so a hole is a ring
/// inside another), read from a small JSON file the build keeps beside its data. Ontario's comes from OSM's
/// <c>admin_level=4</c> relation (<see cref="FromOsm"/>, <c>--rules-boundary-from-osm</c>); Switzerland's is the canton
/// rings of swissBOUNDARIES3D (<see cref="CantonRings"/>), read where they are.
/// <code>
/// { "profile": "ontario", "source": "...", "rings": [[lat, lon, lat, lon, ...], ...] }
/// </code>
/// </summary>
public sealed class RulesBoundary
{
    public RulesProfileId Profile { get; }
    public string Source { get; }

    /// <summary>Each ring's vertices as lat, lon pairs (degrees), closed or not.</summary>
    public IReadOnlyList<double[]> Rings => _rings;

    private readonly List<double[]> _rings;
    private readonly (double MinLat, double MinLon, double MaxLat, double MaxLon)[] _boxes;

    public RulesBoundary(RulesProfileId profile, string source, List<double[]> rings)
    {
        Profile = profile;
        Source = source;
        _rings = rings;
        _boxes = rings.Select(r =>
        {
            double a = double.MaxValue, b = double.MaxValue, c = double.MinValue, d = double.MinValue;
            for (int i = 0; i + 1 < r.Length; i += 2)
            {
                a = Math.Min(a, r[i]); c = Math.Max(c, r[i]);
                b = Math.Min(b, r[i + 1]); d = Math.Max(d, r[i + 1]);
            }
            return (a, b, c, d);
        }).ToArray();
    }

    /// <summary>The point is inside an odd number of rings. Rings are taken as drawn on a lat/lon plane (fine away from the antimeridian and the poles).</summary>
    public bool Contains(double lat, double lon)
    {
        bool inside = false;
        for (int k = 0; k < _rings.Count; k++)
        {
            var bx = _boxes[k];
            if (lat < bx.MinLat || lat > bx.MaxLat || lon < bx.MinLon || lon > bx.MaxLon) continue;
            if (InRing(_rings[k], lat, lon)) inside = !inside;
        }
        return inside;
    }

    /// <summary>Even-odd crossing test on one ring of lat, lon pairs.</summary>
    public static bool InRing(double[] ring, double lat, double lon)
    {
        bool c = false;
        int n = ring.Length / 2;
        for (int i = 0, j = n - 1; i < n; j = i++)
        {
            double yi = ring[i * 2], xi = ring[i * 2 + 1], yj = ring[j * 2], xj = ring[j * 2 + 1];
            if ((yi > lat) != (yj > lat) && lon < (xj - xi) * (lat - yi) / (yj - yi) + xi) c = !c;
        }
        return c;
    }

    public void Save(string path)
    {
        using var fs = File.Create(path);
        using var w = new Utf8JsonWriter(fs);
        w.WriteStartObject();
        w.WriteString("profile", RulesProfile.Of(Profile).Name);
        w.WriteString("source", Source);
        w.WriteStartArray("rings");
        foreach (var r in _rings)
        {
            w.WriteStartArray();
            // 1e-7 degrees (1 cm): OSM's own precision
            foreach (double v in r) w.WriteRawValue(Math.Round(v, 7).ToString("0.#######", CultureInfo.InvariantCulture));
            w.WriteEndArray();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    public static RulesBoundary Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        string name = root.GetProperty("profile").GetString() ?? "";
        if (!RulesProfile.TryParse(name, out var id)) throw new InvalidDataException($"{path}: unknown profile '{name}'");
        var rings = new List<double[]>();
        foreach (var r in root.GetProperty("rings").EnumerateArray())
            rings.Add(r.EnumerateArray().Select(v => v.GetDouble()).ToArray());
        return new RulesBoundary(id, root.TryGetProperty("source", out var s) ? s.GetString() ?? "" : "", rings);
    }

    /// <summary>
    /// A territory from the OSM administrative relation(s) <c>boundary=administrative</c>, <c>admin_level</c> =
    /// <paramref name="adminLevel"/>, <c>name</c> = <paramref name="name"/>: its outer and inner ways joined into rings.
    /// Three passes over the file (relations, then the member ways, then their nodes): about 5 min for Ontario's 1 GB.
    /// </summary>
    public static RulesBoundary FromOsm(string pbf, RulesProfileId profile, string adminLevel, string name, int jobs, Action<string> log)
    {
        var sw = Stopwatch.StartNew();
        var relTags = new HashSet<string> { "boundary", "admin_level", "name", "type" };
        var rels = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepRelation = t => t.GetValueOrDefault("boundary") == "administrative" && t.GetValueOrDefault("admin_level") == adminLevel
                && t.GetValueOrDefault("name") == name,
            RelationTags = relTags,
        }).Relations;
        if (rels.Count == 0) throw new InvalidDataException($"{pbf}: no boundary=administrative admin_level={adminLevel} name={name}");
        var outerIds = new HashSet<long>();
        var innerIds = new HashSet<long>();
        foreach (var r in rels)
            foreach (var m in r.Members)
                if (m.Type == PbfReader.MemberType.Way) (m.Role == "inner" ? innerIds : outerIds).Add(m.Ref);
        log($"rules boundary: {rels.Count} relation(s) ({string.Join(", ", rels.Select(r => "r" + r.Id))}), "
            + $"{outerIds.Count} outer and {innerIds.Count} inner ways; {sw.Elapsed.TotalSeconds:F0} s");

        var ways = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(),
            KeepWayId = id => outerIds.Contains(id) || innerIds.Contains(id),
        }).Ways;
        var nodeIds = new HashSet<long>(ways.SelectMany(w => w.Refs));
        log($"rules boundary: {ways.Count} ways, {nodeIds.Count} nodes; {sw.Elapsed.TotalSeconds:F0} s");

        var nodes = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepNodeId = nodeIds.Contains, KeepWay = _ => false, WayTags = new HashSet<string>(),
        }).Nodes;

        var rings = new List<double[]>();
        int dropped = 0;
        foreach (var set in new[] { outerIds, innerIds })
            foreach (var ids in OsmFields.JoinRings(ways.Where(w => set.Contains(w.Id)).Select(w => w.Refs).ToList()))
            {
                var ring = new double[ids.Length * 2];
                bool ok = true;
                for (int i = 0; i < ids.Length && ok; i++)
                {
                    if (!nodes.TryGetValue(ids[i], out var ll)) { ok = false; break; }
                    ring[i * 2] = ll.Lat;
                    ring[i * 2 + 1] = ll.Lon;
                }
                if (ok) rings.Add(ring);
                else dropped++;
            }
        log($"rules boundary: {rings.Count} rings, {rings.Sum(r => r.Length / 2)} vertices"
            + (dropped > 0 ? $", {dropped} dropped (a node missing)" : "") + $"; {sw.Elapsed.TotalSeconds:F0} s");
        string file = Path.GetFileName(pbf);
        return new RulesBoundary(profile, $"OpenStreetMap ({file}), relation {string.Join(",", rels.Select(r => r.Id))} "
            + $"admin_level={adminLevel} name={name}; (c) OpenStreetMap contributors, ODbL", rings);
    }
}

/// <summary>
/// Which profile each leaf has (#2216): the build's decision, from the leaf's centre. Switzerland's canton rings first
/// (when given), then each boundary in the order given; a leaf in none keeps Switzerland, the profile every leaf had
/// before (and the one a missing profile means), and is counted as unclaimed.
/// </summary>
public sealed class LeafProfiles
{
    private readonly IReadOnlyList<RulesBoundary> _boundaries;
    private readonly Func<double, double, bool>? _inSwitzerland;

    public LeafProfiles(IReadOnlyList<RulesBoundary> boundaries, Func<double, double, bool>? inSwitzerland = null)
    {
        _boundaries = boundaries;
        _inSwitzerland = inSwitzerland;
    }

    /// <summary>How a leaf's profile was decided.</summary>
    public enum Why : byte { Switzerland, Boundary, Unclaimed }

    public (RulesProfileId Profile, Why Why) Decide(double lat, double lon)
    {
        if (_inSwitzerland?.Invoke(lat, lon) == true) return (RulesProfileId.Switzerland, Why.Switzerland);
        foreach (var b in _boundaries)
            if (b.Contains(lat, lon)) return (b.Profile, Why.Boundary);
        return (RulesProfileId.Switzerland, Why.Unclaimed);
    }

    public (RulesProfileId Profile, Why Why) Decide(CubeKey leaf)
    {
        var c = leaf.Centre;
        return Decide(c.LatDeg, c.LonDeg);
    }

    /// <summary>Switzerland by its canton rings (swissBOUNDARIES3D): a point within 400 km of Bern, read in LV95.</summary>
    public static Func<double, double, bool> SwissCantons(CantonRings cantons) => (lat, lon) =>
    {
        // LV95 is a valid formula but a meaningless grid far away: only near Switzerland
        if (Math.Abs(lat - 46.95) > 4 || Math.Abs(lon - 7.44) > 6) return false;
        var (e, n, _) = SwissGeodesy.FromWgs84(new Geodetic(lat, lon, 500));
        return cantons.At(e, n) != 0;
    };

    /// <summary>What a stamping pass did.</summary>
    public sealed record Stats(int Leaves, int Changed, int Bundles, IReadOnlyDictionary<RulesProfileId, int> PerProfile, int InSwitzerland, int Unclaimed);

    /// <summary>
    /// Every leaf of a region (<c>*.cubl</c> in <paramref name="dir"/>) given its profile in its head; a bundle is rewritten
    /// only when one of its leaves changes, every section kept bit for bit.
    /// </summary>
    public Stats Stamp(string dir, int jobs)
    {
        var per = new Dictionary<RulesProfileId, int>();
        int leaves = 0, changed = 0, bundles = 0, swiss = 0, unclaimed = 0;
        var gate = new object();
        Parallel.ForEach(Directory.EnumerateFiles(dir, "*.cubl").OrderBy(p => p, StringComparer.Ordinal).ToList(),
            new ParallelOptions { MaxDegreeOfParallelism = jobs }, path =>
        {
            var entries = CubeBundle.ReadAllEntries(path);
            var outList = new List<(CubeKey, byte[])>(entries.Count);
            int c = 0, s = 0, u = 0;
            var counts = new Dictionary<RulesProfileId, int>();
            foreach (var (key, bytes) in entries)
            {
                var (profile, why) = Decide(key);
                counts[profile] = counts.GetValueOrDefault(profile) + 1;
                if (why == Why.Switzerland) s++;
                if (why == Why.Unclaimed) u++;
                if (CubeLeafCodec.ReadProfile(bytes) != profile)
                {
                    outList.Add((key, CubeLeafCodec.WithProfile(bytes, profile)));
                    c++;
                }
                else outList.Add((key, bytes));
            }
            if (c > 0)
            {
                CubeKey bundle;
                using (var fs = File.OpenRead(path)) bundle = CubeBundle.ReadBundleKey(fs, CubeBundle.LeafMagic);
                CubeBundle.Write(path, bundle, outList, CubeBundle.LeafMagic);
            }
            lock (gate)
            {
                leaves += entries.Count;
                changed += c;
                swiss += s;
                unclaimed += u;
                if (c > 0) bundles++;
                foreach (var (p, n) in counts) per[p] = per.GetValueOrDefault(p) + n;
            }
        });
        return new Stats(leaves, changed, bundles, per, swiss, unclaimed);
    }
}

/// <summary>
/// The build's profile pass (#2216) and the boundary extractor.
/// <code>
/// --cube-profiles REGION_DIR [--rules-boundary FILE ...] [--boundaries swissBOUNDARIES3D.gpkg] [--jobs N]
/// --rules-boundary-from-osm PBF --profile ontario --admin-name Ontario [--admin-level 4] --out FILE [--jobs N]
/// </code>
/// The first stamps every leaf of a cube region with its profile and rewrites its manifest (each tile's
/// <c>profile</c>, and the region's <c>profiles</c>); run it after the region's stages, again whenever leaves are added.
/// </summary>
public static class CubeProfileStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-profiles") || args.Contains("--rules-boundary-from-osm");

    public static int Run(IReadOnlyList<string> args)
    {
        string? region = null, pbf = null, outFile = null, swiss = null, profile = null, adminName = null;
        string adminLevel = "4";
        var boundaries = new List<string>();
        int jobs = Environment.ProcessorCount;
        for (int i = 0; i < args.Count; i++)
            switch (args[i])
            {
                case "--cube-profiles": region = args[++i]; break;
                case "--rules-boundary": boundaries.AddRange(args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries)); break;
                case "--boundaries": swiss = args[++i]; break;
                case "--rules-boundary-from-osm": pbf = args[++i]; break;
                case "--profile": profile = args[++i]; break;
                case "--admin-name": adminName = args[++i]; break;
                case "--admin-level": adminLevel = args[++i]; break;
                case "--out": outFile = args[++i]; break;
                case "--jobs": jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                default: Console.Error.WriteLine($"--cube-profiles: unknown option {args[i]}"); return 2;
            }

        if (pbf != null)
        {
            if (profile == null || !RulesProfile.TryParse(profile, out var id) || adminName == null || outFile == null)
            {
                Console.Error.WriteLine("--rules-boundary-from-osm PBF --profile NAME --admin-name NAME [--admin-level 4] --out FILE");
                return 2;
            }
            var b = RulesBoundary.FromOsm(pbf, id, adminLevel, adminName, jobs, Console.WriteLine);
            b.Save(outFile);
            Console.WriteLine($"rules boundary: {RulesProfile.Of(id).Name} -> {outFile} ({new FileInfo(outFile).Length / 1e6:F1} MB)");
            return 0;
        }

        if (region == null || !File.Exists(Path.Combine(region, CubeManifest.FileName)))
        {
            Console.Error.WriteLine("--cube-profiles REGION_DIR (a cube region with its manifest) [--rules-boundary FILE ...] [--boundaries GPKG]");
            return 2;
        }
        var sw = Stopwatch.StartNew();
        var loaded = boundaries.Select(RulesBoundary.Load).ToList();
        Func<double, double, bool>? inSwiss = swiss != null ? LeafProfiles.SwissCantons(CantonRings.Read(swiss)) : null;
        var stats = new LeafProfiles(loaded, inSwiss).Stamp(region, jobs);
        var old = CubeManifest.FromJson(File.ReadAllText(Path.Combine(region, CubeManifest.FileName)));
        LeafWriter.WriteManifest(region, old.LeafLevel, old.BundleLevel, old.Sources);
        Console.WriteLine($"cube profiles: {stats.Leaves} leaves ({string.Join(", ", stats.PerProfile.OrderBy(p => p.Key).Select(p => $"{RulesProfile.Of(p.Key).Name} {p.Value}"))}); "
            + $"{stats.InSwitzerland} in Switzerland's cantons, {stats.Unclaimed} in no boundary (Switzerland's rules); "
            + $"{stats.Changed} changed in {stats.Bundles} bundles; {sw.Elapsed.TotalSeconds:F1} s");
        return 0;
    }
}
