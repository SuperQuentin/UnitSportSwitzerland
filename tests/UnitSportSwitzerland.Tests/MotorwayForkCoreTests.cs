using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The lanes of a motorway junction core (#2300): at a fork each arriving lane goes into one road, the left lanes into the road
/// leaving furthest left, never every lane into both (the paths crossed and pushed the mouths 33 m back at Perly).
/// </summary>
public class MotorwayForkCoreTests
{
    private static RoadAttributes OneWay(byte lanes, ushort widthCm) => new(OneWay: 1, LanesForward: lanes, WidthCm: widthCm);

    private static ArmPlan Arm(JunctionPlan jp, int i, double heading, RoadAttributes at, float width, bool arriving, SignalMoves moves)
    {
        var normal = Section.Normal(at, width, junctionAtEnd: arriving);
        var wants = new ArmWants(false, moves, SignalMoves.None, [], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        return new ArmPlan
        {
            Arm = i, LinkId = i, Heading = heading, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth,
            Axis = ArmAxis.Straight(jp.Centre, heading), Major = true,
        };
    }

    [Fact]
    public void A_two_lane_motorway_splitting_in_two_sends_each_lane_into_one_road()
    {
        var jp = new JunctionPlan { Node = 1, Centre = new Vec2(2600000, 1200000), Lights = false, HighSpeed = true };
        // arriving from the west (its arm points west), the two roads leave east: the left one a little north, the right one
        // a little south (arriving from heading h, the left turn leaves toward h - 90 degrees)
        var parent = Arm(jp, 0, Math.PI, OneWay(2, 1050), 10.5f, arriving: true, SignalMoves.Through | SignalMoves.Right);
        parent.Toward[SignalMoves.Through] = 1;
        parent.Toward[SignalMoves.Right] = 2;
        jp.Arms.Add(parent);
        jp.Arms.Add(Arm(jp, 1, 0.15, OneWay(2, 1050), 10.5f, arriving: false, SignalMoves.None));
        jp.Arms.Add(Arm(jp, 2, 2 * Math.PI - 0.15, OneWay(1, 680), 6.8f, arriving: false, SignalMoves.None));

        var core = CorePlanner.Plan(jp);
        var cars = core.Connectors.Where(c => c.Kind == ConnectorKind.Car && c.FromArm == 0).ToList();
        Assert.Equal(2, cars.Count);
        Assert.Equal(2, cars.Select(c => c.FromId).Distinct().Count());
        var through = Assert.Single(cars, c => c.ToArm == 1);
        var right = Assert.Single(cars, c => c.ToArm == 2);
        Assert.Equal(SignalMoves.Through, through.Move);
        Assert.Equal(SignalMoves.Right, right.Move);
        // the left lane (the first from the centre line) goes into the left road
        Assert.Equal(parent.Mouth.CarLanes(StripWay.In).First().Strip.Id, through.FromId);
    }
}
