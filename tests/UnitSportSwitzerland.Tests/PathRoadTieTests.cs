using System;
using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// #3020: a junction path's end leads onto its own road only. Real pieces of London's build (wide-2944n, #2944's head), in their
/// leaf's plan metres from a point beside the mouths: the lane graph offers every road ending within about a metre, and the
/// path's own one is the road whose lane at the end's offset lies at the path's own point.
/// </summary>
public class PathRoadTieTests
{
    /// <summary>A road end: its point, the point next to it along the road (away from the core) and its width.</summary>
    private static PathRoadTie.RoadEnd Road(float x, float z, float nextX, float nextZ, float width)
    {
        float dx = nextX - x, dz = nextZ - z, l = MathF.Sqrt(dx * dx + dz * dz);
        return new PathRoadTie.RoadEnd(x, z, dx / l, dz / l, width * 0.5f);
    }

    /// <summary>The roads a path end resolves to: its end, offset, its own point there and the point next to it inside the core.</summary>
    private static int[] Own(float endX, float endZ, float offset, float laneX, float laneZ, float innerX, float innerZ, params PathRoadTie.RoadEnd[] roads)
    {
        float dx = laneX - innerX, dz = laneZ - innerZ, l = MathF.Sqrt(dx * dx + dz * dz);
        Span<int> own = stackalloc int[8];
        int n = PathRoadTie.Own(endX, endZ, offset, laneX, laneZ, dx / l, dz / l, roads, own);
        return own[..n].ToArray();
    }

    // London cut 5, the dual carriageway at 43.0305,-81.1774 (nodes 408, 419, 430, 681; leaf F4/L14/2783_1935): the two-way
    // Major (15.53 m) and a one-lane one-way Road (3.30 m) drawn on the same line, both ends shared
    private static readonly PathRoadTie.RoadEnd MajorEnd = Road(0.505f, 0.863f, 6.142f, 10.493f, 15.53f);     // link 318's mouth at node 430
    private static readonly PathRoadTie.RoadEnd RoadEnd = Road(0.505f, 0.863f, 7.912f, 13.518f, 3.30f);       // the one-way along it
    private static readonly PathRoadTie.RoadEnd MajorStart = Road(0f, 0f, -0.212f, -0.361f, 15.53f);        // link 504 from node 430

    [Fact]
    public void A_lane_of_the_dual_carriageway_is_not_the_one_lane_street_on_its_line()
    {
        // node 430, a left turn from link 318's inner lane (offset 2.46): on the Major; the one-way's lane is at 0
        Assert.Equal([0], Own(0.504f, 0.866f, 2.46f, 2.624f, -0.384f, 2.404f, -0.554f, MajorEnd, RoadEnd));
        // through from link 504's start at 7.71 m (driven against its drawing: the one-way cannot be, and is too narrow)
        Assert.Equal([0], Own(0.004f, -0.004f, 7.71f, -6.656f, 3.896f, -6.196f, 4.786f, MajorStart));
    }

    [Fact]
    public void Two_streets_drawn_on_one_line_stay_both_at_their_common_centre()
    {
        // offset 0 on both: nothing tells them apart (a build question, #3020's "drawn twice"); both stay, as before
        Assert.Equal([0, 1], Own(0.504f, 0.866f, 0f, 0.504f, 0.866f, 0.004f, -0.004f, MajorEnd, RoadEnd));
    }

    [Fact]
    public void A_road_behind_the_path_is_never_its_own()
    {
        // the left turn's end at link 504's start (0, 0); link 318's mouth 1 m behind it runs back into the core
        Assert.Equal([0], Own(0.004f, -0.004f, 0f, 0.004f, -0.004f, 0.224f, 0.176f, MajorStart, MajorEnd));
    }

    // London, an exit at 42.9440,-81.1188 (leaf F4/L14/2763_1933): a ramp (8.50 m) ending 0.47 m beside its motorway (14.25 m)
    private static readonly PathRoadTie.RoadEnd Motorway = Road(0f, 0f, 1.064f, -0.143f, 14.25f);
    private static readonly PathRoadTie.RoadEnd Ramp = Road(-0.112f, -0.458f, 0.936f, -0.671f, 8.50f);
    private static readonly PathRoadTie.RoadEnd MotorwayOn = Road(6.404f, -1.694f, 5.471f, -1.334f, 14.25f);
    private static readonly PathRoadTie.RoadEnd RampOn = Road(6.381f, -1.775f, 5.400f, -1.577f, 8.50f);

    [Fact]
    public void A_motorway_path_starts_on_the_motorway_and_a_ramp_path_on_the_ramp()
    {
        foreach (var (off, lx, lz, ix, iz) in new[] { (-4.75f, 0.631f, 4.712f, -12.649f, 6.502f), (0f, 0.001f, 0.002f, -0.489f, 0.062f), (4.75f, -0.639f, -4.708f, -8.509f, -3.648f) })
            Assert.Equal([0], Own(0.001f, 0.002f, off, lx, lz, ix, iz, Motorway, Ramp));
        Assert.Equal([1], Own(-0.109f, -0.458f, 0f, -0.109f, -0.458f, -3.049f, 0.062f, Motorway, Ramp));
    }

    [Fact]
    public void A_path_onto_the_ramp_goes_on_along_the_ramp_and_not_the_motorway_9_cm_away()
    {
        Assert.Equal([1], Own(6.381f, -1.778f, 0f, 6.381f, -1.778f, 6.581f, -1.908f, MotorwayOn, RampOn));
        Assert.Equal([0], Own(6.401f, -1.698f, 0f, 6.401f, -1.698f, 6.601f, -1.868f, MotorwayOn, RampOn));
        Assert.Equal([0], Own(6.401f, -1.698f, 4.75f, 8.111f, 2.732f, 8.361f, 2.732f, MotorwayOn, RampOn));
    }

    [Fact]
    public void Nothing_resolves_where_no_road_has_a_lane_at_the_path_s_point()
    {
        // an older tile, or a road not loaded: none within reach, and the caller keeps every road
        Assert.Empty(Own(0f, 0f, 2f, 9f, 9f, 8f, 8f, Motorway));
    }
}
