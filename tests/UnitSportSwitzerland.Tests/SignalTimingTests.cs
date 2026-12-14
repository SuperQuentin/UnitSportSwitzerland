using UnitSport.Terrain.Format;
using Xunit;
using Xunit.Abstractions;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2231 (Ontario P5a): signal plans timed under the Ontario Traffic Manual Book 12, and the Swiss ones unchanged.</summary>
public class SignalTimingTests(ITestOutputHelper output)
{
    private static readonly double[] Headings = [Math.PI / 2, 0, -Math.PI / 2, Math.PI];

    // (a left lane gets an arrow only at a big junction, two through lanes on every approach, #2246)
    private static List<SignalArm> Crossroads(bool pockets, float kmh = 60, float crossingM = 14) =>
        Enumerable.Range(0, 4).Select(i => new SignalArm(Headings[i], true, true, LeftPocket: pockets, Pedestrians: true,
            SpeedKmh: kmh, CrossingM: crossingM, ThroughLanes: 2)).ToList();

    private SignalPlan Ontario(bool pockets, float kmh = 60)
    {
        var plan = SignalPlan.Build(Crossroads(pockets, kmh), seed: 3, timing: SignalTiming.Ontario);
        output.WriteLine(plan.Describe());
        var errors = plan.Validate();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        return plan;
    }

    [Theory]
    // OTM Book 12 Table 4 (p. 71) and between its rows
    [InlineData(30, 3.0f)]
    [InlineData(40, 3.0f)]
    [InlineData(50, 3.3f)]
    [InlineData(60, 3.7f)]
    [InlineData(70, 4.2f)]
    [InlineData(80, 4.6f)]
    [InlineData(100, 5.5f)]
    [InlineData(55, 3.5f)]
    public void Ontario_amber_follows_table_4(float kmh, float amber) => Assert.Equal(amber, SignalTiming.OntarioAmber(kmh));

    [Fact]
    public void Ontario_all_red_follows_the_formula()
    {
        // r = 3.6 (W + 6) / V; W = 14 m kerb to kerb + 4 m: 3.6 * 24 / 60 = 1.44 -> 1.4 s; 1.0 s at least
        var plan = SignalPlan.Build(Crossroads(false), timing: SignalTiming.Ontario);
        Assert.Equal(1.4f, SignalTiming.OntarioAllRed(plan, 0));
        var wide = SignalPlan.Build(Crossroads(false, kmh: 100, crossingM: 2), timing: SignalTiming.Ontario);
        Assert.Equal(1.0f, SignalTiming.OntarioAllRed(wide, 0));
    }

    [Fact]
    public void Ontario_plan_has_no_red_amber_and_flashing_hands()
    {
        var plan = Ontario(pockets: false);
        Assert.False(plan.PedestrianAmber);
        Assert.InRange(plan.Cycle, 50f, 120f);
        foreach (var g in plan.Groups)
        {
            Assert.DoesNotContain(g.Intervals, iv => iv.Aspect == SignalAspect.RedAmber);
            if (g.Kind == SignalGroupKind.Car)
            {
                var amber = g.Intervals.Where(iv => iv.Aspect == SignalAspect.Amber).Sum(iv => iv.To - iv.From);
                Assert.Equal(3.7f, amber, 0.05f);
                Assert.True(g.Intervals.Where(iv => iv.Aspect == SignalAspect.Green).Sum(iv => iv.To - iv.From) >= 7f - 1e-3);
            }
            if (g.Kind == SignalGroupKind.Pedestrian)
            {
                // 14 m at 1.0 m/s (p. 78-79): a 14 s flashing hand after a walk of at least 5 s
                Assert.DoesNotContain(g.Intervals, iv => iv.Aspect == SignalAspect.Amber);
                Assert.Equal(14f, g.Intervals.Where(iv => iv.Aspect == SignalAspect.FlashingDontWalk).Sum(iv => iv.To - iv.From), 0.05f);
                Assert.True(g.Intervals.Where(iv => iv.Aspect == SignalAspect.Green).Sum(iv => iv.To - iv.From) >= 5f - 1e-3);
            }
        }
    }

    [Fact]
    public void Ontario_left_arrow_is_protected_then_permissive()
    {
        var plan = Ontario(pockets: true);
        int left = plan.Groups.FindIndex(g => g.Kind == SignalGroupKind.LeftArrow);
        Assert.True(left >= 0);
        var arrow = plan.Groups[left];
        int parent = plan.Groups.FindIndex(g => g.Kind == SignalGroupKind.Car && g.Arm == arrow.Arm);
        Assert.Contains(arrow.Intervals, iv => iv.Aspect == SignalAspect.Green);
        Assert.Contains(arrow.Intervals, iv => iv.Aspect == SignalAspect.Amber);
        // dark exactly while its approach's circular green holds and its own green does not
        for (double t = 0.05; t < plan.Cycle; t += 0.1)
        {
            var own = plan.State(left, t - plan.Offset);
            var through = plan.State(parent, t - plan.Offset);
            if (own == SignalAspect.Off) Assert.Equal(SignalAspect.Green, through);
            if (own == SignalAspect.Red) Assert.NotEqual(SignalAspect.Green, through);
        }
        Assert.Contains(arrow.Intervals, iv => iv.Aspect == SignalAspect.Off);
    }

    [Fact]
    public void Swiss_timing_is_the_default_and_unchanged()
    {
        var arms = Crossroads(pockets: true);
        var a = SignalPlan.Build(arms, seed: 3);
        var b = SignalPlan.Build(arms, seed: 3, timing: SignalTiming.Swiss);
        Assert.Equal(a.Describe(), b.Describe());
        Assert.Contains(a.Groups, g => g.Intervals.Any(iv => iv.Aspect == SignalAspect.RedAmber));
        Assert.DoesNotContain(a.Groups, g => g.Kind != SignalGroupKind.Flasher && g.Intervals.Any(iv => iv.Aspect is SignalAspect.Off or SignalAspect.FlashingDontWalk));
        Assert.Same(SignalTiming.Swiss, RulesProfile.Switzerland.Timing);
        Assert.Same(SignalTiming.Ontario, RulesProfile.Ontario.Timing);
    }
}
