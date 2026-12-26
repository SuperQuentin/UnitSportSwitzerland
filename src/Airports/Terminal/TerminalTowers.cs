using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

// Plain C#, in the airport's own metres (x east, y north): linked into the unit tests and the plans' tool.

/// <summary>
/// The control towers that stand in, on or at the wall of a terminal (#2965). The building under such a tower gives way to the
/// terminal the game plans, so the tower goes down to the ground by itself and the terminal's outline leaves it out: a notch in a
/// wall, or a hole with the lift's door on the hall's side where there is no way in from outside.
/// </summary>
public static class TerminalTowers
{
    /// <summary>A mapped tower no lower than this is a tower; a lower one is the building a shaft stands on.</summary>
    public const double Lowest = 12;
    /// <summary>A cab goes round a mapped top no wider than this, else it stands on its roof.</summary>
    public const double WidestCab = 14;
    /// <summary>Between the tower's walls and the terminal's, m.</summary>
    public const double Gap = 0.4;
    /// <summary>Terminal no deeper than this between a tower and the open is left out too: the lift's door is there.</summary>
    public const double Near = 2.6;
    /// <summary>With less than this of its floor left a terminal is no terminal: its building stays, tower and all.</summary>
    public const float Least = 0.7f;

    /// <summary>What stands on the ground for a mapped tower.</summary>
    /// <param name="Shaft">The radius of the shaft built, or 0 when the mapped walls carry the cab themselves.</param>
    public readonly record struct Foot(SitePoint At, double Radius, double Shaft);

    public static Foot Of(SiteBuilding b)
    {
        var ring = b.Outline.Outer;
        var at = SiteGeometry.Centroid(ring);
        double radius = ring.Max(p => p.DistanceTo(at));
        if (b.Height >= Lowest && radius <= WidestCab) return new(at, radius, 0);
        // a point surely over the building, not in the hollow of an L
        if (!SiteGeometry.Contains(b.Outline, at)) at = ring.Select(p => p + (at - p) * 0.05).FirstOrDefault(p => SiteGeometry.Contains(b.Outline, p), at);
        return new(at, radius, Math.Clamp(SiteGeometry.NearestOnRing(ring, at).Distance * 0.7, 2.2, 3.5));
    }

    /// <summary>The walls that go up from the ground: the mapped ones, or eight round the shaft.</summary>
    public static List<SitePoint> Walls(SiteBuilding b, Foot foot)
    {
        if (foot.Shaft <= 0) return b.Outline.Outer;
        const double corner = 0.41421356237;
        double r = foot.Shaft, c = r * corner;
        return [.. new SitePoint[] { new(r, c), new(c, r), new(-c, r), new(-r, c), new(-r, -c), new(-c, -r), new(c, -r), new(r, -c) }.Select(p => foot.At + p)];
    }

    /// <summary>Whether a tower stands in a terminal, or half in it.</summary>
    public static bool In(SiteTerminal t, SiteBuilding b) =>
        b.Role == BuildingRole.Tower && b.Outline.Outer.Count >= 3 && t.Outline.Outer.Count >= 3 && Of(b) is var foot
        && (SiteGeometry.Contains(t.Outline, foot.At) || Walls(b, foot).Any(p => SiteGeometry.Contains(t.Outline, p)));

    /// <summary>What the tower takes out of a terminal: the hull of its walls and <see cref="Gap"/>, out to the open where that is near.</summary>
    public static List<SitePoint> Cut(SiteTerminal t, List<SitePoint> walls)
    {
        var hull = Hull(walls);
        double x0 = hull.Min(p => p.X) - 20, y0 = hull.Min(p => p.Y) - 20, x1 = hull.Max(p => p.X) + 20, y1 = hull.Max(p => p.Y) + 20;
        List<SitePoint> cut = [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];
        for (int i = 0; i < hull.Count; i++)
        {
            var (a, b) = (hull[i], hull[(i + 1) % hull.Count]);
            var n = Outward(a, b);
            bool open = !SiteGeometry.Contains(t.Outline, (a + b) * 0.5 + n * Near);
            cut = Half(cut, n, n.X * a.X + n.Y * a.Y + (open ? Near + 0.1 : Gap));
        }
        return cut;
    }

    /// <summary>
    /// The lift's door at a tower's foot, and the terminal it opens into, null when one walks up to it from outside: the longest wall
    /// with open ground before it, else the side of its cut with the most floor before it.
    /// </summary>
    public static (SitePoint At, double Outward, SiteTerminal? Into) Door(AirportSite site, SiteBuilding tower)
    {
        var foot = Of(tower);
        // (between two that touch: the one its middle is in)
        var home = site.Terminals.Where(t => In(t, tower)).OrderByDescending(t => SiteGeometry.Contains(t.Outline, foot.At)).FirstOrDefault();
        // (a shaft on a roof has its door in the building it stands on)
        var ring = home == null ? tower.Outline.Outer : Walls(tower, foot);
        var best = (At: ring[0], Outward: 0.0);
        double most = double.NegativeInfinity;
        for (int i = 0; i < ring.Count; i++)
        {
            var (p, q) = (ring[i], ring[(i + 1) % ring.Count]);
            double outward = SiteGeometry.OutwardHeading(ring, i), length = p.DistanceTo(q);
            var before = (p + q) * 0.5 + SitePoint.Dir(outward) * 2;
            if (site.Buildings.Any(b => b.Outline.Outer.Count >= 3 && SiteGeometry.Contains(b.Outline, before))) length -= 1000;
            if (site.Terminals.Any(t => t.Outline.Outer.Count >= 3 && SiteGeometry.Contains(t.Outline, before))) length -= 1000;
            if (length > most) (most, best) = (length, ((p + q) * 0.5, outward));
        }
        if (most > 0 || home == null) return (best.At, best.Outward, null);
        var cut = Cut(home, ring);
        most = 0;
        for (int i = 0; i < cut.Count; i++)
        {
            var (p, q) = (cut[i], cut[(i + 1) % cut.Count]);
            if (p.DistanceTo(q) < 1.4) continue;
            var (mid, n) = ((p + q) * 0.5, Outward(p, q));
            double room = 0;
            while (room < 30 && SiteGeometry.Contains(home.Outline, mid + n * (room + 1))) room++;
            if (room > most) (most, best) = (room, (mid, SiteGeometry.Normalize(new SitePoint(0, 0).HeadingTo(n))));
        }
        return (best.At, best.Outward, most > 0 ? home : null);
    }

    private static SitePoint Outward(SitePoint a, SitePoint b)
    {
        var d = b - a;
        double l = Math.Max(1e-9, Math.Sqrt(d.X * d.X + d.Y * d.Y));
        return new(d.Y / l, -d.X / l);
    }

    /// <summary>The convex hull, counter-clockwise.</summary>
    private static List<SitePoint> Hull(List<SitePoint> ring)
    {
        var p = ring.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        var o = new List<SitePoint>();
        foreach (bool up in (bool[])[false, true])
        {
            int from = o.Count;
            foreach (var q in up ? Enumerable.Reverse(p) : p)
            {
                while (o.Count >= from + 2 && Cross(o[^2], o[^1], q) <= 1e-6) o.RemoveAt(o.Count - 1);
                o.Add(q);
            }
            o.RemoveAt(o.Count - 1);
        }
        return o;
        static double Cross(SitePoint a, SitePoint b, SitePoint c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }

    /// <summary>What of a convex ring is on the near side of a line.</summary>
    private static List<SitePoint> Half(List<SitePoint> ring, SitePoint n, double d)
    {
        var o = new List<SitePoint>();
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            double u = n.X * a.X + n.Y * a.Y - d, v = n.X * b.X + n.Y * b.Y - d;
            if (u <= 0) o.Add(a);
            if (u < 0 != v < 0 && Math.Abs(u - v) > 1e-9) o.Add(a + (b - a) * (u / (u - v)));
        }
        return o;
    }
}
