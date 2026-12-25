using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The old regional looks only on buildings that can be old (#2775): the register's period read as a year by the tile build,
/// and, where no year is known, the storeys-and-height rule that the register's years of the flat tiles chose.
/// </summary>
public sealed class OldLooksAgeTests
{
    private static Building Box(ushort year, byte floors, float h, float w = 12f, float d = 9f, BuildingKind kind = BuildingKind.House)
    {
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange(new[] { a.X, a.Y, a.Z, c.X, c.Y, c.Z, b.X, b.Y, b.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 f) { Tri(a, b, c); Tri(a, c, f); }
        float y0 = 500f, eave = 500f + 0.6f * h, top = 500f + h;
        Quad(new(0, y0, d), new(w, y0, d), new(w, eave, d), new(0, eave, d));
        Quad(new(w, y0, 0), new(0, y0, 0), new(0, eave, 0), new(w, eave, 0));
        Quad(new(0, y0, 0), new(0, y0, d), new(0, eave, d), new(0, eave, 0));
        Quad(new(w, y0, d), new(w, y0, 0), new(w, eave, 0), new(w, eave, d));
        Quad(new(0, eave, d), new(w, eave, d), new(w, top, d / 2), new(0, top, d / 2));
        Quad(new(w, eave, 0), new(0, eave, 0), new(0, top, d / 2), new(w, top, d / 2));
        return new Building { Kind = kind, YearBuilt = year, Floors = floors, MinY = y0, MaxY = top, Triangles = t.ToArray() };
    }

    private static RegionalLook Look(LowlandRegion region, Building b)
    {
        var (_, length, width) = VillageHouses.Extent(b);
        return VillageHouses.Of(region, b, true, length, width);
    }

    [Fact]
    public void The_register_s_period_is_read_as_its_last_year()
    {
        Assert.Equal(1872, EntranceYear.LastYear(1872, 8011));   // the year beats the period
        Assert.Equal(1918, EntranceYear.LastYear(null, 8011));   // before 1919: never its middle, 1709
        Assert.Equal(1945, EntranceYear.LastYear(null, 8012));
        Assert.Equal(1970, EntranceYear.LastYear(0, 8014));
        Assert.Null(EntranceYear.LastYear(null, null));
        Assert.Null(EntranceYear.LastYear(null, 9999));
    }

    [Theory]
    // no year: up to three storeys and 13 m or more is mostly old (a steep roof over three storeys); lower is mostly new
    [InlineData(0, 3, 14f, true)]
    [InlineData(0, 2, 13f, true)]
    [InlineData(0, 2, 11f, false)]
    [InlineData(0, 3, 9f, false)]
    [InlineData(0, 4, 15f, false)]
    // no storey count: sheds, annexes and the register's gaps, mostly unknown: the look's own rules decide
    [InlineData(0, 0, 8f, true)]
    // a known year: the look's own year limits decide
    [InlineData(1890, 2, 9f, true)]
    [InlineData(1975, 2, 9f, true)]
    public void A_building_of_no_year_may_be_old_only_when_it_stands_tall(int year, int floors, float h, bool may) =>
        Assert.Equal(may, VillageHouses.MayBeOld(Box((ushort)year, (byte)floors, h)));

    [Fact]
    public void A_low_house_of_no_year_keeps_the_village_facade_and_a_tall_one_its_old_look()
    {
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.Romand, Box(0, 2, 10f)));
        Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Romand, Box(0, 3, 14f)));
        Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Romand, Box(1850, 2, 10f)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, Box(0, 2, 10f)));
        Assert.NotEqual(RegionalLook.None, Look(LowlandRegion.ValaisValley, Box(0, 3, 14f)));
        Assert.Equal(RegionalLook.None, Look(LowlandRegion.ValaisValley, Box(0, 4, 15f)));
    }

    [Fact]
    public void The_switch_puts_the_looks_back_as_they_were()
    {
        try
        {
            VillageHouses.AgeGateOff = true;
            Assert.Equal(RegionalLook.OldVillage, Look(LowlandRegion.Romand, Box(0, 2, 10f)));
        }
        finally { VillageHouses.AgeGateOff = false; }
    }

    /// <summary>
    /// The gate only where the file carries the register's years (#2775): on today's map (files from before, no flag) a
    /// low house of no year keeps its old look as on main; in a rebuilt one it is a house the register gives no year.
    /// </summary>
    [Fact]
    public void The_age_gate_holds_only_in_files_with_the_register_years()
    {
        var low = Box(0, 2, 10f);
        var (_, length, width) = VillageHouses.Extent(low);
        Assert.Equal(RegionalLook.OldVillage, VillageHouses.Of(LowlandRegion.Romand, low, true, length, width, registerYears: false));
        Assert.Equal(RegionalLook.None, VillageHouses.Of(LowlandRegion.Romand, low, true, length, width, registerYears: true));
        Assert.True(VillageHouses.MayBeOld(low, registerYears: false));
        Assert.False(VillageHouses.MayBeOld(low, registerYears: true));
        // the game asks through the tile: an old tile keeps the look, a marked one gates it
        var oldTile = new BuildingTile { Buildings = [low] };
        var newTile = new BuildingTile { Buildings = [low], RegisterYears = true };
        Assert.Equal(RegionalLook.OldVillage, RegionalLooks.Pick("VD", 450f, SettlementClass.Village, low, true, 1u, out _, tile: oldTile, index: 0));
        Assert.Equal(RegionalLook.None, RegionalLooks.Pick("VD", 450f, SettlementClass.Village, low, true, 1u, out _, tile: newTile, index: 0));
        // Valais too
        Assert.NotEqual(RegionalLook.None, RegionalLooks.Pick("VS", 480f, SettlementClass.Village, low, true, 1u, out _, tile: oldTile, index: 0));
        Assert.Equal(RegionalLook.None, RegionalLooks.Pick("VS", 480f, SettlementClass.Village, low, true, 1u, out _, tile: newTile, index: 0));
    }
}
