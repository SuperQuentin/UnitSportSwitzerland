using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// the ground in a mouth's opening (#3515): a lattice square raised to the crown at one corner stood on the carriageway as a spike
public sealed partial class MouthWorks
{
    /// <summary>The opening looked at, from the face's plane (<see cref="FaceOut"/> before the line's end) to this far in, m.</summary>
    private const float OpenIn = 3f, FaceOut = 1f;

    /// <summary>Ground this far over the road counts as standing in the opening, m: the road's own unevenness does not.</summary>
    public const float Stands = 0.25f;

    /// <summary>The lattice squares taken out of the leaf's ground besides its own holes (<see cref="LeafHoles.Quad"/>).</summary>
    public HashSet<int> Opened { get; } = new();

    /// <summary>The floors laid in the <see cref="Opened"/> squares' place, each its square's four corners round, at the road's level.</summary>
    public List<Vector3[]> Floors { get; } = new();

    /// <summary>
    /// Finds the squares whose ground stands in a mouth's opening: over the road and under the bore's own profile, between the face and
    /// <see cref="OpenIn"/>. The build leaves out the squares centred up to half a side before the mouth, and one lying askew reaches a corner
    /// 0.85 m from its centre: past the mouth, where the ground is raised over the bore.
    /// </summary>
    /// <param name="v">The lattice as walked on, x y z a vertex.</param>
    /// <param name="offset">What takes the lattice's frame to the roads' (the stand-in's), x and z.</param>
    /// <param name="steps">How finely a triangle is looked at.</param>
    public static HashSet<int> InOpening(RoadTile tile, RoadMeshBuilder.TunnelPortal p, float[] v, int n, float offset, HashSet<int>? holes, int steps = 10, float over = Stands)
    {
        var found = new HashSet<int>();
        int bits = System.Numerics.BitOperations.Log2((uint)(n - 1));
        var level = Level(tile, p);
        var (inward, side) = Axes(p);
        float near = p.HalfWidth + OpenIn + 3f, nx = p.Inward.X - offset, nz = p.Inward.Z - offset;
        Vector3 At(int k) => new(v[k * 3] + offset, v[k * 3 + 1], v[k * 3 + 2] + offset);
        float lowest = float.MaxValue;   // the road's lowest in the opening: what lies under it needs no closer look
        for (float along = -FaceOut; along <= OpenIn; along += 0.5f)
            foreach (float across in new[] { -p.HalfWidth, 0, p.HalfWidth })
            {
                var q = Flat(p.Inward) + inward * along + side * across;
                lowest = Math.Min(lowest, level(q.X, q.Y));
            }
        lowest += over;
        // a triangle's part in the opening's rectangle, looked at corner by corner and in between: a sliver has corners too
        bool Stand(Vector3 a, Vector3 b, Vector3 c)
        {
            if (a.Y < lowest && b.Y < lowest && c.Y < lowest) return false;
            Vector3 Of(Vector3 q) { var d = Flat(q - p.Inward); return new Vector3(d.Dot(inward), q.Y, d.Dot(side)); }   // along, height, across
            var poly = new List<Vector3> { Of(a), Of(b), Of(c) };
            poly = Clip(Clip(Clip(Clip(poly, q => q.X + FaceOut), q => OpenIn - q.X), q => p.HalfWidth - q.Z), q => q.Z + p.HalfWidth);
            for (int k = 1; k + 1 < poly.Count; k++)
                for (int i = 0; i <= steps; i++)
                    for (int j = 0; i + j <= steps; j++)
                    {
                        var q = poly[0] + (poly[k] - poly[0]) * (i / (float)steps) + (poly[k + 1] - poly[0]) * (j / (float)steps);
                        if (q.Y < lowest) continue;
                        var at = Flat(p.Inward) + inward * q.X + side * q.Z;
                        float rise = q.Y - level(at.X, at.Y);
                        if (rise > over && rise < p.Height * Crown(Math.Abs(q.Z) / p.HalfWidth)) return true;
                    }
            return false;
        }
        for (int j = 0; j + 1 < n; j++)
            for (int i = 0; i + 1 < n; i++)
            {
                int a = j * n + i;
                if (Math.Abs(v[a * 3] - nx) > near || Math.Abs(v[a * 3 + 2] - nz) > near) continue;
                int quad = LeafHoles.Quad(i, j, bits), b = a + 1, c = a + n, d = c + 1;
                if (holes?.Contains(quad) == true) continue;
                if (float.IsNaN(v[a * 3 + 1] + v[b * 3 + 1] + v[c * 3 + 1] + v[d * 3 + 1])) continue;
                if (Stand(At(a), At(d), At(b)) || Stand(At(a), At(c), At(d))) found.Add(quad);
            }
        return found;
    }

    /// <summary>Takes the squares standing in the openings out (<see cref="Opened"/>) and lays a floor of the same outline in each one's place.</summary>
    public void Open(RoadTile tile, float[] v, int n, float offset, HashSet<int>? holes)
    {
        int bits = System.Numerics.BitOperations.Log2((uint)(n - 1));
        foreach (var (p, _) in Faces)
        {
            var cells = InOpening(tile, p, v, n, offset, holes, over: Stands - 0.05f);   // a little under the rule, so what is left keeps it
            var level = Level(tile, p);
            Vector3 On(int k) => new(v[k * 3] + offset, level(v[k * 3] + offset, v[k * 3 + 2] + offset) - 0.02f, v[k * 3 + 2] + offset);
            foreach (int q in cells)
            {
                if (!Opened.Add(q)) continue;   // two mouths side by side
                int a = (q >> bits) * n + (q & ((1 << bits) - 1));
                Floors.Add([On(a), On(a + 1), On(a + n + 1), On(a + n)]);
            }
        }
    }

    /// <summary>The bore's profile (<c>RoadMeshBuilder.BoreProfile</c>), as a share of its height at a share of its half width.</summary>
    private static float Crown(float share) => share switch
    {
        < 0.55f => 1f - 0.1f * share / 0.55f,
        < 0.92f => 0.9f - 0.28f * (share - 0.55f) / 0.37f,
        _ => 0.62f - 0.27f * (share - 0.92f) / 0.08f,
    };

    /// <summary>Whether a line starts or ends at a point, within 1.5 m.</summary>
    public static bool EndsAt(RoadSegment s, Vector3 at)
    {
        var x = s.Points;
        int e = (s.PointCount - 1) * 3;
        return s.PointCount > 1 && (new Vector3(x[0], x[1], x[2]).DistanceTo(at) < 1.5f || new Vector3(x[e], x[e + 1], x[e + 2]).DistanceTo(at) < 1.5f);
    }

    /// <summary>The part of a polygon where <paramref name="inside"/>, linear over it, is not negative.</summary>
    private static List<Vector3> Clip(List<Vector3> poly, Func<Vector3, float> inside)
    {
        var kept = new List<Vector3>(poly.Count + 1);
        for (int i = 0; i < poly.Count; i++)
        {
            Vector3 a = poly[i], b = poly[(i + 1) % poly.Count];
            float da = inside(a), db = inside(b);
            if (da >= 0) kept.Add(a);
            if (da >= 0 != db >= 0) kept.Add(a + (b - a) * (da / (da - db)));
        }
        return kept;
    }

    /// <summary>A mouth's way in and its right hand, in plan.</summary>
    private static (Vector2 Inward, Vector2 Side) Axes(RoadMeshBuilder.TunnelPortal p)
    {
        var inward = Flat(p.Inward - p.Mouth).Normalized();
        return (inward, new Vector2(-inward.Y, inward.X));
    }

    /// <summary>The road's height through a mouth, 5 m before it to 6 m in: the nearest of the lines that end there, the bore's own and its approach.</summary>
    public static Func<float, float, float> Level(RoadTile tile, RoadMeshBuilder.TunnelPortal p)
    {
        // only the stretches near the mouth: a line runs on for hundreds of points
        var near = new List<float[]>();
        foreach (var s in tile.Segments)
        {
            if (s.Class > RoadClass.Railway || s.PointCount < 2) continue;
            var x = s.Points;
            if (!EndsAt(s, p.Inward)) continue;
            const float Near = 10f;
            for (int i = 0; i + 1 < s.PointCount; i++)
                if (Math.Min(x[i * 3], x[i * 3 + 3]) < p.Inward.X + Near && Math.Max(x[i * 3], x[i * 3 + 3]) > p.Inward.X - Near
                    && Math.Min(x[i * 3 + 2], x[i * 3 + 5]) < p.Inward.Z + Near && Math.Max(x[i * 3 + 2], x[i * 3 + 5]) > p.Inward.Z - Near)
                    near.Add(x[(i * 3)..(i * 3 + 6)]);
        }
        float At(float x, float z)
        {
            double best = double.MaxValue, y = p.Inward.Y;
            foreach (var s in near)
                if (RoadTunnels.Nearest(s, 2, x, z, out double d, out double h) && d < best) (best, y) = (d, h);
            return (float)y;
        }
        // one profile down the middle, a road being level across: asked for thousands of times
        const float From = -5f, Step = 0.25f;
        var (inward, _) = Axes(p);
        var profile = new float[45];
        for (int k = 0; k < profile.Length; k++)
        {
            var q = Flat(p.Inward) + inward * (From + k * Step);
            profile[k] = At(q.X, q.Y);
        }
        return (x, z) =>
        {
            float t = Math.Clamp((new Vector2(x - p.Inward.X, z - p.Inward.Z).Dot(inward) - From) / Step, 0, profile.Length - 1.001f);
            int k = (int)t;
            return profile[k] + (profile[k + 1] - profile[k]) * (t - k);
        };
    }
}
