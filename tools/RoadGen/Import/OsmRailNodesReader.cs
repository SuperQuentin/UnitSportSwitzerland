namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// Reads <c>osm_rail_nodes.tsv</c> (#2063, <c>OsmRail</c>): the rail nodes OSM maps (switches, signals, buffer stops, crossings,
/// stations) in LV95, and platforms as outlines. Phase 4 takes the switches and buffer stops (<see cref="RailSwitches"/>).
/// </summary>
public sealed class OsmRailNodesReader
{
    public const string FileName = "osm_rail_nodes.tsv";

    public sealed record Node(string Kind, long Id, double E, double N, string Uuid, int Part, double Along, string Dir, string Value, string Ref);

    public List<Node> Nodes { get; } = new();

    public static OsmRailNodesReader? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadLines(path)) : null;

    public static OsmRailNodesReader Parse(IEnumerable<string> lines)
    {
        var reader = new OsmRailNodesReader();
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("kind\t", StringComparison.Ordinal)) continue;
            var c = line.Split('\t');
            if (c.Length < 10) continue;
            reader.Nodes.Add(new Node(c[0], long.Parse(c[1], CultureInfo.InvariantCulture), D(c[2]), D(c[3]), c[4],
                int.Parse(c[5], CultureInfo.InvariantCulture), D(c[6]), c[7], c[8], c[9]));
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

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
