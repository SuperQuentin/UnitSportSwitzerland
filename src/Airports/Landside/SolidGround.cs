using Godot;

namespace UnitSport.Airports.Landside;

/// <summary>
/// What of the things that collide stops somebody on foot (#2937): every face that stands upright and has a part between a step and
/// head over the ground, whatever it belongs to, as the line it makes on the ground. A kerb is under it, a bridge's rail over it. Pure.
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
        return lines;

        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).LengthSquared();
        static int Quarter(float v) => Mathf.RoundToInt(v * 4);
    }
}
