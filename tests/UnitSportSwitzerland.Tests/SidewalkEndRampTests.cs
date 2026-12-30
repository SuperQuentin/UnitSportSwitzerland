using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3355: a raised sidewalk that just stops ramps down to the road over its last metre (a third of a short one), a skirt
/// under its end, in the drawn slab and its collision alike, and what stands or walks on it takes the same height; where
/// it meets another sidewalk, a crossing's lowered kerb, the other end of a gap or a fill wall it keeps its full height.
/// </summary>
public class SidewalkEndRampTests
{
    private const float Road = 400f, Kerb = 0.12f;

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

    /// <summary>The highest collision point of the sidewalk (z past the ribbon's edge) within <paramref name="r"/> of x.</summary>
    private static float TopNear(Vector3[] faces, float x, float r = 0.03f)
    {
        float top = float.NegativeInfinity;
        foreach (var v in faces) if (Math.Abs(v.X - x) <= r && v.Z > 103.01f) top = Math.Max(top, v.Y);
        return top;
    }

    private static List<Vector3> Mesh(RoadTile tile)
    {
        var v = new List<Vector3>();
        RoadStreetBuilder.Append(tile, new bool[StreetGround.Cells * StreetGround.Cells], v, new List<Color>(), new List<Vector2>(), new List<Vector2>(), new List<int>());
        return v;
    }

    // a ramp's tip lies just under the road, into the ground held there
    private static void OnRoad(float y) => Assert.InRange(y, Road - SidewalkEnds.RampSink - 0.001f, Road - SidewalkEnds.RampSink + 0.005f);
    private static void Full(float y) => Assert.InRange(y, Road + Kerb - 0.005f, Road + Kerb + 0.005f);

    [Fact]
    public void A_free_end_lies_at_the_road_and_climbs_over_a_metre_and_a_half()
    {
        var tile = Tile(Street(0, 20));
        var faces = RoadStreetBuilder.BuildCollisionFaces(tile);
        OnRoad(TopNear(faces, 0));
        OnRoad(TopNear(faces, 20));
        Full(TopNear(faces, SidewalkEnds.RampM));
        Full(TopNear(faces, 20 - SidewalkEnds.RampM));
        // never steeper than the kerb over the ramp's length
        foreach (var v in faces)
            if (v.Z > 103.01f && v.X < SidewalkEnds.RampM - 0.01f)
                Assert.True(v.Y - Road <= SidewalkEnds.Ramped(Kerb, v.X / SidewalkEnds.RampM) + 0.005f, $"collision at x {v.X} is {v.Y - Road} up");
        Assert.Equal(SidewalkEnds.EndKind.Ramp, SidewalkEnds.Of(tile).At(0, right: true, atStart: true)!.Value.Kind);
    }

    [Fact]
    public void A_free_end_has_a_skirt_under_it_not_a_face_above_the_road()
    {
        var v = Mesh(Tile(Street(0, 20)));
        var atEnd = v.Where(p => Math.Abs(p.X) < 0.01f && p.Z > 103.01f).ToList();
        Assert.NotEmpty(atEnd);
        Assert.True(atEnd.Max(p => p.Y) <= Road + 0.005f, $"the end stands {atEnd.Max(p => p.Y) - Road} m over the road");
        Assert.True(atEnd.Min(p => p.Y) <= Road - 0.5f, "a skirt reaches into the ground past the end");
    }

    [Fact]
    public void What_stands_on_the_ramp_takes_the_slabs_height()
    {
        var tile = Tile(Street(0, 20));
        var plan = SidewalkEnds.Of(tile);
        var faces = RoadStreetBuilder.BuildCollisionFaces(tile);
        // the sidewalk's middle (z 104), at points along the ramp: the plan's lift is the collision's top
        foreach (float x in (ReadOnlySpan<float>)[0f, 0.25f, 0.5f, 0.75f, 1f, 1.49f, 2f, 10f])
        {
            float lift = plan.LiftAt(x, 104f, Kerb), want = SidewalkEnds.Ramped(Kerb, Math.Min(1f, x / SidewalkEnds.RampM));
            Assert.InRange(lift, want - 0.005f, want + 0.005f);
        }
        // and off the sidewalk, or past its end, nothing changes
        Assert.Equal(Kerb, plan.LiftAt(10f, 104f, Kerb));
        Assert.Equal(Kerb, plan.LiftAt(-3f, 104f, Kerb));
        Assert.NotEmpty(faces);
    }

    [Fact]
    public void A_sidewalk_carried_on_keeps_its_height_at_the_joint()
    {
        var faces = RoadStreetBuilder.BuildCollisionFaces(Tile(Street(0, 20), Street(20, 40)));
        Full(TopNear(faces, 20));
        OnRoad(TopNear(faces, 0));
        OnRoad(TopNear(faces, 40));
    }

    [Fact]
    public void An_end_at_a_crossings_lowered_kerb_keeps_its_height()
    {
        // the crossing's piece ends the kerbed side (#711) but stands raised itself: no dip between the two
        var tile = Tile(Street(0, 20), Street(20, 24, RoadAttrFlags.Urban | RoadAttrFlags.LoweredKerbs));
        var faces = RoadStreetBuilder.BuildCollisionFaces(tile);
        Full(faces.Where(p => p.X > 19.7f && p.X < 19.95f && p.Z > 103.01f).Max(p => p.Y));
        Assert.Equal(SidewalkEnds.EndKind.Face, SidewalkEnds.Of(tile).At(0, right: true, atStart: false)!.Value.Kind);
    }

    [Fact]
    public void A_short_side_ramps_over_a_third_of_its_length_at_each_end()
    {
        var faces = RoadStreetBuilder.BuildCollisionFaces(Tile(Street(0, 1.5f)));
        OnRoad(TopNear(faces, 0));
        OnRoad(TopNear(faces, 1.5f));
        Full(TopNear(faces, 0.5f));
        Full(TopNear(faces, 1.0f));
    }

    [Fact]
    public void The_two_ends_of_a_gap_keep_their_height()
    {
        // a 2 m station with no sidewalk between two (a house at the kerb): neither end ramps down to rise again
        var tile = Tile(Street(0, 20), Street(20, 22, sidewalkDm: 0), Street(22, 42));
        var plan = SidewalkEnds.Of(tile);
        Assert.Equal(SidewalkEnds.EndKind.Face, plan.At(0, right: true, atStart: false)!.Value.Kind);
        Assert.Equal(SidewalkEnds.EndKind.Face, plan.At(2, right: true, atStart: true)!.Value.Kind);
        Assert.Equal(SidewalkEnds.EndKind.Ramp, plan.At(0, right: true, atStart: true)!.Value.Kind);
        var faces = RoadStreetBuilder.BuildCollisionFaces(tile);
        Full(faces.Where(p => p.X > 19.7f && p.X < 19.95f && p.Z > 103.01f).Max(p => p.Y));
    }

    [Fact]
    public void An_end_over_a_fill_wall_stays_level_and_its_face_reaches_the_walls_foot()
    {
        // a fill wall along the street's outer side past the end, its foot 2 m down
        var wall = new RoadLinearProp
        {
            Type = LinearPropType.RetainingWallFill, Points = [20.2f, Road - 2f, 105.2f, 2.1f, 30f, Road - 2f, 105.2f, 2.1f],
        };
        var tile = new RoadTile { Segments = [Street(0, 20)], LinearProps = [wall] };
        var end = SidewalkEnds.Of(tile).At(0, right: true, atStart: false)!.Value;
        Assert.Equal(SidewalkEnds.EndKind.Wall, end.Kind);
        Full(TopNear(RoadStreetBuilder.BuildCollisionFaces(tile), 19.88f, 0.05f));
        var face = Mesh(tile).Where(p => Math.Abs(p.X - 20f) < 0.01f && p.Z > 103.01f).ToList();
        Assert.True(face.Min(p => p.Y) <= Road - 2f, $"the face stops at {face.Min(p => p.Y)}");
    }

    [Fact]
    public void A_copys_plan_is_the_tiles_moved_with_it()
    {
        // the leaf blend's neighbour copies (#3355): turned a quarter, lifted 3 m and shifted, the plan follows
        var tile = Tile(Street(0, 20));
        var copy = Tile(Street(0, 20));
        static (float, float, float) Move(float x, float y, float z) => (300f - z, y + 3f, x + 50f);
        SidewalkEnds.Adopt(copy, SidewalkEnds.Of(tile), Move);
        var a = SidewalkEnds.Of(tile).At(0, right: true, atStart: false)!.Value;
        var b = SidewalkEnds.Of(copy).At(0, right: true, atStart: false)!.Value;
        Assert.Equal(a.Kind, b.Kind);
        Assert.Equal(a.Length, b.Length);
        var (x, y, z) = Move(a.X, a.Y, a.Z);
        Assert.Equal((x, y, z), (b.X, b.Y, b.Z));
        Assert.Equal(-a.OutZ, b.OutX, 4);
        Assert.Equal(a.OutX, b.OutZ, 4);
        float back = SidewalkEnds.Of(tile).LiftAt(19f, 104f, Kerb);
        Assert.InRange(back, 0.01f, Kerb - 0.01f);   // on the ramp
        var (mx, _, mz) = Move(19f, Road, 104f);
        Assert.Equal(back, SidewalkEnds.Of(copy).LiftAt(mx, mz, Kerb), 4);
    }
}
