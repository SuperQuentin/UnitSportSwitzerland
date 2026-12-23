using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2441, the user's London playtest corrections: Ontario's bus lanes red, guides through a junction only between two lanes of one
/// turn, no broken yellow centre line, arrows only where a lane's use is unexpected. The test region built under each profile;
/// the Swiss row keeps every column as it was.
/// </summary>
public class OntarioMarkingsTests
{
    private static List<RoadTile> SwissTiles()
    {
        var build = TestRegionBuilds.Get(writeJunctions: true);
        Assert.Equal(0, build.Code);
        var tiles = new List<RoadTile>();
        foreach (string path in Directory.EnumerateFiles(build.Dir, "roads_*.road"))
        {
            using var fs = File.OpenRead(path);
            var tile = RoadCodec.Decode(fs);
            // the region's Ontario zone (#2482) is Ontario's, not Swiss
            if (!UnitSport.Tools.RoadGen.TestRegion.SignalTestRegion.IsOntarioTile(tile.Id.E, tile.Id.N)) tiles.Add(tile);
        }
        Assert.NotEmpty(tiles);
        return tiles;
    }

    [Fact]
    public void The_swiss_row_changes_nothing()
    {
        var s = MarkingRules.Swiss;
        Assert.Equal(0u, s.BusLaneRgba);
        Assert.False(s.TurnGuidesOnly);
        Assert.True(s.BikeJunctionMarks);
        Assert.False(s.SolidCentre);
        Assert.False(s.ArrowsWhereUnexpected);
        Assert.True(s.PaintsArrow(PaintArrow.Straight, leftmost: true, rightmost: true));
        Assert.True(s.PaintsGuide("through", SignalMoves.None));
    }

    [Fact]
    public void Ontario_arrows_only_where_a_lane_is_unexpected()
    {
        var o = MarkingRules.Ontario;
        Assert.False(o.PaintsArrow(PaintArrow.Straight, leftmost: false, rightmost: false));
        Assert.False(o.PaintsArrow(PaintArrow.Straight | PaintArrow.Right, leftmost: false, rightmost: true));
        Assert.False(o.PaintsArrow(PaintArrow.Straight | PaintArrow.Left, leftmost: true, rightmost: false));
        // an unusual share: through and right in a middle lane, through and left beside a left lane
        Assert.True(o.PaintsArrow(PaintArrow.Straight | PaintArrow.Right, leftmost: false, rightmost: false));
        Assert.True(o.PaintsArrow(PaintArrow.Straight | PaintArrow.Left, leftmost: false, rightmost: false));
        Assert.True(o.PaintsArrow(PaintArrow.Left, leftmost: true, rightmost: false));
        Assert.True(o.PaintsArrow(PaintArrow.Right, leftmost: false, rightmost: true));
        Assert.True(o.PaintsArrow(PaintArrow.Left | PaintArrow.Right, leftmost: true, rightmost: true));

        var swiss = SwissTiles().SelectMany(t => t.Paint).Where(p => p.Type == PaintType.Arrow).ToList();
        var ontario = OntarioBikePaintTests.OntarioTiles().SelectMany(t => t.Paint).Where(p => p.Type == PaintType.Arrow).ToList();
        Assert.Contains(swiss, p => p.Variant == (byte)PaintArrow.Straight);
        Assert.DoesNotContain(ontario, p => p.Variant == (byte)PaintArrow.Straight);
        Assert.True(ontario.Count < swiss.Count, $"Ontario {ontario.Count} arrows, Swiss {swiss.Count}");
        Assert.Contains(ontario, p => p.Variant == (byte)PaintArrow.Left);
    }

    [Fact]
    public void Ontario_guides_only_between_two_lanes_of_one_turn()
    {
        Assert.True(MarkingRules.Ontario.PaintsGuide("pair", SignalMoves.Left));
        Assert.True(MarkingRules.Ontario.PaintsGuide("pair", SignalMoves.Right));
        Assert.False(MarkingRules.Ontario.PaintsGuide("pair", SignalMoves.Through));
        foreach (string kind in (string[])["left", "left bike", "through", "edge", "centre"])
            Assert.False(MarkingRules.Ontario.PaintsGuide(kind, SignalMoves.Left));
    }

    [Fact]
    public void Ontario_centre_lines_are_never_broken()
    {
        var all = OntarioBikePaintTests.OntarioTiles().SelectMany(t => t.Paint).Where(p => p.Rgba == MarkingRules.CentreYellow).ToList();
        Assert.NotEmpty(all);
        // the one exception: a two-way left-turn lane's edges are broken on the lane's side (#2516, OTM Book 11 Fig. 34), 3 m and
        // 3 m, along a piece or approach that carries the lane; every other centre line stays solid
        static bool TurnLaneEdge(RoadPaint p) => p.Dash == 3f && p.Gap == 3f
            && p.Transition is { } t && t.Strips.Any(s => s.Kind == StripKind.TurnLane);
        Assert.Contains(all, TurnLaneEdge);   // ON-J34
        var paint = all.Where(p => !TurnLaneEdge(p)).ToList();
        Assert.All(paint, p => Assert.Equal(0f, p.Dash));
        Assert.DoesNotContain(paint, p => p.Type == PaintType.YellowDashed);
    }

    [Fact]
    public void Ontario_bus_lanes_are_red_and_swiss_ones_are_not()
    {
        Assert.Equal(MarkingRules.BusRed, MarkingRules.Ontario.BusLaneRgba);
        Assert.Equal(0f, MarkingRules.BusBand(0.6));
        Assert.Equal(3.0 - PaintEmitter.BusLineWidth - 0.2, MarkingRules.BusBand(3.0), 3);
        var swiss = SwissTiles().SelectMany(t => t.Paint).ToList();
        Assert.DoesNotContain(swiss, p => p.Type == PaintType.BusSurface);
        if (!swiss.Any(p => p.Type == PaintType.BusText)) return;   // a region without bus lanes has nothing to paint red
        var surfaces = OntarioBikePaintTests.OntarioTiles().SelectMany(t => t.Paint).Where(p => p.Type == PaintType.BusSurface).ToList();
        Assert.NotEmpty(surfaces);
        Assert.All(surfaces, p => Assert.Equal(MarkingRules.BusRed, p.Rgba));
    }
}
