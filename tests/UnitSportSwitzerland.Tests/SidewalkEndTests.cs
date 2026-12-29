using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3355: where a raised sidewalk just stops, its end face runs as deep as its skirt and the road blend
/// holds the ground past it up to just under its top, uncleared, so the drawn ground meets the face
/// instead of leaving a third of a metre of air under it. A side carried on by the next piece, or
/// ending at a crossing's lowered kerb, is as before.
/// </summary>
public class SidewalkEndTests
{
    private const float Road = 400f, Kerb = 0.12f, Ground = 398.5f;
    private const int N = ChunkFormat.GridSize;

    /// <summary>A straight street along +X from <paramref name="x0"/> to <paramref name="x1"/> at z 100, a 2 m sidewalk on its right (+Z).</summary>
    private static RoadSegment Street(float x0, float x1, RoadAttrFlags flags = RoadAttrFlags.Urban, byte sidewalkDm = 20)
    {
        const int n = 5;
        var pts = new float[n * 3];
        for (int i = 0; i < n; i++) (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = (x0 + (x1 - x0) * i / (n - 1), Road, 100f);
        return new RoadSegment
        {
            Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 6f, Points = pts,
            Attributes = new RoadAttributes(Flags: flags, WidthCm: 600, Right: new RoadSide(SidewalkDm: sidewalkDm, KerbCm: sidewalkDm > 0 ? (byte)12 : (byte)0)),
        };
    }

    private static RoadTile Tile(params RoadSegment[] segs) => new() { Segments = segs.ToList() };

    /// <summary>The drawn ground of a flat field lying <see cref="Ground"/> under the tile's roads.</summary>
    private static float[] Drawn(RoadTile tile)
    {
        var map = new float[N * N];
        Array.Fill(map, Ground);
        TerrainMeshBuilder.ApplyRoadBlend(map, TerrainMeshBuilder.ComputeRoadBlend(tile), TerrainMeshBuilder.VisualBlendClearance);
        return map;
    }

    private static float At(float[] map, int x, int z) => map[z * N + x];

    [Fact]
    public void The_ground_past_a_ramped_end_is_held_just_under_the_road()
    {
        var map = Drawn(Tile(Street(100, 120)));
        // the cell a metre past the end, in the middle of the sidewalk (z 104: ribbon edge 103, 2 m wide), and under the ramp
        foreach (int x in (ReadOnlySpan<int>)[121, 120, 99, 100])
            Assert.InRange(At(map, x, 104), Road - 0.05f, Road);
        // the carriageway past the end is the road's as before (lowered by the clearance)
        Assert.True(At(map, 121, 100) < Road - 0.1f);
    }

    [Fact]
    public void A_side_carried_on_holds_no_ground_at_the_joint()
    {
        var two = Drawn(Tile(Street(100, 120), Street(120, 140)));
        // under the slab at the joint: the road's height, cleared, as anywhere along it
        Assert.True(At(two, 120, 104) < Road - 0.2f, $"{At(two, 120, 104)}");
    }

    [Fact]
    public void The_ground_past_a_standing_end_is_held_just_under_its_top()
    {
        // a gap's end keeps its height (SidewalkEnds): the ground past it a kerb higher than the road's
        var map = Drawn(Tile(Street(100, 120), Street(120, 122, sidewalkDm: 0), Street(122, 140)));
        Assert.InRange(At(map, 121, 104), Road + Kerb - 0.08f - 0.01f, Road + Kerb);
    }

    [Theory]
    [InlineData(120f)]
    [InlineData(120.5f)]
    [InlineData(120.9f)]
    public void A_standing_end_face_reaches_the_held_ground(float end)
    {
        var tile = Tile(Street(100, end), Street(end, end + 2, sidewalkDm: 0), Street(end + 2, end + 20));
        var v = new List<Vector3>();
        RoadStreetBuilder.Append(tile, new bool[StreetGround.Cells * StreetGround.Cells], v, new List<Color>(), new List<Vector2>(), new List<Vector2>(), new List<int>());
        var face = v.Where(p => Math.Abs(p.X - end) < 0.01f && p.Z > 103.01f && p.Z < 105.01f).ToList();
        Assert.NotEmpty(face);
        float foot = face.Min(p => p.Y);
        Assert.True(foot <= Road + Kerb - 0.59f, $"the end face stops {Road + Kerb - foot} m under the top");
        // and the drawn ground across the end (between its two lattice cells) lies no deeper than a kerb under the top
        var map = Drawn(tile);
        int c = (int)MathF.Floor(end);
        float t = end - c, there = At(map, c, 104) * (1 - t) + At(map, c + 1, 104) * t;
        Assert.InRange(there, Road + Kerb - Kerb - 0.01f, Road + Kerb);
    }

    [Fact]
    public void An_end_at_a_crossings_lowered_kerb_is_still_open()
    {
        var faces = RoadStreetBuilder.BuildCollisionFaces(Tile(Street(100, 120), Street(120, 124, RoadAttrFlags.Urban | RoadAttrFlags.LoweredKerbs)));
        // the kerbed side's end face from the road up to its top, at the joint
        Assert.Contains(faces, p => Math.Abs(p.X - 120f) < 0.01f && p.Z > 103.01f && Math.Abs(p.Y - Road) < 0.001f);
    }
}
