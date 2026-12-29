using UnitSport.Airports.Terminal;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Which leaves are read again for an airport's open car parks (#3266).</summary>
[Collection(FixtureWorld.Collection)] // shares TerminalGround with TerminalPlaceTests
public class OpenParkLeavesTests
{
    /// <summary>
    /// Zurich's P1 lay in a leaf that was read before the first terminal stood, 500 m from it: it was never read again and stayed
    /// bare. A far car park's leaves change with the first terminal and the last, and with none between.
    /// </summary>
    [Fact]
    public void A_far_car_park_comes_with_the_first_terminal_and_goes_with_the_last()
    {
        var planned = PlannedTerminals.Airport("LSGG");
        var site = AirportSite.FromJson(planned.Site.ToJson());
        List<SitePoint> ring = [new(3000, 3000), new(3090, 3000), new(3090, 3050), new(3000, 3050)];
        site.Landside.CarParks.Add(new SiteCarPark { Id = "way/far", Area = new() { Outer = ring } });
        site.Landside.Lots.Add(new SiteParkLot { Park = "way/far", Cell = 2.5, Depth = 5, Rows = [new() { From = new(3010, 3010), Count = 5 }] });
        var far = CubeKey.FromEcef(site.Frame().ToEcef(3045, 0, -3025), 14);
        var places = TerminalPlace.Of(site).Select(p => (Place: p, planned.Terminals.FirstOrDefault(t => t.Place.Key == p.Key).Plan)).Where(p => p.Plan != null).Take(2).ToList();
        Assert.Equal(2, places.Count);
        var ((a, planA), (b, planB)) = (places[0], places[1]);
        TerminalGround.Clear();
        try
        {
            int times = TerminalGround.RoadsMoved.Times;
            TerminalGround.Add(a, planA!);
            Assert.Contains(far, TerminalGround.Leaves(a, 14));
            // (the traffic's roads and bays there too)
            Assert.True(TerminalGround.RoadsMoved.Times > times);
            Assert.Contains(far, TerminalGround.RoadsMoved.Leaves);
            TerminalGround.Add(b, planB!);
            Assert.DoesNotContain(far, TerminalGround.Leaves(b, 14));
            TerminalGround.Remove(a.Key);
            Assert.DoesNotContain(far, TerminalGround.Leaves(a, 14));
            TerminalGround.Remove(b.Key);
            Assert.Contains(far, TerminalGround.Leaves(b, 14));
        }
        finally { TerminalGround.Clear(); }
    }
}
