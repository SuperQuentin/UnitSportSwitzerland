namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The ground an airport's network paves (#2580, <c>docs/notes/world/airports.md</c>): its runways as wide as the site says, its
/// taxiways and lead-ins along their lines, its aprons as mapped. The cover stage stamps it where no survey draws an airfield.
/// </summary>
public static class AirfieldPaving
{
    /// <summary>A shape on the site's plan: its outer ring, then its holes, each closed (first point last).</summary>
    public sealed record Shape(List<List<SitePoint>> Rings, SiteSurface Surface);

    /// <summary>The corners of the round joint where two stretches of a taxiway meet.</summary>
    private const int JointCorners = 16;

    /// <summary>Aprons first, then taxiways, then runways. A grass runway is no paving, and nor are the ways of a field with no hard runway.</summary>
    public static IEnumerable<Shape> Of(AirportSite site)
    {
        var hard = site.Runways.Where(r => r.Surface != SiteSurface.Grass).ToList();
        if (hard.Count == 0) yield break;
        var ways = hard.Any(r => r.Surface == SiteSurface.Paved) ? SiteSurface.Paved : SiteSurface.Gravel;
        foreach (var a in site.Aprons)
            if (a.Area.Outer.Count >= 3)
                yield return new([Closed(a.Area.Outer), .. a.Area.Holes.Where(h => h.Count >= 3).Select(Closed)], ways);
        foreach (var e in site.Taxi.Edges)
        {
            if (e.Kind == TaxiEdgeKind.Runway || e.Width <= 0) continue;
            SitePoint[] line = [site.Taxi.Nodes[e.A].At, .. e.Via, site.Taxi.Nodes[e.B].At];
            for (int i = 0; i < line.Length; i++)
            {
                yield return new([Joint(line[i], e.Width / 2)], ways);
                if (i > 0 && Strip(line[i - 1], line[i], e.Width) is { } strip) yield return new([strip], ways);
            }
        }
        foreach (var r in hard)
            if (Strip(r.A.At, r.B.At, r.Width) is { } strip) yield return new([strip], r.Surface);
    }

    /// <summary>A straight stretch as wide as <paramref name="width"/>, ending square at both points; null when they are one.</summary>
    private static List<SitePoint>? Strip(SitePoint a, SitePoint b, double width)
    {
        double len = a.DistanceTo(b);
        if (len < 0.01) return null;
        double nx = -(b.Y - a.Y) / len * width / 2, ny = (b.X - a.X) / len * width / 2;
        return [new(a.X + nx, a.Y + ny), new(a.X - nx, a.Y - ny), new(b.X - nx, b.Y - ny), new(b.X + nx, b.Y + ny), new(a.X + nx, a.Y + ny)];
    }

    private static List<SitePoint> Joint(SitePoint at, double radius) =>
        Closed(Enumerable.Range(0, JointCorners).Select(i => Math.Tau * i / JointCorners)
            .Select(t => new SitePoint(at.X + radius * Math.Cos(t), at.Y + radius * Math.Sin(t))).ToList());

    private static List<SitePoint> Closed(List<SitePoint> ring) => ring[0].DistanceTo(ring[^1]) < 1e-6 ? ring : [.. ring, ring[0]];
}
