using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>What the airfield's rules do with a line of points: walk it, cut it, shift it, bend it.</summary>
public static class PathLine
{
    /// <summary>Without points on top of each other.</summary>
    public static SitePoint[] Clean(IReadOnlyList<SitePoint> line)
    {
        var r = new List<SitePoint>(line.Count);
        foreach (var p in line) if (r.Count == 0 || r[^1].DistanceTo(p) > 0.02) r.Add(p);
        if (r.Count == 1) r.Add(line[^1]);
        return r.ToArray();
    }

    /// <summary>The point <paramref name="s"/> metres along, and the heading there.</summary>
    public static (SitePoint At, double Heading) Walk(IReadOnlyList<SitePoint> line, double s)
    {
        for (int i = 1; i < line.Count; i++)
        {
            double len = line[i - 1].DistanceTo(line[i]);
            if (s <= len || i == line.Count - 1)
                return (len < 1e-9 ? line[i] : line[i - 1] + (line[i] - line[i - 1]) * (s / len), line[i - 1].HeadingTo(line[i]));
            s -= len;
        }
        return (line[0], 0);
    }

    /// <summary>The stretch between two distances along; empty when there is none.</summary>
    public static SitePoint[] Part(IReadOnlyList<SitePoint> line, double from, double to)
    {
        from = Math.Max(0, from);
        to = Math.Min(to, SiteGeometry.Length(line));
        if (to - from < 0.02) return [];
        var r = new List<SitePoint> { Walk(line, from).At };
        double s = 0;
        for (int i = 1; i < line.Count - 1; i++)
        {
            s += line[i - 1].DistanceTo(line[i]);
            if (s > from + 0.01 && s < to - 0.01) r.Add(line[i]);
        }
        r.Add(Walk(line, to).At);
        return r.ToArray();
    }

    /// <summary>The stretches left once some are cut out.</summary>
    public static IEnumerable<SitePoint[]> Without(IReadOnlyList<SitePoint> line, IEnumerable<(double From, double To)> cuts, double shortest = 0.3)
    {
        double at = 0, length = SiteGeometry.Length(line);
        foreach (var (from, to) in cuts.OrderBy(c => c.From).Append((length, length)))
        {
            if (from - at > shortest && Part(line, at, from) is { Length: > 1 } p) yield return p;
            at = Math.Max(at, to);
        }
    }

    /// <summary>The stretches where <paramref name="keep"/> holds, looked at every <paramref name="step"/> metres and found to a few centimetres.</summary>
    public static IEnumerable<SitePoint[]> Where(IReadOnlyList<SitePoint> line, Func<SitePoint, bool> keep, double step, double shortest = 0.3)
    {
        double length = SiteGeometry.Length(line);
        int n = Math.Max(1, (int)Math.Ceiling(length / step));
        double start = -1;
        bool was = keep(line[0]);
        if (was) start = 0;
        for (int i = 1; i <= n; i++)
        {
            double s = length * i / n;
            bool now = keep(Walk(line, s).At);
            if (now != was)
            {
                double a = length * (i - 1) / n, b = s;
                while (b - a > 0.05) { double m = (a + b) / 2; if (keep(Walk(line, m).At) == was) a = m; else b = m; }
                if (now) start = (a + b) / 2;
                else if (a - start > shortest) yield return Part(line, start, a);
                was = now;
            }
        }
        if (was && length - start > shortest) yield return start <= 0 ? line.ToArray() : Part(line, start, length);
    }

    /// <summary>The line moved <paramref name="right"/> metres to its right, its corners mitred.</summary>
    public static SitePoint[] Shift(IReadOnlyList<SitePoint> line, double right)
    {
        var r = new SitePoint[line.Count];
        for (int i = 0; i < line.Count; i++) r[i] = line[i] + Side(line, i) * right;
        return r;
    }

    /// <summary>The vector that moves a point one metre to the right of the line: longer at a corner, so both sides stay a metre off.</summary>
    public static SitePoint Side(IReadOnlyList<SitePoint> line, int i)
    {
        static SitePoint Right(SitePoint a, SitePoint b) { var d = b - a; double l = Math.Max(d.Length, 1e-9); return new(d.Y / l, -d.X / l); }
        var before = Right(line[Math.Max(0, i - 1)], line[Math.Max(1, i)]);
        var after = Right(line[Math.Min(i, line.Count - 2)], line[Math.Min(i + 1, line.Count - 1)]);
        var sum = before + after;
        double l2 = SiteGeometry.Dot(sum, sum);
        return l2 < 0.5 ? after : sum * (2 / l2);   // a hairpin is not mitred to infinity
    }

    /// <summary>The curve from a point to another whose tangents meet at <paramref name="corner"/>: a circle's when both are as far from it.</summary>
    public static SitePoint[] Bend(SitePoint from, SitePoint corner, SitePoint to, double step = 1.5)
    {
        double turn = SiteGeometry.AngleBetween(from.HeadingTo(corner), corner.HeadingTo(to)) * Math.PI / 180;
        double k = turn < 0.02 ? 2.0 / 3 : 4.0 / 3 * Math.Tan(turn / 4) / Math.Tan(turn / 2);
        var c1 = from + (corner - from) * k;
        var c2 = to + (corner - to) * k;
        int n = Math.Clamp((int)Math.Ceiling((from.DistanceTo(corner) + corner.DistanceTo(to)) / step), 4, 48);
        var r = new SitePoint[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double t = (double)i / n, u = 1 - t;
            r[i] = from * (u * u * u) + c1 * (3 * u * u * t) + c2 * (3 * u * t * t) + to * (t * t * t);
        }
        return r;
    }
}
