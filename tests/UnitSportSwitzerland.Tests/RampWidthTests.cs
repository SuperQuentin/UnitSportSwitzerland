using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3509: a one-way ramp takes its profile's paved width by its lanes (Ontario: 8.25 / 11.0 / 14.75 m); its lanes stay 3.75 m at
/// the 0.5 m margin and the rest is right shoulder, so the paint, the ramp planner and the lane graph keep one layout. A profile
/// without ramp widths (Switzerland) keeps the width as before.
/// </summary>
public class RampWidthTests
{
    private static readonly TileId Tile = new(2600, 1200);

    private static CrossSectionPlanner.Line Planned(RoadAttributes a, RulesProfileId rules)
    {
        var pts = new float[3 * 3];
        for (int i = 0; i < 3; i++) (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = (100 + 100 * i, 400f, 500f);
        var line = new CrossSectionPlanner.Line
        {
            Tile = Tile, Write = true,
            Segment = new RoadSegment { Class = RoadClass.Ramp, Surface = RoadSurface.Paved, Width = 8.5f, Points = pts, Attributes = a },
        };
        using (Plane.UseRules(_ => rules)) CrossSectionPlanner.Plan([line], null, new CrossSectionPlanner.Stats());
        return line;
    }

    [Theory]
    [InlineData(1, 8.25f)]
    [InlineData(2, 11.0f)]
    [InlineData(3, 14.75f)]
    public void An_Ontario_one_way_ramp_is_as_wide_as_its_lanes_need(int lanes, float expected)
    {
        var line = Planned(new RoadAttributes(OneWay: 1, LanesForward: (byte)lanes), RulesProfileId.Ontario);
        Assert.Equal(expected, line.Width, 3);
        Assert.Equal((ushort)Math.Round(expected * 100), CrossSectionPlanner.Attributes(line).WidthCm);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_Swiss_ramp_keeps_its_width(int lanes)
    {
        var line = Planned(new RoadAttributes(OneWay: 1, LanesForward: (byte)lanes), RulesProfileId.Switzerland);
        Assert.Equal(RoadCrossSection.TwoWayWidth(RoadClass.Ramp, lanes), line.Width, 3);   // as before #3509
    }

    [Theory]
    [InlineData(1, 8.25f)]
    [InlineData(2, 11.0f)]
    [InlineData(3, 14.75f)]
    public void The_lanes_stay_at_the_margin_and_the_rest_is_shoulder(int lanes, float width)
    {
        var seg = new RoadSegment
        {
            Class = RoadClass.Ramp, Surface = RoadSurface.Paved, Width = width, Points = [0, 0, 0, 0, 0, 100],
            Attributes = new RoadAttributes(OneWay: 1, LanesForward: (byte)lanes),
        };
        // the paint's edge lines (the ramp planner's and the lane drops' layout too): lanes of 3.75 m from the 0.5 m margin
        var edges = PaintEmitter.OneWayEdgeLines(seg);
        Assert.NotNull(edges);
        float half = width * 0.5f, laneLeft = -half + 0.5f, laneRight = laneLeft + lanes * 3.75f;
        Assert.True(Math.Abs(edges!.Value.Left - laneLeft) < 0.2f && Math.Abs(edges.Value.Right - laneRight) < 0.2f,
            $"edge lines at {edges.Value.Left:F2} and {edges.Value.Right:F2}, lanes {laneLeft:F2} to {laneRight:F2}");
        Assert.True(half - laneRight >= 2.5f - 1e-3f, $"a shoulder of {half - laneRight:F2} m");   // the rest: shoulder, never a lane
        // the lane graph's right lane: its centre half a lane inside the right lane edge, inside the pavement
        Assert.Equal(laneRight - 3.75f * 0.5f, RoadCrossSection.RightLaneOffset(RoadClass.Ramp, width, lanes), 3);
    }
}
