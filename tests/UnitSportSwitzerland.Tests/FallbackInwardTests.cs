using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3220: a failing core's plain core joined its mouths with straight kerbs and laid every turn as one curve from mouth to mouth.
/// Where the mouths lie far out (London's Wharncliffe Rd S x Southdale Rd, 40 m out along four arterials) that paved an octagon
/// of bare asphalt. Where the profile guards against slabs it is now built from the arms inward: the kerbs in to the planned
/// kerb returns, each turn along its lane in to an arc of its planned radius.
/// </summary>
public class FallbackInwardTests
{
    /// <summary>A crossing of two 18.7 m roads (three lanes each way), every move allowed: arms east, north, west, south.</summary>
    private static JunctionPlan Crossing(bool guards)
    {
        var centre = new Vec2(2600000, 1200000);
        var jp = new JunctionPlan { Node = 1, Centre = centre, Lights = false, SlabGuards = guards };
        var road = new RoadAttributes(LanesForward: 3, LanesBackward: 3, WidthCm: 1870);
        for (int i = 0; i < 4; i++)
        {
            double heading = i * Math.PI / 2;
            var normal = Section.Normal(road, 18.7f, junctionAtEnd: true);
            var moves = SignalMoves.Through | SignalMoves.Left | SignalMoves.Right;
            var wants = new ArmWants(false, moves, SignalMoves.None, [], null, [], false, false);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var arm = new ArmPlan { Arm = i, LinkId = i, Heading = heading, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Axis = ArmAxis.Straight(centre, heading) };
            // (arriving on arm i: straight on to the opposite arm, left to the one clockwise of it, right to the one counter-clockwise)
            arm.Toward[SignalMoves.Through] = (i + 2) % 4;
            arm.Toward[SignalMoves.Left] = (i + 3) % 4;
            arm.Toward[SignalMoves.Right] = (i + 1) % 4;
            jp.Arms.Add(arm);
        }
        return jp;
    }

    /// <summary>The planned core with every mouth moved out to <paramref name="at"/> m: what a failing core with far mouths hands the fallback.</summary>
    private static JunctionCore FarMouths(JunctionPlan jp, double at)
    {
        var far = CorePlanner.Plan(jp).Copy();
        far.Mouths.Clear();
        foreach (var a in jp.Arms)
            far.Mouths.Add(new CoreMouth(a.Arm, at, a.Axis!.At(at, a.Mouth.CarriagewayLeft), a.Axis.At(at, a.Mouth.CarriagewayRight)));
        return far;
    }

    [Fact]
    public void A_far_mouthed_fallback_is_built_from_the_arms_inward_where_slabs_are_guarded()
    {
        var swissPlan = Crossing(guards: false);
        var guardedPlan = Crossing(guards: true);
        var plain = CorePlanner.Fallback(swissPlan, FarMouths(swissPlan, 40));
        var inward = CorePlanner.Fallback(guardedPlan, FarMouths(guardedPlan, 40));
        string Show() => $"plain {plain.Area:0} m² (outside {plain.ConnectorsOutside}), inward {inward.Area:0} m² (plain would be {inward.PlainArea:0}, outside {inward.ConnectorsOutside}, simple {inward.Simple})";
        Assert.Equal(0, plain.PlainArea);
        Assert.True(inward.PlainArea > 0, Show());
        Assert.Equal(plain.Area, inward.PlainArea, 1);
        Assert.True(inward.Area < plain.Area * 0.75, Show());
        Assert.True(inward.Simple, Show());
        Assert.Equal(0, inward.ConnectorsOutside);
        // every turn laid along its lanes keeps at least its vehicle's radius
        var turns = inward.Connectors.Where(c => (c.Move & (SignalMoves.Left | SignalMoves.Right)) != 0 && c.Radius > 0).ToList();
        Assert.NotEmpty(turns);
        Assert.All(turns, c => Assert.True(c.Radius >= c.MinRadius - 1e-6, $"{c.FromArm}->{c.ToArm} r {c.Radius:0.0} under {c.MinRadius:0.0}"));
    }

    [Fact]
    public void A_turn_runs_along_its_lanes_into_an_arc_of_its_radius()
    {
        // (a right-angle turn whose lanes meet 20 m in from both mouths, a 12 m radius)
        var p = new Vec2(0, -20);
        var q = new Vec2(20, 0);
        var arc = CorePlanner.LaneArc(p, new Vec2(0, 1), q, new Vec2(1, 0), radius: 12, least: 8);
        Assert.NotNull(arc);
        Assert.Equal(12, arc.Value.Radius, 6);
        Assert.Equal(8, arc.Value.In, 6);
        Assert.Equal(8, arc.Value.Out, 6);
        Assert.Equal(p, arc.Value.Points[0]);
        Assert.Equal(q, arc.Value.Points[^1]);
        // (the arc's middle: 12 m from its centre at (12, -12))
        var mid = arc.Value.Points.MinBy(x => Math.Abs(x.X + x.Y));
        Assert.Equal(12, mid.DistanceTo(new Vec2(12, -12)), 1);

        // lanes meeting nearer than the radius needs: tighter, down to the vehicle's least; under it, no arc
        Assert.Equal(6, CorePlanner.LaneArc(new Vec2(0, -6), new Vec2(0, 1), new Vec2(6, 0), new Vec2(1, 0), 12, 5)!.Value.Radius, 6);
        Assert.Null(CorePlanner.LaneArc(new Vec2(0, -6), new Vec2(0, 1), new Vec2(6, 0), new Vec2(1, 0), 12, 8));
        // a move that barely turns keeps its one curve
        Assert.Null(CorePlanner.LaneArc(p, new Vec2(0, 1), new Vec2(1, 40), new Vec2(0.1, 1).Normalized(), 12, 8));
    }
}
