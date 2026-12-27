using System.Linq;
using UnitSport.Trailer;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The real-terrain check of the films (src/Trailer/FilmCoverage.cs, linked in, #882).</summary>
public class FilmCoverageTests
{
    [Fact]
    public void Tiles_near_a_point_are_those_whose_square_comes_within_the_radius()
    {
        // the middle of tile 2600-1200: 5 km reaches 5 tiles out on each side, not the far corners
        var tiles = FilmCoverage.TilesNear(2_600_500, 1_200_500, 5000).ToHashSet();
        Assert.Contains((2600, 1200), tiles);
        Assert.Contains((2595, 1200), tiles);
        Assert.Contains((2605, 1200), tiles);
        Assert.DoesNotContain((2606, 1200), tiles);
        Assert.DoesNotContain((2595, 1195), tiles);   // its nearest corner is 6.4 km away
        Assert.Contains((2597, 1197), tiles);         // 2.5 km, 2.5 km: 3.5 km
        Assert.Equal(101, tiles.Count);
    }

    [Fact]
    public void A_high_eye_needs_eight_kilometres_and_a_low_one_or_an_actor_five()
    {
        var high = new FilmCoverage.Need(2_600_500, 1_200_500, 3100, Eye: true);
        var low = high with { Alt = 1500 };
        var actorHigh = high with { Eye = false };
        Assert.Equal(FilmCoverage.HighRadius, FilmCoverage.RadiusFor(high));
        Assert.Equal(FilmCoverage.Radius, FilmCoverage.RadiusFor(low));
        Assert.Equal(FilmCoverage.Radius, FilmCoverage.RadiusFor(actorHigh));
    }

    [Fact]
    public void Missing_lists_each_tile_once_sorted_as_the_tiles_file_wants()
    {
        // only tile 2600-1200 and its east neighbour are real
        var points = new[]
        {
            new FilmCoverage.Need(2_600_500, 1_200_500, double.NaN, Eye: true),
            new FilmCoverage.Need(2_600_600, 1_200_500, double.NaN, Eye: false),
        };
        var missing = FilmCoverage.Missing(points, (e, n) => (e, n) is (2600, 1200) or (2601, 1200));
        Assert.DoesNotContain((2600, 1200), missing);
        Assert.Contains((2599, 1200), missing);
        Assert.Equal(missing.Distinct().Count(), missing.Count);
        Assert.Equal(missing.OrderBy(t => t.E).ThenBy(t => t.N).ToList(), missing);
        Assert.StartsWith("2595-1198\n", FilmCoverage.TilesFile(missing));
    }

    [Fact]
    public void Tiles_are_every_tile_round_the_points_once_and_the_missing_ones_among_them()
    {
        var points = new[]
        {
            new FilmCoverage.Need(2_600_500, 1_200_500, double.NaN, Eye: true),
            new FilmCoverage.Need(2_600_600, 1_200_500, double.NaN, Eye: false),
        };
        var all = FilmCoverage.Tiles(points);
        Assert.Equal(FilmCoverage.TilesNear(2_600_500, 1_200_500, FilmCoverage.Radius).Union(
            FilmCoverage.TilesNear(2_600_600, 1_200_500, FilmCoverage.Radius)).Count(), all.Count);
        var missing = FilmCoverage.Missing(points, (e, n) => (e, n) is (2600, 1200));
        Assert.Equal(all.Count - 1, missing.Count);
        Assert.All(missing, t => Assert.Contains(t, all));
    }

    [Fact]
    public void A_tile_abroad_is_allowed_and_counted_not_missing()
    {
        // a point by the border: tiles west of 2600 are "abroad" (no Swiss survey), none is built
        var points = new[] { new FilmCoverage.Need(2_600_500, 1_200_500, double.NaN, Eye: true) };
        var missing = FilmCoverage.Missing(points, (_, _) => false, (e, _) => e >= 2600, out var abroad);
        Assert.All(missing, t => Assert.True(t.E >= 2600));
        Assert.All(abroad, t => Assert.True(t.E < 2600));
        Assert.Contains((2599, 1200), abroad);
        Assert.Contains((2600, 1200), missing);
        // without the country map every unbuilt tile is missing, as before
        Assert.Equal(missing.Count + abroad.Count, FilmCoverage.Missing(points, (_, _) => false).Count);
    }

    /// <summary>Under --frame earth (#1514): the leaves round a need cover its disc, each once, and only those.</summary>
    [Fact]
    public void Leaves_near_a_need_cover_its_disc()
    {
        var need = new FilmCoverage.Need(2_500_500, 1_118_500, double.NaN, Eye: true);
        var leaves = FilmCoverage.LeavesNear(need, 5000).ToList();
        Assert.Equal(leaves.Count, leaves.Distinct().Count());
        var at = Terrain.Format.SwissGeodesy.ToEcef(need.E, need.N, 500);
        // every leaf whose centre is within 4.5 km is in, none whose centre is past 5.6 km
        var near = Terrain.Format.CubeKey.FromEcef(at, 14);
        foreach (var leaf in leaves)
        {
            var c = Terrain.Format.Ellipsoid.Wgs84.ToEcef(leaf.Centre with { H = 0 });
            Assert.True(c.DistanceTo(at) < 5600, $"{leaf} at {c.DistanceTo(at):F0} m");
        }
        Assert.Contains(near, leaves);
        Assert.InRange(leaves.Count, 200, 320); // pi 5 km² over ~0.37 km² leaves, and the rim's
        Assert.Empty(FilmCoverage.MissingLeaves(new[] { need }, _ => true));
        Assert.Equal(leaves.Count, FilmCoverage.MissingLeaves(new[] { need }, _ => false).Count);
    }

    /// <summary>
    /// A film abroad (#2294): London, Ontario's downtown in LV95 notation (as <c>Spot.Geo</c> makes it); its leaves
    /// within the region radius are real ground, a few km² of them, far fewer than the flat world's 5 km disc.
    /// </summary>
    [Fact]
    public void A_region_film_needs_its_leaves_within_the_region_radius_only()
    {
        var (e, n, _) = Terrain.Format.SwissGeodesy.FromWgs84(new Terrain.Format.Geodetic(42.9836, -81.2497, 0));
        var need = new FilmCoverage.Need(e, n, double.NaN, Eye: true);
        var at = Terrain.Format.SwissGeodesy.ToEcef(e, n, 0);
        var g = Terrain.Format.Ellipsoid.Wgs84.ToGeodetic(at);
        Assert.InRange(g.LatDeg, 42.9835, 42.9837);
        Assert.InRange(g.LonDeg, -81.2498, -81.2496);
        var region = FilmCoverage.MissingLeaves(new[] { need }, _ => false, radius: FilmCoverage.RegionRadius);
        var whole = FilmCoverage.MissingLeaves(new[] { need }, _ => false);
        Assert.InRange(region.Count, 12, 40); // pi 1.5 km² over leaves of ~0.4 km², and the rim's
        Assert.True(whole.Count > 4 * region.Count);
        Assert.All(region, leaf => Assert.True(
            Terrain.Format.Ellipsoid.Wgs84.ToEcef(leaf.Centre with { H = 0 }).DistanceTo(at) < 2200, leaf.ToString()));
    }
}
