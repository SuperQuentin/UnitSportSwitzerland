using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2462: street signs placed from the data: numbers by their doors, names on corners, one-way signs at the ends.</summary>
public class StreetSignPlanTests
{
    [Fact]
    public void An_address_file_reads_back_as_written()
    {
        var tile = new AddressTile
        {
            Id = new TileId(2500, 1118),
            Streets = ["Rue de Berne", "Rue de la Navigation"],
            Entrances = [new Entrance(1011589, 1, "9", 418.4f, 349.6f), new Entrance(1011592, 1, "3bis", 476.7f, 376.6f)],
        };
        using var ms = new MemoryStream();
        AddressFormat.Write(ms, tile);
        ms.Position = 0;
        var back = AddressFormat.Read(ms);
        Assert.Equal(tile.Id, back.Id);
        Assert.Equal(tile.Streets, back.Streets);
        Assert.Equal(tile.Entrances, back.Entrances);
        Assert.Equal("Rue de la Navigation", back.StreetOf(back.Entrances[1]));
    }

    [Fact]
    public void An_address_file_keeps_each_buildings_year_and_class_and_reads_version_1()
    {
        // #2724: year (a register year, a period's middle flagged as a period, or unknown) and GWR class per entrance
        var tile = new AddressTile
        {
            Id = new TileId(2504, 1130),
            Streets = ["Grand-Rue"],
            Entrances =
            [
                new Entrance(808001, 0, "2", 110f, 100.6f, EntranceYear.Of(1782, null), 1121),
                new Entrance(808002, 0, "4", 130f, 100.6f, EntranceYear.Of(null, 8012), 1122),
                new Entrance(808003, 0, "6", 150f, 100.6f),
            ],
        };
        using var ms = new MemoryStream();
        AddressFormat.Write(ms, tile);
        ms.Position = 0;
        Assert.Equal(tile.Entrances, AddressFormat.Read(ms).Entrances);

        Assert.Equal((1782, 1782), EntranceYear.Range(tile.Entrances[0].Year));
        Assert.True(EntranceYear.IsPeriod(tile.Entrances[1].Year));
        Assert.Equal(1932, EntranceYear.Middle(tile.Entrances[1].Year));
        Assert.Equal((1919, 1945), EntranceYear.Range(tile.Entrances[1].Year));
        Assert.False(EntranceYear.Known(tile.Entrances[2].Year));
        Assert.Equal(EntranceClass.Unknown, tile.Entrances[2].Class);
        Assert.Equal(EntranceYear.Unknown, EntranceYear.Of(0, null));
        Assert.Equal(EntranceYear.Unknown, EntranceYear.Of(null, 9999));
        Assert.True(EntranceClass.StreetBuilding(1110) && EntranceClass.StreetBuilding(1230) && !EntranceClass.StreetBuilding(1251));

        // a version 1 file, written byte for byte as before #2724: both fields unknown
        using var v1 = new MemoryStream();
        using (var w = new BinaryWriter(v1, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(AddressFormat.Magic); w.Write((ushort)1); w.Write(2504); w.Write(1130);
            w.Write(1); w.Write("Grand-Rue");
            w.Write(1); w.Write(808001u); w.Write((ushort)0); w.Write("2"); w.Write(110f); w.Write(100.6f);
        }
        v1.Position = 0;
        var old = AddressFormat.Read(v1);
        Assert.Equal(new Entrance(808001, 0, "2", 110f, 100.6f), old.Entrances[0]);
        Assert.Equal(v1.Length, v1.Position);
    }

    [Fact]
    public void Each_number_goes_by_the_door_its_entrance_is_at()
    {
        var b = Box(0, 0, 20, 10, 12, 1234);
        var addr = new AddressTile
        {
            Streets = ["Rue du Levant"],
            Entrances = [new Entrance(1234, 0, "4", 3, 10.2f), new Entrance(1234, 0, "6", 15, 10.2f)],
        };
        // two doors on the south front (z = 10 faces +z)
        var doors = new[]
        {
            new SignDoor(0, new Vector3(15.5f, 0, 10), Vector3.Back, 1.2f, 2.3f, Main: true, Vehicle: false),
            new SignDoor(0, new Vector3(2.5f, 0, 10), Vector3.Back, 1.2f, 2.3f, Main: false, Vehicle: false),
            new SignDoor(0, new Vector3(9f, 0, 10), Vector3.Back, 3f, 2.5f, Main: false, Vehicle: true),
        };
        var plates = StreetSignPlan.Numbers([b], addr, doors);
        Assert.Equal(2, plates.Count);
        var four = plates.Single(p => p.Text == "4");
        var six = plates.Single(p => p.Text == "6");
        // right of its own door seen from the street: +x on a front facing +z
        Assert.InRange(four.Position.X, 2.5f - 1.5f, 2.5f + 1.5f);
        Assert.InRange(six.Position.X, 15.5f - 1.5f, 15.5f + 1.5f);
        Assert.True(four.Position.Z > 10f, "the plate stands out of the wall");
        Assert.Equal(Vector3.Back, four.Outward);
        Assert.InRange(four.Position.Y, 1.9f, 2.4f);
    }

    [Fact]
    public void A_building_with_no_entrance_shows_no_number()
    {
        var b = Box(0, 0, 10, 10, 9, 99);
        var addr = new AddressTile { Streets = ["Rue X"], Entrances = [new Entrance(1234, 0, "1", 0, 0)] };
        var doors = new[] { new SignDoor(0, new Vector3(5, 0, 10), Vector3.Back, 1.2f, 2.3f, true, false) };
        Assert.Empty(StreetSignPlan.Numbers([b], addr, doors));
        Assert.Empty(StreetSignPlan.Numbers([b], null, doors));
    }

    [Fact]
    public void An_estate_entrances_number_goes_over_its_bells()
    {
        var b = Box(0, 0, 10, 10, 9, 99);
        var door = new SignDoor(0, new Vector3(5, 1, 10), Vector3.Back, 1f, 2.1f, true, false) { NumberAt = new Vector2(-1.7f, 1.76f) };
        // where it is told to, whatever window the grid has there
        var grids = new[] { new StreetSignPlan.FacadeGrid(Vector2.Right, 10f, 0f, 1f, 10f, 1f, 3f, 3) };
        var plate = StreetSignPlan.NumberClear(door, "24", grids, [door]);
        Assert.Equal(5f - 1.7f, plate.Position.X, 3);
        Assert.Equal(1f + 1.76f, plate.Position.Y, 3);
    }

    [Fact]
    public void A_registers_capitals_are_set_in_small_letters()
    {
        Assert.Equal("Place De-Grenus", StreetSignPlan.Display("Place De-GRENUS"));
        Assert.Equal("Rue des CFF", StreetSignPlan.Display("Rue des CFF"));
        Assert.Equal("Quai de l'Ile", StreetSignPlan.Display("Quai de l'Ile"));
    }

    [Fact]
    public void A_one_way_street_is_signed_where_it_starts_and_ends()
    {
        // a junction at the origin: a two-way street west, a one-way leaving east, a one-way coming in from the north
        var roads = Junction(
            Seg(new(0, 0), new(-40, 0), 0),
            Seg(new(0, 0), new(40, 0), +1),        // drawn from the junction, traffic along: leaves it
            Seg(new(0, -40), new(0, 0), +1));      // drawn into the junction, traffic along: runs into it
        var signs = StreetSignPlan.OneWays(roads);
        var one = Assert.Single(signs, s => s.Kind == StreetSignKind.OneWay);
        var none = Assert.Single(signs, s => s.Kind == StreetSignKind.NoEntry);
        // the one-way sign by the east arm, facing back at the junction (west); the no-entry by the north arm, facing south
        Assert.True(one.Foot.X > 0 && one.Facing.X < -0.9f);
        Assert.True(none.Foot.Z < 0 && none.Facing.Z > 0.9f);
        // drivers turning in have it on their right: east-bound, right is south (+z)
        Assert.True(one.Foot.Z > 0);
    }

    [Fact]
    public void A_one_way_street_going_on_through_a_junction_gets_no_no_entry_sign()
    {
        var roads = Junction(
            Seg(new(-40, 0), new(0, 0), +1),       // runs in from the west
            Seg(new(0, 0), new(40, 0), +1),        // and on to the east
            Seg(new(0, 0), new(0, 40), 0));        // a side street south
        var signs = StreetSignPlan.OneWays(roads);
        Assert.DoesNotContain(signs, s => s.Kind == StreetSignKind.NoEntry);
        Assert.Contains(signs, s => s.Kind == StreetSignKind.OneWay);
    }

    [Fact]
    public void A_corner_building_carries_both_streets_names()
    {
        // streets east-west along z = 0 and north-south along x = 0; a block in the south-east corner
        var roads = Junction(Seg(new(0, 0), new(60, 0), 0), Seg(new(0, 0), new(0, 60), 0), Seg(new(0, 0), new(-60, 0), 0));
        var block = Box(6, 6, 30, 30, 15, 7);
        var addr = new AddressTile
        {
            Streets = ["Rue de Lyon", "Avenue Wendt"],
            // along the east arm: Rue de Lyon; along the south arm: Avenue Wendt
            Entrances = [new Entrance(7, 0, "1", 20, 6), new Entrance(8, 0, "3", 40, 6), new Entrance(9, 1, "2", 6, 20), new Entrance(10, 1, "4", 6, 45)],
        };
        var plates = StreetSignPlan.Names(roads, [block], addr);
        var lyon = Assert.Single(plates, p => p.Text == "Rue de Lyon");
        var wendt = Assert.Single(plates, p => p.Text == "Avenue Wendt");
        // Lyon on the north wall (z = 6, facing -z) near the corner, Wendt on the west wall (x = 6, facing -x)
        Assert.True(lyon.Outward.Z < -0.9f && lyon.Position.X < 8f);
        Assert.True(wendt.Outward.X < -0.9f && wendt.Position.Z < 8f);
        Assert.InRange(lyon.Position.Y, StreetSignPlan.NameUp - 0.5f, StreetSignPlan.NameUp + 0.1f);
    }

    [Fact]
    public void The_houses_at_the_head_of_a_T_name_the_junction_but_get_no_plate()
    {
        // a stem to the south, cut 6 m out, into a street along z = 0 that has no entrance of its own but the house across
        var roads = Junction(Seg(new(0, 0), new(0, 6), 0), Seg(new(0, 6), new(0, 60), 0), Seg(new(0, 0), new(60, 0), 0), Seg(new(0, 0), new(-60, 0), 0));
        Entrance[] stem = [new Entrance(7, 0, "1", 6, 20), new Entrance(8, 0, "3", 6, 45)];
        AddressTile With(params Entrance[] more) => new() { Streets = ["Rue Blavignac", "Avenue Vibert"], Entrances = [.. stem, .. more] };
        var blocks = new[] { Box(6, 6, 30, 30, 15, 7), Box(-15, -30, 15, -8, 15, 9) };
        Assert.Equal("Rue Blavignac", Assert.Single(StreetSignPlan.Names(roads, blocks, With(new Entrance(9, 1, "2", 0, -12)))).Text);
        Assert.Empty(StreetSignPlan.Names(roads, blocks, With()));   // one street only: nothing to tell apart
    }

    [Fact]
    public void A_name_plate_moves_off_a_window_to_the_first_clear_spot()
    {
        // #2525: the ground floor lifted a metre (a sloping street), so the first floor's windows sit at the plate's height
        var roads = Junction(Seg(new(0, 0), new(60, 0), 0), Seg(new(0, 0), new(0, 60), 0), Seg(new(0, 0), new(-60, 0), 0));
        var block = Box(6, 6, 30, 30, 15, 7);
        var addr = new AddressTile
        {
            Streets = ["Rue de Lyon", "Avenue Wendt"],
            Entrances = [new Entrance(7, 0, "1", 20, 6), new Entrance(8, 0, "3", 40, 6), new Entrance(9, 1, "2", 6, 20), new Entrance(10, 1, "4", 6, 45)],
        };
        // the north wall's grid: tangent +x (outward -z), from x = 6, storeys of 3 m from y = 1
        var north = new StreetSignPlan.FacadeGrid(new Vector2(1, 0), -6f, 6f, 1f, 24f, 1f, 3f, 4);
        var west = new StreetSignPlan.FacadeGrid(new Vector2(0, -1), -6f, -30f, 1f, 24f, 1f, 3f, 4);
        IReadOnlyList<StreetSignPlan.FacadeGrid> Grids(int _) => [north, west];
        var lyon = Assert.Single(StreetSignPlan.Names(roads, [block], addr, [], Grids), p => p.Text == "Rue de Lyon");
        // without the grid it would sit 0.68 m from the corner, on the window from x = 6.96
        float hw = StreetSignPlan.NameWidth("Rue de Lyon") / 2;
        for (float x = lyon.Position.X - hw; x <= lyon.Position.X + hw; x += 0.05f)
            for (float y = lyon.Position.Y - 0.13f; y <= lyon.Position.Y + 0.13f; y += 0.05f)
                Assert.False(StreetSignPlan.InWindow([north], new Vector2(0, -1), new Vector2(x, 6), y), $"on a window at {x}, {y}");
        Assert.InRange(lyon.Position.X, 6f, 10f);   // still by the corner
    }

    [Fact]
    public void A_wall_end_where_the_block_goes_on_is_no_corner()
    {
        // two houses in a row along z = 6: the party wall at x = 18 is not a corner, the block's end at x = 6 is
        var walls = new StreetSignPlan.WallCache([Box(6, 6, 18, 30, 15, 1), Box(18, 6, 30, 30, 15, 2)]);
        Assert.True(StreetSignPlan.OpenCorner(walls, new Vector2(6, 6), new Vector2(1, 0), new Vector2(0, -1)));
        Assert.False(StreetSignPlan.OpenCorner(walls, new Vector2(18, 6), new Vector2(1, 0), new Vector2(0, -1)));
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private static RoadSegment Seg(Vector2 a, Vector2 b, sbyte oneWay) => new()
    {
        Class = RoadClass.Minor, Width = 6f, Points = [a.X, 0, a.Y, b.X, 0, b.Y],
        Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban, OneWay: oneWay),
    };

    private static RoadTile Junction(params RoadSegment[] segs) => new()
    {
        Segments = segs.ToList(),
        Junctions = [new RoadJunction { Vertices = [-3, 0, -3, 3, 0, -3, 3, 0, 3, -3, 0, 3], Indices = [0, 1, 2, 0, 2, 3] }],
    };

    /// <summary>A flat-roofed box from (x0, z0) to (x1, z1), <paramref name="h"/> high, standing on y = 0: walls, roof, floor.</summary>
    internal static Building Box(float x0, float z0, float x1, float z1, float h, uint egid)
    {
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange([a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z]);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }
        Vector3 P(float x, float y, float z) => new(x, y, z);
        Quad(P(x0, 0, z0), P(x1, 0, z0), P(x1, h, z0), P(x0, h, z0));
        Quad(P(x1, 0, z0), P(x1, 0, z1), P(x1, h, z1), P(x1, h, z0));
        Quad(P(x1, 0, z1), P(x0, 0, z1), P(x0, h, z1), P(x1, h, z1));
        Quad(P(x0, 0, z1), P(x0, 0, z0), P(x0, h, z0), P(x0, h, z1));
        Quad(P(x0, h, z0), P(x1, h, z0), P(x1, h, z1), P(x0, h, z1));
        Quad(P(x0, 0, z0), P(x0, 0, z1), P(x1, 0, z1), P(x1, 0, z0));
        return new Building { Kind = BuildingKind.Apartment, Egid = egid, MinY = 0, MaxY = h, Triangles = t.ToArray() };
    }
}
