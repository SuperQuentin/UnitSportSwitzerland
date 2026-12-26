using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

// Plain C# (Godot's managed Vector2 only, no engine): linked into the unit tests.

/// <summary>
/// A piece of floor: one outer ring (counter-clockwise, x to the right and z as <c>Y</c>, as <see cref="RoomShapes"/>)
/// and its holes (clockwise: courtyards). Cutting one by a line or a turned rectangle gives exact pieces with every
/// component apart, so a terminal's halls follow the real outline however many angles, courtyards and piers it has.
/// </summary>
public sealed class Region
{
    public Vector2[] Outer { get; }
    public IReadOnlyList<Vector2[]> Holes { get; }

    public Region(IReadOnlyList<Vector2> outer, IEnumerable<IReadOnlyList<Vector2>>? holes = null)
    {
        Outer = Turned(outer, ccw: true);
        Holes = holes?.Select(h => Turned(h, ccw: false)).ToArray() ?? [];
        Area = RoomShapes.Area(Outer) + Holes.Sum(h => RoomShapes.Area(h));
        Min = new Vector2(Outer.Min(p => p.X), Outer.Min(p => p.Y));
        Max = new Vector2(Outer.Max(p => p.X), Outer.Max(p => p.Y));
    }

    /// <summary>Square metres, holes taken out.</summary>
    public float Area { get; }
    public Vector2 Min { get; }
    public Vector2 Max { get; }

    public IEnumerable<Vector2[]> Rings => Holes.Prepend(Outer);

    /// <summary>Every edge, the floor on its left.</summary>
    public IEnumerable<(Vector2 A, Vector2 B)> Edges()
    {
        foreach (var ring in Rings)
            for (int i = 0; i < ring.Length; i++)
                yield return (ring[i], ring[(i + 1) % ring.Length]);
    }

    public bool Contains(Vector2 q)
    {
        if (q.X < Min.X || q.X > Max.X || q.Y < Min.Y || q.Y > Max.Y) return false;
        if (!RoomShapes.Contains(Outer, q)) return false;
        foreach (var h in Holes)
            if (RoomShapes.Contains(h, q)) return false;
        return true;
    }

    /// <summary>Metres to the nearest edge.</summary>
    public float EdgeDistance(Vector2 q)
    {
        float best = float.MaxValue;
        foreach (var r in Rings) best = Math.Min(best, RoomShapes.EdgeDistance(r, q));
        return best;
    }

    public Region Map(Func<Vector2, Vector2> f) => new(Outer.Select(f).ToArray(), Holes.Select(h => (IReadOnlyList<Vector2>)h.Select(f).ToArray()));

    private static Vector2[] Turned(IReadOnlyList<Vector2> ring, bool ccw)
    {
        var p = ring.ToArray();
        if (RoomShapes.Area(p) > 0 != ccw) Array.Reverse(p);
        return p;
    }

    // ---- cutting ------------------------------------------------------------------------------------------------------

    /// <summary>The parts where <c>n·p &gt;= d</c>, each component its own region.</summary>
    public List<Region> ClipHalf(Vector2 n, float d)
    {
        // a vertex on the line, or two crossings in one place, leaves the pairing undefined: nudge the line until none is
        for (int k = 0; k < 8; k++)
            if (TryClipHalf(n, d + (k % 2 == 0 ? 1 : -1) * k * 0.0007f) is { } cut) return cut;
        return [];
    }

    private List<Region>? TryClipHalf(Vector2 n, float d)
    {
        const float eps = 1e-4f;
        var t = new Vector2(-n.Y, n.X);
        var chains = new List<List<Vector2>>();
        var ends = new List<(float T, int Chain, bool Entry)>();
        var whole = new List<Vector2[]>();
        bool outerWhole = false;
        foreach (var ring in Rings)
        {
            int c = ring.Length, inside = 0;
            var s = new float[c];
            for (int i = 0; i < c; i++)
            {
                s[i] = n.Dot(ring[i]) - d;
                if (Math.Abs(s[i]) < eps) s[i] = eps;
                if (s[i] > 0) inside++;
            }
            if (inside == 0) { if (ring == Outer) return []; continue; }
            if (inside == c) { if (ring == Outer) outerWhole = true; else whole.Add(ring); continue; }
            int start = 0;
            while (!(s[start] <= 0 && s[(start + 1) % c] > 0)) start++;
            List<Vector2>? chain = null;
            for (int k = 0; k < c; k++)
            {
                int i = (start + k) % c, j = (i + 1) % c;
                if (s[i] > 0 == s[j] > 0) { if (s[j] > 0) chain!.Add(ring[j]); continue; }
                var x = ring[i] + (ring[j] - ring[i]) * (s[i] / (s[i] - s[j]));
                if (s[j] > 0)
                {
                    chain = [x, ring[j]];
                    ends.Add((t.Dot(x), chains.Count, true));
                    chains.Add(chain);
                }
                else
                {
                    chain!.Add(x);
                    ends.Add((t.Dot(x), chains.Count - 1, false));
                }
            }
        }
        var outers = new List<Vector2[]>();
        if (outerWhole && chains.Count == 0) outers.Add(Outer);
        ends.Sort((a, b) => a.T.CompareTo(b.T));
        if (ends.Count % 2 != 0) return null;
        var next = new int[chains.Count];
        for (int i = 0; i < ends.Count; i += 2)
        {
            // the line runs through the floor between two crossings: out of one chain, into the next
            var (a, b) = (ends[i], ends[i + 1]);
            if (a.Entry == b.Entry) return null;
            if (a.Entry) next[b.Chain] = a.Chain; else next[a.Chain] = b.Chain;
        }
        var used = new bool[chains.Count];
        for (int i = 0; i < chains.Count; i++)
        {
            if (used[i]) continue;
            var ring = new List<Vector2>();
            for (int k = i; !used[k]; k = next[k]) { used[k] = true; ring.AddRange(chains[k]); }
            var tidy = RoomShapes.Tidy(ring, 0.002f);
            if (tidy.Count >= 3 && RoomShapes.Area(tidy) > 0.01f) outers.Add(tidy.ToArray());
        }
        var result = new List<Region>();
        foreach (var o in outers)
            result.Add(new Region(o, outers.Count == 1 ? whole : whole.Where(h => RoomShapes.Contains(o, h[0]))));
        return result;
    }

    /// <summary>The parts inside a rectangle, turned with <paramref name="frame"/>.</summary>
    public List<Region> ClipRect(Rect r, Turn frame)
    {
        var parts = new List<Region> { this };
        var (ax, az) = (frame.AxisX, frame.AxisZ);
        float ox = frame.Origin.Dot(ax), oz = frame.Origin.Dot(az);
        void Cut(Vector2 n, float d) { if (float.IsFinite(d)) parts = parts.SelectMany(p => p.ClipHalf(n, d)).ToList(); }
        Cut(ax, ox + r.X0);
        Cut(-ax, -(ox + r.X1));
        Cut(az, oz + r.Z0);
        Cut(-az, -(oz + r.Z1));
        return parts;
    }

    public List<Region> ClipRect(Rect r) => ClipRect(r, Turn.None);

    /// <summary>The two sides of a line across it between two points of its outer ring, left of it first; null when an end is not on the ring.</summary>
    public (Region Left, Region Right)? Split(Vector2 a, Vector2 b)
    {
        int i = On(a), j = On(b);
        if (i < 0 || j < 0) return null;
        // from b round to a the floor is on the line's left
        var (left, right) = (Walk(b, j, a, i), Walk(a, i, b, j));
        if (left.Count < 3 || right.Count < 3 || RoomShapes.Area(left) <= 0.01f || RoomShapes.Area(right) <= 0.01f) return null;
        return (new Region(left, Holes.Where(h => RoomShapes.Contains(left, h[0]))), new Region(right, Holes.Where(h => RoomShapes.Contains(right, h[0]))));

        int On(Vector2 p)
        {
            for (int k = 0; k < Outer.Length; k++)
            {
                var (s, e) = (Outer[k], Outer[(k + 1) % Outer.Length] - Outer[k]);
                float l = e.LengthSquared();
                if (l < 1e-8f) continue;
                float u = Math.Clamp((p - s).Dot(e) / l, 0, 1);
                if ((s + e * u).DistanceSquaredTo(p) < 1e-4f) return u >= 0.99999f ? (k + 1) % Outer.Length : k;
            }
            return -1;
        }
        List<Vector2> Walk(Vector2 from, int edge, Vector2 to, int until)
        {
            var ring = new List<Vector2> { from };
            int n = Outer.Length;
            // (both on one edge: round the whole ring, or straight along it)
            bool round = edge == until && (to - from).Dot(Outer[(edge + 1) % n] - Outer[edge]) < 0;
            for (int k = edge; k != until || round; k = (k + 1) % n) { round = false; ring.Add(Outer[(k + 1) % n]); }
            ring.Add(to);
            return RoomShapes.Tidy(ring, 0.002f);
        }
    }

    /// <summary>The parts outside another region without holes, each component its own; null when the two only touch somewhere (move one a little).</summary>
    public List<Region>? Minus(Region cut)
    {
        // every edge broken where the other region's cross it: this one's outside the cut stay, the cut's in here turn round
        var (mine, its) = (Edges().ToList(), cut.Edges().ToList());
        var on = mine.Select(_ => new List<(float T, Vector2 At)>()).ToList();
        var by = its.Select(_ => new List<(float T, Vector2 At)>()).ToList();
        for (int i = 0; i < mine.Count; i++)
            for (int j = 0; j < its.Count; j++)
            {
                var (a, d, c, e) = (mine[i].A, mine[i].B - mine[i].A, its[j].A, its[j].B - its[j].A);
                float cross = d.Cross(e);
                if (Math.Abs(cross) < 1e-9f) continue;
                float t = (c - a).Cross(e) / cross, u = (c - a).Cross(d) / cross;
                if (t < 0 || t >= 1 || u < 0 || u >= 1) continue;
                var at = a + d * t;
                on[i].Add((t, at));
                by[j].Add((u, at));
            }
        var parts = new List<(Vector2 A, Vector2 B)>();
        Broken(mine, on, (a, b) => { if (!cut.Contains((a + b) / 2)) parts.Add((a, b)); });
        Broken(its, by, (a, b) => { if (Contains((a + b) / 2)) parts.Add((b, a)); });
        var from = new Dictionary<Vector2, int>();
        for (int i = 0; i < parts.Count; i++) if (!from.TryAdd(parts[i].A, i)) return null;
        var (outers, holes) = (new List<Vector2[]>(), new List<Vector2[]>());
        var used = new bool[parts.Count];
        for (int i = 0; i < parts.Count; i++)
        {
            if (used[i]) continue;
            var ring = new List<Vector2>();
            int k = i;
            while (!used[k])
            {
                used[k] = true;
                ring.Add(parts[k].A);
                if (!from.TryGetValue(parts[k].B, out k)) return null;
            }
            if (k != i) return null;
            var tidy = RoomShapes.Tidy(ring, 0.002f);
            if (tidy.Count < 3 || Math.Abs(RoomShapes.Area(tidy)) < 0.01f) continue;
            (RoomShapes.Area(tidy) > 0 ? outers : holes).Add(tidy.ToArray());
        }
        return outers.Select(o => new Region(o, outers.Count == 1 ? holes : holes.Where(h => RoomShapes.Contains(o, h[0])))).ToList();

        static void Broken(List<(Vector2 A, Vector2 B)> edges, List<List<(float T, Vector2 At)>> at, Action<Vector2, Vector2> add)
        {
            for (int i = 0; i < edges.Count; i++)
            {
                at[i].Sort((x, y) => x.T.CompareTo(y.T));
                var p = edges[i].A;
                foreach (var (_, q) in at[i]) { if (p != q) add(p, q); p = q; }
                if (p != edges[i].B) add(p, edges[i].B);
            }
        }
    }

    /// <summary>Length of edge shared by two regions cut from one, metres, and the middle of its longest run.</summary>
    public static float Shared(Region a, Region b, out Vector2 middle, out Vector2 along, float tol = 0.02f)
    {
        float total = 0, longest = 0;
        middle = along = default;
        if (a.Max.X < b.Min.X - tol || b.Max.X < a.Min.X - tol || a.Max.Y < b.Min.Y - tol || b.Max.Y < a.Min.Y - tol) return 0;
        foreach (var (p, q, len) in SharedRuns(a, b, tol))
        {
            total += len;
            if (len > longest) { longest = len; middle = (p + q) / 2; along = (q - p) / len; }
        }
        return total;
    }

    /// <summary>The stretches of edge two regions share, each in <paramref name="a"/>'s direction.</summary>
    public static IEnumerable<(Vector2 P, Vector2 Q, float Length)> SharedRuns(Region a, Region b, float tol = 0.02f)
    {
        foreach (var (p, q) in a.Edges())
        {
            var d = q - p;
            float len = d.Length();
            if (len < 0.01f) continue;
            d /= len;
            foreach (var (r, s) in b.Edges())
            {
                var e = s - r;
                float el = e.Length();
                if (el < 0.01f || d.Dot(e / el) > -0.9995f) continue;
                if (Math.Abs(d.Cross(r - p)) > tol || Math.Abs(d.Cross(s - p)) > tol) continue;
                float t0 = Math.Max(0, d.Dot(s - p)), t1 = Math.Min(len, d.Dot(r - p));
                if (t1 - t0 > 0.05f) yield return (p + d * t0, p + d * t1, t1 - t0);
            }
        }
    }

    // ---- triangles ----------------------------------------------------------------------------------------------------

    /// <summary>The floor as triangles, three corners each, counter-clockwise.</summary>
    public List<Vector2> Triangles()
    {
        if (Holes.Count == 0) return Ears(Outer);
        // a hole is opened by cutting the region through its middle: each half has one hole fewer, exact and simple
        var h = Holes[0];
        var c = (new Vector2(h.Min(p => p.X), h.Min(p => p.Y)) + new Vector2(h.Max(p => p.X), h.Max(p => p.Y))) / 2;
        var o = new List<Vector2>();
        foreach (var half in ClipHalf(new Vector2(1, 0), c.X).Concat(ClipHalf(new Vector2(-1, 0), -c.X))) o.AddRange(half.Triangles());
        return o;
    }

    private static List<Vector2> Ears(Vector2[] ring)
    {
        var tris = RoomShapes.Triangulate(ring);
        var o = new List<Vector2>(tris.Count);
        foreach (int i in tris) o.Add(ring[i]);
        return o;
    }
}

/// <summary>An axis-aligned rectangle in some <see cref="Turn"/>'s frame, metres.</summary>
public readonly record struct Rect(float X0, float Z0, float X1, float Z1)
{
    public float W => X1 - X0;
    public float D => Z1 - Z0;
    public float Area => W * D;
    public Vector2 Center => new((X0 + X1) / 2, (Z0 + Z1) / 2);
    public Rect Grow(float by) => new(X0 - by, Z0 - by, X1 + by, Z1 + by);
    public bool Holds(Vector2 p) => p.X >= X0 && p.X <= X1 && p.Y >= Z0 && p.Y <= Z1;
    public bool Overlaps(Rect o, float eps = 0.01f) => X0 < o.X1 - eps && o.X0 < X1 - eps && Z0 < o.Z1 - eps && o.Z0 < Z1 - eps;
}

/// <summary>
/// A frame turned by <see cref="Yaw"/> round <see cref="Origin"/>: its z axis points along (sin, cos), as a piece of
/// furniture's front does under Godot's turn about Y, its x axis along (cos, -sin).
/// </summary>
public readonly record struct Turn(Vector2 Origin, float Yaw)
{
    public static readonly Turn None = new(Vector2.Zero, 0);
    public Vector2 AxisX => PlanMath.SinCos(Yaw) is var (sin, cos) ? new(cos, -sin) : default;
    public Vector2 AxisZ => PlanMath.SinCos(Yaw) is var (sin, cos) ? new(sin, cos) : default;
    public Vector2 Out(Vector2 local)
    {
        var (sin, cos) = PlanMath.SinCos(Yaw);
        return Origin + new Vector2(cos, -sin) * local.X + new Vector2(sin, cos) * local.Y;
    }

    public Vector2 In(Vector2 p)
    {
        var (sin, cos) = PlanMath.SinCos(Yaw);
        var d = p - Origin;
        return new(d.Dot(new Vector2(cos, -sin)), d.Dot(new Vector2(sin, cos)));
    }

    /// <summary>The yaw whose front points along <paramref name="d"/>.</summary>
    public static float Facing(Vector2 d) => PlanMath.Atan2(d.X, d.Y);
}
