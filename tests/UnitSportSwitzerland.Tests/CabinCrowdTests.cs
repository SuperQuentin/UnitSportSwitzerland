using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The other passengers in the cabin (#3049): the same on two peers, never on a player's seat, and in and out at the right time.</summary>
[Trait("Reads", "Repo")]
public class CabinCrowdTests
{
    private static readonly SeatPlan A320 = new(28, 3, 3), E175 = new(18, 2, 2);
    private static readonly DateTime Noon = new(2027, 7, 15, 10, 0, 0, DateTimeKind.Utc);
    private static readonly HashSet<int> None = [];

    private static FlightPlanBook Book(string code)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(CabinCrowdTests).Assembly));
        return library.Book(library.FindAirport(code)!.Icao, new FlightClock(FlightClockMode.Real, Noon, new DateOnly(2027, 7, 15), []))!;
    }

    private static List<CabinPassenger> Who(CabinCraft c, FlightPlanBook? book, DateTime now, SeatPlan plan, out bool crew)
    {
        var l = new List<CabinPassenger>();
        crew = CabinStay.Who(c, book, now, plan, l);
        return l;
    }

    [Theory]
    [InlineData("SWR1013", 174)]
    [InlineData("EZY42AB", 180)]
    [InlineData("KLM1927", 186)]
    [InlineData("AFR9", 76)]
    public void EverybodyHasASeatOfTheirOwn(string callsign, int seats)
    {
        var plan = seats < 100 ? E175 : A320;
        var l = CabinList.Of(callsign, seats, plan);
        Assert.Equal(CrowdFlight.PeopleOf(seats), l.All.Length);
        Assert.Equal(l.All.Length, l.All.Select(p => p.Seat).Distinct().Count());
        Assert.All(l.All, p => Assert.True(plan.Has(p.Seat) && l.Has(p.Seat) && p.Look is >= 0 and < CrowdPlan.Looks));
        Assert.Equal(Enumerable.Range(0, l.All.Length), l.Out.Order());
        foreach (var a in l.All) Assert.DoesNotContain(l.All, b => b.Seat != a.Seat && b.Look == a.Look && plan.Row(a.Seat) == plan.Row(b.Seat));
        Assert.NotEqual(l.All, CabinList.Of(callsign + "X", seats, plan).All);
    }

    [Fact]
    public void ALittleAircraftIsNeverFull()
    {
        var little = new SeatPlan(4, 1, 2);
        Assert.Equal(little.Count * CabinList.MostPercent / 100, CabinList.Of("X1", 174, little).All.Length);
    }

    /// <summary>Check-in goes round every seat that is free, and twenty players still have one each.</summary>
    [Fact]
    public void NoPlayerIsGivenAPassengersSeat()
    {
        foreach (var (plan, seats) in new[] { (A320, 174), (E175, 76) })
            for (int f = 0; f < 40; f++)
            {
                var others = CabinList.Of($"TST{f}", seats, plan);
                var taken = new HashSet<int>(others.Seats);
                for (int p = 0; p < 20; p++)
                {
                    int seat = PassengerRules.FreeSeat(plan, taken, $"F{f}");
                    Assert.True(seat > 0 && !others.Has(seat));
                    taken.Add(seat);
                }
                Assert.True(plan.Window(PassengerRules.FreeSeat(plan, new HashSet<int>(others.Seats), $"F{f}")));
            }
    }

    [Theory]
    [InlineData("GVA")]
    [InlineData("ZRH")]
    public void TheCabinEmptiesThenFillsWhileItStands(string code)
    {
        var (book, other) = (Book(code), Book(code));
        int seen = 0;
        foreach (var leaves in book.Between(Noon, Noon.AddHours(5)).Where(f => f is { Arrives: false, Cargo: false, Cancelled: false, Turn: not null }))
        {
            if (book.Find(leaves.Turn!, leaves.Blocks) is not { Cargo: false } came || leaves.At(FlightEventKind.Boarding) < came.At(FlightEventKind.DoorsOpen)!.Value.AddMinutes(8)) continue;
            seen++;
            var (type, open) = (leaves.Aircraft.Code, came.At(FlightEventKind.DoorsOpen)!.Value);
            CabinCraft At(bool doors, bool moves = false) => new(leaves.Callsign, type, moves, doors);
            int all = CrowdFlight.PeopleOf(leaves.Aircraft.Seats);
            Assert.Equal(CrowdFlight.PeopleOf(came.Aircraft.Seats), Who(At(false), book, open.AddSeconds(-1), A320, out _).Count);
            int last = int.MaxValue;
            for (int s = 0; s < 480; s += 20)
            {
                var now = Who(At(true), book, open.AddSeconds(s), A320, out bool crew);
                Assert.True(now.Count <= last && crew);
                last = now.Count;
            }
            Assert.Equal(0, last);
            var boards = leaves.At(FlightEventKind.Boarding)!.Value;
            last = 0;
            for (var t = boards.AddMinutes(-1); t < leaves.Blocks; t = t.AddSeconds(30))
            {
                var now = Who(At(true), book, t, A320, out _);
                Assert.Equal(now, Who(At(true), other, t, A320, out _));
                Assert.True(now.Count >= last);
                last = now.Count;
                if (t < boards) Assert.Empty(now);
                if (t > leaves.At(FlightEventKind.GateClosed)) Assert.Equal(all, now.Count);
            }
            // who sat down at the gate is who flies
            Assert.Equal(Who(At(false), book, leaves.Blocks, A320, out _), Who(At(false, moves: true), book, leaves.Blocks.AddMinutes(6), A320, out bool belted));
            Assert.True(belted);
            if (seen == 25) break;
        }
        Assert.True(seen >= 10, $"{seen} turns");
    }

    /// <summary>Nobody is in their seat and in the bridge at once: who will be at the gate within the time a bridge takes has got up.</summary>
    [Fact]
    public void WhoIsInTheBridgeIsNotInTheCabin()
    {
        var book = Book("ZRH");
        int seen = 0;
        foreach (var came in book.Between(Noon, Noon.AddHours(5)).Where(f => f is { Arrives: true, Cargo: false, Cancelled: false }).Take(25))
        {
            seen++;
            var doors = came.At(FlightEventKind.DoorsOpen)!.Value;
            int all = CrowdFlight.PeopleOf(came.Aircraft.Seats);
            int[] gate = CabinTimes.Leave(came.Id, all);
            var c = new CabinCraft(came.Callsign, came.Aircraft.Code, false, true, doors.AddSeconds(-90), (came.Callsign, came.Aircraft.Code));
            for (int s = -80; s < 300; s += 10)
                Assert.True(Who(c, book, doors.AddSeconds(s), A320, out _).Count <= gate.Count(g => g - 50_000 > s * 1000), $"{came.Id} at {s} s");
        }
        Assert.True(seen > 10);
    }

    /// <summary>In the air no airport's book is asked, and the one it comes to may not have the flight: the same people come out.</summary>
    [Fact]
    public void TheSamePeopleComeOutAsWentIn()
    {
        var aboard = Who(new CabinCraft("TST77", "A320", true, false), null, Noon, A320, out _);
        Assert.Equal(CrowdFlight.PeopleOf(174), aboard.Count);
        var book = Book("ZRH");
        Assert.Equal(aboard, Who(new CabinCraft("TST77", "A320", true, false), book, Noon, A320, out _));
        // on the stand it has another flight's name
        var name = book.Between(Noon, Noon.AddHours(4)).First(f => f is { Arrives: false, Turn: null, Cargo: false }).Callsign;
        var stands = new CabinCraft(name, "A320", false, false, null, ("TST77", "A320"));
        Assert.Equal(aboard, Who(stands, book, Noon.AddMinutes(5), A320, out _));
        var open = stands with { Open = true, Opened = Noon.AddMinutes(6) };
        var some = Who(open, book, Noon.AddMinutes(8), A320, out _);
        Assert.InRange(some.Count, 1, aboard.Count - 1);
        Assert.Subset(new HashSet<CabinPassenger>(aboard), new HashSet<CabinPassenger>(some));
        // the front rows are out first
        Assert.True(some.Min(p => A320.Row(p.Seat)) >= aboard.Except(some).Max(p => A320.Row(p.Seat)));
    }

    [Fact]
    public void FreightHasNobody()
    {
        var book = Book("ZRH");
        if (book.Between(Noon.AddDays(-1), Noon.AddDays(1)).FirstOrDefault(f => f.Cargo) is not { } f) return;
        Assert.Empty(Who(new CabinCraft(f.Callsign, f.Aircraft.Code, true, false), book, f.Blocks, A320, out bool crew));
        Assert.False(crew);
    }

    /// <summary>The seats empty as the terminal's passengers come through the gate.</summary>
    [Fact]
    public void TheyLeaveOneByOne()
    {
        int[] l = CabinTimes.Leave("F1", 60);
        for (int i = 1; i < l.Length; i++) Assert.True(l[i] > l[i - 1]);
        Assert.InRange(l[^1], 60_000, 60 * 4600);
        int[] s = CabinTimes.Seated("F1", 90, 22 * 60_000);
        for (int i = 1; i < s.Length; i++) Assert.True(s[i] >= s[i - 1]);
        Assert.InRange(s[^1], 60_000, 22 * 60_000);
    }

    // ---- between the gate and the aircraft ------------------------------------------------------------------------------------

    private static readonly Vector3[] Way = [new(0, 5, 0), new(0, 5, 3), new(0, 4.6f, 8), new(4, 4.4f, 20), new(9, 4, 33), new(9, 4, 35.5f), new(9, 4, 37)];

    [Fact]
    public void TheWayThroughABridgeBeginsWhereTheHallEnds()
    {
        var bridge = new BridgeCrowd(Way);
        Assert.InRange(bridge.Takes, 25_000, 45_000);
        for (int i = 0; i < 60; i++)
        {
            bool boards = i % 2 == 0;
            var w = new BridgeWalker(CrowdDice.Seed("F1", i), 3, "F1", 0, 900_000, boards, CrowdCarry.Cabin);
            var track = bridge.Walk(w).Track;
            Assert.Equal(boards ? (900_000, 900_000 + bridge.Takes) : (900_000 - bridge.Takes, 900_000), (track.From, track.To));
            int hint = 0;
            for (int t = track.From; t < track.To; t += 100)
            {
                Assert.True(bridge.Has(w, t));
                Assert.True(track.At(t, ref hint, out var p));
                Assert.InRange(p.Speed, 0.9f, 1.4f);
                // off the middle by a hand, so a player gets past in 1.56 m
                float off = Enumerable.Range(1, Way.Length - 1).Min(k => Off(p.At, Way[k - 1], Way[k]));
                Assert.True(off <= BridgeCrowd.OffMiddle + 0.03f, $"{off:0.00} m off the middle");
            }
            Assert.False(bridge.Has(w, track.From - 1) || bridge.Has(w, track.To));
        }
    }

    private static float Off(Vector3 p, Vector3 a, Vector3 b)
    {
        var (q, u, v) = (new Vector2(p.X, p.Z), new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));
        return q.DistanceTo(u + (v - u) * Math.Clamp((q - u).Dot(v - u) / (v - u).LengthSquared(), 0, 1));
    }

    /// <summary>Everybody of the hall who leaves by a gate goes into its bridge, as themselves, one after the other; and in from it.</summary>
    [Fact]
    public void WhoLeavesTheHallIsInTheBridge()
    {
        const int hour = 60 * CrowdFlight.Minute;
        var (plan, _, crowd) = AirportCrowdTests.For("gva-t1", 6, 8);
        Assert.Equal(crowd.Walkers, AirportCrowdTests.For("gva-t1", 6, 8).Crowd.Walkers);
        var walkers = crowd.Walkers.ToDictionary(w => w.Id);
        int met = 0;
        foreach (var p in crowd.People.Where(p => p is { Role: CrowdRole.Departs, Done: true }))
        {
            var w = walkers[p.Track.Id];
            met++;
            var last = p.Track.Keys[^1];
            var door = plan.Doors[plan.Gates[w.Gate].Door];
            Assert.Equal((p.Track.To, p.Look, last.Carry), (w.At, w.Look, w.Carry));
            Assert.True(w.Boards && new Vector2(last.X, last.Z).DistanceTo(door.At + door.Out * 0.45f) < 0.05f);
        }
        foreach (var p in crowd.People.Where(p => p.Role == CrowdRole.Arrives && p.Track.From > 6 * hour))
        {
            var w = walkers[p.Track.Id];
            met++;
            Assert.Equal((p.Track.From, p.Look, p.Track.Keys[0].Carry, false), (w.At, w.Look, w.Carry, w.Boards));
        }
        Assert.True(met > 300, $"{met} go through a gate");
        Assert.All(crowd.Walkers, w => Assert.InRange(w.Lag, 0, 5000));
        // never two at one place: they come to the door one after the other
        foreach (var gate in crowd.Walkers.GroupBy(w => (w.Gate, w.Flight)))
        {
            var at = gate.Select(w => w.At + w.Lag).Order().ToArray();
            for (int i = 1; i < at.Length; i++) Assert.True(at[i] - at[i - 1] >= BridgeCrowd.Apart, $"{gate.Key}: {at[i] - at[i - 1]} ms");
        }
    }

    /// <summary>A terminal of two countries (#3027) has the passengers of both in its bridges, out and in (#3491).</summary>
    [Fact]
    public void BothCountriesPassengersGoThroughTheBridges()
    {
        const int hour = 60 * CrowdFlight.Minute;
        var day = new DateTime(2027, 7, 15, 2, 0, 0, DateTimeKind.Utc);
        var plan = PlannedTerminals.Airport("LSGG").Terminals.Single(t => t.Place.Terminal.Name == "Terminal 1").Plan!;
        var places = new CrowdPlaces(plan);
        Assert.NotNull(places.Other);
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(CabinCrowdTests).Assembly));
        var airport = library.FindAirport("gva")!;
        library.SetSite(airport, "Europe/Zurich", new AirportFacilities(
            [.. plan.Gates.Select(g => new StandSpot(g.Stand, g.Seats > 200 ? StandSize.E : StandSize.C, g.Contact, plan.Key, [g.Ref]))],
            [.. plan.Gates.Select(g => new GateSpot(g.Ref, plan.Key, null, !g.Contact))], 60, 6, 3000));
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(day), []))!;
        var flights = book.Between(day.AddHours(-CrowdPlan.HoursBefore), day.AddHours(10 + CrowdPlan.HoursAfter))
            .Select(f => CrowdFlight.Of(f, plan, day)).OfType<CrowdFlight>().ToList();
        var walkers = CrowdPlan.Of(places, flights, 8 * hour, 10 * hour).Walkers;
        // (who sits at the back is out of the door well within the twenty minutes)
        var landed = flights.Where(f => f.Arrives && f.Gate >= 0 && f.DoorsOpen > 8 * hour && f.DoorsOpen < 10 * hour - 20 * CrowdFlight.Minute && places.Serves(f)).ToList();
        Assert.Contains(landed, f => f.Second);
        Assert.Contains(landed, f => !f.Second);
        Assert.All(landed, f => Assert.Equal(f.People, walkers.Count(w => w.Flight == f.Id && !w.Boards)));
        Assert.Contains(walkers, w => w.Boards && flights.Single(f => f.Id == w.Flight).Second);
        Assert.Contains(walkers, w => w.Boards && !flights.Single(f => f.Id == w.Flight).Second);
        Assert.Equal(walkers.OrderBy(w => w.At).ThenBy(w => w.Id), walkers);
    }

    /// <summary>Those on their way as one part of the day ends are there in the next too, the same.</summary>
    [Fact]
    public void ThePartsOfADayShareThoseInTheBridge()
    {
        const int hour = 60 * CrowdFlight.Minute;
        static bool Near(int t) => Math.Abs(t - 8 * hour) < BridgeCrowd.Longest;
        var first = AirportCrowdTests.For("gva-t1", 6, 8).Crowd.Walkers.Where(w => Near(w.At)).ToDictionary(w => w.Id);
        var then = AirportCrowdTests.For("gva-t1", 8, 10).Crowd.Walkers.Where(w => Near(w.At)).ToDictionary(w => w.Id);
        // (who boards after the end is still in the hall for the first part; who came in before it is in the hall for the second)
        foreach (var w in then.Values.Where(w => w.Boards && w.At < 8 * hour)) Assert.Equal((first[w.Id].At, first[w.Id].Gate), (w.At, w.Gate));
        foreach (var w in first.Values.Where(w => !w.Boards && w.At > 8 * hour)) Assert.Equal((then[w.Id].At, then[w.Id].Carry), (w.At, w.Carry));
    }

    /// <summary>Nobody goes out to an aircraft while others still come from it: neither a bridge nor stairs have room for both ways (#3102).</summary>
    [Fact]
    public void WhoBoardsWaitsForWhoGetsOff()
    {
        // (as from gates one walks a minute and a half from; without the wait some do meet)
        Assert.NotEmpty(Meet(AirportCrowdTests.Afoot("gva-t1", 6, 14, 60_000, waits: false), out _));
        var meet = Meet(AirportCrowdTests.Afoot("gva-t1", 6, 14, 60_000, waits: true), out int turns);
        Assert.True(turns > 5 && meet.Count == 0, $"{turns} turns, {meet.Count} meet: {string.Join("; ", meet.Take(8))}");
    }

    private static List<string> Meet(BridgeWalker[] walkers, out int turns)
    {
        turns = 0;
        var meet = new List<string>();
        foreach (var gate in walkers.GroupBy(w => w.Gate))
        {
            var on = gate.Where(w => w.Boards).GroupBy(w => w.Flight).Select(g => (g.Key, From: g.Min(w => w.At), To: g.Max(w => w.At))).ToList();
            var off = gate.Where(w => !w.Boards).GroupBy(w => w.Flight).Select(g => (g.Key, From: g.Min(w => w.At), To: g.Max(w => w.At))).ToList();
            foreach (var a in off)
                foreach (var b in on)
                {
                    if (b.To < a.From || b.From - a.To > 60 * CrowdFlight.Minute) continue;
                    turns++;
                    if (b.From < a.To) meet.Add($"gate {gate.Key}: {a.Key} until {a.To / 1000} s, {b.Key} from {b.From / 1000} s");
                }
        }
        return meet;
    }
}
