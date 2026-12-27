using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3141: a small place's dense core is no city's. The leaf build gives the flat map's classes the size of the place (the
/// register's dwellings within 1 km): a city class under <see cref="Settlement.TownFromDwellings"/> is a village's, a
/// mountain village's high up; an old town and every other class stay, and the flat map itself is left as it is.
/// </summary>
public class PlaceSizeTests
{
    [Theory]
    [InlineData(SettlementClass.CityCentre, 1500, 480f, SettlementClass.Village)]
    [InlineData(SettlementClass.CityResidential, 1500, 480f, SettlementClass.Village)]
    [InlineData(SettlementClass.CityResidential, 700, 1045f, SettlementClass.MountainVillage)]
    [InlineData(SettlementClass.CityCentre, Settlement.TownFromDwellings, 480f, SettlementClass.CityCentre)]
    [InlineData(SettlementClass.CityResidential, 20000, 1045f, SettlementClass.CityResidential)]
    [InlineData(SettlementClass.OldTown, 900, 480f, SettlementClass.OldTown)]
    [InlineData(SettlementClass.Suburb, 900, 480f, SettlementClass.Suburb)]
    [InlineData(SettlementClass.Village, 900, 480f, SettlementClass.Village)]
    [InlineData(SettlementClass.OpenCountry, 0, 480f, SettlementClass.OpenCountry)]
    public void A_city_class_in_a_small_place_is_a_village_s(SettlementClass c, int dwellings, float altitude, SettlementClass expected) =>
        Assert.Equal(expected, Settlement.OfPlaceSize(c, dwellings, altitude));

    private static float[] Box(float cx, float cz, float w, float y0, float top)
    {
        float x0 = cx - w / 2, x1 = cx + w / 2, z0 = cz - w / 2, z1 = cz + w / 2;
        return
        [
            x0, top, z0, x1, top, z0, x1, top, z1,   x0, top, z0, x1, top, z1, x0, top, z1,
            x0, y0, z0, x1, y0, z0, x1, top, z0,     x0, y0, z0, x1, top, z0, x0, top, z0,
            x0, y0, z1, x1, y0, z1, x1, top, z1,     x0, y0, z1, x1, top, z1, x0, top, z1,
            x0, y0, z0, x0, y0, z1, x0, top, z1,     x0, y0, z0, x0, top, z1, x0, top, z0,
            x1, y0, z0, x1, y0, z1, x1, top, z1,     x1, y0, z0, x1, top, z1, x1, top, z0,
        ];
    }

    /// <summary>A tile packed with four-storey blocks of flats at <paramref name="ground"/> m: the city rules' kind of place.</summary>
    private static BuildingTile Dense(float ground)
    {
        var list = new List<Building>();
        for (float x = 20; x < 1000; x += 28)
            for (float z = 20; z < 1000; z += 28)
                list.Add(new Building { Kind = BuildingKind.Apartment, Floors = 4, YearBuilt = 1965, MinY = ground, MaxY = ground + 14f, Triangles = Box(x, z, 20, ground, ground + 14f) });
        return new BuildingTile { Id = new TileId(2580, 1113), Buildings = list };
    }

    private static int City(SettlementMap m) => m.Histogram()[(int)SettlementClass.CityCentre] + m.Histogram()[(int)SettlementClass.CityResidential];

    [Fact]
    public void A_small_place_s_map_has_no_city_cells_and_a_town_s_keeps_them()
    {
        var tile = Dense(480f);
        var flat = SettlementMap.Of(tile);
        int city = City(flat);
        Assert.True(city > 1000, $"the dense tile should read as a city on the flat map ({city} city cells)");

        var small = flat.OfPlaceSize(tile, (_, _) => 1200, out int changed);
        Assert.Equal(0, City(small));
        Assert.Equal(city, changed);
        Assert.Equal(city, small.Histogram()[(int)SettlementClass.Village] - flat.Histogram()[(int)SettlementClass.Village]);

        var town = flat.OfPlaceSize(tile, (_, _) => 12000, out int none);
        Assert.Same(flat, town);
        Assert.Equal(0, none);

        // the flat map itself is left as it is
        Assert.Equal(city, City(SettlementMap.Of(tile)));
    }

    [Fact]
    public void A_small_place_high_up_is_a_mountain_village()
    {
        var tile = Dense(1045f);
        var flat = SettlementMap.Of(tile);
        var small = flat.OfPlaceSize(tile, (_, _) => 700, out int changed);
        Assert.True(changed > 1000);
        Assert.Equal(0, City(small));
        Assert.Equal(changed, small.Histogram()[(int)SettlementClass.MountainVillage] - flat.Histogram()[(int)SettlementClass.MountainVillage]);
    }

    [Fact]
    public void Only_the_cells_of_the_small_part_change()
    {
        // a town whose eastern half lies in a small place's count (a town's edge against a village)
        var tile = Dense(480f);
        var flat = SettlementMap.Of(tile);
        var mixed = flat.OfPlaceSize(tile, (_, c) => c < SettlementMap.Side / 2 ? 9000 : 1500, out _);
        for (int r = 0; r < SettlementMap.Side; r++)
            for (int c = 0; c < SettlementMap.Side / 2; c++)
                Assert.Equal(flat.Cell(r, c), mixed.Cell(r, c));
    }
}
