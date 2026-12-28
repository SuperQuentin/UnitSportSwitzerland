using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// <see cref="NetworkBuilder.SplitAtOwnFlank"/> (#3116): an OSM way whose end lands on its own middle (a crescent closing on its
/// street, a loop with a tail) is cut there, and its loop once more at its middle, so the node is a three-arm junction and no link
/// runs back to it. A ring whose ends meet, a loop shorter than <see cref="NetworkBuilder.LeastOwnLoop"/>, a link the predicate
/// leaves out and an end that only passes near its own line beyond the snap tolerance stay as they were.
/// </summary>
public class OwnFlankJunctionTests
{
    private const int Car = 1, Path = 2;

    private static Vec2 V(double x, double y) => new(x, y);

    private static RoadNetwork Build(bool rule, params (Vec2[] Points, int Kind)[] lines)
    {
        var net = new RoadNetwork();
        foreach (var (points, kind) in lines) net.AddLink(points.ToList(), RoadProfile.Minor, 0, tag: kind);
        new NetworkBuilder { SplitAtOwnFlank = rule ? l => l.Tag is Car : null }.Build(net);
        return net;
    }

    /// <summary>A tail from (0, -tail) up to the origin, then round a square loop of side <paramref name="side"/> back onto the origin.</summary>
    private static Vec2[] Lollipop(double side, double tail = 100) =>
        [V(0, -tail), V(0, 0), V(0, side), V(side, side), V(side, 0), V(0, 0)];

    [Fact]
    public void A_way_ending_on_its_own_middle_becomes_a_three_arm_junction()
    {
        var way = (Lollipop(50), Car);
        Assert.Empty(Build(false, way).Junctions);   // before: one link, its end on its own flank, no junction
        var net = Build(true, way);
        var j = Assert.Single(net.Junctions.Where(n => n.Position.DistanceTo(V(0, 0)) < 1));
        Assert.Equal(3, j.Degree);
        // tail, and the loop in two halves: no link from the junction back to itself
        Assert.Equal(3, net.Links.Count);
        Assert.All(net.Links, l => Assert.NotEqual(l.StartNode, l.EndNode));
        Assert.Equal(300, net.Links.Sum(l => Polyline.Length(l.Centreline)), 6);
    }

    [Fact]
    public void A_way_starting_on_its_own_middle_is_cut_the_same()
    {
        var net = Build(true, (Enumerable.Reverse(Lollipop(50)).ToArray(), Car));
        Assert.Equal(3, Assert.Single(net.Junctions.Where(n => n.Position.DistanceTo(V(0, 0)) < 1)).Degree);
        Assert.All(net.Links, l => Assert.NotEqual(l.StartNode, l.EndNode));
    }

    [Fact]
    public void A_ring_whose_two_ends_meet_is_left_alone()
    {
        var net = Build(true, ([V(0, 0), V(0, 50), V(50, 50), V(50, 0), V(0, 0)], Car));
        Assert.Single(net.Links);
        Assert.Empty(net.Junctions);
    }

    [Fact]
    public void A_turning_circle_shorter_than_the_least_loop_is_left_alone()
    {
        // a loop of 4 x 8 = 32 m, under two mouths
        Assert.True(32 < NetworkBuilder.LeastOwnLoop);
        var net = Build(true, (Lollipop(8), Car));
        Assert.Single(net.Links);
        Assert.Empty(net.Junctions);
    }

    [Fact]
    public void A_line_the_predicate_leaves_out_is_not_cut()
    {
        var net = Build(true, (Lollipop(50), Path));
        Assert.Single(net.Links);
        Assert.Empty(net.Junctions);
    }

    [Fact]
    public void An_end_that_stops_short_of_its_own_line_is_not_cut()
    {
        // the loop ends 3 m before its own tail: a dead end beside the street, no junction (the snap tolerance is 0.75 m)
        var net = Build(true, ([V(0, -100), V(0, 0), V(0, 50), V(50, 50), V(50, 0), V(3, 0)], Car));
        Assert.Single(net.Links);
        Assert.Empty(net.Junctions);
    }
}
