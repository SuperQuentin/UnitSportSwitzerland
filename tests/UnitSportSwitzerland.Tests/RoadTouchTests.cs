using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What counts as road under a parked vehicle or a pallet (#3357).</summary>
public class RoadTouchTests
{
    private static RoadTransitionStrip Lane(int id, float width) => new() { Kind = StripKind.CarLane, Id = id, Widths = [width, width] };

    // Meyrin's street, drawn east along z 0: 3.3 m by its width, four lanes by its strips (8.5 m left of the line, 7.3 m right)
    private static readonly RoadSegment Street = new() { Class = RoadClass.Road, Width = 3.3f, Points = [0, 0, 0, 100, 0, 0] };
    private static readonly RoadTransition Lanes = new()
    {
        Segment = Street, Stations = [0, 100], Centre = [0, 0], Anchor = 1,
        Strips = [Lane(1, 8.5f), Lane(2, 3.5f), Lane(3, 3.8f), new() { Kind = StripKind.Sidewalk, Id = 4, Widths = [2, 2] }],
    };

    private static RoadTile Tile(List<RoadTransition>? transitions = null, List<RoadJunction>? junctions = null) =>
        new() { Segments = [Street], Transitions = transitions ?? [], Junctions = junctions ?? [] };

    [Fact]
    public void ATransitionsLanesAreRoadOnBothSides()
    {
        var plain = Tile();
        var wide = Tile([Lanes]);
        Assert.False(RoadSurfaces.Touches(plain, 50, -6, 1.6));
        Assert.True(RoadSurfaces.Touches(wide, 50, -6, 1.6));
        Assert.True(RoadSurfaces.Touches(wide, 50, -10, 1.6));    // its side reaches in over the kerb
        Assert.False(RoadSurfaces.Touches(wide, 50, -10.2, 1.6));
        Assert.True(RoadSurfaces.Touches(wide, 50, 7, 0));
        Assert.False(RoadSurfaces.Touches(wide, 50, 9, 1.6));     // the pavement is not the carriageway, as before
    }

    [Fact]
    public void APlainRoadIsItsWidth()
    {
        Assert.True(RoadSurfaces.Touches(Tile(), 50, 3.2, 1.6));
        Assert.False(RoadSurfaces.Touches(Tile(), 50, 3.3, 1.6));
        Assert.False(RoadSurfaces.Touches(Tile(), 104, 0, 1.6));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]   // a deck overhead is no ground
    public void AJunctionsSurfaceIsRoad(int layer, bool road)
    {
        // a square 20 m across, its middle 40 m off the street, the triangles wound either way
        var core = new RoadJunction
        {
            Class = RoadClass.Road, Layer = (sbyte)layer,
            Vertices = [40, 0, 30, 60, 0, 30, 60, 0, 50, 40, 0, 50], Indices = [0, 1, 2, 0, 3, 2],
        };
        var tile = Tile(junctions: [core]);
        Assert.Equal(road, RoadSurfaces.Touches(tile, 55, 35, 0.1));
        Assert.Equal(road, RoadSurfaces.Touches(tile, 45, 45, 0.1));
        Assert.Equal(road, RoadSurfaces.Touches(tile, 61, 40, 1.6));
        Assert.False(RoadSurfaces.Touches(tile, 62, 40, 1.6));
    }

    [Fact]
    public void FootpathsAndRailsCountByTheirWidthAndATunnelNot()
    {
        RoadTile One(RoadClass c, RoadFlags flags = RoadFlags.None) =>
            new() { Segments = [new() { Class = c, Flags = flags, Width = 3, Points = [0, 0, 0, 100, 0, 0] }] };
        Assert.True(RoadSurfaces.Touches(One(RoadClass.Path), 50, 2.5, 1.6));
        Assert.True(RoadSurfaces.Touches(One(RoadClass.Railway), 50, 2.5, 1.6));
        Assert.True(RoadSurfaces.Touches(One(RoadClass.Road, RoadFlags.Bridge), 50, 2.5, 1.6));
        Assert.False(RoadSurfaces.Touches(One(RoadClass.Road, RoadFlags.Tunnel), 50, 0, 1.6));
        Assert.False(RoadSurfaces.Touches(One(RoadClass.Cableway), 50, 0, 1.6));
    }

    [Fact]
    public void ATileHasOneIndex()
    {
        var tile = Tile([Lanes]);
        Assert.Same(RoadSurfaces.Of(tile), RoadSurfaces.Of(tile));
        Assert.NotSame(RoadSurfaces.Of(tile), RoadSurfaces.Of(Tile([Lanes])));
    }
}
