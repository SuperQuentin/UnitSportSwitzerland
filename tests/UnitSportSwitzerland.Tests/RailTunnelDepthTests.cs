using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A railway's tunnel deep enough for its tube (#3090), on one flat leaf.</summary>
public class RailTunnelDepthTests
{
    private static readonly CubeKey Leaf = LeafFrames.LeafAt(46.8, 8.2);
    private const float Ground = 500;
    private static readonly double Need = RoadFormat.TunnelHeight(RoadClass.Railway) + RailTunnelDepth.Cover;

    /// <summary>A line from west to east every 5 m, <paramref name="depth"/> under the ground.</summary>
    private static RoadSegment Track(float from, float to, float depth, RoadFlags flags, float z = 0)
    {
        int n = (int)((to - from) / 5) + 1;
        return new RoadSegment
        {
            Class = RoadClass.Railway, Flags = flags, Width = 4.5f,
            Points = [.. Enumerable.Range(0, n).SelectMany(i => new[] { from + i * 5f, Ground - depth, z })],
        };
    }

    private static (RoadTile Was, RoadTile Now) Lay(params RoadSegment[] tracks)
    {
        var tile = new RoadTile { Id = default, Segments = [] };
        tile.Segments.AddRange(tracks);
        const int bits = 8;
        int side = (1 << bits) + 1;
        var ground = new CubeTile { Key = Leaf, Bits = bits, Heights = [.. Enumerable.Repeat(Ground, side * side)] };
        return (tile, new RailTunnelDepth(k => k == Leaf ? tile : null, k => k == Leaf ? ground : null).Lay(Leaf, tile));
    }

    private static float Down(RoadTile was, RoadTile now, int segment, int point) =>
        was.Segments[segment].Points[point * 3 + 1] - now.Segments[segment].Points[point * 3 + 1];

    [Fact]
    public void A_shallow_tunnel_goes_down_by_what_its_tube_needs()
    {
        var (was, now) = Lay(Track(-200, 200, 3, RoadFlags.Tunnel));
        Assert.Equal(Need - 3, Down(was, now, 0, 40), 0.05);
    }

    [Fact]
    public void A_deep_one_and_a_track_in_the_open_stay()
    {
        var (was, now) = Lay(Track(-200, 200, 9, RoadFlags.Tunnel), Track(-200, 200, 0, RoadFlags.None, 60));
        Assert.Same(was, now);
    }

    [Fact]
    public void It_goes_down_from_its_mouth_by_no_more_than_the_slope()
    {
        var (was, now) = Lay(Track(-250, -200, 3, RoadFlags.None), Track(-200, 250, 3, RoadFlags.Tunnel));
        for (int i = 0; i < was.Segments[0].PointCount; i++) Assert.InRange(Down(was, now, 0, i), -0.01, 0.11);
        Assert.Equal(0, Down(was, now, 1, 0), 0.01);
        for (int i = 1; i < was.Segments[1].PointCount; i++)
            Assert.InRange(Down(was, now, 1, i) - Down(was, now, 1, i - 1), -0.01, RailTunnelDepth.Grade * 5 + 0.01);
        Assert.Equal(Need - 3, Down(was, now, 1, was.Segments[1].PointCount - 1), 0.05);
    }

    [Fact]
    public void A_platform_goes_down_as_a_whole_with_its_track()
    {
        var tile = new RoadTile { Id = default, Segments = [] };
        tile.Segments.Add(Track(-250, 250, 3, RoadFlags.Tunnel));
        tile.Platforms.Add(new RoadPlatform
        {
            StationName = "Test", Edges = [],
            Outline = [-60, Ground - 3, 2, 60, Ground - 3, 2, 60, Ground - 3, 4.5f, -60, Ground - 3, 4.5f, -60, Ground - 3, 2],
        });
        const int bits = 8;
        int side = (1 << bits) + 1;
        // the ground falls towards the east: every place needs another depth
        var heights = new float[side * side];
        var flat = CubeGeometry.Vertices(Leaf, bits, new float[side * side]);
        for (int k = 0; k < heights.Length; k++) heights[k] = Ground - Math.Clamp(flat[k * 3] / 100, 0, 1);
        var now = new RailTunnelDepth(k => k == Leaf ? tile : null, k => k == Leaf ? new CubeTile { Key = Leaf, Bits = bits, Heights = heights } : null).Lay(Leaf, tile);
        var ring = now.Platforms[0].Outline;
        for (int i = 1; i < 5; i++) Assert.Equal(ring[1], ring[i * 3 + 1], 0.01);
        Assert.True(ring[1] < Ground - 5);
        for (int i = 0; i < tile.Segments[0].PointCount; i++)
            if (Math.Abs(tile.Segments[0].Points[i * 3]) <= 60) Assert.Equal(ring[1], now.Segments[0].Points[i * 3 + 1], 0.01);
    }
}
