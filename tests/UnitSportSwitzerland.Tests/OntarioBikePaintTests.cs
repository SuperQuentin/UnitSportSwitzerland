using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2323: Ontario's riders' paint has none of the Swiss red bike surfacing. Across a junction a crossride (no surface, white
/// elephant's feet, OTM Book 18 s. 4.4.2); where cars cross a bike lane outside it (an opening beside a right pocket, a bike box)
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

    private static List<RoadTile> OntarioTiles()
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
        var red = OntarioTiles().SelectMany(t => t.Paint).Count(p => p.Rgba == PaintEmitter.Red);
        Assert.Equal(0, red);
    }

    [Fact]
    public void Ontario_junction_crossings_are_crossrides_with_white_feet()
    {
        var paint = OntarioTiles().SelectMany(t => t.Paint).ToList();
        int feet = paint.Count(p => p is { Type: PaintType.WhiteDashed, Shape: PaintShape.Polyline }
            && p.Width == MarkingRules.CrossrideFoot && p.Dash == MarkingRules.CrossrideFoot && p.Rgba == PaintEmitter.White);
        Assert.True(feet >= 4, $"{feet} elephant's-feet edges");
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
