namespace UnitSport.Terrain.Format.Airports;

/// <summary>Plane geometry on a site's metres, shared by the airport rules (#2580).</summary>
public static class SiteGeometry
{
    /// <summary>Clockwise from north, 0..360.</summary>
    public static double Normalize(double deg) => (deg % 360 + 360) % 360;

    public static double AngleBetween(double a, double b) => AirportPlanner.AngleBetween(a, b);

    public static double Dot(SitePoint a, SitePoint b) => a.X * b.X + a.Y * b.Y;
    public static double Cross(SitePoint a, SitePoint b) => a.X * b.Y - a.Y * b.X;

    /// <summary>The nearest point of a segment and how far along it is, 0..1.</summary>
    public static (SitePoint At, double T) Project(SitePoint p, SitePoint a, SitePoint b)
    {
        var d = b - a;
        double len2 = Dot(d, d);
        double t = len2 < 1e-12 ? 0 : Math.Clamp(Dot(p - a, d) / len2, 0, 1);
        return (a + d * t, t);
    }

    /// <summary>Where two segments cross, with how far along each; null when they do not (parallel ones never do).</summary>
    public static (SitePoint At, double T, double U)? Intersect(SitePoint a, SitePoint b, SitePoint c, SitePoint d)
    {
        var r = b - a;
        var s = d - c;
        double den = Cross(r, s);
        if (Math.Abs(den) < 1e-9) return null;
        double t = Cross(c - a, s) / den, u = Cross(c - a, r) / den;
        return t is >= 0 and <= 1 && u is >= 0 and <= 1 ? (a + r * t, t, u) : null;
    }

    public static double Length(IReadOnlyList<SitePoint> line)
    {
        double sum = 0;
        for (int i = 1; i < line.Count; i++) sum += line[i - 1].DistanceTo(line[i]);
        return sum;
    }

    /// <summary>Twice the signed area over two: positive when the ring runs anticlockwise.</summary>
    public static double SignedArea(IReadOnlyList<SitePoint> ring)
    {
        double sum = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) sum += Cross(ring[j], ring[i]);
        return sum / 2;
    }

    public static double AreaOf(SiteArea a) => Math.Abs(SignedArea(a.Outer)) - a.Holes.Sum(h => Math.Abs(SignedArea(h)));

    public static bool InRing(IReadOnlyList<SitePoint> ring, SitePoint p)
    {
        bool inside = false;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var a = ring[i];
            var b = ring[j];
            if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>In the outer ring and in none of the holes.</summary>
    public static bool Contains(SiteArea a, SitePoint p) => InRing(a.Outer, p) && !a.Holes.Any(h => InRing(h, p));

    /// <summary>The nearest point of a ring's edge: the point, the edge's index (its first vertex) and the distance.</summary>
    public static (SitePoint At, int Edge, double Distance) NearestOnRing(IReadOnlyList<SitePoint> ring, SitePoint p)
    {
        var best = (At: ring[0], Edge: 0, Distance: double.MaxValue);
        for (int i = 0; i < ring.Count; i++)
        {
            var (at, _) = Project(p, ring[i], ring[(i + 1) % ring.Count]);
            double d = at.DistanceTo(p);
            if (d < best.Distance) best = (at, i, d);
        }
        return best;
    }

    /// <summary>The nearest point of a line and its distance.</summary>
    public static (SitePoint At, double Distance) NearestOnLine(IReadOnlyList<SitePoint> line, SitePoint p)
    {
        var best = (At: line[0], Distance: line[0].DistanceTo(p));
        for (int i = 1; i < line.Count; i++)
        {
            var (at, _) = Project(p, line[i - 1], line[i]);
            double d = at.DistanceTo(p);
            if (d < best.Distance) best = (at, d);
        }
        return best;
    }

    /// <summary>The heading out of an anticlockwise ring's edge.</summary>
    public static double OutwardHeading(IReadOnlyList<SitePoint> ring, int edge) =>
        Normalize(ring[edge].HeadingTo(ring[(edge + 1) % ring.Count]) + 90);

    /// <summary>Whether the segment passes through the area (its ends may touch the wall).</summary>
    public static bool Crosses(SiteArea area, SitePoint a, SitePoint b)
    {
        double len = a.DistanceTo(b);
        int n = Math.Max(2, (int)(len / 2));
        for (int i = 1; i < n; i++)
        {
            var p = a + (b - a) * ((double)i / n);
            if (InRing(area.Outer, p) && NearestOnRing(area.Outer, p).Distance > 0.5) return true;
        }
        return false;
    }

    /// <summary>An area with its outer ring anticlockwise and its holes clockwise, repeated points dropped.</summary>
    public static SiteArea Area(IReadOnlyList<SitePoint> outer, IReadOnlyList<List<SitePoint>>? holes = null)
    {
        static List<SitePoint> Wound(IReadOnlyList<SitePoint> ring, bool anticlockwise)
        {
            var r = new List<SitePoint>();
            foreach (var p in ring) if (r.Count == 0 || r[^1].DistanceTo(p) > 0.01) r.Add(p);
            if (r.Count > 1 && r[0].DistanceTo(r[^1]) <= 0.01) r.RemoveAt(r.Count - 1);
            if (SignedArea(r) > 0 != anticlockwise) r.Reverse();
            return r;
        }
        return new() { Outer = Wound(outer, true), Holes = holes?.Select(h => Wound(h, false)).Where(h => h.Count >= 3).ToList() ?? new() };
    }

    public static SitePoint Centroid(IReadOnlyList<SitePoint> ring)
    {
        double a = SignedArea(ring), x = 0, y = 0;
        if (Math.Abs(a) < 1e-6) return ring[0];
        var o = ring[0];   // about the first point: exact far from the origin
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
        {
            var p = ring[j] - o;
            var q = ring[i] - o;
            double c = Cross(p, q);
            x += (p.X + q.X) * c;
            y += (p.Y + q.Y) * c;
        }
        return new(o.X + x / (6 * a), o.Y + y / (6 * a));
    }
}
