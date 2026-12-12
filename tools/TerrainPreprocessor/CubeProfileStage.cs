using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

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
            var b = BoundaryFromOsm(pbf, id, adminLevel, adminName, jobs, Console.WriteLine);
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
        Func<double, double, bool>? inSwiss = swiss != null ? SwissCantons(CantonRings.Read(swiss)) : null;
        var stats = new LeafProfiles(loaded, inSwiss).Stamp(region, jobs);
        var old = CubeManifest.FromJson(File.ReadAllText(Path.Combine(region, CubeManifest.FileName)));
        LeafWriter.WriteManifest(region, old.LeafLevel, old.BundleLevel, old.Sources);
        Console.WriteLine($"cube profiles: {stats.Leaves} leaves ({string.Join(", ", stats.PerProfile.OrderBy(p => p.Key).Select(p => $"{RulesProfile.Of(p.Key).Name} {p.Value}"))}); "
            + $"{stats.InSwitzerland} in Switzerland's cantons, {stats.Unclaimed} in no boundary (Switzerland's rules); "
            + $"{stats.Changed} changed in {stats.Bundles} bundles; {sw.Elapsed.TotalSeconds:F1} s");
        return 0;
    }

    /// <summary>
    /// A territory from the OSM administrative relation(s) <c>boundary=administrative</c>, <c>admin_level</c> =
    /// <paramref name="adminLevel"/>, <c>name</c> = <paramref name="name"/>: its outer and inner ways joined into rings.
    /// Three passes over the file (relations, then the member ways, then their nodes): about 5 min for Ontario's 1 GB.
    /// </summary>
    public static RulesBoundary BoundaryFromOsm(string pbf, RulesProfileId profile, string adminLevel, string name, int jobs, Action<string> log)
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

    /// <summary>Switzerland by its canton rings (swissBOUNDARIES3D): a point within 400 km of Bern, read in LV95.</summary>
    public static Func<double, double, bool> SwissCantons(CantonRings cantons) => (lat, lon) =>
    {
        // LV95 is a valid formula but a meaningless grid far away: only near Switzerland
        if (Math.Abs(lat - 46.95) > 4 || Math.Abs(lon - 7.44) > 6) return false;
        var (e, n, _) = SwissGeodesy.FromWgs84(new Geodetic(lat, lon, 500));
        return cantons.At(e, n) != 0;
    };
}
