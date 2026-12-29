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
        /// <summary>The overlaps' pass (#3408): caps that gave way, their vertices moved, the largest change and the gaps left
        /// over 0.6 m.</summary>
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
            $"cap seams (#3244): {Vertices:N0} cap vertices put on {Ends:N0} piece ends in {Caps:N0} caps (largest change {Worst * 100:F1} cm), {Paint:N0} paint and {Areas:N0} area vertices with them; overlapping caps (#3408): {OverCaps:N0} gave way, {OverVertices:N0} vertices put on the other cap (largest change {OverWorst * 100:F1} cm), {OverPaint:N0} paint and {OverAreas:N0} area vertices with them, {OverLeft:N0} vertices over {MaxStep:F1} m apart left alone");
    }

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
        var ends = new List<(float X, float Z, float Fx, float Fz, float Lo, float Hi, float Y)>();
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
                ends.Add((p[k * 3], p[k * 3 + 2], fx / l, fz / l, lo, hi, p[k * 3 + 1]));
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
            onEnd[cap] = anchored;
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
    /// both mouths on one street's line). The cap that gives way (<see cref="GivesWay"/>) has its vertices inside the other put on
    /// the other's surface there, as the seams' pass does: the change spread over it (<see cref="Spread"/>) and eased
    /// (<see cref="Ease"/>), what lies on it carried. Its vertices on a piece's end line are pinned where the seams' pass left
    /// them, so the seams just closed stay closed; outlines are not touched. Both caps' heights are read before any moves, so the
    /// order of the caps does not matter, and the rule is the same in every block that holds the pair.
    /// </summary>
    private static void Overlaps(IReadOnlyList<RoadJunction> caps, IReadOnlyList<RoadPaint> paint, IReadOnlyList<RoadAreaProp> areas,
        Dictionary<RoadJunction, bool[]> onEnd, Stats stats)
    {
        var ground = caps.Where(c => c.Layer == 0 && c.VertexCount >= 3 && c.Indices.Length >= 3).Select(c => (Cap: c, Box: Box(c), Area: Area(c))).ToList();
        if (ground.Count < 2) return;
        // every cap's heights as the seams' pass left them, read by all
        var before = new Dictionary<RoadJunction, float[]>(ReferenceEqualityComparer.Instance);
        foreach (var g in ground) before[g.Cap] = (float[])g.Cap.Vertices.Clone();
        var changed = new List<(RoadJunction Cap, float[] Delta, List<RoadJunction> Over)>();
        foreach (var a in ground)
        {
            var v = before[a.Cap]; int n = a.Cap.VertexCount;
            var pinned = onEnd.TryGetValue(a.Cap, out var e) ? e : new bool[n];
            float[]? delta = null; bool[]? anchored = null;
            var over = new List<RoadJunction>();
            foreach (var b in ground)
            {
                if (ReferenceEquals(a.Cap, b.Cap) || !Meets(a.Box, b.Box) || !GivesWay(a.Cap, a.Area, b.Cap, b.Area)) continue;
                bool any = false;
                for (int i = 0; i < n; i++)
                {
                    if (pinned[i]) continue;
                    if (SurfaceAt(b.Cap.Indices, before[b.Cap], v[i * 3], v[i * 3 + 2]) is not { } h) continue;
                    float d = h - v[i * 3 + 1];
                    if (MathF.Abs(d) > MaxStep) { stats.OverLeft++; continue; }
                    anchored ??= (bool[])pinned.Clone();
                    delta ??= new float[n];
                    // a vertex inside two caps that it gives way to: the larger change
                    if (!anchored[i] || MathF.Abs(d) > MathF.Abs(delta[i])) delta[i] = d;
                    anchored[i] = true; any = true;
                }
                if (any) over.Add(b.Cap);
            }
            if (delta is null || anchored is null || delta.All(d => MathF.Abs(d) < 1e-4f)) continue;
            Spread(v, n, anchored, delta);
            Ease(v, a.Cap.Indices, delta);
            changed.Add((a.Cap, delta, over));
            stats.OverCaps++;
            foreach (float d in delta) if (d != 0) { stats.OverVertices++; stats.OverWorst = Math.Max(stats.OverWorst, MathF.Abs(d)); }
        }
        if (changed.Count == 0) return;
        // what lies on a cap that gave way, nearer its surface than the other's (the other's own paint stays)
        foreach (var pt in paint) stats.OverPaint += CarryOver(changed, before, pt.Vertices);
        foreach (var ar in areas) stats.OverAreas += CarryOver(changed, before, ar.Vertices);
        foreach (var (cap, delta, _) in changed)
            for (int i = 0; i < cap.VertexCount; i++) cap.Vertices[i * 3 + 1] += delta[i];
    }

    /// <summary>
    /// Which of two overlapping caps gives way (#3408): the smaller in plan, a tie by the first vertex in x then z. Neither reads
    /// the frame's origin, so a pair held by two blocks is decided the same way in both.
    /// </summary>
    internal static bool GivesWay(RoadJunction a, double areaA, RoadJunction b, double areaB)
    {
        if (Math.Abs(areaA - areaB) > 1e-3) return areaA < areaB;
        var (ax, az) = First(a); var (bx, bz) = First(b);
        return ax != bx ? ax < bx : az < bz;

        static (float X, float Z) First(RoadJunction c)
        {
            float x = float.MaxValue, z = float.MaxValue;
            for (int i = 0; i < c.VertexCount; i++)
                if (c.Vertices[i * 3] < x || (c.Vertices[i * 3] == x && c.Vertices[i * 3 + 2] < z)) { x = c.Vertices[i * 3]; z = c.Vertices[i * 3 + 2]; }
            return (x, z);
        }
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

    /// <summary>The cap's area in plan, its triangles summed (m2).</summary>
    private static double Area(RoadJunction c)
    {
        var v = c.Vertices; var ix = c.Indices; double sum = 0;
        for (int t = 0; t + 2 < ix.Length; t += 3)
        {
            int a = ix[t], b = ix[t + 1], k = ix[t + 2];
            sum += Math.Abs((v[b * 3] - v[a * 3]) * (double)(v[k * 3 + 2] - v[a * 3 + 2]) - (v[k * 3] - v[a * 3]) * (double)(v[b * 3 + 2] - v[a * 3 + 2])) * 0.5;
        }
        return sum;
    }

    /// <summary>A cap's surface height at a point strictly inside one of its triangles (a point on its edge is not inside it); null outside.</summary>
    private static float? SurfaceAt(ushort[] ix, float[] v, float x, float z)
    {
        for (int t = 0; t + 2 < ix.Length; t += 3)
            if (Weights(v, ix, t, x, z, 1e-3f) is { } w)
                return w.A * v[ix[t] * 3 + 1] + w.B * v[ix[t + 1] * 3 + 1] + w.C * v[ix[t + 2] * 3 + 1];
        return null;
    }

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

    /// <summary>Moves each point lying on a cap that gave way (within 25 cm, as <see cref="Carry"/>) by its change there, unless it
    /// lies nearer the surface of a cap that one gave way to; how many moved.</summary>
    private static int CarryOver(List<(RoadJunction Cap, float[] Delta, List<RoadJunction> Over)> changed, Dictionary<RoadJunction, float[]> before, float[] points)
    {
        int moved = 0;
        for (int p = 0; p + 2 < points.Length; p += 3)
        {
            float x = points[p], y = points[p + 1], z = points[p + 2];
            foreach (var (cap, delta, over) in changed)
            {
                var v = before[cap]; var ix = cap.Indices;
                (int T, float A, float B, float C)? hit = null;
                for (int t = 0; t + 2 < ix.Length && hit is null; t += 3)
                    if (Weights(v, ix, t, x, z, -1e-3f) is { } w) hit = (t, w.A, w.B, w.C);
                if (hit is not { } h) continue;
                float surface = h.A * v[ix[h.T] * 3 + 1] + h.B * v[ix[h.T + 1] * 3 + 1] + h.C * v[ix[h.T + 2] * 3 + 1];
                if (MathF.Abs(y - surface) > 0.25f) continue;
                bool theOthers = over.Any(o => SurfaceAt(o.Indices, before[o], x, z) is { } so && MathF.Abs(y - so) < MathF.Abs(y - surface));
                if (!theOthers)
                {
                    float d = h.A * delta[ix[h.T]] + h.B * delta[ix[h.T + 1]] + h.C * delta[ix[h.T + 2]];
                    if (d != 0) { points[p + 1] += d; moved++; }
                }
                break;
            }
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

    /// <summary>Relaxes the corrections so that no cap edge rises over <see cref="MaxEdgeSlope"/> where it did not before.</summary>
    internal static void Ease(float[] v, IReadOnlyList<ushort> ix, float[] delta)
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
                float s = MathF.Sign(now) * excess / 2;
                delta[i] -= s; delta[j] += s; moved = true;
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
