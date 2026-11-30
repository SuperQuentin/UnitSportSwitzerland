using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Switches (#2063 phase 4, <see cref="RailSwitches"/>): a turnout's trunk, straight and diverging legs, hand, radius, speed and frog
/// from the tracks as TLM splits them; a diamond and a slip; a buffer stop only where OSM maps one; three lines meeting with no
/// straight route make no switch.
/// </summary>
public class RailSwitchesTests
{
    private static RailSwitches.Track T(ulong id, params (double X, double Y)[] p) =>
        new(p.Select(q => new Vec2(q.X, q.Y)).ToList(), _ => 400, RoadFlags.None, id, true);

    /// <summary>A diverging track leaving (0,0) eastward on a circle of radius <paramref name="r"/> to the left (north).</summary>
    private static RailSwitches.Track Curve(ulong id, double r, double length = 60)
    {
        var pts = new List<(double, double)>();
        for (double s = 0; s <= length; s += 2) pts.Add((r * Math.Sin(s / r), r * (1 - Math.Cos(s / r))));
        return T(id, [.. pts]);
    }

    private static (List<RailSwitches.Planned> Planned, RailSwitches.Stats Stats) Plan(List<RailSwitches.Track> tracks, List<RailSwitches.OsmNode>? osm = null)
    {
        var stats = new RailSwitches.Stats();
        var planned = RailSwitches.Plan(tracks, osm ?? [], (p, h) => ((float)p.X, (float)h, (float)-p.Y), stats);
        return (planned, stats);
    }

    [Fact]
    public void A_left_turnout_has_its_trunk_hand_radius_speed_and_frog()
    {
        var (planned, stats) = Plan([T(1, (-100, 0), (0, 0)), T(2, (0, 0), (100, 0)), Curve(3, 300)],
            [new RailSwitches.OsmNode("switch", new Vec2(-3, 0.1), "default", "W7", 99)]);
        var sw = Assert.Single(planned).Switch;
        Assert.Equal(SwitchKind.Turnout, sw.Kind);
        Assert.Equal(SwitchHand.Left, sw.Hand);
        Assert.Equal(SwitchLegRole.Trunk, sw.Legs[0].Role);
        Assert.True(sw.Legs[0].FarX < 0, "the trunk is the leg facing away from the diverging one");
        Assert.InRange(sw.RadiusM, 280, 320);
        Assert.Equal(40, sw.DivergingKmh);
        // the frog where the centres are 1.505 m apart: y = s^2 / 2R -> s = sqrt(2 * 300 * 1.505) = 30 m
        Assert.InRange(sw.FrogM, 28, 32);
        Assert.InRange(sw.ToeM, 2.9f, 3.1f);
        Assert.Equal("W7", sw.Ref);
        Assert.Equal(1, stats.OsmKindAgrees);
        Assert.Equal(1f, sw.DirX, 3);   // along the straight route, east
    }

    [Fact]
    public void A_diamond_and_the_slip_osm_names()
    {
        var tracks = new List<RailSwitches.Track> { T(1, (-50, 0), (0, 0)), T(2, (0, 0), (50, 0)), T(3, (-40, -30), (0, 0)), T(4, (0, 0), (40, 30)) };
        Assert.Equal(SwitchKind.Diamond, Assert.Single(Plan(tracks).Planned).Switch.Kind);
        var slip = Plan(tracks, [new RailSwitches.OsmNode("switch", new Vec2(1, 0), "double_slip", "", 5)]).Planned;
        Assert.Equal(SwitchKind.DoubleSlip, Assert.Single(slip).Switch.Kind);
    }

    [Fact]
    public void A_track_end_is_a_buffer_stop_only_where_osm_maps_one()
    {
        var track = T(1, (0, 0), (100, 0));
        Assert.Empty(Plan([track]).Planned);
        var stop = Assert.Single(Plan([track], [new RailSwitches.OsmNode("buffer_stop", new Vec2(101, 0), "", "", 7)]).Planned).Switch;
        Assert.Equal(SwitchKind.BufferStop, stop.Kind);
        Assert.Equal(100f, stop.X, 3);
        Assert.Equal(1f, stop.DirX, 3);   // into the stop
    }

    [Fact]
    public void Three_lines_meeting_at_wide_angles_are_no_switch()
    {
        var (planned, stats) = Plan([T(1, (0, 0), (50, 0)), T(2, (0, 0), (-25, 43)), T(3, (0, 0), (-25, -43))]);
        Assert.Empty(planned);
        Assert.Equal(1, stats.Odd);
    }
}
