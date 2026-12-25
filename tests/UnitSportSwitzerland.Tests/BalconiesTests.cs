using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;
using static UnitSport.Terrain.Balconies;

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

    // what BuildingMeshBuilder's wall runs hand the planner: per wall triangle its face's tangent (outward on its
    // right), where the face starts along it and how long it is
    private static RunFrame[] Frames(Building b)
    {
        var centre = Vector3.Zero;
        for (int t = 0; t < b.TriangleCount; t++) { var (p, q, r) = b.Tri(t); centre += (p + q + r) / (3f * b.TriangleCount); }
        var frames = new RunFrame[b.TriangleCount];
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (p, q, r) = b.Tri(t);
            var n = (q - p).Cross(r - p).Normalized();
            if (Mathf.Abs(n.Y) > 0.5f) continue;
            var mid = (p + q + r) / 3f;
            var o = new Vector3(n.X, 0f, n.Z).Normalized();
            if (o.Dot(mid - centre) < 0f) o = -o;
            var tangent = new Vector3(-o.Z, 0f, o.X);
            float lo = float.MaxValue, hi = float.MinValue;
            for (int u = 0; u < b.TriangleCount; u++)
            {
                var (a, c, d) = b.Tri(u);
                var m = (c - a).Cross(d - a).Normalized();
                if (Mathf.Abs(Mathf.Abs(m.Dot(o)) - 1f) > 1e-3f || Mathf.Abs(((a + c + d) / 3f - mid).Dot(o)) > 0.01f) continue;
                foreach (var v in new[] { a, c, d }) { lo = Mathf.Min(lo, v.Dot(tangent)); hi = Mathf.Max(hi, v.Dot(tangent)); }
            }
            frames[t] = new RunFrame(tangent, lo, hi - lo);
        }
        return frames;
    }

    private static List<Balcony> Plan(BuildingTile tile, BalconyStyle style, int index = 0, DoorGap[]? doors = null)
    {
        var b = tile.Buildings[index];
        return Balconies.Plan(b, index, style, (b.MaxY - b.MinY) / b.Floors, b.Floors, Frames(b), new RoofCover(tile, _ => true), doors);
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("no project.godot above the test binaries");
    }

    [Fact]
    public void Rails_and_flower_boxes_sit_on_their_look_s_own_windows()
    {
        // #2572: an old house's French rails and flower boxes, per look, on that look's windows (the shader's wlo, whi)
        foreach (var wall in new[] { RegionalLook.None, RegionalLook.OldVillage, RegionalLook.VaudFarm, RegionalLook.TicinoStone, RegionalLook.Engadin })
        {
            var frame = WindowFrame(wall)!.Value;
            var block = Block(0, 19.2f, 0, 12, 9f, year: 1890, floors: 3);
            int placed = 0;
            for (uint seed = 0; seed < 400 && placed < 20; seed++)
            {
                var style = StyleOf(block, wall == RegionalLook.TicinoStone ? wall : RegionalLook.None, true, seed * 7919u, 3, wall);
                if (style.Kind is not (BalconyKind.French or BalconyKind.Sill)) continue;
                Assert.Equal(frame, style.Frame);
                foreach (var bc in Plan(Tile(block), style))
                {
                    // the part's middle on its column's window, its span the window's give or take 0.06 m
                    float run = Mathf.Abs(bc.Out.Z) > 0.5f ? 19.2f : 12f;   // the long fronts or the end walls
                    float colW = run / Mathf.RoundToInt(run / WindowSpacing);
                    float mid = (bc.Start + bc.End) / 2f, cell = mid / colW - Mathf.Floor(mid / colW);
                    Assert.InRange(cell, frame.Position.X, frame.End.X);
                    Assert.Equal((frame.Position.X + frame.End.X) / 2f, cell, 0.02f);
                    Assert.Equal(frame.Size.X * colW + 0.12f, bc.End - bc.Start, 0.02f);
                    placed++;
                }
            }
            Assert.True(placed > 0, $"{wall}: no rail or box placed to check");
        }
        // a Valais valley house's openings wander off the grid, a barn has none: no parts at all
        foreach (var wall in new[] { RegionalLook.ValaisStone, RegionalLook.ValaisTimber, RegionalLook.Barn, RegionalLook.Granary })
            for (uint seed = 0; seed < 200; seed++)
                Assert.Equal(BalconyKind.None, StyleOf(Block(0, 19.2f, 0, 12, 9f, year: 1890, floors: 3), RegionalLook.None, true, seed * 7919u, 3, wall).Kind);
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void The_window_frames_are_the_shader_s()
    {
        // WindowFrame mirrors building.gdshaderinc's openings: a change on one side must reach the other
        string shader = File.ReadAllText(Path.Combine(Root(), "shaders", "body", "building.gdshaderinc"));
        string V(float x, float y) => FormattableString.Invariant($"vec2({x:0.00}, {y:0.00})");
        var town = TownWindow;
        var regional = WindowFrame(RegionalLook.OldVillage)!.Value;
        Assert.Contains($"vec2 wlo = reg > 0 ? {V(regional.Position.X, regional.Position.Y)} : {V(town.Position.X, town.Position.Y)};", shader);
        Assert.Contains($"vec2 whi = reg > 0 ? {V(regional.End.X, regional.End.Y)} : {V(town.End.X, town.End.Y)};", shader);
        var engadin = WindowFrame(RegionalLook.Engadin)!.Value;
        Assert.Contains(FormattableString.Invariant($"wlo = vec2({engadin.Position.X:0.00} + j, {engadin.Position.Y:0.00});"), shader);
        Assert.Contains(FormattableString.Invariant($"whi = vec2({engadin.End.X:0.00} + j, {engadin.End.Y:0.00});"), shader);
    }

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
        var shop = new DoorGap(new Vector3(15, 0, 12.02f), new Vector3(0, 0, 1), 1.2f, 2.3f, Signed: true);
        var plan = Plan(tile, Band, doors: [shop]);
        Assert.DoesNotContain(plan, b => b.Out.Z > 0.9f && b.Floor < 4f);
        Assert.Contains(plan, b => b.Out.X < -0.9f && b.Floor < 4f); // the west wall has no door
        Assert.Contains(plan, b => b.Out.Z > 0.9f && b.Floor > 5f);
    }

    [Fact]
    public void A_glazed_front_keeps_its_whole_width_clear_on_the_first_storey()
    {
        // an 8 m shop front round a door in the middle of the south wall (#2262: main doors get fronts too); the
        // builder hands its gap as wide as the front
        var tile = Tile(Block(0, 30, 0, 12, 16, year: 1956));
        var front = new DoorGap(new Vector3(15, 0, 12.02f), new Vector3(0, 0, 1), 8f, 2.3f, Signed: true);
        var first = Plan(tile, Slab, doors: [front]).Where(b => b.Out.Z > 0.9f && b.Floor < 4f).ToList();
        Assert.NotEmpty(first); // the slab at the wall's far end stays
        // u runs west along the south wall from its east end: the front covers u 11..19, kept clear 1.2 m more
        Assert.All(first, b => Assert.True(b.End < 15f - 4f - 1.2f || b.Start > 15f + 4f + 1.2f, $"{b.Start:F2}-{b.End:F2} over the front"));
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
    public void Mountain_villages_by_canton_altitude_and_settlement_class()
    {
        const SettlementClass mv = SettlementClass.MountainVillage, v = SettlementClass.Village;
        Assert.Equal(RegionalLook.Chalet, RegionalLooks.MountainVillage("BE", 1034f, mv));   // Grindelwald
        Assert.Equal(RegionalLook.Chalet, RegionalLooks.MountainVillage("BE", 1200f, SettlementClass.Hamlet));   // a mountain farm
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("BE", 540f, SettlementClass.CityCentre)); // Bern
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("VD", 870f, SettlementClass.Hamlet));  // Chalet-à-Gobet (Jorat)
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("VD", 900f, SettlementClass.Suburb));  // the low Jura's villas
        Assert.Equal(RegionalLook.DarkChalet, RegionalLooks.MountainVillage("VS", 1800f, mv)); // Saas-Fee
        Assert.Equal(RegionalLook.DarkChalet, RegionalLooks.MountainVillage("VS", 900f, v));   // a side valley's village
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("VS", 500f, SettlementClass.OldTown));      // Sion
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("VS", 1500f, SettlementClass.CityCentre)); // a resort's core
        Assert.Equal(RegionalLook.TicinoStone, RegionalLooks.MountainVillage("TI", 600f, v)); // Valle Maggia
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("TI", 420f, SettlementClass.Suburb)); // villas above Lugano
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("TI", 273f, SettlementClass.CityCentre)); // Lugano
        Assert.Equal(RegionalLook.None, RegionalLooks.MountainVillage("ZH", 900f, v));
    }

    [Fact]
    public void Only_pitched_houses_and_small_blocks_wear_the_look()
    {
        var chalet = Block(0, 12, 0, 10, 10, year: 1900, floors: 3, kind: BuildingKind.House);
        uint timber = Enumerable.Range(1, 100).Select(i => (uint)i).First(s => !RegionalLooks.Plastered(chalet, s));
        Assert.Equal(RegionalLook.Chalet, RegionalLooks.Of(RegionalLook.Chalet, chalet, true, timber));
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.Chalet, chalet, false, timber)); // a flat roof: a modern box
        var tower = Block(0, 30, 0, 12, 30, floors: 9);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.Chalet, tower, true, timber));
        var school = Block(0, 30, 0, 12, 10, floors: 3, kind: BuildingKind.Civic);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.Chalet, school, true, timber));
        var modern = Block(0, 12, 0, 10, 8, year: 1995, floors: 2, kind: BuildingKind.House);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.TicinoStone, modern, true, timber)); // Ticino's new houses are rendered
    }

    [Fact]
    public void A_chalet_village_keeps_a_share_of_plastered_houses()
    {
        var old = At(Block(0, 12, 0, 10, 10, year: 1900, floors: 3, kind: BuildingKind.House), 1200f); // up the valley
        var villa = At(Block(0, 12, 0, 10, 8, year: 1990, floors: 2, kind: BuildingKind.House), 820f); // near the valley floor, recent
        float Share(Building b) => Enumerable.Range(0, 4000).Count(i => RegionalLooks.Plastered(b, OntarioLikeSeed(i))) / 4000f;
        Assert.InRange(Share(old), 0.20f, 0.30f);
        Assert.InRange(Share(villa), 0.45f, 0.55f);
    }

    [Fact]
    public void A_chalet_village_block_is_plaster_with_timber_balconies()
    {
        var block = Block(0, 24, 0, 12, 18, floors: 6);
        Assert.Equal(RegionalLook.None, RegionalLooks.Of(RegionalLook.DarkChalet, block, true, 7));
        Assert.Equal(RegionalLook.DarkChalet, RegionalLooks.BalconyLook(RegionalLook.DarkChalet, RegionalLook.None, block, true));
        Assert.Equal(BalconyKind.Chalet, StyleOf(block, RegionalLook.DarkChalet, true, 7, 6).Kind);
        // a plastered house of the village keeps its era's balconies, not timber
        var house = Block(0, 12, 0, 10, 8, year: 1990, floors: 2, kind: BuildingKind.House);
        Assert.Equal(RegionalLook.None, RegionalLooks.BalconyLook(RegionalLook.DarkChalet, RegionalLook.None, house, true));
    }

    private static Building At(Building b, float y) =>
        new() { Kind = b.Kind, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = y, MaxY = y + b.MaxY - b.MinY, Triangles = b.Triangles };

    private static uint OntarioLikeSeed(int i) => (uint)(i * 7919 + 12345) ^ ((uint)i << 13);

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
}
