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
        // the cell a metre past the end, on the sidewalk's outer side (z 105: ribbon edge 103, 2 m wide; the cell beside the road
        // keeps the road's clearance), and under the ramp
        foreach (int x in (ReadOnlySpan<int>)[121, 120, 99, 100])
            Assert.InRange(At(map, x, 105), Road - 0.05f, Road);
        // the carriageway past the end is the road's as before (lowered by the clearance)
        Assert.True(At(map, 121, 100) < Road - 0.1f);
    }

    [Fact]
    public void The_ground_past_a_wall_end_is_the_hillsides()
    {
        // a fill wall along the outer side past the end, its foot 2 m down: the end's face runs down to it, the ground
        // past it is not raised to the slab (it stood there as a wedge in front of the wall)
        var wall = new RoadLinearProp
        {
            Type = LinearPropType.RetainingWallFill, Points = [120.2f, Road - 2f, 105.2f, 2.1f, 130f, Road - 2f, 105.2f, 2.1f],
        };
        var tile = new RoadTile { Segments = [Street(100, 120)], LinearProps = [wall] };
        Assert.Equal(SidewalkEnds.EndKind.Wall, SidewalkEnds.Of(tile).At(0, right: true, atStart: false)!.Value.Kind);
        var map = Drawn(tile);
        var free = Drawn(Tile(Street(100, 120)));
        Assert.True(At(map, 122, 104) < At(free, 122, 104) - 0.5f, $"past the wall end {At(map, 122, 104)}, past a free end {At(free, 122, 104)}");
    }

    /// <summary>A leaf's bare lattice on cells x0..x1 by 90..120, at <paramref name="height"/>(x, z), and the drawn ground blended on it.</summary>
    private static float[] OnLeaf(RoadTile tile, Func<int, int, float> height, int x1 = 140)
    {
        var v = new List<float>();
        for (int z = 90; z <= 120; z++)
            for (int x = 80; x <= x1; x++) v.AddRange([x, height(x, z), z]);
        var map = new float[N * N];
        Array.Fill(map, float.NaN);
        for (int z = 90; z <= 120; z++)
            for (int x = 80; x <= 140; x++) map[z * N + x] = height(x, z);
        TerrainMeshBuilder.ApplyRoadBlend(map, TerrainMeshBuilder.ComputeRoadBlend(tile, ground: new TerrainMeshBuilder.BareGround(v.ToArray(), x1 - 80 + 1, 0)), 0);
        return map;
    }

    /// <summary>The tile with no end held at all: the ground as main had it.</summary>
    private static RoadTile Unended(params RoadSegment[] segs)
    {
        var tile = Tile(segs);
        SidewalkEnds.Adopt(tile, SidewalkEnds.Plan.None, (x, y, z) => (x, y, z));
        return tile;
    }

    [Fact]
    public void On_a_leaf_the_ground_past_an_end_runs_out_at_one_in_three()
    {
        // a lawn 1.5 m under the road: held just under the road for a metre, then falling 1:3 ahead and outward
        var map = OnLeaf(Tile(Street(100, 120)), (_, _) => Ground);
        float held = Road - 0.03f;
        Assert.InRange(At(map, 121, 105), held - 0.01f, held + 0.01f);
        Assert.InRange(At(map, 124, 105), held - 1f - 0.02f, held - 1f + 0.02f);
        Assert.InRange(At(map, 122, 108), held - (1 + 2.5f) / 3f - 0.02f, held - (1 + 2.5f) / 3f + 0.02f);   // band to z 105.5
        // and where the slope meets the lawn, the lawn's own
        Assert.Equal(Ground, At(map, 126, 105), 3);
    }

    [Fact]
    public void On_a_leaf_an_ends_hold_never_raises_the_ground_more_than_a_metre_and_a_half()
    {
        // past the end the ground falls away a metre per metre: the slope steepens so no vertex is raised more than 1.5 m
        float Fall(int x, int z) => x <= 120 ? Road - 0.5f : Road - 0.5f - (x - 120);
        var map = OnLeaf(Tile(Street(100, 120)), Fall);
        var none = OnLeaf(Unended(Street(100, 120)), Fall);   // the road's own slopes, which may raise it more
        for (int x = 121; x <= 127; x++)
            for (int z = 104; z <= 110; z++)   // z 103 is the road's own edge
                Assert.True(At(map, x, z) <= Math.Max(At(none, x, z), Fall(x, z) + (float)TerrainMeshBuilder.MostHoldRaiseM) + 0.02f,
                    $"{x},{z}: {At(map, x, z)}, unheld {At(none, x, z)}, ground {Fall(x, z)}");
        Assert.InRange(At(map, 121, 105), Road - 0.04f, Road);   // the first metre still held
    }

    [Fact]
    public void On_a_leaf_an_end_over_a_drop_is_held_only_a_metre_and_a_half_up()
    {
        // the lawn 3 m under the road right past the end: the level band itself is held 1.5 m over it, the drop left at the face
        Func<int, int, float> drop = (x, _) => x <= 120 ? Ground : Road - 3f;
        var map = OnLeaf(Tile(Street(100, 120)), drop);
        var none = OnLeaf(Unended(Street(100, 120)), drop);
        float want = Math.Max(At(none, 121, 105), Road - 3f + 1.5f);
        Assert.InRange(At(map, 121, 105), want - 0.02f, want + 0.02f);
    }

    [Fact]
    public void Past_an_end_the_cell_beside_the_road_keeps_its_clearance()
    {
        // the ground a cell from the carriageway past the end is not held: the road's clearance lowers it as anywhere along it
        // the road carries on past the end without a sidewalk
        var map = Drawn(Tile(Street(100, 120), Street(120, 140, sidewalkDm: 0)));
        var none = Drawn(Unended(Street(100, 120), Street(120, 140, sidewalkDm: 0)));
        Assert.Equal(At(none, 123, 104), At(map, 123, 104), 3);
        Assert.True(At(map, 123, 105) > At(none, 123, 105) + 0.3f, $"held {At(map, 123, 105)}, unheld {At(none, 123, 105)}");
    }

    [Fact]
    public void On_a_leaf_an_end_at_its_edge_keeps_the_ground_as_the_leaf_beside_it_does()
    {
        // the leaf's lattice stops a metre past the end: it cannot see all the end's reach, so neither leaf holds it
        var map = OnLeaf(Tile(Street(100, 120)), (_, _) => Ground, x1: 121);
        var none = OnLeaf(Unended(Street(100, 120)), (_, _) => Ground, x1: 121);
        Assert.Equal(At(none, 121, 105), At(map, 121, 105), 3);
        Assert.True(At(map, 121, 105) < Road - 0.5f, $"{At(map, 121, 105)}");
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
        Assert.InRange(At(map, 121, 105), Road + Kerb - 0.08f - 0.01f, Road + Kerb);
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
        float t = end - c, there = At(map, c, 105) * (1 - t) + At(map, c + 1, 105) * t;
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
