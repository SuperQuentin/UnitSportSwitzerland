using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Motorway railings from ASTRA's rules (#2197): the box profile 0.80 m out from a motorway's edge,
/// the median's DDLS as one post-owning beam and one plank, and every free end ramped down.
/// </summary>
public class MotorwayRailingTests
{
    private static readonly TileId Tile = new(2505, 1139);

    /// <summary>
    /// A divided motorway on a 5 m embankment: two one-way 10.5 m carriageways along +X, their paved
    /// edges 1.4 m apart (#117's shift), the north one carrying traffic west.
    /// </summary>
    private static List<RoadLinearProp> PlanPair(out double southCentreZ, out double northCentreZ)
    {
        const float Width = 10.5f, Y = 400;
        southCentreZ = 500;
        northCentreZ = 500 - (Width + 1.4);
        RoadSegment Carriageway(double z, sbyte oneWay) => new()
        {
            Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = Width,
            Points = [100, Y, (float)z, 400, Y, (float)z],
            Attributes = new RoadAttributes(OneWay: oneWay),
        };
        var segments = new List<RoadSegment> { Carriageway(southCentreZ, 1), Carriageway(northCentreZ, -1) };
        return RailingPlanner.Plan(Tile, segments, [], [], (e, n) => Y - 5, new RailingPlanner.Stats());
    }

    [Fact]
    public void The_median_is_one_ddls_whose_posts_one_beam_draws()
    {
        var props = PlanPair(out double south, out double north);
        var median = props.Where(p => p.Type == LinearPropType.MedianDouble).ToList();
        Assert.Equal(2, median.Count);
        Assert.Single(median, p => p.Variant == RoadRailing.MedianPosts);
        Assert.Single(median, p => p.Variant == RoadRailing.MedianPlank);
        double middle = (south + north) * 0.5;
        foreach (var p in median)
        {
            Assert.Equal(RoadRailing.MedianPostSpacing, p.Param);
            // the face 0.3 m off the median's middle, the posts on the middle
            double z = p.Points[(p.PointCount / 2) * 4 + 2];
            Assert.Equal(RoadRailing.MedianHalfGap, Math.Abs(z - middle), 2);
            Assert.Equal((float)RoadRailing.MedianHalfGap, p.Thickness, 3);
        }
    }

    [Fact]
    public void The_outer_rails_are_box_profiles_at_the_regelabstand()
    {
        var props = PlanPair(out double south, out double north);
        var outer = props.Where(p => p.Type == LinearPropType.Guardrail).ToList();
        Assert.Equal(2, outer.Count);
        foreach (var p in outer)
        {
            Assert.Equal(RoadRailing.VariantBox, p.Variant);
            Assert.Equal(RoadRailing.GuardrailPostSpacing, p.Param);
            int mid = p.PointCount / 2;
            double z = p.Points[mid * 4 + 2];
            double fromCentre = Math.Min(Math.Abs(z - south), Math.Abs(z - north));
            Assert.Equal(10.5 / 2 + RoadRailing.HlsEdgeClearance, fromCentre, 2);
            Assert.Equal(RoadRailing.BoxTop, p.Points[mid * 4 + 3], 3);
        }
    }

    [Fact]
    public void An_added_lane_strip_pushes_the_rail_out_past_its_pavement()
    {
        // a 4.4 m added lane and shoulder (#2192) flush beside the south carriageway's right edge, x 150..350
        const float Edge = 500 + 10.5f / 2, Strip = 4.4f, Y = 400;
        var strip = new RoadAreaProp
        {
            Type = AreaPropType.Pavement,
            Vertices = [150, Y, Edge - 0.05f, 350, Y, Edge - 0.05f, 350, Y, Edge + Strip, 150, Y, Edge + Strip],
            Indices = [0, 1, 2, 0, 2, 3],
        };
        var segments = new List<RoadSegment>
        {
            new()
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = 10.5f,
                Points = [100, Y, 500, 400, Y, 500], Attributes = new RoadAttributes(OneWay: 1),
            },
        };
        var rail = RailingPlanner.Plan(Tile, segments, [], [], (e, n) => Y - 5, new RailingPlanner.Stats(), [strip])
            .Single(p => p.Type == LinearPropType.Guardrail && p.Points[2] > 500);
        double At(double x)
        {
            int best = 0;
            for (int i = 1; i < rail.PointCount; i++)
                if (Math.Abs(rail.Points[i * 4] - x) < Math.Abs(rail.Points[best * 4] - x)) best = i;
            return rail.Points[best * 4 + 2];
        }
        Assert.InRange(At(250), Edge + Strip + RoadRailing.HlsEdgeClearance - 0.05, Edge + Strip + RoadRailing.HlsEdgeClearance + 0.05);
        Assert.InRange(At(380), Edge + RoadRailing.HlsEdgeClearance - 0.05, Edge + RoadRailing.HlsEdgeClearance + 0.05);
    }

    [Fact]
    public void A_rail_reaching_a_tunnel_stops_at_the_portal_collar_at_full_height()
    {
        // a carriageway on an embankment running into a bore at x = 400 (#2193's portal collar 1.2 m out)
        const float Y = 400;
        var segments = new List<RoadSegment>
        {
            new()
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = 10.5f,
                Points = [100, Y, 500, 400, Y, 500], Attributes = new RoadAttributes(OneWay: 1),
            },
            new()
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = 10.5f, Flags = RoadFlags.Tunnel,
                Points = [400, Y, 500, 700, Y, 500], Attributes = new RoadAttributes(OneWay: 1),
            },
        };
        var rail = RailingPlanner.Plan(Tile, segments, [], [], (e, n) => Y - 5, new RailingPlanner.Stats())
            .Single(p => p.Type == LinearPropType.Guardrail && p.Points[2] > 500);
        // the end at the mouth (whichever the point order puts there) and the free end at x = 100
        int last = rail.PointCount - 1;
        int mouth = rail.Points[0] > rail.Points[last * 4] ? 0 : last, free = last - mouth;
        Assert.InRange(rail.Points[mouth * 4], 400 - RoadRailing.PortalCollar - 0.05, 400 - RoadRailing.PortalCollar + 0.05);
        Assert.Equal(RoadRailing.BoxTop, rail.Points[mouth * 4 + 3], 3);
        Assert.Equal(RoadRailing.TerminalTop, rail.Points[free * 4 + 3], 3);
    }

    [Fact]
    public void Every_free_end_ramps_down_to_the_ground()
    {
        foreach (var p in PlanPair(out _, out _))
        {
            Assert.Equal(RoadRailing.TerminalTop, p.Points[3], 3);
            Assert.Equal(RoadRailing.TerminalTop, p.Points[(p.PointCount - 1) * 4 + 3], 3);
        }
    }

    [Fact]
    public void A_terminal_falls_over_its_length_and_swings_away_from_the_road()
    {
        // a rail along +X with the road on its right (south, +Z): away from the road is north, -Z
        var pts = new List<float[]> { new[] { 0f, 10f, 0f, 0.75f }, new[] { 40f, 10f, 0f, 0.75f } };
        var t = RoadRailing.Terminal(pts, 12, 1.0, outward: 1);
        Assert.Equal(RoadRailing.TerminalTop, t[0][3], 3);
        Assert.Equal(-1.0, t[0][2], 3);
        Assert.Equal(0.0, t[0][0], 3);
        // the full rail from 12 m on, on its own line
        var full = t.First(v => Math.Abs(v[0] - 12) < 1e-3);
        Assert.Equal(0.75f, full[3], 3);
        Assert.Equal(0.0, full[2], 3);
        Assert.Equal(40f, t[^1][0], 3);
        // the top only rises along the terminal
        for (int i = 1; i < t.Count; i++) Assert.True(t[i][3] >= t[i - 1][3] - 1e-5);
    }
}
