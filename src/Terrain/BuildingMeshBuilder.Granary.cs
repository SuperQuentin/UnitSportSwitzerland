using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// The gap a Valais granary stands over (#2283), metres from the solid's foot to the top of its stone slabs: the shader
    /// draws the wall dark below it (<c>GRANARY_STILTS</c> in building.gdshaderinc), the posts and slabs here stand in it.
    /// </summary>
    public const float GranaryStilts = 1.0f;

    /// <summary>The most a granary's posts stand apart along a wall, metres (Stadel and Mazot: 1.2-2.5 m).</summary>
    public const float GranaryPostPitch = 2.2f;

    private const float SlabRadius = 0.34f, SlabThickness = 0.08f, PostHalf = 0.12f;

    /// <summary>
    /// A granary's stilts (#2283, <see cref="RegionalLook.Granary"/>): a post at each corner of the solid's foot and every
    /// <see cref="GranaryPostPitch"/> or less between, each capped by a round stone slab (a hexagon) wider than the post:
    /// the "mushrooms" (Stadelplatten) that keep the mice from the grain. They stand on the wall's line, half out of it,
    /// so they show in front of the dark gap. 26 triangles a post (the slab's underside is under the eye from the street
    /// and left out): Isérables' 55 granaries cost about 13 k. Not collided: the solid's box is.
    /// </summary>
    private static void AppendGranary(Building b, FacadeSink sink)
    {
        var posts = GranaryPosts(b);
        var stone = new Color(0.56f, 0.55f, 0.52f).SrgbToLinear();
        var wood = new Color(0.30f, 0.22f, 0.15f).SrgbToLinear();
        float slabTop = b.MinY + GranaryStilts, slabBottom = slabTop - SlabThickness;
        foreach (var p in posts)
        {
            // the post: a square larch stump from the ground to the slab
            Prism(sink, p, 4, PostHalf * 1.41421356f, b.MinY - 0.2f, slabBottom, wood, top: false, bottom: false);
            // the slab: a hexagon, its top and edge
            Prism(sink, p, 6, SlabRadius, slabBottom, slabTop, stone, top: true, bottom: false);
        }
    }

    /// <summary>
    /// Where a granary's posts stand: the corners of the rectangle round the solid's foot (along its longest foot edge;
    /// granaries are rectangles) and evenly between them along each side, no more than <see cref="GranaryPostPitch"/>
    /// apart: 6 to 10 posts, as a Raccard has. Plan points at the foot's height. The surveyed foot is cut into many short
    /// edges, so posts on its own corners came to 14 a granary.
    /// </summary>
    public static List<Vector3> GranaryPosts(Building b)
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
            int spans = Math.Max(1, (int)MathF.Ceiling((q - p).Length() / GranaryPostPitch));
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

    // an upright prism round (centre.X, centre.Z): `sides` faces at `radius` (corner distance), from y0 to y1, its top
    // and bottom caps on request; a square post is turned 45 degrees so its faces lie along the axes
    private static void Prism(FacadeSink sink, Vector3 centre, int sides, float radius, float y0, float y1, Color color,
        bool top, bool bottom)
    {
        color.A = 1f;
        var side = color * 0.9f;
        side.A = 1f;
        var under = color * 0.72f;
        under.A = 1f;
        float turn = sides == 4 ? Mathf.Pi / 4f : Mathf.Pi / sides;
        Vector3 Corner(int i, float y)
        {
            float a = turn + i * Mathf.Tau / sides;
            return new Vector3(centre.X + radius * MathF.Cos(a), y, centre.Z + radius * MathF.Sin(a));
        }
        for (int i = 0; i < sides; i++)
        {
            var p0 = Corner(i, y0);
            var p1 = Corner(i + 1, y0);
            var mid = (p0 + p1) * 0.5f;
            var out_ = new Vector3(mid.X - centre.X, 0f, mid.Z - centre.Z).Normalized();
            Face(sink, p0, p1, Corner(i + 1, y1), Corner(i, y1), out_, side, Plain);
        }
        // the caps as fans of quads (two corners and the middle twice: a triangle drawn as a degenerate quad would cost
        // the same six vertices, so pairs of corners share a quad with the middle)
        for (int i = 0; i < sides; i += 2)
        {
            if (top) Face(sink, new Vector3(centre.X, y1, centre.Z), Corner(i, y1), Corner(i + 1, y1), Corner(i + 2, y1), Vector3.Up, color, Plain);
            if (bottom) Face(sink, new Vector3(centre.X, y0, centre.Z), Corner(i, y0), Corner(i + 1, y0), Corner(i + 2, y0), Vector3.Down, under, Plain);
        }
    }
}
