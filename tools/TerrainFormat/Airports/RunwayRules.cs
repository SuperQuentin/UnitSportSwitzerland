using System.Globalization;
using System.Text.RegularExpressions;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// Runways from their mapped pieces (#2580), by the ICAO Annex 14 rules: one runway split into several ways is joined, a
/// displaced threshold is where its <c>runway=displaced_threshold</c> piece ends, and designators, width, code number and
/// approach class are inferred when they are not mapped. Pure; every airport by the same rules.
/// </summary>
public static partial class RunwayRules
{
    [GeneratedRegex(@"^(0?[1-9]|[12]\d|3[0-6])([LRC]?)\s*/\s*(0?[1-9]|[12]\d|3[0-6])([LRC]?)$")]
    private static partial Regex RefPattern();

    /// <summary>The two designators of a ref ("9/27", "15L/33R"), two digits each; null for anything else ("H1", a heliport's).</summary>
    public static (string A, string B)? Designators(string reference)
    {
        var m = RefPattern().Match(reference.Trim());
        return m.Success ? (m.Groups[1].Value.PadLeft(2, '0') + m.Groups[2].Value, m.Groups[3].Value.PadLeft(2, '0') + m.Groups[4].Value) : null;
    }

    /// <summary>The number a designator says, 1..36.</summary>
    public static int NumberOf(string designator) => int.Parse(designator.AsSpan(0, 2), CultureInfo.InvariantCulture);

    /// <summary>The number painted at an end landed over on a true heading: a tenth of the magnetic one, 36 for north.</summary>
    public static int Number(double trueHeading, double declination)
    {
        int n = (int)Math.Round(SiteGeometry.Normalize(trueHeading - declination) / 10, MidpointRounding.AwayFromZero) % 36;
        return n == 0 ? 36 : n;
    }

    /// <summary>ICAO code number from the length.</summary>
    public static int CodeNumber(double length) => length < 800 ? 1 : length < 1200 ? 2 : length < 1800 ? 3 : 4;

    /// <summary>The usual width for a length, m.</summary>
    public static double WidthFor(double length, SiteSurface surface) =>
        surface != SiteSurface.Paved ? 30 : CodeNumber(length) switch { 1 => 18, 2 => 23, 3 => 30, _ => 45 };

    /// <summary>What it is marked and lit for: a long paved runway has a precision approach, a middling one a non-precision one.</summary>
    public static RunwayApproach ApproachFor(double length, SiteSurface surface, bool ilsMapped) =>
        ilsMapped && surface == SiteSurface.Paved ? RunwayApproach.Precision
        : surface != SiteSurface.Paved ? RunwayApproach.Visual
        : length >= 1800 ? RunwayApproach.Precision
        : length >= 1200 ? RunwayApproach.NonPrecision : RunwayApproach.Visual;

    /// <summary>
    /// The distance of a runway-holding position from the centreline, m (Annex 14, table 3-2; category I for a precision runway).
    /// </summary>
    public static double HoldDistance(int codeNumber, RunwayApproach approach) => (codeNumber, approach) switch
    {
        (1, RunwayApproach.Visual) => 30,
        (_, RunwayApproach.Precision) => codeNumber <= 2 ? 60 : 90,
        (<= 2, _) => 40,
        _ => 75,
    };

    public static SiteSurface SurfaceOf(string tag) => tag switch
    {
        "grass" or "ground" or "dirt" or "earth" or "unpaved" or "grass_paver" => SiteSurface.Grass,
        "gravel" or "fine_gravel" or "compacted" or "sand" => SiteSurface.Gravel,
        _ => SiteSurface.Paved,
    };

    /// <summary>A runway and the points it is mapped with, end to end (shared with the taxiways that meet it).</summary>
    public sealed record Built(SiteRunway Runway, List<SitePoint> Line);

    /// <summary>How far apart the headings of two pieces of one runway may be, degrees, and how far their ends.</summary>
    private const double SameLine = 3, SamePoint = 1;

    /// <summary>The runways of an airport's <c>aeroway=runway</c> lines, the longest first.</summary>
    public static List<Built> Build(IEnumerable<AirportFeature> features, double declination)
    {
        var pieces = features.Where(f => f.Is("aeroway", "runway") && f.IsLine && !f.Is("area", "yes")
            && (f.Tag("ref").Length == 0 || Designators(f.Tag("ref")) != null)).ToList();
        // pieces touching end to end in one direction are one runway
        var used = new bool[pieces.Count];
        var result = new List<Built>();
        foreach (int start in Enumerable.Range(0, pieces.Count).OrderByDescending(i => Designators(pieces[i].Tag("ref")) != null)
                     .ThenByDescending(i => SiteGeometry.Length(pieces[i].Points)).ThenBy(i => pieces[i].Source, StringComparer.Ordinal))
        {
            if (used[start]) continue;
            used[start] = true;
            var chain = new List<(AirportFeature F, bool Flip)> { (pieces[start], false) };
            var line = new List<SitePoint>(pieces[start].Points);
            for (bool grew = true; grew;)
            {
                grew = false;
                for (int i = 0; i < pieces.Count && !grew; i++)
                {
                    if (used[i]) continue;
                    var p = pieces[i].Points;
                    double along = line[0].HeadingTo(line[^1]), its = p[0].HeadingTo(p[^1]);
                    bool same = SiteGeometry.AngleBetween(along, its) <= SameLine, opposite = SiteGeometry.AngleBetween(along, its) >= 180 - SameLine;
                    if (!same && !opposite) continue;
                    var q = same ? p.ToList() : p.AsEnumerable().Reverse().ToList();
                    if (line[^1].DistanceTo(q[0]) <= SamePoint) { line.AddRange(q.Skip(1)); chain.Add((pieces[i], opposite)); }
                    else if (line[0].DistanceTo(q[^1]) <= SamePoint) { line.InsertRange(0, q.Take(q.Count - 1)); chain.Insert(0, (pieces[i], opposite)); }
                    else continue;
                    used[i] = true;
                    grew = true;
                }
            }
            if (line[0].DistanceTo(line[^1]) < 200) continue;
            result.Add(One(chain, line, declination));
        }
        result = result.OrderByDescending(r => r.Runway.Length).ThenBy(r => r.Runway.Source, StringComparer.Ordinal).ToList();
        NameParallels(result);
        // unique ids
        foreach (var g in result.GroupBy(r => r.Runway.Ref).Where(g => g.Count() > 1))
            foreach (var (r, k) in g.Select((r, k) => (r, k)).Skip(1)) r.Runway.Id = $"{r.Runway.Ref}#{k + 1}";
        return result;
    }

    private static Built One(List<(AirportFeature F, bool Flip)> chain, List<SitePoint> line, double declination)
    {
        string Tagged(string key) => chain.Select(c => c.F.Tag(key)).FirstOrDefault(v => v.Length > 0) ?? "";
        var named = chain.Select(c => Designators(c.F.Tag("ref"))).FirstOrDefault(d => d != null);
        var rw = new SiteRunway { Provenance = Provenance.Mapped, Source = chain.OrderByDescending(c => SiteGeometry.Length(c.F.Points)).First().F.Source };
        // from the end whose heading is the lower designator's
        double h = line[0].HeadingTo(line[^1]);
        bool reverse;
        (string A, string B) names;
        if (named is { } d)
        {
            names = d;
            if (NumberOf(names.A) > NumberOf(names.B)) names = (names.B, names.A);
            reverse = SiteGeometry.AngleBetween(h - declination, NumberOf(names.A) * 10) > 90;
        }
        else
        {
            int n = Number(h, declination);
            reverse = n > 18;
            int low = reverse ? n - 18 : n;
            names = (low.ToString("00", CultureInfo.InvariantCulture), (low + 18).ToString("00", CultureInfo.InvariantCulture));
            rw.MarkInferred(nameof(RunwayEnd.Designator));
        }
        if (reverse) { line.Reverse(); chain.Reverse(); h = SiteGeometry.Normalize(h + 180); }
        rw.Id = rw.Ref = $"{names.A}/{names.B}";
        rw.A = new() { Designator = names.A, At = line[0], Threshold = line[0], Heading = h };
        rw.B = new() { Designator = names.B, At = line[^1], Threshold = line[^1], Heading = SiteGeometry.Normalize(h + 180) };
        // displaced thresholds: a piece of the kind at an end
        double first = chain.Count > 1 && chain[0].F.Is("runway", "displaced_threshold") ? chain[0].F.Points[0].DistanceTo(chain[0].F.Points[^1]) : 0;
        double last = chain.Count > 1 && chain[^1].F.Is("runway", "displaced_threshold") ? chain[^1].F.Points[0].DistanceTo(chain[^1].F.Points[^1]) : 0;
        rw.A.Threshold = rw.A.At + SitePoint.Dir(rw.A.Heading) * first;
        rw.B.Threshold = rw.B.At + SitePoint.Dir(rw.B.Heading) * last;

        string surface = Tagged("surface");
        rw.Surface = surface.Length > 0 ? SurfaceOf(surface) : rw.Length >= 800 ? SiteSurface.Paved : SiteSurface.Grass;
        if (surface.Length == 0) rw.MarkInferred(nameof(SiteRunway.Surface));
        rw.CodeNumber = CodeNumber(rw.Length);
        if (Metres(Tagged("width")) is { } w) rw.Width = w;
        else
        {
            rw.Width = WidthFor(rw.Length, rw.Surface);
            rw.MarkInferred(nameof(SiteRunway.Width));
        }
        rw.MarkInferred(nameof(SiteRunway.Approach));
        return new(rw, line);
    }

    /// <summary>L, C and R for parallel runways that would carry the same inferred number.</summary>
    private static void NameParallels(List<Built> runways)
    {
        foreach (var g in runways.Where(r => r.Runway.IsInferred(nameof(RunwayEnd.Designator))).GroupBy(r => r.Runway.Ref).Where(g => g.Count() is 2 or 3).ToList())
        {
            // from left to right as seen landing over the lower end
            var right = SitePoint.Dir(g.First().Runway.A.Heading + 90);
            var row = g.OrderBy(r => SiteGeometry.Dot(r.Runway.A.At, right)).ToList();
            string letters = row.Count == 2 ? "LR" : "LCR";
            for (int i = 0; i < row.Count; i++)
            {
                var rw = row[i].Runway;
                rw.A.Designator += letters[i];
                rw.B.Designator += letters[row.Count - 1 - i];
                rw.Id = rw.Ref = $"{rw.A.Designator}/{rw.B.Designator}";
            }
        }
    }

    /// <summary>A length as OSM writes it, in metres: "45", "45 m", "150'", "150 ft"; null when it is none.</summary>
    public static double? Metres(string text)
    {
        text = text.Trim();
        double unit = 1;
        foreach (var (suffix, k) in new[] { ("ft", 0.3048), ("'", 0.3048), ("m", 1.0) })
            if (text.EndsWith(suffix, StringComparison.Ordinal)) { text = text[..^suffix.Length].Trim(); unit = k; break; }
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0 ? v * unit : null;
    }
}
