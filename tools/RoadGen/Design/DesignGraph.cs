namespace UnitSport.Tools.RoadGen.Design;

using UnitSport.Terrain.Format;

/// <summary>
/// A design's roads as a graph (#2077): two roads are neighbours where they meet (their lines within <see cref="Touch"/>: a shared
/// node, a road ending on another) or pass within <see cref="Near"/> of each other (what the planners measure beside a line: a
/// junction's room, a sidewalk's obstacles, cores merged under 30 m apart). A junction's plan reads its arms, the streets to the
/// next junctions and what lies beside them, so what an edit can change, and what a tile's records are planned from, are a few
/// hops of this graph (<see cref="DesignBuild.Rebuild"/>, docs/notes/tools/roadgen-junction-rebuild.md).
/// </summary>
public sealed class DesignGraph
{
    /// <summary>Roads whose lines come this close meet (m).</summary>
    public const double Touch = 1.0;

    /// <summary>Roads whose lines pass this close are planned beside each other (m).</summary>
    public const double Near = 30.0;

    public IReadOnlyList<DesignRoad> Roads { get; }
    private readonly Dictionary<string, int> _index;
    private readonly List<int>[] _neighbours;
    private readonly (double E0, double N0, double E1, double N1)[] _boxes;

    public DesignGraph(IReadOnlyList<DesignRoad> roads, double near = Near)
    {
        Roads = roads;
        _index = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < roads.Count; i++) _index[roads[i].Id] = i;
        _boxes = roads.Select(r => Box(r.Points)).ToArray();
        _neighbours = new List<int>[roads.Count];
        for (int i = 0; i < roads.Count; i++) _neighbours[i] = [];
        for (int i = 0; i < roads.Count; i++)
            for (int k = i + 1; k < roads.Count; k++)
            {
                var (a, b) = (_boxes[i], _boxes[k]);
                if (a.E0 - near > b.E1 || b.E0 - near > a.E1 || a.N0 - near > b.N1 || b.N0 - near > a.N1) continue;
                if (Distance(roads[i].Points, roads[k].Points) > near) continue;
                _neighbours[i].Add(k);
                _neighbours[k].Add(i);
            }
    }

    public bool Contains(string id) => _index.ContainsKey(id);

    /// <summary>The roads within <paramref name="hops"/> steps of <paramref name="seeds"/> (seeds included; ids not in the graph skipped).</summary>
    public HashSet<string> Around(IEnumerable<string> seeds, int hops)
    {
        var seen = new HashSet<int>();
        var front = new List<int>();
        foreach (var id in seeds)
            if (_index.TryGetValue(id, out int i) && seen.Add(i)) front.Add(i);
        for (int h = 0; h < hops && front.Count > 0; h++)
        {
            var next = new List<int>();
            foreach (int i in front)
                foreach (int k in _neighbours[i])
                    if (seen.Add(k)) next.Add(k);
            front = next;
        }
        return seen.Select(i => Roads[i].Id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// <paramref name="roads"/> and the roads carrying them on straight (under 30 degrees, at a shared end or a node on the way)
    /// within <paramref name="window"/> m along the chain: a street's bike path layout is its chain's within 500 m
    /// (<see cref="Network.BikePlanner.StrokeLayouts"/>), so a road there decides another's paths.
    /// </summary>
    public HashSet<string> AlongStrokes(IEnumerable<string> roads, double window = StrokeWindow)
    {
        // per road the length of the chain between it and the nearest of the roads given (those roads 0 and their next ones 0)
        var best = new Dictionary<int, double>();
        var origin = new HashSet<int>();
        var front = new PriorityQueue<int, double>();
        foreach (var id in roads)
            if (_index.TryGetValue(id, out int i) && origin.Add(i)) { best[i] = 0; front.Enqueue(i, 0); }
        while (front.TryDequeue(out int i, out double at))
        {
            if (at > best[i]) continue;
            double past = origin.Contains(i) ? 0 : at + Length(Roads[i].Points);
            if (past > window) continue;
            foreach (int k in _neighbours[i])
            {
                if (best.TryGetValue(k, out double was) && was <= past || !Straight(Roads[i].Points, Roads[k].Points)) continue;
                best[k] = past;
                front.Enqueue(k, past);
            }
        }
        return best.Keys.Select(i => Roads[i].Id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// <paramref name="roads"/> and every road carrying one on through a node where only the two meet (#2123: OSM splits a street
    /// into ways at every node, and the stage runs a street on through such nodes: its paint's stations, a junction's street out,
    /// so a way's records read its whole chain), to the chain's ends.
    /// </summary>
    /// <param name="isCarRoad">Which roads count at a node (the stage runs a street on past a footpath or track joining it: it
    /// joins the sidewalk, no junction); null = every road.</param>
    public HashSet<string> AlongChains(IEnumerable<string> roads, Func<DesignRoad, bool>? isCarRoad = null)
    {
        var seen = new HashSet<int>();
        var front = new Stack<int>();
        foreach (var id in roads)
            if (_index.TryGetValue(id, out int i) && seen.Add(i)) front.Push(i);
        while (front.TryPop(out int i))
        {
            var p = Roads[i].Points;
            foreach (var end in new[] { p[0], p[^1] })
            {
                int other = -1, count = 0;
                foreach (int k in _neighbours[i])
                    if ((isCarRoad?.Invoke(Roads[k]) ?? true) && PointDistance(end, Roads[k].Points) <= Touch) { other = k; count++; }
                if (count == 1 && seen.Add(other)) front.Push(other);
            }
        }
        return seen.Select(i => Roads[i].Id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>How far along a chain a road decides a street's bike path layout (m): the planner's 500 m and a margin.</summary>
    public const double StrokeWindow = 600;

    /// <summary>Whether two roads meet (within <see cref="Touch"/>) where one carries the other on within 30 degrees.</summary>
    private static bool Straight(List<DesignPoint> a, List<DesignPoint> b)
    {
        // every vertex of one within Touch of the other's line: the directions there, each way
        foreach (var (p, q) in new[] { (a, b), (b, a) })
            for (int i = 0; i < p.Count; i++)
            {
                if (PointDistance(p[i], q) > Touch) continue;
                foreach (var u in Directions(p, i))
                    for (int k = 0; k + 1 < q.Count; k++)
                    {
                        if (PointSegment(p[i], q[k], q[k + 1]) > Touch) continue;
                        double dx = q[k + 1].E - q[k].E, dy = q[k + 1].N - q[k].N, l = Math.Sqrt(dx * dx + dy * dy);
                        if (l < 1e-9) continue;
                        // straight on either way along the other line
                        if (Math.Abs(u.X * dx / l + u.Y * dy / l) >= 0.85) return true;
                    }
            }
        return false;
    }

    private static IEnumerable<(double X, double Y)> Directions(List<DesignPoint> p, int i)
    {
        foreach (int k in new[] { i - 1, i + 1 })
        {
            if (k < 0 || k >= p.Count) continue;
            double dx = p[k].E - p[i].E, dy = p[k].N - p[i].N, l = Math.Sqrt(dx * dx + dy * dy);
            if (l > 1e-9) yield return (dx / l, dy / l);
        }
    }

    private static double Length(List<DesignPoint> p)
    {
        double s = 0;
        for (int i = 1; i < p.Count; i++) s += DesignValidator.Dist(p[i - 1], p[i]);
        return s;
    }

    /// <summary>The roads with a part within <paramref name="margin"/> m of a box (design metres).</summary>
    public IEnumerable<string> Within(double e0, double n0, double e1, double n1, double margin)
    {
        for (int i = 0; i < Roads.Count; i++)
        {
            var b = _boxes[i];
            if (b.E0 > e1 + margin || b.E1 < e0 - margin || b.N0 > n1 + margin || b.N1 < n0 - margin) continue;
            if (BoxDistance(Roads[i].Points, e0, n0, e1, n1) <= margin) yield return Roads[i].Id;
        }
    }

    /// <summary>The tiles (<paramref name="tileAt"/>, of a point in design metres) a road's line comes within <paramref name="margin"/> m of (its records' reach).</summary>
    public static IEnumerable<TileId> TilesOf(DesignRoad road, Func<double, double, TileId> tileAt, double margin)
    {
        var tiles = new HashSet<TileId>();
        var p = road.Points;
        for (int i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], i + 1 < p.Count ? p[i + 1] : p[i]);
            double len = DesignValidator.Dist(a, b);
            int steps = Math.Max(1, (int)Math.Ceiling(len / 25));
            for (int s = 0; s <= steps; s++)
            {
                double e = a.E + (b.E - a.E) * s / steps, n = a.N + (b.N - a.N) * s / steps;
                for (int de = -1; de <= 1; de++)
                    for (int dn = -1; dn <= 1; dn++)
                        tiles.Add(tileAt(e + de * margin, n + dn * margin));
            }
        }
        return tiles;
    }

    private static (double, double, double, double) Box(List<DesignPoint> p) =>
        (p.Min(x => x.E), p.Min(x => x.N), p.Max(x => x.E), p.Max(x => x.N));

    /// <summary>The least distance between two polylines (m).</summary>
    public static double Distance(IReadOnlyList<DesignPoint> a, IReadOnlyList<DesignPoint> b)
    {
        if (a.Count == 1 || b.Count == 1)
            return a.Count == 1 ? PointDistance(a[0], b) : PointDistance(b[0], a);
        double best = double.MaxValue;
        for (int i = 0; i + 1 < a.Count; i++)
            for (int k = 0; k + 1 < b.Count; k++)
                best = Math.Min(best, SegmentDistance(a[i], a[i + 1], b[k], b[k + 1]));
        return best;
    }

    private static double PointDistance(DesignPoint p, IReadOnlyList<DesignPoint> line)
    {
        if (line.Count == 1) return DesignValidator.Dist(p, line[0]);
        double best = double.MaxValue;
        for (int i = 0; i + 1 < line.Count; i++) best = Math.Min(best, PointSegment(p, line[i], line[i + 1]));
        return best;
    }

    private static double BoxDistance(IReadOnlyList<DesignPoint> line, double e0, double n0, double e1, double n1)
    {
        double best = double.MaxValue;
        for (int i = 0; i < line.Count; i++)
        {
            var (a, b) = (line[i], i + 1 < line.Count ? line[i + 1] : line[i]);
            double len = DesignValidator.Dist(a, b);
            int steps = Math.Max(1, (int)Math.Ceiling(len / 5));
            for (int s = 0; s <= steps; s++)
            {
                double e = a.E + (b.E - a.E) * s / steps, n = a.N + (b.N - a.N) * s / steps;
                double de = Math.Max(0, Math.Max(e0 - e, e - e1)), dn = Math.Max(0, Math.Max(n0 - n, n - n1));
                best = Math.Min(best, Math.Sqrt(de * de + dn * dn));
                if (best == 0) return 0;
            }
        }
        return best;
    }

    private static double PointSegment(DesignPoint p, DesignPoint a, DesignPoint b)
    {
        double dx = b.E - a.E, dy = b.N - a.N, l2 = dx * dx + dy * dy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((p.E - a.E) * dx + (p.N - a.N) * dy) / l2, 0, 1);
        double x = a.E + dx * t - p.E, y = a.N + dy * t - p.N;
        return Math.Sqrt(x * x + y * y);
    }

    private static double SegmentDistance(DesignPoint a, DesignPoint b, DesignPoint c, DesignPoint d)
    {
        static double Cross(DesignPoint o, DesignPoint p, DesignPoint q) => (p.E - o.E) * (q.N - o.N) - (p.N - o.N) * (q.E - o.E);
        double d1 = Cross(c, d, a), d2 = Cross(c, d, b), d3 = Cross(a, b, c), d4 = Cross(a, b, d);
        if (d1 * d2 < 0 && d3 * d4 < 0) return 0;   // they cross
        return Math.Min(Math.Min(PointSegment(a, c, d), PointSegment(b, c, d)), Math.Min(PointSegment(c, a, b), PointSegment(d, a, b)));
    }
}
