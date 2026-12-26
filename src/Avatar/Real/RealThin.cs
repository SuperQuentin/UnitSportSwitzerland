using Godot;

namespace UnitSport.Avatar.Real;

/// <summary>
/// A realistic figure's triangles for a person some thirty pixels high (#309): its coarsest level has 2.5k, each smaller than a pixel
/// there, and a graphics card pays for four pixels of the figure's shader for every one. The vertices that lie together in a hand's width,
/// on the same bone, of the same kind and colour, become the one nearest their middle; what is left without an area goes.
/// </summary>
internal static class RealThin
{
    /// <summary>The edge length it is drawn from (as <see cref="RealMesh.Edge"/>'s): about 40 m on a full screen, where street people are baked copies.</summary>
    public const float Edge = 0.042f;
    private const float Cell = 0.06f;

    public static int[] Of(List<int> tri, List<Vector3> p, List<Color> colour, List<Vector4> mark, List<int> bones, List<float> weights)
    {
        var groups = new Dictionary<(int, int, int, int, int, int), (Vector3 Sum, int Count, int Best, float Off)>();
        var keyOf = new Dictionary<int, (int, int, int, int, int, int)>();
        foreach (int v in tri)
        {
            if (keyOf.ContainsKey(v)) continue;
            var key = keyOf[v] = Key(v);
            var g = groups.GetValueOrDefault(key);
            groups[key] = (g.Sum + p[v], g.Count + 1, v, float.MaxValue);
        }
        foreach (var (v, key) in keyOf)
        {
            var g = groups[key];
            float off = p[v].DistanceSquaredTo(g.Sum / g.Count);
            // (of two as near, the first drawn: the same mesh every time)
            if (off < g.Off || off == g.Off && v < g.Best) groups[key] = (g.Sum, g.Count, v, off);
        }
        var seen = new HashSet<(int, int, int)>();
        var o = new List<int>(tri.Count / 3);
        for (int i = 0; i + 2 < tri.Count; i += 3)
        {
            // lids, brows, lips and teeth are far under a pixel
            if (Kind(tri[i]) is (int)RealKind.Brow or (int)RealKind.Mouth) continue;
            int a = groups[keyOf[tri[i]]].Best, b = groups[keyOf[tri[i + 1]]].Best, c = groups[keyOf[tri[i + 2]]].Best;
            if (a == b || b == c || c == a) continue;
            // the same triangle, whichever corner it starts at
            var turn = a < b && a < c ? (a, b, c) : b < c ? (b, c, a) : (c, a, b);
            if (!seen.Add(turn)) continue;
            o.Add(a); o.Add(b); o.Add(c);
        }
        return o.ToArray();

        int Kind(int v) => v < mark.Count ? -Mathf.RoundToInt(mark[v].W) : 0;

        (int, int, int, int, int, int) Key(int v)
        {
            int bone = 0;
            float most = 0f;
            for (int k = v * 4; k < v * 4 + 4 && k < weights.Count; k++)
                if (weights[k] > most) (most, bone) = (weights[k], bones[k]);
            // the trunk's bones lie four centimetres apart: three count as one
            if (bone >= RealBody.Trunk0 && bone < RealBody.ArmL) bone = RealBody.Trunk0 + (bone - RealBody.Trunk0) / 3 * 3;
            var c = colour[v].LinearToSrgb();
            int look = (int)(c.R * 5.99f) | (int)(c.G * 5.99f) << 3 | (int)(c.B * 5.99f) << 6 | Mathf.RoundToInt((1f - colour[v].A) * 255f) << 9;
            return (Mathf.FloorToInt(p[v].X / Cell), Mathf.FloorToInt(p[v].Y / Cell), Mathf.FloorToInt(p[v].Z / Cell), bone, Kind(v), look);
        }
    }
}
