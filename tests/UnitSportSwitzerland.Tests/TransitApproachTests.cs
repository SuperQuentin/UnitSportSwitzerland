using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Bus lanes as transit approach lanes in the junction planner (#1107 phase 2, step A): the street's section carries them, the
/// mouth keeps the arriving one (through and right, no car right pocket beside it), the room order drops it last, and a
/// transition paints its yellow line and "BUS".
/// </summary>
public class TransitApproachTests
{
    private const SignalMoves All = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
    private static readonly RoadSide Town = new(SidewalkDm: 20, KerbCm: 12);

    /// <summary>
    /// A two-way street, one car lane each way; on the drawing's right a bus lane (with it) inside a painted bike lane, and with
    /// <paramref name="busLeft"/> one on its left too (against it). 11.5 m: (11.5 - 3 - 1.5) / 2 = 3.5 m car lanes.
    /// </summary>
    private static (RoadAttributes At, float Width) BusStreet(bool busLeft = false, bool bike = true)
    {
        var right = Town with { BusDm = 30, BusTravel = 1 };
        if (bike) right = right with { Bike = BikeKind.Lane, BikeDm = 15 };
        var left = busLeft ? Town with { BusDm = 30, BusTravel = -1 } : Town;
        float width = 10f + (bike ? 1.5f : 0) + (busLeft ? 3 : 0);
        return (new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: (ushort)(width * 100), Left: left, Right: right), width);
    }

    [Fact]
    public void A_street_section_holds_its_bus_lane_between_the_bike_lane_and_the_car_lanes()
    {
        var (at, width) = BusStreet();
        var s = Section.Normal(at, width, junctionAtEnd: true);
        Assert.Equal([StripKind.Sidewalk, StripKind.CarLane, StripKind.CarLane, StripKind.BusLane, StripKind.BikeLane, StripKind.Sidewalk],
            s.Strips.Select(x => x.Kind));
        // the car lanes share what the bike and bus lanes leave, as BusLanePlanner and PaintEmitter do
        Assert.Equal(3.5, s.Strips[1].Width, 6);
        Assert.Equal(3.5, s.Strips[2].Width, 6);
        Assert.Equal(3.0, s.Strips[3].Width, 6);
        Assert.Equal(width, s.CarriagewayWidth, 5);
        Assert.Equal(StripWay.In, s.Strips[3].Way);
        Assert.True(s.Strips[3].InCarriageway);
        Assert.Equal(-width * 0.5 + 3.5, s.CentreLine!.Value, 5);
        Assert.Contains("bus< 3.00", s.ToString());

        // at the other end the bus lane leaves, on the left, inside the bike lane
        var back = Section.Normal(at, width, junctionAtEnd: false);
        Assert.Equal([StripKind.Sidewalk, StripKind.BikeLane, StripKind.BusLane, StripKind.CarLane, StripKind.CarLane, StripKind.Sidewalk],
            back.Strips.Select(x => x.Kind));
        Assert.Equal(StripWay.Out, back.Strips[2].Way);
        Assert.Equal(-width * 0.5 + 1.5 + 3 + 3.5, back.CentreLine!.Value, 5);
    }

    [Fact]
    public void A_one_way_streets_contraflow_bus_lane_arrives_at_the_kerb_and_the_mouth_keeps_it()
    {
        // a one-way along the drawing, the junction at its start: the cars leave it, the buses come in against the drawing at
        // the drawing's left (their right)
        var at = new RoadAttributes(OneWay: 1, LanesForward: 1, WidthCm: 650, Left: Town with { BusDm = 30, BusTravel = -1 }, Right: Town);
        var s = Section.Normal(at, 6.5f, junctionAtEnd: false);
        Assert.Equal([StripKind.Sidewalk, StripKind.CarLane, StripKind.BusLane, StripKind.Sidewalk], s.Strips.Select(x => x.Kind));
        Assert.Equal(StripWay.Out, s.Strips[1].Way);
        Assert.Equal(StripWay.In, s.Strips[2].Way);
        Assert.Equal(3.5, s.Strips[1].Width, 6);
        // the centre line is the one-way's edge, not the bus lane's kerb side
        Assert.Equal(0.25, s.CentreLine!.Value, 6);
        var mouth = MouthPlanner.Wanted(s, new ArmWants(false, All, SignalMoves.None, [], null, [], false, false));
        var bus = Assert.Single(mouth.Strips, x => x.IsBusLane);
        Assert.Equal(StripWay.In, bus.Way);
        Assert.Equal(SignalMoves.Through | SignalMoves.Right, bus.Moves);
    }

    [Fact]
    public void The_mouth_keeps_the_arriving_bus_lane_going_through_and_right_and_builds_no_car_right_pocket()
    {
        var (at, width) = BusStreet();
        var normal = Section.Normal(at, width, junctionAtEnd: true);
        var wants = new ArmWants(Lights: true, All, SignalMoves.None, [SignalMoves.Left], null, RightPocket: [SignalMoves.Right], BikeBetween: false, LeftTurnBikeLane: false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        // the left pocket, the own lane turning right too (its cars cross the bus lane), no right pocket
        Assert.Equal("L|TR", mouth.CarLanesIn());
        Assert.DoesNotContain(mouth.Strips, x => PocketRules.Right.Owns(x.Id));
        var arriving = mouth.Strips.Where(x => x.Way == StripWay.In && x.InCarriageway).Select(x => x.Kind).ToList();
        Assert.Equal([StripKind.CarLane, StripKind.CarLane, StripKind.BusLane, StripKind.BikeLane], arriving);
        var bus = mouth.Strips.Single(x => x.IsBusLane);
        Assert.Equal(SignalMoves.Through | SignalMoves.Right, bus.Moves);
        Assert.Equal(3.0, bus.Width, 6);
        Assert.Equal(normal.Strips.Single(x => x.IsBusLane).Id, bus.Id);

        // the data's right pocket (turn:lanes) beside a bus lane: its move goes to the kerbmost own lane
        var data = wants with { OwnMoves = [SignalMoves.Through], LeftPocket = [], FromData = true };
        var fromData = MouthPlanner.Wanted(normal, data);
        Assert.Equal("TR", fromData.CarLanesIn());

        // where buses can go neither through nor right (a T's stem turning left), they go where they may
        Assert.Equal(SignalMoves.Left, MouthPlanner.BusMoves(SignalMoves.Left));
        Assert.Equal(SignalMoves.Through, MouthPlanner.BusMoves(SignalMoves.Left | SignalMoves.Through));
    }

    [Fact]
    public void The_room_order_drops_the_inferred_pockets_before_the_bus_lane_and_narrows_it_first()
    {
        var (at, width) = BusStreet();
        var normal = Section.Normal(at, width, junctionAtEnd: true);
        var wanted = MouthPlanner.Wanted(normal, new ArmWants(false, All, SignalMoves.None, [SignalMoves.Left], null, [], false, false));
        var steps = new List<string>();
        // no more room on the right than the street takes: the pocket has to go
        var (_, nr) = MouthPlanner.Reach(normal);
        var fit = MouthPlanner.Fit(wanted, normal, ArmRoom.Flat(100, nr), new Stretch(30, 30), new Stretch(30, 30), steps, lights: false);
        Assert.Contains(PocketRules.Left.DropStep, steps);
        Assert.DoesNotContain(MouthPlanner.BusLaneStep, steps);
        var bus = fit.Strips.Single(x => x.IsBusLane);
        Assert.Equal(BusLanePlanner.MinBusLane, bus.Width, 6);

        // room even for less than the street's own carriageway (a hand-made narrow normal): the bike lane, then the bus lane
        var narrow = new Section([new Strip(StripKind.CarLane, 3.5, StripWay.Out, Id: 1), new Strip(StripKind.CarLane, 3.5, StripWay.In, Id: 2)], -3.5);
        steps.Clear();
        var squeezed = MouthPlanner.Fit(normal, narrow, ArmRoom.Flat(100, 0), new Stretch(30, 30), new Stretch(30, 30), steps);
        int bike = steps.IndexOf("8 painted bike lane"), busStep = steps.IndexOf(MouthPlanner.BusLaneStep);
        Assert.True(bike >= 0 && busStep > bike, string.Join(", ", steps));
        Assert.DoesNotContain(squeezed.Strips, x => x.IsBusLane && x.Way == StripWay.In);
        // the arriving bus lane taken off leaves the carriageway's left edge where it was
        Assert.Equal(normal.CarriagewayLeft, squeezed.CarriagewayLeft, 6);
    }

    /// <summary>An arm of a bus street with a left pocket (taper 30, storage 40), its transition planned and painted.</summary>
    private static (Transition T, TransitionMarkings Paint) Painted(bool busLeft, bool bike, StreetPaint? street = null)
    {
        var (at, width) = BusStreet(busLeft, bike);
        var normal = Section.Normal(at, width, junctionAtEnd: true);
        var wants = new ArmWants(false, All, SignalMoves.None, [SignalMoves.Left], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200 };
        a.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 40));
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } }]);
        var t = a.Transition!;
        return (t, TransitionPaint.Of(t, street ?? StreetPaint.Town(width), lights: false));
    }

    [Fact]
    public void A_transition_paints_the_yellow_bus_line_against_the_car_lane_and_no_white_edge_beside_it()
    {
        var (t, paint) = Painted(busLeft: false, bike: false, street: new StreetPaint(true, false, EdgeLines: true, 3f, 6f));
        int bus = t.Strips.FindIndex(x => x.Strip.IsBusLane);
        Assert.True(bus > 0);
        var line = Assert.Single(paint.Lines, l => l.Boundary == bus && l.Offset == 0);
        Assert.Equal(PaintType.YellowSolid, line.Type);
        Assert.Equal(PaintEmitter.Yellow, line.Rgba);
        Assert.Equal(PaintEmitter.BusLineWidth, line.Width);
        Assert.Equal(0, line.From, 3);
        Assert.Equal(t.Length, line.To, 3);
        // the bus lane is the outer lane: no Randlinie on its kerb side; the left edge (a car lane) keeps its own
        Assert.DoesNotContain(paint.Lines, l => l.Boundary == bus + 1 && l.Type == PaintType.WhiteSolid);
        Assert.Contains(paint.Lines, l => l.Boundary == t.Strips.FindIndex(x => x.Strip.InCarriageway) && l.Type == PaintType.WhiteSolid);
    }

    [Fact]
    public void A_transition_writes_BUS_in_each_bus_lane_read_by_its_buses()
    {
        var (t, paint) = Painted(busLeft: true, bike: true);
        Assert.True(t.Length >= PaintEmitter.BusTextMinLength);
        int arriving = t.Strips.FindIndex(x => x.Strip.IsBusLane && x.Strip.Way == StripWay.In);
        int leaving = t.Strips.FindIndex(x => x.Strip.IsBusLane && x.Strip.Way == StripWay.Out);
        // the arriving buses come in at the far end: 15 m on from it, read toward the mouth
        var near = Assert.Single(paint.Marks, m => m.Bus && m.Strip == arriving);
        Assert.Equal(t.Length - PaintEmitter.BusTextFromEnd, near.Station, 6);
        Assert.False(near.TowardFar);
        // the departing ones come in at the mouth
        var away = Assert.Single(paint.Marks, m => m.Bus && m.Strip == leaving);
        Assert.Equal(PaintEmitter.BusTextFromEnd + PaintEmitter.BusLetterLength, away.Station, 6);
        Assert.True(away.TowardFar);
        // the bike lane's line against the bus lane stays the bike lane's (dashed yellow), the bus line against the car lanes
        int bike = t.Strips.FindIndex(x => x.Strip.Kind == StripKind.BikeLane && x.Strip.Way == StripWay.In);
        Assert.All(paint.Lines.Where(l => l.Boundary == bike && l.Offset == 0), l => Assert.Equal(PaintType.YellowDashed, l.Type));
        Assert.Contains(paint.Lines, l => l.Boundary == leaving + 1 && l.Type == PaintType.YellowSolid && l.Width == PaintEmitter.BusLineWidth);
    }
}
