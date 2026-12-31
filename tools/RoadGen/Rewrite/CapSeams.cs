namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;

/// <summary>
/// The step where a street piece meets a junction cap (#3244). A core's heights are its mouths' (<c>CorePlanner.Lift</c>): exact
/// on each mouth line, every other outline point blended from all of them. But the piece the game draws there is flat across its
/// whole width at its end's height, and that width reaches past the mouth line: the cap's outline points on the piece's end line
/// outside it took the other arms' heights, and on a sloping street a mouth's own height came from the line the junction was
/// planned on rather than the piece's. Over the street rebuild's leaves 58 % of the piece ends on a cap stood more than 1 cm off
/// it, a fifth more than 5 cm: a slot between the two through which the ground shows, read as a light stroke across the street
/// (Servette's tram street, 15-19 cm at the cap's corners).
///
/// <para>So, last, before the sidewalk corners are planned from the caps: every cap vertex on a ground-level piece's end line,
/// within its ribbon as the game draws it (<see cref="SegmentSections"/>: a transition's carriageway, else the piece's width),
/// takes the piece's height there; nothing is added, only heights move. The change spreads over the cap
/// by its own triangles (barycentric), and whatever lies on the cap (its paint, its refuges and islands) moves with it, so a
/// crosswalk or a line through the core stays on the surface. A change of more than <see cref="MaxStep"/> is left alone: that is
/// not the same surface (a piece passing over or under).</para>
///
/// <para>What stands on a cap as a point (signal poles, the signs and beacons on its refuges, tram stops) keeps the height it was
/// given before this pass and is not carried: the changes stay near the mouths and away from the poles (Geneva box: of 77 feet on a
/// cap or island, 5 moved more than 0.5 cm and none more than 3 cm, none newly more than 2 cm off its surface).</para>
/// </summary>
public static class CapSeams
{
    /// <summary>How far off its end line, along the piece, a cap vertex may be (m).</summary>
    public const float OnLine = 0.05f;
    /// <summary>How far past the piece's half width, across it, a cap vertex may be (m).</summary>
    public const float PastEdge = 0.05f;
    /// <summary>The largest change made (m); past it the cap and the piece are not one surface.</summary>
    public const float MaxStep = 0.6f;

    public sealed class Stats
    {
        public int Caps, Vertices, Ends, Paint, Areas;
        public float Worst;
        /// <summary>The overlaps' pass (#3408): caps moved onto a shared surface, their vertices moved, the largest change and the
        /// pairs left alone, over 0.6 m apart somewhere.</summary>
        public int OverCaps, OverVertices, OverPaint, OverAreas, OverLeft;
        public float OverWorst;
        /// <summary>Adds another block's numbers (blocks run in parallel).</summary>
        public void Add(Stats o)
        {
            lock (this)
            {
                Caps += o.Caps; Vertices += o.Vertices; Ends += o.Ends; Paint += o.Paint; Areas += o.Areas; Worst = Math.Max(Worst, o.Worst);
                OverCaps += o.OverCaps; OverVertices += o.OverVertices; OverPaint += o.OverPaint; OverAreas += o.OverAreas; OverLeft += o.OverLeft;
                OverWorst = Math.Max(OverWorst, o.OverWorst);
            }
        }
        public string Format() => FormattableString.Invariant(
            $"cap seams (#3244): {Vertices:N0} cap vertices put on {Ends:N0} piece ends in {Caps:N0} caps (largest change {Worst * 100:F1} cm), {Paint:N0} paint and {Areas:N0} area vertices with them; overlapping caps (#3408): {OverCaps:N0} caps on a shared surface, {OverVertices:N0} vertices moved (largest change {OverWorst * 100:F1} cm), {OverPaint:N0} paint and {OverAreas:N0} area vertices with them, {OverLeft:N0} cap pairs over {MaxStep:F1} m apart left alone");
    }

    /// <summary>Whether a piece of this class is a street for cars, whose end holds a cap where two overlap (#3408): a track's,
    /// a path's or a footway's joins the surface the caps share instead, so it never dents a road (a 2.2 m track ending inside a
    /// Major cap would pull it down 20 cm); the step left at such an end is the piece's, which this pass does not move.</summary>
    public static bool ForCars(RoadClass c) => c <= RoadClass.Lane || c == RoadClass.Link;

    /// <summary>Whether a segment's ends are a ribbon the game draws on the ground.</summary>
    public static bool Drawn(RoadSegment s) =>
        s.PointCount >= 2 && s.Width > 0 && s.Class != RoadClass.Railway && !RoadFormat.IsWatercourse(s.Class) && !RoadFormat.IsAerial(s.Class)
        && !RoadFormat.IsWall(s.Class) && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0;

    /// <summary>
    /// Closes the seams of <paramref name="caps"/> (ground-level ones) against <paramref name="segments"/>, all in one frame; a
    /// piece's ribbon is as wide as the game draws it (<see cref="SegmentSections"/>, from its transition where one covers it).
    /// </summary>
    public static void Close(IReadOnlyList<RoadSegment> segments, IReadOnlyList<RoadJunction> caps, IReadOnlyList<RoadPaint> paint,
        IReadOnlyList<RoadAreaProp> areas, IReadOnlyList<RoadTransition>? transitions = null, Stats? total = null)
    {
        var stats = new Stats();
        try
        {
            var onEnd = new Dictionary<RoadJunction, bool[]>(ReferenceEqualityComparer.Instance);
            CloseInto(segments, caps, paint, areas, transitions ?? [], stats, onEnd);
            Overlaps(caps, paint, areas, onEnd, stats);
        }
        finally { total?.Add(stats); }
    }

    private static void CloseInto(IReadOnlyList<RoadSegment> segments, IReadOnlyList<RoadJunction> caps, IReadOnlyList<RoadPaint> paint,
        IReadOnlyList<RoadAreaProp> areas, IReadOnlyList<RoadTransition> transitions, Stats stats, Dictionary<RoadJunction, bool[]> onEnd)
    {
        var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
        foreach (var t in transitions) transitionOf.TryAdd(t.Segment, t);
        // each drawn piece's two ends: point, direction outward, the ribbon's edges across it (outward's left negative), height
        var ends = new List<(float X, float Z, float Fx, float Fz, float Lo, float Hi, float Y, bool Car)>();
        foreach (var s in segments)
        {
            if (!Drawn(s)) continue;
            var p = s.Points; int n = s.PointCount;
            var sections = SegmentSections.Of(s, transitionOf.GetValueOrDefault(s));
            foreach (bool start in new[] { true, false })
            {
                int k = start ? 0 : n - 1, k2 = start ? 1 : n - 2;
                float fx = p[k * 3] - p[k2 * 3], fz = p[k * 3 + 2] - p[k2 * 3 + 2], l = MathF.Sqrt(fx * fx + fz * fz);
                if (l < 1e-4f) continue;
                // the sections' offsets are right of the drawing direction; at the start the outward direction is the other way
                float left = sections.RibbonLeft[k], right = sections.RibbonRight[k];
                var (lo, hi) = start ? (-right, -left) : (left, right);
                ends.Add((p[k * 3], p[k * 3 + 2], fx / l, fz / l, lo, hi, p[k * 3 + 1], ForCars(s.Class)));
            }
        }
        if (ends.Count == 0) return;
        // the ends in a coarse grid, so each cap looks only at those near it
        const float Cell = 8f;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < ends.Count; i++)
        {
            var key = ((int)MathF.Floor(ends[i].X / Cell), (int)MathF.Floor(ends[i].Z / Cell));
            if (!grid.TryGetValue(key, out var l)) grid[key] = l = new List<int>();
            l.Add(i);
        }
        var changed = new List<(RoadJunction Cap, float[] Delta)>();
        foreach (var cap in caps)
        {
            if (cap.Layer != 0 || cap.VertexCount < 3) continue;
            var v = cap.Vertices; int n = cap.VertexCount;
            float[]? delta = null;
            var touched = new HashSet<int>();
            // the vertices on an end line, changed or not: the correction is pinned there and blended in between (#3244)
            var anchored = new bool[n];
            // of them, those on a street for cars: they hold the cap in the overlaps' pass, a track's or path's do not
            var held = new bool[n];
            onEnd[cap] = held;
            for (int i = 0; i < n; i++)
            {
                float x = v[i * 3], z = v[i * 3 + 2];
                // the end whose line the vertex lies on, nearest along; a corner between two arms takes the nearer line
                float best = OnLine, target = 0; int which = -1;
                int cx = (int)MathF.Floor(x / Cell), cz = (int)MathF.Floor(z / Cell);
                int reach = 1 + (int)MathF.Ceiling(15f / Cell);
                for (int gx = cx - reach; gx <= cx + reach; gx++)
                    for (int gz = cz - reach; gz <= cz + reach; gz++)
                    {
                        if (!grid.TryGetValue((gx, gz), out var list)) continue;
                        foreach (int e in list)
                        {
                            var end = ends[e];
                            float dx = x - end.X, dz = z - end.Z;
                            // across: right of the outward direction (x east, z south: right of (fx, fz) is (-fz, fx))
                            float along = dx * end.Fx + dz * end.Fz, across = -dx * end.Fz + dz * end.Fx;
                            if (MathF.Abs(along) > best || across < end.Lo - PastEdge || across > end.Hi + PastEdge) continue;
                            best = MathF.Abs(along); target = end.Y; which = e;
                        }
                    }
                if (which < 0) continue;
                anchored[i] = true;
                held[i] = ends[which].Car;
                float d = target - v[i * 3 + 1];
                if (MathF.Abs(d) > MaxStep || MathF.Abs(d) < 1e-4f) continue;
                delta ??= new float[n];
                delta[i] = d;
                touched.Add(which);
            }
            if (delta is null) continue;
            Spread(v, n, anchored, delta);
            Ease(v, cap.Indices, delta);
            changed.Add((cap, delta));
            {
                stats.Caps++; stats.Ends += touched.Count;
                foreach (float d in delta) if (d != 0) { stats.Vertices++; stats.Worst = Math.Max(stats.Worst, MathF.Abs(d)); }
            }
        }
        if (changed.Count == 0) return;
        // what lies on a cap first, by the cap's triangles as they were, then the caps themselves
        // (a point over two caps that overlap moves once, by the first)
        foreach (var pt in paint)
        {
            int moved = Carry(changed, pt.Vertices);
            stats.Paint += moved;
        }
        foreach (var a in areas)
        {
            int moved = Carry(changed, a.Vertices);
            stats.Areas += moved;
        }
        foreach (var (cap, delta) in changed)
            for (int i = 0; i < cap.VertexCount; i++) cap.Vertices[i * 3 + 1] += delta[i];
    }

    /// <summary>
    /// Two junctions' caps that overlap in plan at ground level (#3408, after #3298): each cap's surface is blended between its own
    /// mouths, not the street's profile, so in the overlap the two stand apart (London, Sarnia Rd x Castlegrove Blvd: 10 cm with
    /// both mouths on one street's line). One shared surface is solved for all the caps overlapping there: every point of a cap
    /// inside another (<see cref="Samples"/>: its triangles' corners, edge middles and centres) meets the other's surface halfway,
    /// each side's triangle there taking its half on its corners (by their weights), repeated until the two agree
    /// (<see cref="SolveRounds"/>). A vertex on the end line of a street for cars
    /// (<see cref="ForCars"/>) is pinned where the seams' pass left it, and the cap over it takes the whole step instead: a
    /// piece ending over two caps holds both at its height (London, a track ending on a corner of one Major cap inside another:
    /// 24 cm), where one cap giving way to the other left the other's own vertices off it (Dundas: 27 cm). The change spreads
    /// over each cap (<see cref="Spread"/>), the vertices that met the other cap and those on a car street's end held while the
    /// rest is eased (<see cref="Ease"/>), and what lies on a cap moves with the cap it lies nearest. Outlines are not touched. The caps are taken in an order of their own (first vertex in x then z),
    /// not the list's, so the result does not depend on it.
    /// </summary>
    private static void Overlaps(IReadOnlyList<RoadJunction> caps, IReadOnlyList<RoadPaint> paint, IReadOnlyList<RoadAreaProp> areas,
        Dictionary<RoadJunction, bool[]> onEnd, Stats stats)
    {
        var ground = caps.Where(c => c.Layer == 0 && c.VertexCount >= 3 && c.Indices.Length >= 3)
            .Select(c => (Cap: c, Box: Box(c), First: First(c))).OrderBy(g => g.First.X).ThenBy(g => g.First.Z).ToList();
        if (ground.Count < 2) return;
        int m = ground.Count;
        var pairs = new List<(int A, int B)>();
        for (int a = 0; a < m; a++)
            for (int b = 0; b < m; b++)
                if (a != b && Meets(ground[a].Box, ground[b].Box)) pairs.Add((a, b));
        if (pairs.Count == 0) return;
        // every cap's heights as the seams' pass left them, and the working copy the rounds move
        var before = new Dictionary<RoadJunction, float[]>(ReferenceEqualityComparer.Instance);
        var h = new float[m][];
        var pinned = new bool[m][];
        var met = new bool[m][];
        for (int g = 0; g < m; g++)
        {
            var c = ground[g].Cap;
            before[c] = (float[])c.Vertices.Clone();
            h[g] = (float[])c.Vertices.Clone();
            pinned[g] = onEnd.TryGetValue(c, out var e) ? e : new bool[c.VertexCount];
            met[g] = new bool[c.VertexCount];
        }
        // two caps standing over MaxStep apart anywhere are not one surface (a slope's two levels, Geneva: 60 cm): the pair is
        // left out whole, as a step that large is at a piece end; a part of it pulled while the rest stays bent the caps (18 %)
        var apart = new HashSet<(int, int)>();
        foreach (var (a, b) in pairs)
        {
            var va = h[a]; var vb = h[b]; var ia = ground[a].Cap.Indices; var ib = ground[b].Cap.Indices;
            for (int t = 0; t + 2 < ia.Length && !apart.Contains((Math.Min(a, b), Math.Max(a, b))); t += 3)
                foreach (var (s0, s1, s2) in Samples)
                {
                    int i0 = ia[t], i1 = ia[t + 1], i2 = ia[t + 2];
                    float x = s0 * va[i0 * 3] + s1 * va[i1 * 3] + s2 * va[i2 * 3];
                    float z = s0 * va[i0 * 3 + 2] + s1 * va[i1 * 3 + 2] + s2 * va[i2 * 3 + 2];
                    if (Locate(ib, vb, x, z) is not { } w) continue;
                    float gap = w.A * vb[ib[w.T] * 3 + 1] + w.B * vb[ib[w.T + 1] * 3 + 1] + w.C * vb[ib[w.T + 2] * 3 + 1]
                                - (s0 * va[i0 * 3 + 1] + s1 * va[i1 * 3 + 1] + s2 * va[i2 * 3 + 1]);
                    if (MathF.Abs(gap) > MaxStep) { apart.Add((Math.Min(a, b), Math.Max(a, b))); break; }
                }
        }
        stats.OverLeft += apart.Count;
        pairs.RemoveAll(p => apart.Contains((Math.Min(p.A, p.B), Math.Max(p.A, p.B))));
        if (pairs.Count == 0) return;
        var sum = new float[m][]; var weight = new float[m][];
        for (int g = 0; g < m; g++) { sum[g] = new float[ground[g].Cap.VertexCount]; weight[g] = new float[ground[g].Cap.VertexCount]; }
        // how far each vertex may move: MaxStep, and no more than PinGrade of its distance to the nearest vertex its cap holds on a
        // car street's end, so the drive from that end does not tilt over that (Geneva: 18.8 % a metre from a held mouth)
        var bound = new float[m][];
        for (int g = 0; g < m; g++)
        {
            var v = h[g]; int n = ground[g].Cap.VertexCount; bound[g] = new float[n];
            for (int i = 0; i < n; i++)
            {
                float d2 = float.MaxValue;
                for (int j = 0; j < n; j++)
                    if (pinned[g][j]) d2 = MathF.Min(d2, (v[i * 3] - v[j * 3]) * (v[i * 3] - v[j * 3]) + (v[i * 3 + 2] - v[j * 3 + 2]) * (v[i * 3 + 2] - v[j * 3 + 2]));
                bound[g][i] = d2 == float.MaxValue ? MaxStep : MathF.Min(MaxStep, PinGrade * MathF.Sqrt(d2));
            }
        }
        for (int round = 0; round < SolveRounds; round++)
        {
            for (int g = 0; g < m; g++) { Array.Clear(sum[g]); Array.Clear(weight[g]); }
            float worst = 0;
            foreach (var (a, b) in pairs)
            {
                var va = h[a]; var vb = h[b]; var ia = ground[a].Cap.Indices; var ib = ground[b].Cap.Indices;
                for (int t = 0; t + 2 < ia.Length; t += 3)
                {
                    int i0 = ia[t], i1 = ia[t + 1], i2 = ia[t + 2];
                    foreach (var (s0, s1, s2) in Samples)
                    {
                        // a point of this triangle (a corner, an edge's middle or the centre) inside the other cap
                        float x = s0 * va[i0 * 3] + s1 * va[i1 * 3] + s2 * va[i2 * 3];
                        float z = s0 * va[i0 * 3 + 2] + s1 * va[i1 * 3 + 2] + s2 * va[i2 * 3 + 2];
                        if (Locate(ib, vb, x, z) is not { } w) continue;
                        int k0 = ib[w.T], k1 = ib[w.T + 1], k2 = ib[w.T + 2];
                        float gap = w.A * vb[k0 * 3 + 1] + w.B * vb[k1 * 3 + 1] + w.C * vb[k2 * 3 + 1]
                                    - (s0 * va[i0 * 3 + 1] + s1 * va[i1 * 3 + 1] + s2 * va[i2 * 3 + 1]);
                        // each side's free corners take its part by their weights (least squares: its surface there moves by it)
                        float a0 = pinned[a][i0] ? 0 : s0, a1 = pinned[a][i1] ? 0 : s1, a2 = pinned[a][i2] ? 0 : s2;
                        float b0 = pinned[b][k0] ? 0 : w.A, b1 = pinned[b][k1] ? 0 : w.B, b2 = pinned[b][k2] ? 0 : w.C;
                        float sa = a0 * s0 + a1 * s1 + a2 * s2, sb = b0 * w.A + b1 * w.B + b2 * w.C;
                        if (sa < 1e-6f && sb < 1e-6f) continue;   // held on both sides by car streets' ends: neither moves
                        worst = MathF.Max(worst, MathF.Abs(gap));
                        float own = sa < 1e-6f ? 0f : sb < 1e-6f ? 1f : 0.5f;
                        if (own > 0)
                        {
                            float c = own * gap / sa;
                            Add(a, i0, c * a0, a0); Add(a, i1, c * a1, a1); Add(a, i2, c * a2, a2);
                        }
                        if (own < 1)
                        {
                            float c = -(1 - own) * gap / sb;
                            Add(b, k0, c * b0, b0); Add(b, k1, c * b1, b1); Add(b, k2, c * b2, b2);
                        }
                    }
                }
            }
            if (worst < SolvedWithin) break;
            for (int g = 0; g < m; g++)
                for (int i = 0; i < weight[g].Length; i++)
                    if (weight[g][i] > 0)
                    {
                        // never further from where the seams' pass left it than its bound, in all the rounds
                        float y0 = before[ground[g].Cap][i * 3 + 1];
                        h[g][i * 3 + 1] = Math.Clamp(h[g][i * 3 + 1] + sum[g][i] / weight[g][i], y0 - bound[g][i], y0 + bound[g][i]);
                    }
        }

        // a corner's change, weighted by how much of the sample it carries; several samples' changes are averaged by those weights
        void Add(int g, int i, float change, float w)
        {
            if (w <= 0) return;
            sum[g][i] += change * w; weight[g][i] += w; met[g][i] = true;
        }
        var changed = new List<(RoadJunction Cap, float[] Delta)>();
        for (int g = 0; g < m; g++)
        {
            var cap = ground[g].Cap; int n = cap.VertexCount; var v = before[cap];
            var delta = new float[n];
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                delta[i] = met[g][i] ? h[g][i * 3 + 1] - v[i * 3 + 1] : 0;
                any |= MathF.Abs(delta[i]) >= 1e-4f;
            }
            if (!any) continue;
            var held = new bool[n];
            for (int i = 0; i < n; i++) held[i] = met[g][i] || pinned[g][i];
            Spread(v, n, held, delta);
            Ease(v, cap.Indices, delta, held);   // the seams just closed stay closed too
            // then the change itself tilts no edge over PinGrade, the shared surface's vertices giving way too: a driver meets at most
            // that much more grade and no hump over 5 cm in 5 m, a gap left open being the lesser harm (London: 7.1 %, 13 cm without)
            EaseChange(v, cap.Indices, delta, pinned[g]);
            changed.Add((cap, delta));
            stats.OverCaps++;
            foreach (float d in delta) if (d != 0) { stats.OverVertices++; stats.OverWorst = Math.Max(stats.OverWorst, MathF.Abs(d)); }
        }
        if (changed.Count == 0) return;
        // what lies on a cap moves with the cap whose surface it lies nearest (each cap's own paint stays with it)
        foreach (var pt in paint) stats.OverPaint += CarryNearest(changed, before, pt.Vertices);
        foreach (var ar in areas) stats.OverAreas += CarryNearest(changed, before, ar.Vertices);
        foreach (var (cap, delta) in changed)
            for (int i = 0; i < cap.VertexCount; i++) cap.Vertices[i * 3 + 1] += delta[i];
    }

    /// <summary>Where a triangle of one cap is compared with the other (weights of its corners): its corners, its edges'
    /// middles and its centre, so the two agree inside a triangle that reaches out of the overlap and not only at the vertices
    /// (Dundas, Lane x Lane: 12 cm left between two corners that matched).</summary>
    private static readonly (float, float, float)[] Samples =
        [(1, 0, 0), (0, 1, 0), (0, 0, 1), (0.5f, 0.5f, 0), (0, 0.5f, 0.5f), (0.5f, 0, 0.5f), (1 / 3f, 1 / 3f, 1 / 3f)];

    /// <summary>The most the overlaps' pass tilts a cap from a vertex it holds on a car street's end (rise over run): the extra
    /// grade a driver may meet coming in from that street, and the most it changes any cap edge's slope: under #3408's 4 % and 5 cm hump
    /// in 5 m: an edge limit lets a long thin triangle tilt more inside, and on London's five worst caps 3 % left 4.4 % and 5.9 cm
    /// where 2 % leaves 4.0 % and 4.8 cm.</summary>
    public const float PinGrade = 0.02f;

    /// <summary>The most rounds of the overlaps' shared surface; it is solved when no gap left is over <see cref="SolvedWithin"/>.</summary>
    public const int SolveRounds = 32;
    /// <summary>The gap left between two overlapping caps at which their shared surface counts as solved (m).</summary>
    public const float SolvedWithin = 0.002f;

    private static (float X, float Z) First(RoadJunction c)
    {
        float x = float.MaxValue, z = float.MaxValue;
        for (int i = 0; i < c.VertexCount; i++)
            if (c.Vertices[i * 3] < x || (c.Vertices[i * 3] == x && c.Vertices[i * 3 + 2] < z)) { x = c.Vertices[i * 3]; z = c.Vertices[i * 3 + 2]; }
        return (x, z);
    }

    /// <summary>The cap's triangle under a point inside it or on its edge (within a millimetre) and its weights; null outside.</summary>
    private static (int T, float A, float B, float C)? Locate(ushort[] ix, float[] v, float x, float z)
    {
        for (int t = 0; t + 2 < ix.Length; t += 3)
            if (Weights(v, ix, t, x, z, -1e-3f) is { } w) return (t, w.A, w.B, w.C);
        return null;
    }

    private static (float X0, float Z0, float X1, float Z1) Box(RoadJunction c)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        for (int i = 0; i < c.VertexCount; i++)
        {
            x0 = MathF.Min(x0, c.Vertices[i * 3]); x1 = MathF.Max(x1, c.Vertices[i * 3]);
            z0 = MathF.Min(z0, c.Vertices[i * 3 + 2]); z1 = MathF.Max(z1, c.Vertices[i * 3 + 2]);
        }
        return (x0, z0, x1, z1);
    }

    private static bool Meets((float X0, float Z0, float X1, float Z1) a, (float X0, float Z0, float X1, float Z1) b) =>
        a.X0 <= b.X1 && b.X0 <= a.X1 && a.Z0 <= b.Z1 && b.Z0 <= a.Z1;

    private static (float A, float B, float C)? Weights(float[] v, ushort[] ix, int t, float x, float z, float inside)
    {
        int a = ix[t], b = ix[t + 1], c = ix[t + 2];
        float ax = v[a * 3], az = v[a * 3 + 2], bx = v[b * 3], bz = v[b * 3 + 2], cx = v[c * 3], cz = v[c * 3 + 2];
        if (x < MathF.Min(ax, MathF.Min(bx, cx)) || x > MathF.Max(ax, MathF.Max(bx, cx))
            || z < MathF.Min(az, MathF.Min(bz, cz)) || z > MathF.Max(az, MathF.Max(bz, cz))) return null;
        float den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
        if (MathF.Abs(den) < 1e-9f) return null;
        float wa = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / den;
        float wb = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / den;
        float wc = 1 - wa - wb;
        return wa < inside || wb < inside || wc < inside ? null : (wa, wb, wc);
    }

    /// <summary>Moves each point lying on a changed cap (within 25 cm of its surface, as <see cref="Carry"/>) by the change of
    /// the cap whose surface it lies nearest, as they were; how many moved.</summary>
    private static int CarryNearest(List<(RoadJunction Cap, float[] Delta)> changed, Dictionary<RoadJunction, float[]> before, float[] points)
    {
        int moved = 0;
        for (int p = 0; p + 2 < points.Length; p += 3)
        {
            float x = points[p], y = points[p + 1], z = points[p + 2];
            float best = 0.25f, d = 0; bool hit = false;
            foreach (var (cap, delta) in changed)
            {
                var v = before[cap]; var ix = cap.Indices;
                if (Locate(ix, v, x, z) is not { } w) continue;
                float off = MathF.Abs(y - (w.A * v[ix[w.T] * 3 + 1] + w.B * v[ix[w.T + 1] * 3 + 1] + w.C * v[ix[w.T + 2] * 3 + 1]));
                if (off > best) continue;
                best = off; hit = true;
                d = w.A * delta[ix[w.T]] + w.B * delta[ix[w.T + 1]] + w.C * delta[ix[w.T + 2]];
            }
            if (hit && d != 0) { points[p + 1] += d; moved++; }
        }
        return moved;
    }

    /// <summary>
    /// The steepest a cap edge may become by the correction (rise over run): an edge steeper than this keeps its old slope at most.
    /// Where two pieces ending side by side differ in height at a corner whose vertices are centimetres apart, putting each on its
    /// own piece would stand the difference up as a wall in the cap (Geneva: 11 cm over 10 cm); both ends give way instead, and
    /// that corner keeps part of its seam. 8 %: on the Geneva box the kinks over 5 degrees stay within 1 % of the caps without the
    /// pass and fewer pass 10 degrees, with 8 % of the ends left over 1 cm against 42 % (15 %: 5 % of the ends, but 8 % more kinks).
    /// </summary>
    public const float MaxEdgeSlope = 0.08f;

    /// <summary>Relaxes the corrections so that no cap edge rises over <see cref="MaxEdgeSlope"/> where it did not before; a
    /// <paramref name="held"/> vertex keeps its correction, the other end of its edge taking all the easing (both held: left).</summary>
    internal static void Ease(float[] v, IReadOnlyList<ushort> ix, float[] delta, bool[]? held = null)
    {
        var edges = new HashSet<(int, int)>();
        for (int t = 0; t + 2 < ix.Count; t += 3)
        {
            edges.Add((Math.Min(ix[t], ix[t + 1]), Math.Max(ix[t], ix[t + 1])));
            edges.Add((Math.Min(ix[t + 1], ix[t + 2]), Math.Max(ix[t + 1], ix[t + 2])));
            edges.Add((Math.Min(ix[t + 2], ix[t]), Math.Max(ix[t + 2], ix[t])));
        }
        var list = edges.ToArray();
        for (int pass = 0; pass < 32; pass++)
        {
            bool moved = false;
            foreach (var (i, j) in list)
            {
                float h = MathF.Sqrt((v[i * 3] - v[j * 3]) * (v[i * 3] - v[j * 3]) + (v[i * 3 + 2] - v[j * 3 + 2]) * (v[i * 3 + 2] - v[j * 3 + 2]));
                float was = v[i * 3 + 1] - v[j * 3 + 1];
                float limit = MathF.Max(MathF.Abs(was), MaxEdgeSlope * h);
                float now = was + delta[i] - delta[j];
                float excess = MathF.Abs(now) - limit;
                if (excess <= 1e-4f) continue;
                bool hi = held?[i] ?? false, hj = held?[j] ?? false;
                if (hi && hj) continue;
                float s = MathF.Sign(now) * excess;
                if (hi) delta[j] += s;
                else if (hj) delta[i] -= s;
                else { delta[i] -= s / 2; delta[j] += s / 2; }
                moved = true;
            }
            if (!moved) break;
        }
    }

    /// <summary>Relaxes a correction so that it changes no cap edge's slope by more than <see cref="PinGrade"/>; a
    /// <paramref name="held"/> vertex keeps its correction, the other end of its edge taking all the easing (both held: left).</summary>
    internal static void EaseChange(float[] v, IReadOnlyList<ushort> ix, float[] delta, bool[] held)
    {
        var edges = new HashSet<(int, int)>();
        for (int t = 0; t + 2 < ix.Count; t += 3)
        {
            edges.Add((Math.Min(ix[t], ix[t + 1]), Math.Max(ix[t], ix[t + 1])));
            edges.Add((Math.Min(ix[t + 1], ix[t + 2]), Math.Max(ix[t + 1], ix[t + 2])));
            edges.Add((Math.Min(ix[t + 2], ix[t]), Math.Max(ix[t + 2], ix[t])));
        }
        var list = edges.ToArray();
        for (int pass = 0; pass < 256; pass++)
        {
            bool moved = false;
            foreach (var (i, j) in list)
            {
                float h = MathF.Sqrt((v[i * 3] - v[j * 3]) * (v[i * 3] - v[j * 3]) + (v[i * 3 + 2] - v[j * 3 + 2]) * (v[i * 3 + 2] - v[j * 3 + 2]));
                float now = delta[i] - delta[j];
                float excess = MathF.Abs(now) - PinGrade * h;
                if (excess <= 1e-4f) continue;
                bool hi = held[i], hj = held[j];
                if (hi && hj) continue;
                float s = MathF.Sign(now) * excess;
                if (hi) delta[j] += s;
                else if (hj) delta[i] -= s;
                else { delta[i] -= s / 2; delta[j] += s / 2; }
                moved = true;
            }
            if (!moved) break;
        }
    }

    /// <summary>How far into a cap a mouth's correction reaches (m).</summary>
    public const float Fade = 6f;

    /// <summary>
    /// The correction carried into the cap from its mouth lines, as <c>CorePlanner.Lift</c> blended the heights there: every vertex
    /// off an end line takes the anchors' corrections by inverse square distance, fading to none <see cref="Fade"/> from the nearest
    /// anchor, so the triangles behind a mouth tilt with it rather than one row of them folding (the London cut: kinks over 5 degrees
    /// 53 to 196 with only the mouth row moved), and a cap with one mouth corrected does not rise whole.
    /// </summary>
    internal static void Spread(float[] v, int n, bool[] anchored, float[] delta)
    {
        var free = new List<int>();
        var anchors = new List<int>();
        for (int i = 0; i < n; i++) (anchored[i] ? anchors : free).Add(i);
        if (anchors.Count == 0) return;
        foreach (int i in free)
        {
            double sw = 0, sd = 0, near = double.MaxValue;
            foreach (int a in anchors)
            {
                float dx = v[i * 3] - v[a * 3], dz = v[i * 3 + 2] - v[a * 3 + 2];
                double d2 = dx * dx + dz * dz, w = 1.0 / Math.Max(d2, 1e-4);
                sw += w; sd += w * delta[a]; near = Math.Min(near, d2);
            }
            delta[i] = (float)(sd / sw * Math.Max(0, 1 - Math.Sqrt(near) / Fade));
        }
    }

    /// <summary>Moves every point of <paramref name="points"/> (xyz triples) lying on a changed cap by the change there; how many moved.</summary>
    private static int Carry(List<(RoadJunction Cap, float[] Delta)> changed, float[] points)
    {
        int moved = 0;
        for (int p = 0; p + 2 < points.Length; p += 3)
            foreach (var (cap, delta) in changed)
                if (On(cap, points[p], points[p + 1], points[p + 2]) is { } w)
                {
                    var ix = cap.Indices;
                    float d = w.A * delta[ix[w.T]] + w.B * delta[ix[w.T + 1]] + w.C * delta[ix[w.T + 2]];
                    if (d != 0) { points[p + 1] += d; moved++; }
                    break;
                }
        return moved;
    }

    /// <summary>The cap's triangle under a point and its weights, when the point lies on the surface (within 25 cm: paint a few
    /// millimetres over it, not a pole's head); null otherwise.</summary>
    private static (int T, float A, float B, float C)? On(RoadJunction cap, float x, float y, float z)
    {
        var v = cap.Vertices; var ix = cap.Indices;
        for (int t = 0; t + 2 < ix.Length; t += 3)
        {
            int a = ix[t], b = ix[t + 1], c = ix[t + 2];
            float ax = v[a * 3], az = v[a * 3 + 2], bx = v[b * 3], bz = v[b * 3 + 2], cx = v[c * 3], cz = v[c * 3 + 2];
            if (x < MathF.Min(ax, MathF.Min(bx, cx)) - 0.01f || x > MathF.Max(ax, MathF.Max(bx, cx)) + 0.01f
                || z < MathF.Min(az, MathF.Min(bz, cz)) - 0.01f || z > MathF.Max(az, MathF.Max(bz, cz)) + 0.01f) continue;
            float den = (bz - cz) * (ax - cx) + (cx - bx) * (az - cz);
            if (MathF.Abs(den) < 1e-9f) continue;
            float wa = ((bz - cz) * (x - cx) + (cx - bx) * (z - cz)) / den;
            float wb = ((cz - az) * (x - cx) + (ax - cx) * (z - cz)) / den;
            float wc = 1 - wa - wb;
            const float Eps = -1e-3f;
            if (wa < Eps || wb < Eps || wc < Eps) continue;
            float surface = wa * v[a * 3 + 1] + wb * v[b * 3 + 1] + wc * v[c * 3 + 1];
            return MathF.Abs(y - surface) <= 0.25f ? (t, wa, wb, wc) : null;
        }
        return null;
    }
}
