using System.Linq;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// <see cref="NetworkBuilder.JoinShortLinks"/> (#3261): a car link shorter than <see cref="NetworkBuilder.ShortLinkM"/> is no
/// arm of the junction it lies in. A crossing road of a merged dual carriageway (#2439) left pieces of a few centimetres between
/// the halves; their ends snapped to the same node, so each came out as two arms of 0 m, a loop at its own junction.
/// </summary>
public class ShortLinkJoinTests
{
    private const int Car = 1;

    private static Vec2 V(double x, double y) => new(x, y);

    /// <summary>A crossroads at the origin and one more car link from the origin to (<paramref name="stub"/>, 0).</summary>
    private static RoadNetwork Build(bool rule, double stub)
    {
        var net = new RoadNetwork();
        foreach (var p in new[] { V(-60, 0), V(60, 0), V(0, -60), V(0, 60) })
            net.AddLink([p, V(0, 0)], RoadProfile.Minor, 0, tag: Car);
        net.AddLink([V(0, 0), V(stub, 0)], RoadProfile.Minor, 0, tag: Car);
        new NetworkBuilder { JoinShortLinks = rule ? l => l.Tag is Car : null }.Build(net);
        return net;
    }

    [Fact]
    public void A_piece_of_a_few_centimetres_is_no_arm()
    {
        var before = Assert.Single(Build(false, 0.05).Junctions);
        Assert.Equal(6, before.Degree);   // the crossroads' four, and the piece twice: a loop at its own node
        var net = Build(true, 0.05);
        var j = Assert.Single(net.Junctions);
        Assert.Equal(4, j.Degree);
        Assert.DoesNotContain(j.Approaches, a => a.LinkId == 4);
        Assert.Equal((-1, -1), (net.Links[4].StartNode, net.Links[4].EndNode));
        Assert.Equal(2, net.Links[4].Centreline.Count);   // the link stays, under the core
        Assert.All(net.Links.Take(4), l => Assert.Equal(j.Id, l.EndNode));
    }

    [Fact]
    public void A_link_of_half_a_metre_or_more_stays_an_arm()
    {
        Assert.Equal(6, Assert.Single(Build(true, 0.6).Junctions).Degree);
    }

    [Fact]
    public void Two_nodes_a_short_link_apart_become_one()
    {
        // two T junctions 0.4 m apart on a straight road; with a snap of 0.1 m the short link's ends are two nodes
        var net = new RoadNetwork();
        net.AddLink([V(-60, 0), V(0, 0)], RoadProfile.Minor, 0, tag: Car);
        net.AddLink([V(0, -60), V(0, 0)], RoadProfile.Minor, 0, tag: Car);
        net.AddLink([V(0, 0), V(0.4, 0)], RoadProfile.Minor, 0, tag: Car);
        net.AddLink([V(0.4, 0), V(60, 0)], RoadProfile.Minor, 0, tag: Car);
        net.AddLink([V(0.4, 0), V(0.4, 60)], RoadProfile.Minor, 0, tag: Car);
        new NetworkBuilder { SnapTolerance = 0.1, JoinShortLinks = l => l.Tag is Car }.Build(net);
        var j = Assert.Single(net.Junctions);
        Assert.Equal(4, j.Degree);
        Assert.Equal(0.2, j.Position.X, 6);
        Assert.Equal(new[] { 0, 1, 3, 4 }, j.Approaches.Select(a => a.LinkId).OrderBy(i => i));
        Assert.All(new[] { 0, 1 }, i => Assert.Equal(j.Position, net.Links[i].Last));
        Assert.All(new[] { 3, 4 }, i => Assert.Equal(j.Position, net.Links[i].First));
    }
}
