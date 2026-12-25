using System.Collections.Generic;
using System.Linq;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// <see cref="NetworkBuilder.NodeSharedVertices"/> (#2835): OSM nodes a crossroads at a point of both ways, so the two
/// segments only touch there. Both links are cut at that vertex and a junction forms. A bridge over a road and a line
/// that ends there (the T pass's) stay as they were, and so does a link whose kind the predicate leaves out.
/// </summary>
public class SharedVertexCrossingTests
{
    private const int Car = 1, Service = 2;

    private static Vec2 V(double x, double y) => new(x, y);

    private static (RoadNetwork Net, NetworkBuilder Builder) Build(bool rule, params (Vec2[] Points, int Layer, int Kind)[] lines)
    {
        var net = new RoadNetwork();
        foreach (var (points, layer, kind) in lines) net.AddLink(points.ToList(), RoadProfile.Minor, layer, tag: kind);
        var builder = new NetworkBuilder { NodeSharedVertices = rule ? l => l.Tag is Car : null };
        builder.Build(net);
        return (net, builder);
    }

    private static List<RoadNode> JunctionsNear(RoadNetwork net, Vec2 p) => net.Junctions.Where(n => n.Position.DistanceTo(p) < 1).ToList();

    [Fact]
    public void An_x_on_a_shared_vertex_becomes_one_four_arm_junction()
    {
        var x = (new[] { V(-100, 0), V(0, 0), V(100, 0) }, 0, Car);
        var y = (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Car);
        var (before, _) = Build(false, x, y);
        Assert.Empty(before.Junctions);   // today: the segments only touch, nothing is cut
        var (net, builder) = Build(true, x, y);
        var j = Assert.Single(JunctionsNear(net, V(0, 0)));
        Assert.Equal(4, j.Degree);
        Assert.Equal(4, net.Links.Count);
        Assert.Equal(1, builder.SharedVerticesNoded);
        Assert.All(net.Links, l => Assert.True(Polyline.Length(l.Centreline) > 99));   // no zero-length piece
    }

    [Fact]
    public void Three_ways_through_one_node_make_one_six_arm_junction()
    {
        var (net, builder) = Build(true,
            (new[] { V(-100, 0), V(0, 0), V(100, 0) }, 0, Car),
            (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Car),
            (new[] { V(-70, -70), V(0, 0), V(70, 70) }, 0, Car));
        var j = Assert.Single(JunctionsNear(net, V(0, 0)));
        Assert.Equal(6, j.Degree);
        Assert.Equal(6, net.Links.Count);
        Assert.Equal(1, builder.SharedVerticesNoded);
    }

    [Fact]
    public void A_bridge_over_a_road_with_a_vertex_on_top_is_not_cut()
    {
        var (net, builder) = Build(true,
            (new[] { V(-100, 0), V(0, 0), V(100, 0) }, 1, Car),
            (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Car));
        Assert.Empty(net.Junctions);
        Assert.Equal(2, net.Links.Count);
        Assert.Equal(0, builder.SharedVerticesNoded);
    }

    [Fact]
    public void A_t_beside_the_shared_vertex_is_left_to_the_t_pass()
    {
        // a third road ends on the crossing point: the T pass already cuts there, this rule adds no second cut
        var (net, builder) = Build(true,
            (new[] { V(-100, 0), V(0, 0), V(100, 0) }, 0, Car),
            (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Car),
            (new[] { V(-70, -70), V(0, 0) }, 0, Car));
        Assert.Equal(0, builder.SharedVerticesNoded);
        Assert.All(net.Links, l => Assert.True(Polyline.Length(l.Centreline) > 1));

        // a T next to the crossing, 20 m on: its own junction, the crossing's unchanged
        var (net2, builder2) = Build(true,
            (new[] { V(-100, 0), V(0, 0), V(100, 0) }, 0, Car),
            (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Car),
            (new[] { V(20, -60), V(20, 0) }, 0, Car));
        Assert.Equal(1, builder2.SharedVerticesNoded);
        Assert.Equal(4, Assert.Single(JunctionsNear(net2, V(0, 0))).Degree);
        Assert.Equal(3, Assert.Single(JunctionsNear(net2, V(20, 0))).Degree);
    }

    [Fact]
    public void A_way_that_runs_through_its_own_vertex_is_not_a_crossing()
    {
        var (net, builder) = Build(true,
            (new[] { V(-100, 0), V(0, 0), V(50, 50), V(50, -50), V(0, 0), V(0, 100) }, 0, Car));
        Assert.Equal(0, builder.SharedVerticesNoded);
        Assert.Single(net.Links);
    }

    [Fact]
    public void Two_links_along_a_shared_stretch_are_not_cut_on_it_nor_at_its_ends()
    {
        // two ways that run together over three vertices (a road twice in the data, overlapping ways) and part again
        var (net, builder) = Build(true,
            (new[] { V(-100, -40), V(-40, 0), V(0, 0), V(40, 0), V(100, -40) }, 0, Car),
            (new[] { V(-100, 40), V(-40, 0), V(0, 0), V(40, 0), V(100, 40) }, 0, Car));
        Assert.Equal(0, builder.SharedVerticesNoded);
        Assert.Equal(3, builder.SharedStretchVertices);
        Assert.Equal(2, net.Links.Count);

        // the same stretch beside a real crossing on one of them: only the crossing is cut
        var (net2, builder2) = Build(true,
            (new[] { V(-100, -40), V(-40, 0), V(0, 0), V(40, 0), V(100, -40) }, 0, Car),
            (new[] { V(-100, 40), V(-40, 0), V(0, 0), V(40, 0), V(100, 40) }, 0, Car),
            (new[] { V(80, -100), V(70, -20), V(60, 100) }, 0, Car));
        Assert.Equal(0, builder2.SharedVerticesNoded);   // the third crosses inside segments: the existing crossing pass's
        Assert.Equal(3, builder2.SharedStretchVertices);
    }

    [Fact]
    public void The_shortest_piece_is_reported()
    {
        var (_, builder) = Build(true,
            (new[] { V(-30, 0), V(0, 0), V(100, 0) }, 0, Car),
            (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Car));
        Assert.Equal(30, builder.ShortestSharedPiece, 6);
    }

    [Fact]
    public void A_kind_the_predicate_leaves_out_keeps_todays_behaviour()
    {
        var (net, builder) = Build(true,
            (new[] { V(-100, 0), V(0, 0), V(100, 0) }, 0, Car),
            (new[] { V(0, -100), V(0, 0), V(0, 100) }, 0, Service));
        Assert.Equal(0, builder.SharedVerticesNoded);
        Assert.Empty(net.Junctions);
    }
}
