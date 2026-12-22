using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The airport site's records, positions and file (#2580).</summary>
public class AirportSiteTests
{
    /// <summary>One record of every kind, every optional field used at least once.</summary>
    private static AirportSite Sample() => new()
    {
        Code = "CYXU", Iata = "YXU", Name = "London", Attribution = "© OpenStreetMap contributors", Origin = new(43.0356, -81.1539, 241.5),
        Boundary = new() { Outer = [new(-2000, -2000), new(2000, -2000), new(0, 2000)] },
        Runways =
        [
            new()
            {
                Id = "15/33", Ref = "15/33", Source = "way/1", InferredFields = [nameof(SiteRunway.Width)], Width = 45, CodeNumber = 4,
                Approach = RunwayApproach.Precision, Surface = SiteSurface.Paved,
                A = new() { Designator = "15", At = new(-700, 1100), Threshold = new(-650, 1020), Heading = 147.5, Ground = 1.2 },
                B = new() { Designator = "33", At = new(700, -1100), Threshold = new(700, -1100), Heading = 327.5 },
            },
        ],
        Taxi = new()
        {
            Nodes =
            [
                new() { At = new(0, 0), Kind = TaxiNodeKind.Runway, Runway = "15/33" },
                new() { At = new(90, 0), Kind = TaxiNodeKind.Hold, Runway = "15/33", Ref = "A1", Provenance = Provenance.Inferred },
                new() { At = new(300, 20), Kind = TaxiNodeKind.Stand, Stand = "1" },
            ],
            Edges =
            [
                new() { A = 0, B = 1, Ref = "A", Kind = TaxiEdgeKind.Taxiway, Code = AircraftCode.C, Width = 18, WidthInferred = true },
                new() { A = 1, B = 2, Kind = TaxiEdgeKind.LeadIn, Via = [new(200, 0), new(250.25, 4.5)], OneWay = true, Provenance = Provenance.Inferred },
            ],
        },
        Stands = [new() { Id = "1", Ref = "1", At = new(300, 20), Heading = 90, Size = AircraftCode.C, Kind = StandKind.Contact, Use = ApronUse.Passenger, Apron = "I", Terminal = "T", Node = 2, Ground = -0.4 }],
        Gates = [new() { Id = "1", Ref = "1", At = new(320, 20), Facing = 270, Terminal = "T", Stand = "1", Level = 1, Provenance = Provenance.Inferred }],
        JetBridges = [new() { Id = "b1", Root = new(320, 25), Line = [new(320, 25), new(306, 27)], Stand = "1", Gate = "1" }],
        Aprons = [new() { Id = "I", Ref = "I", Use = ApronUse.Passenger, Area = new() { Outer = [new(200, -50), new(320, -50), new(320, 80)] } }],
        Terminals =
        [
            new()
            {
                Id = "T", Name = "Terminal", Base = 0.1, Height = 9, Levels = 2, LevelsBelow = 1,
                Outline = new() { Outer = [new(320, -40), new(400, -40), new(400, 60), new(320, 60)], Holes = [[new(350, 0), new(350, 10), new(360, 10)]] },
                Pois = [new() { Id = "p", Tag = "shop=duty_free", Name = "Shop", At = new(340, 0), Levels = [0, 1] }],
            },
        ],
        Buildings = [new() { Id = "tw", Role = BuildingRole.Tower, Name = "Tower", Height = 30, Outline = new() { Outer = [new(1, 1), new(2, 1), new(2, 2)] } }],
        Landside = new()
        {
            Kerbs = [new() { Id = "k", Line = [new(410, -40), new(410, 60)], Terminal = "T", Layer = 1 }],
            CarParks = [new() { Id = "P1", Name = "P1", Capacity = 200, Levels = 3, Underground = true, Private = true }],
            Stops = [new() { Id = "s", Kind = LandsideStopKind.StationEntrance, Name = "Airport", At = new(420, 0) }],
        },
    };

    [Fact]
    public void Every_record_survives_the_file()
    {
        string json = Sample().ToJson();
        var back = AirportSite.FromJson(json);
        Assert.Equal(json, back.ToJson());
        // the text itself holds the values (equal text of two empty files would prove nothing)
        Assert.Equal(new SitePoint(250.25, 4.5), back.Taxi.Edges[1].Via[1]);
        Assert.Equal(Provenance.Inferred, back.Taxi.Nodes[1].Provenance);
        Assert.Equal(AircraftCode.C, back.Stands[0].Size);
        Assert.True(double.IsNaN(back.Runways[0].B.Ground));
        Assert.Single(back.Terminals[0].Outline.Holes);
        Assert.Equal([0, 1], back.Terminals[0].Pois[0].Levels);
        Assert.Equal(LandsideStopKind.StationEntrance, back.Landside.Stops[0].Kind);
        Assert.Equal(Sample().Origin, back.Origin);
    }

    [Fact]
    public void A_later_version_is_refused()
    {
        var site = Sample();
        site.Version = AirportSite.CurrentVersion + 1;
        Assert.Throws<InvalidDataException>(() => AirportSite.FromJson(site.ToJson()));
    }

    [Fact]
    public void Provenance_reaches_single_fields()
    {
        var rw = Sample().Runways[0];
        Assert.True(rw.IsInferred(nameof(SiteRunway.Width)));
        Assert.False(rw.IsInferred(nameof(SiteRunway.A)));
        Assert.True(Sample().Gates[0].IsInferred(nameof(SiteGate.At)));
    }

    [Theory]
    [InlineData(43.0356, -81.1539)]
    [InlineData(46.2381, 6.1089)]
    [InlineData(-33.9461, 151.1772)]
    public void Plan_points_go_to_the_Earth_and_back(double lat, double lon)
    {
        var site = new AirportSite { Origin = new(lat, lon, 300) };
        foreach (var p in new SitePoint[] { new(0, 0), new(2500, 0), new(-1800, 3100) })
        {
            var g = site.ToGeo(p, 5);
            Assert.Equal(305, g.H, 6);
            Assert.True(site.FromGeo(g.Lat, g.Lon).DistanceTo(p) < 0.001);
        }
        Assert.True(site.ToGeo(new(0, 100)).Lat > lat);
        Assert.True(site.ToGeo(new(100, 0)).Lon > lon);
        // a plane distance is the ground distance at the airport's height
        var a = site.ToGeo(new(-2000, 0)).ToEcef();
        var b = site.ToGeo(new(2000, 0)).ToEcef();
        double d = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) + (a.Z - b.Z) * (a.Z - b.Z));
        Assert.Equal(4000, d, 2);
    }

    [Fact]
    public void Sites_are_found_in_a_region_folder()
    {
        string dir = Directory.CreateTempSubdirectory("airport-sites").FullName;
        try
        {
            Sample().Save(dir);
            File.WriteAllText(Path.Combine(dir, "airports.json"), "{}");
            Assert.Equal("airport_site_CYXU.json", Path.GetFileName(Assert.Single(AirportSite.FilesIn(dir))));
        }
        finally { Directory.Delete(dir, true); }
    }
}
