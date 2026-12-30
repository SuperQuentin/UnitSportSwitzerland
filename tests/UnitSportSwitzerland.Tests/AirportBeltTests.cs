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
                    var places = b.Spots.Concat(b.Behind).Concat(b.Away).ToList();
                    // (before a small hall one takes a place there is a way to; of those there have to be enough)
                    var before = b.Away.Where(s => p.Walk.ZoneIn(s.Level, s.At) != b.Anchor.Zone).ToList();
                    places.RemoveAll(s => before.Contains(s) && p.Way(b.FlowId, from, s) == null);
                    Assert.True(before.Count(places.Contains) >= before.Count / 2, $"{p.Plan.Key}: from {name} a way to {before.Count(places.Contains)} of {before.Count} places before the hall of belt {b.Number}");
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

    /// <summary>The bags on a belt while a flight's come (#3210): how many at once, and whether two lie in one place.</summary>
    private (int Middle, int Crossed) Bags(CrowdPlaces places, List<CrowdFlight> flights, CrowdPlan crowd)
    {
        var fullest = new List<int>();
        var all = new List<int>();
        int crossed = 0, late = 0;
        foreach (var belt in places.Belts)
        {
            var bags = crowd.Props.Where(b => b.Belt == belt.Number).ToList();
            var its = flights.Where(f => f.Arrives && f.Belt > 0 && (f.Belt - 1) % places.Belts.Length + 1 == belt.Number && places.Serves(f) && f.FirstBag > 0 && f.LastBag < 24 * Hour).ToList();
            foreach (var f in its.Where(f => f.Seats >= 100))
            {
                int most = 0;
                for (int t = f.FirstBag; t <= f.LastBag + CrowdFlight.Minute; t += 10000)
                {
                    var now = new List<Vector2>();
                    foreach (var b in bags) { int h = 0; if (b.Track.At(t, ref h, out var c) && t > b.Track.From + 1800) now.Add(new Vector2(c.At.X, c.At.Z)); }
                    most = Math.Max(most, now.Count);
                    all.Add(now.Count);
                    for (int i = 0; i < now.Count; i++) for (int k = 0; k < i; k++) if (now[i].DistanceTo(now[k]) < 0.55f) crossed++;
                }
                fullest.Add(most);
            }
            foreach (var b in bags) if (its.Count > 0 && !its.Any(f => b.Track.From >= f.FirstBag - 2000 && b.Track.From <= f.LastBag + 2000)) late++;
        }
        fullest.Sort(); all.Sort();
        if (fullest.Count == 0) return (0, crossed);
        int Q(List<int> l, double q) => l[(int)((l.Count - 1) * q)];
        log.WriteLine($"{places.Plan.Key}: {fullest.Count} flights of 100 seats and more; bags on the belt at its fullest: middle {Q(fullest, 0.5)}, a tenth under {Q(fullest, 0.1)}, a tenth over {Q(fullest, 0.9)}, most {fullest[^1]}; over all the time bags come: middle {Q(all, 0.5)}, a quarter over {Q(all, 0.75)}; {crossed} times two in one place, {late} outside a flight's first and last; belts {string.Join(" ", places.Belts.Select(b => b.Round.ToString("F0")))} m round; {crowd.Props.Length} things, {crowd.Props.Sum(p => (long)p.Track.Keys.Length)} keys");
        return (Q(fullest, 0.5), crossed);
    }

    [Theory]
    [InlineData("LSGG", "gva")]
    [InlineData("LSZH", "zrh")]   // (one belt for several flights at once at the bus gates' building: #3490)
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
            // (who waits for a place at the belt gets one, and goes home)
            int left = crowd.People.Count(p => p.Role == CrowdRole.Arrives && !p.Done && p.Track.From < 21 * Hour);
            Assert.True(left == 0, $"{plan.Key}: {left} who landed before midnight are still in the building at three");
            var (bags, crossed) = Bags(places, flights, crowd);
            Assert.True(crossed == 0, $"{plan.Key}: {crossed} times two bags in one place");
            Assert.True(bags is >= 8 and <= 20, $"{plan.Key}: {bags} bags on a belt at its fullest");
            var watch = Stopwatch.StartNew();
            long bytes = 0;
            foreach (var b in places.Belts.Where(b => b.Spots.Length > 0)) bytes += places.Walk.Into(b.Spots[0].Level, b.Spots[0].At).Step.Length;
            log.WriteLine($"{plan.Key}: {crowd.People.Count(p => p.Role == CrowdRole.Arrives)} land, {crowd.Claims} have a bag on a belt, {crowd.WithoutBag} leave without it; halls of {string.Join(" ", plan.Zones.Where(z => z.Kind == ZoneKind.Reclaim).Select(z => z.Area.ToString("F0")))} m2; places {string.Join(" ", places.Belts.Select(b => $"{b.Spots.Length}+{b.Behind.Length}+{b.Away.Length}"))}; {places.Belts.Length} belts' flows {watch.Elapsed.TotalMilliseconds:F0} ms, {bytes / 1024} KB");
        }
        log.WriteLine($"{icao}: {without} of {claims} without their bag");
        Assert.True(claims > 20, $"{claims} bags");
        Assert.True(without == 0, $"{without} of {claims} leave without their bag");
    }
}
