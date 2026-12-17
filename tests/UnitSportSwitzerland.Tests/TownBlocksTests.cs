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
    [Fact]
    public void A_town_blocks_dress_follows_its_era()
    {
        // #2459: 19th-century blocks dressed in full, interwar plainer, post-war blocks only a roof edge
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(1890, BuildingKind.Apartment, SettlementClass.CityResidential));
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(1919, BuildingKind.Commercial, SettlementClass.CityCentre));
        Assert.Equal(FacadeDress.Interwar, TownBlocks.DressOf(1920, BuildingKind.Apartment, SettlementClass.CityCentre));
        Assert.Equal(FacadeDress.Interwar, TownBlocks.DressOf(1959, BuildingKind.Civic, SettlementClass.CityResidential));
        Assert.Equal(FacadeDress.Modern, TownBlocks.DressOf(1960, BuildingKind.Apartment, SettlementClass.CityResidential));
        // a block of unknown use (#2385) is dressed like its neighbours
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(1880, BuildingKind.Other, SettlementClass.OldTown));
        // no known year: an old town's block is historic, elsewhere in town interwar
        Assert.Equal(FacadeDress.Historic, TownBlocks.DressOf(0, BuildingKind.Apartment, SettlementClass.OldTown));
        Assert.Equal(FacadeDress.Interwar, TownBlocks.DressOf(0, BuildingKind.Apartment, SettlementClass.CityResidential));
        // villages, suburbs, works and churches keep their own look
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Apartment, SettlementClass.Village));
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Apartment, SettlementClass.Suburb));
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Industrial, SettlementClass.OldTown));
        Assert.Equal(FacadeDress.None, TownBlocks.DressOf(1890, BuildingKind.Sacral, SettlementClass.OldTown));
    }

    [Fact]
    public void A_dressed_walls_frame_reads_as_a_wall_and_decodes()
    {
        Assert.Equal(0f, TownBlocks.DressFrame(FacadeDress.None, 12f));
        foreach (var dress in new[] { FacadeDress.Modern, FacadeDress.Interwar, FacadeDress.Historic })
            foreach (float len in new[] { 0f, 3.7f, 18.84f, 998.5f, 2400f })
            {
                float w = TownBlocks.DressFrame(dress, len);
                // every roof-kind test is w > 0.5 or w < 0.5: a dressed wall must stay below
                Assert.True(w < 0.5f);
                // the shader's decoding
                float rw = System.Math.Max(-w, 0f);
                float d = System.MathF.Floor(rw / 1000f + 1e-4f);
                Assert.Equal((int)dress, (int)d);
                Assert.Equal(System.Math.Min(len, 999f), rw - d * 1000f, 2);
            }
    }
}
