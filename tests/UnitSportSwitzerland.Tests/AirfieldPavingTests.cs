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

    /// <summary>A 1 km taxiway 20 m wide along y = 0 (its edge at 10), aprons north of it, a 45 m runway far south.</summary>
    private static AirportSite Field(params (double X0, double Y0, double X1, double Y1)[] aprons)
    {
        var site = new AirportSite { Code = "TEST", Origin = new(43, -81, 0) };
        site.Runways.Add(new() { Id = "r", Ref = "09/27", Width = 45, Surface = SiteSurface.Paved, A = new() { At = new(0, -300) }, B = new() { At = new(1000, -300) } });
        site.Taxi.Nodes.Add(new() { At = new(0, 0) });
        site.Taxi.Nodes.Add(new() { At = new(1000, 0) });
        site.Taxi.Edges.Add(new() { A = 0, B = 1, Width = 20 });
        foreach (var (x0, y0, x1, y1) in aprons) site.Aprons.Add(new() { Area = Box(x0, y0, x1, y1) });
        return site;
    }

    private static SiteArea Box(double x0, double y0, double x1, double y1) => new() { Outer = [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)] };

    [Fact]
    public void A_strip_between_an_apron_and_the_taxiway_is_paved_and_an_island_stays_grass()
    {
        // 6 m from the taxiway's edge (a strip), 14 m from it (an island: the limit is half of 20 m)
        var site = Field((100, 16, 200, 80), (400, 24, 500, 80));
        Assert.Equal(10, AirfieldGaps.Limit(site));
        var shapes = AirfieldPaving.Of(site).ToList();
        Assert.All(shapes, s => Assert.All(s.Rings, r => Assert.Equal(r[0], r[^1])));
        for (double x = 101; x < 200; x += 7) foreach (double y in new[] { 10.02, 13, 15.98 }) Assert.True(Paved(shapes, new(x, y)), $"{x}, {y}");
        for (double x = 390; x < 510; x += 7) foreach (double y in new[] { 10.5, 17, 23.5 }) Assert.False(Paved(shapes, new(x, y)), $"{x}, {y}");
        // the strip ends with the apron, and the grass south of the taxiway is as it was
        Assert.False(Paved(shapes, new(98, 13)));
        Assert.False(Paved(shapes, new(202, 13)));
        Assert.False(Paved(shapes, new(150, -13)));
    }

    [Fact]
    public void A_gap_between_two_aprons_is_paved_and_one_with_something_mapped_in_it_is_not()
    {
        var site = Field((100, 30, 200, 80), (205, 30, 300, 80), (308, 30, 400, 80));
        site.Buildings.Add(new() { Outline = Box(302, 20, 306, 90) });
        // an apron round a mapped island 4 m wide, as OSM's hole
        var round = Box(500, 30, 600, 80);
        round.Holes.Add([new(550, 40), new(550, 70), new(554, 70), new(554, 40)]);
        site.Aprons.Add(new() { Area = round });
        var shapes = AirfieldPaving.Of(site).ToList();
        Assert.True(Paved(shapes, new(202.5, 55)));
        Assert.False(Paved(shapes, new(304, 55)));
        Assert.False(Paved(shapes, new(307, 55)));
        Assert.False(Paved(shapes, new(552, 55)));
        Assert.All(shapes, s => Assert.Equal(s.Gap, shapes.IndexOf(s) < shapes.Count(x => x.Gap)));
    }
}
