using System.Globalization;
using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// One measured traffic volume (#2229, Ontario P7a): the annual average daily traffic (both directions) on a stretch of
/// road, as a polyline in latitude and longitude (a counting station is a polyline of one point), with the year counted
/// and where it came from.
/// </summary>
public sealed record TrafficCount(string Id, int Aadt, int Year, string Source, string Road, GeoPoint[] Line);

/// <summary>
/// <c>traffic_counts.tsv</c>, a region file beside the leaves (#2229): line 1 a <c># traffic counts v1</c> header with the
/// sources, line 2 the column names, then one row a counted stretch. Columns: <c>id aadt year source road points</c>,
/// the points as <c>lat,lon;lat,lon;...</c>. The game gives each car lane under a stretch its volume
/// (<c>World.TrafficCounts</c>), and its cars are spread by it; a lane under none keeps its class's share.
/// </summary>
public static class TrafficCountFormat
{
    public const string FileName = "traffic_counts.tsv";
    public const string Header = "# traffic counts v1";
    public const string Columns = "id\taadt\tyear\tsource\troad\tpoints";

    public static void Write(TextWriter w, string sources, IEnumerable<TrafficCount> rows)
    {
        var inv = CultureInfo.InvariantCulture;
        w.Write($"{Header} {Clean(sources)}\n{Columns}\n");
        foreach (var r in rows)
            w.Write(string.Join('\t', Clean(r.Id), r.Aadt.ToString(inv), r.Year.ToString(inv), Clean(r.Source), Clean(r.Road),
                string.Join(';', r.Line.Select(p => p.Lat.ToString("F7", inv) + "," + p.Lon.ToString("F7", inv)))) + "\n");
    }

    public static List<TrafficCount> Read(TextReader r)
    {
        var inv = CultureInfo.InvariantCulture;
        string? line = r.ReadLine();
        if (line == null || !line.StartsWith(Header, StringComparison.Ordinal)) throw new InvalidDataException("not a traffic counts v1 file");
        r.ReadLine();
        var rows = new List<TrafficCount>();
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            if (c.Length < 6) throw new InvalidDataException($"traffic counts: {c.Length} columns in \"{line}\"");
            var pts = c[5].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p =>
            {
                var ll = p.Split(',');
                return new GeoPoint(double.Parse(ll[0], inv), double.Parse(ll[1], inv), 0);
            }).ToArray();
            rows.Add(new TrafficCount(c[0], int.Parse(c[1], inv), int.Parse(c[2], inv), c[3], c[4], pts));
        }
        return rows;
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
}
