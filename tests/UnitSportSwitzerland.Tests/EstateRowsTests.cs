using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2675 with #2711: a housing estate's block is one design, never cut into a row of houses; estates and rows never dress one wall.</summary>
public class EstateRowsTests
{
    private static ushort Y(int year) => EntranceYear.Of(year, null);

    /// <summary>A flat-roofed box solid, x0..x1 by z0..z1, its walls from 400 to 400 + height.</summary>
    private static Building Box(BuildingKind kind, uint egid, float x1, float z1, float height, int floors)
    {
        const float x0 = 100, z0 = 100;
        float top = 400 + height;
        return new Building
        {
            Kind = kind, Egid = egid, Floors = (byte)floors, MinY = 400, MaxY = top,
            Triangles = [x0, top, z0, x1, top, z0, x0, top, z1, x1, top, z0, x1, top, z1, x0, top, z1],
        };
    }

    /// <summary>Stairwells along the north facade (z 100.6), 20 m apart from x 110, each its own building of flats.</summary>
    private static List<Entrance> Stairwells(params ushort[] years)
    {
        var doors = new List<Entrance>();
        for (int i = 0; i < years.Length; i++)
            doors.Add(new Entrance((uint)(900001 + i), 0, (2 * i + 2).ToString(), 110f + 20f * i, 100.6f, years[i], 1122));
        return doors;
    }

    [Fact]
    public void Le_Lignon_stays_one_design()
    {
        // the snake as the record has it: a shopping centre of one floor, 74 m tall, 1,126 m long; ten stairwells, seven of
        // 1966 and three the register dates 1985: years apart enough for a row of houses (MixedYears), one go for an estate
        var snake = Box(BuildingKind.Commercial, 2043167, 1226, 114, 74f, 1);
        var doors = Stairwells(Y(1966), Y(1966), Y(1966), Y(1985), Y(1966), Y(1966), Y(1985), Y(1966), Y(1985), Y(1966));
        Assert.Equal(HouseRowRule.Verdict.MixedYears, HouseRowRule.Read(snake, doors));
        Assert.Equal(EstateRule.Form.Slab, EstateRule.Of(snake, doors));
        var tile = new BuildingTile { Id = new TileId(2496, 1117), Buildings = [snake] };
        // with the estates: one block, no houses cut along it
        Assert.Null(HouseRowRule.Rows(tile, doors)[0]);
        // with them off (--no-estates, the "before" picture): the row rule alone, as it was
        Assert.Equal(10, Assert.IsType<HouseRowRule.House[]>(HouseRowRule.Rows(tile, doors, estates: false)[0]).Length);
    }

    [Fact]
    public void An_estate_slab_with_several_entrances_is_not_cut_into_rows()
    {
        // a ten-storey slab marked an estate at load (TownBlocks.Apply): its four stairwells' years read apart, and on
        // these doors alone it would be no estate, yet it is never cut into four houses
        var slab = Box(BuildingKind.Apartment, 1001, 180, 114, 30f, 10);
        var doors = Stairwells(Y(1962), Y(1964), Y(1978), Y(1990));
        Assert.True(HouseRowRule.Splits(HouseRowRule.Read(slab, doors)));
        Assert.Equal(EstateRule.Form.None, EstateRule.Of(slab, doors));
        var tile = new BuildingTile { Id = new TileId(2497, 1116), Buildings = [slab] };
        Assert.NotNull(HouseRowRule.Rows(tile, doors)[0]);
        slab.Estate = EstateRule.Form.Slab;
        Assert.Null(HouseRowRule.Rows(tile, doors)[0]);
    }
}
