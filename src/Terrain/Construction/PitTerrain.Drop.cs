using Godot;

namespace UnitSport.Terrain.Construction;

/// <summary>
/// Ground to be taken down before a wall's foot (#3515, #3527): along a line in plan, on one side of it, to a level. Ground lower than
/// that stays. From the line out over <paramref name="Flat"/> the ground may stand no higher than <paramref name="Level"/>; past it the
/// bound rises <see cref="Rise"/>:1 over <see cref="Bank"/> m, so what lies beyond (a road at that level, the bank past it) is met without a step.
/// </summary>
/// <param name="Line">The wall's face, in the mesh's frame (x, z), two points or more.</param>
/// <param name="Out">At each point the unit way out from the face, to the side taken down.</param>
/// <param name="Level">At each point the height to go down to.</param>
/// <param name="Flat">At each point how far out that level holds, m (to the edge of the road before the wall).</param>
public sealed record GroundDrop(Vector2[] Line, Vector2[] Out, float[] Level, float[] Flat)
{
    /// <summary>The bound's rise past the flat, and how far it is held, m.</summary>
    public const float Rise = 1.5f, Bank = 2f;

    /// <summary>The same drop moved in plan and in height: into a leaf's anchor frame, or under a drawn road.</summary>
    public GroundDrop Moved(Vector2 by, float up = 0) => this with { Line = [.. Line.Select(p => p + by)], Level = [.. Level.Select(y => y + up)] };

    /// <summary>A point of the bound: <paramref name="row"/> 0 on the line, 1 at the flat's end, 2 at the bank's.</summary>
    public Vector3 At(int k, int row)
    {
        var p = Line[k] + Out[k] * (row == 0 ? 0 : row == 1 ? Flat[k] : Flat[k] + Bank);
        return new Vector3(p.X, Level[k] + (row == 2 ? Rise * Bank : 0), p.Y);
    }

    /// <summary>The box of each stretch between two points.</summary>
    public IEnumerable<Rect2> Boxes => Enumerable.Range(0, Line.Length - 1).Select(k =>
    {
        var box = new Rect2(Line[k], Vector2.Zero);
        for (int e = k; e <= k + 1; e++)
            for (int row = 0; row < 3; row += 2) box = box.Expand(new Vector2(At(e, row).X, At(e, row).Z));
        return box;
    });

    public Rect2 Box
    {
        get
        {
            var box = new Rect2(Line[0], Vector2.Zero);
            for (int k = 0; k < Line.Length; k++)
                for (int row = 0; row < 3; row += 2) box = box.Expand(new Vector2(At(k, row).X, At(k, row).Z));
            return box;
        }
    }
}

// the ground taken down before walls: the pits' clipping, against a bound that slopes and bends instead of a box with a floor
public static partial class PitTerrain
{
    /// <summary>Ground this little over the bound is left, m.</summary>
    private const float DropLeast = 0.02f;

    /// <summary>No ground triangle is longer than this in plan, m (a leaf's are 1.7).</summary>
    private const float Side = 4f;

    /// <summary>A piece narrower than this is a hair the clipping's rounding left, m.</summary>
    private const float Hair = 1e-3f;

    private static bool Thin(List<Corner> poly)
    {
        float longest = 0;
        for (int i = 0; i < poly.Count; i++)
        {
            var d = poly[(i + 1) % poly.Count].P - poly[i].P;
            longest = Math.Max(longest, d.X * d.X + d.Z * d.Z);
        }
        return Area(poly) < Hair * MathF.Sqrt(longest);
    }

    private sealed record Piece(List<Corner> Poly, int Source);

    /// <summary>
    /// A ground mesh with the ground before walls taken down (<see cref="GroundDrop"/>): each triangle that stands over a bound is cut
    /// along the bound's own triangles and where it comes through them, and what is over goes down onto it; a face closes the step left
    /// along the wall's line and at its ends. Other triangles and all vertices stay as they are, so index buffers made before stay good.
    /// </summary>
    public static (Vector3[] Vertices, Color[] Colors, Vector3[] Normals, int[] Indices) DropMesh(Vector3[] vertices, Color[] colors,
        Vector3[] normals, int[] indices, IReadOnlyList<GroundDrop> drops)
    {
        if (drops.Count == 0) return (vertices, colors, normals, indices);
        var boxes = drops.SelectMany(d => d.Boxes).ToArray();
        var whole = boxes.Aggregate((p, q) => p.Merge(q));
        var near = new List<Piece>();
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            var a = vertices[indices[t]];
            if (a.X < whole.Position.X - Side || a.X > whole.End.X + Side || a.Z < whole.Position.Y - Side || a.Z > whole.End.Y + Side) continue;
            int i0 = indices[t], i1 = indices[t + 1], i2 = indices[t + 2];
            if (!Meets(a, vertices[i1], vertices[i2], boxes)) continue;
            near.Add(new Piece([new(a, colors[i0], normals[i0]), new(vertices[i1], colors[i1], normals[i1]), new(vertices[i2], colors[i2], normals[i2])], t));
        }
        var looked = near.ConvertAll(p => p.Source);
        foreach (var d in drops) near = Drop(near, d);

        List<Vector3> v = new(), n = new();
        var c = new List<Color>();
        var added = new List<int>();
        var stays = new HashSet<int>();
        foreach (var piece in near)
        {
            if (piece.Source >= 0) { stays.Add(piece.Source); continue; }
            int first = vertices.Length + v.Count;
            foreach (var (p, col, up) in piece.Poly) { v.Add(p); c.Add(col); n.Add(up); }
            for (int k = 1; k + 1 < piece.Poly.Count; k++) { added.Add(first); added.Add(first + k); added.Add(first + k + 1); }
        }
        if (v.Count == 0) return (vertices, colors, normals, indices);
        // the triangles that stay, in runs copied whole, then the new ones
        var index = new int[indices.Length - (looked.Count - stays.Count) * 3 + added.Count];
        int from = 0, to = 0;
        foreach (int t in looked)
        {
            if (stays.Contains(t)) continue;
            Array.Copy(indices, from, index, to, t - from);
            to += t - from;
            from = t + 3;
        }
        Array.Copy(indices, from, index, to, indices.Length - from);
        added.CopyTo(index, to + indices.Length - from);
        return (Joined(vertices, v), Joined(colors, c), Joined(normals, n), index);

        static T[] Joined<T>(T[] a, List<T> more)
        {
            var all = new T[a.Length + more.Count];
            Array.Copy(a, all, a.Length);
            more.CopyTo(all, a.Length);
            return all;
        }
    }

    /// <summary><see cref="DropMesh"/> of a triangle soup (three points a triangle, front faces up), as faces: the collision of the same ground.</summary>
    public static List<Vector3> DropFaces(IReadOnlyList<Vector3> triangles, IReadOnlyList<GroundDrop> drops)
    {
        var up = new Vector3[triangles.Count];
        Array.Fill(up, Vector3.Up);
        var (v, _, _, ix) = DropMesh([.. triangles], new Color[triangles.Count], up, [.. Enumerable.Range(0, triangles.Count)], drops);
        return [.. ix.Select(k => v[k])];
    }

    /// <summary>Whether a triangle's box meets one of these.</summary>
    public static bool Meets(Vector3 a, Vector3 b, Vector3 c, Rect2[] boxes)
    {
        float x0 = Math.Min(a.X, Math.Min(b.X, c.X)), x1 = Math.Max(a.X, Math.Max(b.X, c.X));
        float z0 = Math.Min(a.Z, Math.Min(b.Z, c.Z)), z1 = Math.Max(a.Z, Math.Max(b.Z, c.Z));
        foreach (var r in boxes)
            if (x1 > r.Position.X && x0 < r.End.X && z1 > r.Position.Y && z0 < r.End.Y) return true;
        return false;
    }

    private static List<Piece> Drop(List<Piece> ground, GroundDrop drop)
    {
        // the bound as triangles, each with its box
        var bound = new List<(Vector3 A, Vector3 B, Vector3 C, Rect2[] Box)>();
        void Bound(Vector3 a, Vector3 b, Vector3 c)
        {
            float turn = (b.X - a.X) * (c.Z - a.Z) - (b.Z - a.Z) * (c.X - a.X);
            if (Math.Abs(turn) < 1e-5f) return;
            if (turn < 0) (b, c) = (c, b);
            bound.Add((a, b, c, [new Rect2(a.X, a.Z, 0, 0).Expand(new Vector2(b.X, b.Z)).Expand(new Vector2(c.X, c.Z))]));
        }
        int last = drop.Line.Length - 1;
        for (int k = 0; k < last; k++)
            for (int row = 0; row < 2; row++)
            {
                Vector3 a = drop.At(k, row), b = drop.At(k + 1, row), c = drop.At(k + 1, row + 1), d = drop.At(k, row + 1);
                Bound(a, b, c);
                Bound(a, c, d);
            }
        // rounding leaves hairs of ground between two of the bound's triangles, in neither: they go down with the rest
        float Lowest(Vector3 at)
        {
            float y = float.MaxValue;
            foreach (var (a, b, c, _) in bound)
            {
                float Off(Vector3 p, Vector3 q) => ((q.X - p.X) * (at.Z - p.Z) - (q.Z - p.Z) * (at.X - p.X)) / Math.Max(1e-3f, new Vector2(q.X - p.X, q.Z - p.Z).Length());
                if (Math.Min(Off(a, b), Math.Min(Off(b, c), Off(c, a))) < -Hair) continue;
                var normal = (b - a).Cross(c - a);
                y = Math.Min(y, a.Y - (normal.X * (at.X - a.X) + normal.Z * (at.Z - a.Z)) / normal.Y);
            }
            return y;
        }
        Rect2[] stretches = [.. drop.Boxes], whole = [stretches.Aggregate((p, q) => p.Merge(q))];
        float lowest = drop.Level.Min();
        var over = new List<int>();
        var result = new List<Piece>(ground.Count);
        var under = new List<Vector3>();   // the ground as it was, for the faces along the edges
        Color colour = default;
        bool any = false;
        foreach (var piece in ground)
        {
            var poly = piece.Poly;
            bool reach = false;
            for (int k = 1; k + 1 < poly.Count; k++) reach |= Meets(poly[0].P, poly[k].P, poly[k + 1].P, whole);
            if (!reach) { result.Add(piece); continue; }
            bool stands = false;
            foreach (var v in poly) stands |= v.P.Y > lowest + DropLeast;
            if (!stands || Area(poly) < 1e-6f) { result.Add(piece); continue; }   // an earlier drop's own face
            reach = false;
            for (int k = 1; k + 1 < poly.Count; k++) reach |= Meets(poly[0].P, poly[k].P, poly[k + 1].P, stretches);
            if (!reach) { result.Add(piece); continue; }
            for (int k = 1; k + 1 < poly.Count; k++) under.AddRange([poly[0].P, poly[k].P, poly[k + 1].P]);
            over.Clear();
            for (int m = 0; m < bound.Count; m++)
                for (int k = 1; k + 1 < poly.Count; k++)
                    if (Meets(poly[0].P, poly[k].P, poly[k + 1].P, bound[m].Box)) { over.Add(m); break; }

            var rest = new List<List<Corner>> { poly };
            var done = new List<Piece>();
            bool touched = false;
            foreach (int m in over)
            {
                var (a, b, c, box) = bound[m];
                var next = new List<List<Corner>>();
                foreach (var r in rest)
                {
                    bool meets = false;
                    for (int k = 1; k + 1 < r.Count; k++) meets |= Meets(r[0].P, r[k].P, r[k + 1].P, box);
                    if (!meets) { next.Add(r); continue; }
                    var inside = r;
                    var outside = new List<List<Corner>>();
                    foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
                    {
                        float Left(Vector3 at) => (q.X - p.X) * (at.Z - p.Z) - (q.Z - p.Z) * (at.X - p.X);
                        var off = Half(inside, at => -Left(at));
                        if (off.Count >= 3 && Area(off) > 1e-7f) outside.Add(off);
                        inside = Half(inside, Left);
                        if (inside.Count < 3) break;
                    }
                    if (inside.Count < 3 || Area(inside) < 1e-7f) { next.Add(r); continue; }
                    // the bound's plane under it
                    var normal = (b - a).Cross(c - a);
                    float Bounded(Vector3 at) => a.Y - (normal.X * (at.X - a.X) + normal.Z * (at.Z - a.Z)) / normal.Y;
                    if (inside.TrueForAll(v => v.P.Y <= Bounded(v.P) + DropLeast)) { next.Add(r); continue; }
                    touched = true;
                    next.AddRange(outside);
                    var low = Half(inside, at => Bounded(at) - at.Y);
                    if (low.Count >= 3 && Area(low) > 1e-7f) done.Add(new Piece(low, -1));
                    var high = Half(inside, at => at.Y - Bounded(at));
                    if (high.Count < 3 || Area(high) < 1e-7f) continue;
                    if (!any) (any, colour) = (true, high[0].C);
                    done.Add(new Piece([.. high.Select(v => v with { P = v.P with { Y = Bounded(v.P) }, N = Vector3.Up })], -1));
                }
                rest = next;
            }
            if (!touched) { result.Add(piece); continue; }
            result.AddRange(done);
            foreach (var r in rest) result.Add(new Piece(Thin(r) ? [.. r.Select(v => v with { P = v.P with { Y = Math.Min(v.P.Y, Lowest(v.P)) } })] : r, -1));
        }
        if (!any) return ground;

        // the steps: along the line (behind the wall), at the two ends, and past the bank if the ground still stands over it there
        void Step(Vector3 from, Vector3 to, Vector2 facing)
        {
            Vector2 a = new(from.X, from.Z), b = new(to.X, to.Z);
            float len = a.DistanceTo(b);
            if (len < 1e-3f) return;
            Rect2[] along = [new Rect2(a, Vector2.Zero).Expand(b).Grow(0.05f)];
            var beside = new List<Vector3>();
            for (int k = 0; k + 2 < under.Count; k += 3)
                if (Meets(under[k], under[k + 1], under[k + 2], along)) beside.AddRange([under[k], under[k + 1], under[k + 2]]);
            var pts = new MeshProfile(beside).Profile(a, b);
            float Y(Vector3 p) => Mathf.Lerp(from.Y, to.Y, a.DistanceTo(new Vector2(p.X, p.Z)) / len);
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                Vector3 p = pts[i], q = pts[i + 1];
                float op = p.Y - Y(p), oq = q.Y - Y(q);
                if (op <= 0 && oq <= 0) continue;
                if (op < 0) (p, op) = (p.Lerp(q, op / (op - oq)), 0);
                else if (oq < 0) (q, oq) = (p.Lerp(q, op / (op - oq)), 0);
                if (Math.Max(op, oq) < DropLeast) continue;
                Vector3 pd = p with { Y = p.Y - op }, qd = q with { Y = q.Y - oq };
                // the front face to the side taken down, as the pits' lining
                bool turn = (q - p).Cross(qd - p).Dot(new Vector3(facing.X, 0, facing.Y)) > 0 || op > oq && (qd - p).Cross(pd - p).Dot(new Vector3(facing.X, 0, facing.Y)) > 0;
                Corner[] face = [new(p, colour, Vector3.Up), new(q, colour, Vector3.Up), new(qd, colour, Vector3.Up), new(pd, colour, Vector3.Up)];
                if (turn) Array.Reverse(face);
                result.Add(new Piece([.. face], -1));
            }
        }
        for (int k = 0; k < last; k++)
        {
            Step(drop.At(k, 0), drop.At(k + 1, 0), drop.Out[k] + drop.Out[k + 1]);
            Step(drop.At(k, 2), drop.At(k + 1, 2), -(drop.Out[k] + drop.Out[k + 1]));
        }
        for (int row = 0; row < 2; row++)
        {
            Step(drop.At(0, row), drop.At(0, row + 1), drop.Line[1] - drop.Line[0]);
            Step(drop.At(last, row), drop.At(last, row + 1), drop.Line[last - 1] - drop.Line[last]);
        }
        return result;
    }

    /// <summary>A convex polygon's part where <paramref name="s"/>, linear over it, is not negative (Sutherland-Hodgman).</summary>
    private static List<Corner> Half(List<Corner> poly, Func<Vector3, float> s)
    {
        var res = new List<Corner>(poly.Count + 2);
        for (int i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            float sp = s(a.P), sq = s(b.P);
            if (sp >= 0) res.Add(a);
            if (sp >= 0 == sq >= 0) continue;
            float t = sp / (sp - sq);
            var n = a.N.Lerp(b.N, t);
            res.Add(new Corner(a.P.Lerp(b.P, t), a.C.Lerp(b.C, t), n.LengthSquared() > 1e-8f ? n.Normalized() : Vector3.Up));
        }
        return res;
    }
}
