using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3280: what of a road tile nothing may stand on, as it is drawn (docs/notes/world/road-surfaces.md).</summary>
public class RoadSurfacesTests
{
    /// <summary>A straight road along x from 100 to 900 m at z = 500, 8 m wide.</summary>
    private static RoadSegment Street(RoadFlags flags = RoadFlags.None, RoadAttributes attributes = default) => new()
    {
        Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 8, Flags = flags, Attributes = attributes,
        Points = [100, 400, 500, 500, 400, 500, 900, 400, 500],
    };

    private static RoadTile Tile(params RoadSegment[] segments) => new() { Id = new TileId(2600, 1200), Segments = [.. segments] };

    [Fact]
    public void ACarriagewayReachesItsWidthAndTheMargin()
    {
        var on = new RoadSurfaces(Tile(Street()));
        Assert.True(on.OnRoad(300, 500));
        Assert.True(on.OnRoad(300, 503.9));
        Assert.False(on.OnRoad(300, 504.2));
        Assert.True(on.OnRoad(300, 504.2, 0.5));
        Assert.False(on.OnRoad(300, 505, 0.5));
        Assert.False(on.OnRoad(50, 500));
    }

    [Fact]
    public void AShiftedKerbIsFollowedWhereThePlainWidthEnds()
    {
        // the kerbs move out to 4 m more at the road's end
        var on = new RoadSurfaces(Tile(Street(attributes: new RoadAttributes(Left: new RoadSide(ShiftEndCm: 400), Right: new RoadSide(ShiftEndCm: 400)))));
        Assert.True(on.OnRoad(890, 507) && on.OnRoad(890, 493));
        Assert.False(on.OnRoad(110, 507));
    }

    [Fact]
    public void AJunctionCoreIsRoad()
    {
        var tile = Tile(Street());
        tile.Junctions.Add(new RoadJunction { Class = RoadClass.Road, Vertices = [480, 400, 480, 520, 400, 480, 520, 400, 520, 480, 400, 520], Indices = [0, 1, 2, 0, 2, 3] });
        var on = new RoadSurfaces(tile);
        Assert.True(on.OnRoad(500, 515) && on.OnRoad(485, 485));
        Assert.False(on.OnRoad(500, 525));
    }

    [Fact]
    public void ARaisedIslandIsGroundOnlyWhenAsked()
    {
        var tile = Tile(Street());
        tile.AreaProps.Add(new RoadAreaProp { Type = AreaPropType.Island, Height = 0.12f, Vertices = [298, 400, 499, 302, 400, 499, 302, 400, 501, 298, 400, 501], Indices = [0, 1, 2, 0, 2, 3] });
        Assert.False(new RoadSurfaces(tile).OnRoad(300, 500));
        Assert.True(new RoadSurfaces(tile, islands: false).OnRoad(300, 500));
    }

    [Fact]
    public void TunnelsAreLeftOutAndBridgesUnlessAsked()
    {
        Assert.False(new RoadSurfaces(Tile(Street(RoadFlags.Tunnel)), bridges: true).OnRoad(300, 500));
        Assert.False(new RoadSurfaces(Tile(Street(RoadFlags.Bridge))).OnRoad(300, 500));
        Assert.True(new RoadSurfaces(Tile(Street(RoadFlags.Bridge)), bridges: true).OnRoad(300, 500));
    }

    [Theory]
    [InlineData(PaintType.YellowSolid)]
    [InlineData(PaintType.WhiteSolid)]
    public void ACrosswalkIsItsBarsBoxYellowOrWhite(PaintType type)
    {
        // eight bars across the carriageway at x 498-502
        var v = new List<float>();
        for (int k = 0; k < 8; k++)
        {
            float z0 = 496.3f + k * 0.925f, z1 = z0 + 0.5f;
            v.AddRange([498, 400, z0, 502, 400, z0, 502, 400, z1, 498, 400, z1]);
        }
        var tile = Tile(Street());
        tile.Paint.Add(new RoadPaint { Shape = PaintShape.Triangles, Type = type, Vertices = v.ToArray() });
        var on = new RoadSurfaces(tile);
        Assert.Equal(1, on.Crosswalks);
        Assert.True(on.OnCrosswalk(500, 500));
        Assert.True(on.OnCrosswalk(503, 500, 1.5f));
        Assert.False(on.OnCrosswalk(503, 500));
        Assert.False(on.OnCrosswalk(506, 500, 1.5f));
    }
}
