using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

public static partial class BuildingMeshBuilder
{
    private const float SlabRadius = 0.34f, SlabThickness = 0.08f, PostHalf = 0.12f;

    /// <summary>
    /// A granary's stilts (#2283, <see cref="RegionalLook.Granary"/>): a post at each corner of the solid's foot and every
    /// <see cref="Granaries.PostPitch"/> or less between, each capped by a round stone slab (a hexagon) wider than the post:
    /// the "mushrooms" (Stadelplatten) that keep the mice from the grain. They stand on the wall's line, half out of it,
    /// so they show in front of the dark gap. 26 triangles a post (the slab's underside is under the eye from the street
    /// and left out): Isérables' 55 granaries cost about 13 k. Not collided: the solid's box is.
    /// </summary>
    private static void AppendGranary(Building b, FacadeSink sink)
    {
        var posts = Granaries.Posts(b);
        var stone = new Color(0.56f, 0.55f, 0.52f).SrgbToLinear();
        var wood = new Color(0.30f, 0.22f, 0.15f).SrgbToLinear();
        float slabTop = b.MinY + Granaries.Stilts, slabBottom = slabTop - SlabThickness;
        foreach (var p in posts)
        {
            // the post: a square larch stump from the ground to the slab
            Prism(sink, p, 4, PostHalf * 1.41421356f, b.MinY - 0.2f, slabBottom, wood, top: false, bottom: false);
            // the slab: a hexagon, its top and edge
            Prism(sink, p, 6, SlabRadius, slabBottom, slabTop, stone, top: true, bottom: false);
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
