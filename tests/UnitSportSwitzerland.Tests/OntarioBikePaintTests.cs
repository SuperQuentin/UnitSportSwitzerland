using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2323: Ontario's riders' paint has none of the Swiss red bike surfacing. Across a junction nothing (#2441: no crossride either,
/// the user's London playtest); where cars cross a bike lane outside it (an opening beside a right pocket, a bike box)
/// green. The Swiss rows are as before, so a Swiss tile's bytes do not move.
/// </summary>
public class OntarioBikePaintTests
{
    [Fact]
    public void The_swiss_row_keeps_the_red_and_no_crossrides()
    {
        Assert.False(MarkingRules.Swiss.Crossrides);
        Assert.Equal(PaintEmitter.Red, MarkingRules.Swiss.BikeConflictRgba);
        Assert.True(MarkingRules.Ontario.Crossrides);
        Assert.Equal(MarkingRules.ConflictGreen, MarkingRules.Ontario.BikeConflictRgba);
        Assert.NotEqual(PaintEmitter.Red, MarkingRules.ConflictGreen);
    }

    internal static List<RoadTile> OntarioTiles()
    {
        var build = TestRegionBuilds.Ontario;
        Assert.Equal(0, build.Code);
        var tiles = new List<RoadTile>();
        foreach (string path in Directory.EnumerateFiles(build.Dir, "roads_*.road"))
        {
            using var fs = File.OpenRead(path);
            tiles.Add(RoadCodec.Decode(fs));
        }
        Assert.NotEmpty(tiles);
        return tiles;
    }

    [Fact]
    public void Ontario_test_region_paints_no_swiss_red()
    {
        // (#2441: a bus lane's red surface is Ontario's own, not the Swiss riders' red)
        var red = OntarioTiles().SelectMany(t => t.Paint).Count(p => p.Rgba == PaintEmitter.Red && p.Type != PaintType.BusSurface);
        Assert.Equal(0, red);
    }

    /// <summary>#2441: Ontario marks no riders' way through a junction (OTM Book 11 s. 3.9 p. 89), so no crossride's feet either.</summary>
    [Fact]
    public void Ontario_junction_crossings_are_not_marked()
    {
        var paint = OntarioTiles().SelectMany(t => t.Paint).ToList();
        int feet = paint.Count(p => p is { Type: PaintType.WhiteDashed, Shape: PaintShape.Polyline }
            && p.Width == MarkingRules.CrossrideFoot && p.Dash == MarkingRules.CrossrideFoot && p.Rgba == PaintEmitter.White);
        Assert.Equal(0, feet);
        // no riders' surface is left in any other colour than the conflict green
        Assert.All(paint.Where(p => p.Type == PaintType.BikeCrossing), p => Assert.Equal(MarkingRules.ConflictGreen, p.Rgba));
    }

    /// <summary>
    /// Where a right pocket opens beside a tagged bike lane (between it and the through lane) the cars cross it: green under Ontario's rules, red under the Swiss.
    /// (#2505: the Ontario test region has none any more: its riders' lanes were all the Swiss rule's, which Ontario does not add.)
    /// </summary>
    [Fact]
    public void Ontario_conflict_zones_are_green()
    {
        var town = new RoadSide(SidewalkDm: 20, KerbCm: 12);
        var at = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 850, Left: town,
            Right: town with { Bike = BikeKind.Lane, BikeDm = 15 });
        foreach (var (rules, rgba) in new[] { (MarkingRules.Ontario, MarkingRules.ConflictGreen), (MarkingRules.Swiss, PaintEmitter.Red) })
        {
            var normal = Section.Normal(at, 8.5f, junctionAtEnd: true);
            var wants = new ArmWants(false, SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, SignalMoves.None, [], null,
                [SignalMoves.Right], BikeBetween: true, LeftTurnBikeLane: false);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200 };
            a.Openings.Add(new Opening(MouthPlanner.RightPocketId, 30, 40));
            TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } }]);
            var paint = TransitionPaint.Of(a.Transition!, new StreetPaint(true, false, false, 3f, 6f, rules.IsSwiss ? null : rules), lights: false);
            Assert.Contains(paint.Lines, l => l.Type == PaintType.BikeCrossing && l.Rgba == rgba);
            Assert.DoesNotContain(paint.Lines, l => l.Type == PaintType.BikeCrossing && l.Rgba != rgba);
        }
    }
}
