using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace UnitSport.Terrain.Format;

/// <summary>
/// How sure a shooting-range row's firing line is (#2407). Stored as a number in
/// <c>shooting_ranges.tsv.gz</c>: never renumber, new values go on the end.
/// </summary>
public enum ShootingConfidence : byte
{
    /// <summary>No firing house is convincing: the targets stand where swissTLM3D draws them, there is no firing line.</summary>
    Unresolved = 0,
    /// <summary>A building's front edge lies parallel to the targets, facing them, at 25, 50 or 300 m (or a distance the site lists) with a clear line of fire, and a second source agrees: an OpenStreetMap <c>sport=shooting</c> feature near, a swissTLM3D shooting building near that lists this distance, or another line of the facility firing from the same or a neighbouring house.</summary>
    Corroborated = 1,
    /// <summary>The geometry holds and the front edge is itself a swissTLM3D building used as a shooting range (<c>nutzung = Schiessstand</c>), whose site lists this distance.</summary>
    Mapped = 2,
}

/// <summary>Which side of the target line (from its first end to its second, seen from above, north up) the firing line lies on.</summary>
public enum ShootingSide : byte
{
    /// <summary>Unresolved: no firing line.</summary>
    None = 0,
    Left = 1,
    Right = 2,
}

/// <summary>A point as the file carries it: LV95 east, north and LHN95 height, and the same on the Earth (the row's geo columns).</summary>
public readonly record struct ShootingPoint(double E, double N, double H, GeoPoint Geo)
{
    /// <summary>A point at its LV95 position to the centimetre, its Earth position as the file writes it (nine decimals of a degree, a centimetre of height).</summary>
    public static ShootingPoint FromLv95(double e, double n, double h)
    {
        (e, n, h) = (Math.Round(e, 2), Math.Round(n, 2), Math.Round(h, 2));
        var g = GeoPoint.FromLv95(e, n, h);
        return new ShootingPoint(e, n, h, new GeoPoint(Math.Round(g.Lat, 9), Math.Round(g.Lon, 9), Math.Round(g.H, 2)));
    }
}

/// <summary>
/// One real target line (swissTLM3D <c>Scheibenstand</c>) with the firing line facing it, when one was found.
/// <see cref="FiringA"/> and <see cref="FiringB"/> are both null or both set; <see cref="DistanceM"/> is 0 exactly when they are null.
/// <see cref="FiringLift"/>, <see cref="TargetLift"/> and <see cref="Blocked"/> come from the sight-line pass (<c>tools/RangeSight</c>): how far the
/// firing platform and the target frames are raised over the ground so every lane sees its face over the terrain between (m, 0 to
/// <see cref="ShootingRangeFormat.MaxLiftM"/>), and the lane numbers (from the shooter's left, comma separated) that still do not at that lift and are not
/// shootable. Both are 0 and empty on an unresolved row and before the pass has run. The same pass writes the rest (v3):
/// <see cref="Setback"/>, how far each lane's firing point lies in front of the nominal firing line, so its pad stands in front of the real front of the
/// house (m, one value for all lanes or one a lane, an empty one = no room for a pad; nothing at all = the layout's default); <see cref="Omit"/>, the lanes with no target and no firing point because their
/// frame would stand in a longer range's line of fire; <see cref="Bank"/>, the most the stop butt may stand over the ground at the frames (m, one value a lane with one
/// for each end's slope before and after them, an empty value = no limit, 0 = nothing built there), empty when nothing is limited; <see cref="Flag"/>, which end
/// of the firing line has room for the flagpole (0 neither, 1 the shooters' left, 2 their right); <see cref="ClearWalls"/>, a mapped wall crosses the line of fire and is cleared there;
/// <see cref="NoSteps"/>, the ends of a raised platform with no steps up to it because a house stands there (minus a lane number: its left, a lane number: its right).
/// Omitted lanes, bank limits apply to an unresolved row too: its targets can stand in another range's line of fire.
/// </summary>
public sealed record ShootingRangeRecord(string Id, ShootingPoint TargetA, ShootingPoint TargetB, int DistanceM, ShootingSide Side,
    ShootingPoint? FiringA, ShootingPoint? FiringB, string Facility, ShootingConfidence Confidence, string Name, string Site,
    double FiringLift = 0, double TargetLift = 0, string Blocked = "", string Setback = "", string Omit = "", string Bank = "", int Flag = 0, bool ClearWalls = false, string NoSteps = "")
{
    /// <summary>The blocked lane numbers, ascending.</summary>
    public IReadOnlyList<int> BlockedLanes => Blocked.Length == 0 ? Array.Empty<int>() : Blocked.Split(',').Select(int.Parse).ToArray();

    /// <summary>The lane numbers with no target, ascending.</summary>
    public IReadOnlyList<int> OmittedLanes => Omit.Length == 0 ? Array.Empty<int>() : Omit.Split(',').Select(int.Parse).ToArray();

    /// <summary>The platform ends with no steps: minus the number of the lane at the left of one, the number of the lane at the right of one.</summary>
    public IReadOnlyList<int> StepsLeftOut => NoSteps.Length == 0 ? Array.Empty<int>() : NoSteps.Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    /// <summary>The setbacks: none, one for every lane, or one a lane (null: no room for a pad in front of the house).</summary>
    public IReadOnlyList<double?> Setbacks => Values(Setback);

    /// <summary>The bank's limits (null = none): empty, or one for the left end, one a lane, one for the right end.</summary>
    public IReadOnlyList<double?> BankLimits => Values(Bank);

    private static double?[] Values(string s) => s.Length == 0 ? [] : s.Split(',').Select(v => v.Length == 0 ? (double?)null : double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
}

/// <summary>
/// <c>shooting_ranges.tsv.gz</c> (#2407): every swissTLM3D target line with its firing line, written by
/// <c>TerrainPreprocessor --shooting-ranges</c> and embedded in the game. Line 1 is a <c># shooting_ranges v3</c> header with the
/// sources, line 2 the column names, then one row per target line sorted by the first end's E, N and the id.
/// Columns (see <see cref="Columns"/>): the id (the swissTLM3D uuid), target ends A and B as <c>e n h</c>, the distance in metres
/// (300, 50, 25, 30, 100..., 0 unresolved), the side, the firing line's ends A and B as <c>e n h</c> (empty when unresolved), the
/// facility id (rows of one facility share it), the confidence, the OpenStreetMap name (or empty), the swissTLM3D site name of the
/// shooting building near (or empty), then the same four points as <c>lat lon h</c> on the Earth (empty when unresolved), the
/// ellipsoidal height, then the sight-line pass's <c>flift tlift blocked setback omit bank flag walls nosteps</c> (v3). Heights: LV95 columns LHN95, geo columns ellipsoidal.
/// Tabs and line breaks in names become spaces.
/// </summary>
public static class ShootingRangeFormat
{
    public const string Header = "# shooting_ranges v3";

    /// <summary>The most either end of a range is raised over the ground to clear a sight line, m.</summary>
    public const double MaxLiftM = 1.5;

    public const string Columns = "id\tae\tan\tah\tbe\tbn\tbh\tdist\tside\tfae\tfan\tfah\tfbe\tfbn\tfbh\tfacility\tconf\tname\tsite"
        + "\talat\talon\talth\tblat\tblon\tblth\tfalat\tfalon\tfalth\tfblat\tfblon\tfblth\tflift\ttlift\tblocked\tsetback\tomit\tbank\tflag\twalls\tnosteps";

    public static void Write(Stream stream, string source, IEnumerable<ShootingRangeRecord> rows)
    {
        // no file name or time in the gzip header (.NET writes none), so the same rows give the same bytes
        using var gz = new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true);
        using var w = new StreamWriter(gz, new UTF8Encoding(false)) { NewLine = "\n" };
        w.WriteLine($"{Header} {Clean(source)}");
        w.WriteLine(Columns);
        var inv = CultureInfo.InvariantCulture;
        foreach (var r in rows)
        {
            if ((r.FiringA == null) != (r.FiringB == null) || (r.FiringA == null) != (r.DistanceM == 0)
                || (r.FiringA == null) != (r.Side == ShootingSide.None) || (r.FiringA == null) != (r.Confidence == ShootingConfidence.Unresolved))
                throw new InvalidDataException($"shooting range {r.Id}: firing line, distance, side and confidence disagree");
            if (r.FiringLift is < 0 or > MaxLiftM + 1e-9 || r.TargetLift is < 0 or > MaxLiftM + 1e-9 || (r.FiringA == null && (r.FiringLift != 0 || r.TargetLift != 0 || r.Blocked.Length != 0))
                || (r.Blocked.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(r.Blocked, @"^[1-9]\d*(,[1-9]\d*)*$")))
                throw new InvalidDataException($"shooting range {r.Id}: lift out of 0..{MaxLiftM} m, a lift or blocked lanes on an unresolved row, or a blocked list that is not numbers");
            if (!Numbers(r.Setback) || !Numbers(r.Bank) || r.Flag is < 0 or > 2 || (r.Omit.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(r.Omit, @"^[1-9]\d*(,[1-9]\d*)*$"))
                || (r.NoSteps.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(r.NoSteps, @"^-?[1-9]\d*(,-?[1-9]\d*)*$"))
                || (r.FiringA == null && (r.Setback.Length != 0 || r.Flag != 0 || r.ClearWalls || r.NoSteps.Length != 0)))
                throw new InvalidDataException($"shooting range {r.Id}: a setback, omitted, bank, flag or steps value that is not one, or a setback, flag or cleared walls on an unresolved row");
            var f = new List<string> { r.Id };
            AddLv95(f, r.TargetA, inv); AddLv95(f, r.TargetB, inv);
            f.Add(r.DistanceM.ToString(inv)); f.Add(((int)r.Side).ToString(inv));
            AddLv95(f, r.FiringA, inv); AddLv95(f, r.FiringB, inv);
            f.Add(Clean(r.Facility)); f.Add(((int)r.Confidence).ToString(inv)); f.Add(Clean(r.Name)); f.Add(Clean(r.Site));
            AddGeo(f, r.TargetA, inv); AddGeo(f, r.TargetB, inv); AddGeo(f, r.FiringA, inv); AddGeo(f, r.FiringB, inv);
            f.Add(r.FiringLift.ToString("0.00", inv)); f.Add(r.TargetLift.ToString("0.00", inv)); f.Add(Clean(r.Blocked));
            f.Add(r.Setback); f.Add(r.Omit); f.Add(r.Bank); f.Add(r.Flag.ToString(inv)); f.Add(r.ClearWalls ? "1" : "0"); f.Add(r.NoSteps);
            w.WriteLine(string.Join('\t', f));
        }
    }

    public static List<ShootingRangeRecord> Read(Stream stream)
    {
        using var gz = new GZipStream(stream, CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        var rows = new List<ShootingRangeRecord>();
        var inv = CultureInfo.InvariantCulture;
        string? line = r.ReadLine();
        if (line == null || !line.StartsWith(Header, StringComparison.Ordinal))
            throw new InvalidDataException("not a shooting_ranges v3 file");
        r.ReadLine();   // the column names
        int width = Columns.Count(c => c == '\t') + 1;
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0) continue;
            var c = line.Split('\t');
            if (c.Length != width) throw new InvalidDataException($"shooting_ranges: {c.Length} columns in \"{line}\"");
            double D(int i) => double.Parse(c[i], inv);
            ShootingPoint Pt(int lv, int geo) => new(D(lv), D(lv + 1), D(lv + 2), new GeoPoint(D(geo), D(geo + 1), D(geo + 2)));
            ShootingPoint? Opt(int lv, int geo) => c[lv].Length == 0 ? null : Pt(lv, geo);
            rows.Add(new ShootingRangeRecord(c[0], Pt(1, 19), Pt(4, 22), int.Parse(c[7], inv), (ShootingSide)int.Parse(c[8], inv),
                Opt(9, 25), Opt(12, 28), c[15], (ShootingConfidence)int.Parse(c[16], inv), c[17], c[18], D(31), D(32), c[33], c[34], c[35], c[36], int.Parse(c[37], inv), c[38] == "1", c[39]));
        }
        return rows;
    }

    /// <summary>Whether a list is comma-separated decimals of one place (some may be empty), or nothing.</summary>
    private static bool Numbers(string s) =>
        s.Length == 0 || s.Split(',').All(v => v.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d+\.\d$"));

    private static void AddLv95(List<string> f, ShootingPoint? p, CultureInfo inv)
    {
        if (p is { } q) { f.Add(q.E.ToString("0.00", inv)); f.Add(q.N.ToString("0.00", inv)); f.Add(q.H.ToString("0.00", inv)); }
        else f.AddRange(["", "", ""]);
    }

    private static void AddGeo(List<string> f, ShootingPoint? p, CultureInfo inv)
    {
        if (p is { } q) { f.Add(q.Geo.Lat.ToString("F9", inv)); f.Add(q.Geo.Lon.ToString("F9", inv)); f.Add(q.Geo.H.ToString("F2", inv)); }
        else f.AddRange(["", "", ""]);
    }

    private static string Clean(string s) => s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
}
