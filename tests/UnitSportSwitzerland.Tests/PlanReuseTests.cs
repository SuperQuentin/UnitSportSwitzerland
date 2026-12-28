using System.Collections;
using System.Reflection;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A block planned again takes the cores nothing changed as they were laid (#2980, <see cref="PlanReuse"/>): the tiles must be those of
/// planning every junction each time, a core taken again must be a whole copy, and no value a core planner reads may be left out of
/// what it is looked up by.
/// </summary>
public sealed class PlanReuseTests
{
    [Fact]
    public void The_test_region_is_byte_for_byte_the_one_planned_whole()
    {
        var (dir, code, log) = TestRegionBuilds.Region;
        Assert.Equal(0, code);
        Assert.Contains(log, l => l.Contains("taken as laid before", StringComparison.Ordinal));   // (else nothing is compared)
        var (whole, wholeCode, wholeLog) = TestRegionBuilds.PlannedWhole();
        Assert.Equal(0, wholeCode);
        Assert.DoesNotContain(wholeLog, l => l.Contains("taken as laid before", StringComparison.Ordinal));
        string[] Files(string of) => Directory.GetFiles(of).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(Files(whole), Files(dir));
        Assert.Empty(Files(whole).Where(f => !File.ReadAllBytes(Path.Combine(whole, f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(dir, f)))));
    }

    /// <summary>A crossroads of two-way streets with a turn into each arm, laid by <see cref="CorePlanner"/>.</summary>
    private static JunctionPlan Crossroads(double mouth = 3.2, double reach = 1e9)
    {
        var jp = new JunctionPlan { Node = 7, Centre = new Vec2(100, 100), Lights = true, MainArms = [0, 2], CentreLineThrough = true };
        for (int k = 0; k < 4; k++)
        {
            var section = new Section([new Strip(StripKind.CarLane, 3.2, StripWay.Out, Id: 1),
                new Strip(StripKind.CarLane, k == 0 ? mouth : 3.2, StripWay.In, SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, Id: 2)], -3.2);
            double heading = k * Math.PI / 2;
            var arm = new ArmPlan
            {
                Arm = k, LinkId = 10 + k, Heading = heading, Normal = section, Wanted = section, Mouth = section, Base = section, Reach = reach,
                Wants = new ArmWants(true, SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, SignalMoves.None, [], null, [], false, false),
                Axis = ArmAxis.Straight(jp.Centre, heading),
            };
            foreach (var (move, to) in new[] { (SignalMoves.Left, 3), (SignalMoves.Through, 2), (SignalMoves.Right, 1) })
                (arm.Toward[move], arm.TowardAll[move]) = ((k + to) % 4, [(k + to) % 4]);
            jp.Arms.Add(arm);
        }
        return jp;
    }

    [Fact]
    public void A_core_is_taken_again_only_for_the_same_values_and_is_its_own_copy()
    {
        var reuse = new PlanReuse();
        JunctionCore Of(JunctionPlan jp) => reuse.Core(jp, null, () => CorePlanner.Plan(jp));
        var first = Of(Crossroads());
        first.Refused = "written on after";
        first.Connectors[0].Centre.Clear();
        var again = Of(Crossroads());
        Assert.Equal((1, 1), (reuse.Planned, reuse.Reused));
        Assert.Null(again.Refused);
        Same(CorePlanner.Plan(Crossroads()), again);
        // a wider mouth, or a street held nearer: another core
        Same(CorePlanner.Plan(Crossroads(mouth: 4)), Of(Crossroads(mouth: 4)));
        Same(CorePlanner.Plan(Crossroads(reach: 6)), Of(Crossroads(reach: 6)));
        Assert.Equal((3, 1), (reuse.Planned, reuse.Reused));
    }

    [Fact]
    public void A_copied_core_has_every_value_and_shares_nothing_that_is_written_on()
    {
        var core = CorePlanner.Plan(Crossroads());
        // every value unlike a new core's, so one the copy forgot shows
        foreach (var p in typeof(JunctionCore).GetProperties().Where(p => p.CanWrite))
            p.SetValue(core, p.PropertyType == typeof(bool) ? !(bool)p.GetValue(new JunctionCore())!
                : p.PropertyType == typeof(int) ? 41 : p.PropertyType == typeof(double) ? 4.5 : "a reason");
        core.Lines.Add(new CoreLine("left", core.Connectors[0].Left, Dashed: true));
        core.Islands.Add([new Vec2(1, 2), new Vec2(3, 4)]);
        core.Teeth.Add((new Vec2(1, 2), new Vec2(3, 4)));
        core.Heights.Add(4);
        core.ArmsAtReach.Add(2);
        core.Needs[1] = 8;
        core.HeldAtCrossing.Add(1);
        core.KerbWins.Add(2);
        core.CrossingFloors[1] = (12.5, 9.0, 14.0);
        foreach (var c in core.Corners) c.Bound ??= core.Connectors[1];
        Assert.All(typeof(JunctionCore).GetProperties().Where(p => p.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(p.PropertyType)),
            p => Assert.NotEmpty((IEnumerable)p.GetValue(core)!));
        Same(core, core.Copy());
    }

    [Fact]
    public void Every_value_of_a_junction_is_in_the_key_or_named_as_left_out()
    {
        // (those Key writes; an axis is its link's)
        string[] inKey =
        [
            "JunctionPlan.Node", "JunctionPlan.Centre", "JunctionPlan.Lights", "JunctionPlan.Local", "JunctionPlan.CentreLineThrough", "JunctionPlan.EdgeGuides",
            "JunctionPlan.HighSpeed", "JunctionPlan.MainArms", "JunctionPlan.Arms", "JunctionPlan.Merged", "JunctionPlan.SlabGuards", "JunctionPlan.Apron",
            "ArmPlan.Arm", "ArmPlan.LinkId", "ArmPlan.AtEnd", "ArmPlan.Heading", "ArmPlan.Major", "ArmPlan.Axis", "ArmPlan.Normal", "ArmPlan.Mouth", "ArmPlan.Reach",
            "ArmPlan.OldTrim", "ArmPlan.Ring", "ArmPlan.EdgeLines", "ArmPlan.Toward", "ArmPlan.TowardAll",
            "ArmPlan.CrossingHold", "ArmPlan.ReleaseHold", "ArmPlan.LoopPartner", "ArmPlan.Lane", "ArmPlan.Ramp", "ArmPlan.Twin",
        ];
        var all = new[] { typeof(JunctionPlan), typeof(ArmPlan) }.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => t.Name + "." + p.Name));
        Assert.Equal(all.Order(StringComparer.Ordinal), inKey.Concat(PlanReuse.LeftOut).Order(StringComparer.Ordinal));
        // the sections and strips written value by value
        Assert.Equal(["Id", "Kind", "Moves", "SharedWithBikes", "Stop", "Way", "Width"], Settable(typeof(Strip)));
        Assert.Equal(["KerbLeftCm", "KerbRightCm"], Settable(typeof(Section)));
        static IEnumerable<string> Settable(Type t) => t.GetProperties().Where(p => p.CanWrite).Select(p => p.Name).Order(StringComparer.Ordinal);
    }

    /// <summary>The same values all through, two parts one object in both or in neither, and none that can be written on shared by the two.</summary>
    private static void Same(object? a, object? b, Dictionary<object, object>? seen = null, string at = "core")
    {
        seen ??= new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        if (a is null || b is null || a is string || a.GetType().IsValueType && a is not IEnumerable)
        {
            Assert.True(Equals(a, b), $"{at}: {a} and {b}");
            return;
        }
        Assert.True(a.GetType() == b.GetType(), at);
        if (seen.TryGetValue(a, out var other))
        {
            Assert.True(ReferenceEquals(other, b), $"{at}: one object there, two here");
            return;
        }
        seen[a] = b;
        if (a is IEnumerable xs)
        {
            Assert.False(ReferenceEquals(a, b), $"{at}: shared");
            var (p, q) = (xs.Cast<object?>().ToList(), ((IEnumerable)b).Cast<object?>().ToList());
            Assert.True(p.Count == q.Count, $"{at}: {p.Count} and {q.Count}");
            for (int k = 0; k < p.Count; k++) Same(p[k], q[k], seen, $"{at}[{k}]");
            return;
        }
        // (a mouth is a record nothing writes on: it may be shared)
        if (a is not CoreMouth) Assert.False(ReferenceEquals(a, b), $"{at}: shared");
        foreach (var p in a.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract"))
            Same(p.GetValue(a), p.GetValue(b), seen, at + "." + p.Name);
    }
}
