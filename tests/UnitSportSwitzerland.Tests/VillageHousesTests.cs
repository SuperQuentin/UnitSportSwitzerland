using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The lowland and valley house catalogue (#2529, Street life S25): regions, which houses are farmhouses, Valais stone houses
/// or old village houses, the farmhouse's split between dwelling and barn, and its wall frame's round trip.
/// </summary>
public sealed class VillageHousesTests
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

    private static Building House(float w, float d, ushort year, byte floors = 2, float h = 11f, BuildingKind kind = BuildingKind.House) =>
        new() { Kind = kind, YearBuilt = year, Floors = floors, MinY = 500f, MaxY = 500f + h, Triangles = Gabled(0, w, 0, d, 500f, 500f + 0.6f * h, 500f + h) };

    private static RegionalLook Look(LowlandRegion region, Building b)
    {
        var (_, length, width) = VillageHouses.Extent(b);
        return VillageHouses.Of(region, b, true, length, width);
    }

    [Fact]
    public void Lowland_villages_take_their_region_by_canton_and_towns_none()
    {
        Assert.Equal(LowlandRegion.Romand, VillageHouses.Region("GE", 450f, SettlementClass.Village));
        Assert.Equal(LowlandRegion.Romand, VillageHouses.Region("VD", 520f, SettlementClass.Hamlet));
        Assert.Equal(LowlandRegion.Bernese, VillageHouses.Region("BE", 760f, SettlementClass.OpenCountry));
        Assert.Equal(LowlandRegion.ValaisValley, VillageHouses.Region("VS", 480f, SettlementClass.Village));
        Assert.Equal(LowlandRegion.Plateau, VillageHouses.Region("ZH", 450f, SettlementClass.Village));
        // a village's old core can read as a suburb or as flats (Grens, Riddes): they keep their region
        Assert.Equal(LowlandRegion.Romand, VillageHouses.Region("VD", 500f, SettlementClass.Suburb));
        Assert.Equal(LowlandRegion.ValaisValley, VillageHouses.Region("VS", 490f, SettlementClass.CityResidential));
        // a town's centre or old town keeps the town facade; so does Ticino, and the Valais above its chalet line
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("VD", 450f, SettlementClass.OldTown));
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("GE", 450f, SettlementClass.CityCentre));
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("TI", 300f, SettlementClass.Village));
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("VS", 1200f, SettlementClass.Village));
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("", 450f, SettlementClass.Village));
    }

    [Fact]
    public void A_big_long_old_house_is_its_region_s_farmhouse()
    {
        Assert.Equal(RegionalLook.VaudFarm, Look(LowlandRegion.Romand, House(30, 14, 1850)));
        Assert.Equal(RegionalLook.BerneseFarm, Look(LowlandRegion.Bernese, House(28, 17, 1850)));
        // too short, too square or too small for a farmhouse: an old village house
        Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Romand, House(12, 10, 1850)));
        Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Bernese, House(18, 17, 1850)));
        // the Plateau elsewhere has no farmhouse yet
        Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Plateau, House(30, 14, 1850)));
        // four storeys is neither a farmhouse nor an old village house
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.Romand, House(30, 14, 1850, floors: 4, h: 14f)));
        // an Emmental roof stands 18 m over two storeys: still a farmhouse, not past 22 m
        Assert.Equal(RegionalLook.BerneseFarm, Look(LowlandRegion.Bernese, House(30, 21, 0, floors: 2, h: 18f)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.Bernese, House(30, 21, 0, floors: 2, h: 23f)));
    }

    [Fact]
    public void A_deep_Emmental_farmhouse_goes_by_its_ridge()
    {
        // Trub's Hochstalden: 34 x 33 m under one roof whose ridge runs north-south (along z), two storeys, 17 m tall
        var walls = Box(0, 34, 0, 33, 500f, 508f);
        var roof = new List<float>(walls[..^18]);   // the box without its flat top
        void Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz) =>
            roof.AddRange(new[] { ax, ay, az, bx, by, bz, cx, cy, cz });
        Tri(0, 508, 0, 17, 517, 0, 17, 517, 33); Tri(0, 508, 0, 17, 517, 33, 0, 508, 33);       // west slope
        Tri(34, 508, 0, 34, 508, 33, 17, 517, 33); Tri(34, 508, 0, 17, 517, 33, 17, 517, 0);    // east slope
        var farm = new Building { Kind = BuildingKind.House, YearBuilt = 0, Floors = 2, MinY = 500f, MaxY = 517f, Triangles = roof.ToArray() };
        var (axis, length, width) = VillageHouses.Extent(farm);
        Assert.Equal(1f, Mathf.Abs(axis.Z), 3);
        Assert.Equal(33f, length, 2);
        Assert.Equal(RegionalLook.BerneseFarm, VillageHouses.Of(LowlandRegion.Bernese, farm, true, length, width));
        // a Romand village's square old house of that size is not taken for a farmhouse; nor a small square Bernese one
        Assert.NotEqual(RegionalLook.VaudFarm, VillageHouses.Of(LowlandRegion.Romand, farm, true, length, width));
        Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Bernese, House(18, 17, 1850)));
    }

    [Fact]
    public void A_quarter_of_flats_gets_its_farmhouses_only()
    {
        var farm = House(30, 14, 1850);
        var (_, l, w) = VillageHouses.Extent(farm);
        Assert.Equal(RegionalLook.VaudFarm, VillageHouses.Of(LowlandRegion.Romand, farm, true, l, w, farmOnly: true));
        var old = House(12, 10, 1850);
        (_, l, w) = VillageHouses.Extent(old);
        Assert.Equal(RegionalLook.None, VillageHouses.Of(LowlandRegion.Romand, old, true, l, w, farmOnly: true));
        // a Valais valley core reads as a town's (#2572): its old stone houses keep their look, its newer ones not
        Assert.Equal(RegionalLook.ValaisStone, VillageHouses.Of(LowlandRegion.ValaisValley, old, true, l, w, farmOnly: true, town: true));
        Assert.Equal(RegionalLook.None, VillageHouses.Of(LowlandRegion.ValaisValley, House(12, 10, 1935), true, l, w, farmOnly: true, town: true));
    }

    [Fact]
    public void Newer_bigger_or_non_dwelling_buildings_keep_the_town_facade()
    {
        // an interwar farmhouse still is one (before 1950); an interwar house is no old village house (from 1919)
        Assert.Equal(RegionalLook.VaudFarm, Look(LowlandRegion.Romand, House(30, 14, 1935)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.Romand, House(12, 10, 1935)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.Romand, House(30, 14, 1975)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, House(10, 9, 1982)));
        // a five-storey block, a barn (S27's), flat roofs
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, House(14, 12, 1900, floors: 5, h: 15f, kind: BuildingKind.Apartment)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.Romand, House(30, 14, 1850, kind: BuildingKind.Agricultural)));
        var (_, l, w) = VillageHouses.Extent(House(12, 10, 1850));
        Assert.Equal(RegionalLook.None, VillageHouses.Of(LowlandRegion.Romand, House(12, 10, 1850), false, l, w));
    }

    [Fact]
    public void A_Valais_valley_house_is_stone_until_1950()
    {
        Assert.Equal(RegionalLook.ValaisStone, Look(LowlandRegion.ValaisValley, House(10, 9, 1890, floors: 3)));
        Assert.Equal(RegionalLook.ValaisStone, Look(LowlandRegion.ValaisValley, House(10, 9, 0, floors: 3, h: 14f)));
        // of no year and low: mostly built after 1945 (#2775), the town facade
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, House(10, 9, 0, floors: 3)));
        Assert.True(RegionalLooks.StoneRoof(RegionalLook.ValaisStone, 1890));
        Assert.False(RegionalLooks.StoneRoof(RegionalLook.ValaisStone, 1965));
    }

    [Fact]
    public void A_Valais_valley_core_is_stone_in_four_storeys_and_rows()
    {
        // Chamoson's and Riddes' old houses: four storeys recorded, 15 m high; Riddes' row joined in one 60 m solid
        Assert.Equal(RegionalLook.ValaisStone, Look(LowlandRegion.ValaisValley, House(27, 12, 1890, floors: 4, h: 15.3f, kind: BuildingKind.Apartment)));
        Assert.Equal(RegionalLook.ValaisStone, Look(LowlandRegion.ValaisValley, House(59, 29, 0, floors: 2, h: 16.9f)));
        // too tall, too long, five storeys: the town facade
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, House(20, 12, 0, floors: 4, h: 19f)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, House(80, 12, 0, floors: 3, h: 12f)));
        // a whole core joined in one solid on its hill, filed as a shop (Saillon's): stone, whatever its size
        var row = new List<float>();
        for (int k = 0; k < 12; k++) row.AddRange(Gabled(k * 8, k * 8 + 8, 0, 14, 500f + k * 3f, 508f + k * 3.5f, 512f + k * 3.5f));
        var core = new Building { Kind = BuildingKind.Commercial, MinY = 500f, MaxY = 550f, Triangles = row.ToArray() };
        var (_, cl, _) = VillageHouses.Extent(core);
        Assert.Equal(RegionalLook.ValaisStone, VillageHouses.Valais(core, cl, true, 1));
        // but a shop of its own keeps the town facade
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, House(12, 10, 0, h: 10f, kind: BuildingKind.Commercial)));
        // the dense core reads as a town's: Region still gives the valley, but not to an old town (Sion's)
        Assert.Equal(LowlandRegion.ValaisValley, VillageHouses.Region("VS", 480f, SettlementClass.CityCentre));
        Assert.Equal(LowlandRegion.ValaisValley, VillageHouses.Region("VS", 480f, SettlementClass.CityResidential));
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("VS", 480f, SettlementClass.OldTown));
        Assert.Equal(LowlandRegion.None, VillageHouses.Region("GE", 420f, SettlementClass.CityCentre));
    }

    [Fact]
    public void A_small_old_Valais_house_in_three_has_timber_storeys()
    {
        var small = House(10, 8, 1850, floors: 2, h: 9f);
        var (_, l, _) = VillageHouses.Extent(small);
        int timber = 0;
        for (uint seed = 0; seed < 300; seed++)
            if (VillageHouses.Valais(small, l, false, seed) == RegionalLook.ValaisTimber) timber++;
        Assert.Equal(100, timber);
        // a block of flats or a tall house never
        Assert.Equal(RegionalLook.ValaisStone, VillageHouses.Valais(House(10, 8, 1850, floors: 3, h: 12f, kind: BuildingKind.Apartment), l, false, 1));
        Assert.Equal(RegionalLook.ValaisStone, VillageHouses.Valais(House(10, 8, 1850, floors: 4, h: 14f), l, false, 1));
        Assert.True(RegionalLooks.Dressed(RegionalLook.ValaisTimber));
        Assert.True(RegionalLooks.StoneRoof(RegionalLook.ValaisTimber, 0));
    }

    [Fact]
    public void A_Valais_row_varies_its_lime_wash_and_some_houses_are_bare_rubble()
    {
        // #2572: five washes by seed, the shader telling the bare one by its darkness even weathered (ApplyAge: x0.82)
        static float Lum(Color c, float age) { var l = new Color(c.R * age, c.G * age, c.B * age).SrgbToLinear(); return 0.30f * l.R + 0.59f * l.G + 0.11f * l.B; }
        var walls = Enumerable.Range(0, 15).Select(i => RegionalLooks.Wall(RegionalLook.ValaisStone, (uint)i)).Distinct().ToList();
        Assert.Equal(5, walls.Count);
        int bare = 0;
        foreach (var c in walls)
        {
            bool dark = Lum(c, 1f) < RegionalLooks.ValaisWashFrom;
            Assert.Equal(dark, Lum(c, 0.82f) < RegionalLooks.ValaisWashFrom);   // weathering never flips it
            Assert.True(Mathf.Abs(Lum(c, 1f) - RegionalLooks.ValaisWashFrom) > 0.05f && Mathf.Abs(Lum(c, 0.82f) - RegionalLooks.ValaisWashFrom) > 0.03f);
            if (dark) bare++;
            else Assert.True(c.R < 0.85f && c.G < 0.85f, "a wash no whiter than an old lime's");
        }
        Assert.Equal(1, bare);
        // the threshold is the shader's
        string shader = File.ReadAllText(Path.Combine(Root(), "shaders", "body", "building.gdshaderinc"));
        Assert.Contains(FormattableString.Invariant($"bool bare = dot(col, vec3(0.30, 0.59, 0.11)) < {RegionalLooks.ValaisWashFrom:0.00};"), shader);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("no project.godot above the test binaries");
    }

    [Fact]
    public void A_Valais_valley_barn_is_a_raccard_or_granary()
    {
        var barn = House(14, 9, 0, floors: 0, h: 9f, kind: BuildingKind.Agricultural);
        var granary = House(6, 5, 0, floors: 0, h: 7f, kind: BuildingKind.Agricultural);
        Assert.Equal(RegionalLook.Barn, RegionalLooks.Pick("VS", 480f, SettlementClass.CityCentre, barn, true, 1u, out _));
        Assert.Equal(RegionalLook.Granary, RegionalLooks.Pick("VS", 480f, SettlementClass.Village, granary, true, 1u, out _));
        // a new shed, or one in Geneva: none
        var shed = House(14, 9, 1995, floors: 0, h: 9f, kind: BuildingKind.Agricultural);
        Assert.Equal(RegionalLook.None, RegionalLooks.Pick("VS", 480f, SettlementClass.Village, shed, true, 1u, out _));
        Assert.Equal(RegionalLook.None, RegionalLooks.Pick("GE", 420f, SettlementClass.Village, barn, true, 1u, out _));
    }

    [Fact]
    public void Footprint_extent_follows_the_longest_wall()
    {
        var (axis, length, width) = VillageHouses.Extent(House(30, 14, 1850));
        Assert.Equal(1f, Mathf.Abs(axis.X), 3);
        Assert.Equal(30f, length, 2);
        Assert.Equal(14f, width, 2);
    }

    [Fact]
    public void The_dwelling_takes_the_south_end_and_the_barn_the_rest()
    {
        // axis east: the dwelling at the east end (the axis's +z component is 0: counts as south), the barn west of it
        var s = VillageHouses.Split(Vector3.Right, 0f, 30f);
        Assert.Equal(18f, s.At, 3);   // 40 % of 30 m = 12 m of dwelling
        Assert.Equal(-1f, s.BarnSide);
        // axis south: the dwelling at the south end (larger z)
        var n = VillageHouses.Split(new Vector3(0, 0, 1), 0f, 40f);
        Assert.Equal(26f, n.At, 3);   // 14 m at most
        // a shorter one: 40 %, 7 m at least
        Assert.Equal(12f, VillageHouses.Split(Vector3.Right, 0f, 20f).At, 3);
        Assert.Equal(9f, VillageHouses.Split(Vector3.Right, 0f, 16f).At, 3);
        // the front door decides: near the west end, the dwelling is there and the barn east of it
        var w = VillageHouses.Split(Vector3.Right, 0f, 30f, door: 4f);
        Assert.Equal(12f, w.At, 3);
        Assert.Equal(1f, w.BarnSide);
    }

    private static float[] Gabled(float x0, float x1, float z0, float z1, float y0, float eave, float ridge)
    {
        var t = new List<float>(Box(x0, x1, z0, z1, y0, eave)[..^18]);   // the walls, no flat top
        float zm = (z0 + z1) / 2f;
        void Tri(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz) =>
            t.AddRange(new[] { ax, ay, az, bx, by, bz, cx, cy, cz });
        Tri(x0, eave, z0, x1, eave, z0, x1, ridge, zm); Tri(x0, eave, z0, x1, ridge, zm, x0, ridge, zm);   // north slope
        Tri(x0, ridge, zm, x1, ridge, zm, x1, eave, z1); Tri(x0, ridge, zm, x1, eave, z1, x0, eave, z1);   // south slope
        return t.ToArray();
    }

    [Fact]
    public void A_terrace_of_village_houses_is_no_farmhouse()
    {
        // one farmhouse under a gable roof: two planes
        var farm = new Building { Kind = BuildingKind.House, YearBuilt = 1850, Floors = 2, MinY = 500f, MaxY = 512f, Triangles = Gabled(0, 30, 0, 14, 500f, 507f, 512f) };
        Assert.Equal(2, VillageHouses.RoofPlanes(farm));
        var (_, l, w) = VillageHouses.Extent(farm);
        Assert.Equal(RegionalLook.VaudFarm, VillageHouses.Of(LowlandRegion.Romand, farm, true, l, w));
        // in a terrace, sharing sides with three neighbours (Hermance's lane, #2569): no farmhouse, an old house with its windows
        Assert.Equal(RegionalLook.OldVillage, VillageHouses.Of(LowlandRegion.Romand, farm, true, l, w, sides: 3));
        // a row of houses joined in one solid, each its own roof at its own height: many planes
        var row = new List<float>();
        for (int k = 0; k < 6; k++) row.AddRange(Gabled(k * 8, k * 8 + 8, 0, 14, 500f, 510f + k * 0.8f, 514f + k * 0.8f));
        var terrace = new Building { Kind = BuildingKind.House, YearBuilt = 1850, Floors = 3, MinY = 500f, MaxY = 518f, Triangles = row.ToArray() };
        Assert.True(VillageHouses.RoofPlanes(terrace) > VillageHouses.FarmPlanes);
        (_, l, w) = VillageHouses.Extent(terrace);
        Assert.NotEqual(RegionalLook.VaudFarm, VillageHouses.Of(LowlandRegion.Romand, terrace, true, l, w));
    }

    [Fact]
    public void Neighbours_sharing_a_side_are_counted_corners_not()
    {
        Building At(float x0, float x1, float z0, float z1) =>
            new() { Kind = BuildingKind.House, Floors = 2, MinY = 500f, MaxY = 510f, Triangles = Box(x0, x1, z0, z1, 500f, 510f) };
        var tile = new BuildingTile
        {
            Buildings = new()
            {
                At(0, 10, 0, 10), At(10, 20, 0, 10), At(20, 30, 0, 10),   // a row of three: the middle one shares two sides
                At(30.1f, 40, 10.1f, 20),                                     // a corner's touch only
                At(100, 110, 100, 110),                                       // alone
            },
        };
        Assert.Equal(1, VillageHouses.SharedSides(tile, 0));
        Assert.Equal(2, VillageHouses.SharedSides(tile, 1));
        Assert.Equal(1, VillageHouses.SharedSides(tile, 2));
        Assert.Equal(0, VillageHouses.SharedSides(tile, 3));
        Assert.Equal(0, VillageHouses.SharedSides(tile, 4));
    }

    [Fact]
    public void A_barn_door_stays_inside_its_wall()
    {
        var split = VillageHouses.Split(Vector3.Right, 0f, 30f);   // barn x < 18
        // the south wall, 30 m: 18 m of barn, room for the door
        var (_, place) = Decode(VillageHouses.Frame(RegionalLook.VaudFarm, split, Vector3.Right, 0f, 1f, new Vector3(10, 3, 14), 30f));
        Assert.True(VillageHouses.Door(place));
        Assert.True(VillageHouses.Barn(place, 5f));
        // a wall run that starts 15 m along (a jog in the wall): 3 m of barn, no door (Gy, #2569)
        (_, place) = Decode(VillageHouses.Frame(RegionalLook.VaudFarm, split, Vector3.Right, 15f, 1f, new Vector3(20, 3, 14), 15f));
        Assert.False(VillageHouses.Door(place));
        Assert.True(VillageHouses.Barn(place, 1f));
        Assert.False(VillageHouses.Barn(place, 5f));
        // the barn past the split on a wall that ends 3 m after it: no door either
        (_, place) = Decode(VillageHouses.Frame(RegionalLook.VaudFarm, split, Vector3.Left, -21f, 1f, new Vector3(19, 3, 0), 6f));
        Assert.False(VillageHouses.Door(place));
    }

    [Fact]
    public void A_farmhouse_wall_frame_carries_the_barn_s_place_along_the_run()
    {
        var split = VillageHouses.Split(Vector3.Right, 0f, 30f);   // barn x < 18
        // the south wall runs east (u = x): the barn short of u = 18
        float south = VillageHouses.Frame(RegionalLook.VaudFarm, split, Vector3.Right, 0f, 1f, new Vector3(10, 3, 14));
        var (dress, place) = Decode(south);
        Assert.Equal(VillageHouses.Dress(RegionalLook.VaudFarm), dress);
        Assert.True(VillageHouses.Barn(place, 5f));
        Assert.False(VillageHouses.Barn(place, 25f));
        // the north wall runs west (u = -x, from x = 30: start -30): the barn past u = 12
        float north = VillageHouses.Frame(RegionalLook.VaudFarm, split, Vector3.Left, -30f, 1f, new Vector3(20, 3, 0));
        (_, place) = Decode(north);
        Assert.True(VillageHouses.Barn(place, 20f));    // x = 10
        Assert.False(VillageHouses.Barn(place, 6f));    // x = 24
        // the gables: the west one all barn, the east one all dwelling
        (_, place) = Decode(VillageHouses.Frame(RegionalLook.VaudFarm, split, new Vector3(0, 0, 1), 0f, 1f, new Vector3(0, 3, 7)));
        Assert.True(VillageHouses.Barn(place, 3f));
        (_, place) = Decode(VillageHouses.Frame(RegionalLook.VaudFarm, split, new Vector3(0, 0, -1), 0f, 1f, new Vector3(30, 3, 7)));
        Assert.False(VillageHouses.Barn(place, 3f));
        // an old village house: its dress, no barn
        (dress, place) = Decode(VillageHouses.Frame(RegionalLook.OldVillage, null, Vector3.Right, 0f, 1f, Vector3.Zero));
        Assert.Equal(RegionalLooks.DressBase + 10, dress);
        Assert.False(VillageHouses.Barn(place, 3f));
        // ... or the run's length, for its corner stones
        (_, place) = Decode(VillageHouses.Frame(RegionalLook.OldVillage, null, Vector3.Right, 0f, 1f, Vector3.Zero, 12.5f));
        Assert.Equal(12.5f, place, 0.01f);
    }

    [Fact]
    public void Lowland_looks_ride_the_dress_channel_not_the_alpha()
    {
        foreach (var look in new[] { RegionalLook.VaudFarm, RegionalLook.BerneseFarm, RegionalLook.ValaisStone, RegionalLook.ValaisTimber, RegionalLook.OldVillage })
        {
            Assert.True(RegionalLooks.Dressed(look));
            Assert.Equal(1f, RegionalLooks.Alpha(look));
            Assert.Equal(RegionalLook.None, RegionalLooks.BalconyLook(RegionalLook.None, look, House(12, 10, 1850), true));
        }
        Assert.False(RegionalLooks.Dressed(RegionalLook.Rustico));
        Assert.NotEqual(1f, RegionalLooks.Alpha(RegionalLook.Rustico));
    }

    // the shader's decoding of CUSTOM0.w (building.gdshaderinc: relief_dress, relief_len), in float as the GPU has it
    private static (int Dress, float Place) Decode(float w)
    {
        float rw = Mathf.Max(-w, 0f);
        float dress = Mathf.Floor(rw / 1000f + 1e-4f);
        return ((int)dress, rw - dress * 1000f);
    }
}
