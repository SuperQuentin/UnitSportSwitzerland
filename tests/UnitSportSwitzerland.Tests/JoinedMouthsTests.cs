using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2998: a transition shared by both ends of a short street begins and ends on each end's own mouth, to the centimetre, so the
/// core's paths (laid on the mouth) meet the street's lanes. The far end's changes that are still under way at the near mouth (a
/// street shorter than they are) are taken off there.
/// </summary>
public sealed class JoinedMouthsTests
{
    private const SignalMoves All = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
    private static readonly RoadSide Town = new(SidewalkDm: 20, KerbCm: 12);

    /// <summary>One centimetre: what the file keeps, so rounding alone never reshapes a street.</summary>
    private const double Tolerance = 0.01;

    private static ArmPlan Arm(double heading, bool atEnd, int lanes, double street, double lineUp)
    {
        var normal = Section.Normal(new RoadAttributes(LanesForward: (byte)lanes, LanesBackward: (byte)lanes, WidthCm: (ushort)(350 * 2 * lanes), Left: Town, Right: Town),
            7f * lanes, junctionAtEnd: atEnd);
        var wants = new ArmWants(false, All, SignalMoves.None, [], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        if (lineUp > 0) mouth = MouthPlanner.WithLineUpHatch(mouth, lineUp);
        return new ArmPlan
        {
            Arm = 0, LinkId = 1, AtEnd = atEnd, Heading = heading, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth,
            Length = street, TransitionRoom = street, Axis = ArmAxis.Straight(new Vec2(0, 0), heading), OldTrim = 6,
        };
    }

    /// <summary>Each car lane's middle, left to right, with its way: what a junction path ends on.</summary>
    private static List<(StripWay Way, double Mid)> Lanes(Section s) =>
        Enumerable.Range(0, s.Strips.Count).Where(k => s.Strips[k].IsCarLane && s.Strips[k].Width > 0.5)
            .Select(k => (s.Strips[k].Way, (s.Span(k).From + s.Span(k).To) * 0.5)).ToList();

    private static void OnItsMouth(ArmPlan x)
    {
        var start = ExteriorPlanner.SectionAt(x, 0);
        var want = Lanes(x.Mouth);
        var got = Lanes(start);
        Assert.True(want.Count == got.Count, $"lanes at the mouth {x.Mouth} and where the street begins {start}");
        for (int k = 0; k < want.Count; k++)
        {
            Assert.Equal(want[k].Way, got[k].Way);
            Assert.True(Math.Abs(want[k].Mid - got[k].Mid) <= Tolerance,
                $"lane {k} at {want[k].Mid:F2} on the mouth, {got[k].Mid:F2} where the street begins ({x.Mouth} / {start})");
        }
        Assert.True(Math.Abs((x.Mouth.CentreLine ?? 0) - (start.CentreLine ?? 0)) <= Tolerance,
            $"centre line {x.Mouth.CentreLine:F2} on the mouth, {start.CentreLine:F2} where the street begins");
    }

    [Theory]
    [InlineData(1, 25.0)]
    [InlineData(2, 25.0)]
    [InlineData(4, 15.0)]
    public void A_street_shorter_than_its_far_ends_line_up_hatch_begins_on_each_mouth(int lanes, double street)
    {
        // London (43.004455,-81.303083: a 29.9 m street, 4 + 4 lanes), both mouths with a 0.74 m line-up hatch closing over 30 m; the far end's
        // was still open at the near mouth, every path 1.20 m off its lane
        var a = Arm(0, atEnd: true, lanes, street, lineUp: 0.74);
        var b = Arm(Math.PI, atEnd: false, lanes, street, lineUp: 0.74);
        (a.FarArm, b.FarArm) = (b, a);
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } },
            new JunctionPlan { Node = 2, Centre = default, Lights = false, Arms = { b } }]);
        Assert.NotNull(a.Transition);
        Assert.Same(a.Transition, b.Transition);
        OnItsMouth(a);
        OnItsMouth(b);
    }

    [Fact]
    public void A_street_shorter_than_its_far_ends_left_pocket_begins_on_each_mouth()
    {
        // a left pocket at the far end reaching the near mouth: its edge ran down the near mouth's lane out (#2934 held it there);
        // to the centimetre, both ends
        var a = Arm(0, atEnd: true, 1, 25, lineUp: 0);
        var normal = a.Normal;
        var wants = new ArmWants(false, All, SignalMoves.None, [SignalMoves.Left], null, [], false, false);
        var mouth = MouthPlanner.Wanted(Section.Normal(new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town), 7f, junctionAtEnd: false), wants);
        var b = new ArmPlan
        {
            Arm = 0, LinkId = 1, AtEnd = false, Heading = Math.PI, Normal = Section.Normal(new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town), 7f, junctionAtEnd: false),
            Wants = wants, Wanted = mouth, Mouth = mouth, Length = 25, TransitionRoom = 25, Axis = ArmAxis.Straight(new Vec2(0, 0), Math.PI), OldTrim = 6,
        };
        b.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 20));
        (a.FarArm, b.FarArm) = (b, a);
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } },
            new JunctionPlan { Node = 2, Centre = default, Lights = false, Arms = { b } }]);
        Assert.NotNull(a.Transition);
        OnItsMouth(a);
        OnItsMouth(b);
    }
}
