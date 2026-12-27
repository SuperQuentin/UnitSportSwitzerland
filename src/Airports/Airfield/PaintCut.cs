using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>Two colours of paint never lie on each other: the lesser line leaves the greater one room.</summary>
public static class PaintCut
{
    /// <summary>Cuts the lines of some parts where lines of others cross them.</summary>
    public static void Room(AirfieldPlan plan, PaintPart[] cut, PaintPart[] by, double margin = 0.3)
    {
        const double cell = 32;
        var grid = new Dictionary<(int, int), List<(SitePoint A, SitePoint B, double Half)>>();
        static int C(double v) => (int)Math.Floor(v / cell);
        static IEnumerable<(int, int)> Cells(SitePoint a, SitePoint b)
        {
            // along the segment, not over its box: a runway's side is 3 km long
            int n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / (cell / 2)));
            (int, int)? last = null;
            for (int i = 0; i <= n; i++)
            {
                var p = a + (b - a) * ((double)i / n);
                var c = (C(p.X), C(p.Y));
                if (c != last) yield return c;
                last = c;
            }
        }
        foreach (var l in plan.Paint.Where(l => by.Contains(l.Part)))
            for (int k = 1; k < l.Points.Length; k++)
                foreach (var (x, y) in Cells(l.Points[k - 1], l.Points[k]))
                    for (int dx = -1; dx <= 1; dx++)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            if (!grid.TryGetValue((x + dx, y + dy), out var list)) grid[(x + dx, y + dy)] = list = new();
                            var s = (l.Points[k - 1], l.Points[k], l.Width / 2);
                            if (list.Count == 0 || list[^1] != s) list.Add(s);
                        }

        var result = new List<PaintLine>();
        for (int i = 0; i < plan.Paint.Count; i++)
        {
            var line = plan.Paint[i];
            if (!cut.Contains(line.Part)) { result.Add(line); continue; }
            var cuts = new List<(double, double)>();
            double before = 0;
            for (int k = 1; k < line.Points.Length; k++)
            {
                var (a, b) = (line.Points[k - 1], line.Points[k]);
                double length = a.DistanceTo(b);
                foreach (var c in Cells(a, b))
                {
                    if (!grid.TryGetValue(c, out var near)) continue;
                    foreach (var (p, q, half) in near)
                    {
                        if (SiteGeometry.Intersect(a, b, p, q) is not { } x) continue;
                        // a line at a flat angle needs a longer gap
                        double sin = Math.Abs(Math.Sin((a.HeadingTo(b) - p.HeadingTo(q)) * Math.PI / 180));
                        double room = Math.Min(12, (line.Width / 2 + half + margin) / Math.Max(sin, 0.05));
                        cuts.Add((before + x.T * length - room, before + x.T * length + room));
                    }
                }
                before += length;
            }
            if (cuts.Count == 0) { result.Add(line); continue; }
            foreach (var piece in PathLine.Without(line.Points, cuts, 0.5)) result.Add(line with { Points = piece });
        }
        plan.Paint.Clear();
        plan.Paint.AddRange(result);
    }
}
