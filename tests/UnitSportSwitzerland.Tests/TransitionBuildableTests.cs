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
