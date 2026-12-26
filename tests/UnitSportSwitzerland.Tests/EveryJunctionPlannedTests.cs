using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Diagnostics;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2934: every junction of a rewritten block is written by the planner. A merged core that cannot be written is taken back and
/// its nodes laid apart; a transition shared by both ends of a short street starts at each end's own mouth; a bridge's or a tunnel's
/// arm keeps its street's section; and what is left ends in today's cap, written by the planner, its arms without a transition.
/// </summary>
public sealed class EveryJunctionPlannedTests
{
    private const SignalMoves All = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
    private static readonly RoadSide Town = new(SidewalkDm: 20, KerbCm: 12);

    private static RoadAttributes Street(int lanes = 1) => new(LanesForward: (byte)lanes, LanesBackward: (byte)lanes, WidthCm: (ushort)(700 * lanes), Left: Town, Right: Town);

    private static ArmPlan Arm(int arm, int link, double heading, bool atEnd, SignalMoves[]? left = null, double length = 200)
    {
        var normal = Section.Normal(Street(), 7f, junctionAtEnd: atEnd);
        var wants = new ArmWants(false, All, SignalMoves.None, left ?? [], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        return new ArmPlan
        {
            Arm = arm, LinkId = link, AtEnd = atEnd, Heading = heading, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = length, TransitionRoom = length,
            Axis = ArmAxis.Straight(new Vec2(0, 0), heading), OldTrim = 6,
        };
    }

    [Fact]
    public void A_merge_whose_core_cuts_a_mouth_away_is_taken_back_and_its_nodes_laid_apart()
    {
        // a stub's crossing of a wide street 18 m from a three-armed junction: merged, the fallback's outline swallows a mouth (#1821)
        DesignRoad Road(string id, double x0, double y0, double x1, double y1, string cls, string importance, string highway) => new()
        {
            Id = id, Points = [new(x0, y0), new(x1, y1)], Class = cls, Importance = importance, Owner = "Gemeinde", Highway = highway,
        };
        var design = new RoadDesign
        {
            Name = "apart",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
            Roads =
            [
                Road("stub", 125, 375, 194.5, 423.9, "4m Strasse", "k_W", "residential"),
                Road("N", 129.1, 365.2, 154.9, 446.2, "8m Strasse", "Durchgangsstrasse", "secondary"),
                Road("E", 129.1, 365.2, 201.6, 320.9, "6m Strasse", "Verbindungsstrasse", "tertiary"),
                Road("W", 129.1, 365.2, 44.4, 357.4, "8m Strasse", "Durchgangsstrasse", "secondary"),
            ],
        };
        var build = DesignBuild.Run(design);
        Assert.Equal(1, build.Stats.Network.Merge.Apart);
        Assert.Equal((2, 0), (build.Stats.Network.LayoutWrite.Junctions, build.Stats.Network.LayoutWrite.Skipped));
        Assert.All(build.RoadTiles, t => Assert.Empty(CapCheck.Swallowed(t)));
    }

    [Fact]
    public void A_transition_shared_across_a_short_street_starts_at_each_ends_own_mouth()
    {
        // a left pocket at the far end, half closed at the near one: its edge ran down the middle of the near mouth's lane out
        const double street = 25;
        var a = Arm(0, 1, 0, atEnd: true, length: street);
        var b = Arm(0, 1, Math.PI, atEnd: false, [SignalMoves.Left], street);
        b.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 20));
        (a.FarArm, b.FarArm) = (b, a);
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } }, new JunctionPlan { Node = 2, Centre = default, Lights = false, Arms = { b } }]);
        Assert.NotNull(a.Transition);
        Assert.Same(a.Transition, b.Transition);
        Assert.Contains(a.Transition!.Events, e => e.StartsWith("both mouths held", StringComparison.Ordinal));
        foreach (var x in new[] { a, b })
        {
            var start = ExteriorPlanner.SectionAt(x, 0);
            Assert.False(TransitionPlanner.MissesLane(start, x.Mouth));
            Assert.Equal(x.Mouth.CarriagewayLeft, start.CarriagewayLeft, 6);
            Assert.Equal(x.Mouth.CarriagewayRight, start.CarriagewayRight, 6);
        }
        Assert.All(a.Transition!.Strips, s => Assert.All(s.Widths, w => Assert.True(w >= 0)));
    }

    [Fact]
    public void A_bridges_arm_keeps_its_streets_lanes_and_has_no_transition()
    {
        var normal = Section.Normal(Street(2), 14f, junctionAtEnd: true);
        // OSM's lanes: a left pocket, two own lanes through, a right pocket; riders' lanes the lights would add
        var wants = new ArmWants(true, All, SignalMoves.None, [SignalMoves.Left], [SignalMoves.Through, SignalMoves.Through], [SignalMoves.Right], false, true,
            ThroughBike: true, RightTurnBike: true, FromData: true, ArrowsAlong: true).OwnLanesOnly();
        var mouth = MouthPlanner.OnStreet(normal, MouthPlanner.Wanted(normal, wants));
        Assert.Equal(normal.Strips.Select(s => (s.Id, s.Kind, s.Width)), mouth.Strips.Select(s => (s.Id, s.Kind, s.Width)));
        // the pockets' moves are made from the own lane beside each
        Assert.Equal("LT|TR", mouth.CarLanesIn());
        var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200, KeepsStreet = true };
        a.Keep();
        a.Reset();
        Assert.True(MouthPlanner.Same(mouth, a.Mouth));
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = true, Arms = { a } }]);
        Assert.Null(a.Transition);
    }

    [Fact]
    public void Todays_cap_stands_for_any_core_even_where_no_kerb_of_it_meets_an_arm()
    {
        // a cap whose boundary has none of its arms' ends (Cap refuses it): its own outline, every arm with a mouth at today's trim
        var jp = new JunctionPlan { Node = 1, Centre = default, Lights = false };
        for (int k = 0; k < 3; k++) jp.Arms.Add(Arm(k, k, k * 2 * Math.PI / 3, atEnd: false));
        var cap = new Junction { NodeId = 1, Centre = default, Layer = 0 };
        cap.Boundary.AddRange([new Vec2(6, 0), new Vec2(0, 6), new Vec2(-6, 0), new Vec2(0, -6)]);
        Assert.Null(CorePlanner.Cap(jp, cap, []));
        var core = CorePlanner.CapOf(jp, cap, []);
        Assert.True(core is { Refused: null, IsCap: true });
        Assert.Equal((4, 6), (core.Outline.Count, core.Triangles.Count));
        Assert.Equal([0, 1, 2], core.Mouths.Select(m => m.Arm));
        Assert.All(core.Mouths, m => Assert.Equal(6, m.Station));
        jp.Core = core;
        Assert.False(jp.CoreFails);
    }

    [Theory]
    [InlineData(25.0)]    // one transition shared by both ends
    [InlineData(200.0)]   // each end its own
    public void A_junction_whose_transition_cannot_be_written_is_todays_cap_without_one_and_the_far_end_keeps_its_own(double street)
    {
        var here = new JunctionPlan { Node = 1, Centre = default, Lights = false };
        for (int k = 0; k < 3; k++) here.Arms.Add(Arm(k, k, k * 2 * Math.PI / 3, atEnd: false, [SignalMoves.Left], street));
        foreach (var x in here.Arms) x.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 20));
        var far = Arm(0, 0, Math.PI, atEnd: true, [SignalMoves.Left], street);
        far.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 20));
        var a = here.Arms[0];
        (a.FarArm, far.FarArm) = (far, a);
        TransitionPlanner.PlanAll([here, new JunctionPlan { Node = 2, Centre = default, Lights = false, Arms = { far } }]);
        Assert.Equal(street < 100, ReferenceEquals(a.Transition, far.Transition));
        Assert.All(here.Arms, x => Assert.NotNull(x.Transition));
        var mouth = far.Mouth;

        var cap = new Junction { NodeId = 1, Centre = default, Layer = 0 };
        cap.Boundary.AddRange([new Vec2(6, 0), new Vec2(0, 6), new Vec2(-6, 0), new Vec2(0, -6)]);
        bool onStreets = false;
        TileRewriter.CapWithoutTransitions(here, cap, () =>
        {
            // the moves are asked for over the arms as they will be
            onStreets = here.Arms.All(x => x.Transition is null && MouthPlanner.Same(x.Mouth, MouthPlanner.OnStreet(x.Normal, x.Mouth)));
            return [];
        });

        Assert.True(onStreets);
        Assert.True(here.Core is { Refused: null, IsCap: true });
        Assert.False(here.CoreFails);
        Assert.All(here.Arms, x => Assert.True(x.Transition is null && x.Openings.Count == 0 && !x.HasLeft));
        // the far end keeps its mouth, and a transition of its own from it
        Assert.True(MouthPlanner.Same(mouth, far.Mouth));
        Assert.NotNull(far.Transition);
        Assert.NotSame(a.Transition, far.Transition);
        Assert.False(TransitionPlanner.MissesLane(ExteriorPlanner.SectionAt(far, 0), far.Mouth));
    }
}
