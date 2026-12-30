using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Journey;

/// <summary>The way in by the road signs, as a line to drive (#3025): only one that a driver who has nothing but the signs drives too.</summary>
/// <param name="Line">From before the first sign to beside the kerb's middle.</param>
public sealed record SignedRoad(List<SitePoint> Line, List<RouteSign> Signs, string Why)
{
    /// <param name="notes">Which ways in the signs lose somebody on.</param>
    public static SignedRoad Of(AccessRoutes routes, SiteKerb kerb, List<string> notes)
    {
        var middle = AccessWalks.Along(kerb.Line, SiteGeometry.Length(kerb.Line) / 2).At;
        SignedRoad? best = null;
        for (int i = 0; i < routes.Routes.Count; i++)
        {
            var whole = routes.Routes[i];
            double off = routes.DriveBySigns(i);
            if (off > 0) { notes.Add($"lost by the signs from {whole[0]}, at {routes.LostAt}, {off:0} m short"); continue; }
            // (there by another way than the one planned: right for the driver, but not a line known here)
            if (routes.Driven.Any(p => SiteGeometry.NearestOnLine(whole, p).Distance > 15)) { notes.Add($"from {whole[0]} the signs lead there by another way"); continue; }
            var line = Until(whole, middle);
            var signs = Passed(routes, line);
            if (best == null || signs.Count > best.Signs.Count) best = new(line, signs, "");
        }
        return best ?? new([], [], routes.Routes.Count == 0 ? "no signed way in: " + string.Join("; ", routes.Notes) : $"the signs lead to the kerb by none of {routes.Routes.Count} ways in");
    }

    /// <summary>The way to a car park by its number: the airport's signs until the first that names it, then its own (#2999).</summary>
    public static SignedRoad ToPark(AccessRoutes routes, string label, List<string> notes)
    {
        int goal = routes.Goals.ToList().FindIndex(g => g.Kind == RouteGoalKind.CarPark && g.Label == label);
        if (goal < 0) return new([], [], $"no road sign names {label}");
        var bound = routes.Goals[goal];
        SignedRoad? best = null;
        foreach (var (_, r, own) in routes.Partings.Where(p => p.Goal == goal))
        {
            if (routes.DriveBySigns(r, goal) is > 0 and var off) { notes.Add($"lost by the signs to {label} from {own[0]}, at {routes.LostAt}, {off:0} m short"); continue; }
            var whole = Until(routes.Routes[r], own[0]);
            whole.AddRange(own.Skip(1));
            if (routes.Driven.Any(p => SiteGeometry.NearestOnLine(whole, p).Distance > 15)) { notes.Add($"from {whole[0]} the signs lead to {label} by another way"); continue; }
            var line = Into(whole, bound.Area!);
            var signs = Passed(routes, line);
            if (signs.Exists(s => s.For.Contains(bound)) && (best == null || signs.Count > best.Signs.Count)) best = new(line, signs, "");
        }
        return best ?? new([], [], $"no way in is signed to {label}");
    }

    /// <summary>The signs one comes past on a line.</summary>
    private static List<RouteSign> Passed(AccessRoutes routes, List<SitePoint> line) => routes.Signs.Where(s => SiteGeometry.NearestOnLine(line, s.OnRoad).Distance < 1
        && SiteGeometry.AngleBetween(s.Drives, AccessWalks.Along(line, KerbPlan.Project(line, s.OnRoad, out _)).Heading) < 30).ToList();

    /// <summary>A line as far as some metres into an area, or as where it first comes as near to it as it ever does.</summary>
    public static List<SitePoint> Into(IReadOnlyList<SitePoint> line, IReadOnlyList<SitePoint> ring)
    {
        const int within = 8;
        var dense = Dense(line, 1);
        double Far(SitePoint p) => SiteGeometry.InRing(ring, p) ? 0 : SiteGeometry.NearestOnRing(ring, p).Distance;
        double least = dense.Min(Far);
        int end = dense.FindIndex(p => Far(p) <= least + 0.5);
        for (int k = 0; k < within && least == 0 && end + 1 < dense.Count && Far(dense[end + 1]) == 0; k++) end++;
        return dense.GetRange(0, end + 1);
    }

    /// <summary>
    /// How far along a line one is who was at <paramref name="was"/> a moment ago: near there only, since a way in crosses itself and passes
    /// beside its own later part (an exit's loop, the other side of a street), and there one is not yet.
    /// </summary>
    public static double Ahead(IReadOnlyList<SitePoint> line, SitePoint p, double was, double back = 15, double on = 40)
    {
        double best = was, least = double.MaxValue, done = 0;
        for (int i = 1; i < line.Count && done <= was + on; i++)
        {
            double len = line[i].DistanceTo(line[i - 1]);
            if (done + len >= was - back)
            {
                var q = SiteGeometry.Project(p, line[i - 1], line[i]).At;
                double at = done + q.DistanceTo(line[i - 1]);
                if (at >= was - back && at <= was + on && q.DistanceTo(p) < least) (least, best) = (q.DistanceTo(p), at);
            }
            done += len;
        }
        return best;
    }

    /// <summary>A line as far as where it passes a point nearest.</summary>
    public static List<SitePoint> Until(IReadOnlyList<SitePoint> line, SitePoint to)
    {
        double end = KerbPlan.Project(line, to, out _), s = 0;
        var l = new List<SitePoint> { line[0] };
        for (int i = 1; i < line.Count; i++)
        {
            s += line[i].DistanceTo(line[i - 1]);
            if (s >= end - 0.01) break;
            l.Add(line[i]);
        }
        l.Add(AccessWalks.Along(line, end).At);
        return l;
    }

    /// <summary>A line as a car takes it: right of the middle, its corners rounded as far as a junction lets it.</summary>
    public static List<SitePoint> Driven(IReadOnlyList<SitePoint> line, double right)
    {
        const int half = 3;
        var dense = Dense(line, 2);
        var round = new List<SitePoint>(dense.Count);
        for (int i = 0; i < dense.Count; i++)
        {
            int n = Math.Min(half, Math.Min(i, dense.Count - 1 - i));
            var sum = new SitePoint(0, 0);
            for (int k = i - n; k <= i + n; k++) sum += dense[k];
            round.Add(sum * (1.0 / (2 * n + 1)));
        }
        return Beside(round, [.. round.Select(_ => right)]);
    }

    /// <summary>A line moved to its right, each point by its own metres; a step in them is taken over some points.</summary>
    public static List<SitePoint> Beside(IReadOnlyList<SitePoint> line, IReadOnlyList<double> right)
    {
        const int half = 4;
        return [.. line.Select((p, i) =>
        {
            int from = Math.Max(0, i - half), to = Math.Min(line.Count - 1, i + half);
            double r = Enumerable.Range(from, to - from + 1).Average(k => right[k]);
            return p + SitePoint.Dir(line[Math.Max(0, i - 1)].HeadingTo(line[Math.Min(line.Count - 1, i + 1)]) + 90) * r;
        })];
    }

    /// <summary>
    /// How far right of a road's middle a car drives: a one-way carriageway's middle is its lane, and on a narrow road one keeps on it
    /// (1.7 m right of a 2.2 m way was in the trench beside it, Geneva).
    /// </summary>
    public static double KeepsRight(double width, bool oneWay, double lane) => oneWay ? 0 : Math.Clamp(width / 4, 0, lane);

    /// <summary>
    /// How fast an ordinary driver goes at each point of a line, m/s: <paramref name="most"/> on the straight, a bend at
    /// <paramref name="side"/> m/s² to the side, braked for at <paramref name="brake"/> m/s² before it. (The game's drivers race: at the
    /// tyres' limit into a junction's turn is no way to an airport.)
    /// </summary>
    public static double[] Pace(IReadOnlyList<SitePoint> line, double most, double side = 2.5, double brake = 2, double least = 3)
    {
        const int half = 2;
        var v = new double[line.Count];
        for (int i = 0; i < v.Length; i++)
        {
            var (a, b) = (line[Math.Max(0, i - half)], line[Math.Min(v.Length - 1, i + half)]);
            double turn = a.DistanceTo(line[i]) < 0.01 || b.DistanceTo(line[i]) < 0.01 ? 0 : SiteGeometry.AngleBetween(a.HeadingTo(line[i]), line[i].HeadingTo(b)) * Math.PI / 180;
            double radius = turn < 1e-3 ? double.MaxValue : a.DistanceTo(b) / 2 / turn;
            v[i] = Math.Clamp(Math.Sqrt(Math.Min(radius, 1e6) * side), Math.Min(least, most), most);
        }
        for (int i = v.Length - 2; i >= 0; i--) v[i] = Math.Min(v[i], Math.Sqrt(v[i + 1] * v[i + 1] + 2 * brake * line[i].DistanceTo(line[i + 1])));
        return v;
    }

    /// <summary>Points at most so far apart, the turns kept.</summary>
    public static List<SitePoint> Dense(IReadOnlyList<SitePoint> line, double step)
    {
        var l = new List<SitePoint> { line[0] };
        for (int i = 1; i < line.Count; i++)
        {
            double d = line[i].DistanceTo(line[i - 1]);
            int n = Math.Max(1, (int)Math.Ceiling(d / step));
            if (d < 0.01) continue;
            for (int k = 1; k <= n; k++) l.Add(line[i - 1] + (line[i] - line[i - 1]) * ((double)k / n));
        }
        return l;
    }
}
