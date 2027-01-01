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
        // no line steeper than 1:6, or, on a street too short for the mouths, every line straight from one to the other
        var t = a.Transition!;
        Assert.True(TransitionPlanner.Steepness(t).Slope <= 1 / TransitionPlanner.EasePerMetre + 1e-6 || t.Stations.Length == 2, t.Describe());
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

    [Theory]
    [InlineData(StripKind.Island, 120, false)]
    [InlineData(StripKind.Hatch, 147, false)]
    // London (43.0191,-81.2150, link 1600): the far end's left pocket is its island at its mouth, still opening at the near one
    [InlineData(StripKind.Island, 299, true)]
    // London (42.9839,-81.1978, link 1945): the same on a 1.77 m street, too short to ease the island away at the near mouth: the far
    // mouth's pocket keeps its width to the near one (#2998: taken off there, it was eased away within the street and lost its stop line)
    [InlineData(StripKind.Island, 627, true, 1.77)]
    // the same street with no pocket at the far mouth: nothing to keep, both joints on their mouths (London 42.9975,-81.2473: 71 ends
    // a lane off, #2998)
    [InlineData(StripKind.Island, 627, false, 3)]
    public void A_short_street_with_a_median_keeps_one_median_and_begins_on_each_mouth(StripKind kind, int medianCm, bool farPocket, double street = 0)
    {
        // London (43.004455,-81.303083 and the held joins of #2934): an explicit street, two lanes each way about a median, both mouths
        // with a line-up hatch closing beyond the street. The median, the same strip seen from either end, was taken in on both sides
        // of the centre line: drawn twice as wide along the street, and the centre line moved across it at the mouth
        var x = new ExplicitSection([new(StripKind.Sidewalk, 200), new(StripKind.CarLane, 350, -1), new(StripKind.CarLane, 350, -1), new(kind, medianCm),
            new(StripKind.CarLane, 350, 1), new(StripKind.CarLane, 350, 1), new(StripKind.Sidewalk, 200)]);
        if (street == 0) street = farPocket ? 11.8 : 25;
        ArmPlan End(double heading, bool atEnd, bool pocket)
        {
            var at = new RoadAttributes(LanesForward: 2, LanesBackward: 2, WidthCm: (ushort)(1400 + medianCm), Left: Town, Right: Town) { Explicit = x };
            var normal = Section.Normal(at, 14f + medianCm / 100f, junctionAtEnd: atEnd);
            var wants = new ArmWants(false, All, SignalMoves.None, pocket ? [SignalMoves.Left] : [], null, [], false, false);
            var mouth = MouthPlanner.WithLineUpHatch(MouthPlanner.Wanted(normal, wants), 0.74);
            var arm = new ArmPlan
            {
                Arm = 0, LinkId = 1, AtEnd = atEnd, Heading = heading, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth,
                Length = street, TransitionRoom = street, Axis = ArmAxis.Straight(new Vec2(0, 0), heading), OldTrim = 6,
            };
            if (pocket) arm.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 20, 20));
            return arm;
        }
        var a = End(0, atEnd: true, pocket: false);
        var b = End(Math.PI, atEnd: false, farPocket);
        (a.FarArm, b.FarArm) = (b, a);
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } },
            new JunctionPlan { Node = 2, Centre = default, Lights = false, Arms = { b } }]);
        var t = a.Transition!;
        Assert.Same(t, b.Transition);
        Assert.True(t.Strips.Count(s => s.Strip.Kind == kind && s.Strip.Way == StripWay.None) == 1, t.Describe());
        // mid-street the median is the street's, once
        if (!farPocket && street > 12.5) Assert.Equal(medianCm / 100.0, t.At(12.5).Strips.Where(s => s.Kind == kind && s.Way == StripWay.None).Sum(s => s.Width), 2);
        OnItsMouth(b);
        if (street >= TransitionPlanner.EaseMin || !farPocket)
        {
            OnItsMouth(a);
            return;
        }
        // a street shorter than an ease: the far mouth's pocket at its full width at that mouth, where its stop line stands (the
        // core draws it from there: checked on London's cut, link 1945); the near end's joint is left free of the far median
        var pocket = t.Strips.Single(s => PocketRules.Of(s.Strip.Id - TransitionPlanner.FarIdOffset) is not null || PocketRules.Of(s.Strip.Id) is not null);
        double full = b.Mouth.Strips.Where(s => PocketRules.Of(s.Id) is not null).Max(s => s.Width);
        Assert.True(pocket.Widths[^1] >= full - 0.05, t.Describe());
    }

    [Fact]
    public void A_near_pocket_keeps_its_storage_where_the_far_island_eases_over_the_whole_street()
    {
        // London (43.0256,-81.2821): a 25.5 m street, the near mouth's left pocket out of the median, the far mouth a 6.16 m island.
        // Held, every strip was eased over the island's length (37 m at 1:6, longer than the street): the pocket tapered to nothing
        // over the whole street and lost its arrows. Each strip eased over its own length, the pocket keeps its width until its own
        // 1:6 taper (4.5 m here, 1.3 m before); the strips still meet edge to edge (each laid against the last), no width below 0, the carriageway between its
        // two mouths' widths
        const double street = 25.5;
        var x = new ExplicitSection([new(StripKind.Sidewalk, 200), new(StripKind.CarLane, 350, -1), new(StripKind.CarLane, 350, -1), new(StripKind.Island, 616),
            new(StripKind.CarLane, 350, 1), new(StripKind.CarLane, 350, 1), new(StripKind.Sidewalk, 200)]);
        ArmPlan End(double heading, bool atEnd, bool pocket)
        {
            var at = new RoadAttributes(LanesForward: 2, LanesBackward: 2, WidthCm: 2016, Left: Town, Right: Town) { Explicit = x };
            var normal = Section.Normal(at, 20.16f, junctionAtEnd: atEnd);
            var wants = new ArmWants(false, All, SignalMoves.None, pocket ? [SignalMoves.Left] : [], null, [], false, false);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var arm = new ArmPlan
            {
                Arm = 0, LinkId = 1, AtEnd = atEnd, Heading = heading, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth,
                Length = street, TransitionRoom = street, Axis = ArmAxis.Straight(new Vec2(0, 0), heading), OldTrim = 6,
            };
            if (pocket) arm.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 40));
            return arm;
        }
        var a = End(0, atEnd: true, pocket: true);
        var b = End(Math.PI, atEnd: false, pocket: false);
        (a.FarArm, b.FarArm) = (b, a);
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } },
            new JunctionPlan { Node = 2, Centre = default, Lights = false, Arms = { b } }]);
        var t = a.Transition!;
        Assert.Same(t, b.Transition);
        OnItsMouth(a);
        OnItsMouth(b);
        int k = t.Strips.FindIndex(q => q.Strip.Id == MouthPlanner.LeftPocketId);
        Assert.True(k >= 0, t.Describe());
        double full = t.Strips[k].Widths[0];
        double w0 = t.At(0).Strips.Sum(q => q.Width), w1 = t.At(street).Strips.Sum(q => q.Width);
        for (double s = 0; s <= street + 1e-9; s += 1)
        {
            var at = t.At(s);
            Assert.All(at.Strips, q => Assert.True(q.Width >= 0, t.Describe()));
            double w = at.Strips.Sum(q => q.Width);
            Assert.True(w >= Math.Min(w0, w1) - 0.01 && w <= Math.Max(w0, w1) + 0.01, $"carriageway {w:F2} m at {s} m\n{t.Describe()}");
            if (s <= street - TransitionPlanner.EasePerMetre * full) Assert.True(at.Strips.Single(q => q.Id == MouthPlanner.LeftPocketId).Width >= 0.95 * full, $"pocket at {s} m\n{t.Describe()}");
        }
    }

    [Fact]
    public void An_end_a_centimetre_off_its_mouth_is_on_it_and_two_are_not()
    {
        var mouth = Arm(0, atEnd: true, 1, 100, lineUp: 0).Mouth;
        Assert.Null(TransitionPlanner.OffMouth(mouth, mouth));
        Assert.Null(TransitionPlanner.OffMouth(new Section(mouth.Strips, mouth.CarriagewayLeft + 0.009), mouth));
        Assert.Contains("lane 0", TransitionPlanner.OffMouth(new Section(mouth.Strips, mouth.CarriagewayLeft + 0.02), mouth));
        // a lane fewer
        var fewer = new Section(mouth.Strips.Where(x => !(x.IsCarLane && x.Way == StripWay.Out)).ToList(), mouth.CarriagewayLeft);
        Assert.Contains("lanes", TransitionPlanner.OffMouth(fewer, mouth));
    }

    [Fact]
    public void A_lane_line_moving_a_metre_over_six_is_one_in_six()
    {
        // lane out | lane in, the lane in narrowing from 3.5 to 2.5 m over 6 m: its outer edge 1 m in 6 m
        double[] at = [0, 6, 20];
        var t = new Transition
        {
            Arm = Arm(0, atEnd: true, 1, 100, lineUp: 0), Stations = at, Centre = [0, 0, 0], Anchor = 1,
            Strips =
            [
                new TransitionStrip(new Strip(StripKind.CarLane, 0, StripWay.Out, Id: 1), [3.5, 3.5, 3.5]),
                new TransitionStrip(new Strip(StripKind.CarLane, 0, StripWay.In, SignalMoves.Through, Id: 2), [3.5, 2.5, 2.5]),
            ],
        };
        var (slope, narrowest) = TransitionPlanner.Steepness(t);
        Assert.Equal(1 / 6.0, slope, 6);
        Assert.Equal(2.5, narrowest, 6);
    }
}
