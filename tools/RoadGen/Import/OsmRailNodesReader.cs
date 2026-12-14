namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// Reads <c>osm_rail_nodes.tsv</c> (#2063, <c>OsmRail</c>): the rail nodes OSM maps (switches, signals, buffer stops, crossings,
/// stations) in LV95, and platforms as outlines. Phase 4 takes the switches and buffer stops (<see cref="RailSwitches"/>), phase 5
/// the platforms (<see cref="RailPlatforms"/>), phase 6 the signals (<see cref="RailSignals"/>).
/// </summary>
public sealed class OsmRailNodesReader
{
    public const string FileName = "osm_rail_nodes.tsv";

    /// <summary>A row; <paramref name="Tags"/> the kept OSM tags (<c>k=v;...</c>), <paramref name="Outline"/> a platform's points (<c>e,n;...</c>).</summary>
    public sealed record Node(string Kind, long Id, double E, double N, string Uuid, int Part, double Along, string Dir, string Value, string Ref,
        string Tags = "", string Outline = "");

    public List<Node> Nodes { get; } = new();

    /// <summary>The plane the positions are on (#2217): null for LV95, else the header's <c>crs=</c> (<see cref="OsmNodesReader.Crs"/>).</summary>
    public string? Crs { get; private set; }

    public static OsmRailNodesReader? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadLines(path)) : null;

    public static OsmRailNodesReader Parse(IEnumerable<string> lines)
    {
        var reader = new OsmRailNodesReader();
        foreach (var line in lines)
        {
            if (line.Length > 0 && line[0] == '#') { reader.Crs ??= OsmNodesReader.HeaderCrs(line); continue; }
            if (line.Length == 0 || line.StartsWith("kind\t", StringComparison.Ordinal)) continue;
            var c = line.Split('\t');
            if (c.Length < 10) continue;
            reader.Nodes.Add(new Node(c[0], long.Parse(c[1], CultureInfo.InvariantCulture), D(c[2]), D(c[3]), c[4],
                int.Parse(c[5], CultureInfo.InvariantCulture), D(c[6]), c[7], c[8], c[9], c.Length > 10 ? c[10] : "", c.Length > 11 ? c[11] : ""));
        }
        return reader;
    }

    /// <summary>The switches and buffer stops on a plane (<paramref name="onPlane"/>: an LV95 point onto it).</summary>
    public List<RailSwitches.OsmNode> SwitchNodes(Func<double, double, (double X, double Y)> onPlane) =>
        Nodes.Where(n => n.Kind is "switch" or "buffer_stop").Select(n =>
        {
            var (x, y) = onPlane(n.E, n.N);
            return new RailSwitches.OsmNode(n.Kind, new Vec2(x, y), n.Value, n.Ref, n.Id);
        }).ToList();

    /// <summary>The signals with a facing (+1 trains along their TLM row's drawing, -1 against) on a plane (#2063 phase 6).</summary>
    public List<RailSignals.OsmSignal> Signals(Func<double, double, (double X, double Y)> onPlane) =>
        Nodes.Where(n => n.Kind == "signal" && n.Dir is "+" or "-").Select(n =>
        {
            var (x, y) = onPlane(n.E, n.N);
            return new RailSignals.OsmSignal(new Vec2(x, y), n.Dir == "+" ? 1 : -1, n.Value, n.Ref, n.Id);
        }).ToList();

    /// <summary>The platforms and platform edges with their outline, on a plane (<paramref name="onPlane"/>: an LV95 point onto it).</summary>
    public List<RailPlatforms.OsmPlatform> Platforms(Func<double, double, (double X, double Y)> onPlane) =>
        Nodes.Where(n => n.Kind is "platform" or "platform_edge" && n.Outline.Length > 0).Select(n =>
        {
            var pts = n.Outline.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p =>
            {
                var xy = p.Split(',');
                var (x, y) = onPlane(D(xy[0]), D(xy[1]));
                return new Vec2(x, y);
            }).ToArray();
            var tags = TagsOf(n.Tags);
            bool covered = tags.GetValueOrDefault("covered") == "yes" || tags.GetValueOrDefault("shelter") == "yes";
            return new RailPlatforms.OsmPlatform(n.Kind, n.Id, pts, n.Value, n.Ref, tags.GetValueOrDefault("name", ""), covered);
        }).ToList();

    private static Dictionary<string, string> TagsOf(string tags)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in tags.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = kv.IndexOf('=');
            if (eq > 0) d[kv[..eq]] = kv[(eq + 1)..];
        }
        return d;
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
