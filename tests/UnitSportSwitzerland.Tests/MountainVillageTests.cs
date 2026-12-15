using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Mountain villages (#2283, Street life S11): which farm buildings are granaries, barns or rustici, a granary's posts, the
/// mountain dressing region, the tall woodpiles, steps on steep footpaths and walls along steep lanes.
/// </summary>
public sealed class MountainVillageTests
{
    private static float[] Box(float x0, float x1, float z0, float z1, float y0, float top)
    {
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange(new[] { a.X, a.Y, a.Z, c.X, c.Y, c.Z, b.X, b.Y, b.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 f) { Tri(a, b, c); Tri(a, c, f); }
        Quad(new(x0, y0, z1), new(x1, y0, z1), new(x1, top, z1), new(x0, top, z1));
        Quad(new(x1, y0, z0), new(x0, y0, z0), new(x0, top, z0), new(x1, top, z0));
        Quad(new(x0, y0, z0), new(x0, y0, z1), new(x0, top, z1), new(x0, top, z0));
        Quad(new(x1, y0, z1), new(x1, y0, z0), new(x1, top, z0), new(x1, top, z1));
        Quad(new(x0, top, z1), new(x1, top, z1), new(x1, top, z0), new(x0, top, z0));
        return t.ToArray();
    }

    private static Building Farm(float w, float d, float h = 6f, ushort year = 0, BuildingKind kind = BuildingKind.Agricultural) =>
        new() { Kind = kind, YearBuilt = year, MinY = 1100f, MaxY = 1100f + h, Triangles = Box(0, w, 0, d, 1100f, 1100f + h) };

    [Fact]
    public void A_Valais_farm_building_is_a_granary_when_small_and_a_barn_when_big()
    {
        Assert.Equal(30f, RegionalLooks.PlanArea(Farm(5, 6)), 2);
        Assert.Equal(RegionalLook.Granary, RegionalLooks.Of(RegionalLook.DarkChalet, Farm(5, 6), true, 1));
        Assert.Equal(RegionalLook.Barn, RegionalLooks.Of(RegionalLook.DarkChalet, Farm(12, 9), true, 1));
        // an annex (a woodshed, a Mazot with no GWR class) the same
        Assert.Equal(RegionalLook.Granary, RegionalLooks.Of(RegionalLook.DarkChalet, Farm(4, 4, kind: BuildingKind.Annex), true, 1));
        // the chalet cantons' farm buildings are barns at any size; Ticino's are rustici
        Assert.Equal(RegionalLook.Barn, RegionalLooks.Of(RegionalLook.Chalet, Farm(5, 6), true, 1));
        Assert.Equal(RegionalLook.Rustico, RegionalLooks.Of(RegionalLook.TicinoStone, Farm(5, 6), true, 1));
        // a new farm shed is a steel hall, and a flat roof no farm building of the old village
        Assert.NotEqual(RegionalLook.Granary, RegionalLooks.Of(RegionalLook.DarkChalet, Farm(5, 6, year: 1995), true, 1));
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.DarkChalet, Farm(5, 6), false, 1));
        // outside a mountain village, nothing
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.None, Farm(5, 6), true, 1));
    }

    [Fact]
    public void Granaries_barns_and_rustici_have_slab_roofs_by_age_and_ride_in_the_wall_alpha()
    {
        Assert.True(RegionalLooks.StoneRoof(RegionalLook.Granary, 0));
        Assert.True(RegionalLooks.StoneRoof(RegionalLook.Barn, 1900));
        Assert.False(RegionalLooks.StoneRoof(RegionalLook.Barn, 1970));
        Assert.True(RegionalLooks.StoneRoof(RegionalLook.Rustico, 1975));
        foreach (var look in new[] { RegionalLook.Granary, RegionalLook.Barn, RegionalLook.Rustico })
        {
            int b = (int)MathF.Round(RegionalLooks.Alpha(look) * 255f);
            Assert.InRange(b, 248, 254);
            Assert.Equal((int)look, 255 - b);
            Assert.NotNull(RegionalLooks.Reach(look));
        }
    }

    [Fact]
    public void A_granary_stands_on_posts_at_its_corners_and_no_further_apart_than_the_pitch()
    {
        var g = Farm(5, 6);
        var posts = Granaries.Posts(g);
        Assert.InRange(posts.Count, 8, 12);
        foreach (var (x, z) in new[] { (0f, 0f), (5f, 0f), (5f, 6f), (0f, 6f) })
            Assert.Contains(posts, p => Mathf.Abs(p.X - x) < 0.01f && Mathf.Abs(p.Z - z) < 0.01f);
        Assert.All(posts, p => Assert.Equal(g.MinY, p.Y));
        // every post on the foot's rectangle, and each one's nearest neighbour within the pitch
        Assert.All(posts, p => Assert.True(Mathf.Abs(p.X) < 0.01f || Mathf.Abs(p.X - 5f) < 0.01f || Mathf.Abs(p.Z) < 0.01f || Mathf.Abs(p.Z - 6f) < 0.01f));
        Assert.All(posts, p => Assert.True(posts.Where(q => q != p).Min(q => q.DistanceTo(p)) <= Granaries.PostPitch + 0.01f));
    }

    [Fact]
    public void The_mountain_region_follows_the_chalet_stand_in_and_leaves_the_Jura_and_the_valley_floor()
    {
        Assert.Equal(DressRegion.Mountain, VillageSense.RegionOf("VS", new TileId(2585, 1112), 1100));   // Isérables
        Assert.Equal(DressRegion.Mountain, VillageSense.RegionOf("BE", new TileId(2645, 1164), 1034));   // Grindelwald
        Assert.Equal(DressRegion.Mountain, VillageSense.RegionOf("TI", new TileId(2700, 1130), 600));    // Valle Maggia
        Assert.Equal(DressRegion.Valais, VillageSense.RegionOf("VS", new TileId(2583, 1113), 480));      // Riddes
        Assert.Equal(DressRegion.Jura, VillageSense.RegionOf("VD", new TileId(2510, 1165), 1000));      // the Vallée de Joux
        Assert.True(VillagePlan.WoodShare(DressRegion.Mountain) > VillagePlan.WoodShare(DressRegion.Valais));
        for (float u = 0; u < 1; u += 0.01f)
        {
            Assert.NotEqual(DressKind.PicketFence, VillagePlan.FrontKind(DressRegion.Mountain, u));
            Assert.NotEqual(DressKind.WallFence, VillagePlan.FrontKind(DressRegion.Mountain, u));
        }
    }

    // ---- the dressing on a made-up steep village ------------------------------------------------------------------------

    private static readonly TileId Isérables = new(2585, 1112);

    // fourteen houses 20 m apart on a slope rising to the north (-z), 10 cm a metre
    private static (Building B, Plot Fp) House(float x, float z)
    {
        float x0 = x - 5, x1 = x + 5, z0 = z - 4, z1 = z + 4;
        var b = new Building { Kind = BuildingKind.House, MinY = 0, MaxY = 8, Triangles = [x0, 8, z0, x1, 8, z0, x1, 8, z1, x0, 8, z0, x1, 8, z1, x0, 8, z1] };
        return (b, new Plot(new Vector2(x, z), new Vector2(-1, 0), 10, 8, new Vector3(x, 0, z1), new Vector3(0, 0, 1), 1f));
    }

    private static float Slope(Vector2 p) => (600f - p.Y) * 0.1f;

    private static VillagePlan.VillageInput Steep(RoadTile roads)
    {
        var houses = Enumerable.Range(0, 14).Select(i => House(300 + i * 20, 480)).ToList();
        return new(Isérables, new BuildingTile { Id = Isérables, Buildings = houses.Select(h => h.B).ToList() },
            houses.Select(h => (Plot?)h.Fp).ToList(), roads, Slope, "VS", DressRegion.Mountain);
    }

    [Fact]
    public void A_steep_footpath_in_a_mountain_village_gets_steps_and_a_gentle_one_none()
    {
        // a footpath straight up the slope between the houses: 20 cm a metre (steps), and one across it (level: none)
        var roads = new RoadTile
        {
            Id = Isérables,
            Segments =
            [
                new RoadSegment { Class = RoadClass.Path, Width = 1.2f, Points = [410, 9, 510, 410, 11, 500, 410, 13, 490] },
                new RoadSegment { Class = RoadClass.Path, Width = 1.2f, Points = [300, 5, 550, 340, 5, 550] },
            ],
        };
        var items = VillagePlan.Plan(Steep(roads));
        var steps = items.Where(i => i.Kind == DressKind.Steps).ToList();
        Assert.Equal(2, steps.Count);
        Assert.All(steps, s => Assert.Equal(410f, s.At.X, 2));
        Assert.All(steps, s => Assert.Equal(200, s.Variant & 4095));       // 2 m up each 10 m stretch
        Assert.All(steps, s => Assert.Equal(120, s.Variant >> 12));        // as wide as the path
        // the same in another region: none
        var plateau = Steep(roads) with { Region = DressRegion.Valais };
        Assert.DoesNotContain(VillagePlan.Plan(plateau), i => i.Kind == DressKind.Steps);
    }

    [Fact]
    public void A_lane_above_a_drop_gets_a_parapet_and_below_a_bank_a_retaining_wall()
    {
        // a lane along the slope at z 520, the ground a step: 1.5 m lower just south of the lane's edge, 1.5 m higher north
        var roads = new RoadTile
        {
            Id = Isérables,
            Segments = [new RoadSegment { Class = RoadClass.Lane, Width = 3f, Points = [380, 8, 520, 410, 8, 520, 440, 8, 520] }],
        };
        float Step(Vector2 p) => p.Y > 521f ? 6.5f : p.Y < 519f ? 9.5f : 8f;
        var input = Steep(roads) with { Ground = Step };
        var walls = VillagePlan.Plan(input).Where(i => i.Kind == DressKind.RetainingWall).ToList();
        Assert.Equal(4, walls.Count);                                   // two stretches, both sides
        var parapets = walls.Where(w => w.At.Y > 520f).ToList();
        var banks = walls.Where(w => w.At.Y < 520f).ToList();
        Assert.Equal(2, parapets.Count);
        Assert.Equal(2, banks.Count);
        // the parapet stands from the low ground to half a metre over the lane; the bank's face from the lane up to the ground behind
        Assert.All(parapets, w => Assert.InRange(w.Variant & 4095, 190, 210));
        Assert.All(banks, w => Assert.InRange(w.Variant & 4095, 140, 160));
        Assert.All(walls, w => Assert.Equal(2048, w.Variant >> 12));     // a level lane: level walls
        // each faces the lane
        Assert.All(walls, w => Assert.True(MathF.Abs(MathF.Abs(w.Yaw) - (w.At.Y > 520f ? MathF.PI : 0f)) < 0.01f));
    }

    [Fact]
    public void A_wall_climbs_with_its_lane_and_keeps_off_a_footpath_crossing_it()
    {
        // the lane climbs 10 cm a metre eastwards, the ground beside it a step as above; a footpath crosses it at x 395
        static float LaneY(float x) => 8f + (x - 380f) * 0.1f;
        var roads = new RoadTile
        {
            Id = Isérables,
            Segments =
            [
                new RoadSegment { Class = RoadClass.Lane, Width = 3f, Points = [380, LaneY(380), 520, 410, LaneY(410), 520, 440, LaneY(440), 520] },
                new RoadSegment { Class = RoadClass.Path, Width = 1.2f, Points = [395, LaneY(395) - 2f, 540, 395, LaneY(395) + 2f, 500] },
            ],
        };
        float Ground(Vector2 p) => LaneY(p.X) + (p.Y > 521f ? -1.5f : p.Y < 519f ? 1.5f : 0f);
        var walls = VillagePlan.Plan(Steep(roads) with { Ground = Ground }).Where(i => i.Kind == DressKind.RetainingWall).ToList();
        Assert.True(walls.Count >= 4);
        foreach (var w in walls)
        {
            // along the lane (+X in plan for a face to the north, -X for one to the south): the rise its length's 10 %
            int rise = (w.Variant >> 12) - 2048;
            Assert.InRange(Math.Abs(rise), (int)(w.Length * 10f) - 2, (int)(w.Length * 10f) + 2);
            // its centreline clear of the footpath (0.6 m half width) by WallClear
            float x0 = w.At.X - w.Length * 0.5f, x1 = w.At.X + w.Length * 0.5f;
            Assert.True(x1 <= 395f - 0.6f - VillagePlan.WallClear + 0.01f || x0 >= 395f + 0.6f + VillagePlan.WallClear - 0.01f,
                $"a wall over the footpath: {x0:F1}..{x1:F1}");
        }
    }

    [Fact]
    public void A_mountain_house_stacks_its_wood_along_the_whole_wall()
    {
        var items = VillagePlan.Plan(Steep(new RoadTile { Id = Isérables, Segments = [] }));
        var piles = items.Where(i => i.Kind == DressKind.Woodpile).ToList();
        Assert.NotEmpty(piles);
        Assert.All(piles, p => Assert.True((p.Variant & VillagePlan.WoodTall) != 0));
        Assert.All(piles, p => Assert.InRange(p.Length, 7f, 7.21f));   // an 8 m deep house: its depth less 0.8 m
        Assert.True(piles.Count >= 7);                                  // three houses in four
    }

    [Fact]
    public void The_new_pieces_draw_and_only_the_walls_collide()
    {
        var g = new VillagePieces.Geo();
        VillagePieces.Emit(g, new DressItem(DressKind.Steps, Vector2.Zero, 0, 0, 3.2f, VillagePlan.StepsVariant(0.6f, 1.2f)), "VS");
        Assert.Equal(10 * 8, g.Vertices.Count);                         // ten steps, a tread and a riser each
        Assert.Empty(g.Faces);
        // set into the path: the first riser starts under the path's foot, the last tread meets the top flush, nothing over a riser
        Assert.True(g.Vertices.Min(v => v.Y) < 0f);
        Assert.Equal(0.6f, g.Vertices.Max(v => v.Y), 3);
        Assert.All(g.Vertices, v => Assert.True(v.Y - (v.X + 1.6f) / 3.2f * 0.6f <= 0.061f));
        VillagePieces.Emit(g, new DressItem(DressKind.RetainingWall, Vector2.Zero, 0, 0, 3f, VillagePlan.WallVariant(1.5f, 0.3f)), "VS");
        Assert.NotEmpty(g.Faces);
    }
}
