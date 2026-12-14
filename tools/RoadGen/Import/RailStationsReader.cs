namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Reads <c>rail_stations.tsv</c> (#2063 phase 5, the preprocessor's <c>--rail-stations</c>): swissTLM3D's railway stations, a
/// header line then <c>name number e n</c> (LV95). Each station's stable id is made here from the LV95 source
/// (<see cref="RoadStation.IdOf"/>), so every plane names it alike.
/// </summary>
public sealed class RailStationsReader
{
    public const string FileName = "rail_stations.tsv";

    public sealed record Row(string Name, int Number, double E, double N, ulong Id);

    public List<Row> Rows { get; } = new();

    public static RailStationsReader? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadLines(path)) : null;

    public static RailStationsReader Parse(IEnumerable<string> lines)
    {
        var reader = new RailStationsReader();
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("name\t", StringComparison.Ordinal)) continue;
            var c = line.Split('\t');
            if (c.Length < 4) continue;
            int number = int.Parse(c[1], CultureInfo.InvariantCulture);
            double e = double.Parse(c[2], CultureInfo.InvariantCulture), n = double.Parse(c[3], CultureInfo.InvariantCulture);
            reader.Rows.Add(new Row(c[0], number, e, n, RoadStation.IdOf(number, c[0], e, n)));
        }
        return reader;
    }

    /// <summary>The stations on a plane (<paramref name="onPlane"/>: an LV95 point onto it).</summary>
    public List<RailPlatforms.Station> On(Func<double, double, (double X, double Y)> onPlane) =>
        Rows.Select(r =>
        {
            var (x, y) = onPlane(r.E, r.N);
            return new RailPlatforms.Station(r.Name, r.Number, r.Id, new Vec2(x, y));
        }).ToList();
}
