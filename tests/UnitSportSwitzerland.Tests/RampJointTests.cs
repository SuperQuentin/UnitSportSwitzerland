using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A joint inside a ramp beside a freeway (#3482). OSM splits a ramp into two ways where its lanes change, often while it still
/// runs beside the carriageway (London's eastbound 401 exit at 42.9351,-81.1851, 1 lane then 2). Tested end by end, the first
/// piece's end read as an entrance and the second's start as an exit, and the carriageway got an added lane between them that
/// no one drives. Split or whole, the same ramp gives the same plan; a joint where a third road ends is a fork, and stays one.
/// </summary>
public sealed class RampJointTests
{
    private const float Axis = 500, MotorwayWidth = 10.5f, RampWidth = 6f;

    private static RoadSegment Ramp(int lanes, params (float X, float Z)[] pts) => new()
    {
        Class = RoadClass.Ramp, Surface = RoadSurface.Paved, Width = RampWidth + (lanes - 1) * 3.5f,
        Points = pts.SelectMany(p => new[] { p.X, 0f, p.Z }).ToArray(),
        Attributes = new RoadAttributes(OneWay: 1, LanesForward: (byte)lanes),
    };

    /// <summary>A two-lane carriageway eastward along z 500 (south is its right) and the ramps; the planner's counts, lines and strips.</summary>
    private static (RampPlanner.Stats Stats, List<RoadPaint> Paint, List<RoadAreaProp> Areas) Plan(params RoadSegment[] ramps)
    {
        var main = new RoadSegment
        {
            Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = MotorwayWidth,
            Points = [0, 0, Axis, 800, 0, Axis, 1600, 0, Axis],
            Attributes = new RoadAttributes(OneWay: 1, LanesForward: 2),
        };
        var segments = new List<RoadSegment> { main };
        segments.AddRange(ramps);
        var stats = new RampPlanner.Stats();
        var paint = new List<RoadPaint>();
        var areas = new List<RoadAreaProp>();
        RampPlanner.Plan(segments, paint, areas, [paint], stats);
        return (stats, paint, areas);
    }

    private static void Same((RampPlanner.Stats Stats, List<RoadPaint> Paint, List<RoadAreaProp> Areas) whole,
        (RampPlanner.Stats Stats, List<RoadPaint> Paint, List<RoadAreaProp> Areas) split)
    {
        Assert.Equal(whole.Stats.Exits, split.Stats.Exits);
        Assert.Equal(whole.Stats.Entrances, split.Stats.Entrances);
        Assert.Equal(whole.Stats.Weaves, split.Stats.Weaves);
        Assert.Equal(whole.Stats.LaneM, split.Stats.LaneM, 3);
        Assert.Equal(whole.Paint.Count, split.Paint.Count);
        Assert.Equal(whole.Areas.Count, split.Areas.Count);
        // the strips lie where the whole ramp's do, within half a metre: the gore walks the ramp from its end, and on a split
        // ramp only over the piece at the carriageway (20 m here), so its outline may differ by centimetres. An added lane no
        // one drives would be strips of their own (more of them) or metres off.
        for (int i = 0; i < whole.Areas.Count; i++)
        {
            var (w, s) = (whole.Areas[i].Vertices, split.Areas[i].Vertices);
            Assert.Equal(w.Length, s.Length);
            double off = 0;
            for (int k = 0; k < w.Length; k++) off = Math.Max(off, Math.Abs(w[k] - s[k]));
            Assert.True(off < 0.5, $"strip {i}: a vertex {off:F2} m off the whole ramp's");
        }
    }

    [Fact]
    public void A_split_exit_ramp_plans_as_the_whole_ramp()
    {
        // the exit leaves at x 400; OSM's second way, from x 420 on (10 m off the axis, still beside the carriageway), has two lanes
        var whole = Plan(Ramp(1, (400, 508), (420, 510), (440, 512), (500, 530), (600, 580)));
        var split = Plan(Ramp(1, (400, 508), (420, 510)), Ramp(2, (420, 510), (440, 512), (500, 530), (600, 580)));
        Assert.Equal(1, whole.Stats.Exits);
        Assert.Equal(0, whole.Stats.Entrances);
        Assert.Equal(2, split.Stats.Joints);
        Same(whole, split);
    }

    [Fact]
    public void A_split_entrance_ramp_plans_as_the_whole_ramp()
    {
        var whole = Plan(Ramp(1, (650, 590), (750, 540), (810, 513), (830, 510), (850, 508)));
        var split = Plan(Ramp(2, (650, 590), (750, 540), (810, 513), (830, 510)), Ramp(1, (830, 510), (850, 508)));
        Assert.Equal(0, whole.Stats.Exits);
        Assert.Equal(1, whole.Stats.Entrances);
        Assert.Equal(2, split.Stats.Joints);
        Same(whole, split);
    }

    [Fact]
    public void Without_the_joint_rule_the_split_ramp_would_add_a_lane()
    {
        // the counter-case the rule exists for: the second piece's start alone, beside the carriageway, is read as an exit
        var piece = Plan(Ramp(2, (420, 510), (440, 512), (500, 530), (600, 580)));
        Assert.Equal(1, piece.Stats.Exits);
    }

    [Fact]
    public void A_joint_where_a_third_road_ends_is_no_joint()
    {
        // a service road ends at the joint: three ends meet, so the planner keeps reading the two ramp ends as before
        var service = new RoadSegment
        {
            Class = RoadClass.Lane, Surface = RoadSurface.Paved, Width = 4,
            Points = [420, 0, 510, 420, 0, 600],
            Attributes = new RoadAttributes(OneWay: 0, LanesForward: 1),
        };
        var split = Plan(Ramp(1, (400, 508), (420, 510)), Ramp(2, (420, 510), (440, 512), (500, 530), (600, 580)), service);
        Assert.Equal(0, split.Stats.Joints);
    }
}
