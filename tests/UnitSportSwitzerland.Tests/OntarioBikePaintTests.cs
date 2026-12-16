using UnitSport.Terrain.Format;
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

    [Fact]
    public void Ontario_conflict_zones_are_green()
    {
        int green = OntarioTiles().SelectMany(t => t.Paint).Count(p => p.Type == PaintType.BikeCrossing && p.Rgba == MarkingRules.ConflictGreen);
        Assert.True(green > 0, "no green conflict surface in the Ontario test region");
    }
}
