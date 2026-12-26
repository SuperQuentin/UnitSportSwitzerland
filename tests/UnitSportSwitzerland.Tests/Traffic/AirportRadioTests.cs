using System.Reflection;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Radio;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>The radio of an airport (#2642): the words, the order on each frequency, and a player who asks for the runway.</summary>
public class AirportRadioTests(ITestOutputHelper output)
{
    private static readonly List<Obstacle> Nothing = [];
    private static readonly RadioStation Small = new("CYXU", "London", 8), Big = new("LSGG", "Geneva", 90);

    private static (AirportTraffic Traffic, FlightPlanBook Book, SiteFacilities Site) Open(string icao, DateTime start)
    {
        var lib = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var site = AirportTrafficTests.Site(icao);
        var fac = SiteFacilities.Of(site, lib.Airports.FirstOrDefault(a => a.Icao == site.Code))!;
        lib.SetSite(fac.Airport, fac.Zone, fac.Facilities);
        var book = lib.Book(fac.Airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(start), []))!;
        var t = new AirportTraffic(fac.Map, new BookSource(book)) { Usable = fac.Usable, Wind = _ => (220, 4) };
        t.Reset(start);
        return (t, book, fac);
    }

    private static DateTime At(int hour, int minute = 0) => new(2027, 7, 15, hour, minute, 0, DateTimeKind.Utc);
    private static double Secs(DateTime t) => (t - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>Hours of an airport on its radio: what was decided, and what was said.</summary>
    private static (List<TrafficEvent> Events, List<RadioCall> Calls, RadioDesk Desk, RadioStation Station) Listen(string icao, DateTime from, double minutes, double rate = 1)
    {
        var (t, book, site) = Open(icao, from);
        var station = new RadioStation(site.Airport.Icao, site.Airport.City, site.Usable.Count);
        var desk = new RadioDesk(station);
        var (events, calls) = (new List<TrafficEvent>(), new List<RadioCall>());
        for (var now = from; now < from.AddMinutes(minutes); now = now.AddSeconds(0.5))
        {
            t.Step(now, Nothing);
            foreach (var e in t.Drain()) { events.Add(e); desk.Hear(e, (220, 4), c => RadioWords.Callsign(c, "")); }
            while (desk.Next(now, rate) is { } c) calls.Add(c);
        }
        return (events, calls, desk, station);
    }

    [Theory]
    [InlineData("LSXX", 10, 120, 1)]
    [InlineData("CYXU", 12, 240, 1)]
    [InlineData("LSXX", 10, 120, 8)]
    public void One_call_at_a_time_and_no_queue_is_left(string icao, int hour, double minutes, double rate)
    {
        var (events, calls, desk, station) = Listen(icao, At(hour), minutes, rate);
        output.WriteLine($"{icao}: {events.Count} decisions, {calls.Count} exchanges, {desk.Dropped} dropped, {desk.Waiting} waiting");
        Assert.NotEmpty(calls);
        foreach (var on in calls.GroupBy(c => c.Channel))
        {
            double end = 0, talk = 0;
            foreach (var c in on)
            {
                Assert.True(c.Start >= end, $"{c.Kind} for {c.Callsign} cuts into the one before");
                double takes = RadioWords.Times(c, RadioWords.Lines(c, station))[^1] * c.Rate;
                Assert.True(takes < 40 * c.Rate, $"{c.Kind} takes {takes:F0} s: {string.Join(" / ", RadioWords.Lines(c, station).Select(l => l.Text))}");
                (end, talk) = (c.Start + takes, talk + takes);
            }
            output.WriteLine($"  {on.Key} {station.Frequency(on.Key)}: {on.Count()} exchanges, {talk / (minutes * 60) * 100:F0} % of the time");
        }
        foreach (var one in calls.Where(c => c.Number != 0).GroupBy(c => c.Number))
        {
            double end = 0;
            foreach (var c in one.OrderBy(c => c.Start))
            {
                Assert.True(c.Start >= end, $"{c.Callsign} is spoken to on two frequencies at once");
                end = c.Start + RadioWords.Times(c, RadioWords.Lines(c, station))[^1] * c.Rate;
            }
        }
        if (rate > 1) return;
        // what an aircraft may not do without is said, and at its moment
        foreach (var (kind, say, late) in new[] { (TrafficEventKind.ClearedToLand, RadioKind.Land, 25.0), (TrafficEventKind.ClearedForTakeOff, RadioKind.TakeOff, 25.0), (TrafficEventKind.GoAround, RadioKind.GoAround, 25.0) })
        {
            var due = events.Where(e => e.Kind == kind && e.At < At(hour).AddMinutes(minutes - 2)).ToList();
            var delays = due.Select(e => calls.Where(c => c.Kind == say && c.Number == e.Aircraft && c.Start >= Secs(e.At)).Select(c => c.Start - Secs(e.At)).DefaultIfEmpty(999).Min()).ToList();
            if (delays.Count == 0) continue;
            output.WriteLine($"  {kind}: {due.Count}, said {delays.Average():F1} s after on average, {delays.Max():F1} at most");
            Assert.True(delays.Count(d => d > late) <= due.Count / 50, $"{kind}: {delays.Count(d => d > late)} of {due.Count} said late or not at all");
        }
    }

    [Theory]
    [InlineData("LSXX", 10, 180, 1)]
    [InlineData("LSXX", 10, 180, 4)]
    [InlineData("LSGG", 8, 80, 1)]
    [InlineData("LSZH", 9, 80, 1)]
    public void Nobody_leaves_the_ground_or_comes_down_without_a_clearance(string icao, int hour, double minutes, double rate)
    {
        var (events, calls, desk, _) = Listen(icao, At(hour), minutes, rate);
        var without = new List<string>();
        int due = 0;
        double worst = 0;
        foreach (var (given, done, say) in new[] { (TrafficEventKind.ClearedForTakeOff, TrafficEventKind.Airborne, RadioKind.TakeOff), (TrafficEventKind.ClearedToLand, TrafficEventKind.Touchdown, RadioKind.Land) })
            foreach (var e in events.Where(e => e.Kind == done))
            {
                if (events.LastOrDefault(g => g.Kind == given && g.Aircraft == e.Aircraft && g.At <= e.At) is not { Aircraft: not 0 } g) continue;
                due++;
                var said = calls.Where(c => c.Kind == say && c.Number == e.Aircraft && c.Start >= Secs(g.At) && c.Start <= Secs(e.At)).ToList();
                if (said.Count == 0) without.Add($"{e} (cleared {g.At:HH:mm:ss})");
                else worst = Math.Max(worst, said[0].Start - Secs(g.At));
            }
        output.WriteLine($"{icao} at {rate}: {due} on or off the runway, cleared at most {worst:F1} s of the clock after the decision, {desk.Dropped} calls dropped");
        foreach (string w in without) output.WriteLine($"  without: {w}");
        Assert.True(due > 3);
        Assert.Empty(without);
    }

    [Fact]
    public void A_clearance_outlasts_a_long_call_and_a_clock_that_slows_down()
    {
        // the test airport's Lufthansa 665: a server that stood still said "line up" at four times the speed, 16 s after the next decision
        var desk = new RadioDesk(Small);
        TrafficEvent Of(TrafficEventKind k, double at) => new(At(9).AddSeconds(at), k, 1, "f", "DLH665", "27", "5", "", "A3");
        Assert.Null(desk.Next(At(9), 4));
        desk.Hear(Of(TrafficEventKind.LineUp, 0), (220, 4), c => c);
        Assert.Equal(RadioKind.LineUp, desk.Next(At(9).AddSeconds(57), 4)?.Kind);
        desk.Hear(Of(TrafficEventKind.ClearedForTakeOff, 41), (220, 4), c => c);
        RadioCall? said = null;
        for (double t = 58; t < 82 && said == null; t += 0.5) said = desk.Next(At(9).AddSeconds(t), 1);
        Assert.Equal(RadioKind.TakeOff, said?.Kind);
        // and once it is off the ground nobody clears it any more
        desk.Hear(Of(TrafficEventKind.ClearedForTakeOff, 100), (220, 4), c => c);
        desk.Hear(Of(TrafficEventKind.Airborne, 101), (220, 4), c => c);
        for (double t = 101; t < 180; t += 0.5) Assert.NotEqual(RadioKind.TakeOff, desk.Next(At(9).AddSeconds(t), 1)?.Kind);
    }

    [Fact]
    public void A_busy_hour_drops_the_least_important_and_builds_no_queue()
    {
        // eighty movements an hour through one runway: more than one tower's microphone has room for with every courtesy
        var station = Big;
        var desk = new RadioDesk(station);
        var events = new List<TrafficEvent>();
        for (int i = 0; i < 80; i++)
        {
            double t0 = i * 45;
            void Say(double at, TrafficEventKind k, string via = "", string other = "") => events.Add(new(At(9).AddSeconds(t0 + at), k, i + 1, $"f{i}", $"SWR{100 + i}", "22", $"{i % 40 + 1}", via, other));
            if (i % 2 == 0)
            {
                Say(0, TrafficEventKind.Inbound); Say(240, TrafficEventKind.ClearedToLand); Say(330, TrafficEventKind.Vacated); Say(330, TrafficEventKind.TaxiIn, "C A3 B"); Say(480, TrafficEventKind.OnBlocks);
                if (i % 10 == 0) Say(280, TrafficEventKind.GoAround, "traffic on the runway");
            }
            else
            {
                Say(0, TrafficEventKind.Clearance, "Porto"); Say(300, TrafficEventKind.Pushback); Say(400, TrafficEventKind.TaxiOut, "B A3 C", "A1"); Say(420, TrafficEventKind.GiveWay, other: "EZY12B"); Say(440, TrafficEventKind.Resume);
                Say(600, TrafficEventKind.LineUp, other: "A1"); Say(650, TrafficEventKind.ClearedForTakeOff); Say(690, TrafficEventKind.Airborne);
            }
        }
        events.Sort((a, b) => a.At.CompareTo(b.At));
        var calls = new List<RadioCall>();
        int most = 0, next = 0;
        for (var now = At(9); now < At(10, 20); now = now.AddSeconds(0.5))
        {
            for (; next < events.Count && events[next].At <= now; next++) desk.Hear(events[next], (220, 4), c => RadioWords.Callsign(c, ""));
            while (desk.Next(now, 1) is { } c) calls.Add(c);
            most = Math.Max(most, desk.Waiting);
        }
        output.WriteLine($"{events.Count} decisions, {calls.Count} exchanges, {calls.Count(c => c.Short)} short, {desk.Dropped} dropped, {most} waiting at most");
        foreach (var g in events.GroupBy(e => e.Kind)) output.WriteLine($"  {g.Key}: {g.Count()}");
        foreach (var g in calls.GroupBy(c => c.Kind)) output.WriteLine($"  {g.Key}: {g.Count()} said");
        Assert.Equal(0, desk.Waiting);
        Assert.True(most < 14, $"{most} waiting");
        Assert.Contains(calls, c => c.Short);
        foreach (var (kind, say) in new[] { (TrafficEventKind.ClearedForTakeOff, RadioKind.TakeOff), (TrafficEventKind.GoAround, RadioKind.GoAround) })
            Assert.All(events.Where(e => e.Kind == kind), e => Assert.Contains(calls, c => c.Kind == say && c.Number == e.Aircraft && c.Start - Secs(e.At) is > 0 and < 40));
        var land = events.Where(e => e.Kind == TrafficEventKind.ClearedToLand).ToList();
        Assert.True(land.Count(e => calls.Exists(c => c.Kind == RadioKind.Land && c.Number == e.Aircraft)) >= land.Count - 2);
    }

    [Fact]
    public void A_flight_is_followed_from_the_approach_to_the_stand_and_out_again()
    {
        var (_, calls, _, station) = Listen("LSXX", At(10), 180);
        foreach (var c in calls.Take(60))
            foreach (var l in RadioWords.Lines(c, station)) output.WriteLine($"{DateTime.UnixEpoch.AddSeconds(c.Start):HH:mm:ss} {station.Frequency(c.Channel),-8} {(l.Pilot ? "  " : "")}{l.Text}");
        RadioKind[] whole = [RadioKind.Arrival, RadioKind.Land, RadioKind.Vacate, RadioKind.TaxiIn, RadioKind.OnStand, RadioKind.Clearance, RadioKind.StartPush, RadioKind.Taxi, RadioKind.LineUp, RadioKind.TakeOff, RadioKind.Departure];
        Assert.Contains(calls.GroupBy(c => c.Number), g => whole.All(k => g.Any(c => c.Kind == k)));
    }

    [Fact]
    public void A_clock_that_slows_down_does_not_hold_the_frequency()
    {
        var desk = new RadioDesk(Big);
        TrafficEvent Land(int n, DateTime at) => new(at, TrafficEventKind.ClearedToLand, n, "", $"SWR{n}", "22", "", "", "");
        desk.Hear(Land(1, At(9)), (220, 4), c => c);
        Assert.NotNull(desk.Next(At(9), 8));
        // at eight times the speed it holds the frequency for minutes of the clock; back at one, for its own dozen seconds
        desk.Hear(Land(2, At(9)), (220, 4), c => c);
        Assert.Null(desk.Next(At(9).AddSeconds(1), 1));
        var next = desk.Next(At(9).AddSeconds(29), 1);
        Assert.NotNull(next);
        Assert.Equal(1, next.Rate);
    }

    [Fact]
    public void A_call_comes_out_of_the_wire_as_it_went_in()
    {
        var c = new RadioCall(RadioChannel.Tower, RadioKind.Land, 1.8e9 + 0.25, 8, 412, "Swiss 23K", true, "22", "B32", "C A3", "Zürich", "A1", 220, 8);
        Assert.Equal(c, RadioCall.Read(c.Write()));
        Assert.True(c.Write().Length < 80);
        Assert.Null(RadioCall.Read([1, 2, 3]));
        Assert.Null(RadioCall.Read([9, 0, 0, 0, 0, 0, 0, 0, 0, 0]));
        Assert.Null(RadioCall.Read([]));
    }

    [Fact]
    public void Every_kind_has_words_and_a_readback()
    {
        foreach (var station in new[] { Small, Big })
            foreach (var kind in Enum.GetValues<RadioKind>())
                foreach (bool brief in new[] { false, true })
                {
                    var c = new RadioCall(RadioChannel.Tower, kind, 0, 1, 7, "Speedbird 743", brief, "04/22", "14", "C A3", kind == RadioKind.Clearance ? "Porto" : "Easy 12B", "A1", 218, 8);
                    var lines = RadioWords.Lines(c, station);
                    Assert.Contains(lines, l => !l.Pilot);
                    if (kind is not (RadioKind.RunwayChange or RadioKind.WayClosed or RadioKind.WayOpen)) Assert.Contains(lines, l => l.Pilot);
                    foreach (var l in lines)
                    {
                        Assert.EndsWith(".", l.Text);
                        Assert.DoesNotContain("  ", l.Text);
                        Assert.DoesNotContain(", ,", l.Text);
                        Assert.DoesNotContain("04/22", l.Text);
                        Assert.False(RadioWords.Spoken(l.Text).Any(char.IsAsciiDigit), RadioWords.Spoken(l.Text));
                    }
                    var times = RadioWords.Times(c, lines);
                    Assert.Equal(0, RadioWords.LineAt(times, 0.1));
                    Assert.Equal(lines.Length - 1, RadioWords.LineAt(times, times[^1] - 0.1));
                    Assert.Equal(-1, RadioWords.LineAt(times, times[^1] + 0.1));
                }
    }

    [Fact]
    public void Figures_are_spoken_one_by_one()
    {
        Assert.Equal("Swiss two three Kilo, wind two two zero degrees eight knots, runway two two left, cleared to land.",
            RadioWords.Spoken("Swiss 23K, wind 220 degrees 8 knots, runway 22L, cleared to land."));
        Assert.Equal("Contact Tower one one eight decimal seven.", RadioWords.Spoken("Contact Tower 118.7."));
        Assert.Equal("Hotel Bravo Kilo Lima Alfa, taxi via Charlie, Alfa three.", RadioWords.Spoken("HB-KLA, taxi via C, A3."));
        Assert.Equal("Speedbird 743", RadioWords.Callsign("BAW743", "British Airways"));
        Assert.Equal("Air Montenegro 12", RadioWords.Callsign("MNE12", "Air Montenegro"));
    }

    [Fact]
    public void A_closed_taxiway_is_named_when_it_has_a_name()
    {
        string[] Said(RadioKind kind, string via, string stand = "", string runway = "") =>
            [.. RadioWords.Lines(new RadioCall(RadioChannel.Ground, kind, 0, 1, 7, "Swiss 23K", Runway: runway, Stand: stand, Via: via), Big).Select(l => l.Text)];
        Assert.Equal(["All stations, Geneva Ground, taxiway B is closed, obstruction."], Said(RadioKind.WayClosed, "B"));
        Assert.Equal(["All stations, Geneva Ground, a taxiway is closed, obstruction."], Said(RadioKind.WayClosed, ""));
        Assert.Equal(["All stations, Geneva Ground, taxiway B is open again."], Said(RadioKind.WayOpen, "B"));
        Assert.Equal("Swiss 23K, new routing to stand 14, via C, A3.", Said(RadioKind.NewWay, "C A3", stand: "14")[0]);
        Assert.Equal("Swiss 23K, new routing to runway 22.", Said(RadioKind.NewWay, "", runway: "22")[0]);

        var map = Open("LSXX", At(10)).Traffic.Map;
        var e = map.Site.Taxi.Edges.First(x => x.Kind == TaxiEdgeKind.Taxiway && x.Ref == "A");
        SitePoint p = map.Site.Taxi.Nodes[e.A].At, q = e.Via.Count > 0 ? e.Via[0] : map.Site.Taxi.Nodes[e.B].At;
        Assert.Equal("A", map.TaxiwayAt((p.X + q.X) / 2 + 1, (p.Y + q.Y) / 2 + 1));
        Assert.Equal("", map.TaxiwayAt(20000, 20000));
    }

    /// <summary>Somebody stands on a taxiway of the test airport for ten minutes, then goes (#2916): one hears what is done about it.</summary>
    [Fact]
    public void A_held_taxiway_is_heard_on_the_radio()
    {
        var (t, _, _) = Open("LSXX", At(7));
        t.Watched = (_, _) => true;
        var desk = new RadioDesk(Small);
        var calls = new List<RadioCall>();
        var events = new List<TrafficEvent>();
        List<Obstacle> there = [];
        var from = DateTime.MaxValue;
        for (var now = At(7); now < At(10) && (from == DateTime.MaxValue || now < from.AddMinutes(15)); now = now.AddSeconds(0.5))
        {
            if (from == DateTime.MaxValue && t.Aircraft.FirstOrDefault(a => a.Phase == TrafficPhase.TaxiOut && a.V > 3 && a.Rail is { } r && a.S + 150 < r.Length) is { } one)
            {
                var p = one.Rail!.At(one.S + 90);
                (from, there) = (now, [new Obstacle(p.X, p.Y, 0.5, false)]);
            }
            t.Step(now, now < from || now < from.AddMinutes(10) ? there : Nothing);
            foreach (var e in t.Drain())
            {
                var said = e.Kind is TrafficEventKind.WayClosed or TrafficEventKind.WayFree ? e with { Via = t.Map.TaxiwayAt(e.X, e.Y) } : e;
                events.Add(said);
                desk.Hear(said, (220, 4), c => c);
            }
            while (desk.Next(now, 1) is { } c) calls.Add(c);
        }
        foreach (var c in calls.Where(c => c.Kind >= RadioKind.WayClosed || c.Kind == RadioKind.Blocked)) output.WriteLine($"{DateTime.UnixEpoch.AddSeconds(c.Start):HH:mm:ss} {RadioWords.Lines(c, Small)[0].Text}");
        var closed = Assert.Single(calls, c => c.Kind == RadioKind.WayClosed);
        Assert.NotEmpty(closed.Via);
        Assert.Equal(closed.Via, Assert.Single(calls, c => c.Kind == RadioKind.WayOpen).Via);
        Assert.Contains(events, e => e.Kind is TrafficEventKind.Rerouted or TrafficEventKind.GoesPast or TrafficEventKind.StandsAside);
        Assert.Contains(calls, c => c.Kind is RadioKind.NewWay or RadioKind.PassBy or RadioKind.StandAside);
    }

    [Fact]
    public void What_is_said_of_a_closed_taxiway_is_the_first_to_go()
    {
        var desk = new RadioDesk(Small);
        void Hear(TrafficEventKind kind, int number, string via = "") => desk.Hear(new TrafficEvent(At(10), kind, number, Callsign: "SWR" + number, Runway: "27", Stand: "5", Via: via), (220, 4), c => c);
        // the taxiway first, and yet every other is said before it
        Hear(TrafficEventKind.WayClosed, 0, "A");
        Hear(TrafficEventKind.Rerouted, 3, "B");
        Hear(TrafficEventKind.TaxiIn, 1, "A");
        Hear(TrafficEventKind.Pushback, 2);
        var said = new List<RadioKind>();
        for (var now = At(10); now < At(10, 2); now = now.AddSeconds(0.5)) if (desk.Next(now, 1) is { } c) said.Add(c.Kind);
        Assert.Equal([RadioKind.TaxiIn, RadioKind.StartPush], said);
        Assert.Equal(2, desk.Dropped);
        // open again: the call that it is closed has no use any more, that of another taxiway has
        Hear(TrafficEventKind.WayClosed, 0, "A");
        Hear(TrafficEventKind.WayClosed, 0, "B");
        Hear(TrafficEventKind.WayFree, 0, "A");
        Assert.Equal(2, desk.Waiting);
        // the plan has it again: nobody is told
        Hear(TrafficEventKind.TakenOver, 9);
        Assert.Equal(2, desk.Waiting);
    }

    [Fact]
    public void A_hyphen_is_no_place_to_break_a_line()
    {
        string s = RadioWords.Unbroken("HB-KLA, cleared for take-off.");
        Assert.Equal("HB-\u2060KLA, cleared for take-\u2060off.", s);
        Assert.Equal("Runway 27, cleared to land.", RadioWords.Unbroken("Runway 27, cleared to land."));
    }

    [Fact]
    public void Frequencies_and_registrations_are_an_airports_own()
    {
        foreach (string code in new[] { "LSXX", "CYXU", "LSGG", "LSZH", "EGLL", "KJFK" })
        {
            var s = new RadioStation(code, "Somewhere", 90);
            Assert.Equal(4, s.Channels.Select(s.Khz).Distinct().Count());
            Assert.All(s.Channels, c => Assert.InRange(s.Khz(c), 118000, 136975));
            Assert.Equal(RadioWords.Registration(code, "Lea"), RadioWords.Registration(code, "Lea"));
        }
        Assert.StartsWith("HB-", RadioWords.Registration("LSGG", "Lea"));
        Assert.Equal(6, RadioWords.Registration("LSGG", "Lea").Length);
        Assert.StartsWith("C-", RadioWords.Registration("CYXU", "Lea"));
        Assert.Equal(3, Small.Channels.Count());
        Assert.Equal(RadioChannel.Ground, Small.At(RadioChannel.Delivery));
    }

    /// <summary>The test airport so many seconds before one is over the threshold.</summary>
    private static AirportTraffic BeforeALanding(double seconds, out DateTime at)
    {
        var (t, _, _) = Open("LSXX", At(10));
        for (at = At(10); at < At(16); at = at.AddSeconds(0.5))
        {
            t.Step(at, Nothing);
            t.Drain();
            var now = at;
            if (t.Aircraft.Any(a => a.Phase == TrafficPhase.Approach && (a.ThresholdAt - now).TotalSeconds < seconds)) return t;
        }
        throw new InvalidOperationException("nobody lands");
    }

    [Fact]
    public void A_player_gets_the_runway_between_two_flights()
    {
        var t = BeforeALanding(80, out var at);
        var end = t.Leaving.End;
        var hold = t.Map.Site.Taxi.Nodes.Where(n => n.Kind == TaxiNodeKind.Hold).MinBy(n => n.At.DistanceTo(end.At))!.At;
        var me = new Visitor(AirportTraffic.FirstVisitor, "HB-KLA", hold.X, hold.Y, 0, 0);
        t.Ask(me, VisitorAsk.Start);
        t.Ask(me, VisitorAsk.Taxi);
        t.Ask(me, VisitorAsk.TakeOff);
        var said = new List<TrafficEvent>();
        DateTime? given = null;
        double x = 0;
        for (var now = at; now < at.AddMinutes(30); now = now.AddSeconds(0.5))
        {
            // off it goes once it may
            if (given is { } g)
            {
                x = Math.Pow((now - g).TotalSeconds, 2);
                var dir = SitePoint.Dir(end.Heading);
                me = me with { X = end.At.X + dir.X * x, Y = end.At.Y + dir.Y * x, H = Math.Max(0, (x - 900) * 0.1), Speed = 40 };
                // nobody else is on the runway or lands on them meanwhile
                if (me.H < 60) Assert.DoesNotContain(t.Aircraft, a => a.Runway == t.Leaving.Runway && a.Phase is TrafficPhase.Rollout or TrafficPhase.TakeOff or TrafficPhase.LineUp && a.Runway == t.Leaving.Runway);
            }
            t.Visitors([me]);
            t.Step(now, Nothing);
            foreach (var e in t.Drain())
                if (e.Aircraft == me.Number) { said.Add(e); if (e.Kind == TrafficEventKind.ClearedForTakeOff) given = now; }
            if (said.Exists(e => e.Kind == TrafficEventKind.Airborne)) break;
        }
        foreach (var e in said) output.WriteLine(e.ToString());
        Assert.Equal(TrafficEventKind.OwnStart, said[0].Kind);
        Assert.Equal(TrafficEventKind.OwnTaxi, said[1].Kind);
        Assert.NotNull(given);
        // it waited for the landing, and not for ever
        Assert.Equal(TrafficEventKind.OwnHold, said[2].Kind);
        Assert.InRange((given.Value - at).TotalSeconds, 80, 600);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Airborne);
    }

    [Fact]
    public void A_player_lands_between_two_flights_and_the_runway_is_free_again()
    {
        var t = BeforeALanding(150, out var at);
        var end = t.Landing.End;
        var r = t.Map.Runways[t.Landing.Runway];
        var dir = SitePoint.Dir(end.Heading);
        double out_ = 9000;
        var me = new Visitor(AirportTraffic.FirstVisitor + 1, "HB-KLB", 0, 0, 450, 60);
        var said = new List<TrafficEvent>();
        bool cleared = false, asked = false;
        for (var now = at; now < at.AddMinutes(30); now = now.AddSeconds(0.5))
        {
            // holds 5 km out until it may land, then comes down, rolls out and turns off
            if (out_ > 5000 || cleared) out_ -= out_ > 0 ? 30 : 10;
            double beside = out_ < -1500 ? 60 : 0;
            me = me with { X = end.Threshold.X - dir.X * out_ + dir.Y * beside, Y = end.Threshold.Y - dir.Y * out_ - dir.X * beside, H = Math.Max(0, out_ * 0.05), Speed = out_ > 0 ? 60 : 20 };
            if (!asked) { t.Ask(me, VisitorAsk.Land); asked = true; }
            t.Visitors([me]);
            t.Step(now, Nothing);
            if (cleared && out_ < 500 && beside == 0) Assert.DoesNotContain(t.Aircraft, a => a.Runway == t.Landing.Runway && a.Phase is TrafficPhase.Rollout or TrafficPhase.TakeOff or TrafficPhase.LineUp);
            foreach (var e in t.Drain())
                if (e.Aircraft == me.Number) { said.Add(e); cleared |= e.Kind == TrafficEventKind.ClearedToLand; }
            if (said.Exists(e => e.Kind == TrafficEventKind.OwnPark)) break;
        }
        foreach (var e in said) output.WriteLine(e.ToString());
        Assert.Equal(TrafficEventKind.OwnContinue, said[0].Kind);
        Assert.True(cleared, "never cleared");
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Vacated);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.OwnPark);
    }

    [Fact]
    public void Who_asks_from_the_apron_is_sent_to_the_holding_point_first()
    {
        var (t, _, _) = Open("LSXX", At(10));
        var hold = t.Map.Site.Taxi.Nodes.First(n => n.Kind == TaxiNodeKind.Hold);
        List<TrafficEvent> Asks(Visitor me, VisitorAsk what, DateTime at)
        {
            t.Visitors([me]);
            t.Ask(me, what);
            var said = new List<TrafficEvent>();
            for (var now = at; now < at.AddSeconds(4); now = now.AddSeconds(0.5))
            {
                me = me with { X = me.X + me.Speed / 2 };
                t.Visitors([me]);
                t.Step(now, Nothing);
                said.AddRange(t.Drain().Where(e => e.Aircraft == me.Number));
            }
            return said;
        }
        // beside the terminal, on the apron
        var one = Assert.Single(Asks(new(AirportTraffic.FirstVisitor, "HB-KLA", 340, -40, 0, 0), VisitorAsk.TakeOff, At(10)));
        Assert.Equal(TrafficEventKind.OwnFirst, one.Kind);
        Assert.NotEmpty(one.Other);
        // at a holding point, a wing's length off
        var there = Asks(new(AirportTraffic.FirstVisitor, "HB-KLA", hold.At.X + 30, hold.At.Y, 0, 0), VisitorAsk.TakeOff, At(10).AddSeconds(10));
        Assert.Contains(Assert.Single(there).Kind, new[] { TrafficEventKind.ClearedForTakeOff, TrafficEventKind.OwnHold });
        // to land: flying away eastwards far to the east, then towards the airport from the west
        double y = t.Landing.End.At.Y;
        Assert.Equal(TrafficEventKind.OwnJoin, Assert.Single(Asks(new(AirportTraffic.FirstVisitor + 1, "HB-KLB", 15000, y, 500, 60), VisitorAsk.Land, At(10).AddSeconds(20))).Kind);
        // (told to go on, and cleared as soon as the one at the holding point has let the runway go)
        var coming = Asks(new(AirportTraffic.FirstVisitor + 2, "HB-KLC", -9000, y, 500, 60), VisitorAsk.Land, At(10).AddSeconds(30));
        Assert.NotEmpty(coming);
        Assert.All(coming, e => Assert.Contains(e.Kind, new[] { TrafficEventKind.ClearedToLand, TrafficEventKind.OwnContinue }));
    }

    [Fact]
    public void One_who_does_not_leave_loses_the_runway()
    {
        var (t, _, _) = Open("LSXX", At(10));
        var me = new Visitor(AirportTraffic.FirstVisitor, "HB-KLA", t.Leaving.End.At.X, t.Leaving.End.At.Y, 0, 0);
        t.Ask(me, VisitorAsk.TakeOff);
        var said = new List<TrafficEvent>();
        for (var now = At(10); now < At(10, 25); now = now.AddSeconds(0.5))
        {
            t.Visitors([me]);
            t.Step(now, Nothing);
            said.AddRange(t.Drain().Where(e => e.Aircraft == me.Number));
        }
        Assert.Contains(said, e => e.Kind == TrafficEventKind.ClearedForTakeOff);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.OwnCancel);
    }

    /// <summary>
    /// Asks to land and is told to go on, then does something else for an hour, always in their aircraft. Returns what they were told, the landings
    /// of the others in that hour, and how many there are without them.
    /// </summary>
    private (List<TrafficEvent> Said, int Landings, int Without) Unreliable(Func<double, RunwayEnd, bool, (double Out, double Beside, double H, double Speed)> fly)
    {
        int[] landings = new int[2];
        var said = new List<TrafficEvent>();
        for (int with = 0; with < 2; with++)
        {
            var t = BeforeALanding(150, out var at);
            var end = t.Landing.End;
            var dir = SitePoint.Dir(end.Heading);
            bool told = false;
            for (var now = at; now < at.AddMinutes(60); now = now.AddSeconds(0.5))
            {
                double s = (now - at).TotalSeconds;
                if (with == 1)
                {
                    var (away, beside, h, speed) = fly(s, end, told);
                    var me = new Visitor(AirportTraffic.FirstVisitor, "HB-KLA", end.Threshold.X - dir.X * away + dir.Y * beside, end.Threshold.Y - dir.Y * away - dir.X * beside, h, speed);
                    if (s == 0) t.Ask(me, VisitorAsk.Land);
                    t.Visitors([me]);
                }
                t.Step(now, Nothing);
                foreach (var e in t.Drain())
                    if (e.Aircraft == AirportTraffic.FirstVisitor) { said.Add(e); told |= e.Kind == TrafficEventKind.OwnContinue; output.WriteLine($"{s:0} s {e}"); }
                    else if (e.Kind == TrafficEventKind.Touchdown) { landings[with]++; output.WriteLine($"{(with == 0 ? "without" : "with")} {s:0} s {e.Callsign} down"); }
            }
        }
        Assert.Equal(TrafficEventKind.OwnContinue, said[0].Kind);
        Assert.True(landings[0] >= 3, $"only {landings[0]} landings: shows nothing");
        return (said, landings[1], landings[0]);
    }

    [Fact]
    public void One_who_asks_to_land_and_flies_away_is_not_waited_for()
    {
        // towards the airport until told, then off and away, 60 m/s
        double from = double.NaN;
        var (said, landings, without) = Unreliable((s, _, told) =>
        {
            if (told && double.IsNaN(from)) from = s;
            double away = double.IsNaN(from) ? 14000 - 60 * s : 14000 - 60 * from + 60 * (s - from);
            return (away, 0, 500, 60);
        });
        Assert.Equal(2, said.Count);
        Assert.Equal((TrafficEventKind.OwnCancel, "you are flying away", "request"), (said[1].Kind, said[1].Via, said[1].Other));
        Assert.InRange((said[1].At - said[0].At).TotalSeconds, 30, 120);
        Assert.Equal(without, landings);
    }

    [Fact]
    public void One_who_lands_without_a_clearance_does_not_get_the_runway_afterwards()
    {
        // straight in close behind another, so never cleared; off by the runway's side and there it stands, engine running, for the rest of the hour
        double out_ = 10800;
        var (said, landings, without) = Unreliable((s, _, _) =>
        {
            if (out_ > -600) out_ -= 30;
            return (out_, out_ <= -600 ? 70 : 0, Math.Max(0, out_ * 0.05), out_ > -600 ? 60 : 0);
        });
        Assert.Equal(2, said.Count);
        Assert.Equal((TrafficEventKind.OwnCancel, "you have landed", "request"), (said[1].Kind, said[1].Via, said[1].Other));
        Assert.Equal(without, landings);
    }

    [Fact]
    public void One_who_asks_and_circles_far_out_holds_the_arrivals_up_only_for_a_while()
    {
        // rounds of 1.5 km, 14 km out: never near enough to be given the runway
        var (said, landings, without) = Unreliable((s, _, _) => (14000 - 1500 * Math.Sin(s / 25), 1500 * Math.Cos(s / 25), 500, 60));
        Assert.Equal(2, said.Count);
        Assert.Equal((TrafficEventKind.OwnCancel, "time expired"), (said[1].Kind, said[1].Via));
        Assert.InRange((said[1].At - said[0].At).TotalSeconds, 600, 730);
        Assert.Equal(without, landings);
    }

    [Fact]
    public void A_cleared_player_who_comes_down_elsewhere_gives_the_runway_back()
    {
        var (t, _, _) = Open("LSXX", At(10));
        double out_ = 4000;
        var said = new List<TrafficEvent>();
        for (var now = At(10); now < At(10, 6); now = now.AddSeconds(0.5))
        {
            // a helicopter: in towards the runway, then down on the apron
            out_ = Math.Max(0, out_ - 20);
            var end = t.Landing.End;
            var dir = SitePoint.Dir(end.Heading);
            double beside = 300;
            var me = new Visitor(AirportTraffic.FirstVisitor, "HB-KLA", end.Threshold.X - dir.X * out_ + dir.Y * beside, end.Threshold.Y - dir.Y * out_ - dir.X * beside, out_ * 0.05, out_ > 0 ? 40 : 0);
            if (now == At(10)) t.Ask(me, VisitorAsk.Land);
            t.Visitors([me]);
            t.Step(now, Nothing);
            said.AddRange(t.Drain().Where(e => e.Aircraft == me.Number));
        }
        foreach (var e in said) output.WriteLine(e.ToString());
        Assert.Contains(said, e => e.Kind == TrafficEventKind.ClearedToLand);
        Assert.Equal((TrafficEventKind.OwnCancel, "you have landed", ""), (said[^1].Kind, said[^1].Via, said[^1].Other));
    }

    [Fact]
    public void A_request_is_not_called_a_clearance()
    {
        string Said(string other) => RadioWords.Lines(new RadioCall(RadioChannel.Tower, RadioKind.OwnCancel, 0, 1, 7, "HB-KLA", Runway: "22", Via: "you are flying away", Other: other), Small).First(l => !l.Pilot).Text;
        Assert.Equal("HB-KLA, landing request cancelled, you are flying away.", Said("request"));
        Assert.Equal("HB-KLA, clearance cancelled, you are flying away.", Said(""));
    }

    /// <summary>A bridge is the ramp's to move, not the controller's; a decision the desk does not know is no reason to fail.</summary>
    [Fact]
    public void The_jet_bridges_and_what_the_desk_does_not_know_stay_silent()
    {
        var desk = new RadioDesk(Small);
        foreach (var kind in new[] { TrafficEventKind.BridgeTo, TrafficEventKind.BridgeBack, TrafficEventKind.TakenOver, (TrafficEventKind)255 })
            desk.Hear(new TrafficEvent(At(10), kind, 7, Callsign: "SWR2323", Stand: "5"), (220, 4), c => c);
        Assert.Equal(0, desk.Waiting);
        Assert.Null(desk.Next(At(10, 1), 1));
    }
}
