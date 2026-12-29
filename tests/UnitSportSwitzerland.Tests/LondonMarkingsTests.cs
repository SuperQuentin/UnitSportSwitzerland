using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2505, the London trailer's stills against the user's playtest rules: no riders' lane or bike box nobody tagged at the lights,
/// turn arrows in OTM Book 11 Fig. 53's shape, one centre line up to a junction where the street has one. The test region built
/// under each profile; the Swiss rows keep everything as it was.
/// </summary>
public class LondonMarkingsTests
{
    private const SignalMoves All = SignalMoves.Left | SignalMoves.Through | SignalMoves.Right;
    private static readonly RoadSide Town = new(SidewalkDm: 20, KerbCm: 12);

    private static List<RoadTile> SwissTiles()
    {
        var build = TestRegionBuilds.Region;
        Assert.Equal(0, build.Code);
        var tiles = new List<RoadTile>();
        foreach (string path in Directory.EnumerateFiles(build.Dir, "roads_*.road"))
        {
            // (#2482) the region's Ontario zone is painted by Ontario's rules even in this build: the Swiss tiles only
            var en = Path.GetFileNameWithoutExtension(path).Split('_');
            if (UnitSport.Tools.RoadGen.TestRegion.SignalTestRegion.IsOntarioTile(int.Parse(en[1]), int.Parse(en[2]))) continue;
            using var fs = File.OpenRead(path);
            tiles.Add(RoadCodec.Decode(fs));
        }
        return tiles;
    }

    private static readonly int[] AddedBikeIds = [MouthPlanner.LeftBikeId, MouthPlanner.AddedBikeId, MouthPlanner.RightBikeId];

    [Fact]
    public void Ontario_lights_add_no_riders_lane_and_no_bike_box()
    {
        // the Swiss test region keeps its lanes added at the lights and its boxes: the rule is a profile's, not gone
        var swiss = SwissTiles();
        Assert.Contains(swiss.SelectMany(t => t.Transitions).SelectMany(t => t.Strips), s => AddedBikeIds.Contains(s.Id));

        var ontario = OntarioBikePaintTests.OntarioTiles();
        Assert.DoesNotContain(ontario.SelectMany(t => t.Transitions).SelectMany(t => t.Strips), s => AddedBikeIds.Contains(s.Id));
        // a bike box is filled green under Ontario's rules (#2323), one stroke the box's depth long across its lanes: none
        static double Length(RoadPaint p) => Math.Sqrt(Math.Pow(p.Vertices[3] - p.Vertices[0], 2) + Math.Pow(p.Vertices[5] - p.Vertices[2], 2));
        Assert.DoesNotContain(ontario.SelectMany(t => t.Paint), p => p is { Type: PaintType.BikeCrossing, Shape: PaintShape.Polyline }
            && p.Vertices.Length == 6 && p.Width > 1.5f && Length(p) is > 3.4 and < 4.0);
        Assert.False(RulesProfile.Ontario.BikesByRule);
        Assert.True(RulesProfile.Switzerland.BikesByRule);
    }

    [Fact]
    public void An_ontario_turn_arrow_is_redrawn_in_the_otm_shape_and_a_swiss_one_is_not()
    {
        // a left arrow drawn by the emitter, tail at (10, 20), heading north-east (tile X east, Z south), climbing 0.3 m
        double fx = Math.Sqrt(0.5), fz = -Math.Sqrt(0.5);
        var ssv = PaintEmitter.Arrow(10, 400, 20, fx, fz, PaintArrow.Left, 400.3);
        var otm = PaintEmitter.OtmArrow(ssv);
        Assert.NotNull(otm);
        Assert.Equal(PaintType.Arrow, otm!.Type);
        Assert.Equal((byte)PaintArrow.Left, otm.Variant);
        Assert.NotEqual(ssv.Vertices.Length, otm.Vertices.Length);
        // in the arrow's own frame: (forward, left) from the tail
        var local = new List<(double F, double L, double Y)>();
        for (int i = 0; i + 2 < otm.Vertices.Length; i += 3)
        {
            double dx = otm.Vertices[i] - 10, dz = otm.Vertices[i + 2] - 20;
            local.Add((dx * fx + dz * fz, dx * fz - dz * fx, otm.Vertices[i + 1]));
        }
        // Fig. 53's 5.98 m, its front where the SSV arrow's was (6.5 m from the tail), 1.35 m across, centred on the lane
        const double back = PaintEmitter.ArrowLength - 5.983;
        Assert.Equal(back, local.Min(p => p.F), 2);
        Assert.Equal(PaintEmitter.ArrowLength, local.Max(p => p.F), 2);
        Assert.Equal(1.352, local.Max(p => p.L) - local.Min(p => p.L), 2);
        Assert.Equal(0, (local.Max(p => p.L) + local.Min(p => p.L)) * 0.5, 2);
        // the head points square to the left: its tip, the leftmost point, lies level with the bend, not ahead of it
        var tip = local.MaxBy(p => p.L);
        Assert.Equal(back + 3.885, tip.F, 2);
        Assert.True(tip.L > 0.6);
        // the shaft starts on the right of the lane's middle (the head is the arrow's left part)
        Assert.All(local.Where(p => p.F < back + 0.01), p => Assert.True(p.L < 0));
        // the heights run as the emitter's: the tail's, rising toward the tip
        Assert.Equal(400 + 0.3 * back / PaintEmitter.ArrowLength, local.Where(p => p.F < back + 0.01).Average(p => p.Y), 3);
        Assert.Equal(400 + 0.3 * (back + 3.885) / PaintEmitter.ArrowLength, tip.Y, 3);
        // the triangles cover the outline: an area as the outline's
        Assert.Equal(0, otm.Indices.Length % 3);
        Assert.True(otm.Indices.Length / 3 == otm.Vertices.Length / 3 - 2);

        // a right arrow is its mirror
        var right = PaintEmitter.OtmArrow(PaintEmitter.Arrow(0, 0, 0, 0, -1, PaintArrow.Right, 0))!;
        // (heading north: the driver's right is east, +X) the head reaches 0.68 m right of the middle, the shaft 0.68 m left
        Assert.Equal(0.676, Enumerable.Range(0, right.Vertices.Length / 3).Max(i => right.Vertices[i * 3]), 2);
        Assert.Equal(-0.676, Enumerable.Range(0, right.Vertices.Length / 3).Min(i => right.Vertices[i * 3]), 2);
        // every paint that is no arrow is not touched
        Assert.Null(PaintEmitter.OtmArrow(PaintEmitter.BusText([0, 0, 0], [0, 0, -5])));

        // Finish: Ontario redraws it, the Swiss leave the list as it was
        var swissList = new List<RoadPaint> { ssv };
        MarkingRules.Swiss.Finish(swissList);
        Assert.Same(ssv, swissList[0]);
        var ontarioList = new List<RoadPaint> { ssv };
        MarkingRules.Ontario.Finish(ontarioList);
        Assert.Equal(otm.Vertices, ontarioList[0].Vertices);
        Assert.False(MarkingRules.Swiss.OtmArrows);
        Assert.True(MarkingRules.Ontario.OtmArrows);
    }

    [Fact]
    public void The_ontario_test_region_arrows_are_otm_shaped()
    {
        var arrows = OntarioBikePaintTests.OntarioTiles().SelectMany(t => t.Paint).Where(p => p.Type == PaintType.Arrow).ToList();
        Assert.Contains(arrows, p => p.Variant is (byte)PaintArrow.Left or (byte)PaintArrow.Right);
        // every one redrawn: none left in an SSV outline (Fig. 53's have 7, 21 and 27 corners; the SSV's 11, 11 and 15 or so)
        Assert.All(arrows, p => Assert.Equal(OtmArrowsTests.Corners((PaintArrow)p.Variant) * 3, p.Vertices.Length));
        var swiss = SwissTiles().SelectMany(t => t.Paint).Where(p => p.Type == PaintType.Arrow && p.Variant == (byte)PaintArrow.Left).ToList();
        Assert.NotEmpty(swiss);
        Assert.All(swiss, p => Assert.Equal(11 * 3, p.Vertices.Length));
    }

    /// <summary>A two-way town street, one lane each way, 7 m, with a left pocket (taper 30, storage 40), its transition painted.</summary>
    private static TransitionMarkings Painted(StreetPaint street)
    {
        var at = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town);
        var normal = Section.Normal(at, 7f, junctionAtEnd: true);
        var wants = new ArmWants(true, All, SignalMoves.None, [SignalMoves.Left], null, [], false, false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200 };
        a.Openings.Add(new Opening(MouthPlanner.LeftPocketId, 30, 40));
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = true, Arms = { a } }]);
        return TransitionPaint.Of(a.Transition!, street, lights: true);
    }

    /// <summary>
    /// (#2505) A lit approach whose lanes OSM already tags along the street (Highbury Ave N at Oxford St E) widens nothing: without the
    /// riders' lane the Swiss rule adds, it had no transition and so no arrows. <see cref="ArmWants.ArrowsAlong"/> keeps a flat one.
    /// </summary>
    [Fact]
    public void A_lit_approach_that_widens_nothing_keeps_a_flat_transition_for_its_arrows()
    {
        var at = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town);
        foreach (bool along in (ReadOnlySpan<bool>)[false, true])
        {
            var normal = Section.Normal(at, 7f, junctionAtEnd: true);
            var wants = new ArmWants(true, All, SignalMoves.None, [], [SignalMoves.Left], [], false, false, ArrowsAlong: along);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200 };
            Assert.Equal(SignalMoves.Left, mouth.CarLanes(StripWay.In).Single().Strip.Moves);
            TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = true, Arms = { a } }]);
            if (!along)
            {
                Assert.Null(a.Transition);
                continue;
            }
            var t = Assert.IsType<Transition>(a.Transition);
            Assert.Equal(TransitionPlanner.FlatArrowsLength, t.Length, 6);
            var paint = TransitionPaint.Of(t, new StreetPaint(true, false, false, 3f, 6f, MarkingRules.Ontario), lights: true);
            Assert.Equal(2, paint.Marks.Count(m => m.Arrow == PaintArrow.Left));
        }
    }

    [Fact]
    public void An_ontario_street_with_one_centre_line_keeps_one_up_to_its_junction()
    {
        // (OTM Book 11 Fig. 8 (b): a two-way low-speed urban street, one yellow line) the street's own line is one: so beside the pocket
        var one = Painted(new StreetPaint(true, SolidCentre: false, EdgeLines: false, 3f, 6f, MarkingRules.Ontario));
        var centre = one.Lines.Where(l => l.Rgba == MarkingRules.CentreYellow).ToList();
        Assert.NotEmpty(centre);
        Assert.All(centre, l => Assert.Equal(0f, l.Dash));
        Assert.Single(centre.Select(l => l.Offset).Distinct());

        // a street whose own line is solid (four lanes or more) keeps its double line
        var two = Painted(new StreetPaint(true, SolidCentre: true, EdgeLines: false, 3f, 6f, MarkingRules.Ontario));
        Assert.Equal(2, two.Lines.Where(l => l.Rgba == MarkingRules.CentreYellow).Select(l => Math.Round(l.Offset, 3)).Distinct().Count());

        // the Swiss: white, as before
        var swiss = Painted(new StreetPaint(true, SolidCentre: false, EdgeLines: false, 3f, 6f));
        Assert.DoesNotContain(swiss.Lines, l => l.Rgba == MarkingRules.CentreYellow);
    }

    /// <summary>An approach of one lane each way whose OSM turn:lanes mark its lane <paramref name="moves"/>, unlit, painted.</summary>
    private static TransitionMarkings Unlit(SignalMoves moves, MarkingRules rules, bool serviceAt, ushort widthCm = 700)
    {
        var at = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: widthCm, Left: Town, Right: Town);
        var normal = Section.Normal(at, widthCm / 100f, junctionAtEnd: true);
        var wants = new ArmWants(false, All, SignalMoves.None, [], [moves], [], false, false, FromData: true, ArrowsAlong: true);
        var mouth = MouthPlanner.Wanted(normal, wants);
        var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200 };
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } }]);
        return TransitionPaint.Of(Assert.IsType<Transition>(a.Transition), new StreetPaint(true, false, false, 3f, 6f, rules), lights: false,
            serviceAt: serviceAt);
    }

    /// <summary>
    /// #3263: a turn OSM's turn:lanes mark gets its arrow at an unlit junction too (Commissioners Rd E at Adare Cres); beside a
    /// service way only a turn-only lane (Adelaide St N's shared left, toward the lot, gets none). The Swiss rule is unchanged.
    /// </summary>
    [Fact]
    public void An_ontario_tagged_turn_gets_its_arrow_at_an_unlit_junction()
    {
        Assert.Equal(2, Unlit(SignalMoves.Left, MarkingRules.Ontario, serviceAt: false).Marks.Count(m => m.Arrow == PaintArrow.Left));
        Assert.Equal(2, Unlit(SignalMoves.Left, MarkingRules.Ontario, serviceAt: true).Marks.Count(m => m.Arrow == PaintArrow.Left));
        Assert.DoesNotContain(Unlit(SignalMoves.Left | SignalMoves.Through, MarkingRules.Ontario, serviceAt: true).Marks, m => m.Arrow != PaintArrow.None);
        Assert.DoesNotContain(Unlit(SignalMoves.Left, MarkingRules.Swiss, serviceAt: false).Marks, m => m.Arrow != PaintArrow.None);
    }

    /// <summary>
    /// #3272: a flat transition carries its arm's own piece's section, so it stays on that piece: a street that changes to a
    /// narrower piece before the next junction (London, a Major's 17 m on to a Road's 10 m) had it run on at 17 m up to that
    /// junction's 10 m mouth. A piece too short for an arrow gets none.
    /// </summary>
    [Fact]
    public void A_flat_transition_stays_on_its_arms_own_piece()
    {
        ArmPlan Planned(double own)
        {
            var at = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 700, Left: Town, Right: Town);
            var normal = Section.Normal(at, 7f, junctionAtEnd: true);
            var wants = new ArmWants(false, All, SignalMoves.None, [], [SignalMoves.Left], [], false, false, FromData: true, ArrowsAlong: true);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = own, TransitionRoom = 300 };
            TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } }]);
            return a;
        }
        Assert.Equal(14, Assert.IsType<Transition>(Planned(14).Transition).Length, 6);
        Assert.Equal(TransitionPlanner.FlatArrowsLength, Assert.IsType<Transition>(Planned(200).Transition).Length, 6);
        Assert.Null(Planned(TransitionPlanner.FlatLeast - 1).Transition);
    }

    /// <summary>#3263: an Ontario lane of 2.3 m (Pond Mills Rd's, its bike lanes taken out) keeps its arrows; under 2.2 m it has none.</summary>
    [Fact]
    public void An_ontario_arrow_is_painted_down_to_a_lane_of_2_2_m()
    {
        Assert.Equal(2, Unlit(SignalMoves.Left, MarkingRules.Ontario, serviceAt: false, widthCm: 460).Marks.Count(m => m.Arrow == PaintArrow.Left));
        Assert.DoesNotContain(Unlit(SignalMoves.Left, MarkingRules.Ontario, serviceAt: false, widthCm: 420).Marks, m => m.Arrow != PaintArrow.None);
    }
}
