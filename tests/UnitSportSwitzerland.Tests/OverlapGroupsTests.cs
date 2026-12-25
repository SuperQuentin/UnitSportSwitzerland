using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Which overlapping junctions merge (#2625, <see cref="JunctionPlan.OverlapGroups"/>): a merged core is lit where any member is,
/// its signal at the members' middle, so a lit and an unlit junction held apart stay two unless the lit core fails (#2655). London's lights at
/// Talbot St and York St (42.980725,-81.250622) were merged with the three driveways up Talbot (one of which a road joins short of
/// its mouth) into one 8-arm core: the signal on the north mouth, the north and south crosswalks gone. Pairs alike in lights keep
/// today's groups (only their paving is at stake).
/// </summary>
public sealed class OverlapGroupsTests
{
    private static readonly RoadSide Town = new(SidewalkDm: 20, KerbCm: 12);
    private const SignalMoves AllMoves = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;

    private static ArmPlan Arm(int arm, bool internalArm)
    {
        var normal = Section.Normal(new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town), 7f, junctionAtEnd: true);
        var wants = new ArmWants(false, AllMoves, SignalMoves.None, [], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        return new ArmPlan { Arm = arm, LinkId = arm, AtEnd = true, Heading = arm, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth,
            Length = 13, TransitionRoom = 4, Internal = internalArm };
    }

    /// <summary>A junction whose arm <paramref name="held"/> (internal) was held at half the street to its neighbour; its core passing or not.</summary>
    private static JunctionPlan Junction(int node, bool lights, bool fails, params int[] held)
    {
        var core = new JunctionCore { Simple = !fails };
        foreach (int k in held) core.ArmsAtReach.Add(k);
        var jp = new JunctionPlan { Node = node, Centre = new Vec2(0, node * 13), Lights = lights, Core = core };
        for (int k = 0; k < 3; k++) jp.Arms.Add(Arm(k, held.Contains(k)));
        return jp;
    }

    private static void Street(JunctionPlan a, int armA, JunctionPlan b, int armB)
    {
        a.Arms[armA].FarArm = b.Arms[armB];
        b.Arms[armB].FarArm = a.Arms[armA];
    }

    [Fact]
    public void Lights_held_apart_from_an_unlit_neighbour_where_both_cores_pass_stay_their_own()
    {
        // the lights, a driveway 13 m up the street (both laid fine, mouths held at half the street), a second driveway a road
        // joins short of the first's mouth: the driveways merge, the lights stay their own junction
        var lights = Junction(1, lights: true, fails: false, 0);
        var drive = Junction(2, lights: false, fails: false, 0);
        var drive2 = Junction(3, lights: false, fails: false);
        Street(lights, 0, drive, 0);
        Assert.True(lights.CoresOverlap && drive.CoresOverlap && !lights.CoreFails && !drive.CoreFails);

        var groups = JunctionPlan.OverlapGroups([lights, drive, drive2], [(drive, drive2)]);
        var withDrive = Assert.Single(groups, g => g.Contains(drive));
        Assert.DoesNotContain(lights, withDrive);
        Assert.Contains(drive2, withDrive);
        Assert.DoesNotContain(groups, g => g.Contains(lights));
    }

    [Fact]
    public void Lights_laid_well_do_not_take_in_an_unlit_neighbour_whose_core_fails()
    {
        // London, Dundas St (42.982546,-81.244080, #2655): the lights' 5-arm core passes, a T 26 m west fails its own check. Merged,
        // the core had 6 arms, its signal at the members' middle 13 m off the OSM node and the west crosswalk 9 m out. The T falls
        // back alone; the lights keep their core
        var lights = Junction(1, lights: true, fails: false, 0);
        var tee = Junction(2, lights: false, fails: true, 0);
        Street(lights, 0, tee, 0);
        Assert.True(lights.CoresOverlap && tee.CoreFails && !lights.CoreFails);
        Assert.DoesNotContain(JunctionPlan.OverlapGroups([lights, tee]), g => g.Contains(lights) && g.Contains(tee));
    }

    [Fact]
    public void Lights_beside_a_larger_unlit_crossing_whose_core_fails_merge_with_it()
    {
        // London (42.929625,-81.279454, #2655): the lights' 3-arm node is where the west road meets a corner's slip lane; the
        // 4-arm crossing of the 18 m divided road 13 m east is unlit (its stop-line signals stand beyond reach) and fails. One
        // junction: they merge
        var lights = Junction(1, lights: true, fails: false, 0);
        var crossing = Junction(2, lights: false, fails: true, 0);
        crossing.Arms.Add(Arm(3, internalArm: false));
        Street(lights, 0, crossing, 0);
        Assert.True(!lights.CoreFails && crossing.CoreFails && crossing.Arms.Count > lights.Arms.Count);
        Assert.Equal(2, Assert.Single(JunctionPlan.OverlapGroups([lights, crossing])).Count);
    }

    [Fact]
    public void Neighbours_alike_in_lights_held_apart_keep_their_group()
    {
        // two unlit junctions held apart, both passing, one of them joined to a third: one group of three, as before #2625
        var a = Junction(1, lights: false, fails: false, 0);
        var b = Junction(2, lights: false, fails: false, 0);
        var c = Junction(3, lights: false, fails: false);
        Street(a, 0, b, 0);
        var group = Assert.Single(JunctionPlan.OverlapGroups([a, b, c], [(b, c)]));
        Assert.Equal(3, group.Count);
    }

    [Fact]
    public void A_pair_where_the_lit_or_either_unlit_core_fails_merges()
    {
        var a = Junction(1, lights: true, fails: true, 0);
        var b = Junction(2, lights: false, fails: false, 0);
        Street(a, 0, b, 0);
        var group = Assert.Single(JunctionPlan.OverlapGroups([a, b]));
        Assert.Equal(2, group.Count);

        // the other way round: the far core failing pulls the passing one in too
        var c = Junction(3, lights: false, fails: false, 0);
        var d = Junction(4, lights: false, fails: true);
        Street(c, 0, d, 0);
        Assert.Equal(2, Assert.Single(JunctionPlan.OverlapGroups([c, d])).Count);
    }
}
