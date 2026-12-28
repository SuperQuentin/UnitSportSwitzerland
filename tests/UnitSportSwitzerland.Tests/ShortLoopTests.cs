using System.Linq;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// <see cref="NetworkBuilder.DropShortLoops"/> (#3261): the snap chains, so a piece of a street a metre or two long can have both
/// its ends on one junction (London's Wharncliffe Rd S at Stanley St, 1.4 m). Drawn shorter than
/// <see cref="NetworkBuilder.ShortLoopM"/>, it is no arm of that node; a longer loop, or a short link between two nodes, stays.
/// </summary>
public class ShortLoopTests
{
    private const int Car = 1;

    private static Vec2 V(double x, double y) => new(x, y);

    /// <summary>A crossroads at the origin and one more car link along <paramref name="extra"/>.</summary>
    private static RoadNetwork Build(bool rule, params Vec2[] extra)
    {
        var net = new RoadNetwork();
        foreach (var p in new[] { V(-60, 0), V(60, 0), V(0, -60), V(0, 60) })
            net.AddLink([p, V(0, 0)], RoadProfile.Minor, 0, tag: Car);
        net.AddLink(extra.ToList(), RoadProfile.Minor, 0, tag: Car);
        new NetworkBuilder { DropShortLoops = rule ? l => l.Tag is Car : null }.Build(net);
        return net;
    }

    [Fact]
    public void A_piece_whose_ends_the_snap_chains_onto_one_node_is_no_arm()
    {
        // its ends 1.2 m apart, each within the 0.75 m snap of the crossroads' ends
        Assert.Equal(6, Assert.Single(Build(false, V(0.6, 0), V(-0.6, 0)).Junctions).Degree);
        var net = Build(true, V(0.6, 0), V(-0.6, 0));
        var j = Assert.Single(net.Junctions);
        Assert.Equal(4, j.Degree);
        Assert.DoesNotContain(j.Approaches, a => a.LinkId == 4);
        Assert.Equal((-1, -1), (net.Links[4].StartNode, net.Links[4].EndNode));
        Assert.Equal(2, net.Links[4].Centreline.Count);   // the link stays, under the core
    }

    [Fact]
    public void A_loop_of_three_metres_or_more_stays_two_arms()
    {
        // out 2.5 m and back: about 5 m drawn
        Assert.Equal(6, Assert.Single(Build(true, V(0.5, 0), V(2.5, 1.5), V(-0.5, 0)).Junctions).Degree);
    }

    [Fact]
    public void A_short_link_between_two_nodes_stays_an_arm()
    {
        var net = Build(true, V(0, 0), V(1.5, 1.5));   // a 2 m stub to a dead end
        Assert.Equal(5, Assert.Single(net.Junctions).Degree);
        Assert.NotEqual(net.Links[4].StartNode, net.Links[4].EndNode);
    }
}
