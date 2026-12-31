using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A lane closing or opening at a plain node meets the narrower piece's pavement edge for edge (#3505): OSM draws a 1-lane and a
/// 2-lane ramp both 8.5 m wide, and the transition's right margin stayed the wider piece's, so the edge stepped a whole lane.
/// </summary>
public class LaneDropMarginTests
{
    [Fact]
    public void A_lane_opening_on_an_equally_wide_ramp_keeps_the_pavement_edge()
    {
        // travel east: the 1-lane piece, then the 2-lane piece, both 8.5 m (London 401, w439927232 into w439927233)
        var t = Single(Ramp(1, 8.5f, [0, 0, 0, 100, 0, 0]), Ramp(2, 8.5f, [100, 0, 0, 300, 0, 0]));
        // the node is the wide piece's travel start: there it is as wide as the 1-lane piece, and its left edge lies where that one's does
        Assert.Equal(8.5, Total(t, 0), 2);
        Assert.Equal(-4.25, t.Centre[0], 2);
        // past the taper the 2-lane piece's own section
        Assert.Equal(8.5, Total(t, t.Stations.Length - 1), 2);
        // the opening lane is closed at the node, open at the end; the pavement it does not take yet is the right margin
        var lanes = t.Strips.Where(s => s.Kind == StripKind.CarLane).ToList();
        Assert.Equal(2, lanes.Count);
        Assert.Equal(0, lanes[1].Widths[0], 2);
        Assert.Equal(lanes[0].Widths[0], lanes[1].Widths[^1], 2);
        var right = t.Strips.Last(s => s.Kind == StripKind.Hatch);
        Assert.True(right.Widths[0] > right.Widths[^1] + 3, $"right margin {right.Widths[0]:F2} at the node, {right.Widths[^1]:F2} past the taper");
    }

    [Fact]
    public void A_lane_closing_onto_a_piece_one_lane_narrower_keeps_its_margins()
    {
        // TLM's way: the narrower piece narrower by the lane; the margins stay as they were before #3505
        float lane = RoadCrossSection.LaneWidth(RoadClass.Motorway);
        float wide = RoadCrossSection.OneWayWidth(RoadClass.Motorway, 2), narrow = RoadCrossSection.OneWayWidth(RoadClass.Motorway, 1);
        Assert.Equal(lane, wide - narrow, 3);
        var t = Single(Motorway(2, wide, [0, 0, 0, 400, 0, 0]), Motorway(1, narrow, [400, 0, 0, 1000, 0, 0]));
        Assert.Equal(narrow, Total(t, t.Stations.Length - 1), 2);
        Assert.Equal(wide, Total(t, 0), 2);
        foreach (var h in t.Strips.Where(s => s.Kind == StripKind.Hatch))
            Assert.All(h.Widths, w => Assert.Equal(h.Widths[0], w, 3));
    }

    private static RoadTransition Single(params RoadSegment[] segments)
    {
        var lines = new List<RoadPaint>();
        var list = segments.ToList();
        var drops = LaneDrops.Plan(list, lines, [lines], new LaneDrops.Stats());
        return Assert.Single(drops);
    }

    private static double Total(RoadTransition t, int station) => t.Strips.Sum(s => (double)s.Widths[station]);

    private static RoadSegment Ramp(int lanes, float width, float[] points) => Piece(RoadClass.Ramp, lanes, width, points);
    private static RoadSegment Motorway(int lanes, float width, float[] points) => Piece(RoadClass.Motorway, lanes, width, points);

    private static RoadSegment Piece(RoadClass c, int lanes, float width, float[] points) => new()
    {
        Class = c, Surface = RoadSurface.Paved, Width = width, Points = points,
        Attributes = new RoadAttributes(OneWay: 1, LanesForward: (byte)lanes),
    };
}
