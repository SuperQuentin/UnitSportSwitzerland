using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Separate tracks (#2063 phase 2, <see cref="RailTracks"/>): a TLM double-track axis is one of its two tracks, its partner a row of its
/// own; left-hand running; ballast cut between close tracks; a lone axis' partner generated only where its neighbours show the side.
/// </summary>
public class RailTracksTests
{
    private const RoadFlags Double = RoadFlags.DoubleTrack;

    private static RailTracks.Input Line(double y, double from, double to, RoadFlags flags = RoadFlags.None, bool reversed = false)
    {
        var a = new Vec2(from, y);
        var b = new Vec2(to, y);
        var seg = new RoadSegment
        {
            Class = RoadClass.Railway, Flags = flags, Width = (flags & Double) != 0 ? 9f : 4.6f, Points = [0, 0, 0, 1, 0, 0],
        };
        return new RailTracks.Input(seg, reversed ? [b, a] : [a, b], true);
    }

    private static (RailTracks.Decision[] D, List<RailTracks.Generated> G, RailTracks.Stats S) Plan(params RailTracks.Input[] lines)
    {
        var stats = new RailTracks.Stats();
        var (d, g) = RailTracks.Plan(lines, _ => true, stats);
        return (d, g, stats);
    }

    [Fact]
    public void An_axis_with_its_partner_beside_it_is_one_track_and_both_run_on_the_left()
    {
        // the axis drawn east along y = 0, its partner 3.8 m north (on its left), drawn west
        var (d, g, s) = Plan(Line(0, 0, 500, Double), Line(3.8, 0, 500, reversed: true));
        Assert.Empty(g);
        Assert.Equal(0, (int)(d[0].Flags & Double));
        Assert.Equal(4.6f, d[0].Width);
        Assert.True(d[0].Rail.Has(RailFlags.PartnerLeft));
        // the partner on its left: it is the right track going east, so its trains run west, against its drawing
        Assert.Equal(-1, d[0].Rail.Running);
        // the partner, drawn west, sees the axis on its left too (south is left going west): run against its drawing, i.e. east
        Assert.True(d[1].Rail.Has(RailFlags.PartnerLeft));
        Assert.Equal(-1, d[1].Rail.Running);
        Assert.Equal(1, s.AxesNear);
        Assert.Equal(1, s.Partners);
    }

    [Fact]
    public void On_four_tracks_an_inner_axis_pairs_with_the_nearer_track()
    {
        // #2191 (Lausanne west): the axis drawn east along y = 0, its partner 3.8 m south (on its right), the other line's track
        // 4.6 m north (on its left). Both lie in the partner band; counting samples tied and paired it with the other line.
        var (d, _, _) = Plan(Line(0, 0, 500, Double), Line(-3.8, 0, 500, reversed: true), Line(4.6, 0, 500));
        Assert.True(d[0].Rail.Has(RailFlags.PartnerRight));
        // the partner on its right: the left track going east, run along its drawing
        Assert.Equal(1, d[0].Rail.Running);
    }

    [Fact]
    public void Close_tracks_cut_their_ballast_halfway()
    {
        var (d, _, _) = Plan(Line(0, 0, 300, Double), Line(3.8, 0, 300));
        Assert.Equal(190, d[0].Rail.BallastLeftCm);
        Assert.Equal(230, d[0].Rail.BallastRightCm);
        Assert.Equal(190, d[1].Rail.BallastRightCm);
        Assert.Equal(230, d[1].Rail.BallastLeftCm);
    }

    [Fact]
    public void A_base_tunnel_tube_is_one_track_with_its_twin_far_off()
    {
        // two tubes 40 m apart: no partner within 6.5 m, but a parallel rail within 60 m: one track, nothing generated
        var (d, g, s) = Plan(Line(0, 0, 2000, Double | RoadFlags.Tunnel), Line(40, 0, 2000, RoadFlags.Tunnel));
        Assert.Empty(g);
        Assert.Equal(0, (int)(d[0].Flags & Double));
        Assert.Equal(1, s.AxesFar);
    }

    [Fact]
    public void A_lone_axis_gets_its_partner_where_the_neighbours_show_the_side()
    {
        // the axis 0-400 m alone; beyond each end the line's second track ends 3.8 m to the right (south) of it
        var (d, g, s) = Plan(
            Line(0, -300, 0, Double), Line(-3.8, -300, 0),
            Line(0, 0, 400, Double),
            Line(0, 400, 700, Double), Line(-3.8, 400, 700));
        var partner = Assert.Single(g);
        Assert.Equal(2, partner.Of);
        Assert.Equal(-3.8, partner.Plan[0].Y, 3);
        Assert.Equal(new Vec2(0, -3.8), partner.Plan[0]);   // snapped onto the neighbours' ends
        Assert.Equal(new Vec2(400, -3.8), partner.Plan[^1]);
        Assert.True(partner.Rail.Has(RailFlags.Generated));
        // the generated track has the axis on its left: it is the right track going east, run west
        Assert.Equal(-1, partner.Rail.Running);
        Assert.True(d[2].Rail.Has(RailFlags.PartnerRight));
        Assert.Equal(1, d[2].Rail.Running);
        Assert.Equal(0, (int)(d[2].Flags & Double));
        Assert.Equal(1, s.Generated);
    }

    [Fact]
    public void A_lone_axis_with_no_neighbour_keeps_its_doubled_drawing()
    {
        var (d, g, s) = Plan(Line(0, 0, 400, Double));
        Assert.Empty(g);
        Assert.Equal(Double, d[0].Flags & Double);
        Assert.Equal(1, s.KeptDouble);
    }

    [Fact]
    public void A_single_track_line_runs_both_ways()
    {
        var (d, _, _) = Plan(Line(0, 0, 400));
        Assert.Equal(0, d[0].Rail.Running);
        Assert.True(d[0].Rail.Has(RailFlags.Bidirectional));
        Assert.Equal(230, d[0].Rail.BallastLeftCm);
    }
}
