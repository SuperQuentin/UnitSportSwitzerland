using System.Diagnostics;
using System.Reflection;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Who lands gets to their belt and leaves with their bag (#3196).</summary>
[Collection(FixtureWorld.Collection)]
public class AirportBeltTests(ITestOutputHelper log)
{
    private const int Hour = 60 * CrowdFlight.Minute;
    private static readonly DateTime Day = new(2027, 7, 15, 2, 0, 0, DateTimeKind.Utc);

    private static List<TerminalPlan> Plans(string airport) => airport == "fixture"
        ? [.. TerminalPlace.Of(FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000))).Select(p => TerminalPlanner.Plan(p.Input, out _)).OfType<TerminalPlan>()]
        : [.. PlannedTerminals.Airport(airport).Terminals.Select(t => t.Plan).OfType<TerminalPlan>()];

    /// <summary>A building's places, and those of its second country's part.</summary>
    private static IEnumerable<CrowdPlaces> Parts(TerminalPlan plan)
    {
        var p = new CrowdPlaces(plan);
        yield return p;
        if (p.Other != null) yield return p.Other;
    }

    /// <summary>Where arrivals come from who may go to the belts: gates and cabins this side of the border, and beyond the booths.</summary>
    private static List<(string Name, CrowdSpot At)> Starts(CrowdPlaces p) =>
    [
        .. p.Gates.Where(g => g.Leaves && !g.ArrivesAbroad).Select(g => ($"gate {g.Gate.Ref}", g.Door)),
        .. p.Cabins.Where(c => c.Leaves && !c.ArrivesAbroad).Select(c => ($"cabin {c.Way.Name}", c.Front)),
        .. p.BoothsIn.Select((b, i) => ($"booth {i}", b.Out)),
    ];

    [Theory]
    [InlineData("LSGG", 2)]
    [InlineData("LSZH", 3)]
    [InlineData("CYXU", 1)]
    [InlineData("fixture", 1)]
    public void Every_belt_is_reached_from_every_gate_cabin_and_booth(string airport, int halls)
    {
        int with = 0;
        foreach (var p in Plans(airport).SelectMany(Parts).Where(p => p.Belts.Length > 0))
        {
            with++;
            var starts = Starts(p);
            Assert.NotEmpty(starts);
            // (where nobody walks back from: the customs and all behind)
            bool Beyond(int level, Vector2 at) => p.Walk.ZoneIn(level, at) is >= 0 and var z && p.Plan.Zones[z].Kind is ZoneKind.Customs or ZoneKind.ArrivalsHall;
            foreach (var b in p.Belts)
            {
                Assert.True(b.Spots.Length > 10, $"{p.Plan.Key} belt {b.Number}: {b.Spots.Length} places");
                foreach (var (name, from) in starts)
                {
                    var places = b.Spots.Concat(b.Behind).ToList();
                    var bad = places.Where(s => p.Way(b.FlowId, from, s) == null).ToList();
                    Assert.True(bad.Count == 0, $"{p.Plan.Key}: no way from {name} to {bad.Count} of the {places.Count} places at belt {b.Number}");
                    foreach (var s in places)
                    {
                        var way = p.Way(b.FlowId, from, s)!;
                        for (int i = 1; i < way.Count; i++)
                        {
                            if (way[i - 1].Ride != null || way[i - 1].Y != way[i].Y) continue;
                            int level = p.Plan.Levels.FindIndex(l => l.Y == way[i].Y), n = (int)(way[i].At.DistanceTo(way[i - 1].At) / 0.4f) + 1;
                            for (int k = 0; k <= n && level >= 0; k++)
                                Assert.False(Beyond(level, way[i - 1].At.Lerp(way[i].At, (float)k / n)), $"{p.Plan.Key}: from {name} to belt {b.Number} by way of the customs");
                        }
                    }
                    // and out again with it
                    Assert.True(p.Exits.Any(e => p.Way(e.Flow, b.Spots[0], e.In) != null), $"{p.Plan.Key}: no way out from belt {b.Number}");
                }
            }
        }
        log.WriteLine($"{airport}: {with} reclaim halls");
        Assert.True(with >= halls, $"{with} reclaim halls");
    }

    [Theory]
    [InlineData("LSGG", "gva")]
    [InlineData("LSZH", "zrh")]
    [InlineData("CYXU", "yxu")]
    public void Nobody_who_lands_leaves_without_their_bag(string icao, string iata)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport(iata)!;
        var fac = SiteFacilities.Of(PlannedTerminals.Airport(icao).Site, airport)!;
        library.SetSite(airport, fac.Zone, fac.Facilities);
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(Day), []))!;
        int claims = 0, without = 0;
        foreach (var plan in Plans(icao).Where(p => p.Of(AnchorKind.Belt).Any()))
        {
            var places = new CrowdPlaces(plan);
            var flights = book.Between(Day.AddHours(-CrowdPlan.HoursBefore), Day.AddHours(24 + CrowdPlan.HoursAfter)).Select(f => CrowdFlight.Of(f, plan, Day)).OfType<CrowdFlight>().ToList();
            var crowd = CrowdPlan.Of(places, flights, 0, 24 * Hour);
            (claims, without) = (claims + crowd.Claims, without + crowd.WithoutBag);
            var watch = Stopwatch.StartNew();
            long bytes = 0;
            foreach (var b in places.Belts.Where(b => b.Spots.Length > 0)) bytes += places.Walk.Into(b.Spots[0].Level, b.Spots[0].At).Step.Length;
            log.WriteLine($"{plan.Key}: {crowd.People.Count(p => p.Role == CrowdRole.Arrives)} land, {crowd.Claims} have a bag on a belt, {crowd.WithoutBag} leave without it; places {string.Join(" ", places.Belts.Select(b => $"{b.Spots.Length}+{b.Behind.Length}"))}; {places.Belts.Length} belts' flows {watch.Elapsed.TotalMilliseconds:F0} ms, {bytes / 1024} KB");
        }
        log.WriteLine($"{icao}: {without} of {claims} without their bag");
        Assert.True(claims > 20, $"{claims} bags");
        Assert.True(without == 0, $"{without} of {claims} leave without their bag");
    }
}
