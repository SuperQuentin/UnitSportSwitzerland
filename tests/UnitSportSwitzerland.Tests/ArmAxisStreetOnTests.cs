using System;
using System.Collections.Generic;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// (#3159) An arm's axis follows its street past its own link. London 42.9424,-81.2377: the arm's link was 2.23 m and the
/// street bent at its end. The axis ran on straight, so the mouth at 8.97 m stood off the street, and there was a bare strip
/// between the cap's edge and the street.
/// </summary>
public sealed class ArmAxisStreetOnTests
{
    private static (RoadNetwork Net, int Short, int Bent) Street()
    {
        var net = new RoadNetwork();
        var bend = new Vec2(2.23, 0);
        var dir = Vec2.FromHeading(Math.PI / 3);
        net.AddLink([new Vec2(0, 0), bend], RoadProfile.Minor);
        net.AddLink([bend, bend + dir * 6, bend + dir * 13.71], RoadProfile.Minor);
        return (net, 0, 1);
    }

    [Fact]
    public void A_mouth_past_a_short_first_link_stands_on_the_street()
    {
        var (net, first, next) = Street();
        var axis = TileRewriter.AxisOf(net, first, atEnd: false, [(next, false)]);
        // the mouth at 8.97 m along the street: on the bent link, 6.74 m past the bend
        var at = axis.PointAt(8.97);
        var line = net.Links[next].Centreline;
        double off = double.MaxValue;
        for (int k = 1; k < line.Count; k++) off = Math.Min(off, Distance(at, line[k - 1], line[k]));
        Assert.True(off < 0.01, $"the mouth stands {off:F2} m off the street");
        Assert.Equal(8.97, axis.StationPast(at), 2);
    }

    [Fact]
    public void A_first_link_longer_than_the_mouth_reaches_keeps_the_axis_its_own()
    {
        // (London 43.0139,-81.2135: a 26 m link into a 434 m street; followed on, the bent axis cost two left pockets)
        var (net, first, next) = Street();
        var axis = TileRewriter.AxisOf(net, first, atEnd: false, [(next, false)], follow: 2);
        Assert.Equal(2.23, axis.Length, 2);
    }

    [Fact]
    public void An_arm_whose_street_does_not_run_on_keeps_its_own_link_and_runs_on_straight()
    {
        var (net, first, _) = Street();
        var axis = TileRewriter.AxisOf(net, first, atEnd: false);
        Assert.Equal(2.23, axis.Length, 2);
        Assert.Equal(8.97, axis.PointAt(8.97).X, 2);
    }

    [Fact]
    public void A_street_that_runs_back_into_its_node_is_followed_only_while_it_leads_away()
    {
        // London 42.9420,-81.2437: two short links that leave the node and come back into it, each the other's street
        var net = new RoadNetwork();
        var away = new Vec2(4, 0);
        net.AddLink([new Vec2(0, 0), away], RoadProfile.Minor);
        net.AddLink([away, new Vec2(4, 3), new Vec2(0, 0.5)], RoadProfile.Minor);
        var axis = TileRewriter.AxisOf(net, 0, atEnd: false, [(1, false)]);
        // it follows the loop to its turn (5 m out at (4, 3)) and runs on straight from there, never back to the node
        for (double s = 0; s <= 20; s += 0.5)
            Assert.True(axis.PointAt(s).DistanceTo(new Vec2(0, 0)) >= Math.Min(s, 4) - 0.01, $"the axis turns back at {s} m");
        Assert.True(axis.PointAt(13).DistanceTo(new Vec2(0, 0)) > 9);
    }

    private static double Distance(Vec2 p, Vec2 a, Vec2 b)
    {
        var ab = b - a;
        double t = Math.Clamp(((p - a).X * ab.X + (p - a).Y * ab.Y) / (ab.X * ab.X + ab.Y * ab.Y), 0, 1);
        return p.DistanceTo(a + ab * t);
    }
}
