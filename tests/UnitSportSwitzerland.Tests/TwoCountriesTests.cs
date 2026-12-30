using System.Reflection;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>A terminal with a sector of a second country (#3027): its end of the building, its flights, boards and passengers.</summary>
[Collection(UnitSport.Tests.FixtureWorld.Collection)]
public class TwoCountriesTests(ITestOutputHelper log)
{
    private static readonly DateTime Day = new(2027, 7, 15, 2, 0, 0, DateTimeKind.Utc);
    private static TerminalPlan Plan => PlannedTerminals.Airport("LSGG").Terminals.Single(t => t.Plan?.Second != null).Plan!;

    private static readonly Lazy<(AirportFacilities Site, FlightPlanBook Book)> Flown = new(() =>
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport("gva")!;
        var fac = SiteFacilities.Of(PlannedTerminals.Airport("LSGG").Site, airport)!;
        library.SetSite(airport, fac.Zone, fac.Facilities);
        return (fac.Facilities, library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(Day), []))!);
    });

    [Fact]
    public void Only_an_airport_of_two_countries_has_a_sector()
    {
        Assert.Equal("FR", SecondCountry.At("LSGG")!.Country);
        Assert.Equal("CH", SecondCountry.At("LFSB")!.Country);
        foreach (string code in new[] { "LSZH", "CYXU" })
        {
            var (site, made) = PlannedTerminals.Airport(code);
            Assert.Null(SecondCountry.At(code));
            Assert.Empty(TerminalPlace.Sector(site));
            Assert.All(made, t => Assert.True(t.Plan?.Second == null && t.Plan?.Zones.Exists(z => z.Land != null) != true));
        }
        Assert.Empty(TerminalPlace.Sector(FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000))));
    }

    [Fact]
    public void Its_gates_are_those_of_a_letter_of_their_own_at_one_end()
    {
        var (site, made) = PlannedTerminals.Airport("LSGG");
        var sector = TerminalPlace.Sector(site);
        var plan = Plan;
        var its = plan.Gates.Where(g => plan.Zones[g.Zone].Land != null).ToList();
        log.WriteLine(string.Join(" ", its.Select(g => $"{g.Ref}{(g.Contact ? "" : " (bus)")}")));
        Assert.Equal(sector.Order(), its.Select(g => g.Stand).Order());
        Assert.Contains(its, g => g.Contact);
        string letter = Assert.Single(its.Select(g => TerminalNames.Split(g.Ref).Letters).Distinct());
        Assert.DoesNotContain(plan.Gates.Except(its), g => TerminalNames.Split(g.Ref).Letters == letter);
        // one building of the airport has it, the same every time
        Assert.Single(made, t => t.Plan?.Second != null);
        Assert.Equal(plan.Fingerprint(), TerminalPlanner.Plan(made.Single(t => t.Plan == plan).Place.Input, out _)!.Fingerprint());
    }

    [Fact]
    public void Each_part_is_a_terminal_and_only_the_doors_between_them_join_them()
    {
        var plan = Plan;
        Assert.Empty(TerminalCheck.Problems(plan));
        // desks, belts and entrances are counted through the building, none twice
        foreach (var kind in new[] { AnchorKind.Belt, AnchorKind.Lane })
            Assert.Equal(plan.Of(kind).Count(), plan.Of(kind).Select(a => a.Ref).Distinct().Count());
        var desks = plan.Anchors.Where(a => a.Kind is AnchorKind.Desk or AnchorKind.BagDrop).ToList();
        Assert.Equal(desks.Count, desks.Select(a => a.Ref).Distinct().Count());
        // the sector knows no passports: all its flights stay inside the country
        Assert.DoesNotContain(plan.Zones, z => z.Land != null && z.Access == Access.International);
        foreach (var d in plan.Doors.Where(d => d.Ref == TerminalPlan.Between))
            Assert.True(plan.Zones[d.From].Land == null && plan.Zones[d.To].Land == "FR" && d.Width >= 3);
        Assert.Equal(2, plan.Doors.Count(d => d.Ref == TerminalPlan.Between));
    }

    /// <summary>The rule needs no airport: any terminal large enough gets a sector where it is told of one, at either end; a small one stays whole and says why.</summary>
    [Theory]
    [InlineData("LSGG", true)]
    [InlineData("CYXU", false)]
    [InlineData("TSTA", false)]
    [InlineData("TSTA", true)]
    public void Any_terminal_can_have_one_at_either_end(string code, bool other)
    {
        var place = code == "TSTA" ? Assert.Single(TerminalPlace.Of(FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000))))
            : PlannedTerminals.Airport(code).Terminals.Select(t => t.Place).Where(p => p.Input.Role == TerminalRole.Main && p.Input.Stands.Count(s => s.Contact) > 2).MaxBy(p => p.Outline.Area)!;
        var whole = TerminalPlanner.Plan(place.Input with { Second = null }, out _)!;
        // the outermost gates of the plan at this end
        var along = whole.Gates.Where(g => g.Contact).OrderBy(g => whole.Doors[g.Door].At.X * (other ? -1 : 1)).Select(g => g.Stand).ToList();
        var its = along.Take(Math.Max(1, along.Count / 8)).ToHashSet();
        var plan = TerminalPlanner.Plan(place.Input with { Second = new SecondCountry("FR", StreetLanguage.French, "CH"), Stands = [.. place.Input.Stands.Select(s => s with { Second = its.Contains(s.Ref) })] }, out string why);
        Assert.True(plan != null, why);
        log.WriteLine($"{code} {place.Terminal.Id}: {(plan!.Second != null ? $"{plan.Zones.Count(z => z.Land != null)} zones, {plan.Zones.Where(z => z.Land != null && z.IsHall).Sum(z => z.Area):f0} m²" : string.Join("; ", plan.Notes.Where(n => n.Contains("sector"))))}");
        Assert.Equal(TerminalCheck.Problems(whole), TerminalCheck.Problems(plan));
        if (plan.Second == null) Assert.Contains(plan.Notes, n => n.StartsWith("no sector of FR", StringComparison.Ordinal));
        else Assert.Equal(its.Order(), plan.Gates.Where(g => plan.Zones[g.Zone].Land != null).Select(g => g.Stand).Order());
    }

    [Fact]
    public void Made_up_terminals_get_a_sound_one_or_stay_whole()
    {
        var said = new System.Collections.Concurrent.ConcurrentBag<(int Seed, string? Bad, string Why)>();
        Parallel.For(0, 60, seed =>
        {
            var input = TerminalSamples.Random(seed);
            if (TerminalPlanner.Plan(input, out _) is not { } whole || TerminalCheck.Problems(whole).Count > 0) return;
            var along = whole.Gates.Where(g => g.Contact).OrderBy(g => whole.Doors[g.Door].At.X * (seed % 2 == 0 ? 1 : -1)).Select(g => g.Stand).ToList();
            if (along.Count < 4) return;
            var its = along.Take(Math.Max(1, along.Count / 8)).ToHashSet();
            var plan = TerminalPlanner.Plan(input with { Second = new SecondCountry("FR", StreetLanguage.French, "CH"), Stands = [.. input.Stands.Select(s => s with { Second = its.Contains(s.Ref) })] }, out string why);
            var bad = plan == null ? [why] : TerminalCheck.Problems(plan);
            said.Add((seed, bad.Count > 0 ? string.Join("; ", bad) : null, plan?.Second != null ? "" : plan?.Notes.Find(n => n.StartsWith("no sector", StringComparison.Ordinal)) ?? "?"));
        });
        log.WriteLine($"{said.Count(s => s.Why.Length == 0)} of {said.Count} have a sector; " + string.Join("; ", said.Where(s => s.Why.Length > 0).GroupBy(s => s.Why).Select(g => $"{g.Count()} {g.Key}")));
        Assert.True(said.All(s => s.Bad == null), string.Join("\n", said.Where(s => s.Bad != null).OrderBy(s => s.Seed).Select(s => $"{s.Seed}: {s.Bad}")));
        Assert.Contains(said, s => s.Why.Length == 0);
    }

    [Fact]
    public void Flights_inside_the_second_country_go_there_and_the_others_do_not()
    {
        var (site, book) = Flown.Value;
        var sector = site.Stands.Where(s => s.Land != null).Select(s => s.Ref).ToHashSet();
        Assert.All(site.Gates.Where(g => g.Land != null), g => Assert.Equal(BorderSide.Open, g.Side));
        int inside = 0, there = 0, others = 0, strays = 0, leave = 0, leaveThere = 0;
        for (int d = 0; d < 7; d++)
            foreach (var f in book.Between(Day.AddDays(d), Day.AddDays(d + 1)).Where(f => !f.Cargo && !f.Cancelled && f.Stand != null))
                if (f.Other.Country == "FR") { inside++; if (sector.Contains(f.Stand!)) there++; if (!f.Arrives) { leave++; if (sector.Contains(f.Stand!)) leaveThere++; } }
                else { others++; if (sector.Contains(f.Stand!)) strays++; }
        log.WriteLine(string.Join(" ", site.Stands.Where(s => s.Land != null).Select(s => $"{s.Ref}/{s.Size}/{(s.Contact ? "contact" : "bus")}")));
        log.WriteLine($"{there} of {inside} flights inside France at its gates; {strays} of {others} others there; {leaveThere} of {leave} departures");
        // (an aircraft from France that goes on elsewhere stands where it leaves from; and its stands are few)
        Assert.True(leave > 30 && leaveThere >= leave * 0.6 && there >= inside * 0.5 && strays <= others * 0.03, $"{leaveThere} of {leave}, {there} of {inside}, {strays} of {others}");
    }

    [Fact]
    public void Its_boards_have_its_flights_and_its_name_in_its_language()
    {
        var plan = Plan;
        var book = Flown.Value.Book;
        var place = InfoPlace.Of(plan);
        var lang = InfoWords.Languages(StreetLanguage.French);
        Assert.True(place.SectorDesks > 0 && place.SectorBelts > 0 && place.SectorDesks < place.Desks && place.SectorBelts < place.Belts);
        var board = plan.Of(AnchorKind.Board).First(a => plan.Zones[a.Zone].Land != null && InfoBoard.Of(a.Ref).Table == FlightDirection.Departure);
        var sheet = InfoBoard.Of(plan, board).Sheet(book, place, Day.AddHours(8), FlightClockMode.Real, lang);
        Assert.Contains("Secteur France", sheet.Rows[0][0].Text);
        var french = book.Between(Day, Day.AddDays(1)).Where(f => f.Other.Country == "FR").Select(f => f.Other.City).ToHashSet();
        Assert.All(sheet.Rows.Skip(2).Where(r => r.Length > 2), r => Assert.Contains(r[1].Text, french));
        foreach (var f in book.Between(Day, Day.AddDays(1)).Where(f => !f.Cargo))
        {
            bool second = f.Other.Country == "FR";
            if (f.Arrives) Assert.Equal(f.Stand != null && plan.Gates.Exists(g => g.Stand == f.Stand && plan.Zones[g.Zone].Land == "FR"), place.IsSectorBelt(place.Belt(f)));
            else if (f.Desks > 0) Assert.Equal((!second, second), (place.Takes(f, 1, place.Desks - place.SectorDesks), place.Takes(f, place.Desks - place.SectorDesks + 1, place.Desks)));
        }
        var said = new Announcer(lang, place).Round(book, Day.AddHours(5), FlightClockMode.Real).Concat(new Announcer(lang, place).Round(book, Day.AddHours(9), FlightClockMode.Real)).ToList();
        for (var t = Day.AddHours(3); t < Day.AddHours(16); t = t.AddMinutes(5)) said.AddRange(new Announcer(lang, place).Round(book, t, FlightClockMode.Real));
        Assert.Contains(said, a => a.Call == InfoCall.Boarding && a.Lines[0].Text.Contains("Secteur France") && a.Lines[1].Text.Contains("French sector"));
        Assert.Contains(said, a => a.Call == InfoCall.Belt && a.Lines[0].Text.Contains("Secteur France"));
        // the other way round: German first in a Swiss sector on French ground
        Assert.Equal([StreetLanguage.German, StreetLanguage.English], InfoWords.Languages(lang, SecondCountry.At("LFSB")));
        Assert.Equal("Swiss sector", InfoWords.Sector("CH", StreetLanguage.English));
        Assert.Equal("Sektor Schweiz", InfoWords.Sector("CH", StreetLanguage.German));
    }

    [Fact]
    public void Its_signs_lead_to_its_own_desks_belts_and_street_and_over_the_border()
    {
        var plan = Plan;
        var ways = new WayPlan(plan);
        Assert.Empty(ways.Notes);
        var lost = new List<string>();
        foreach (var (level, at, from) in ways.Starts())
            foreach (var t in ways.Targets.Where(t => WayPlan.Wanted(from, t, ways.LandAt(level, at))))
                if (WayReader.Find(ways, level, at, t.Id) is { Found: false } trip) lost.Add($"{from} at {at} to {t.Kind} {t.Ref} {t.Land}: {trip.Why}");
        Assert.True(lost.Count == 0, string.Join("\n", lost));
        // each side tells where the other is
        Assert.Contains(ways.Signs, s => ways.LandAt(s.Level, s.At) == null && s.Rows.Exists(r => r.Sector == "FR"));
        Assert.Contains(ways.Signs, s => ways.LandAt(s.Level, s.At) == "FR" && s.Rows.Exists(r => r.Sector == "CH"));
        Assert.Contains(NameSigns.Of(ways), n => n.Ref == "land FR");
        Assert.Contains(NameSigns.Of(ways), n => n.Ref == "land CH");
        // before the door between the two check-in halls its own sign is the only one that says so
        var door = NameSigns.Of(ways).First(n => n.Ref == "land FR" && plan.Zones[plan.ZoneAt(n.Level, n.At, patches: false)].Access == Access.Landside);
        Assert.DoesNotContain(ways.Signs, s => s.AtBorder && s.Behind >= 0);
        Assert.DoesNotContain(ways.Signs, s => !s.AtBorder && s.Behind < 0 && s.Level == door.Level && s.Faces.Dot(door.Faces) > 0.7f && s.At.DistanceTo(door.At) < 6 && s.Rows.TrueForAll(r => r.Sector == "FR"));
    }

    /// <summary>Who lands finds the bags where the signs lead: in the part the gate is in, wherever the flight comes from.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Bag_board_crowd_and_signs_agree_where_a_flight_comes_in(bool french, bool atSector)
    {
        var plan = Plan;
        var place = InfoPlace.Of(plan);
        var ways = new WayPlan(plan);
        var places = new CrowdPlaces(plan);
        string? land = atSector ? "FR" : null;
        TerminalGate? GateOf(Flight f) => plan.Gates.Find(g => g.Stand == f.Stand);
        var landed = Flown.Value.Book.Between(Day, Day.AddDays(7)).Where(f => f is { Arrives: true, Cargo: false, Cancelled: false, Belt: > 0, Stand: not null } && f.Other.Country == "FR" == french
            && GateOf(f) is { } g && plan.Zones[g.Zone].Land == land).ToList();
        log.WriteLine($"{landed.Count} flights, french {french}, at the sector's gates {atSector}");
        Assert.NotEmpty(landed);
        foreach (var f in landed.Take(6))
        {
            var door = plan.Doors[GateOf(f)!.Door];
            // the belt the board, the voice and a player's own bag have
            int number = place.Belt(f);
            Assert.Equal(number, place.Belt(f.Belt, place.InSector(f.Stand, f.Gate)));
            var belt = plan.Of(AnchorKind.Board).Single(a => a.Ref == $"belt {number}");
            Assert.Equal(land, plan.Zones[belt.Zone].Land);
            // the signs from that very gate
            var at = door.At - door.Out * 1.2f;
            var goal = Assert.Single(ways.Targets, t => t.Kind == WayKind.Reclaim && WayPlan.Wanted(WayKind.Gate, t, ways.LandAt(door.Level, at)));
            Assert.Equal(land, goal.Land);
            var trip = WayReader.Find(ways, door.Level, at, goal.Id);
            Assert.True(trip.Found, trip.Why);
            // the sector's table of arrivals has it, or not
            var table = InfoBoards.Table(Flown.Value.Book, place, FlightDirection.Arrival, f.Blocks.AddMinutes(-1), FlightClockMode.Real, InfoWords.Languages(StreetLanguage.French), sector: true);
            if (!atSector) Assert.DoesNotContain(table.Rows.Skip(2), r => r.Length > 3 && r[3].Text == f.Number);
            // the crowd: the belt's own part, and out by its street door
            var start = f.Blocks.AddHours(-1);
            var flight = CrowdFlight.Of(f, plan, start)!;
            Assert.Equal(atSector, flight.Second);
            var out_ = CrowdPlan.Of(places, [flight], 0, 4 * 60 * CrowdFlight.Minute).People.Where(p => p.Role != CrowdRole.Staff && p.Done).ToList();
            Assert.NotEmpty(out_);
            foreach (var k in out_.Select(p => p.Track.Keys[^1]))
                Assert.Equal(land, plan.Zones[plan.Doors.Where(d => d.Kind == DoorKind.Entrance).MinBy(d => d.At.DistanceTo(new Godot.Vector2(k.X, k.Z)))!.From].Land);
        }
    }

    [Fact]
    public void Its_passengers_use_its_desks_lanes_and_belts()
    {
        var plan = Plan;
        var places = new CrowdPlaces(plan);
        var other = places.Other!;
        Assert.All(other.Desks.Concat(other.Lanes), s => Assert.Equal("FR", plan.Zones[s.Anchor.Zone].Land));
        Assert.All(places.Desks.Concat(places.Lanes), s => Assert.Null(plan.Zones[s.Anchor.Zone].Land));
        Assert.All(places.Gates, g => Assert.True(g.Reached && g.Leaves, g.Gate.Ref));
        // to all of them from its street; who lands leaves by its belts from its own, and from another but where a stairwell of theirs leads to the others' belts (#3327)
        var ofOther = other.Gates.Where(g => plan.Zones[g.Gate.Zone].Access != Access.International).ToList();
        Assert.All(ofOther, g => Assert.True(g.Reached && (g.Leaves || plan.Zones[g.Gate.Zone].Land == null && plan.LandingOf(g.Gate) != null), g.Gate.Ref));
        Assert.Contains(ofOther, g => plan.Zones[g.Gate.Zone].Land == "FR");
        const int hour = 60 * CrowdFlight.Minute;
        var flights = Flown.Value.Book.Between(Day.AddHours(-CrowdPlan.HoursBefore), Day.AddHours(12 + CrowdPlan.HoursAfter)).Select(f => CrowdFlight.Of(f, plan, Day)).OfType<CrowdFlight>().ToList();
        var crowd = CrowdPlan.Of(places, flights, 4 * hour, 12 * hour);
        var second = flights.Where(f => f.Second && other.Serves(f)).Select(f => f.Id).ToHashSet();
        var people = crowd.People.Where(p => p.Role != CrowdRole.Staff && p.Done).ToList();
        int own = 0;
        foreach (var p in people.Where(p => second.Contains(p.Flight)))
        {
            own++;
            // in by its street door, or out of it
            var k = p.Role == CrowdRole.Departs ? p.Track.Keys[0] : p.Track.Keys[^1];
            if (p.Role == CrowdRole.Departs && p.Track.Keys[0].T <= 4 * hour) continue;
            var door = plan.Doors.Where(d => d.Kind == DoorKind.Entrance).MinBy(d => d.At.DistanceTo(new Godot.Vector2(k.X, k.Z)))!;
            Assert.Equal("FR", plan.Zones[door.From].Land);
        }
        log.WriteLine($"{own} of {people.Count} through the sector");
        Assert.True(own > 30, $"{own}");
        // the same people whatever was asked before
        Assert.Equal(crowd.Fingerprint(), CrowdPlan.Of(new CrowdPlaces(plan), flights, 4 * hour, 12 * hour).Fingerprint());
    }
}
