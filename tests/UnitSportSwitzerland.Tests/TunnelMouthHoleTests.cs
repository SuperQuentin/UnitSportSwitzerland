using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using UnitSport.Tools.RoadGen.TestRegion;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The terrain quads a tunnel mouth opens (#2563): a straight band as wide as the bore. A mouth on a whole metre puts the band's two
/// ends on quad centres, where a line a few millimetres per metre off north lost half of its first row and half of its last.
/// </summary>
public class TunnelMouthHoleTests
{
    /// <summary>The runs of columns per row: every row of a mouth must hold the same ones.</summary>
    private static List<string> Rows(IEnumerable<int> cells) => cells.GroupBy(c => c / HoleFormat.QuadsPerSide).OrderBy(g => g.Key)
        .Select(g => string.Join(",", g.Select(c => c % HoleFormat.QuadsPerSide).Order())).ToList();

    [Fact]
    public void The_test_regions_motorway_mouths_are_straight_bands()
    {
        var cells = SignalTestRegion.Compiled().MouthHoles()[new TileId(2912, 1318)];
        foreach (var mouth in new[] { cells.Where(c => c / HoleFormat.QuadsPerSide < 800), cells.Where(c => c / HoleFormat.QuadsPerSide >= 800) })
        {
            var rows = Rows(mouth);
            Assert.Equal(3, rows.Count);
            Assert.Single(rows.Distinct());
            Assert.Equal(28, rows[0].Split(',').Length);   // two tubes, 14 quads each
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.0035)]
    [InlineData(-0.0035)]
    public void The_real_builds_carver_punches_a_straight_band_too(double lean)
    {
        var tile = new TileId(2600, 1200);
        var space = new Lv95RoadSpace([tile], new NoGround());
        var holes = new Dictionary<TileId, HashSet<int>>();
        var centre = new List<(double E, double N, double Z)> { (2600500, 1200400, 0), (2600500 + 100 * lean, 1200500, 0) };
        TunnelCarver.Carve(centre, 13, space, holes, [(2600500, 1200400)]);
        var rows = Rows(holes[tile]);
        Assert.Equal(3, rows.Count);
        Assert.Single(rows.Distinct());
        Assert.Equal(14, rows[0].Split(',').Length);
    }

    private sealed class NoGround : IGround
    {
        public double? Sample(double x, double y) => null;
    }
}
