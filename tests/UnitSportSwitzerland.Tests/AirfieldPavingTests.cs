using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ground an airport's network paves (#2580).</summary>
public class AirfieldPavingTests
{
    private static bool Paved(IEnumerable<AirfieldPaving.Shape> shapes, SitePoint p) =>
        shapes.Any(s => SiteGeometry.InRing(s.Rings[0], p) && !s.Rings.Skip(1).Any(h => SiteGeometry.InRing(h, p)));

    [Fact]
    public void The_runway_the_taxiways_and_the_stands_are_paved_and_the_grass_beside_is_not()
    {
        var site = FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
        var shapes = AirfieldPaving.Of(site).ToList();
        Assert.All(shapes, s => Assert.All(s.Rings, r => Assert.Equal(r[0], r[^1])));
        var rw = site.Runways[0];
        double len = rw.Length, ux = (rw.B.At.X - rw.A.At.X) / len, uy = (rw.B.At.Y - rw.A.At.Y) / len;
        SitePoint On(double along, double across) => new(rw.A.At.X + ux * along - uy * across, rw.A.At.Y + uy * along + ux * across);
        // 137 m along, clear of every exit
        foreach (double side in new[] { -1.0, 1.0 }) Assert.True(Paved(shapes, On(137, side * (rw.Width / 2 - 0.5))));
        Assert.True(!Paved(shapes, On(137, rw.Width / 2 + 0.5)) || !Paved(shapes, On(137, -rw.Width / 2 - 0.5)));
        Assert.False(Paved(shapes, On(-1, 0)));
        // the runway's own two ends lie on the paving's edge
        Assert.All(site.Taxi.Nodes.Where(n => n.At.DistanceTo(rw.A.At) > 0.1 && n.At.DistanceTo(rw.B.At) > 0.1), n => Assert.True(Paved(shapes, n.At)));
        Assert.All(site.Taxi.Edges.SelectMany(e => e.Via), p => Assert.True(Paved(shapes, p)));
    }

    [Fact]
    public void A_grass_field_paves_nothing()
    {
        var site = FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
        foreach (var r in site.Runways) r.Surface = SiteSurface.Grass;
        Assert.Empty(AirfieldPaving.Of(site));
    }
}
