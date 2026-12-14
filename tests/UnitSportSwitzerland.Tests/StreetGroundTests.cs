using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Street ground (#2276) reads S1's settlement class (#2296): setts on an old town's narrow streets, nothing without a map.</summary>
public sealed class StreetGroundTests
{
    private static readonly TileId Tile = new(2500, 1117);

    private static RoadSegment Lane(float x0, float x1, float z, float width = 4f) => new()
    {
        Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = width, Points = [x0, 0, z, x1, 0, z],
        Attributes = new RoadAttributes(Flags: RoadAttrFlags.Urban),
    };

    [Fact]
    public void AnOldTownsNarrowStreetsGetSetts()
    {
        var old = StreetGround.OldTownCells(SettlementMap.Uniform(Tile, SettlementClass.OldTown));
        Assert.Equal(StreetGround.Ground.Setts, StreetGround.Of(Lane(400, 440, 500), old));
        // a wide street in it stays asphalt
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Lane(400, 440, 500, width: 9f), old));
        Assert.True(StreetGround.PavedSidewalk(Lane(400, 440, 500), old));
    }

    [Fact]
    public void NoMapOrNoOldTownNoSetts()
    {
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Lane(400, 440, 500), StreetGround.OldTownCells(null)));
        var centre = StreetGround.OldTownCells(SettlementMap.Uniform(Tile, SettlementClass.CityCentre));
        Assert.Equal(StreetGround.Ground.Asphalt, StreetGround.Of(Lane(400, 440, 500), centre));
        Assert.False(StreetGround.PavedSidewalk(Lane(400, 440, 500), centre));
    }

    [Fact]
    public void ASquareInsideTheOldTownKeepsItsSetts()
    {
        var cells = new SettlementClass[SettlementMap.Side * SettlementMap.Side];
        Array.Fill(cells, SettlementClass.CityCentre);
        for (int r = 10; r < 30; r++)
            for (int c = 10; c < 30; c++) cells[r * SettlementMap.Side + c] = SettlementClass.OldTown;
        cells[20 * SettlementMap.Side + 20] = SettlementClass.CityCentre;   // a square classed centre by its own numbers
        var old = StreetGround.OldTownCells(SettlementMap.FromCells(Tile, cells));
        Assert.True(old[20 * StreetGround.Cells + 20]);
        Assert.False(old[5 * StreetGround.Cells + 5]);
        // the old town's edge does not grow into the centre round it
        Assert.False(old[20 * StreetGround.Cells + 30]);
    }
}
