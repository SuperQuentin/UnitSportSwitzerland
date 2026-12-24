using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The test world's airport read as a real one (#2580): what is mapped, what is inferred, and that it all joins up.</summary>
public class FixtureAirportSiteTests
{
    private static readonly CoursePlace Place = CoursePlace.Flat(2600000, 1200000);

    [Fact]
    public void It_is_a_whole_small_airport()
    {
        var site = FixtureAirport.Site(Place);
        var rw = Assert.Single(site.Runways);
        Assert.Equal(("09", "27", 45.0), (rw.A.Designator, rw.B.Designator, rw.Width));
        Assert.InRange(rw.Length, 2699, 2701);
        Assert.Equal(11, site.Stands.Count);
        Assert.Equal(["1", "2", "3", "4", "5", "6"], site.Stands.Where(s => s.Kind == StandKind.Contact).Select(s => s.Ref));
        Assert.Equal(ApronUse.Cargo, site.Stands.Single(s => s.Ref == "C1").Use);
        Assert.Equal(ApronUse.Passenger, site.Stands.Single(s => s.Ref == "11").Use);
        Assert.All(site.Stands, s => Assert.Null(s.Excludes));
        Assert.Equal(["1", "2", "3", "4", "5", "6"], site.Gates.Where(g => g.Stand != null).Select(g => g.Stand!).Order());
        Assert.Contains(site.Gates, g => g.Stand == null);   // a bus gate for the remote stands
        Assert.Equal(["2", "3", "4", "5"], site.JetBridges.Select(b => b.Stand).Order());
        Assert.Single(site.Terminals);
        Assert.Single(site.Buildings, b => b.Role == BuildingRole.Tower);
        Assert.Single(site.Buildings, b => b.Role == BuildingRole.FireStation);
        var kerb = Assert.Single(site.Landside.Kerbs);
        Assert.Equal(Provenance.Mapped, kerb.Provenance);
        Assert.Single(site.Landside.CarParks);
        Assert.Single(site.Landside.Stops);
        // two exits have their holding position mapped, the middle one's is inferred
        var holds = site.Taxi.Nodes.Where(n => n.Kind == TaxiNodeKind.Hold).ToList();
        Assert.Equal(3, holds.Count);
        Assert.Equal(Provenance.Inferred, Assert.Single(holds, h => h.Ref == null).Provenance);
    }

    [Fact]
    public void Every_stand_reaches_every_runway_past_a_holding_position()
    {
        var site = FixtureAirport.Site(Place);
        var routes = new TaxiRoutes(site.Taxi);
        foreach (var s in site.Stands)
            foreach (var r in site.Runways)
            {
                var way = routes.ToRunway(s, r.Id);
                Assert.True(way != null, $"stand {s.Id} does not reach {r.Id}");
                Assert.Contains(way!, n => site.Taxi.Nodes[n] is { Kind: TaxiNodeKind.Hold } h && h.Runway == r.Id);
            }
    }

    [Fact]
    public void A_servers_networks_travel_in_one_file()
    {
        var a = FixtureAirport.Site(Place);
        var b = new AirportSite { Code = "AAAA" };
        byte[] pack = AirportSitePack.ToBytes([a, b]);
        Assert.Equal(pack, AirportSitePack.ToBytes([b, a]));
        var back = AirportSitePack.FromBytes(pack);
        Assert.Equal(["AAAA", a.Code], back.Select(s => s.Code));
        Assert.Equal(a.ToJson(), back[1].ToJson());
        // a later version's site is left out, the others kept
        var skipped = new List<string>();
        b.Version = AirportSite.CurrentVersion + 1;
        Assert.Equal(a.Code, Assert.Single(AirportSitePack.FromBytes(AirportSitePack.ToBytes([a, b]), skipped.Add)).Code);
        Assert.Single(skipped);
        Assert.Empty(AirportSitePack.FromBytes(AirportSitePack.ToBytes([])));
    }
}
