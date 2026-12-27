using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Works and warehouses in a town block (#3036): a tall one in a town's row, or among its homes, is rendered as a shop's
/// building would be; a chimney, a hall, a lone works and an industrial zone stay plain, and so does a suburb's.
/// </summary>
public class TownWorksTests
{
    private static readonly TileId Carouge = new(2499, 1115);
    private const float Ground = 376f;

    // the town's cells west of x = 500, the suburb's east of it
    private static SettlementClass[] Classes() => Enumerable.Range(0, LeafSettlement.Cells)
        .Select(i => i % SettlementMap.Side < SettlementMap.Side / 2 ? SettlementClass.CityCentre : SettlementClass.Suburb).ToArray();

    private static Building Solid(BuildingKind kind, float x0, float z0, float x1, float z1, float height, byte floors = 0) => new()
    {
        Kind = kind, Egid = (uint)(x0 * 1000 + z0), YearBuilt = 0, Floors = floors, MinY = Ground, MaxY = Ground + height,
        Triangles =
        [
            x0, Ground + height, z0, x1, Ground + height, z0, x0, Ground + height, z1,
            x1, Ground + height, z0, x1, Ground + height, z1, x0, Ground + height, z1,
        ],
    };

    private static BuildingTile Tile(params Building[] buildings) => new()
    {
        Id = Carouge, Profile = RulesProfileId.Switzerland, Settlement = Classes(), Buildings = [.. buildings],
    };

    [Fact]
    public void A_tall_works_in_a_row_of_flats_is_rendered()
    {
        var works = Solid(BuildingKind.Other, 200, 200, 220, 230, 30f, floors: 2);   // Eaux-Vives' 2 floors at 31 m
        var tile = Tile(Solid(BuildingKind.Apartment, 170, 200, 199.5f, 230, 24f), works, Solid(BuildingKind.Apartment, 220.5f, 200, 250, 230, 24f));
        Assert.True(TownWorks.Renders(tile, works));
        Assert.Equal(8, TownWorks.StoreysOf(works));   // the wall's storeys, the record disagreeing by more than double
        TownWorks.Off = true;
        try { Assert.False(TownWorks.Renders(tile, works)); }
        finally { TownWorks.Off = false; }
    }

    [Fact]
    public void A_freestanding_works_among_homes_is_rendered_but_not_a_lone_one()
    {
        var near = Solid(BuildingKind.Industrial, 200, 200, 225, 220, 15f, floors: 5);
        Assert.True(TownWorks.Renders(Tile(near, Solid(BuildingKind.Apartment, 240, 200, 270, 220, 20f)), near));
        var lone = Solid(BuildingKind.Industrial, 200, 200, 225, 220, 15f, floors: 5);
        Assert.False(TownWorks.Renders(Tile(lone, Solid(BuildingKind.Apartment, 270, 200, 300, 220, 20f)), lone));
    }

    [Fact]
    public void A_terminal_by_its_apron_stays_plain()
    {
        // Geneva's terminal: a big plan under a tall wall, beside flats, with the apron 60 m off its north face
        var terminal = Solid(BuildingKind.Other, 150, 300, 350, 400, 37f);
        var tile = Tile(terminal, Solid(BuildingKind.Apartment, 350.5f, 300, 380, 330, 20f));
        Assert.True(TownWorks.WantsCover(tile));
        var cover = new byte[ChunkFormat.GridSize * ChunkFormat.GridSize];
        for (int r = 200; r < 240; r++)
            for (int c = 100; c < 400; c++) cover[r * ChunkFormat.GridSize + c] = (byte)CoverClass.Runway;
        TownWorks.NoteCover(tile, cover);
        Assert.Equal("a big plan by an airfield", TownWorks.WhyPlain(tile, 0));
        Assert.False(TownWorks.Renders(tile, terminal));
        // no paving within reach: a city block under a works' record, rendered
        TownWorks.NoteCover(tile, new byte[ChunkFormat.GridSize * ChunkFormat.GridSize]);
        Assert.True(TownWorks.Renders(tile, terminal));
    }

    [Fact]
    public void Real_works_stay_plain()
    {
        var flats = Solid(BuildingKind.Apartment, 100, 100, 130, 120, 20f);
        // a chimney
        var chimney = Solid(BuildingKind.Industrial, 131, 100, 135, 104, 40f);
        Assert.False(TownWorks.Renders(Tile(flats, chimney), chimney));
        // a hall of three storeys' wall on a big plan (a taller flat one is LargeBuildings' hall)
        var hall = Solid(BuildingKind.Other, 131, 100, 181, 140, 13f, floors: 1);
        Assert.False(TownWorks.Renders(Tile(flats, hall), hall));
        // low: under 4 storeys and 12 m
        var low = Solid(BuildingKind.Other, 131, 100, 150, 120, 9f);
        Assert.False(TownWorks.Renders(Tile(flats, low), low));
        // in an industrial zone: more works than homes round it
        var zone = Solid(BuildingKind.Other, 131, 100, 150, 120, 20f);
        Assert.False(TownWorks.Renders(Tile(flats, zone, Solid(BuildingKind.Industrial, 160, 100, 190, 120, 12f),
            Solid(BuildingKind.Industrial, 131, 130, 150, 160, 12f)), zone));
        // a suburb's
        var suburb = Solid(BuildingKind.Other, 600, 100, 620, 120, 20f);
        Assert.False(TownWorks.Renders(Tile(Solid(BuildingKind.Apartment, 621, 100, 650, 120, 20f), suburb), suburb));
        // a home is never this rule's
        Assert.False(TownWorks.Renders(Tile(flats), flats));
    }

    [Fact]
    public void A_works_whose_register_entrances_are_all_works_stays_plain()
    {
        AddressTile Doors(params ushort[] classes) => new()
        {
            Id = Carouge, Streets = ["Rue du Colonel-Coutau"],
            Entrances = [.. classes.Select((c, k) => new Entrance((uint)(900 + k), 0, $"{k + 1}", 205f + 5 * k, 200.2f, Class: c))],
        };
        Building Works() => Solid(BuildingKind.Industrial, 200, 200, 225, 220, 20f, floors: 5);
        var flats = Solid(BuildingKind.Apartment, 226, 200, 250, 220, 20f);
        // a works yard: its sheds and halls
        var yard = Tile(Works(), flats);
        TownBlocks.Apply(yard, Doors(1251, 1251, 1252));
        Assert.False(TownWorks.Renders(yard, yard.Buildings[0]));
        // a block with flats behind the works' record
        var block = Tile(Works(), flats);
        TownBlocks.Apply(block, Doors(1251, 1122));
        Assert.True(TownWorks.Renders(block, block.Buildings[0]));
        // classes unknown (a version 1 file): not judged by them
        var old = Tile(Works(), flats);
        TownBlocks.Apply(old, Doors(0, 0));
        Assert.True(TownWorks.Renders(old, old.Buildings[0]));
    }
}
