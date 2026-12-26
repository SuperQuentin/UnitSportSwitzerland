using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>What the realistic water is told of its place (#2792): currents run downhill along the mapped lines, lakes have none.</summary>
public class WaterCurrentsTests
{
    private static RoadTile Line(float y0, float y1, RoadClass cls = RoadClass.Watercourse, float width = 2f) => new()
    {
        Id = new TileId(2600, 1200),
        Segments = [new RoadSegment { Class = cls, Width = width, Points = [100, y0, 500, 300, (y0 + y1) / 2, 500, 500, y1, 500] }],
    };

    [Theory]
    [InlineData(501f, 500f, 1f)]
    [InlineData(500f, 501f, -1f)]   // drawn upstream: the water still runs down
    public void CurrentRunsDownhill(float y0, float y1, float sign)
    {
        var (flows, bodies) = WaterCurrents.Tell([new Vector3(300, 500, 510), new Vector3(300, 500, 700)], Line(y0, y1));
        Assert.InRange(flows[0].X * sign, 1.5f, 3.2f);
        Assert.InRange(flows[0].Y, -0.05f, 0.05f);
        Assert.Equal(WaterCurrents.River, bodies[0].R, 0.01);   // the tile is at Bern: the Aare
        // 200 m away: still water
        Assert.Equal(Vector2.Zero, flows[1]);
        Assert.Equal(WaterCurrents.Lake, bodies[1].R, 0.01);
        Assert.Equal(0f, bodies[1].A);
    }

    [Fact]
    public void LakeAxisHasNoCurrent()
    {
        var (flows, bodies) = WaterCurrents.Tell([new Vector3(300, 372, 500)], Line(372f, 372f));
        Assert.Equal(Vector2.Zero, flows[0]);
        Assert.Equal(WaterCurrents.Lake, bodies[0].R, 0.01);
    }

    [Theory]
    [InlineData(2600500, 1199500, true)]    // Bern
    [InlineData(2593500, 1119500, true)]    // the Rhône at Sion
    [InlineData(2499500, 1117500, false)]   // the Rhône below Geneva: clear out of the lake
    [InlineData(2683500, 1247500, false)]   // the Limmat at Zurich
    [InlineData(2531500, 1155500, false)]   // the Venoge
    public void OnlyGlacierRiversAreTurquoise(double e, double n, bool turquoise) =>
        Assert.Equal(turquoise ? WaterCurrents.River : WaterCurrents.Lowland, WaterCurrents.RiverBody(e, n));

    [Fact]
    public void LakesByAltitude()
    {
        Assert.Equal(WaterCurrents.Lake, WaterCurrents.LakeBody(372f));
        Assert.Equal(WaterCurrents.Glacier, WaterCurrents.LakeBody(2249f));
        Assert.InRange(WaterCurrents.LakeBody(564f), WaterCurrents.River, WaterCurrents.Glacier);
    }

    [Theory]
    [InlineData(540f, 500f)]
    [InlineData(500f, 540f)]
    public void ChannelCountsItsMetresDownstream(float y0, float y1)
    {
        var told = new List<(Vector2 Flow, Color Body)>();
        WaterCurrents.Channel([100, y0, 500, 300, (y0 + y1) / 2, 500, 500, y1, 500], 0, 3, 1f, told);
        Assert.Equal(6, told.Count);
        for (int i = 2; i < told.Count; i += 2)
            Assert.Equal(y0 > y1 ? 200f : -200f, told[i].Flow.X - told[i - 2].Flow.X, 0.1f);
        Assert.Equal((-1f, 1f), (told[0].Flow.Y, told[1].Flow.Y));
        Assert.Equal(0.1f, told[2].Body.B, 0.01f);
        Assert.Equal(0f, told[2].Body.A);
    }
}
