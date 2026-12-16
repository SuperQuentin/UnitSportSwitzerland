using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A Valais granary's stilts (#2283, <see cref="RegionalLook.Granary"/>): where its posts stand and how high the gap is. The
/// building mesh draws them (<c>BuildingMeshBuilder.AppendGranary</c>), the shader the dark gap behind them.
/// </summary>
public static class Granaries
{
    /// <summary>
    /// The gap a Valais granary stands over (#2283), metres from the solid's foot to the top of its stone slabs: the shader
    /// draws the wall dark below it (<c>GRANARY_STILTS</c> in building.gdshaderinc), the posts and slabs here stand in it.
    /// </summary>
    public const float Stilts = 1.0f;

    /// <summary>The most a granary's posts stand apart along a wall, metres (Stadel and Mazot: 1.2-2.5 m).</summary>
    public const float PostPitch = 2.2f;

    /// <summary>
    /// Where a granary's posts stand: the corners of the rectangle round the solid's foot (along its longest foot edge;
    /// granaries are rectangles) and evenly between them along each side, no more than <see cref="PostPitch"/>
    /// apart: 6 to 10 posts, as a Raccard has. Plan points at the foot's height. The surveyed foot is cut into many short
    /// edges, so posts on its own corners came to 14 a granary.
    /// </summary>
    public static List<Vector3> Posts(Building b)
    {
        var posts = new List<Vector3>();
        float foot = b.MinY + 0.25f;
        var points = new List<Vector2>();
        Vector2 axis = Vector2.Zero;
        float longest = 0f;
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            float len = n.Length();
            if (len < 1e-6f || Mathf.Abs(n.Y / len) > 0.3f) continue; // walls only
            Edge(a, c); Edge(c, d); Edge(d, a);
        }
        if (points.Count < 3 || longest < 0.5f) return posts;
        axis /= longest;
        var across = new Vector2(-axis.Y, axis.X);
        float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
        foreach (var p in points)
        {
            float u = p.Dot(axis), v = p.Dot(across);
            u0 = Mathf.Min(u0, u); u1 = Mathf.Max(u1, u); v0 = Mathf.Min(v0, v); v1 = Mathf.Max(v1, v);
        }
        // the four sides, each from its corner to the next, the next corner left to the next side
        Span<Vector2> corners = stackalloc Vector2[] { new(u0, v0), new(u1, v0), new(u1, v1), new(u0, v1) };
        for (int s = 0; s < 4; s++)
        {
            var p = corners[s];
            var q = corners[(s + 1) % 4];
            int spans = Math.Max(1, (int)MathF.Ceiling((q - p).Length() / PostPitch));
            for (int i = 0; i < spans; i++)
            {
                var m = p.Lerp(q, i / (float)spans);
                var w = axis * m.X + across * m.Y;
                posts.Add(new Vector3(w.X, b.MinY, w.Y));
            }
        }
        return posts;

        void Edge(Vector3 p, Vector3 q)
        {
            if (p.Y > foot || q.Y > foot) return;
            points.Add(new Vector2(p.X, p.Z));
            var flat = new Vector2(q.X - p.X, q.Z - p.Z);
            float len = flat.Length();
            if (len <= longest) return;
            longest = len;
            axis = flat;
        }
    }
}
