using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2991: a transition whose section at some station has a strip that is no carriageway between two carriageway strips (which
/// <see cref="Section"/> refuses) is found before anything is built from it, at every station, not only on a sampling grid.
/// </summary>
public sealed class TransitionBuildableTests
{
    private static readonly RoadSide Town = new(SidewalkDm: 20, KerbCm: 12);

    private static ArmPlan Arm()
    {
        var normal = Section.Normal(new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town), 7f, junctionAtEnd: false);
        var wants = new ArmWants(false, SignalMoves.Through, SignalMoves.None, [], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        return new ArmPlan
        {
            Arm = 0, LinkId = 1, AtEnd = false, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 100, TransitionRoom = 100,
            Axis = ArmAxis.Straight(new Vec2(0, 0), 0), OldTrim = 6,
        };
    }

    // lane out | verge | lane in, the verge's widths given per station
    private static Transition Between(double[] stations, double[] verge) => new()
    {
        Arm = Arm(),
        Stations = stations,
        Strips =
        [
            new TransitionStrip(new Strip(StripKind.CarLane, 0, StripWay.Out, Id: 1), stations.Select(_ => 3.5).ToArray()),
            new TransitionStrip(new Strip(StripKind.Verge, 0, Id: 2), verge),
            new TransitionStrip(new Strip(StripKind.CarLane, 0, StripWay.In, SignalMoves.Through, Id: 3), stations.Select(_ => 3.5).ToArray()),
        ],
        Centre = stations.Select(_ => 0.0).ToArray(),
        Anchor = 1,
    };

    [Fact]
    public void A_transition_whose_strips_stay_side_by_side_is_buildable()
    {
        var t = Between([0, 30], [0, 0]);
        Assert.Null(t.FirstInvalid());
        for (double s = 0; s <= t.Length; s += 0.25) t.At(s);
    }

    [Fact]
    public void A_verge_opening_between_two_lanes_is_found_where_it_opens()
    {
        // 0 wide to 10 m, 2 m wide at 30 m: past 10.01 m it lies between the lanes
        var t = Between([0, 10, 30], [0, 0, 2]);
        var bad = t.FirstInvalid();
        Assert.NotNull(bad);
        Assert.InRange(bad.Value.S, 10, 30);
        Assert.Contains("strip 2", bad.Value.Why);
        Assert.Throws<ArgumentException>(() => t.At(bad.Value.S));
    }

    // London (#2991): the 24.8 m street between two mouths, joined with both mouths held. The near mouth's kerb-side verge 2
    // eases shut over the metres where the far end's kerb-side pocket (1120) opens outside it; widths as the planner made them
    private static Transition HeldJoin()
    {
        double[] at = [0, 4.8, 8.2, 9.8, 9.9, 12.0, 12.8, 14.8, 24.8];
        TransitionStrip S(StripKind kind, int id, StripWay way, params double[] w) =>
            new(way == StripWay.In ? new Strip(kind, 0, way, SignalMoves.Through, Id: id) : new Strip(kind, 0, way, Id: id), w);
        return new Transition
        {
            Arm = Arm(),
            Stations = at,
            Strips =
            [
                S(StripKind.Sidewalk, 1, StripWay.None, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50),
                S(StripKind.CarLane, 1120, StripWay.Out, 0.00, 1.34, 2.31, 2.74, 2.74, 2.75, 2.75, 2.75, 2.75),
                S(StripKind.Verge, 2, StripWay.None, 2.00, 1.21, 0.62, 0.37, 0.34, 0.00, 0.00, 0.00, 0.00),
                S(StripKind.CarLane, 3, StripWay.Out, 3.50, 3.20, 2.98, 2.89, 2.88, 2.75, 2.75, 2.75, 2.75),
                S(StripKind.CarLane, 4, StripWay.Out, 3.50, 3.20, 2.98, 2.89, 2.88, 2.75, 2.75, 2.75, 2.75),
                S(StripKind.CarLane, 1100, StripWay.Out, 0.00, 1.88, 2.30, 2.48, 2.50, 2.75, 2.75, 2.75, 2.75),
                S(StripKind.Hatch, 1132, StripWay.Out, 0.00, 0.45, 0.79, 0.93, 0.95, 1.14, 1.19, 1.33, 1.99),
                S(StripKind.Hatch, 130, StripWay.None, 0, 0, 0, 0, 0, 0, 0, 0, 0),
                S(StripKind.Island, 5, StripWay.None, 0.00, 0.79, 1.38, 1.63, 1.66, 1.66, 1.66, 1.66, 0.00),
                S(StripKind.Island, 5, StripWay.None, 0.00, 0.79, 1.38, 1.63, 1.66, 1.66, 1.66, 1.66, 0.00),
                S(StripKind.Hatch, 132, StripWay.In, 1.81, 1.52, 1.31, 1.22, 1.21, 1.04, 0.98, 0.81, 0.00),
                S(StripKind.CarLane, 6, StripWay.In, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50),
                S(StripKind.CarLane, 7, StripWay.In, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50, 3.50),
                S(StripKind.Verge, 8, StripWay.None, 2.00, 2.00, 2.00, 2.00, 2.00, 2.00, 2.00, 1.66, 0.00),
                S(StripKind.Sidewalk, 9, StripWay.None, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50, 1.50),
            ],
            Centre = at.Select(_ => 0.0).ToArray(),
            Anchor = 9,
        };
    }

    [Fact]
    public void The_held_join_of_a_London_street_is_built_with_its_verge_at_the_kerb()
    {
        var t = HeldJoin();
        var bad = t.FirstInvalid();
        Assert.NotNull(bad);
        Assert.Contains("strip 2", bad.Value.Why);
        Assert.InRange(bad.Value.S, 0, 0.01);

        var kerb = t.WithKerbSideVerges();
        Assert.NotNull(kerb);
        Assert.Null(kerb.FirstInvalid());
        for (double s = 0; s <= kerb.Length + 1e-6; s += 0.1) kerb.At(s);
        // the verge now lies between the sidewalk and the pocket; both ends' sections are what they were
        Assert.Equal([1, 2, 1120, 3, 4], kerb.Strips.Take(5).Select(x => x.Strip.Id));
        Assert.Equal(kerb.Strips.Count, t.Strips.Count);
        foreach (double s in (double[])[0, t.Length])
        {
            var before = t.At(s).Strips.Select(x => (x.Kind, x.Width)).ToList();
            var after = kerb.At(s).Strips.Select(x => (x.Kind, x.Width)).ToList();
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public void A_transition_whose_verges_are_at_the_kerbs_is_left_as_it_is()
    {
        double[] at = [0, 30];
        var t = new Transition
        {
            Arm = Arm(), Stations = at, Centre = [0, 0], Anchor = 2,
            Strips =
            [
                new TransitionStrip(new Strip(StripKind.Verge, 0, Id: 1), [2, 2]),
                new TransitionStrip(new Strip(StripKind.CarLane, 0, StripWay.Out, Id: 2), [3.5, 3.5]),
                new TransitionStrip(new Strip(StripKind.CarLane, 0, StripWay.In, SignalMoves.Through, Id: 3), [3.5, 3.5]),
                new TransitionStrip(new Strip(StripKind.Verge, 0, Id: 4), [2, 2]),
            ],
        };
        Assert.Null(t.WithKerbSideVerges());
    }

    [Fact]
    public void A_verge_wide_only_between_two_grid_points_is_found_too()
    {
        // wider than a millimetre only from 10.1 m to 10.3 m: a 0.5 m grid (as the write samples) misses it, the check does not
        var t = Between([0, 10.1, 10.2, 10.3, 30], [0, 0, 0.002, 0, 0]);
        for (double s = 0; s <= t.Length + 1e-6; s += 0.5) t.At(s);
        var bad = t.FirstInvalid();
        Assert.NotNull(bad);
        Assert.InRange(bad.Value.S, 10.1, 10.3);
        Assert.Throws<ArgumentException>(() => t.At(bad.Value.S));
    }
}
