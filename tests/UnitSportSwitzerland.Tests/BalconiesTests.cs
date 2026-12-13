using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;
using static UnitSport.Terrain.BuildingMeshBuilder;

namespace UnitSportSwitzerland.Tests;

/// <summary>Balconies and regional looks (#2255): who gets which, where they go, and what keeps them off.</summary>
public class BalconiesTests
{
    // a flat-roofed box w x d (x east, z south), wound clockwise from outside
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

    private static Building Block(float x0, float x1, float z0, float z1, float top, ushort year = 1966, byte floors = 5,
        BuildingKind kind = BuildingKind.Apartment) =>
        new() { Kind = kind, YearBuilt = year, Floors = floors, MinY = 0, MaxY = top, Triangles = Box(x0, x1, z0, z1, 0, top) };

    private static BuildingTile Tile(params Building[] b) => new() { Id = new TileId(0, 0), Buildings = b.ToList() };

    private static readonly BalconyStyle Band = new(BalconyKind.Band, RailingKind.Parapet, 1.5f, false, default, default, 0);
    private static readonly BalconyStyle Slab = new(BalconyKind.Slab, RailingKind.Bars, 1.5f, false, default, default, 0);

    private static List<Balcony> Plan(BuildingTile tile, BalconyStyle style, int index = 0, DoorSpot[]? doors = null) =>
        PlanBalconies(tile, index, style, new RoofCover(tile, _ => true), doors);

    [Fact]
    public void A_band_runs_along_the_south_front_on_every_storey_but_the_ground()
    {
        var plan = Plan(Tile(Block(0, 30, 0, 12, 16)), Band);
        // storeys 1..4 of 5 on the south wall, and on the west one (the evening sun); none east or north
        Assert.Equal(4, plan.Count(b => b.Out.Z > 0.9f));
        Assert.All(plan, b => Assert.True(b.Out.Z > 0.9f || b.Out.X < -0.9f, "on the south or west wall"));
        Assert.All(plan, b => Assert.True(b.Floor > 2.5f, "never on the ground storey"));
    }

    [Fact]
    public void Slabs_stand_in_pairs_of_window_columns_stacked_storey_over_storey()
    {
        var plan = Plan(Tile(Block(0, 30, 0, 12, 16, year: 1956)), Slab);
        var south = plan.Where(b => b.Out.Z > 0.9f).ToList();
        Assert.NotEmpty(south);
        // each storey has the same spans
        var spans = south.GroupBy(b => b.Floor).Select(g => string.Join(",", g.Select(b => $"{b.Start:F2}-{b.End:F2}"))).Distinct().ToList();
        Assert.Single(spans);
        Assert.All(south, b => Assert.InRange(b.End - b.Start, 5.5f, 6.5f));
    }

    [Fact]
    public void No_balcony_faces_north()
    {
        var plan = Plan(Tile(Block(0, 30, 0, 12, 16)), Slab);
        Assert.DoesNotContain(plan, b => b.Out.Z < -0.5f);
    }

    [Fact]
    public void A_neighbour_in_front_keeps_the_balconies_off()
    {
        // a lower building a metre south of the block's south wall, under where the slabs would reach
        var tile = Tile(Block(0, 30, 0, 12, 16), Block(0, 30, 13, 20, 6, kind: BuildingKind.Commercial));
        Assert.DoesNotContain(Plan(tile, Band), b => b.Out.Z > 0.9f);
    }

    [Fact]
    public void A_first_storey_balcony_keeps_clear_of_a_shop_door_and_its_sign()
    {
        var tile = Tile(Block(0, 30, 0, 12, 16));
        var shop = new DoorSpot(0, new Vector3(15, 0, 12.02f), new Vector3(0, 0, 1), 1.2f, 2.3f) { Shop = UnitSport.Loot.ShopType.Grocery };
        var plan = Plan(tile, Band, doors: [shop]);
        Assert.DoesNotContain(plan, b => b.Floor < 4f);
        Assert.Contains(plan, b => b.Floor > 5f);
    }

    [Fact]
    public void A_house_has_one_or_two_balconies_at_most()
    {
        var house = Block(0, 12, 0, 10, 6.4f, year: 1976, floors: 2, kind: BuildingKind.House);
        var plan = Plan(Tile(house), Slab);
        Assert.InRange(plan.Count, 1, 2);
    }

    [Fact]
    public void Eras_pick_their_balconies()
    {
        uint seed = 12345;
        Assert.Equal(BalconyKind.None, StyleOf(Block(0, 30, 0, 12, 4, floors: 1), RegionalLook.None, false, seed, 1).Kind);
        // over many seeds a 1960s block gets bands, loggias or slabs, and an old one French rails or flower boxes
        var sixties = Enumerable.Range(0, 200).Select(i => StyleOf(Block(0, 30, 0, 12, 16), RegionalLook.None, false, (uint)i * 7919u, 5).Kind).ToHashSet();
        Assert.Contains(BalconyKind.Band, sixties);
        Assert.Contains(BalconyKind.Loggia, sixties);
        Assert.DoesNotContain(BalconyKind.French, sixties);
        var old = Enumerable.Range(0, 200).Select(i => StyleOf(Block(0, 30, 0, 12, 16, year: 1890), RegionalLook.None, true, (uint)i * 7919u, 5).Kind).ToHashSet();
        Assert.Contains(BalconyKind.French, old);
        Assert.Contains(BalconyKind.Sill, old);
        Assert.DoesNotContain(BalconyKind.Band, old);
        // a factory never
        Assert.Equal(BalconyKind.None, StyleOf(Block(0, 30, 0, 12, 16, kind: BuildingKind.Industrial), RegionalLook.None, false, seed, 5).Kind);
        // a chalet always gets its wide timber balconies
        Assert.Equal(BalconyKind.Chalet, StyleOf(Block(0, 12, 0, 10, 9, kind: BuildingKind.House), RegionalLook.Chalet, true, seed, 3).Kind);
    }

    [Fact]
    public void The_stand_in_finds_mountain_villages_by_canton_and_altitude()
    {
        Assert.Equal(RegionalLook.Chalet, RegionalLooks.MountainVillage("BE", 1034f));   // Grindelwald
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("BE", 540f));      // Bern
        Assert.Equal(RegionalLook.DarkChalet, RegionalLooks.MountainVillage("VS", 1800f)); // Saas-Fee
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("VS", 500f));      // Sion
        Assert.Equal(RegionalLook.TicinoStone, RegionalLooks.MountainVillage("TI", 600f)); // Valle Maggia
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("TI", 273f));      // Lugano
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("ZH", 900f));
    }

    [Fact]
    public void Only_pitched_houses_and_small_blocks_wear_the_look()
    {
        var chalet = Block(0, 12, 0, 10, 10, year: 1900, floors: 3, kind: BuildingKind.House);
        Assert.Equal(RegionalLook.Chalet, RegionalLooks.Of(RegionalLook.Chalet, chalet, true));
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.Chalet, chalet, false)); // a flat roof: a modern box
        var tower = Block(0, 30, 0, 12, 30, floors: 9);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.Chalet, tower, true));
        var school = Block(0, 30, 0, 12, 10, floors: 3, kind: BuildingKind.Civic);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.Chalet, school, true));
        var modern = Block(0, 12, 0, 10, 8, year: 1995, floors: 2, kind: BuildingKind.House);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.TicinoStone, modern, true)); // Ticino's new houses are rendered
    }

    [Fact]
    public void The_look_rides_in_the_alpha_above_every_Ontario_code_and_below_a_plain_wall()
    {
        foreach (var look in new[] { RegionalLook.Chalet, RegionalLook.DarkChalet, RegionalLook.TicinoStone })
        {
            float a = RegionalLooks.Alpha(look);
            int b = (int)MathF.Round(a * 255f);
            Assert.InRange(b, 248, 254);
            Assert.Equal(16, (int)MathF.Floor(a * 16f + 0.5f)); // the Ontario branch reads 16: none
            Assert.Equal((int)look, 255 - b);
        }
        Assert.Equal(1f, RegionalLooks.Alpha(RegionalLook.None));
    }

    [Fact]
    public void Balconies_only_at_high_detail_and_the_low_mesh_is_unchanged()
    {
        var tile = Tile(Block(0, 30, 0, 12, 16));
        var low = Build(tile, UnitSport.Styles.MeshDetail.Low)!;
        var high = Build(tile, UnitSport.Styles.MeshDetail.High)!;
        Assert.Equal(tile.Buildings[0].TriangleCount * 3, low.Vertices.Length);
        // whatever this block's style is, High is never smaller, and a balcony's triangles stay a few dozen
        Assert.True(high.Vertices.Length >= low.Vertices.Length);
        Assert.True(high.Vertices.Length - low.Vertices.Length < 3 * 60 * 40);
    }
}
