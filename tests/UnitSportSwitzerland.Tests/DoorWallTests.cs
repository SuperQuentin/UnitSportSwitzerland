using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The wall behind a door (#3070): a joined solid whose eave is storeys up can have a low yard wall in front, and a door or a
/// shop front goes only where the wall it stands on is as high as it is.
/// </summary>
public class DoorWallTests
{
    /// <summary>A wall facing -Z along X from x0 to x1, from y0 to y1, at depth z.</summary>
    private static IEnumerable<float> Wall(float x0, float x1, float y0, float y1, float z = 0f) =>
    [
        x0, y0, z, x1, y0, z, x1, y1, z,
        x0, y0, z, x1, y1, z, x0, y1, z,
    ];

    private static DoorWall Of(params IEnumerable<float>[] walls)
    {
        float[] t = walls.SelectMany(w => w).ToArray();
        var ys = t.Where((_, i) => i % 3 == 1).ToList();
        return new DoorWall(new Building { Triangles = t, MinY = ys.Min(), MaxY = ys.Max() });
    }

    private static readonly Vector3 Out = new(0, 0, -1);
    private static Vector3 At(float x, float y = 0f) => new(x, y, -0.03f);

    [Fact]
    public void ALowYardWallBeforeATallHouseHoldsNoDoor()
    {
        // the yard wall 1.4 m high, the house 4 m behind it
        var wall = Of(Wall(0, 10, 0, 1.4f), Wall(0, 10, 0, 12f, 4f));
        Assert.Equal(1.4f, wall.TopBehind(At(5), Out, 1.2f), 2);
        Assert.Equal(0f, wall.Fits(At(5), Out, 1.2f, 2.4f, 2.0f));
        Assert.Equal(0f, wall.SpanWithin(At(5), Out, 4f, 2.6f));
    }

    [Fact]
    public void AWallOfItsHeightKeepsTheDoorAsItIs()
    {
        var wall = Of(Wall(0, 10, 0, 3f));
        Assert.Equal(2.4f, wall.Fits(At(5), Out, 1.2f, 2.4f, 2.0f));
        Assert.Equal(4f, wall.SpanWithin(At(5), Out, 4f, 2.6f));
        // the frame may stand a hand over the wall, under a sloping eave
        Assert.Equal(3.05f, wall.Fits(At(5), Out, 1.2f, 3.05f, 2.0f));
    }

    [Fact]
    public void AWallALittleLowCutsTheDoorToWhatItHolds()
    {
        var wall = Of(Wall(0, 10, 0, 2.2f));
        Assert.Equal(2.2f, wall.Fits(At(5), Out, 1.2f, 2.6f, 2.0f), 2);
        Assert.Equal(0f, wall.Fits(At(5), Out, 1.2f, 2.6f, 2.5f));
    }

    [Fact]
    public void ADoorHalfOverTheTallWallIsNoDoorAndTheFrontEndsWithTheWall()
    {
        // 1.4 m high up to x 4, then storeys
        var wall = Of(Wall(0, 4, 0, 1.4f), Wall(4, 12, 0, 9f));
        Assert.Equal(0f, wall.Fits(At(4.2f), Out, 1.2f, 2.4f, 2.0f));
        Assert.Equal(2.4f, wall.Fits(At(4.8f), Out, 1.2f, 2.4f, 2.0f));
        Assert.InRange(wall.SpanWithin(At(6f), Out, 6f, 2.6f), 3.4f, 4.0f);
    }

    [Fact]
    public void AWallInPiecesIsOneWallAndAGapEndsIt()
    {
        var storeys = Of(Wall(0, 10, 0, 1.5f), Wall(0, 10, 1.5f, 3f, 0.05f), Wall(0, 10, 3.05f, 6f));
        Assert.Equal(6f, storeys.Top(At(5), Out), 2);
        // an upper storey over an open porch is no wall behind a door
        var porch = Of(Wall(0, 10, 0, 1.4f), Wall(0, 10, 3f, 6f));
        Assert.Equal(1.4f, porch.Top(At(5), Out), 2);
        Assert.True(float.IsNegativeInfinity(Of(Wall(0, 10, 3f, 6f), Wall(20, 21, 0, 1)).Top(At(5), Out)));
    }

    [Fact]
    public void ASillUnderTheSolidsBaseAsksTheWallAboveItsFooting()
    {
        var wall = Of(Wall(0, 10, 2f, 6f));
        Assert.Equal(2.2f, wall.Fits(At(5, 0.5f), Out, 1.2f, 2.2f, 2.2f));
    }

    [Fact]
    public void AnotherSidesWallIsNotBehindTheDoor()
    {
        // a wall square to the door's, its end in the door's plane
        var wall = Of(Wall(0, 10, 0, 1.4f), [5f, 0f, 0f, 5f, 0f, 8f, 5f, 9f, 8f, 5f, 0f, 0f, 5f, 9f, 8f, 5f, 9f, 0f]);
        Assert.Equal(1.4f, wall.Top(At(5), Out), 2);
    }
}
