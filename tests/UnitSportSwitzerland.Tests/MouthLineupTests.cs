using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Junction cores that became a slab of asphalt since #2944's wider medians (#3019): a mouth pushed out towards
/// <c>CorePlanner.MostMouth</c>, or two near junctions merged into one core paving the block between. The first rule is tested
/// here on designs, the second (oversized merges refused) by its limit: London's refused merges did not reproduce from designed
/// arms nor from a London OSM extract, and the network stage lists them (<c>[merge-refused]</c>).
/// </summary>
public sealed class MouthLineupTests
{
    /// <summary>
    /// Rule B's limit (#3019): a merged core is refused where it paves more than 1.5 times and more than 300 m² beyond the cores it
    /// takes in. The measured London places: #1's regrowth (3,117 m² for 1,235), Perly's merge in Geneva's test region (817 for 201,
    /// refused when the rules ran there too), #6's plain core (1,108 for today's 369); and merges that only grow a junction: two
    /// small crossroads doubled (2 x 150 into 600), a big one gaining a third (900 into 1,300).
    /// </summary>
    [Theory]
    [InlineData(3117, 1235, true)]
    [InlineData(817, 201, true)]
    [InlineData(1108, 369, true)]
    [InlineData(600, 300, false)]
    [InlineData(1300, 900, false)]
    [InlineData(1400, 1000, false)]
    public void A_core_paving_far_more_than_it_replaces_is_refused(double area, double before, bool refused) =>
        Assert.Equal(refused, UnitSport.Tools.RoadGen.Rewrite.TileRewriter.PavesFarMore(area, before));

    /// <summary>
    /// #3197: a failing merged junction whose plain core paves far more than today's caps to its mouths is taken apart, not
    /// written. London's slab across a block (2,900 m² over a 93 m drive for today's 604), the others of that build's log (709 for
    /// 216, 3,480 for 2,254); a merge growing less stays one (700 for 600). A single node is never taken apart (its members are
    /// itself), nor anything where the profile has no slab guards (Switzerland: Geneva unchanged).
    /// </summary>
    [Theory]
    [InlineData(2900, 604, true, true, true)]
    [InlineData(709, 216, true, true, true)]
    [InlineData(3480, 2254, true, true, true)]
    [InlineData(700, 600, true, true, false)]
    [InlineData(2900, 604, false, true, false)]
    [InlineData(2900, 604, true, false, false)]
    public void A_failing_merge_whose_plain_core_is_a_slab_is_taken_apart(double plain, double today, bool merged, bool guards, bool apart)
    {
        var centre = new Vec2(2600000, 1200000);
        var jp = new JunctionPlan
        {
            Node = 1, Centre = centre, Lights = false, SlabGuards = guards, OldArea = today,
            Merged = merged ? new UnitSport.Tools.RoadGen.Junctions.Junction { NodeId = 1, Centre = centre, Layer = 0, Members = new HashSet<int> { 1, 2 } } : null,
        };
        Assert.Equal(apart, UnitSport.Tools.RoadGen.Rewrite.TileRewriter.TakenApart(jp, plain));
        Assert.Equal(guards && plain > 1.5 * today && plain > today + 300, UnitSport.Tools.RoadGen.Rewrite.TileRewriter.PlainSlab(jp, plain));
    }

    /// <summary>
    /// A T on a four-lane street whose east arm leaves the node over a 2 m stub turned <paramref name="kink"/> degrees off its
    /// line, then runs on <paramref name="after"/> degrees off the west arm's line (#3019's #5: London's link 1819 at 42.9395,-81.2745).
    /// </summary>
    private static JunctionPlan StubT(double kink, double after = 0)
    {
        var centre = new Vec2(2600000, 1200000);
        var jp = new JunctionPlan { Node = 1, Centre = centre, Lights = false, SlabGuards = true };
        var side = new RoadSide(SidewalkDm: 20, KerbCm: 12);
        var street = new RoadAttributes(LanesForward: 2, LanesBackward: 2, WidthCm: 1400, Left: side, Right: side);
        var k = kink * Math.PI / 180;
        var stub = centre + Vec2.FromHeading(k) * 2;
        var axes = new[]
        {
            new ArmAxis([centre, stub, stub + Vec2.FromHeading(after * Math.PI / 180) * 200]),
            ArmAxis.Straight(centre, Math.PI / 2 * 3),
            ArmAxis.Straight(centre, Math.PI),
        };
        var headings = new[] { k, Math.PI / 2 * 3, Math.PI };
        for (int i = 0; i < 3; i++)
        {
            var normal = Section.Normal(street, 14f, junctionAtEnd: true);
            var moves = i == 1 ? SignalMoves.Left | SignalMoves.Right : SignalMoves.Through | (i == 0 ? SignalMoves.Right : SignalMoves.Left);
            var wants = new ArmWants(false, moves, SignalMoves.None, [], null, [], false, false);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var arm = new ArmPlan { Arm = i, LinkId = i, Heading = headings[i], Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Axis = axes[i] };
            if (i == 0) { arm.Toward[SignalMoves.Through] = 2; arm.Toward[SignalMoves.Right] = 1; }
            if (i == 2) { arm.Toward[SignalMoves.Through] = 0; arm.Toward[SignalMoves.Left] = 1; }
            if (i == 1) { arm.Toward[SignalMoves.Left] = 2; arm.Toward[SignalMoves.Right] = 0; }
            jp.Arms.Add(arm);
        }
        return jp;
    }

    /// <summary>
    /// #5: whether a connector turns was told from the arms' first metre. Over the 2 m stub the through lanes counted as a
    /// turn, and at the real mouths their lines meet a degree or two apart, far out: that "turn" pushed two mouths out to
    /// 27-29 m (959 m² where the straight T paves 464). It no longer turns there, so it sets no mouth.
    /// </summary>
    [Theory]
    [InlineData(35, -2.5)]
    [InlineData(-35, 2.5)]
    [InlineData(35, -4)]
    public void A_bend_through_a_kinked_stub_sets_no_mouth(double kink, double after)
    {
        var straight = CorePlanner.Plan(StubT(0));
        var core = CorePlanner.Plan(StubT(kink, after));
        string Show() => $"{core.Area:0} m² (straight {straight.Area:0}), mouths {string.Join(" ", core.Mouths.Select(m => $"{m.Arm}:{m.Station:0.0}"))}";
        Assert.All(core.Mouths, m => Assert.True(m.Station < 17, Show()));
        Assert.True(core.Area < straight.Area * 1.1, Show());
    }

    /// <summary>
    /// A drive meeting a street arm (north) and leaving as the two legs of one narrow loop, 7 degrees apart (#3201: London's
    /// 42.981909,-81.244805). <paramref name="partners"/>: the legs know each other as one loop; else they stand for any two arms
    /// leaving together (a slip road beside its street).
    /// </summary>
    private static JunctionPlan Loop(bool guards, bool partners, double apart = 7, bool round = false, bool lane = false, bool ramp = false)
    {
        var centre = new Vec2(2600000, 1200000);
        var jp = new JunctionPlan { Node = 1, Centre = centre, Lights = false, SlabGuards = guards };
        var drive = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 660);
        var headings = new[] { Math.PI / 2, Math.PI * 1.5 - apart / 2 * Math.PI / 180, Math.PI * 1.5 + apart / 2 * Math.PI / 180 };
        for (int i = 0; i < 3; i++)
        {
            var normal = Section.Normal(drive, 6.6f, junctionAtEnd: true);
            var moves = i == 0 ? SignalMoves.Through | SignalMoves.Left : SignalMoves.Through | (round ? (i == 1 ? SignalMoves.Left : SignalMoves.Right) : SignalMoves.None);
            var wants = new ArmWants(false, moves, SignalMoves.None, [], null, [], false, false);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var arm = new ArmPlan { Arm = i, LinkId = i, Heading = headings[i], Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Axis = ArmAxis.Straight(centre, headings[i]), Lane = lane && i == 2, Ramp = ramp && i == 2 };
            if (i == 0) { arm.Toward[SignalMoves.Through] = 1; arm.Toward[SignalMoves.Left] = 2; }
            else arm.Toward[SignalMoves.Through] = 0;
            // (a turn from one leg into the other: round the loop and back)
            if (round && i == 1) arm.Toward[SignalMoves.Left] = 2;
            if (round && i == 2) arm.Toward[SignalMoves.Right] = 1;
            if (partners && i > 0) arm.LoopPartner = 3 - i;
            jp.Arms.Add(arm);
        }
        return jp;
    }

    /// <summary>
    /// #3201: the gore between a loop's two legs pushed their mouths out to its nose (40 m), the street arm after them, and the
    /// core paved between the legs. Between a loop's legs, where the profile guards against slabs, it no longer does; any other
    /// gore (the same arms not known as one loop) and a Swiss junction (no guards) keep their nose.
    /// </summary>
    [Fact]
    public void The_gore_between_a_loops_two_legs_pushes_no_mouth_out()
    {
        var nose = CorePlanner.Plan(Loop(guards: true, partners: false));
        var swiss = CorePlanner.Plan(Loop(guards: false, partners: true));
        var loop = CorePlanner.Plan(Loop(guards: true, partners: true));
        static double Legs(JunctionCore c) => c.Mouths.Where(m => m.Arm > 0).Max(m => m.Station);
        string Show() => $"loop {loop.Area:0} m², legs to {Legs(loop):0.0} m; any gore {nose.Area:0} m², legs to {Legs(nose):0.0} m; Swiss {swiss.Area:0} m²";
        Assert.True(Legs(nose) > 25, Show());
        Assert.Equal(nose.Area, swiss.Area, 1);
        Assert.True(Legs(loop) < Legs(nose) / 2, Show());
        Assert.True(loop.Area < nose.Area * 0.6, Show());
    }

    /// <summary>
    /// #3201: a loop whose legs leave 42 degrees apart (no gore) with a turn laid from one leg into the other, round the loop and
    /// back to the junction (London's 42.960170,-81.287898: its arc pushed both mouths out to 23 m). Between a loop's legs, where
    /// the profile guards against slabs, no such turn is laid; between any other two arms it stays.
    /// </summary>
    [Fact]
    public void No_turn_is_laid_from_one_leg_of_a_loop_into_the_other()
    {
        var any = CorePlanner.Plan(Loop(guards: true, partners: false, apart: 42, round: true));
        var loop = CorePlanner.Plan(Loop(guards: true, partners: true, apart: 42, round: true));
        static bool Round(JunctionCore c) => c.Connectors.Any(x => x.FromArm > 0 && x.ToArm > 0);
        static double Legs(JunctionCore c) => c.Mouths.Where(m => m.Arm > 0).Max(m => m.Station);
        string Show() => $"loop {loop.Area:0} m², legs to {Legs(loop):0.0} m; any {any.Area:0} m², legs to {Legs(any):0.0} m";
        Assert.True(Round(any), Show());
        Assert.False(Round(loop), Show());
        Assert.True(Legs(loop) < Legs(any), Show());
    }

    /// <summary>
    /// #3241: a service lane leaving beside an arterial, a few degrees off it (London's Wharncliffe Rd S x Southdale Rd: one into
    /// each corner lot). The gore between them pushed both mouths out to <c>MostMouth</c>, every other arm's after them, and the
    /// crosswalks with them. Beside a service lane, where the profile guards against slabs, it pushes no mouth out; a Swiss
    /// junction keeps it.
    /// </summary>
    [Fact]
    public void The_gore_beside_a_service_lane_pushes_no_mouth_out()
    {
        var nose = CorePlanner.Plan(Loop(guards: true, partners: false));
        var swiss = CorePlanner.Plan(Loop(guards: false, partners: false, lane: true));
        var lane = CorePlanner.Plan(Loop(guards: true, partners: false, lane: true));
        static double Out(JunctionCore c) => c.Mouths.Where(m => m.Arm > 0).Max(m => m.Station);
        string Show() => $"lane {lane.Area:0} m², mouths to {Out(lane):0.0} m; any gore {nose.Area:0} m², to {Out(nose):0.0} m; Swiss {swiss.Area:0} m²";
        Assert.True(Out(nose) > 25, Show());
        Assert.Equal(nose.Area, swiss.Area, 1);
        Assert.True(Out(lane) < Out(nose) / 2, Show());
        Assert.True(lane.Area < nose.Area * 0.6, Show());
    }

    /// <summary>
    /// #3330: a one-lane motorway ramp leaving its road at a node, the two nearly parallel (Highway 401 in London). The gore
    /// between them pushed both mouths out to the nose; the ramp planner paints that gore past the core. Where the profile guards
    /// against slabs it pushes no mouth out; the Swiss core is unchanged.
    /// </summary>
    [Fact]
    public void The_gore_beside_a_ramp_pushes_no_mouth_out()
    {
        var nose = CorePlanner.Plan(Loop(guards: true, partners: false));
        var swiss = CorePlanner.Plan(Loop(guards: false, partners: false, ramp: true));
        var ramp = CorePlanner.Plan(Loop(guards: true, partners: false, ramp: true));
        static double Out(JunctionCore c) => c.Mouths.Where(m => m.Arm > 0).Max(m => m.Station);
        string Show() => $"ramp {ramp.Area:0} m², mouths to {Out(ramp):0.0} m; any gore {nose.Area:0} m², to {Out(nose):0.0} m; Swiss {swiss.Area:0} m²";
        Assert.True(Out(nose) > 25, Show());
        Assert.Equal(nose.Area, swiss.Area, 1);
        Assert.True(Out(ramp) < Out(nose) / 2, Show());
        Assert.True(ramp.Area < nose.Area * 0.6, Show());
    }

    /// <summary>
    /// #3241: a divided road's two carriageways the merge left apart leave the junction side by side (Meadowgate Blvd). Their
    /// kerbs never meet, and the gore between them pushed both mouths out to <c>MostMouth</c>. Between twins, where the profile
    /// guards against slabs, it pushes no mouth out.
    /// </summary>
    [Fact]
    public void The_gore_between_a_divided_roads_two_carriageways_pushes_no_mouth_out()
    {
        static JunctionPlan Twins(bool twins)
        {
            var jp = Loop(guards: true, partners: false, apart: 2);
            if (twins) (jp.Arms[1].Twin, jp.Arms[2].Twin) = (2, 1);
            return jp;
        }
        var nose = CorePlanner.Plan(Twins(false));
        var twin = CorePlanner.Plan(Twins(true));
        static double Halves(JunctionCore c) => c.Mouths.Where(m => m.Arm > 0).Max(m => m.Station);
        string Show() => $"twins {twin.Area:0} m², halves to {Halves(twin):0.0} m; any gore {nose.Area:0} m², halves to {Halves(nose):0.0} m";
        Assert.True(Halves(nose) > 25, Show());
        Assert.True(Halves(twin) < Halves(nose) / 2, Show());
        Assert.True(twin.Area < nose.Area * 0.6, Show());
    }
}
