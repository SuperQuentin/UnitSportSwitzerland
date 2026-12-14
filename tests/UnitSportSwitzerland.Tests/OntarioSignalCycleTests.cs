using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;
using Xunit.Abstractions;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// #2246: Ontario's signal cycles (the user's rules, docs/plans/ontario-london.md "Ontario signal heads and phases", "London's BRT
/// junctions"): permissive at most junctions, a leading dual left or a one-direction advance at big ones, right arrows in the crossing
/// road's left phase, never a yellow trap, a BRT road's protected-only lefts. One test per display of the MTO Driver's Handbook's
/// "Traffic lights" pictures (2: green ball + green arrow, 3: red ball + amber arrow, 4: green ball, arrow off, 5: red ball + green arrow).
/// </summary>
public class OntarioSignalCycleTests(ITestOutputHelper output)
{
    // north, east, south, west (plan radians, out of the junction)
    private static readonly double[] Headings = [Math.PI / 2, 0, -Math.PI / 2, Math.PI];

    private static List<SignalArm> Cross(bool[] lefts, byte through = 2, bool rights = false) =>
        Enumerable.Range(0, 4).Select(i => new SignalArm(Headings[i], true, true, LeftPocket: lefts[i], RightPocket: rights, Pedestrians: true,
            SpeedKmh: 60, CrossingM: 14, ThroughLanes: through)).ToList();

    private SignalPlan Build(List<SignalArm> arms)
    {
        var plan = SignalPlan.Build(arms, seed: 5, timing: SignalTiming.Ontario);
        output.WriteLine(plan.Describe());
        var errors = plan.Validate();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        return plan;
    }

    private static int Group(SignalPlan plan, SignalGroupKind kind, int arm) => plan.Groups.FindIndex(g => g.Kind == kind && g.Arm == arm);

    /// <summary>The cycle sampled every 0.1 s, in cycle time.</summary>
    private static IEnumerable<double> Times(SignalPlan plan)
    {
        for (double t = 0.05; t < plan.Cycle; t += 0.1) yield return t;
    }

    private static SignalAspect At(SignalPlan plan, int g, double t) => plan.State(g, t - plan.Offset);

    private static bool Shows(SignalPlan plan, int ball, int arrow, SignalAspect b, SignalAspect a) =>
        Times(plan).Any(t => At(plan, ball, t) == b && SignalPlan.ArrowSection(At(plan, arrow, t)) == a);

    [Fact]
    public void Most_junctions_are_permissive_only()
    {
        // left lanes, but one through lane each: no arrow, the lefts on the ball
        var plan = Build(Cross([true, true, true, true], through: 1, rights: true));
        Assert.DoesNotContain(plan.Groups, g => g.Kind is SignalGroupKind.LeftArrow or SignalGroupKind.RightArrow);
        for (int a = 0; a < 4; a++)
        {
            var heads = plan.HeadsOf(a);
            Assert.Equal(SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, plan.Groups[heads.Ball].Moves);
            Assert.Equal(SignalMoves.None, heads.LeftHeadArrow);
            Assert.Equal(SignalMoves.None, heads.RightHeadArrow);
        }
    }

    [Fact]
    public void A_big_junction_runs_a_leading_dual_left_displays_5_3_4()
    {
        var plan = Build(Cross([true, true, true, true]));
        foreach (int a in (ReadOnlySpan<int>)[0, 2])
        {
            var heads = plan.HeadsOf(a);
            Assert.Equal(SignalMoves.Left, heads.LeftHeadArrow);
            Assert.True(Shows(plan, heads.Ball, heads.LeftArrow, SignalAspect.Red, SignalAspect.Green), "5: red ball + green arrow");
            Assert.True(Shows(plan, heads.Ball, heads.LeftArrow, SignalAspect.Red, SignalAspect.Amber), "3: red ball + amber arrow");
            Assert.True(Shows(plan, heads.Ball, heads.LeftArrow, SignalAspect.Green, SignalAspect.Off), "4: green ball, arrow off");
            // a dual left: never the green arrow under a green ball
            Assert.False(Shows(plan, heads.Ball, heads.LeftArrow, SignalAspect.Green, SignalAspect.Green));
        }
        // both sides' arrows green together
        int n = Group(plan, SignalGroupKind.LeftArrow, 0), s = Group(plan, SignalGroupKind.LeftArrow, 2);
        Assert.Contains(Times(plan), t => At(plan, n, t) == SignalAspect.Green && At(plan, s, t) == SignalAspect.Green);
    }

    [Fact]
    public void A_dark_arrow_red_behind_an_amber_ball_reads_amber_to_drivers()
    {
        // #2291: a left that went on the dark arrow (display 4) clears on the ball's amber; the head still draws the arrow red, and
        // only that: a red ball keeps the arrow red, a BRT left's own head is never read another way
        var plan = Build(Cross([true, true, true, true]));
        int behindAmber = 0;
        foreach (int a in (ReadOnlySpan<int>)[0, 2])
        {
            var heads = plan.HeadsOf(a);
            foreach (double t in Times(plan))
            {
                SignalAspect ball = At(plan, heads.Ball, t), arrow = At(plan, heads.LeftArrow, t), driver = plan.DriverState(heads.LeftArrow, t - plan.Offset);
                if (arrow == SignalAspect.Red && ball == SignalAspect.Amber) { Assert.Equal(SignalAspect.Amber, driver); behindAmber++; }
                else Assert.Equal(arrow, driver);
                Assert.Equal(ball, plan.DriverState(heads.Ball, t - plan.Offset));
            }
        }
        Assert.True(behindAmber > 0, "the arrows go red behind an amber ball");
    }

    [Fact]
    public void One_left_lane_gets_a_one_direction_advance_display_2()
    {
        // north has its left lane, south none: north's advance, south red
        var plan = Build(Cross([true, true, false, true]));
        var north = plan.HeadsOf(0);
        int south = plan.HeadsOf(2).Ball;
        Assert.Equal(SignalMoves.Left, north.LeftHeadArrow);
        Assert.Equal(-1, plan.HeadsOf(2).LeftArrow);
        Assert.Contains(Times(plan), t => At(plan, north.Ball, t) == SignalAspect.Green && At(plan, north.LeftArrow, t) == SignalAspect.Green
            && At(plan, south, t) == SignalAspect.Red);
        Assert.True(Shows(plan, north.Ball, north.LeftArrow, SignalAspect.Green, SignalAspect.Off), "then the permissive phase");
    }

    [Fact]
    public void Right_arrows_run_in_the_crossing_roads_left_phase()
    {
        var plan = Build(Cross([true, true, true, true], rights: true));
        int rights = 0;
        for (int a = 0; a < 4; a++)
        {
            var heads = plan.HeadsOf(a);
            if (heads.RightArrow < 0) continue;
            rights++;
            Assert.True(Shows(plan, heads.Ball, heads.RightArrow, SignalAspect.Red, SignalAspect.Green), "red ball + green right arrow");
            Assert.True(Shows(plan, heads.Ball, heads.RightArrow, SignalAspect.Green, SignalAspect.Off), "on the ball after");
            // its green while a crossing road's left arrow is
            Assert.Contains(Times(plan), t => At(plan, heads.RightArrow, t) == SignalAspect.Green
                && plan.Groups.Select((g, i) => (g, i)).Any(x => x.g.Kind == SignalGroupKind.LeftArrow && (x.g.Arm - a + 4) % 2 == 1
                    && At(plan, x.i, t) == SignalAspect.Green));
        }
        Assert.Equal(4, rights);
    }

    /// <summary>Every shape of a four-way and a tee, left and right lanes in every combination, one and two through lanes.</summary>
    public static IEnumerable<object[]> Shapes()
    {
        for (int mask = 0; mask < 16; mask++)
            foreach (byte through in new byte[] { 1, 2 })
                foreach (bool rights in new[] { false, true })
                {
                    yield return [mask, through, rights, false];
                    if (mask < 8) yield return [mask, through, rights, true];
                }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void No_yellow_trap_lefts_always_lead(int mask, byte through, bool rights, bool tee)
    {
        var arms = Cross(Enumerable.Range(0, 4).Select(i => (mask & (1 << i)) != 0).ToArray(), through, rights);
        if (tee) arms.RemoveAt(3);
        var plan = Build(arms);
        Assert.Null(YellowTrap(plan));
    }

    [Fact]
    public void The_trap_check_finds_a_lagging_left()
    {
        // the Swiss plan of a crossroads with two left lanes runs one lead and one lag: the check must see the lag
        var plan = SignalPlan.Build(Cross([true, false, true, false]), seed: 5);
        output.WriteLine(plan.Describe());
        Assert.NotNull(YellowTrap(plan));
    }

    /// <summary>
    /// Where a shared head would show a yellow trap (null none): a ball turning amber while the opposing through is still green, or a
    /// shared left arrow green against the opposing through.
    /// </summary>
    private static string? YellowTrap(SignalPlan plan)
    {
        for (int p = 0; p < plan.Arms.Count; p++)
        for (int q = 0; q < plan.Arms.Count; q++)
        {
            if (p == q || !plan.Arms[p].In || !plan.Arms[q].In) continue;
            // q's through runs into p's end
            if (!Enumerable.Range(0, plan.Arms.Count).Any(o => plan.Arms[o].Out && SignalPlan.Turn(plan.Arms, q, o) == SignalMoves.Through
                    && Math.Abs(Math.IEEERemainder(plan.Arms[o].Heading - plan.Arms[p].Heading, 2 * Math.PI)) < Math.PI / 6)) continue;
            int bp = plan.HeadsOf(p).Ball, bq = plan.HeadsOf(q).Ball;
            if (bp < 0 || bq < 0) continue;
            foreach (var iv in plan.Groups[bp].Intervals.Where(iv => iv.Aspect == SignalAspect.Amber))
                if (plan.Groups[bq].Intervals.Any(o => o.Aspect == SignalAspect.Green && o.From < iv.From + 0.15f && o.To > iv.From + 0.15f))
                    return $"arm {p}'s ball turns amber at {iv.From} while arm {q}'s through is green";
            int lp = plan.HeadsOf(p).LeftArrow;
            if (lp >= 0 && Times(plan).Any(t => At(plan, lp, t) == SignalAspect.Green && At(plan, bq, t) == SignalAspect.Green))
                return $"arm {p}'s left arrow is green with arm {q}'s through";
        }
        return null;
    }

    [Fact]
    public void A_brt_roads_lefts_are_protected_only_on_their_own_heads()
    {
        // Highbury Ave N: a divided north-south road, a centre bus lane on each arriving carriageway, a left lane, two through lanes;
        // a two-lane east-west street
        const double D = 0.06;
        var arms = new List<SignalArm>
        {
            new(Math.PI / 2 + D, true, false, LeftPocket: true, Pedestrians: true, CrossingM: 10, ThroughLanes: 2,
                BusMoves: SignalMoves.Through, BusSide: -1),
            new(Math.PI / 2 - D, false, true, Pedestrians: true, CrossingM: 10),
            new(0, true, true, Pedestrians: true, CrossingM: 10, ThroughLanes: 1),
            new(-Math.PI / 2 + D, true, false, LeftPocket: true, Pedestrians: true, CrossingM: 10, ThroughLanes: 2,
                BusMoves: SignalMoves.Through, BusSide: -1),
            new(-Math.PI / 2 - D, false, true, Pedestrians: true, CrossingM: 10),
            new(Math.PI, true, true, Pedestrians: true, CrossingM: 10, ThroughLanes: 1),
        };
        var plan = Build(arms);
        foreach (int a in (ReadOnlySpan<int>)[0, 3])
        {
            var heads = plan.HeadsOf(a);
            Assert.True(heads.OwnLeft >= 0, $"arm {a}: a full left-arrow head");
            Assert.Equal(-1, heads.LeftArrow);
            Assert.True(plan.Groups[heads.OwnLeft].OwnHead);
            Assert.DoesNotContain(plan.Groups[heads.OwnLeft].Intervals, iv => iv.Aspect == SignalAspect.Off);
            Assert.All(Times(plan), t => Assert.Equal(At(plan, heads.OwnLeft, t), plan.DriverState(heads.OwnLeft, t - plan.Offset)));
            Assert.Equal(SignalMoves.Through, plan.Groups[heads.Ball].Moves & ~SignalMoves.Right);
            Assert.Single(heads.Transit);
            int bus = heads.Transit[0];
            Assert.Contains(plan.Groups[bus].Intervals, iv => iv.Aspect == SignalAspect.Green);
            // the lefts cross the centre lanes: never green with either direction's buses
            foreach (int b in plan.HeadsOf(0).Transit.Concat(plan.HeadsOf(3).Transit))
                Assert.DoesNotContain(Times(plan), t => At(plan, heads.OwnLeft, t) == SignalAspect.Green && At(plan, b, t) == SignalAspect.Green);
        }
        // the crossing street keeps its permissive lefts
        Assert.Equal(-1, plan.HeadsOf(2).LeftArrow);
        Assert.Equal(-1, plan.HeadsOf(2).OwnLeft);
        // the flag survives the tile
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            RoadSignal.Write(w, [new RoadSignal { Plan = plan, Stops = new float[arms.Count * 3], Poles = [] }]);
        ms.Position = 0;
        var back = RoadSignal.Read(new BinaryReader(ms))![0].Plan;
        Assert.Equal(plan.Groups.Select(g => g.OwnHead), back.Groups.Select(g => g.OwnHead));
    }
    [Fact]
    public void A_one_way_carriageways_turn_lanes_say_what_its_own_lanes_do()
    {
        // Highbury Ave N's carriageway (one-way, so no pocket): OSM's none|left|none|none less the centre bus lane, on its 3 car lanes;
        // the left-only lane is what makes the BRT left (a LeftPocket arm), the rest keep every allowed move
        const SignalMoves All = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
        Assert.Equal([SignalMoves.Left, All, All], DataLanes.OwnFolded([SignalMoves.Left, SignalMoves.None, SignalMoves.None], 3, All));
        // more lanes listed than the carriageway has: the left ones fold onto its first lane, never into a pocket
        Assert.Equal([SignalMoves.Left | SignalMoves.Through, SignalMoves.Right],
            DataLanes.OwnFolded([SignalMoves.Left, SignalMoves.Left, SignalMoves.Through, SignalMoves.Right], 2, All));
    }

    [Fact]
    public void A_kerb_side_bus_lane_keeps_the_ordinary_rules()
    {
        // King St: an undivided road with a bus lane at the kerb (BusSide +1): its buses go on the car ball, no transit group
        var arms = Cross([false, false, false, false], through: 1);
        arms[0] = arms[0] with { BusMoves = SignalMoves.Through | SignalMoves.Right, BusSide = 1 };
        var plan = Build(arms);
        Assert.DoesNotContain(plan.Groups, g => g.Kind == SignalGroupKind.Transit);
        Assert.Empty(plan.HeadsOf(0).Transit);
        // the same lane under the Swiss rules keeps its transit group
        Assert.Contains(SignalPlan.Build(arms, seed: 5).Groups, g => g is { Kind: SignalGroupKind.Transit, Bus: true });
    }
}
