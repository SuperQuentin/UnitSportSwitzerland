namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using System.Text;

/// <summary>What stands at a motorway sign site (#2196, <c>docs/notes/tools/motorway-signs.md</c>).</summary>
public enum MotorwaySiteKind : byte
{
    /// <summary>An advance direction sign (Vorwegweiser) beside the carriageway, its distance to the exit on it.</summary>
    Advance,
    /// <summary>Where the exit lane opens: an Anschluss's 4.62 beside it, a Verzweigung's 4.69 lane signs over the carriageway.</summary>
    Exit,
    /// <summary>The exit sign in the gore, where the ramp leaves the carriageway.</summary>
    Gore,
    /// <summary>The motorway (4.01) or expressway (4.03) sign at an entrance ramp's start.</summary>
    Start,
    /// <summary>The end of the motorway (4.02) or expressway (4.04) where an exit ramp meets the ordinary road.</summary>
    End,
}

/// <summary>
/// One sign site from <c>motorway_signs.tsv</c> (#2196), LV95 or a run's plane: on the carriageway's centre line (OSM's) at the
/// place the sign stands, <see cref="Dir"/> the way the traffic reading it drives, <see cref="Side"/> +1 right of it, -1 left.
/// <see cref="Branch"/>: the exit leads onto another motorway (a Verzweigung) rather than to ordinary roads (an Anschluss).
/// <see cref="Number"/>, <see cref="Name"/>: the junction's (OSM <c>motorway_junction</c> <c>ref</c>, <c>name</c>).
/// <see cref="Destinations"/>, <see cref="Refs"/>: where the exit leads (OSM <c>destination</c>, <c>destination:ref</c>, or the
/// fallbacks); <see cref="Through"/>, <see cref="ThroughRefs"/>: where the carriageway goes on (the Verzweigung's other branch).
/// <see cref="Distance"/>: metres to the exit (an advance sign's line). <see cref="Lanes"/>: the
/// carriageway's through lanes there (OSM <c>lanes</c>, 0 unknown). <see cref="Expressway"/>: an Autostrasse (4.03/4.04).
/// </summary>
public sealed record MotorwaySite(MotorwaySiteKind Kind, double E, double N, double DirE, double DirN, int Side, int Lanes, bool Branch,
    string Number, string Name, string[] Destinations, string[] Refs, string[] Through, string[] ThroughRefs, int Distance,
    bool Expressway, long OsmNode)
{
    public const string Header = "kind\te\tn\tdir_e\tdir_n\tside\tlanes\tbranch\tnumber\tname\tdestinations\trefs\tthrough\tthrough_refs\tdistance\texpressway\tosm_node";

    public string ToTsv() => string.Create(CultureInfo.InvariantCulture,
        $"{Kind.ToString().ToLowerInvariant()}\t{E:F2}\t{N:F2}\t{DirE:F4}\t{DirN:F4}\t{Side}\t{Lanes}\t{(Branch ? 1 : 0)}\t{Clean(Number)}\t{Clean(Name)}\t{Join(Destinations)}\t{Join(Refs)}\t{Join(Through)}\t{Join(ThroughRefs)}\t{Distance}\t{(Expressway ? 1 : 0)}\t{OsmNode}");

    /// <summary>The same site moved onto another plane: its point by <paramref name="move"/>, its way as a point a metre ahead moved too.</summary>
    public MotorwaySite Moved(Func<double, double, (double X, double Y)> move)
    {
        var (x, y) = move(E, N);
        var (x1, y1) = move(E + DirE, N + DirN);
        double dx = x1 - x, dy = y1 - y, l = Math.Sqrt(dx * dx + dy * dy);
        return this with { E = x, N = y, DirE = l > 1e-9 ? dx / l : DirE, DirN = l > 1e-9 ? dy / l : DirN };
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace(';', ',');
    private static string Join(string[] list) => string.Join(";", list.Select(Clean));
    private static string[] Split(string s) => s.Length == 0 ? [] : s.Split(';');

    public static MotorwaySite? Parse(string line)
    {
        var c = line.Split('\t');
        if (c.Length < 17 || !Enum.TryParse<MotorwaySiteKind>(c[0], ignoreCase: true, out var kind)) return null;
        double D(int i) => double.Parse(c[i], CultureInfo.InvariantCulture);
        int I(int i) => int.Parse(c[i], CultureInfo.InvariantCulture);
        return new MotorwaySite(kind, D(1), D(2), D(3), D(4), I(5), I(6), c[7] == "1", c[8], c[9], Split(c[10]), Split(c[11]), Split(c[12]),
            Split(c[13]), I(14), c[15] == "1", long.Parse(c[16], CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// Reads <c>motorway_signs.tsv</c> (#2196, written beside <c>osm_overlay.tsv</c> by <c>TerrainPreprocessor --osm-overlay</c> or
/// <c>--motorway-signs</c>): the region's motorway sign sites from OpenStreetMap (ODbL).
/// </summary>
public static class MotorwaySitesReader
{
    public const string FileName = "motorway_signs.tsv";

    public static List<MotorwaySite> Read(string? path) =>
        path is null || !File.Exists(path) ? [] : Parse(File.ReadLines(path, Encoding.UTF8));

    public static List<MotorwaySite> Parse(IEnumerable<string> lines)
    {
        var sites = new List<MotorwaySite>();
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("kind\t", StringComparison.Ordinal)) continue;
            if (MotorwaySite.Parse(line) is { } s) sites.Add(s);
        }
        return sites;
    }

    /// <summary>The file's text: a licence line, the header, a row per site.</summary>
    public static string Format(IEnumerable<MotorwaySite> sites, string source)
    {
        var sb = new StringBuilder();
        sb.Append("# motorway_signs v1 source=").Append(source).Append(" (c) OpenStreetMap contributors, ODbL\n");
        sb.Append(MotorwaySite.Header).Append('\n');
        foreach (var s in sites) sb.Append(s.ToTsv()).Append('\n');
        return sb.ToString();
    }
}
