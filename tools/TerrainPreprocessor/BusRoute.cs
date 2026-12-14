namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A bus line's path along our roads (#2064), pure plan geometry in LV95 metres (the build's notation; the stage turns the
/// result into Earth positions): an OSM <c>route=bus</c> relation's ways chained in order (<see cref="Chain"/>), that
/// polyline moved onto the swissTLM3D road lines the game draws (<see cref="OntoRoads"/>, the overlay's matching rule:
/// within half the road's width plus a margin, near parallel), and the GTFS stops placed along it in their order
/// (<see cref="PlaceStops"/>) with the side of the road they are on.
/// </summary>
public static class BusRoute
{
    /// <summary>
    /// A line to map onto: plan points, their heights (LHN95, the TLM's surveyed Z), half its width, and the way it may be
    /// run (#2070, a tram track: +1 along its drawing only, -1 against it, 0 either way, a road).
    /// </summary>
    public sealed record RoadLine(double[] E, double[] N, double[] Z, double HalfWidth, int Way = 0);

    /// <summary>A line moved <paramref name="right"/> metres to the right of its drawing (a double track's own track), each vertex along its mitred normal.</summary>
    public static (double[] E, double[] N) Shift(double[] e, double[] n, double right)
    {
        int c = e.Length;
        var se = new double[c];
        var sn = new double[c];
        for (int i = 0; i < c; i++)
        {
            // the normals of the segments before and after, averaged
            double rx = 0, ry = 0;
            int count = 0;
            foreach (int k in (ReadOnlySpan<int>)[i - 1, i])
            {
                if (k < 0 || k + 1 >= c) continue;
                double dx = e[k + 1] - e[k], dy = n[k + 1] - n[k], l = Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-9) continue;
                rx += dy / l;
                ry += -dx / l;
                count++;
            }
            double len = Math.Sqrt(rx * rx + ry * ry);
            if (len < 1e-9) { se[i] = e[i]; sn[i] = n[i]; continue; }
            // a mitre at a corner: the sum of two unit normals is 2 cos(half the turn) long, the offset 1 / cos(half the turn), at most twice
            double scale = count == 2 ? Math.Min(2.0, 2.0 / len) : 1.0;
            se[i] = e[i] + rx / len * right * scale;
            sn[i] = n[i] + ry / len * right * scale;
        }
        return (se, sn);
    }

    /// <summary>A point of the mapped route: plan, height (NaN where it took no road), whether it lies on a road line.</summary>
    public readonly record struct Point(double E, double N, double Z, bool OnRoad, bool Bridged = false)
    {
        public Terrain.Format.TransitMatch Match => Bridged ? Terrain.Format.TransitMatch.Bridged : OnRoad ? Terrain.Format.TransitMatch.Matched : Terrain.Format.TransitMatch.OffRoad;
    }

    /// <summary>Metres between the stations the OSM path is resampled at before it is moved onto the roads.</summary>
    public const double StepM = 5.0;

    /// <summary>A station takes a road line within half its width plus this (m).</summary>
    public const double ToleranceM = 6.0;

    /// <summary>... running within this angle of the path (degrees, either way round).</summary>
    public const double MaxAngleDeg = 35.0;

    /// <summary>A stop is on the route where the route passes within this of its platform (m).</summary>
    public const double StopReachM = 40.0;

    /// <summary>
    /// The node ids of a route's ways in driving order (<paramref name="ways"/> in the relation's order, each its node ids):
    /// each way turned to start where the one before ends; a closed way (a roundabout) entered where the path reaches it
    /// and left at the next way's end; a gap (a way missing from the extract) bridged to the nearer end by
    /// <paramref name="position"/>. The joint nodes once only.
    /// </summary>
    public static List<long> Chain(IReadOnlyList<long[]> ways, Func<long, (double E, double N)?> position) => Chain(ways, position, null);

    /// <summary>As <see cref="Chain(IReadOnlyList{long[]}, Func{long, ValueTuple{double, double}?})"/>; <paramref name="gaps"/> gets each joint node id the path jumps from across a gap.</summary>
    public static List<long> Chain(IReadOnlyList<long[]> ways, Func<long, (double E, double N)?> position, HashSet<long>? gaps)
    {
        var path = new List<long>();
        double Dist(long a, long b) => position(a) is { } p && position(b) is { } q ? Math.Sqrt((p.E - q.E) * (p.E - q.E) + (p.N - q.N) * (p.N - q.N)) : double.MaxValue;
        for (int w = 0; w < ways.Count; w++)
        {
            var refs = ways[w];
            if (refs.Length < 2) continue;
            bool closed = refs[0] == refs[^1];
            long[]? next = w + 1 < ways.Count ? ways[w + 1] : null;
            if (path.Count == 0)
            {
                // the first way: turned so that its end meets the second
                if (next is { Length: >= 2 } && !closed && (refs[0] == next[0] || refs[0] == next[^1]) && refs[^1] != next[0] && refs[^1] != next[^1])
                    path.AddRange(refs.Reverse());
                else path.AddRange(refs);
                continue;
            }
            long last = path[^1];
            if (closed)
            {
                // round the ring from where the path is to the node the next way leaves from (all the way round without one)
                int at = Array.IndexOf(refs, last);
                if (at < 0) { path.AddRange(refs); continue; }
                int n = refs.Length - 1;
                var exits = next is { Length: >= 2 } ? new HashSet<long> { next[0], next[^1] } : new HashSet<long>();
                for (int k = 1; k <= n; k++)
                {
                    long id = refs[(at + k) % n];
                    path.Add(id);
                    if (exits.Contains(id)) break;
                }
                continue;
            }
            if (refs[0] == last) path.AddRange(refs.Skip(1));
            else if (refs[^1] == last) path.AddRange(refs.Reverse().Skip(1));
            else
            {
                gaps?.Add(last);
                if (Dist(last, refs[0]) <= Dist(last, refs[^1])) path.AddRange(refs);
                else path.AddRange(refs.Reverse());
            }
        }
        // a node twice in a row (a way that ends where it starts the next) once
        for (int i = path.Count - 1; i > 0; i--) if (path[i] == path[i - 1]) path.RemoveAt(i);
        return path;
    }

    /// <summary>Cumulative plan distance at each point.</summary>
    public static double[] Cumulative(IReadOnlyList<double> e, IReadOnlyList<double> n)
    {
        var c = new double[e.Count];
        for (int i = 1; i < e.Count; i++) c[i] = c[i - 1] + Math.Sqrt((e[i] - e[i - 1]) * (e[i] - e[i - 1]) + (n[i] - n[i - 1]) * (n[i] - n[i - 1]));
        return c;
    }

    /// <summary>
    /// The path (plan points in driving order) resampled every <see cref="StepM"/> and each station moved onto the nearest
    /// road line within half its width plus <see cref="ToleranceM"/> running within <see cref="MaxAngleDeg"/> of the path
    /// there, at that line's height; a station with none stays where it is, its height NaN (the caller takes the ground).
    /// </summary>
    public static List<Point> OntoRoads(IReadOnlyList<double> e, IReadOnlyList<double> n, IReadOnlyList<RoadLine> roads, IReadOnlyList<bool>? bridged = null)
    {
        var grid = new Dictionary<(long, long), List<(int Line, int Seg)>>();
        const double cell = 50;
        for (int l = 0; l < roads.Count; l++)
        {
            var r = roads[l];
            for (int i = 0; i + 1 < r.E.Length; i++)
            {
                double pad = r.HalfWidth + ToleranceM;
                long x0 = (long)Math.Floor((Math.Min(r.E[i], r.E[i + 1]) - pad) / cell), x1 = (long)Math.Floor((Math.Max(r.E[i], r.E[i + 1]) + pad) / cell);
                long y0 = (long)Math.Floor((Math.Min(r.N[i], r.N[i + 1]) - pad) / cell), y1 = (long)Math.Floor((Math.Max(r.N[i], r.N[i + 1]) + pad) / cell);
                for (long x = x0; x <= x1; x++)
                    for (long y = y0; y <= y1; y++)
                    {
                        if (!grid.TryGetValue((x, y), out var list)) grid[(x, y)] = list = new();
                        list.Add((l, i));
                    }
            }
        }
        var cum = Cumulative(e, n);
        double length = cum.Length == 0 ? 0 : cum[^1];
        double cosMax = Math.Cos(MaxAngleDeg * Math.PI / 180);
        var result = new List<Point>();
        int count = Math.Max(1, (int)Math.Ceiling(length / StepM));
        int seg = 0;
        for (int k = 0; k <= count; k++)
        {
            double s = Math.Min(length, k * StepM);
            while (seg + 2 < cum.Length && cum[seg + 1] < s) seg++;
            if (e.Count < 2) break;
            double span = cum[seg + 1] - cum[seg];
            double t = span > 1e-9 ? (s - cum[seg]) / span : 0;
            double pe = e[seg] + (e[seg + 1] - e[seg]) * t, pn = n[seg] + (n[seg + 1] - n[seg]) * t;
            double te = span > 1e-9 ? (e[seg + 1] - e[seg]) / span : 0, tn = span > 1e-9 ? (n[seg + 1] - n[seg]) / span : 0;
            // a station on a gap's straight jump is a guess, wherever it lands
            bool jump = bridged is not null && seg < bridged.Count && bridged[seg];
            Point best = new(pe, pn, double.NaN, false, jump);
            double bestD = double.MaxValue;
            if (grid.TryGetValue(((long)Math.Floor(pe / cell), (long)Math.Floor(pn / cell)), out var near))
                foreach (var (l, i) in near)
                {
                    var r = roads[l];
                    double ax = r.E[i], ay = r.N[i], bx = r.E[i + 1] - ax, by = r.N[i + 1] - ay, l2 = bx * bx + by * by;
                    if (l2 < 1e-9) continue;
                    double len = Math.Sqrt(l2);
                    double cos = (bx * te + by * tn) / len;
                    // a directed line (a tram track) only the way it is run
                    if (r.Way == 0 ? Math.Abs(cos) < cosMax : cos * r.Way < cosMax) continue;
                    double u = Math.Clamp(((pe - ax) * bx + (pn - ay) * by) / l2, 0, 1);
                    double qx = ax + bx * u, qy = ay + by * u, d = Math.Sqrt((qx - pe) * (qx - pe) + (qy - pn) * (qy - pn));
                    if (d > r.HalfWidth + ToleranceM || d >= bestD) continue;
                    bestD = d;
                    best = new Point(qx, qy, r.Z[i] + (r.Z[i + 1] - r.Z[i]) * u, true, jump);
                }
            // two stations on one spot (the path's end, a projection onto a line's end) once
            if (result.Count > 0 && Math.Abs(result[^1].E - best.E) < 0.5 && Math.Abs(result[^1].N - best.N) < 0.5) continue;
            result.Add(best);
        }
        return result;
    }

    /// <summary>A stop on the route: how far along it the stop is (m), how far its platform lies from it, and on which side (+1 right).</summary>
    public readonly record struct Placed(double DistanceM, double OffsetM, int Side);

    /// <summary>A pass of the route by a stop is its own when it comes within this of the nearest pass (m): out and back along one street.</summary>
    public const double PassSlackM = 8.0;

    /// <summary>
    /// The stops (their platforms, in the order they are served) along the route: each at the route's nearest point to its
    /// platform on the first pass within <see cref="StopReachM"/> after the stop before that comes within
    /// <see cref="PassSlackM"/> of the nearest (a route may pass a place twice: a terminal loop, out and back along a street); null for a stop the route never comes near. Side: +1 when the platform lies right of the route
    /// (the usual), -1 left; +1 for a platform within a metre of it (a stop position mapped on the road).
    /// </summary>
    public static List<Placed?> PlaceStops(IReadOnlyList<double> e, IReadOnlyList<double> n, IReadOnlyList<(double E, double N)> stops)
    {
        var cum = Cumulative(e, n);
        var result = new List<Placed?>();
        double from = 0;
        foreach (var (se, sn) in stops)
        {
            // the passes: runs of segments within reach, past `from`, each its nearest point; the first nearly as near as the nearest
            var passes = new List<Placed>();
            Placed? found = null;
            bool inPass = false;
            double bestD = double.MaxValue;
            for (int i = 0; i + 1 < e.Count; i++)
            {
                if (cum[i + 1] < from) continue;
                double ax = e[i], ay = n[i], bx = e[i + 1] - ax, by = n[i + 1] - ay, l2 = bx * bx + by * by;
                if (l2 < 1e-12) continue;
                double u = Math.Clamp(((se - ax) * bx + (sn - ay) * by) / l2, 0, 1);
                double along = cum[i] + (cum[i + 1] - cum[i]) * u;
                if (along < from)
                {
                    u = (from - cum[i]) / (cum[i + 1] - cum[i]);
                    along = from;
                }
                double qx = ax + bx * u, qy = ay + by * u, d = Math.Sqrt((qx - se) * (qx - se) + (qy - sn) * (qy - sn));
                if (d <= StopReachM)
                {
                    inPass = true;
                    if (d < bestD)
                    {
                        bestD = d;
                        double len = Math.Sqrt(l2), rx = by / len, ry = -bx / len;   // the right of the way along (bx, by)
                        double side = (se - qx) * rx + (sn - qy) * ry;
                        found = new Placed(along, d, d < 1.0 || side >= 0 ? 1 : -1);
                    }
                }
                else if (inPass)
                {
                    passes.Add(found!.Value);
                    (inPass, found, bestD) = (false, null, double.MaxValue);
                }
            }
            if (found is { } open) passes.Add(open);
            found = null;
            if (passes.Count > 0)
            {
                double nearest = passes.Min(q => q.OffsetM);
                found = passes.First(q => q.OffsetM <= nearest + PassSlackM);
            }
            result.Add(found);
            if (found is { } f) from = f.DistanceM;
        }
        return result;
    }

    /// <summary>
    /// The route's stretches by how they were found (<paramref name="cum"/> the points' distances): a segment takes the worse
    /// of its two ends (off road over bridged over matched), runs of one kind merged.
    /// </summary>
    public static List<Terrain.Format.TransitRouteSpan> Spans(IReadOnlyList<Point> route, IReadOnlyList<double> cum)
    {
        var spans = new List<Terrain.Format.TransitRouteSpan>();
        for (int i = 0; i + 1 < route.Count; i++)
        {
            var m = (Terrain.Format.TransitMatch)Math.Max((int)route[i].Match, (int)route[i + 1].Match);
            if (spans.Count > 0 && spans[^1].Match == m) spans[^1] = spans[^1] with { ToM = cum[i + 1] };
            else spans.Add(new Terrain.Format.TransitRouteSpan(cum[i], cum[i + 1], m));
        }
        return spans;
    }

    /// <summary>
    /// How well a path fits a stop sequence (lower is better): the mean distance from each stop's platform to the path,
    /// a stop the path passes only behind the one before counted at <see cref="StopReachM"/> * 4.
    /// </summary>
    public static double Fit(IReadOnlyList<double> e, IReadOnlyList<double> n, IReadOnlyList<(double E, double N)> stops)
    {
        if (stops.Count == 0 || e.Count < 2) return double.MaxValue;
        var placed = PlaceStops(e, n, stops);
        return placed.Sum(p => p is { } q ? q.OffsetM : StopReachM * 4) / stops.Count;
    }

    /// <summary>
    /// The route cut to run from its first stop to its last (<paramref name="from"/>, <paramref name="to"/> along it), the
    /// ends interpolated; heights straight between the points that have one.
    /// </summary>
    public static List<Point> Cut(IReadOnlyList<Point> route, double from, double to)
    {
        var e = route.Select(p => p.E).ToList();
        var n = route.Select(p => p.N).ToList();
        var cum = Cumulative(e, n);
        Point At(double s)
        {
            int i = 0;
            while (i + 2 < cum.Length && cum[i + 1] < s) i++;
            double span = cum[i + 1] - cum[i], t = span > 1e-9 ? Math.Clamp((s - cum[i]) / span, 0, 1) : 0;
            var a = route[i];
            var b = route[i + 1];
            double z = double.IsNaN(a.Z) ? b.Z : double.IsNaN(b.Z) ? a.Z : a.Z + (b.Z - a.Z) * t;
            var near = t < 0.5 ? a : b;
            return new Point(a.E + (b.E - a.E) * t, a.N + (b.N - a.N) * t, z, near.OnRoad, near.Bridged);
        }
        var cut = new List<Point> { At(from) };
        for (int i = 0; i < route.Count; i++)
            if (cum[i] > from + 0.01 && cum[i] < to - 0.01) cut.Add(route[i]);
        cut.Add(At(to));
        return cut;
    }
}
