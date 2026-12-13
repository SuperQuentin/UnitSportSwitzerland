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

    /// <summary>
    /// A berth: the keel under the steamer's centre of mass (LV95), its bow's heading (degrees from grid north) and the still
    /// level; <paramref name="Side"/> the side its pier is on (0 port, 1 starboard; -1 none: open water, or planned and not built).
    /// </summary>
    public readonly record struct Berth(double E, double N, double Heading, double Level, string Source, int Side = -1)
    {
        /// <summary>
        /// Where the route comes to this berth and leaves it (#379): off it on the side away from its pier by
        /// <see cref="Standoff"/> and <see cref="Overrun"/> ahead, so the paddle box, 3.7 m wider than the hull, comes in
        /// clear of the pier head (on the berth's own line it ran into the head's end 20 m short, Bellevue); the lines (the
        /// mooring) pull it the last metres in sideways. The berth itself where there is no pier.
        /// </summary>
        public (double E, double N) Lane
        {
            get
            {
                if (Side < 0) return (E, N);
                double h = Heading * Math.PI / 180;
                var (fe, fn) = (Math.Sin(h), Math.Cos(h));
                var (re, rn) = (fn, -fe);                    // the bow's right
                double away = Side == 0 ? 1 : -1;            // away from the pier
                return (E + re * away * Standoff + fe * Overrun, N + rn * away * Standoff + fn * Overrun);
            }
        }
    }

    /// <summary>
    /// How far off its berth, away from the pier, the route comes in (m): the paddle box stands 3.7 m beyond the hull
    /// (<c>SteamerMeshBuilder.BoxOut</c> 7.95 against a 4.25 m half beam), and #377 plans the hull's side ~1.3 m off the head.
    /// </summary>
    public const double Standoff = 4.5;
    /// <summary>
    /// How far past its berth the route comes in (m): the paddle box lies just ahead of the head moored (0.35 m clear), so the pull
    /// in from up to <c>SteamerPilot.Berthed</c> short still keeps it clear of the head's end.
    /// </summary>
    public const double Overrun = 5;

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
        if (best?.Berth is { } lb) return new Berth(lb.E, lb.N, lb.Heading, Level(s, lb.E, lb.N), $"landing {best.Name}", lb.Side);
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
        // the route runs through each berth's lane point (off a pier, clear of its head), not the berth itself
        var lanes = berths.Select(x => x.Lane).ToArray();
        for (int i = 0; i < berths.Count; i++)
        {
            var b = berths[i] with { E = lanes[i].E, N = lanes[i].N };
            if (i > 0)
            {
                var a = berths[i - 1] with { E = lanes[i - 1].E, N = lanes[i - 1].N };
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
                    // the run in straight along the berth's line from StraightIn back: the hull lies along it before its bow
                    // reaches the pier head (a 60 m straight at Corsier left it 22 degrees across, the bow on the head's end)
                    var near = (E: b.E - ve * StraightIn[0], N: b.N - vn * StraightIn[0]);
                    bool found = false;
                    foreach (double straight in StraightIn)
                    {
                        near = (E: b.E - ve * straight, N: b.N - vn * straight);
                        // as far back as the water allows: room for the turn onto the run in (a 200 m arc needs its legs)
                        foreach (double back in SwingFrom)
                        {
                            if (back < straight + 100) continue;
                            foreach (double outBy in (ReadOnlySpan<double>)[60, 100, 150, 200, 300, 400])
                            {
                                var far = (E: b.E - ve * back + off.E * outBy, N: b.N - vn * back + off.N * outBy);
                                var leg = (E: near.E - far.E, N: near.N - far.N);
                                double len = Math.Sqrt(leg.E * leg.E + leg.N * leg.N);
                                var u = (E: leg.E / len, N: leg.N / len);
                                bool hull = LandingPlanner.Depth(s, far.E, far.N) >= Deep
                                    && LandingPlanner.Depth(s, far.E - u.E * 40, far.N - u.N * 40) >= Keel
                                    && LandingPlanner.Depth(s, far.E + u.E * 40, far.N + u.N * 40) >= Keel;
                                // the swing lies in the slow, thruster-held last stretch: its centreline floating the keel will do (Check
                                // walks the hull over the whole route after)
                                if (hull && Clear(s, far, near) && Clear(s, near, (b.E, b.N)))
                                {
                                    swing = [near];
                                    inP = far;
                                    found = true;
                                    log?.Invoke($"swing in to ({b.E:F0}, {b.N:F0}) from {back:F0} m back, {outBy:F0} m out, straight the last {straight:F0} m");
                                    break;
                                }
                            }
                            if (found) break;
                        }
                        if (found) break;
                    }
                    if (!found && log != null)
                        foreach (double back in SwingFrom)
                            foreach (double outBy in (ReadOnlySpan<double>)[60, 150, 300])
                            {
                                var far = (E: b.E - ve * back + off.E * outBy, N: b.N - vn * back + off.N * outBy);
                                log($"  no swing in to ({b.E:F0}, {b.N:F0}): from {back:F0} back {outBy:F0} out ({far.E:F0}, {far.N:F0}) depth {LandingPlanner.Depth(s, far.E, far.N):F1}, "
                                    + $"wide to near {ClearWide(s, far, near)}, near to berth {Clear(s, near, (b.E, b.N))}");
                            }
                }
                var path = Path(s, outP, inP);
                if (path is null)
                {
                    log?.Invoke($"no water path from ({outP.E:F0}, {outP.N:F0}) to ({inP.E:F0}, {inP.N:F0})");
                    return null;
                }
                // the lake leg's corners rounded (the ship cannot turn on a point: it ran wide onto the shelf at Bellevue)
                var lake = Fillet(s, [outP, .. path, inP, .. swing, (b.E, b.N)]);
                foreach (var p in Resample([(a.E, a.N), .. loop, .. lake]).Skip(1)) Add(p.E, p.N);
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
                if (Math.Abs(pts[i].E - lanes[k].E) < 0.01 && Math.Abs(pts[i].N - lanes[k].N) < 0.01) { at[k] = cum[i]; from0 = i; break; }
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
            while (j > i0 + 1 && !ClearWide(s, cells[i0], cells[j])) j--;
            kept.Add(cells[j]);
            i0 = j;
        }
        // the ends are the caller's: leave only what lies between
        return kept.Count <= 2 ? [] : kept.GetRange(1, kept.Count - 2);
    }

    /// <summary>What <see cref="Check"/> found on a route: the shallowest water under the hull and the tightest turn, and where.</summary>
    public readonly record struct RouteCheck(double LeastDepth, double DepthAt, (double E, double N) DepthWhere,
        double TightestTurn, double TurnAt, (double E, double N) TurnWhere, int ShallowSpots, int TightSpots,
        double WorstBend = 0, double BendAt = 0, int CrookedSpots = 0)
    {
        public bool Ok => ShallowSpots == 0 && TightSpots == 0 && CrookedSpots == 0;

        public override string ToString() =>
            $"least water under the hull {LeastDepth:F2} m at {DepthAt:F0} m ({DepthWhere.E:F0}, {DepthWhere.N:F0}), {ShallowSpots} spots too shallow ({Keel} m, {BerthKeel} m within 100 m of a berth); "
            + $"tightest turn {TightestTurn:F0} m radius at {TurnAt:F0} m ({TurnWhere.E:F0}, {TurnWhere.N:F0}), {TightSpots} spots too tight; "
            + $"the runs in {WorstBend:F1} degrees off straight at worst (at {BendAt:F0} m), {CrookedSpots} spots over {StraightSlack} degrees in the last {StraightCheck} m";
    }

    /// <summary>The steamer's hull for <see cref="Check"/>: half its length and half its beam at the waterline (m).</summary>
    public const double HalfLength = 37, HalfBeam = 4.25;

    /// <summary>The tightest turn it may take on the open lake (m), and over the slow, thruster-held last stretch to a berth.</summary>
    public const double LakeRadius = 150, ApproachRadius = 50, ApproachLength = 600;

    /// <summary>Water a berth's last 100 m needs under the hull (m): the draught (1.64) and 0.36; alongside, the landing's own bed (#377).</summary>
    public const double BerthKeel = 2.0;

    /// <summary>
    /// The route walked every 5 m with the steamer's hull on it (its length along the route's heading there, its beam across):
    /// water at least <see cref="Keel"/> m deep under both sides, the bow and the stern; and each turn's radius (a circle through
    /// the points 30 m either side) at least <see cref="LakeRadius"/> m, <see cref="ApproachRadius"/> m within
    /// <see cref="ApproachLength"/> m of a berth (<paramref name="berthsAt"/>: their distances along the route). Seconds, against
    /// a game run's tens of minutes: what a route must pass before a steamer sails it (#379).
    /// </summary>
    public static RouteCheck Check(IReadOnlyList<(double E, double N, double Z)> route, IReadOnlyList<double> berthsAt, IShoreSampler s)
    {
        var cum = new double[route.Count];
        for (int i = 1; i < route.Count; i++) cum[i] = cum[i - 1] + Math.Sqrt(Sq(route[i].E - route[i - 1].E) + Sq(route[i].N - route[i - 1].N));
        double total = cum[^1];
        (double E, double N) At(double d)
        {
            d = Math.Clamp(d, 0, total);
            int i = Array.BinarySearch(cum, d);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, route.Count - 2);
            double span = cum[i + 1] - cum[i], t = span > 1e-9 ? (d - cum[i]) / span : 0;
            return (route[i].E + (route[i + 1].E - route[i].E) * t, route[i].N + (route[i + 1].N - route[i].N) * t);
        }
        double least = double.MaxValue, leastAt = 0, tight = double.MaxValue, tightAt = 0, tightMin = 1;
        (double E, double N) leastWhere = default, tightWhere = default;
        int shallow = 0, tooTight = 0;
        for (double d = 0; d <= total; d += 5)
        {
            var c = At(d);
            var f = At(d + 5);
            var b = At(d - 5);
            double hx = f.E - b.E, hy = f.N - b.N, hl = Math.Sqrt(hx * hx + hy * hy);
            if (hl < 1e-6) continue;
            hx /= hl; hy /= hl;
            double depth = double.MaxValue;
            foreach (var (a, x) in (ReadOnlySpan<(double, double)>)[(0, -HalfBeam), (0, HalfBeam), (-HalfLength, 0), (HalfLength, 0),
                (-HalfLength * 0.6, -HalfBeam), (-HalfLength * 0.6, HalfBeam), (HalfLength * 0.6, -HalfBeam), (HalfLength * 0.6, HalfBeam)])
                depth = Math.Min(depth, LandingPlanner.Depth(s, c.E + hx * a - hy * x, c.N + hy * a + hx * x));
            double toBerth = berthsAt.Select(x => Math.Abs(x - d)).DefaultIfEmpty(double.MaxValue).Min();
            double need = toBerth <= 100 ? BerthKeel : Keel;
            if (depth - need < least - Keel) (least, leastAt, leastWhere) = (depth, d, c);
            if (depth < need) shallow++;
            // the turn: a circle through the points 30 m either side
            if (d >= 30 && d <= total - 30)
            {
                var p0 = At(d - 30);
                var p2 = At(d + 30);
                double area2 = (c.E - p0.E) * (p2.N - p0.N) - (c.N - p0.N) * (p2.E - p0.E);
                double ab = Math.Sqrt(Sq(c.E - p0.E) + Sq(c.N - p0.N)), bc = Math.Sqrt(Sq(p2.E - c.E) + Sq(p2.N - c.N)), ca = Math.Sqrt(Sq(p2.E - p0.E) + Sq(p2.N - p0.N));
                double r = Math.Abs(area2) < 1e-6 ? double.MaxValue : ab * bc * ca / (2 * Math.Abs(area2));
                double nearest = berthsAt.Select(x => Math.Abs(x - d)).DefaultIfEmpty(double.MaxValue).Min();
                double min = nearest <= ApproachLength ? ApproachRadius : LakeRadius;
                if (r < min)
                {
                    tooTight++;
                    // the worst offender against its own rule
                    if (r / min < tight / tightMin) (tight, tightAt, tightWhere, tightMin) = (r, d, c, min);
                }
                else if (tooTight == 0 && r < tight) (tight, tightAt, tightWhere, tightMin) = (r, d, c, min);
            }
        }
        // the run in to each berth (not the first: the route starts there) straight over its last StraightCheck m
        int crooked = 0;
        double worstBend = 0, bendAt = 0;
        for (int k = 1; k < berthsAt.Count; k++)
        {
            double end = berthsAt[k];
            var e0 = At(end - 10);
            var e1 = At(end);
            double ha = Math.Atan2(e1.E - e0.E, e1.N - e0.N);
            for (double d = end - StraightCheck; d < end - 10; d += 5)
            {
                var q0 = At(d);
                var q1 = At(d + 5);
                double hb = Math.Atan2(q1.E - q0.E, q1.N - q0.N), bend = Math.Abs(Math.IEEERemainder(hb - ha, 2 * Math.PI)) * 180 / Math.PI;
                if (bend > worstBend) (worstBend, bendAt) = (bend, d);
                if (bend > StraightSlack) crooked++;
            }
        }
        return new RouteCheck(least, leastAt, leastWhere, tight, tightAt, tightWhere, shallow, tooTight, worstBend, bendAt, crooked);
    }

    /// <summary>How far each side of a lake leg the water must still float the hull (m): the ship runs wide on a turn.</summary>
    public const double Beam = 35;

    /// <summary><see cref="Clear"/> on the leg and on its two parallels <see cref="Beam"/> m either side.</summary>
    public static bool ClearWide(IShoreSampler s, (double E, double N) a, (double E, double N) b)
    {
        double dx = b.E - a.E, dy = b.N - a.N, len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return Clear(s, a, b);
        double ox = -dy / len * Beam, oy = dx / len * Beam;
        return Clear(s, a, b) && Clear(s, (a.E + ox, a.N + oy), (b.E + ox, b.N + oy)) && Clear(s, (a.E - ox, a.N - oy), (b.E - ox, b.N - oy));
    }

    /// <summary>How far back along the berth the swing in may start (m, the farthest whose water allows), and the radius a corner is rounded to (m).</summary>
    public static readonly double[] SwingFrom = [450, 350, 250];

    /// <summary>
    /// How far back from a berth's lane point the run in is straight along the berth's line (m), the first the water allows: the
    /// bow (<see cref="HalfLength"/> ahead) reaches the pier head's aft end (~14 m short of the berth) ~50 m out, and the hull needs
    /// room to settle on the line after the swing's arc (each arc takes at most half a leg).
    /// </summary>
    public static readonly double[] StraightIn = [150, 120, 90];

    /// <summary>The run in's last metres to a berth that must be straight (m), and how far off straight they may turn (degrees).</summary>
    public const double StraightCheck = 70, StraightSlack = 3;
    public const double TurnRadius = 200;

    /// <summary>
    /// A polyline's corners rounded into arcs of <see cref="TurnRadius"/> m (or the largest that fits half of each leg), each
    /// arc kept only where the water floats the hull along it; its ends kept. The steamer turns in ~400 m flat out: a corner it
    /// cannot take it runs wide, onto the shelf.
    /// </summary>
    public static List<(double E, double N)> Fillet(IShoreSampler s, List<(double E, double N)> pts)
    {
        // drop points closer than 1 m (a corner needs two legs)
        var p = new List<(double E, double N)>();
        foreach (var q in pts) if (p.Count == 0 || Math.Abs(p[^1].E - q.E) + Math.Abs(p[^1].N - q.N) > 1) p.Add(q);
        if (p.Count < 3) return p;
        var result = new List<(double E, double N)> { p[0] };
        var start = p[0];   // where the current leg begins (the last arc's end)
        for (int i = 1; i + 1 < p.Count; i++)
        {
            var b = p[i];
            var c = p[i + 1];
            double ux = b.E - start.E, uy = b.N - start.N, l1 = Math.Sqrt(ux * ux + uy * uy);
            double vx = c.E - b.E, vy = c.N - b.N, l2 = Math.Sqrt(vx * vx + vy * vy);
            if (l1 < 1e-6 || l2 < 1e-6) { result.Add(b); start = b; continue; }
            ux /= l1; uy /= l1; vx /= l2; vy /= l2;
            double turn = Math.Acos(Math.Clamp(ux * vx + uy * vy, -1, 1));
            if (turn < 0.05) { result.Add(b); start = b; continue; }
            // the tangent distance for the radius, at most half of each leg
            double t = Math.Min(TurnRadius * Math.Tan(turn / 2), Math.Min(l1, l2) * 0.5);
            double r = t / Math.Tan(turn / 2);
            var t1 = (E: b.E - ux * t, N: b.N - uy * t);
            var t2 = (E: b.E + vx * t, N: b.N + vy * t);
            // the arc's centre: from t1 along the normal towards the turn
            double cross = ux * vy - uy * vx;
            var n = cross > 0 ? (E: -uy, N: ux) : (E: uy, N: -ux);
            var centre = (E: t1.E + n.E * r, N: t1.N + n.N * r);
            var arc = new List<(double E, double N)> { t1 };
            int steps = Math.Max(2, (int)Math.Ceiling(turn / 0.1));
            double a0 = Math.Atan2(t1.N - centre.N, t1.E - centre.E), a1 = Math.Atan2(t2.N - centre.N, t2.E - centre.E);
            double da = a1 - a0;
            while (da > Math.PI) da -= 2 * Math.PI;
            while (da < -Math.PI) da += 2 * Math.PI;
            for (int k = 1; k < steps; k++) arc.Add((centre.E + r * Math.Cos(a0 + da * k / steps), centre.N + r * Math.Sin(a0 + da * k / steps)));
            arc.Add(t2);
            bool ok = Clear(s, result[^1], arc[0]);
            for (int k = 0; k + 1 < arc.Count && ok; k++) ok = Clear(s, arc[k], arc[k + 1]);
            if (ok) { result.AddRange(arc); start = t2; }
            else { result.Add(b); start = b; }
        }
        result.Add(p[^1]);
        return result;
    }

    /// <summary>
    /// A polyline's corners rounded by two passes of Chaikin's cutting (each corner replaced by points a quarter and three quarters
    /// along its legs), its ends kept; a pass whose new legs are not <see cref="Clear"/> is dropped.
    /// </summary>
    public static List<(double E, double N)> Smooth(IShoreSampler s, List<(double E, double N)> pts)
    {
        var cur = pts;
        for (int pass = 0; pass < 2 && cur.Count > 2; pass++)
        {
            var next = new List<(double E, double N)> { cur[0] };
            for (int i = 0; i + 1 < cur.Count; i++)
            {
                var (ae, an) = cur[i];
                var (be, bn) = cur[i + 1];
                if (i > 0) next.Add((ae * 0.75 + be * 0.25, an * 0.75 + bn * 0.25));
                if (i + 2 < cur.Count) next.Add((ae * 0.25 + be * 0.75, an * 0.25 + bn * 0.75));
            }
            next.Add(cur[^1]);
            bool ok = true;
            for (int i = 0; i + 1 < next.Count && ok; i++) ok = Clear(s, next[i], next[i + 1]);
            if (!ok) break;
            cur = next;
        }
        return cur;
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
