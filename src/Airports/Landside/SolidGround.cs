using Godot;

namespace UnitSport.Airports.Landside;

/// <summary>
/// What of the things that collide stops somebody on foot (#2937): every face that stands upright and has a part between a step and
/// head over the ground, whatever it belongs to, as the line it makes on the ground. A kerb is under it, a bridge's rail over it. And every
/// edge of a slab that hangs so high over what lies beside it: a sidewalk's sheet over lower ground has no side at all. Pure.
/// </summary>
public static class SolidGround
{
    /// <summary>
    /// Lower than the first is stepped up, higher than the second walked under, metres over the ground. A body's round foot climbs
    /// 0.19 m of an upright face: a sidewalk's side over lower ground stops it at 0.3 (its chamfer is no upright face).
    /// </summary>
    public const float Step = 0.2f, Head = 1.8f;
    /// <summary>A face flatter than this is a slab or a ramp, not a wall (the upward part of its normal).</summary>
    private const float Upright = 0.7f;
    /// <summary>Ground that rises more than this a metre is a bank to go round where one can (40 degrees).</summary>
    public const float Steep = 0.84f;

    /// <summary>The lines, each once, in the faces' own frame (y up).</summary>
    /// <param name="faces">Triangles, three points each, either way round.</param>
    /// <param name="ground">The ground's height at a point's x and z.</param>
    public static List<(Vector3 A, Vector3 B)> Lines(IReadOnlyList<Vector3> faces, Func<Vector3, float> ground)
    {
        var lines = new List<(Vector3, Vector3)>();
        var had = new HashSet<(int, int, int, int)>();
        for (int k = 0; k + 2 < faces.Count; k += 3)
        {
            var (a, b, c) = (faces[k], faces[k + 1], faces[k + 2]);
            var n = (b - a).Cross(c - a);
            if (n.LengthSquared() < 1e-10f || Mathf.Abs(n.Normalized().Y) > Upright) continue;
            float floor = ground((a + b + c) / 3f);
            if (Math.Max(a.Y, Math.Max(b.Y, c.Y)) - floor < Step || Math.Min(a.Y, Math.Min(b.Y, c.Y)) - floor > Head) continue;
            // seen from above it is its longest side
            var (p, q) = Flat(a, b) >= Flat(b, c) ? Flat(a, b) >= Flat(c, a) ? (a, b) : (c, a) : Flat(b, c) >= Flat(c, a) ? (b, c) : (c, a);
            var (x0, z0, x1, z1) = (Quarter(p.X), Quarter(p.Z), Quarter(q.X), Quarter(q.Z));
            if ((x1, z1).CompareTo((x0, z0)) < 0) (x0, z0, x1, z1) = (x1, z1, x0, z0);
            if (had.Add((x0, z0, x1, z1))) lines.Add((p, q));
        }
        Edges(faces, ground, lines);
        return lines;

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared();
        static int Quarter(float v) => Mathf.RoundToInt(v * 4);
    }

    /// <summary>The slabs' open edges a body does not step up to, a metre at a time; not where the next slab goes on at its height.</summary>
    private static void Edges(IReadOnlyList<Vector3> faces, Func<Vector3, float> ground, List<(Vector3, Vector3)> lines)
    {
        const float cell = 4, beside = 0.15f;
        var shared = new Dictionary<((int, int, int), (int, int, int)), int>();
        var slabs = new Dictionary<(int, int), List<int>>();
        for (int k = 0; k + 2 < faces.Count; k += 3)
        {
            for (int m = 0; m < 3; m++) { var e = Edge(k, m); shared[e] = shared.GetValueOrDefault(e) + 1; }
            if (!Slab(k)) continue;
            var (a, b, c) = (faces[k], faces[k + 1], faces[k + 2]);
            for (int x = At(Math.Min(a.X, Math.Min(b.X, c.X))); x <= At(Math.Max(a.X, Math.Max(b.X, c.X))); x++)
                for (int z = At(Math.Min(a.Z, Math.Min(b.Z, c.Z))); z <= At(Math.Max(a.Z, Math.Max(b.Z, c.Z))); z++)
                {
                    if (!slabs.TryGetValue((x, z), out var here)) slabs[(x, z)] = here = [];
                    here.Add(k);
                }
        }
        for (int k = 0; k + 2 < faces.Count; k += 3)
        {
            if (!Slab(k)) continue;
            for (int m = 0; m < 3; m++)
            {
                if (shared[Edge(k, m)] > 1) continue;
                var (p, q, r) = (faces[k + m], faces[k + (m + 1) % 3], faces[k + (m + 2) % 3]);
                var along = new Vector2(q.X - p.X, q.Z - p.Z);
                if (along.LengthSquared() < 0.01f) continue;
                var side = new Vector2(along.Y, -along.X).Normalized();
                if (side.Dot(new Vector2(r.X - p.X, r.Z - p.Z)) > 0) side = -side;
                int n = Math.Max(1, Mathf.CeilToInt(along.Length()));
                for (int i = 0; i < n; i++)
                {
                    var (from, to) = (p.Lerp(q, (float)i / n), p.Lerp(q, (i + 1f) / n));
                    var mid = (from + to) / 2;
                    var next = mid + new Vector3(side.X, 0, side.Y) * beside;
                    float floor = ground(next);
                    if (mid.Y - floor < Step || mid.Y - floor > Head) continue;
                    if (slabs.TryGetValue((At(next.X), At(next.Z)), out var near))
                        foreach (int s in near)
                            if (Height(s, next) is { } h && h < mid.Y + Step) floor = Math.Max(floor, h);
                    if (mid.Y - floor >= Step) lines.Add((from, to));
                }
            }
        }

        bool Slab(int k)
        {
            var n = (faces[k + 1] - faces[k]).Cross(faces[k + 2] - faces[k]);
            return n.LengthSquared() >= 1e-10f && Mathf.Abs(n.Normalized().Y) > Upright;
        }
        ((int, int, int), (int, int, int)) Edge(int k, int m)
        {
            var (a, b) = (Point(faces[k + m]), Point(faces[k + (m + 1) % 3]));
            return a.CompareTo(b) <= 0 ? (a, b) : (b, a);
        }
        // the slab's height at a point, null beside it
        float? Height(int k, Vector3 at)
        {
            var (a, b, c) = (faces[k], faces[k + 1], faces[k + 2]);
            float d = (b.Z - c.Z) * (a.X - c.X) + (c.X - b.X) * (a.Z - c.Z);
            float u = ((b.Z - c.Z) * (at.X - c.X) + (c.X - b.X) * (at.Z - c.Z)) / d, v = ((c.Z - a.Z) * (at.X - c.X) + (a.X - c.X) * (at.Z - c.Z)) / d;
            return u < -0.01f || v < -0.01f || u + v > 1.01f ? null : u * a.Y + v * b.Y + (1 - u - v) * c.Y;
        }
        static (int, int, int) Point(Vector3 v) => (Mathf.RoundToInt(v.X * 50), Mathf.RoundToInt(v.Y * 50), Mathf.RoundToInt(v.Z * 50));
        static int At(float v) => Mathf.FloorToInt(v / cell);
    }
}
