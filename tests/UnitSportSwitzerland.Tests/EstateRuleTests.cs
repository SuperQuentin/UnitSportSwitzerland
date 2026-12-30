using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2675 (S39): which buildings are housing-estate blocks.</summary>
public class EstateRuleTests
{
    // doors with known classes and years (address files of version 2), all of other buildings than the record's own
    private static EstateRule.Facts F(BuildingKind kind, int storeys, float h, float area, float perim, int doors = 0, int flats = 0,
        int year = 0, float oneGo = 1f, float yard = 0f) => new(kind, storeys, h, area, perim, yard, doors, doors, flats, doors, doors, year, oneGo);

    [Fact]
    public void Estate_slabs_and_towers_match()
    {
        // the Lignon snake: a shopping centre's record (1 storey) over 73 flats' doors of 1963-1971, 15 m thick, 1.1 km
        Assert.Equal(EstateRule.Form.Slab, EstateRule.Of(F(BuildingKind.Commercial, 1, 74f, 16900f, 2250f, 73, 73, 1965, 0.7f)));
        // a Meyrin slab: 10 storeys, 110 m by 12 m, 6 doors of 1965
        Assert.Equal(EstateRule.Form.Slab, EstateRule.Of(F(BuildingKind.Apartment, 10, 32f, 1300f, 240f, 6, 6, 1965)));
        // an Onex tower: 19 storeys, 25 m by 25 m
        Assert.Equal(EstateRule.Form.Tower, EstateRule.Of(F(BuildingKind.Apartment, 19, 58f, 640f, 100f, 1, 1, 1975)));
        // on earth (no doors known): an Apartment record of 9 storeys and no year still matches
        Assert.Equal(EstateRule.Form.Slab, EstateRule.Of(F(BuildingKind.Apartment, 9, 30f, 1300f, 240f)));
    }

    [Fact]
    public void Doors_of_unknown_class_and_year_count_by_number()
    {
        // version 1 address files (D: today): the Lignon snake's 73 doors are other buildings', of no known class or year;
        // the record's year, 1968, stands
        Assert.Equal(EstateRule.Form.Slab, EstateRule.Of(new EstateRule.Facts(BuildingKind.Commercial, 1, 74f, 16900f, 2250f, 0f,
            73, 0, 0, 73, 0, 1968, 0f)));
        // an office slab with its own two doors
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(new EstateRule.Facts(BuildingKind.Commercial, 8, 39f, 2400f, 350f, 0f,
            2, 0, 0, 0, 0, 2004, 0f)));
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(new EstateRule.Facts(BuildingKind.Commercial, 8, 39f, 2400f, 350f, 0f,
            2, 0, 0, 0, 0, 0, 0f)));
    }

    [Fact]
    public void Offices_hospitals_town_rows_and_old_blocks_do_not()
    {
        // an office slab of 2004 with no flats' door, and a hospital wing
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Commercial, 8, 39f, 2400f, 350f, 4, 0, 2004)));
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Civic, 1, 31f, 4600f, 640f, 6, 0, 1979)));
        // with no doors known, only an Apartment record counts
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Civic, 9, 31f, 1300f, 240f)));
        // a row of town houses merged into one solid: doors of many years
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Apartment, 8, 30f, 3000f, 500f, 20, 20, 1953, 0.4f)));
        // a perimeter block round a courtyard
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Apartment, 8, 30f, 4000f, 700f, 15, 15, 1960, 1f, 2000f)));
        // too low, too old, too new
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Apartment, 6, 22f, 1300f, 240f, 6, 6, 1965)));
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Apartment, 8, 30f, 1300f, 240f, 6, 6, 1910)));
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Apartment, 8, 30f, 1300f, 240f, 6, 6, 2012)));
        // a squat block that is neither a slab nor a tower
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(F(BuildingKind.Apartment, 8, 26f, 3850f, 250f, 4, 4, 1970)));
    }

    [Fact]
    public void A_block_is_handed_its_street_entrances_once_each()
    {
        float[] Slab(float z) => [0, 30, z, 100, 30, z, 100, 30, z + 14, 0, 30, z, 100, 30, z + 14, 0, 30, z + 14];
        Building Block(uint egid, float z) => new() { Kind = BuildingKind.Apartment, Egid = egid, Floors = 10, MinY = 0f, MaxY = 30f, Triangles = Slab(z) };
        var low = new Building { Kind = BuildingKind.House, Egid = 9, Floors = 2, MinY = 0f, MaxY = 6f, Triangles = [0, 6, 15, 20, 6, 15, 20, 6, 25] };
        var blocks = new List<Building> { Block(1, 0f), Block(2, 40f), low };
        Entrance At(uint egid, string number, float x, float z) => new(egid, 1, number, x, z, 1965, 1122);
        var doors = new[]
        {
            At(1, "1", 10f, 1f), At(1, "3", 30f, -1f), At(1, "3", 31f, 1f),   // the third is 3 again
            At(1, "3.1", 50f, 1f), At(0, "5", 60f, 1f),                         // a secondary building's, and one of no building
            At(2, "7", 10f, 41f), At(9, "9", 18f, 15.5f),                       // the last stands in the house beside the first block
        };
        Assert.Equal(2, EstateRule.Mark(blocks, doors));
        Assert.Equal(new[] { 10f, 1f, 30f, -1f }, blocks[0].EntrancePoints);
        Assert.Equal(new[] { 10f, 41f }, blocks[1].EntrancePoints);
        Assert.Empty(low.EntrancePoints);
    }

    [Fact]
    public void Other_buildings_are_handed_their_own_entrances_only_when_asked()
    {
        // a 20 m by 10 m house at x0, from its roof's two triangles
        static Building House(uint egid, float x0) => new()
        {
            Kind = BuildingKind.House, Egid = egid, Floors = 2, MinY = 0f, MaxY = 6f,
            Triangles = [x0, 6, 0, x0 + 20, 6, 0, x0 + 20, 6, 10, x0, 6, 0, x0 + 20, 6, 10, x0, 6, 10],
        };
        Entrance At(uint egid, string number, float x, float z) => new(egid, 1, number, x, z, 1965, 1122);
        List<Building> Row() => [House(1, 0f), House(2, 20f), House(7, 60f)];
        var doors = new[]
        {
            At(1, "1", 5f, -3f),                       // in front of its own house
            At(2, "3", 19f, 1f),                       // drawn on the neighbour's solid: its record's house has it all the same
            At(8, "5", 75f, 1f), At(9, "7", 65f, 1f),  // two houses merged under a record without a door of its own
            At(1, "1.1", 6f, 1f), At(1, "9", 5f, -9f), // a secondary building's, and one too far from any wall
        };
        var plain = Row();
        EstateRule.Mark(plain, doors);
        Assert.All(plain, b => Assert.Empty(b.EntrancePoints));
        var asked = Row();
        Assert.Equal(0, EstateRule.Mark(asked, doors, mains: true));
        Assert.Equal(new[] { 5f, -3f }, asked[0].EntrancePoints);
        Assert.Equal(new[] { 19f, 1f }, asked[1].EntrancePoints);
        Assert.Equal(new[] { 65f, 1f, 75f, 1f }, asked[2].EntrancePoints);
        // the register's order moves no door
        var turned = Row();
        EstateRule.Mark(turned, Enumerable.Reverse(doors).ToArray(), mains: true);
        for (int i = 0; i < 3; i++) Assert.Equal(asked[i].EntrancePoints, turned[i].EntrancePoints);
        // a house that has an entrance of its own takes no neighbour's
        var own = Row();
        EstateRule.Mark(own, [.. doors, At(7, "11", 70f, 9f)], mains: true);
        Assert.Equal(new[] { 70f, 9f }, own[2].EntrancePoints);
    }

    [Fact]
    public void An_entrance_a_block_took_is_no_other_buildings()
    {
        var block = new Building { Kind = BuildingKind.Apartment, Egid = 1, Floors = 10, MinY = 0f, MaxY = 30f, Triangles = [0, 30, 0, 100, 30, 0, 100, 30, 14, 0, 30, 0, 100, 30, 14, 0, 30, 14] };
        var shed = new Building { Kind = BuildingKind.House, Egid = 2, Floors = 1, MinY = 0f, MaxY = 3f, Triangles = [40, 3, 15, 50, 3, 15, 50, 3, 20] };
        EstateRule.Mark([block, shed], [new Entrance(1, 1, "1", 10f, 1f, 1965, 1122), new Entrance(2, 1, "1a", 45f, 13f, 1965, 1122)], mains: true);
        Assert.Equal(new[] { 10f, 1f, 45f, 13f }, block.EntrancePoints);   // it stands on the block, whoever's it is
        Assert.Empty(shed.EntrancePoints);
    }

    [Fact]
    public void A_blocks_print_changes_when_an_entrance_comes_goes_or_moves()
    {
        static string Of(params float[] at) => EstateRule.EntrancePrint(new Building { Triangles = [], EntrancePoints = at });
        string two = Of(10f, 1f, 30f, -1f);
        Assert.Equal("", Of());
        Assert.StartsWith("2:", two);
        Assert.Equal(two, Of(10.01f, 1f, 30f, -1.01f));   // the same place to 10 cm
        Assert.NotEqual(two, Of(10f, 1f));
        Assert.NotEqual(two, Of(10f, 1f, 33f, -1f));
    }

    [Fact]
    public void Measure_reads_a_slab_and_its_doors()
    {
        // a 100 m by 14 m flat roof at 30 m (1,400 m2: too big for a tower), two triangles seen from above
        var b = new Building
        {
            Kind = BuildingKind.Apartment, Floors = 10, MinY = 0f, MaxY = 30f, YearBuilt = 0,
            Triangles = [0, 30, 0, 100, 30, 0, 100, 30, 14, 0, 30, 0, 100, 30, 14, 0, 30, 14],
        };
        var doors = new[]
        {
            new Entrance(1, 0, "1", 20f, 14.5f, 1965, 1122), new Entrance(2, 0, "3", 50f, 14.5f, 1966, 1122),
            new Entrance(3, 0, "5", 80f, 14.5f, 1965, 1122),
            new Entrance(4, 0, "9", 50f, 40f, 1990, 1220),   // across the street: not on the footprint
        };
        var f = EstateRule.Measure(b, doors);
        Assert.InRange(f.AreaM2, 1350f, 1450f);
        Assert.InRange(f.ThickM, 10f, 16f);
        Assert.InRange(f.LengthM, 80f, 120f);
        Assert.Equal(3, f.Doors);
        Assert.Equal(3, f.Classed);
        Assert.Equal(3, f.Flats);
        Assert.Equal(3, f.Others);
        Assert.Equal(3, f.Dated);
        Assert.Equal(1965, f.Year);
        Assert.Equal(0f, f.CourtyardM2);
        Assert.Equal(EstateRule.Form.Slab, EstateRule.Of(b, doors));
    }
}
