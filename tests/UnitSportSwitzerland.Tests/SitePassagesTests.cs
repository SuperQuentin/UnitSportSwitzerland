using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A terminal leaves room to a street mapped through a corner of it (#2999).</summary>
public class SitePassagesTests
{
    private static readonly List<SitePoint> Hall = [new(0, 0), new(200, 0), new(200, 80), new(0, 80)];
    private static SitePassages.Street Lane(params SitePoint[] line) => new(line, 1.1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lane_through_a_corner_takes_the_corner(bool clockwise)
    {
        var hall = Hall.ToList();
        if (clockwise) hall.Reverse();
        // in two pieces, the first from a junction right behind the wall
        var left = SitePassages.Cut(hall, [Lane(new(10, 6), new(2, 14), new(-20, 36)), Lane(new(30, -14), new(11, 5))]);
        Assert.NotNull(left);
        double lost = 80 * 200 - Math.Abs(SiteGeometry.SignedArea(left));
        Assert.InRange(lost, 100, 250);
        Assert.Equal(clockwise, SiteGeometry.SignedArea(left) < 0);
        foreach (var p in LandsideRules.Every([new(30, -14), new(2, 14), new(-20, 36)], 0.5))
            Assert.True(!SiteGeometry.InRing(left, p) && SiteGeometry.NearestOnRing(left, p).Distance > 2.6);
        Assert.DoesNotContain(new SitePoint(0, 0), left);
        Assert.Contains(new SitePoint(200, 80), left);
    }

    [Fact]
    public void A_street_through_the_middle_or_beside_it_changes_nothing()
    {
        Assert.Null(SitePassages.Cut(Hall, [Lane(new(100, -20), new(100, 100))]));
        Assert.Null(SitePassages.Cut(Hall, [Lane(new(-20, -3), new(220, -3))]));
        // one that ends inside, a garage's
        Assert.Null(SitePassages.Cut(Hall, [Lane(new(100, -20), new(100, 40))]));
    }

    [Fact]
    public void A_lane_along_one_wall_takes_a_strip_no_more_than_a_corner()
    {
        // in and out of the same wall
        var left = SitePassages.Cut(Hall, [Lane(new(80, -10), new(95, 3), new(105, 3), new(120, -10))]);
        Assert.NotNull(left);
        Assert.InRange(80 * 200 - Math.Abs(SiteGeometry.SignedArea(left)), 60, 300);
        Assert.Equal(4, left.Count(Hall.Contains));
    }
}
