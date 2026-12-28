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
        /// <summary>Adds another block's numbers (blocks run in parallel).</summary>
        public void Add(Stats o)
        {
            lock (this) { Caps += o.Caps; Vertices += o.Vertices; Ends += o.Ends; Paint += o.Paint; Areas += o.Areas; Worst = Math.Max(Worst, o.Worst); }
        }
        public string Format() => FormattableString.Invariant(
            $"cap seams (#3244): {Vertices:N0} cap vertices put on {Ends:N0} piece ends in {Caps:N0} caps (largest change {Worst * 100:F1} cm), {Paint:N0} paint and {Areas:N0} area vertices with them");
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
        try { CloseInto(segments, caps, paint, areas, transitions ?? [], stats); }
        finally { total?.Add(stats); }
    }

    private static void CloseInto(IReadOnlyList<RoadSegment> segments, IReadOnlyList<RoadJunction> caps, IReadOnlyList<RoadPaint> paint,
        IReadOnlyList<RoadAreaProp> areas, IReadOnlyList<RoadTransition> transitions, Stats stats)
    {
        var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
        foreach (var t in transitions) transitionOf.TryAdd(t.Segment, t);
        // each drawn piece's two ends: point, direction outward, the ribbon's edges across it (outward's left negative), height
        var ends = new List<(float X, float Z, float Fx, float Fz, float Lo, float Hi, float Y, int Seg)>();
        // and each drawn piece's two ribbon edges along it, as short lines: a cap's outline lying on one meets that piece's side
        var sides = new List<(float Ax, float Az, float Bx, float Bz, int Seg)>();
        for (int si = 0; si < segments.Count; si++)
        {
            var s = segments[si];
            if (!Drawn(s)) continue;
            var p = s.Points; int n = s.PointCount;
            var sections = SegmentSections.Of(s, transitionOf.GetValueOrDefault(s));
            for (int k = 0; k + 1 < n; k++)
            {
                float fx = p[(k + 1) * 3] - p[k * 3], fz = p[(k + 1) * 3 + 2] - p[k * 3 + 2], l = MathF.Sqrt(fx * fx + fz * fz);
                if (l < 1e-4f) continue;
                float rx = -fz / l, rz = fx / l;   // right of the drawing direction
                foreach (bool leftSide in new[] { true, false })
                {
                    float o0 = leftSide ? sections.RibbonLeft[k] : sections.RibbonRight[k], o1 = leftSide ? sections.RibbonLeft[k + 1] : sections.RibbonRight[k + 1];
                    sides.Add((p[k * 3] + rx * o0, p[k * 3 + 2] + rz * o0, p[(k + 1) * 3] + rx * o1, p[(k + 1) * 3 + 2] + rz * o1, si));
                }
            }
            foreach (bool start in new[] { true, false })
            {
                int k = start ? 0 : n - 1, k2 = start ? 1 : n - 2;
                float fx = p[k * 3] - p[k2 * 3], fz = p[k * 3 + 2] - p[k2 * 3 + 2], l = MathF.Sqrt(fx * fx + fz * fz);
                if (l < 1e-4f) continue;
                // the sections' offsets are right of the drawing direction; at the start the outward direction is the other way
                float left = sections.RibbonLeft[k], right = sections.RibbonRight[k];
                var (lo, hi) = start ? (-right, -left) : (left, right);
                ends.Add((p[k * 3], p[k * 3 + 2], fx / l, fz / l, lo, hi, p[k * 3 + 1], si));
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
        var sideGrid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < sides.Count; i++)
        {
            var (ax, az, bx, bz, _) = sides[i];
            for (int gx = (int)MathF.Floor(MathF.Min(ax, bx) / Cell); gx <= (int)MathF.Floor(MathF.Max(ax, bx) / Cell); gx++)
                for (int gz = (int)MathF.Floor(MathF.Min(az, bz) / Cell); gz <= (int)MathF.Floor(MathF.Max(az, bz) / Cell); gz++)
                {
                    if (!sideGrid.TryGetValue((gx, gz), out var l)) sideGrid[(gx, gz)] = l = new List<int>();
                    l.Add(i);
                }
        }
        // (a side of a piece ending on the cap itself does not count: its end line is the cap's, and the side leaves the cap there)
        bool OnSide(float x, float z, HashSet<int> own)
        {
            if (!sideGrid.TryGetValue(((int)MathF.Floor(x / Cell), (int)MathF.Floor(z / Cell)), out var list)) return false;
            foreach (int i in list)
            {
                var (ax, az, bx, bz, seg) = sides[i];
                if (own.Contains(seg)) continue;
                float dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                float t = l2 < 1e-8f ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
                float px = ax + dx * t - x, pz = az + dz * t - z;
                if (px * px + pz * pz < SideTouch * SideTouch) return true;
            }
            return false;
        }
        var changed = new List<(RoadJunction Cap, float[] Delta)>();
        foreach (var cap in caps)
        {
            if (cap.Layer != 0 || cap.VertexCount < 3) continue;
            var v = cap.Vertices; int n = cap.VertexCount;
            float[]? delta = null;
            var touched = new HashSet<int>();
            var own = new HashSet<int>();
            // the vertices on an end line, changed or not: the correction is pinned there and blended in between (#3244)
            var anchored = new bool[n];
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
                own.Add(ends[which].Seg);
                float d = target - v[i * 3 + 1];
                if (MathF.Abs(d) > MaxStep || MathF.Abs(d) < 1e-4f) continue;
                delta ??= new float[n];
                delta[i] = d;
                touched.Add(which);
            }
            if (delta is null) continue;
            // the outline off the end lines where it runs along another piece's side holds its height: that side is not moved, so a
            // correction there would stand up as a step against it (Servette, Acacias: 2.4 to 5.1 cm, 4.9 to 6.8 cm)
            var held = Outline(cap.Indices, n, anchored);
            for (int i = 0; i < n; i++) held[i] = held[i] && OnSide(v[i * 3], v[i * 3 + 2], own);
            Spread(v, n, anchored, delta, held);
            Ease(v, cap.Indices, delta, held);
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
    /// The correction carried into the cap from its mouth lines, as <c>CorePlanner.Lift</c> blended the heights there: every vertex
    /// off an end line takes the anchors' corrections by inverse square distance, fading to none <see cref="Fade"/> from the nearest
    /// anchor, so the triangles behind a mouth tilt with it rather than one row of them folding (the London cut: kinks over 5 degrees
    /// 53 to 196 with only the mouth row moved), and a cap with one mouth corrected does not rise whole.
    /// </summary>
    /// <summary>
    /// The steepest a cap edge may become by the correction (rise over run): an edge steeper than this keeps its old slope at most.
    /// Where two pieces ending side by side differ in height at a corner whose vertices are centimetres apart, putting each on its
    /// own piece would stand the difference up as a wall in the cap (Geneva: 11 cm over 10 cm); both ends give way instead, and
    /// that corner keeps part of its seam. 8 %: on the Geneva box the kinks over 5 degrees stay within 1 % of the caps without the
    /// pass and fewer pass 10 degrees, with 8 % of the ends left over 1 cm against 42 % (15 %: 5 % of the ends, but 8 % more kinks).
    /// </summary>
    public const float MaxEdgeSlope = 0.08f;

    /// <summary>How near another piece's ribbon edge an outline vertex counts as on it (m).</summary>
    public const float SideTouch = 0.05f;

    /// <summary>The cap's outline vertices (on an edge only one triangle has) that lie on no end line.</summary>
    internal static bool[] Outline(IReadOnlyList<ushort> ix, int n, bool[] anchored)
    {
        var count = new Dictionary<(int, int), int>();
        for (int t = 0; t + 2 < ix.Count; t += 3)
            foreach (var (a, c) in new[] { (ix[t], ix[t + 1]), (ix[t + 1], ix[t + 2]), (ix[t + 2], ix[t]) })
            {
                var k = (Math.Min((int)a, c), Math.Max((int)a, c));
                count[k] = count.GetValueOrDefault(k) + 1;
            }
        var on = new bool[n];
        foreach (var ((a, c), k) in count)
            if (k == 1) { on[a] = true; on[c] = true; }
        for (int i = 0; i < n; i++) on[i] &= !anchored[i];
        return on;
    }

    /// <summary>Relaxes the corrections so that no cap edge rises over <see cref="MaxEdgeSlope"/> where it did not before.</summary>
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
                bool hi = held?[i] == true, hj = held?[j] == true;
                if (hi && hj) continue;
                // a held end keeps its height: the other takes all of the excess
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

    internal static void Spread(float[] v, int n, bool[] anchored, float[] delta, bool[]? held = null)
    {
        var free = new List<int>();
        var anchors = new List<int>();
        for (int i = 0; i < n; i++) (anchored[i] || held?[i] == true ? anchors : free).Add(i);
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
