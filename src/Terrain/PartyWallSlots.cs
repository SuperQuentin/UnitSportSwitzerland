using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The slot between two neighbours' party walls (#3052). swissBUILDINGS3D's solids of a row of houses often stop a few
/// centimetres short of each other: the two walls back to back with a slot 3 to 30 cm wide between them (424 joints on
/// 812 solids over B4's 90,287, <c>--jointaudit</c>). No sun reaches into a slot that narrow, but the shadow map is
/// far too coarse to see it, so a wall in it was lit as a front. From the street it showed as a thin bright line
/// between the two houses, full height. <see cref="Of"/> finds, for each solid, the parts of its walls that face a
/// neighbour's across such a slot. The mesh draws them dark and blank; collision keeps them.
/// </summary>
public static class PartyWallSlots
{
    /// <summary>Under this, the two walls touch (no slot to see); over <see cref="MaxGapM"/> it is an alley.</summary>
    public const float MinGapM = 0.03f, MaxGapM = 0.3f;
    private const float MinOverlapM = 1f;

    /// <summary>A vertical face as a line in plan: unit normal, offset along it, span along its tangent (-n.y, n.x), heights.</summary>
    public readonly record struct Face(Vector2 N, float Offset, float T0, float T1, float Y0, float Y1);

    /// <summary>A wall's stretch in a slot: its plane (normal, offset), the span along its tangent the neighbour faces and the
    /// lower of the two walls' tops (over it, the taller wall is in the open).</summary>
    public readonly record struct Slot(Vector2 N, float Offset, float T0, float T1, float Top, float Gap);

    /// <summary>Each solid's walls in a slot (null: none), by index in the tile.</summary>
    public static List<Slot>?[] Of(BuildingTile tile) => Of(tile.Buildings, out _);

    /// <summary>As <see cref="Of(BuildingTile)"/>; <paramref name="pairs"/> also lists every back-to-back pair found, slot or not.</summary>
    public static List<Slot>?[] Of(IReadOnlyList<Building> buildings, out List<(int A, int B, Face Fa, Face Fb, float Gap, float Overlap)> pairs)
    {
        pairs = new();
        var result = new List<Slot>?[buildings.Count];
        var faces = new List<Face>[buildings.Count];
        var boxes = new (float X0, float Z0, float X1, float Z1)[buildings.Count];
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < buildings.Count; i++)
        {
            boxes[i] = Box(buildings[i]);
            var (x0, z0, x1, z1) = boxes[i];
            for (int gx = (int)MathF.Floor(x0 / 20f); gx <= (int)MathF.Floor(x1 / 20f); gx++)
                for (int gz = (int)MathF.Floor(z0 / 20f); gz <= (int)MathF.Floor(z1 / 20f); gz++)
                {
                    if (!grid.TryGetValue((gx, gz), out var l)) grid[(gx, gz)] = l = new List<int>();
                    l.Add(i);
                }
        }
        var seen = new HashSet<(int, int)>();
        foreach (var cell in grid.Values)
            foreach (int a in cell)
                foreach (int b in cell)
                {
                    if (b <= a || !Near(boxes[a], boxes[b], MaxGapM + 0.2f) || !seen.Add((a, b))) continue;
                    faces[a] ??= Faces(buildings[a]);
                    faces[b] ??= Faces(buildings[b]);
                    foreach (var fa in faces[a])
                        foreach (var fb in faces[b])
                        {
                            // the TIN winds its triangles either way (#742): parallel planes, whichever side each normal points
                            float dot = fa.N.Dot(fb.N);
                            if (MathF.Abs(dot) < 0.97f) continue;
                            float sg = MathF.Sign(dot);
                            // fb's line in fa's frame: across, its offset along fa's normal; along, its span (flipped when its tangent is opposite)
                            float gap = MathF.Abs(fa.Offset - sg * fb.Offset);
                            if (gap > MaxGapM) continue;
                            float b0 = sg > 0 ? fb.T0 : -fb.T1, b1 = sg > 0 ? fb.T1 : -fb.T0;
                            float lo = MathF.Max(fa.T0, b0), hi = MathF.Min(fa.T1, b1);
                            if (hi - lo < MinOverlapM) continue;
                            // side by side, not one over the other: a storey set back 10 cm over its own base is in the open
                            if (MathF.Min(fa.Y1, fb.Y1) - MathF.Max(fa.Y0, fb.Y0) < MinOverlapM) continue;
                            pairs.Add((a, b, fa, fb, gap, hi - lo));
                            if (gap < MinGapM) continue;
                            float top = MathF.Min(fa.Y1, fb.Y1);
                            (result[a] ??= new()).Add(new Slot(fa.N, fa.Offset, lo, hi, top, gap));
                            (result[b] ??= new()).Add(sg > 0 ? new Slot(fb.N, fb.Offset, lo, hi, top, gap) : new Slot(fb.N, fb.Offset, -hi, -lo, top, gap));
                        }
                }
        return result;
    }

    /// <summary>Whether the wall triangle (a, c, d) lies in one of <paramref name="slots"/>: in its plane, its middle in the span and under the top.</summary>
    public static bool In(List<Slot>? slots, Vector3 a, Vector3 c, Vector3 d)
    {
        if (slots == null) return false;
        var n3 = (c - a).Cross(d - a);
        var n = new Vector2(n3.X, n3.Z);
        if (n.LengthSquared() < 1e-8f) return false;
        n = n.Normalized();
        var mid = new Vector2(a.X + c.X + d.X, a.Z + c.Z + d.Z) / 3f;
        float midY = (a.Y + c.Y + d.Y) / 3f;
        foreach (var s in slots)
        {
            // the TIN winds its triangles either way: the plane, not the side
            if (MathF.Abs(n.Dot(s.N)) < 0.99f || MathF.Abs(s.N.Dot(mid) - s.Offset) > 0.05f || midY > s.Top) continue;
            float t = new Vector2(-s.N.Y, s.N.X).Dot(mid);
            if (t >= s.T0 && t <= s.T1) return true;
        }
        return false;
    }

    /// <summary>Every vertical face of a solid as a line in plan, the TIN's triangles of one wall merged into one.</summary>
    public static List<Face> Faces(Building b)
    {
        var list = new List<Face>();
        var t = b.Triangles;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            var p0 = new Vector3(t[k], t[k + 1], t[k + 2]);
            var p1 = new Vector3(t[k + 3], t[k + 4], t[k + 5]);
            var p2 = new Vector3(t[k + 6], t[k + 7], t[k + 8]);
            var n3 = (p1 - p0).Cross(p2 - p0);
            float len = n3.Length();
            if (len < 0.02f) continue;   // under 1 dm² (the cross product is twice the area)
            n3 /= len;
            if (MathF.Abs(n3.Y) > 0.15f) continue;
            var n = new Vector2(n3.X, n3.Z).Normalized();
            var tan = new Vector2(-n.Y, n.X);
            Vector2 q0 = new(p0.X, p0.Z), q1 = new(p1.X, p1.Z), q2 = new(p2.X, p2.Z);
            float ta = tan.Dot(q0), tb = tan.Dot(q1), tc = tan.Dot(q2);
            list.Add(new Face(n, (n.Dot(q0) + n.Dot(q1) + n.Dot(q2)) / 3f, MathF.Min(ta, MathF.Min(tb, tc)), MathF.Max(ta, MathF.Max(tb, tc)),
                MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y)), MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))));
        }
        list.Sort((x, y) => x.N.Angle() != y.N.Angle() ? x.N.Angle().CompareTo(y.N.Angle()) : x.Offset.CompareTo(y.Offset));
        var merged = new List<Face>();
        foreach (var f in list)
        {
            // sorted by angle: only the faces just before, at about the same angle, can be its plane's
            int at = -1;
            float angle = f.N.Angle();
            for (int j = merged.Count - 1; j >= 0 && angle - merged[j].N.Angle() < 0.05f; j--)
            {
                var mj = merged[j];
                if (mj.N.Dot(f.N) > 0.999f && MathF.Abs(mj.Offset - f.Offset) < 0.03f && f.T0 <= mj.T1 + 0.05f && f.T1 >= mj.T0 - 0.05f) { at = j; break; }
            }
            if (at < 0) { merged.Add(f); continue; }
            var m = merged[at];
            merged[at] = m with { T0 = MathF.Min(m.T0, f.T0), T1 = MathF.Max(m.T1, f.T1), Y0 = MathF.Min(m.Y0, f.Y0), Y1 = MathF.Max(m.Y1, f.Y1) };
        }
        return merged;
    }

    private static (float, float, float, float) Box(Building b)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        for (int k = 0; k + 2 < b.Triangles.Length; k += 3)
        {
            x0 = MathF.Min(x0, b.Triangles[k]); x1 = MathF.Max(x1, b.Triangles[k]);
            z0 = MathF.Min(z0, b.Triangles[k + 2]); z1 = MathF.Max(z1, b.Triangles[k + 2]);
        }
        return (x0, z0, x1, z1);
    }

    private static bool Near((float, float, float, float) p, (float, float, float, float) q, float m) =>
        p.Item1 <= q.Item3 + m && q.Item1 <= p.Item3 + m && p.Item2 <= q.Item4 + m && q.Item2 <= p.Item4 + m;
}
