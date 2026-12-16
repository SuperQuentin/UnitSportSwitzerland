using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2385: town blocks filed as a shed, a garage, a works or a barn are read as buildings of unknown use.</summary>
public class TownBlocksTests
{
    [Fact]
    public void TownBlocksAreReadOnlyInTownsWhenTall()
    {
        // the audit's walls: Nyon's 23 m annex, Lausanne's 35 m garage, Pâquis' 28 m works
        Assert.True(TownBlocks.Reads(BuildingKind.Annex, 23.3f, SettlementClass.OldTown));
        Assert.True(TownBlocks.Reads(BuildingKind.Garage, 34.7f, SettlementClass.OldTown));
        Assert.True(TownBlocks.Reads(BuildingKind.Industrial, 28f, SettlementClass.CityResidential));
        Assert.True(TownBlocks.Reads(BuildingKind.Agricultural, 12f, SettlementClass.CityCentre));
        // a garage row or a shed keeps its kind, even in town
        Assert.False(TownBlocks.Reads(BuildingKind.Garage, 6.1f, SettlementClass.OldTown));
        Assert.False(TownBlocks.Reads(BuildingKind.Annex, 4f, SettlementClass.CityCentre));
        // outside towns nothing changes: a barn in a village, a works in a suburb
        Assert.False(TownBlocks.Reads(BuildingKind.Agricultural, 14f, SettlementClass.Village));
        Assert.False(TownBlocks.Reads(BuildingKind.Industrial, 20f, SettlementClass.Suburb));
        Assert.False(TownBlocks.Reads(BuildingKind.Garage, 20f, SettlementClass.MountainVillage));
        // the kinds that already have storeys are not touched
        Assert.False(TownBlocks.Reads(BuildingKind.Apartment, 20f, SettlementClass.OldTown));
        Assert.False(TownBlocks.Reads(BuildingKind.UnderConstruction, 20f, SettlementClass.OldTown));
    }

    [Fact]
    public void ApplyKeepsEverythingButTheKind()
    {
        TownBlocks.Off = false;
        var shed = new Building { Kind = BuildingKind.Annex, Egid = 7, YearBuilt = 1650, Floors = 0, MinY = 400f, MaxY = 403f, Triangles = [0, 0, 0, 1, 0, 0, 0, 0, 1] };
        var tile = new BuildingTile { Id = new TileId(2507, 1137), Buildings = [shed] };
        // a lone 3 m shed: not a town block wherever it stands
        Assert.Equal(0, TownBlocks.Apply(tile));
        Assert.Same(shed, tile.Buildings[0]);
    }
}
