namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// Reads <c>osm_rail.tsv</c> (#2063 phase 3, <c>TerrainPreprocessor --osm-overlay</c>'s rail part, <c>OsmRail</c>): OSM's attributes
/// on intervals of the TLM rail rows, keyed like the road overlay (uuid, part, metres along the part from its first vertex).
/// </summary>
public sealed class OsmRailReader
{
    public const string FileName = "osm_rail.tsv";

    public sealed record Row(double From, double To, long Way, bool SameDir, string Railway, string Usage, string Service, string TrackRef,
        int MaxKmh, string Electrified, string Name)
    {
        /// <summary>The track's role from OSM's <c>service</c> (yard, siding, spur, crossover) else its <c>usage</c>; Unknown where neither.</summary>
        public RailRole Role => Service switch
        {
            "yard" => RailRole.Yard,
            "siding" => RailRole.Siding,
            "spur" => RailRole.Spur,
            "crossover" => RailRole.Crossover,
            _ => Usage switch
            {
                "main" => RailRole.Main,
                "branch" => RailRole.Branch,
                "industrial" => RailRole.Industrial,
                _ => RailRole.Unknown,
            },
        };
    }

    private readonly Dictionary<(string Uuid, int Part), List<Row>> _rows = new();

    public int RowCount { get; private set; }

    public static OsmRailReader? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadLines(path)) : null;

    public static OsmRailReader Parse(IEnumerable<string> lines)
    {
        var reader = new OsmRailReader();
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("uuid\t", StringComparison.Ordinal)) continue;
            var c = line.Split('\t');
            if (c.Length < 14) continue;
            var key = (c[0], int.Parse(c[1], CultureInfo.InvariantCulture));
            if (!reader._rows.TryGetValue(key, out var list)) reader._rows[key] = list = new List<Row>();
            list.Add(new Row(D(c[2]), D(c[3]), long.Parse(c[4], CultureInfo.InvariantCulture), c[5] == "+", c[6], c[7], c[8], c[9],
                OsmKmh(c[10]), c[11], c[13]));
            reader.RowCount++;
        }
        return reader;
    }

    /// <summary>The row overlapping [from, to] of the part most, if it covers half of it.</summary>
    public Row? Best(string uuid, int part, double from, double to)
    {
        if (!_rows.TryGetValue((uuid, part), out var list)) return null;
        double length = Math.Max(to - from, 0.1);
        Row? best = null;
        double bestOverlap = 0;
        foreach (var row in list)
        {
            double overlap = Math.Min(to, row.To) - Math.Max(from, row.From);
            if (overlap > bestOverlap) { bestOverlap = overlap; best = row; }
        }
        return bestOverlap >= 0.5 * length ? best : null;
    }

    /// <summary>OSM's <c>maxspeed</c> in km/h: a number, or <c>N mph</c>; 0 for anything else.</summary>
    public static int OsmKmh(string v)
    {
        v = v.Trim();
        if (v.EndsWith(" mph", StringComparison.Ordinal) && double.TryParse(v[..^4], NumberStyles.Float, CultureInfo.InvariantCulture, out double mph))
            return (int)Math.Round(mph * 1.609344);
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double kmh) ? (int)Math.Round(kmh) : 0;
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
