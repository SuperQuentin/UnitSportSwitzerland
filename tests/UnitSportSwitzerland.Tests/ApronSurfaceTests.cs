using UnitSport.Airports.Airfield;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What an airport's ground is made of and where it is worn (#3366).</summary>
public class ApronSurfaceTests
{
    private static List<SitePoint> Box(double x0, double y0, double x1, double y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    private static AirportSite Site()
    {
        var s = new AirportSite();
        s.Aprons.Add(new() { Id = "main", Area = new() { Outer = Box(0, 0, 300, 120) } });
        s.Aprons.Add(new() { Id = "light", Area = new() { Outer = Box(500, 0, 560, 60) } });
        s.Aprons.Add(new() { Id = "over", Area = new() { Outer = Box(250, 0, 350, 100) } });
        s.Stands.Add(new() { Id = "1", Apron = "main", At = new(50, 60), Heading = 20, Size = AircraftCode.C, Use = ApronUse.Passenger });
        s.Stands.Add(new() { Id = "2", Apron = "main", At = new(100, 60), Heading = 200, Size = AircraftCode.E, Use = ApronUse.Passenger });
        s.Stands.Add(new() { Id = "3", Apron = "main", At = new(150, 60), Heading = 290, Size = AircraftCode.C, Use = ApronUse.Cargo });
        s.Stands.Add(new() { Id = "4", Apron = "light", At = new(530, 30), Heading = 0, Size = AircraftCode.A, Use = ApronUse.General });
        s.Stands.Add(new() { Id = "5", Apron = "over", At = new(330, 50), Heading = 0, Size = AircraftCode.C, Use = ApronUse.Passenger });
        return s;
    }

    [Fact]
    public void Airliners_stand_on_concrete_along_their_stands_and_light_aircraft_do_not()
    {
        var fields = ApronSurface.Slabs(Site());
        Assert.Equal(2, fields.Count);
        Assert.Equal(20, fields[0].Axis, 6);
        Assert.Equal(0, Math.Min(fields[1].Axis, 90 - fields[1].Axis), 6);
        // the second is cut where the first already lies
        Assert.Contains(fields[1].Not, a => ReferenceEquals(a, fields[0].Area));
        Assert.DoesNotContain(fields[0].Not, a => ReferenceEquals(a, fields[1].Area));
    }

    [Fact]
    public void Inside_is_positive_within_an_area_and_negative_in_its_hole_and_outside()
    {
        var a = new SiteArea { Outer = Box(0, 0, 100, 100), Holes = [Box(40, 40, 60, 60)] };
        Assert.Equal(10, ApronSurface.Inside(a, new(10, 50)), 6);
        Assert.Equal(-10, ApronSurface.Inside(a, new(50, 50)), 6);
        Assert.Equal(-5, ApronSurface.Inside(a, new(-5, 50)), 6);
    }

    [Fact]
    public void Wear_lies_behind_the_nose_wheel_of_each_airliner_stand_and_on_no_grass_runway()
    {
        var s = Site();
        s.Runways.Add(new() { Id = "g", A = new() { At = new(0, 500), Threshold = new(0, 500) }, B = new() { At = new(2000, 500), Threshold = new(2000, 500) }, Width = 45, CodeNumber = 4, Surface = SiteSurface.Grass });
        s.Runways.Add(new() { Id = "p", A = new() { At = new(0, 800), Threshold = new(0, 800) }, B = new() { At = new(2500, 800), Threshold = new(2500, 800) }, Width = 45, CodeNumber = 4, Surface = SiteSurface.Paved });
        var wear = ApronSurface.Wear(s);
        Assert.Equal(4, wear.Count(w => w.Kind == WearKind.Stand));
        var one = wear.First(w => w.Kind == WearKind.Stand);
        Assert.True(SiteGeometry.Dot(one.Line[1] - one.Line[0], SitePoint.Dir(20)) < 0);
        var down = wear.Where(w => w.Kind == WearKind.Touchdown).ToList();
        Assert.Equal(2, down.Count);
        Assert.All(down, w => Assert.Equal(800, w.Line[0].Y, 6));
    }

    [Fact]
    public void Every_airliner_stand_before_a_building_is_lit_by_a_mast_or_from_the_roof()
    {
        var s = Site();
        // stand 1 looks along 20 degrees: a building 30 m before its nose; the others have open ground
        var u = SitePoint.Dir(20);
        var nose = new SitePoint(50, 60) + u * ApronMarkings.Aircraft(AircraftCode.C).Nose;
        var wall = nose + u * 30;
        s.Terminals.Add(new() { Id = "t", Height = 12, Outline = new() { Outer = Box(wall.X - 60, wall.Y, wall.X + 60, wall.Y + 40) } });
        var roof = Assert.Single(ApronFloods.Roofs(s, []));
        Assert.Equal(200, roof.Heading, 6);
        Assert.InRange(roof.At.DistanceTo(nose), 30, 34);
        Assert.True(SiteGeometry.Contains(s.Terminals[0].Outline, roof.At));
        // where wide-bodies stand the lamps are LEDs by now
        Assert.True(ApronFloods.Changed(s));
        s.Stands.RemoveAll(o => o.Size >= AircraftCode.E);
        Assert.False(ApronFloods.Changed(s));
        // a mast close by does
        Assert.Empty(ApronFloods.Roofs(s, [new(nose + u * 5, 200, 22)]));
    }
}
