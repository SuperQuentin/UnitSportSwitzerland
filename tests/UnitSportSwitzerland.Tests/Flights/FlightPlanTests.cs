using System.Reflection;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests.Flights;

/// <summary>The flights' core (#2581): the plan a book gives is right, and the same whoever asks.</summary>
public class FlightPlanTests
{
    static readonly AirportInfo Home = new("LSXX", "XXH", "Test", "Test", "CH", 46.5, 7), Paris = new("LFPG", "CDG", "Paris", "Paris", "FR", 49, 2.5), London = new("EGLL", "LHR", "London", "London", "GB", 51.5, -0.5);
    static readonly AirlineInfo[] Lines = [new("SWR", "LX", "Swiss"), new("BAW", "BA", "British Airways")];
    static readonly DateOnly Monday = new(2026, 12, 14);

    static FlightPack Pack(string[] rows, string[]? turns = null, FlightSource source = FlightSource.Recorded, string zone = "Europe/Zurich", int days = 7, DateOnly? first = null, DateTime? asOf = null) =>
        new(FlightPack.Format, Home, zone, source, first ?? Monday, days, asOf, 5, 10, FlightPack.Odbl, Lines, [Paris, London], rows, turns ?? []);

    static FlightPlanBook Book(FlightPack week, AirportFacilities? site = null, FlightPack? live = null)
    {
        site ??= FacilityRule.For(week);
        return new(Home, site, new RealTimeline(new PackPlan(week, site), live is null ? null : new PackPlan(live, site, week)));
    }

    static DateTime Utc(int y, int m, int d, int h, int min) => new(y, m, d, h, min, 0, DateTimeKind.Utc);
    const string Daily = "0,0,0,0,0,0,0";

    static IReadOnlyList<FlightPack> Shipped { get; } = FlightLibrary.Recorded(Assembly.GetExecutingAssembly()).ToList();
    static FlightPack Of(string icao) => Shipped.Single(p => p.Airport.Icao == icao);
    public static TheoryData<string> Icaos => new() { "CYXU", "LSGG", "LSZH" };

    [Theory]
    [MemberData(nameof(Icaos))]
    public void No_flight_has_a_longer_number_than_a_board_leaves_room_for(string icao)
    {
        // (#3403) one text an airline, and every passenger flight of the week fits in its airline's
        var book = Book(Of(icao));
        var room = book.LongestNumbers.ToDictionary(n => n[..n.IndexOf(' ')], n => n.Length);
        var from = Utc(2026, 12, 14, 0, 0);
        var flights = book.Between(from, from.AddDays(7)).Where(f => !f.Cargo).ToList();
        Assert.NotEmpty(flights);
        Assert.All(flights, f => Assert.InRange(f.Number.Length, 4, room[f.Number[..f.Number.IndexOf(' ')]]));
        Assert.Equal(room.Values.Max(), flights.Max(f => f.Number.Length));
    }

    // ---- the pack ----

    [Fact]
    public void A_pack_survives_its_file()
    {
        var p = Pack(["A|SWR12|LFPG|A320|600|3,,-12:A321,x,?,0,1"], []);
        var q = FlightPack.Parse(System.Text.Encoding.UTF8.GetBytes(p.ToJson()), "LSXX")!;
        Assert.Equal(p.Flights, q.Rows.Select(FlightPack.Format1));
        Assert.True(q.Rows[0].Days[3]!.Value.Cancelled);
        Assert.Null(q.Rows[0].Days[4]!.Value.Delay);
        Assert.Null(q.Rows[0].Days[1]);
        Assert.Equal("A321", q.Rows[0].Days[2]!.Value.Type);
        Assert.Null(FlightPack.Parse(System.Text.Encoding.UTF8.GetBytes(p.ToJson()), "LSGG"));
    }

    [Theory]
    [InlineData("A|SWR12|LFPG|A320|1440|0,0,0,0,0,0,0")]
    [InlineData("A|SWR12|LFPG|A320|600|0,0")]
    [InlineData("X|SWR12|LFPG|A320|600|0,0,0,0,0,0,0")]
    [InlineData("A|SWR12|LFPG|A320|600|soon,0,0,0,0,0,0")]
    public void A_broken_row_is_no_pack(string row) => Assert.Null(FlightPack.Parse(System.Text.Encoding.UTF8.GetBytes(Pack([row]).ToJson())));

    [Fact]
    public void Rubbish_is_no_pack()
    {
        Assert.Null(FlightPack.Parse("{}"u8));
        Assert.Null(FlightPack.Parse("nothing"u8));
        Assert.Null(FlightPack.Unzip([1, 2, 3]));
        Assert.Null(FlightPack.Parse(System.Text.Encoding.UTF8.GetBytes(Pack(["A|SWR12|LFPG|A320|600|" + Daily], ["0:0:0:7f"]).ToJson())));
        Assert.Null(FlightIndex.Parse("[]"u8));
        Assert.Empty(FlightIndex.Parse("""{"version":1,"made":"2026-12-14T00:00:00Z","packs":{"../x":"00"}}"""u8)!.Packs);
    }

    // ---- times ----

    [Fact]
    public void Summer_and_winter_keep_the_local_hour()
    {
        var book = Book(Pack(["D|SWR12|LFPG|A320|600|" + Daily]));
        Assert.Equal(Utc(2026, 12, 21, 9, 0), Assert.Single(book.Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0))).Scheduled);
        Assert.Equal(Utc(2027, 7, 15, 8, 0), Assert.Single(book.Between(Utc(2027, 7, 15, 0, 0), Utc(2027, 7, 16, 0, 0))).Scheduled);
    }

    [Theory]
    [InlineData("Europe/Zurich", 2027, 3, 28, 8)]     // the day summer time starts: 10:00 is UTC+2 already
    [InlineData("Europe/Zurich", 2027, 10, 31, 9)]
    [InlineData("America/Toronto", 2027, 3, 14, 14)]
    [InlineData("America/Toronto", 2027, 11, 7, 15)]
    public void A_change_of_clocks_gives_each_flight_once(string zone, int y, int m, int d, int utcHour)
    {
        var book = Book(Pack(["D|SWR11|LFPG|A320|150|" + Daily, "D|SWR12|LFPG|A320|600|" + Daily], zone: zone));
        var day = book.Between(Utc(y, m, d, 0, 0), Utc(y, m, d, 0, 0).AddDays(1)).Where(f => f.Callsign == "SWR12").ToList();
        Assert.Equal(utcHour, Assert.Single(day).Scheduled.Hour);
        // the hour that is skipped or repeated still has its flight, once
        var night = book.Between(Utc(y, m, d, 0, 0).AddHours(-2), Utc(y, m, d, 12, 0)).Where(f => f.Callsign == "SWR11").ToList();
        Assert.Equal(night.Count, night.Select(f => f.Id).Distinct().Count());
        Assert.InRange(night.Count, 1, 2);
    }

    [Fact]
    public void A_late_flight_crosses_midnight()
    {
        var book = Book(Pack(["A|SWR12|LFPG|A320|1430|30,30,30,30,30,30,30"]));
        // Tuesday 00:20 local is Monday's 23:50
        var f = Assert.Single(book.Between(Utc(2026, 12, 21, 23, 15), Utc(2026, 12, 21, 23, 30)));
        Assert.Equal("LSXX-20261221-A-SWR12-1430", f.Id);
        Assert.Equal(new TimeOnly(23, 50), f.LocalScheduled);
        Assert.Equal(Utc(2026, 12, 21, 23, 20), f.Blocks);
        Assert.Contains(book.Board(FlightDirection.Arrival, Utc(2026, 12, 21, 23, 5), 3), x => x.Id == f.Id);
    }

    [Fact]
    public void The_week_repeats_and_an_overnight_aircraft_is_paired_over_its_seam()
    {
        // arrives Sunday 23:00, leaves Monday 06:00
        var book = Book(Pack(["A|SWR12|LFPG|A320|1380|,,,,,,0", "D|SWR13|LFPG|A320|360|0,,,,,,"], ["0:1:1:40"]));
        var night = book.Between(Utc(2026, 12, 27, 20, 0), Utc(2026, 12, 28, 8, 0));
        Assert.Equal(2, night.Count);
        Assert.Equal(night[1].Id, night[0].Turn);
        Assert.Equal(night[0].Id, night[1].Turn);
        Assert.Equal(night[0].Stand, night[1].Stand);
        Assert.Equal("SWR12", Assert.Single(book.OnStands(Utc(2026, 12, 28, 2, 0))).Callsign);
        Assert.Empty(book.OnStands(Utc(2026, 12, 29, 2, 0)));
    }

    // ---- what is known when ----

    [Fact]
    public void A_delay_is_known_before_the_time_and_not_from_the_start()
    {
        var f = Assert.Single(Book(Pack(["D|BAW12|EGLL|A320|600|45,,,,,,"])).Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)));
        Assert.Equal(f.Scheduled, f.EstimatedAt(f.Scheduled.AddHours(-5)));
        Assert.Equal(f.Blocks, f.EstimatedAt(f.Scheduled.AddMinutes(-20)));
        Assert.Equal(45, f.Delay);
        // the gate follows the aircraft, the desks the timetable
        Assert.Equal(f.Blocks.AddMinutes(-15), f.At(FlightEventKind.FinalCall));
        Assert.Equal(f.Scheduled.AddMinutes(-60), f.At(FlightEventKind.CheckInCloses));
    }

    [Fact]
    public void A_departure_and_an_arrival_go_through_their_states_in_order()
    {
        var book = Book(Pack(["D|BAW12|EGLL|A320|600|12,,,,,,", "A|BAW11|EGLL|A320|500|-8,,,,,,"]));
        foreach (var f in book.Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)))
        {
            var seen = new List<FlightStatus>();
            for (var t = f.Scheduled.AddHours(-6); t < f.Blocks.AddHours(2); t = t.AddMinutes(1))
                if (seen.Count == 0 || seen[^1] != f.StatusAt(t)) seen.Add(f.StatusAt(t));
            Assert.Equal(f.Arrives
                ? [FlightStatus.Scheduled, FlightStatus.Expected, FlightStatus.Landed, FlightStatus.Arrived, FlightStatus.Baggage]
                : [FlightStatus.Scheduled, FlightStatus.CheckIn, FlightStatus.GoToGate, FlightStatus.Boarding, FlightStatus.FinalCall, FlightStatus.GateClosed, FlightStatus.Departed, FlightStatus.Airborne], seen);
        }
    }

    [Fact]
    public void Events_come_once_whatever_the_steps()
    {
        var book = Book(Of("LSGG"));
        DateTime from = Utc(2026, 12, 21, 5, 0), to = from.AddHours(6);
        var whole = book.EventsBetween(from, to);
        var steps = new List<FlightEvent>();
        for (var t = from; t < to; t = t.AddMinutes(7)) steps.AddRange(book.EventsBetween(t, t.AddMinutes(7) < to ? t.AddMinutes(7) : to));
        Assert.True(whole.Count > 300);
        Assert.Equal(whole.Select(e => (e.Kind, e.At, e.Flight.Id)), steps.Select(e => (e.Kind, e.At, e.Flight.Id)));
    }

    [Fact]
    public void A_cancelled_flight_is_on_the_board_and_nowhere_else()
    {
        var book = Book(Pack(["D|SWR12|LFPG|A320|600|x,,,,,,"]));
        var f = Assert.Single(book.Board(FlightDirection.Departure, Utc(2026, 12, 21, 8, 0), 5));
        Assert.Equal(FlightStatus.Cancelled, f.StatusAt(Utc(2026, 12, 21, 8, 0)));
        Assert.Null(f.Stand);
        Assert.Empty(book.EventsBetween(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)));
    }

    // ---- stands ----

    static readonly AirportFacilities Small = new(
        [new("1", StandSize.C, true, "", ["1"]), new("2", StandSize.C, true, "", ["2"]), new("3", StandSize.E, false, "", [])],
        [new("1", "", BorderSide.Open, false), new("2", "", BorderSide.Controlled, false), new("9", "", null, true)], 6, 1, 3000);

    static StandJob Job(string key, double from, double to, StandSize size = StandSize.C, BorderSide side = BorderSide.Open) => new(key, from, to, size, "SWR", false, side, side);

    /// <summary>Two gates numbered alike (Zurich's A02) have a name of their own inside; the one on the door is what people read (#2977).</summary>
    [Fact]
    public void A_gate_is_called_as_its_door_says()
    {
        var site = new AirportFacilities([new("1", StandSize.C, true, "", ["A02#2"])], [new("A02", "x", null, true), new("A02#2", "", null, false, "A02")], 6, 1, 3000);
        Assert.Equal("A02#2", new StandPlanner(site).Place(Job("a", 0, 60)).Gate);
        var f = Assert.Single(Book(Pack(["D|SWR12|LFPG|A320|600|0,,,,,,"]), site).Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)));
        Assert.Equal(("1", "A02"), (f.Stand, f.Gate));
    }

    [Fact]
    public void Nobody_is_called_to_a_flight_that_has_no_gate()
    {
        var site = new AirportFacilities([new("1", StandSize.C, true, "", ["1"])], [new("1", "", null, false)], 6, 1, 3000);
        var f = Assert.Single(Book(Pack(["D|SWR12|KJFK|B77W|600|0,,,,,,"]), site).Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)));
        Assert.Null(f.Stand);
        Assert.Null(f.Gate);
        var seen = new List<FlightStatus>();
        for (var t = f.Scheduled.AddHours(-6); t < f.Blocks.AddHours(2); t = t.AddMinutes(1))
            if (seen.Count == 0 || seen[^1] != f.StatusAt(t)) seen.Add(f.StatusAt(t));
        Assert.Equal([FlightStatus.Scheduled, FlightStatus.CheckIn, FlightStatus.Scheduled, FlightStatus.Departed, FlightStatus.Airborne], seen);
    }

    [Fact]
    public void A_flight_goes_to_a_gate_on_its_side_of_the_border()
    {
        var p = new StandPlanner(Small);
        Assert.Equal(("1", "1"), (p.Place(Job("a", 0, 60)).Stand, p.Place(Job("z", 200, 260)).Gate));
        Assert.Equal("2", p.Place(Job("b", 0, 60, side: BorderSide.Controlled)).Gate);
    }

    [Fact]
    public void A_wide_body_needs_a_wide_stand_and_a_bus_gate_there()
    {
        var p = new StandPlanner(Small);
        var a = p.Place(Job("a", 0, 60, StandSize.E));
        Assert.Equal(("3", "9"), (a.Stand, a.Gate));
        Assert.Null(p.Place(Job("b", 30, 90, StandSize.E)).Stand);          // the only one is taken
        Assert.Null(p.Place(Job("c", 65, 90, StandSize.E)).Stand);          // free for five minutes only
        Assert.Equal("3", p.Place(Job("d", 70, 90, StandSize.E)).Stand);
        Assert.Null(p.Place(Job("e", 300, 360, StandSize.F)).Stand);
    }

    [Theory, MemberData(nameof(Icaos))]
    public void One_aircraft_on_a_stand_at_a_time(string icao)
    {
        var plan = new PackPlan(Of(icao), FacilityRule.For(Of(icao)));
        double week = plan.Pack.Days * 1440;
        int without = 0;
        foreach (var g in plan.AllStays.GroupBy(s => plan.PlacedAt(s.In.Is ? s.In : s.Out).Stand))
        {
            if (g.Key is null) { without = g.Count(); continue; }
            var l = g.OrderBy(s => s.Job.From).ToList();
            var stand = plan.Site.Stands.Single(s => s.Ref == g.Key);
            for (int i = 0; i < l.Count; i++)
            {
                Assert.True(l[i].Job.Size <= stand.Size);
                double next = i + 1 < l.Count ? l[i + 1].Job.From : l[0].Job.From + week;
                Assert.True(next - l[i].Job.To >= StandPlanner.Buffer - 1e-6 || l.Count == 1, $"{icao} stand {g.Key}: {l[i].Job} then {next}");
            }
        }
        // the facilities are sized by the peak, so nearly nobody waits
        Assert.True(without <= plan.AllStays.Count / 200, $"{without} of {plan.AllStays.Count} without a stand");
    }

    [Fact]
    public void A_parked_aircraft_keeps_its_stand_when_the_schedule_moves()
    {
        var first = new DateOnly(2026, 12, 21);
        FlightPack Live(string late, DateTime asOf) => Pack(["A|SWR10|LFPG|A320|600|0", $"A|SWR12|LFPG|A320|605|{late}", "D|SWR11|LFPG|A320|700|?"], ["0:2:0:1"], FlightSource.Live, days: 1, first: first, asOf: asOf);
        var one = Small with { Stands = [Small.Stands[0], Small.Stands[1] with { Gates = ["1"] }] };
        var before = new PackPlan(Live("0", Utc(2026, 12, 21, 9, 10)), one);
        var parked = before.Parked(Utc(2026, 12, 21, 9, 10));
        Assert.Equal(2, parked.Count);
        // now the second turns out to have come first: planned afresh they would swap
        var after = new PackPlan(Live("-20", Utc(2026, 12, 21, 9, 15)), one, null, FlightLibrary.ReadPins(FlightLibrary.WritePins(parked)));
        for (int r = 0; r < 2; r++) Assert.Equal(before.PlacedAt(new Leg(r, 0)).Stand, after.PlacedAt(new Leg(r, 0)).Stand);
    }

    [Fact]
    public void Desks_are_the_airlines_own_and_never_past_the_last()
    {
        var pack = Of("LSZH");
        var zones = new DeskZones(pack, 60);
        var swiss = zones.Of("SWR");
        Assert.Equal(1, swiss.First);
        Assert.True(swiss.Count > 4);
        foreach (string a in pack.Rows.Select(r => FlightRules.Seller(r.Callsign[..3])).Distinct())
        {
            var z = zones.Of(a);
            Assert.True(z.First >= 1 && z.Count >= 1 && z.First + z.Count - 1 <= 60);
            Assert.True(a == "SWR" || z.First > swiss.Count);
        }
    }

    // ---- live over recorded, and nothing at all ----

    [Fact]
    public void Live_days_replace_the_recorded_ones_and_only_those()
    {
        var week = Pack(["D|SWR12|LFPG|A320|600|" + Daily]);
        var live = Pack(["D|SWR99|LFPG|A320|660|25,?"], source: FlightSource.Live, days: 2, first: new DateOnly(2026, 12, 22), asOf: Utc(2026, 12, 22, 11, 0));
        var l = Book(week, live: live).Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 25, 0, 0));
        Assert.Equal(["SWR12", "SWR99", "SWR99", "SWR12"], l.Select(f => f.Callsign));
        Assert.Equal(25, l[1].Delay);
        Assert.Equal(l[1].Blocks, l[1].EstimatedAt(l[1].Scheduled.AddHours(-9)));   // live: known as soon as told
        Assert.Equal(0, l[2].Delay);
    }

    [Fact]
    public void An_airport_nobody_records_gets_a_schedule_by_rule()
    {
        var lib = new FlightLibrary(Shipped);
        lib.SetSite(Home, "Europe/Zurich", Small);
        var clock = new FlightClock(FlightClockMode.Real, null, Monday, []);
        var day = lib.Book("LSXX", clock)!.Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0));
        Assert.InRange(day.Count, 12, 24);   // three stands, four aircraft each, there and back
        Assert.All(day, f => Assert.True(f.Source == FlightSource.Rules && f.Aircraft.Size <= StandSize.E && f.Aircraft.Runway <= 3000));
        Assert.All(day, f => Assert.InRange(f.LocalScheduled.Hour, 5, 23));
        var twin = new FlightLibrary(Shipped);
        twin.SetSite(Home, "Europe/Zurich", Small);
        Assert.Equal(day, twin.Book("LSXX", clock)!.Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)));
        // a short runway sees no jets
        lib.SetSite(Home, "Europe/Zurich", Small with { RunwayMetres = 1450 });
        Assert.All(lib.Book("LSXX", clock)!.Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 22, 0, 0)), f => Assert.True(f.Aircraft.Runway <= 1450));
        Assert.Null(lib.Book("KJFK", clock));
    }

    // ---- the recorded weeks ----

    [Theory, MemberData(nameof(Icaos))]
    public void The_recorded_weeks_have_names_and_places_for_everything(string icao)
    {
        var pack = Of(icao);
        Assert.Equal(FlightSource.Recorded, pack.Source);
        Assert.Contains("ODbL", pack.Licence);
        var l = Book(pack).Between(Utc(2026, 12, 21, 0, 0), Utc(2026, 12, 28, 0, 0));
        Assert.True(l.Count > (icao == "CYXU" ? 50 : 2000));
        Assert.All(l, f => Assert.True(f.Other.City.Length > 0 && f.Airline.Name.Length >= 3 && f.Other.Iata.Length == 3 && f.Other.Icao != icao));
        Assert.All(l, f => Assert.Equal(0, f.Scheduled.Minute % 5));
    }

    [Fact]
    public void Peers_agree_whatever_they_asked_before()
    {
        var clock = new FlightClock(FlightClockMode.Game, null, Monday, [new(0, 600, 24), new(100, 5000, 0), new(130, 5000, 1440)]);
        FlightLibrary a = new(Shipped), b = new(Shipped);
        DateTime from = GameTimeline.Instant(200), to = GameTimeline.Instant(320);
        foreach (string icao in new[] { "CYXU", "LSGG", "LSZH" })
            foreach (var c in new[] { clock, clock with { Mode = FlightClockMode.Real } })
            {
                a.ClockChanged();
                b.ClockChanged();
                for (int m = 0; m < 200; m += 13) a.Book(icao, c)!.Board(FlightDirection.Arrival, GameTimeline.Instant(m), 5);
                Assert.Equal(b.Book(icao, c)!.Between(from, to), a.Book(icao, c)!.Between(from, to));
            }
    }

    // ---- the game's clock ----

    [Theory, MemberData(nameof(Icaos))]
    public void A_short_day_leaves_no_airport_empty(string icao)
    {
        foreach (double day in new[] { 24.0, 48, 60, 2, 0 })
            for (int start = 6; start < 22; start += 5)
            {
                var plan = new PackPlan(Of(icao), FacilityRule.For(Of(icao)));
                var book = new FlightPlanBook(plan.Pack.Airport, plan.Site, new GameTimeline(plan, [new SkyAnchor(0, start * 60, day)], icao == "CYXU" ? -360 : 0));
                int seen = book.Between(GameTimeline.Instant(0), GameTimeline.Instant(3 * 1440)).Count(f => !f.Cargo);
                Assert.True(seen > 0 || day == 0, $"nothing in three days of play, day of {day} min from {start} h");
            }
    }

    static GameTimeline Game(string icao, params SkyAnchor[] sky)
    {
        var clock = new FlightClock(FlightClockMode.Game, null, Monday, sky);
        var plan = new PackPlan(Of(icao), FacilityRule.For(Of(icao)));
        return new(plan, sky, clock.SkyToLocal(plan.Zone));
    }

    [Theory]
    [InlineData("LSZH", 24)]
    [InlineData("LSZH", 1440)]
    [InlineData("LSZH", 0)]
    [InlineData("CYXU", 24)]
    public void Arrivals_are_of_the_skys_hour_at_a_real_hours_rate(string icao, double minutesPerDay)
    {
        var t = Game(icao, new SkyAnchor(0, 14 * 60, minutesPerDay));
        double shift = icao == "CYXU" ? -360 : 0;
        int count = 0;
        // an arrival of the week belongs to the sky's hour when it is due
        foreach (var f in t.Around(GameTimeline.Instant(0), GameTimeline.Instant(24)).Where(f => f.Arrives && f.Scheduled >= GameTimeline.Instant(0) && f.Scheduled < GameTimeline.Instant(24)))
        {
            double sim = (f.Scheduled - DateTime.UnixEpoch).TotalMinutes;
            double sky = 14 * 60 + shift + (minutesPerDay > 0 ? sim * 1440 / minutesPerDay : 0);
            double off = Math.Abs(((f.LocalScheduled.ToTimeSpan().TotalMinutes - sky + 720) % 1440 + 1440) % 1440 - 720);
            Assert.True(off <= (minutesPerDay == 1440 ? 2 : 180), $"{f.Id} at {f.LocalScheduled}, the sky at {sky / 60 % 24:F1}");
            count++;
        }
        if (icao == "LSZH") Assert.InRange(count, 2, 25);   // 290 arrivals a day are 5 in 24 minutes, 10 at a peak
    }

    [Fact]
    public void Game_time_puts_one_aircraft_on_a_stand_too()
    {
        var t = Game("LSGG", new SkyAnchor(0, 600, 24));
        var stays = t.Around(GameTimeline.Instant(0), GameTimeline.Instant(3000)).DistinctBy(f => f.Id).Where(f => f.Stand != null).ToList();
        var by = stays.ToDictionary(f => f.Id);
        var spans = stays.Where(f => f.Arrives || f.Turn is null || !by.ContainsKey(f.Turn)).Select(f => (f.Stand, From: f.Arrives ? f.Blocks : f.Blocks.AddMinutes(-1),
            To: f.Arrives ? f.Turn is { } o && by.TryGetValue(o, out var d) ? d.Blocks : f.Blocks.AddMinutes(1) : f.Blocks)).ToList();
        Assert.True(spans.Count > 200);
        foreach (var g in spans.GroupBy(s => s.Stand))
        {
            var l = g.OrderBy(s => s.From).ToList();
            for (int i = 1; i < l.Count; i++) Assert.True(l[i].From >= l[i - 1].To, $"stand {g.Key}: {l[i - 1]} {l[i]}");
        }
    }

    [Fact]
    public void Setting_the_hour_leaves_the_flights_already_picked()
    {
        var clock = new FlightClock(FlightClockMode.Game, null, Monday, []).Watch(0, 10, 24);
        Assert.Same(clock, clock.Watch(7, 17, 24));        // the sky ran on as said
        var set = clock.Watch(60, 3, 24);                  // /time set 3
        Assert.Equal(2, set.Sky.Count);
        List<string> Before(FlightClock c) => Game("LSZH", [.. c.Sky]).Around(GameTimeline.Instant(0), GameTimeline.Instant(50)).Where(f => f.Arrives && f.Scheduled < GameTimeline.Instant(60)).Select(f => f.Id + f.Stand).ToList();
        Assert.Equal(Before(clock), Before(set));
        Assert.NotEmpty(Before(set));
    }

    // ---- the words ----

    [Fact]
    public void The_command_takes_an_airport_and_a_way_in_any_order()
    {
        var lib = new FlightLibrary(Shipped);
        Assert.True(FlightsText.TryParse(["dep", "gva"], lib.FindAirport, out var a, out var way, out _));
        Assert.Equal(("LSGG", FlightDirection.Departure), (a!.Icao, way));
        Assert.False(FlightsText.TryParse(["JFK"], lib.FindAirport, out _, out _, out string error));
        Assert.Contains("JFK", error);
        var now = Utc(2026, 12, 22, 13, 30);
        string[] l = FlightsText.Reply(lib.Book("LSGG", new FlightClock(FlightClockMode.Real, null, Monday, []))!, now, FlightClockMode.Real);
        Assert.Equal(18, l.Length);
        Assert.StartsWith("Geneva (GVA) arrivals (a recorded week)", l[0]);
    }

    [Theory]
    [InlineData("SWR1013", "1013", false)]
    [InlineData("ACA007", "7", false)]
    [InlineData("SWR12K", null, true)]
    public void A_callsign_gives_a_number(string callsign, string? number, bool inferred)
    {
        var n = FlightRules.Number(callsign);
        Assert.Equal(inferred, n.Inferred);
        if (number != null) Assert.Equal(number, n.Number);
        Assert.Equal(n, FlightRules.Number(callsign));
    }

    [Fact]
    public void The_border_is_the_countries_not_the_airports()
    {
        Assert.Equal(BorderSide.Open, FlightRules.Border("CH", "FR"));
        Assert.Equal(BorderSide.Controlled, FlightRules.Border("CH", "GB"));
        Assert.Equal(BorderSide.Open, FlightRules.Border("CA", "CA"));
        Assert.Equal(BorderSide.Controlled, FlightRules.Border("CA", "US"));
    }
}
