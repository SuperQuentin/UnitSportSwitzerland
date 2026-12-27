using System.IO.Compression;
using System.Reflection;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>
/// The parked aircraft beside the flights (#424): none is in the way of a stand with a jet bridge. Geneva's AN-124 was, on stand 19: no
/// flight ever came to the five bridges of Terminal 1.
/// </summary>
public class ParkedAircraftTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", name);

    private static AirportSite Geneva() => Real("LSGG");

    private static AirportSite Real(string icao)
    {
        using var gz = new GZipStream(File.OpenRead(Fixture($"airport_ground_{icao}.json.gz")), CompressionMode.Decompress);
        return UnitSport.Airports.Terminal.TerminalFit.Settle(AirportSite.FromJson(new StreamReader(gz).ReadToEnd()));
    }

    /// <summary>An aircraft parked on one of a site's stands, as <c>airports.json</c> has it.</summary>
    internal static AirportStand On(AirportSite site, SiteStand stand, StandUse use)
    {
        var (x, y) = AirportPlanner.Origin(stand.At.X, stand.At.Y, stand.Heading, AirportPlanner.SizeOf(use));
        var g = site.ToGeo(new SitePoint(x, y));
        var (e, n, _) = SwissGeodesy.FromWgs84(new Geodetic(g.Lat, g.Lon, g.H));
        return new AirportStand { Id = $"{site.Code}-{stand.Id}", Ref = stand.Ref, Use = use, E = e, N = n, Heading = stand.Heading + SwissGeodesy.GridConvergenceDeg(e, n) };
    }

    /// <summary>With the real data of both: the flights of the recorded week use all five, and the AN-124 is still at the airport.</summary>
    [Fact]
    public void Geneva_flies_to_the_bridges_of_Terminal_1_with_its_AN124_there()
    {
        var site = Geneva();
        var bridges = SiteBridges.Of(site);
        var all = AirportIndex.FromJson(File.ReadAllText(Fixture("airports_LSGG.json"))).Airports.Single().Stands;
        List<AirportStand> stay = [.. all.Where(s => s.Use != StandUse.Airliner), all.First(s => s.Use == StandUse.Airliner)];
        var heavy = stay.Single(s => s.Use == StandUse.Heavy);
        var parked = new ParkedAircraft(site, stay, bridges.ByStand.Keys.ToHashSet());

        var lib = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int free = SiteFacilities.Of(site, null)!.Usable.Count;
        long alone = clock.ElapsedMilliseconds;
        clock.Restart();
        var fac = SiteFacilities.Of(site, lib.Airports.Single(a => a.Icao == "LSGG"), parked, bridges)!;
        output.WriteLine($"{fac.Usable.Count} stands with the parked aircraft, {free} without; {clock.ElapsedMilliseconds} ms with, {alone} ms without");
        foreach (var m in parked.Moved.Values) output.WriteLine($"{m.Id} {m.Use} on {m.Ref}: {m.Place.LatDeg:F5} {m.Place.LonDeg:F5}, {m.TrueHeading:F1} deg");

        Assert.Empty(parked.Away);
        var to = Assert.Single(parked.Moved).Value;
        Assert.Equal((heavy.Id, StandUse.Heavy), (to.Id, to.Use));
        // the other parked aircraft stand clear of it
        foreach (var s in stay.Where(s => s.Id != heavy.Id))
            Assert.False(AirportPlanner.Overlap(to.E, to.N, to.Heading, AirportPlanner.An124, s.E, s.N, s.Heading, AirportPlanner.SizeOf(s.Use)), s.Id);

        var five = bridges.ByStand.Values.Where(b => b.Place.Terminal.Name == "Terminal 1").Select(b => b.Stand.Id).Order().ToList();
        Assert.Equal(5, five.Count);
        lib.SetSite(fac.Airport, fac.Zone, fac.Facilities);
        var book = lib.Book("LSGG", new FlightClock(FlightClockMode.Real, null, new DateOnly(2026, 12, 21), []))!;
        var week = book.Between(new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc));
        foreach (string id in five)
        {
            int n = week.Count(f => f.Stand == id && f.Direction == FlightDirection.Arrival);
            output.WriteLine($"stand {id}: {n} arrivals in the recorded week");
            Assert.True(n > 0, $"no flight comes to stand {id}");
        }
        // every peer the same
        var again = new ParkedAircraft(Geneva(), stay, bridges.ByStand.Keys.ToHashSet());
        Assert.Equal(fac.Usable.Order(), SiteFacilities.Of(site, null, again)!.Usable.Order());
        Assert.Equal((to.Ref, to.E, to.N), (again.Moved[heavy.Id].Ref, again.Moved[heavy.Id].E, again.Moved[heavy.Id].N));
    }

    /// <summary>Zurich's are on T46, W40 and D06 (docs/notes/world/airports.md): with them there, flights keep every stand with a bridge.</summary>
    [Fact]
    public void Zurich_keeps_its_bridges()
    {
        var site = Real("LSZH");
        AirportStand At(string stand, StandUse use) => On(site, site.Stands.First(s => s.Ref == stand), use);
        var bridges = SiteBridges.Of(site);
        var parked = new ParkedAircraft(site, [At("T46", StandUse.Heavy), At("W40", StandUse.Military), At("D06", StandUse.Airliner)], bridges.ByStand.Keys.ToHashSet());
        var with = SiteFacilities.Of(site, null, parked, bridges)!.Usable;
        var free = SiteFacilities.Of(site, null)!.Usable;
        foreach (var m in parked.Moved.Values) output.WriteLine($"{m.Id} goes to {m.Ref}");
        output.WriteLine($"{with.Count} stands with the parked aircraft, {free.Count} without; away: {string.Join(' ', parked.Away.Select(s => s.Id))}");
        Assert.Subset(with.ToHashSet(), bridges.ByStand.Keys.Where(free.Contains).ToHashSet());
    }

    /// <summary>
    /// At the small test airport an AN-124 on a stand with a bridge goes to the cargo stands; with one more on every place it finds, it
    /// ends up with none and stays away. The bridges have their stands all along.
    /// </summary>
    [Fact]
    public void One_that_fits_nowhere_else_stays_away()
    {
        var site = FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
        var bridges = SiteBridges.Of(site).ByStand;
        var ours = On(site, bridges.Values.First().Stand, StandUse.Heavy);
        List<AirportStand> stay = [ours];
        while (true)
        {
            var parked = new ParkedAircraft(site, stay, bridges.Keys.ToHashSet());
            var fac = SiteFacilities.Of(site, null, parked)!;
            Assert.Superset(bridges.Keys.ToHashSet(), fac.Usable.ToHashSet());
            if (parked.Away.Count > 0)
            {
                Assert.Equal(ours, Assert.Single(parked.Away));
                Assert.Empty(parked.Moved);
                Assert.True(stay.Count > 1, "it had no place even alone");
                return;
            }
            var to = Assert.Single(parked.Moved).Value;
            output.WriteLine($"{to.Id} goes to {to.Ref}");
            Assert.True(stay.Count < 6, "always another place");
            stay.Add(On(site, site.Stands.Single(s => s.Ref == to.Ref), StandUse.Heavy));
        }
    }
}
