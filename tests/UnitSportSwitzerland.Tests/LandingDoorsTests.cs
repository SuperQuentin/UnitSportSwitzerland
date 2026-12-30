using System.Reflection;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>The two doors of the landing at a jet bridge's head (#3327): who gets off goes down, who leaves comes from the gate, and never the other way.</summary>
public class LandingDoorsTests(ITestOutputHelper output)
{
    private static readonly DateTime Noon = new(2027, 7, 15, 12, 0, 0, DateTimeKind.Utc);

    private static Flight Of(FlightDirection way, DateTime blocks, string? turn = null, string type = "A320", bool cargo = false, bool cancelled = false) => new()
    {
        Id = way == FlightDirection.Arrival ? "in" : "out", Direction = way, Callsign = "SWR1013", Airline = new AirlineInfo("SWR", "LX", "Swiss"), Number = "LX 1013", NumberInferred = false,
        Other = new AirportInfo("EDDL", "DUS", "Düsseldorf", "Düsseldorf", "DE", 51.3, 6.8), Aircraft = AircraftKind.Of(type), Cargo = cargo, Border = BorderSide.Open,
        Source = FlightSource.Recorded, Scheduled = blocks, LocalScheduled = new TimeOnly(14, 0), Blocks = blocks, Taxi = 10, Cancelled = cancelled, Stand = "1", Gate = "1", Turn = turn,
    };

    private static LandingDoors At(DateTime now, params Flight[] flights) => LandingDoors.At(flights, id => flights.FirstOrDefault(f => f.Id == id), now);

    [Fact]
    public void WhoGetsOffGoesDownAndWhoLeavesComesFromTheGate()
    {
        var (came, goes) = (Of(FlightDirection.Arrival, Noon, "out"), Of(FlightDirection.Departure, Noon.AddMinutes(60), "in"));
        LandingDoors shut = new(false, false), off = new(false, true), on = new(true, false);
        Assert.Equal(shut, At(Noon.AddMinutes(-10), came, goes));
        Assert.Equal(shut, At(Noon.AddMinutes(2.9), came, goes));
        Assert.Equal(off, At(Noon.AddMinutes(3), came, goes));
        var last = Noon.AddMinutes(3).AddMilliseconds(CabinTimes.Leave("in", CrowdFlight.PeopleOf(came.Aircraft.Seats))[^1]);
        Assert.Equal(off, At(last.AddSeconds(1), came, goes));
        // the last one is off: both shut until boarding is called
        Assert.Equal(shut, At(last.AddMilliseconds(LandingDoors.Over + 1), came, goes));
        var boards = goes.At(FlightEventKind.Boarding)!.Value;
        Assert.Equal(shut, At(boards.AddSeconds(-1), came, goes));
        Assert.Equal(on, At(boards, came, goes));
        Assert.Equal(on, At(goes.At(FlightEventKind.GateClosed)!.Value, came, goes));
        Assert.Equal(shut, At(goes.At(FlightEventKind.GateClosed)!.Value.AddMilliseconds(LandingDoors.Through), came, goes));
        Assert.Equal(shut, At(goes.Blocks, came, goes));
    }

    /// <summary>However short the turn: never both open, and the gate only once the last one is off.</summary>
    [Fact]
    public void TheTwoAreNeverOpenAtOnce()
    {
        foreach (string type in new[] { "E175", "A320", "A388" })
            for (int turn = 12; turn <= 120; turn += 6)
            {
                var (came, goes) = (Of(FlightDirection.Arrival, Noon, "out", type), Of(FlightDirection.Departure, Noon.AddMinutes(turn), "in", type));
                var off = LandingDoors.Off(came)!.Value;
                int down = 0;
                for (var t = Noon.AddMinutes(-5); t < goes.Blocks.AddMinutes(5); t = t.AddSeconds(5))
                {
                    var d = At(t, goes, came);
                    Assert.False(d.Gate && d.Stairs);
                    if (d.Gate) Assert.True(t >= off.To, $"{type}, {turn} min: the gate opens while passengers get off");
                    if (d.Stairs) down++;
                }
                Assert.True(down > 0);
            }
    }

    /// <summary>From the stairs nobody gets onto the landing in any state, and off it everybody does in every state.</summary>
    [Fact]
    public void NobodyComesUpAndNobodyIsShutIn()
    {
        foreach (bool gate in new[] { false, true })
            foreach (bool stairs in new[] { false, true })
            {
                var d = new LandingDoors(gate, stairs);
                Assert.False(d.ToLanding(stairs: true));
                Assert.True(d.FromLanding(stairs: true));
                Assert.Equal(gate, d.ToLanding(stairs: false));
            }
    }

    [Fact]
    public void FreightAndCancelledFlightsOpenNothing()
    {
        for (int m = -90; m <= 90; m += 3)
            Assert.Equal(default, At(Noon.AddMinutes(m), Of(FlightDirection.Arrival, Noon, cargo: true), Of(FlightDirection.Departure, Noon, cancelled: true), Of(FlightDirection.Arrival, Noon, cancelled: true)));
    }

    /// <summary>The crowd's own passengers go through the doors while they stand open: down the stairs until the last one is off the landing, on board by the lounge's.</summary>
    [Theory]
    [InlineData("LSGG", "gva")]
    [InlineData("LSZH", "zrh")]
    public void TheDoorsAreOpenWhileTheCrowdIsOnTheLanding(string icao, string iata)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport(iata)!;
        var (site, terminals) = PlannedTerminals.Airport(icao);
        var fac = SiteFacilities.Of(site, airport)!;
        library.SetSite(airport, fac.Zone, fac.Facilities);
        var day = new DateTime(2027, 7, 15, 2, 0, 0, DateTimeKind.Utc);
        const int from = 5 * 60 * CrowdFlight.Minute, to = 13 * 60 * CrowdFlight.Minute;
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(day), []))!;
        var all = book.Between(day.AddHours(-3), day.AddHours(18)).ToList();
        var shut = new List<string>();
        int through = 0;
        foreach (var (place, made) in terminals)
        {
            if (made is not { } plan || !plan.Zones.Exists(z => z.Kind == ZoneKind.Landing)) continue;
            var flights = all.Select(f => (F: f, C: CrowdFlight.Of(f, plan, day, null, !f.Arrives && f.Turn is { } t ? book.Find(t, f.Blocks) : null))).Where(x => x.C != null).ToList();
            var by = flights.ToDictionary(x => x.F.Id, x => x.F);
            var crowd = CrowdPlan.Of(new CrowdPlaces(plan), flights.Select(x => x.C!), from, to);
            foreach (var p in crowd.People.Where(p => p.Role != CrowdRole.Staff && by.ContainsKey(p.Flight)))
            {
                var f = by[p.Flight];
                if (f.Stand == null || plan.Gates.Find(g => g.Stand == f.Stand) is not { } gate || plan.LandingOf(gate) is not { } landing) continue;
                float y = plan.Levels[landing.Level].Y;
                var ofDoor = all.Where(o => !o.Cancelled && o.Stand != null && plan.Gates.Exists(g => g.Door == gate.Door && g.Stand == o.Stand)).ToList();
                var keys = p.Track.Keys;
                int first = -1, last = -1;
                for (int k = 1; k < keys.Length; k++)
                    for (int ms = keys[k - 1].T; ms < keys[k].T; ms += 250)
                    {
                        float part = (ms - keys[k - 1].T) / (float)(keys[k].T - keys[k - 1].T);
                        if (Math.Abs(Mathf.Lerp(keys[k - 1].Y, keys[k].Y, part) - y) > 0.3f) continue;
                        var q = landing.Frame.In(new Vector2(Mathf.Lerp(keys[k - 1].X, keys[k].X, part), Mathf.Lerp(keys[k - 1].Z, keys[k].Z, part)));
                        if (landing.Room is not { } r || q.X < r.X0 || q.X > r.X1 || q.Y < r.Z0 || q.Y > r.Z1) continue;
                        if (first < 0) first = ms;
                        last = ms;
                    }
                // (at the edge of the hours played somebody's first steps are not there)
                if (last < 0 || first <= from || last >= to) continue;
                through++;
                int at = f.Arrives ? last : first;
                var d = LandingDoors.At(ofDoor, id => book.Find(id, f.Blocks), day.AddMilliseconds(at));
                if (f.Arrives ? !d.Stairs : !d.Gate) shut.Add($"{place.Terminal.Id} {gate.Ref} {(f.Arrives ? "off" : "on")} {f.Id} at {at / 1000} s, {(at - (f.Arrives ? (LandingDoors.Off(f)!.Value.To - day).TotalMilliseconds : (f.At(FlightEventKind.GateClosed)!.Value - day).TotalMilliseconds)) / 1000:F0} s after: {d}");
            }
        }
        output.WriteLine($"{icao}: {through} over the landings, {shut.Count} with the door shut\n{string.Join("\n", shut.Take(40))}");
        Assert.True(through > 500, $"{through} over the landings");
        Assert.Empty(shut);
    }
}
