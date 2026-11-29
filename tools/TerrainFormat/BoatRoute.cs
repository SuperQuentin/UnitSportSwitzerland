namespace UnitSport.Terrain.Format;

/// <summary>
/// A boat line's route over a lake (#379): from berth to berth through water deep enough for the CGN steamer, kept off the
/// shore. Pure (an <see cref="IShoreSampler"/> for the bed and the still water, LV95 metres), so the transit step plans it
/// over the built tiles and the unit tests over a made-up lake.
///
/// <para>
/// A stop's berth is the landing's (<c>landings.json</c>, #377) when one lies within <see cref="LandingReach"/> of the GTFS
/// stop; else one planned the same way (<see cref="LandingPlanner.PlanLanding"/>: a French landing, which swissTLM3D does not
/// list); else the nearest water deep enough for the hull. A boat comes alongside bow along the berth's heading (as the
/// landing is planned: its pier head aft of the paddle boxes) and leaves ahead, turning round offshore out of a terminus. Between two
/// berths the path is an A* over a grid of <see cref="Cell"/> m cells of water at least <see cref="Deep"/> m deep, shallower
/// water costing more, then pulled straight where the water allows (<see cref="Keel"/> m all along) and resampled.
/// </para>
/// </summary>
public static class BoatRoute
{
    /// <summary>A landing within this of a GTFS stop is its berth (m).</summary>
    public const double LandingReach = 400;
    /// <summary>The grid's cell (m), and how far round the two berths it reaches.</summary>
    public const double Cell = 25, Margin = 1500;
    /// <summary>Water a path's cells need (m), and what a straightened leg needs all along it (the steamer's 1.64 m draught and 0.6 m).</summary>
    public const double Deep = 4.0, Keel = 2.3;
    /// <summary>The run straight in to a berth and straight out of it, along the berth (m).</summary>
    public const double Approach = 160;
    /// <summary>Points along the route at most this far apart (m).</summary>
    public const double Step = 20;

    /// <summary>A berth: the keel under the steamer's centre of mass (LV95), its bow's heading (degrees from grid north) and the still level.</summary>
    public readonly record struct Berth(double E, double N, double Heading, double Level, string Source);

    /// <summary>
    /// The berth of a stop named <paramref name="name"/> at (<paramref name="e"/>, <paramref name="n"/>): the nearest landing's
    /// within reach, else one planned there, else the nearest deep water heading along the shore; null on dry land far from water.
    /// </summary>
    public static Berth? BerthFor(string name, double e, double n, IReadOnlyList<Landing> landings, IShoreSampler s)
    {
        Landing? best = null;
        double bestD = LandingReach;
        foreach (var l in landings)
        {
            if (l.Berth is not { Fits: true } b) continue;
            double d = Math.Sqrt((b.E - e) * (b.E - e) + (b.N - n) * (b.N - n));
            if (d < bestD) (best, bestD) = (l, d);
        }
        if (best?.Berth is { } lb) return new Berth(lb.E, lb.N, lb.Heading, Level(s, lb.E, lb.N), $"landing {best.Name}");
        if (LandingPlanner.PlanLanding(name, e, n, s) is { Berth: { Fits: true } pb })
            return new Berth(pb.E, pb.N, pb.Heading, Level(s, pb.E, pb.N), "planned");
        // the nearest water deep enough, lying along the shore
        for (double r = 0; r <= LandingReach; r += 5)
        {
            int around = r == 0 ? 1 : Math.Max(8, (int)(2 * Math.PI * r / 5));
            for (int k = 0; k < around; k++)
            {
                double a = 2 * Math.PI * k / around, pe = e + Math.Cos(a) * r, pn = n + Math.Sin(a) * r;
                if (LandingPlanner.Depth(s, pe, pn) < Keel + 0.5) continue;
                var off = LandingPlanner.Offshore(s, pe, pn, 200);
                double heading = off is { } o ? Deg(Math.Atan2(o.N, -o.E)) : 0;   // along the shore: the offshore way turned a quarter
                return new Berth(pe, pn, heading, Level(s, pe, pn), "open water");
            }
        }
        return null;
    }

    /// <summary>
    /// The route through the berths in order (LV95 with the still level as Z), and each berth's distance along it. Null when
    /// two berths have no water path between them within the grid.
    /// </summary>
    public static (List<(double E, double N, double Z)> Points, List<double> At)? Plan(IReadOnlyList<Berth> berths, IShoreSampler s, Action<string>? log = null)
    {
        var pts = new List<(double E, double N, double Z)>();
        var at = new List<double>();
        double level = berths.Select(b => b.Level).FirstOrDefault(l => !double.IsNaN(l));
        void Add(double e, double n)
        {
            double z = Level(s, e, n);
            if (!double.IsNaN(z)) level = z;
            if (pts.Count > 0 && Math.Abs(pts[^1].E - e) < 0.01 && Math.Abs(pts[^1].N - n) < 0.01) return;
            pts.Add((e, n, level));
        }
        // the way each berth is come to: always bow along its heading. A landing's berth is planned so (#377: the pier head
        // aft of the paddle boxes, the port gangway at it); come in the other way round, the paddle box ran into the head
        // leaving ahead (Corsier, #379). The lake path finds its way round to the run in, and out of a terminus the route
        // turns round offshore.
        var dirs = new (double E, double N)[berths.Count];
        for (int i = 0; i < berths.Count; i++)
        {
            double h = berths[i].Heading * Math.PI / 180;
            dirs[i] = (Math.Sin(h), Math.Cos(h));
        }
        for (int i = 0; i < berths.Count; i++)
        {
            var b = berths[i];
            if (i > 0)
            {
                var a = berths[i - 1];
                var (ue, un) = dirs[i - 1];
                var (ve, vn) = dirs[i];
                // out of the last berth ahead, then across, then in along this one
                var outP = Clear(s, a.E + ue * Approach, a.N + un * Approach, a.E, a.N);
                // leaving its first landing pointing away from where it goes: round in a half circle first
                var loop = new List<(double E, double N)>();
                if (i == 1 && (berths[1].E - a.E) * ue + (berths[1].N - a.N) * un < 0 && TurnRound(s, outP, (ue, un)) is { } turn)
                {
                    loop = turn;
                    outP = turn[^1];
                }
                var inP = Clear(s, b.E - ve * Approach, b.N - vn * Approach, b.E, b.N);
                // come in at an angle from the deeper water, as a steamer does (straight along the shore it ran onto the
                // shelf at Bellevue): from out on the lake side, then a point just off the berth's line
                var swing = new List<(double E, double N)>();
                if (Offshore(s, b, (ve, vn)) is { } off)
                {
                    // the swing in starts where the whole hull floats (the open lake's depth there, its ends included), as near the
                    // berth's line as that is; a start chosen for the keel's depth alone left the 78 m hull's ends on the shelf
                    var near = (E: b.E - ve * 60 + off.E * 6, N: b.N - vn * 60 + off.N * 6);
                    foreach (double outBy in (ReadOnlySpan<double>)[60, 100, 150, 200])
                    {
                        var far = (E: b.E - ve * (Approach + 10) + off.E * outBy, N: b.N - vn * (Approach + 10) + off.N * outBy);
                        var leg = (E: near.E - far.E, N: near.N - far.N);
                        double len = Math.Sqrt(leg.E * leg.E + leg.N * leg.N);
                        var u = (E: leg.E / len, N: leg.N / len);
                        bool hull = LandingPlanner.Depth(s, far.E, far.N) >= Deep
                            && LandingPlanner.Depth(s, far.E - u.E * 40, far.N - u.N * 40) >= Keel
                            && LandingPlanner.Depth(s, far.E + u.E * 40, far.N + u.N * 40) >= Keel;
                        if (hull && Clear(s, far, near) && Clear(s, near, (b.E, b.N)))
                        {
                            swing = [near];
                            inP = far;
                            log?.Invoke($"swing in to ({b.E:F0}, {b.N:F0}) from {outBy:F0} m out");
                            break;
                        }
                    }
                }
                var path = Path(s, outP, inP);
                if (path is null)
                {
                    log?.Invoke($"no water path from ({outP.E:F0}, {outP.N:F0}) to ({inP.E:F0}, {inP.N:F0})");
                    return null;
                }
                foreach (var p in Resample([(a.E, a.N), .. loop, outP, .. path, inP, .. swing, (b.E, b.N)]).Skip(1)) Add(p.E, p.N);
            }
            Add(b.E, b.N);
            at.Add(-1);
        }
        // distances along the points; each berth's is its own point's
        var cum = new List<double>(pts.Count) { 0 };
        for (int i = 1; i < pts.Count; i++) cum.Add(cum[^1] + Math.Sqrt(Sq(pts[i].E - pts[i - 1].E) + Sq(pts[i].N - pts[i - 1].N)));
        int from0 = 0;
        for (int k = 0; k < berths.Count; k++)
            for (int i = from0; i < pts.Count; i++)
                if (Math.Abs(pts[i].E - berths[k].E) < 0.01 && Math.Abs(pts[i].N - berths[k].N) < 0.01) { at[k] = cum[i]; from0 = i; break; }
        return (pts, at);
    }

    /// <summary>The turning circle's radius it tries (m): the steamer turns in 395 m flat out, tighter slow.</summary>
    public static readonly double[] TurnRadii = [160, 220, 300];

    /// <summary>
    /// A half circle from <paramref name="at"/> heading <paramref name="dir"/> round to the other way, on the deeper side, in
    /// water at least <see cref="Keel"/> deep all round (the smallest radius that fits); null when none does.
    /// </summary>
    public static List<(double E, double N)>? TurnRound(IShoreSampler s, (double E, double N) at, (double E, double N) dir)
    {
        foreach (double r in TurnRadii)
        {
            // the deeper side first
            var left = (E: -dir.N, N: dir.E);
            double dl = LandingPlanner.Depth(s, at.E + left.E * r * 1.2, at.N + left.N * r * 1.2);
            double dr = LandingPlanner.Depth(s, at.E - left.E * r * 1.2, at.N - left.N * r * 1.2);
            foreach (double sign in dl >= dr ? new[] { 1.0, -1.0 } : new[] { -1.0, 1.0 })
            {
                var n = (E: left.E * sign, N: left.N * sign);
                var c = (E: at.E + n.E * r, N: at.N + n.N * r);
                var pts = new List<(double E, double N)>();
                bool ok = true;
                const int steps = 16;
                for (int k = 1; k <= steps && ok; k++)
                {
                    double th = Math.PI * k / steps;
                    var p = (E: c.E - n.E * r * Math.Cos(th) + dir.E * r * Math.Sin(th), N: c.N - n.N * r * Math.Cos(th) + dir.N * r * Math.Sin(th));
                    ok = Clear(s, k == 1 ? at : pts[^1], p);
                    pts.Add(p);
                }
                if (ok) return pts;
            }
        }
        return null;
    }

    /// <summary>
    /// The way out to the lake from a berth lying along <paramref name="along"/>: the side across it whose water is deeper 60 m
    /// out (a unit vector); null when both sides are dry.
    /// </summary>
    private static (double E, double N)? Offshore(IShoreSampler s, Berth b, (double E, double N) along)
    {
        var left = (E: -along.N, N: along.E);
        double dl = LandingPlanner.Depth(s, b.E + left.E * 60, b.N + left.N * 60);
        double dr = LandingPlanner.Depth(s, b.E - left.E * 60, b.N - left.N * 60);
        if (Math.Max(dl, dr) < Keel) return null;
        return dl >= dr ? left : (-left.E, -left.N);
    }

    /// <summary>A point of the run in or out, pulled back towards its berth until it is in water deep enough.</summary>
    private static (double E, double N) Clear(IShoreSampler s, double e, double n, double be, double bn)
    {
        for (int k = 0; k <= 10; k++)
        {
            double t = 1 - k / 10.0, pe = be + (e - be) * t, pn = bn + (n - bn) * t;
            if (LandingPlanner.Depth(s, pe, pn) >= Keel) return (pe, pn);
        }
        return (be, bn);
    }

    /// <summary>The path between two points over the grid (their own cells always allowed), straightened; null with none.</summary>
    public static List<(double E, double N)>? Path(IShoreSampler s, (double E, double N) a, (double E, double N) b)
    {
        double minE = Math.Min(a.E, b.E) - Margin, minN = Math.Min(a.N, b.N) - Margin;
        int w = (int)Math.Ceiling((Math.Max(a.E, b.E) + Margin - minE) / Cell) + 1;
        int h = (int)Math.Ceiling((Math.Max(a.N, b.N) + Margin - minN) / Cell) + 1;
        (int X, int Y) CellOf((double E, double N) p) => ((int)Math.Round((p.E - minE) / Cell), (int)Math.Round((p.N - minN) / Cell));
        (double E, double N) Centre(int x, int y) => (minE + x * Cell, minN + y * Cell);
        var depth = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (e, n) = Centre(x, y);
                depth[y * w + x] = (float)LandingPlanner.Depth(s, e, n);
            }
        var start = CellOf(a);
        var goal = CellOf(b);
        // near either end (150 m) water that floats the hull will do: a landing's shelf is shallower than the open lake
        bool Open(int x, int y) => x >= 0 && y >= 0 && x < w && y < h
            && (depth[y * w + x] >= Deep || Math.Abs(x - start.X) + Math.Abs(y - start.Y) <= 2 || Math.Abs(x - goal.X) + Math.Abs(y - goal.Y) <= 2
                || depth[y * w + x] >= Keel && (Math.Max(Math.Abs(x - start.X), Math.Abs(y - start.Y)) <= 6 || Math.Max(Math.Abs(x - goal.X), Math.Abs(y - goal.Y)) <= 6));
        // shallower water costs more: keep to the open lake, off the shelf
        double Cost(int x, int y) => 1 + (depth[y * w + x] < 10 ? 2 : 0) + (depth[y * w + x] < 6 ? 4 : 0);

        var g = new double[w * h];
        Array.Fill(g, double.PositiveInfinity);
        var came = new int[w * h];
        var open = new PriorityQueue<int, double>();
        int si = start.Y * w + start.X, gi = goal.Y * w + goal.X;
        if (start.X < 0 || start.Y < 0 || start.X >= w || start.Y >= h) return null;
        g[si] = 0;
        came[si] = -1;
        double Hx(int x, int y) => Math.Sqrt(Sq(x - goal.X) + Sq(y - goal.Y));
        open.Enqueue(si, Hx(start.X, start.Y));
        ReadOnlySpan<(int Dx, int Dy, double L)> steps = [(1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1), (1, 1, 1.4142), (1, -1, 1.4142), (-1, 1, 1.4142), (-1, -1, 1.4142)];
        bool found = false;
        while (open.TryDequeue(out int c, out _))
        {
            if (c == gi) { found = true; break; }
            int cx = c % w, cy = c / w;
            foreach (var (dx, dy, l) in steps)
            {
                int nx = cx + dx, ny = cy + dy;
                if (!Open(nx, ny)) continue;
                int ni = ny * w + nx;
                double ng = g[c] + l * Cost(nx, ny);
                if (ng >= g[ni]) continue;
                g[ni] = ng;
                came[ni] = c;
                open.Enqueue(ni, ng + Hx(nx, ny));
            }
        }
        if (!found) return null;
        var cells = new List<(double E, double N)>();
        for (int c = gi; c != -1; c = came[c]) cells.Add(Centre(c % w, c / w));
        cells.Reverse();
        cells[0] = a;
        cells[^1] = b;
        // pull it straight: from each kept point, as far ahead as the water allows
        var kept = new List<(double E, double N)> { cells[0] };
        int i0 = 0;
        while (i0 < cells.Count - 1)
        {
            int j = cells.Count - 1;
            while (j > i0 + 1 && !Clear(s, cells[i0], cells[j])) j--;
            kept.Add(cells[j]);
            i0 = j;
        }
        // the ends are the caller's: leave only what lies between
        return kept.Count <= 2 ? [] : kept.GetRange(1, kept.Count - 2);
    }

    /// <summary>Whether water at least <see cref="Keel"/> deep runs all along the straight from <paramref name="a"/> to <paramref name="b"/> (every 10 m).</summary>
    public static bool Clear(IShoreSampler s, (double E, double N) a, (double E, double N) b)
    {
        double len = Math.Sqrt(Sq(b.E - a.E) + Sq(b.N - a.N));
        int n = Math.Max(1, (int)Math.Ceiling(len / 10));
        for (int i = 0; i <= n; i++)
        {
            double t = i / (double)n;
            if (LandingPlanner.Depth(s, a.E + (b.E - a.E) * t, a.N + (b.N - a.N) * t) < Keel) return false;
        }
        return true;
    }

    private static IEnumerable<(double E, double N)> Resample(List<(double E, double N)> pts)
    {
        yield return pts[0];
        for (int i = 1; i < pts.Count; i++)
        {
            var (ae, an) = pts[i - 1];
            var (be, bn) = pts[i];
            double len = Math.Sqrt(Sq(be - ae) + Sq(bn - an));
            int n = Math.Max(1, (int)Math.Ceiling(len / Step));
            for (int k = 1; k <= n; k++) yield return (ae + (be - ae) * k / n, an + (bn - an) * k / n);
        }
    }

    private static double Level(IShoreSampler s, double e, double n) => s.Level(e, n);

    private static double Deg(double rad) => (rad * 180 / Math.PI % 360 + 360) % 360;

    private static double Sq(double v) => v * v;
}
