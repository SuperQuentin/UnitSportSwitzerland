using UnitSport.Airports.Ramp;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>An airport's terminals as one (#2965): who waits where for a bus, and where a dock's passengers check in.</summary>
public class TerminalAirportTests
{
    [Fact]
    public void Remote_stands_are_shared_by_the_terminals_with_bus_gates()
    {
        var made = PlannedTerminals.Airport("LSZH").Terminals;
        var site = made[0].Place.Site;
        var served = made.SelectMany(t => t.Place.Input.Stands.Select(s => (s.Ref, t.Place.Terminal.Id, s.Contact))).ToList();
        Assert.Equal(served.Count, served.Select(s => s.Ref).Distinct().Count());
        int remote = served.Count(s => !s.Contact);
        // (not a dock whose walls no bus gets to, as E here: #3082)
        var walls = BusWalls.Of(site);
        var bus = site.Gates.Where(g => g.Stand == null && walls.ContainsKey(g.Terminal)).GroupBy(g => g.Terminal).ToDictionary(g => g.Key, g => g.Count());
        int all = bus.Values.Sum();
        Assert.True(remote > 20 && bus.Count > 3);
        foreach (var t in made)
        {
            int mine = served.Count(s => !s.Contact && s.Id == t.Place.Terminal.Id), gates = bus.GetValueOrDefault(t.Place.Terminal.Id);
            // no more than its part of them, and none left out
            Assert.InRange(mine, gates > 0 ? remote * gates / all / 2 : 0, gates > 0 ? remote * gates / all + 1 : remote / 4);
        }
        // Terminal 1 has no gate of its own: who checks in there flies from its docks
        var one = made.Single(t => t.Place.Terminal.Id == "A").Plan!;
        Assert.Empty(one.Gates);
        Assert.NotEmpty(one.Stations);
    }

    [Fact]
    public void A_dock_without_a_street_sends_its_passengers_through_the_terminals_that_have_one()
    {
        var made = PlannedTerminals.Airport("LSZH").Terminals;
        float docks = made.Where(t => t.Place.Input.Role == TerminalRole.Satellite).Sum(t => t.Place.Input.Stands.Sum(s => TerminalNorms.Passengers(s.Seats)));
        var mains = made.Where(t => t.Place.Input.Role == TerminalRole.Main).ToList();
        Assert.True(docks > 5000);
        Assert.Equal(docks, mains.Sum(t => t.Place.Input.Through), docks * 0.01f);
        Assert.All(made.Except(mains), t => Assert.Equal(0, t.Place.Input.Through));
        // an airport of one terminal has nobody else's
        Assert.All(PlannedTerminals.Airport("CYXU").Terminals, t => Assert.Equal(0, t.Place.Input.Through));
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    public void Every_dock_has_a_cabin_to_one_terminal_and_that_one_a_cabin_back(string code)
    {
        var made = PlannedTerminals.Airport(code).Terminals;
        var plans = made.Where(t => t.Plan != null).ToDictionary(t => t.Place.Terminal.Id, t => t.Plan!);
        int cabins = 0;
        foreach (var (place, plan) in made)
        {
            // each of the ways found its place in the plan
            Assert.Equal(place.Input.Ways, plan?.Stations.Select(s => s.Way) ?? []);
            if (place.Input.Role != TerminalRole.Satellite) continue;
            Assert.True(place.Input.Stands.Count == 0 || place.Input.Ways.Count == 1, $"{place.Terminal.Id} has {place.Input.Ways.Count} ways");
            foreach (var way in place.Input.Ways)
            {
                cabins++;
                var back = Assert.Single(plans[way.To].Stations, s => s.Way.To == place.Terminal.Id).Way;
                Assert.Equal(TerminalRole.Main, plans[way.To].Role);
                Assert.Equal((way.Offset, way.Metres), (back.Offset, back.Metres));
                Assert.Equal(place.Input.Stands.Select(s => s.Ref).Order(), back.Stands.Order());
            }
        }
        Assert.True(cabins > 1);
    }

    /// <summary>Nothing mapped says which gates are for flights abroad: the dock that stands alone is, and its cabin starts behind the passports.</summary>
    [Fact]
    public void The_dock_that_stands_alone_is_beyond_the_border()
    {
        var (site, made) = PlannedTerminals.Airport("LSZH");
        Assert.Equal(["M1"], TerminalPlace.Abroad(site));
        var dock = made.Single(t => t.Place.Terminal.Id == "M1");
        var way = Assert.Single(dock.Plan!.Stations).Way;
        Assert.True(way.Abroad);
        var home = made.Single(t => t.Place.Terminal.Id == way.To).Plan!;
        Assert.NotEqual(BorderRule.None, home.Border);
        foreach (var s in home.Stations)
            Assert.Equal(s.Way.To == "M1", home.Zones.Any(z => z.IsHall && z.Access == Access.International && z.Level == home.Doors[s.Door].Level && z.Id == home.Doors[s.Door].From));
        // its gates are the schedule's for flights abroad, and most of those get one
        var fac = SiteFacilities.Of(site, null)!.Facilities;
        Assert.All(fac.Gates, g => Assert.Equal(g.Terminal == "M1" ? UnitSport.Airports.Flights.BorderSide.Controlled : null, g.Side));
        // (the dock of the wide-body stands: the east pier Geneva's own maps have behind the passports, not its satellites)
        Assert.Equal(["way/1005852124"], TerminalPlace.Abroad(PlannedTerminals.Airport("LSGG").Site).Order(StringComparer.Ordinal));
        Assert.Empty(TerminalPlace.Abroad(PlannedTerminals.Airport("CYXU").Site));
    }

    /// <summary>Geneva (#3007): one terminal with a street, its long pier and its satellites behind it, those of the wide-body stands past the passports.</summary>
    [Fact]
    public void Geneva_checks_in_at_one_terminal_and_its_piers_are_docks()
    {
        const string t1 = "way/14363362", east = "way/1005852124", old = "way/26163677";
        var made = PlannedTerminals.Airport("LSGG").Terminals;
        Assert.Equal([t1], made.Where(t => t.Place.Input.Role == TerminalRole.Main).Select(t => t.Place.Terminal.Id));
        var home = made.Single(t => t.Place.Terminal.Id == t1).Plan!;
        Assert.Equal(5, home.Stations.Count);
        // the cabins to the docks abroad stand past the passports
        foreach (var s in home.Stations)
            Assert.Equal(s.Way.Abroad ? Access.International : Access.Airside, home.Zones[home.Doors[s.Door].From].Access);
        Assert.Equal(1, home.Stations.Count(s => s.Way.Abroad));
        Assert.Contains(home.Stations, s => s.Way.To == east && s.Way.Abroad);
        // the terminal of former times has no gate and lies between no docks: nobody is sent there, and it is a building like any other
        Assert.DoesNotContain(home.Stations, s => s.Way.To == old);
        Assert.DoesNotContain(made, t => t.Place.Terminal.Id == old);
        // at Zurich every terminal with a street stays one
        Assert.Equal(["A", "B", "B15"], PlannedTerminals.Airport("LSZH").Terminals.Where(t => t.Place.Input.Role == TerminalRole.Main).Select(t => t.Place.Terminal.Id));
    }

    /// <summary>What people wait at and wait beside is there for as many as come (#3171): by one rule at every airport, whatever its buildings look like.</summary>
    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    [InlineData("LSXX")]
    public void The_halls_have_what_their_passengers_need(string code)
    {
        var made = code == "LSXX" ? TerminalPlace.Of(FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000))).Select(p => (Place: p, Plan: TerminalPlanner.Plan(p.Input, out _))).ToList() : PlannedTerminals.Airport(code).Terminals;
        foreach (var (place, plan) in made)
        {
            string name = $"{code} {place.Terminal.Id}";
            Assert.NotNull(plan);
            // no furnished hall that nobody is ever in: a gate, a cabin, a street or a tower's lift
            Assert.True(plan.Gates.Count + plan.Stations.Count + plan.Doors.Count(d => d.Kind == DoorKind.Entrance) > 0 || place.Site.Buildings.Any(b => TerminalTowers.In(place.Terminal, b)), $"{name} has no way in");
            Assert.False(TerminalPlanner.Dry(plan), $"{name}: a side without a toilet");
            // toilets stand about, not beside one another
            foreach (var hall in plan.Zones.Where(z => z.Kind == ZoneKind.Toilets && z.Access != Access.Staff && !z.Mapped).GroupBy(z => z.Parent))
                foreach (var z in hall) Assert.DoesNotContain(hall, o => o != z && o.Middle.DistanceTo(z.Middle) < 25);
            if (place.Input.Role != TerminalRole.Main) continue;
            var desks = plan.Anchors.Where(a => a.Kind is AnchorKind.Desk or AnchorKind.BagDrop).ToList();
            float served = plan.PeakPassengers * TerminalNorms.Originating, need = served * TerminalNorms.DeskShare / TerminalNorms.PerDesk;
            Assert.True(desks.Count >= 0.75f * need, $"{name}: {desks.Count} desks, {need:F0} needed");
            Assert.True(plan.Of(AnchorKind.Kiosk).Count() >= Math.Min(40, served * TerminalNorms.KioskShare / TerminalNorms.PerKiosk) - 0.5f, $"{name}: {plan.Of(AnchorKind.Kiosk).Count()} kiosks");
            Assert.Contains(plan.Zones, z => z.Kind == ZoneKind.TicketOffice);
            // a board over every desk, and each stands before its own line
            var boards = plan.Of(AnchorKind.Board).Where(b => b.Ref!.StartsWith("desks ", StringComparison.Ordinal)).Select(b => b.Ref!.Split(' ', '-')).ToList();
            Assert.Equal(desks.Select(d => int.Parse(d.Ref!)).Order(), boards.SelectMany(b => Enumerable.Range(int.Parse(b[1]), int.Parse(b[2]) - int.Parse(b[1]) + 1)).Order());
            var crowd = new UnitSport.Airports.People.CrowdPlaces(plan);
            foreach (var d in crowd.Desks)
                Assert.True((d.Line.Slots[0].At - d.Way[0].At).Dot(d.Anchor.Frame.AxisZ) > 0, $"{name}: desk {d.Anchor.Ref} has the line behind it");
        }
    }

    /// <summary>Who drives or walks to the airport is led to a check-in (#2999): not to the side door of a pier, nor to a hut.</summary>
    [Fact]
    public void Signs_and_walks_outside_lead_to_terminals_with_a_check_in()
    {
        foreach (var (code, halls) in new[] { ("LSGG", new[] { "way/14363362" }), ("LSZH", ["A", "B", "B15"]) })
        {
            var site = PlannedTerminals.Airport(code).Site;
            Assert.Equal(halls, TerminalPlace.Arrivals(site).Select(t => t.Id).Order(StringComparer.Ordinal));
            Assert.All(UnitSport.Airports.Landside.LandsidePlan.CarParksOf(site), p => Assert.Contains(p.Terminal.Id, halls));
            if (code == "LSGG") Assert.Contains(UnitSport.Airports.Landside.LandsidePlan.CarParksOf(site), p => p.Label == "P11");
            var main = site.Landside.Kerbs.First(k => k.Terminal == halls[0] && k.Line.Count > 1);
            Assert.Equal(halls.Length - 1, UnitSport.Airports.Landside.RouteGoal.Of(site, main).Count(g => g.Kind == UnitSport.Airports.Landside.RouteGoalKind.Terminal));
        }
    }

    /// <summary>A building too small for a hall is no terminal (#3007): who flies from the stands before it goes there by bus, from a door that is there.</summary>
    [Fact]
    public void A_hut_beside_real_terminals_has_no_stands()
    {
        var (site, made) = PlannedTerminals.Airport("LSZH");
        Assert.Equal(["G6"], TerminalFit.Small(site));
        Assert.DoesNotContain(made, t => t.Place.Terminal.Id == "G6");
        Assert.Contains(site.Terminals, t => t.Id == "G6");
        Assert.DoesNotContain(site.Stands, s => s.Terminal == "G6");
        Assert.DoesNotContain(site.Gates, g => g.Terminal == "G6");
        Assert.Equal(StandKind.Remote, site.Stands.Single(s => s.Id == "104").Kind);
        string once = site.ToJson();
        Assert.Equal(once, TerminalFit.Settle(AirportSite.FromJson(once)).ToJson());
        // where there is nothing else, it is the terminal
        var alone = AirportSite.FromJson(once);
        alone.Terminals.RemoveAll(t => t.Id != "G6");
        Assert.Empty(TerminalFit.Small(alone));
        foreach (string code in new[] { "LSGG", "CYXU" }) Assert.Empty(TerminalFit.Small(PlannedTerminals.Airport(code).Site));
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void Every_terminal_has_a_plan_and_every_stand_flown_from_a_gate_in_one(string code)
    {
        var (site, made) = PlannedTerminals.Airport(code);
        Assert.All(made, t => Assert.True(t.Plan != null, t.Place.Terminal.Id));
        var gates = made.SelectMany(t => t.Plan!.Gates.Select(g => g.Stand)).ToList();
        Assert.Equal(gates.Count, gates.Distinct().Count());
        var use = site.Stands.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Use);
        var library = new FlightLibrary(FlightLibrary.Recorded(System.Reflection.Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport(code switch { "LSZH" => "zrh", "LSGG" => "gva", _ => "yxu" })!;
        var fac = SiteFacilities.Of(site, airport)!;
        foreach (var s in fac.Facilities.Stands.Where(s => use[s.Ref] == ApronUse.Passenger))
        {
            Assert.Contains(s.Ref, gates);
            Assert.True(s.Gates.Length > 0, $"stand {s.Ref} has no gate");
        }
        // and a whole day: whoever flies has a gate, or a cabin to one, in some building (a small aircraft's stand has a bus gate)
        library.SetSite(airport, fac.Zone, fac.Facilities);
        var day = new DateTime(2027, 7, 15);
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(day), []))!;
        var flown = book.Between(day, day.AddDays(1)).Where(f => !f.Arrives && !f.Cargo && !f.Cancelled && f.Stand != null).ToList();
        var lost = flown.Where(f => !made.Any(t => t.Plan!.Gates.Count > 0 && CrowdFlight.Of(f, t.Plan, day) != null)).ToList();
        Assert.True(flown.Count > 0 && lost.Count == 0, $"{lost.Count} of {flown.Count} without a gate: {string.Join(", ", lost.Select(f => $"{f.Id} at {f.Stand}").Take(8))}");
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    public void The_schedule_has_the_name_of_the_door_for_every_stand(string code)
    {
        var (site, made) = PlannedTerminals.Airport(code);
        var fac = SiteFacilities.Of(site, null)!.Facilities;
        var shown = fac.Gates.ToDictionary(g => g.Ref, g => g.Shown ?? g.Ref);
        int remote = 0;
        foreach (var gate in made.Where(t => t.Plan != null).SelectMany(t => t.Plan!.Gates.Select(g => (Gate: g, t.Plan))))
        {
            if (gate.Gate.Door >= 0) Assert.Equal(gate.Gate.Ref, gate.Plan!.Doors[gate.Gate.Door].Ref);
            if (fac.Stands.FirstOrDefault(s => s.Ref == gate.Gate.Stand) is not { Contact: false } stand) continue;
            remote++;
            Assert.Equal(gate.Gate.Ref, shown[Assert.Single(stand.Gates)]);
        }
        Assert.True(remote > 5, $"{remote}");
    }

    [Fact]
    public void A_cabin_stands_open_at_both_ends_at_once_and_goes_every_minute_alike()
    {
        foreach (float metres in new[] { 20f, 900f })
        {
            var way = new TerminalPassage("x", "X", metres, "X", [], 17);
            var (period, stands) = TerminalMotion.Shuttle(way);
            Assert.Equal(0, 60 % period);
            for (double t = 0; t < 60; t += 0.25)
            {
                var (open, ride, _) = TerminalMotion.Shuttle(t, way);
                Assert.True(open == 0 || ride == 0);
                Assert.Equal((open, ride), (TerminalMotion.Shuttle(t + 3600, way).Open, TerminalMotion.Shuttle(t + 3600, way).Ride));
                var next = TerminalMotion.NextShuttle((int)(t * 1000), way, 5000);
                Assert.True(next.Shut - Math.Max(next.Open, t * 1000) >= 5000 && next.Open <= t * 1000 + period * 1000);
                Assert.Equal(1, TerminalMotion.Shuttle((next.Open + next.Shut) / 2000.0, way).Open);
            }
            Assert.InRange(stands, 10, period - 10);
        }
    }

    [Fact]
    public void A_sign_says_the_gates_of_another_building_in_few_words()
    {
        Assert.Equal(["E", "A50–A59", "A2–A9, B", ""], TerminalNames.Groups([["E16", "E19", "E67"], ["A50", "A59", "A52"], ["A2", "A9", "B31", "B33"], []]));
        // no range has another building's gate in it, unless all are mixed up
        Assert.Equal(["A2–A9, A60–A85", "A50–A52"], TerminalNames.Groups([["A2", "A60", "A85", "A9"], ["A52", "A50"]]));
        Assert.Equal(["C1–C9", "C2–C8"], TerminalNames.Groups([["C1", "C3", "C5", "C7", "C9"], ["C2", "C4", "C6", "C8"]]));
        Assert.Equal("C1–C3, D, E", WayPlan.Runs(["C1", "C2", "C3", "D", "E"], [0, 1, 2, 3, 4], new HashSet<int> { 3, 4 }));
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    public void The_signs_lead_to_every_cabin(string code)
    {
        foreach (var (_, plan) in PlannedTerminals.Airport(code).Terminals.Where(t => t.Plan is { Role: TerminalRole.Main, Stations.Count: > 0 }))
        {
            var ways = new WayPlan(plan!);
            var said = string.Join(" | ", ways.Signs.SelectMany(s => s.Rows).Where(r => r.Kind == WayKind.Gate).Select(r => r.All ? "all" : r.Gates));
            // none hangs before the board over a cabin's doors
            foreach (var b in plan!.Anchors.Where(a => a.Kind == AnchorKind.Board && a.Ref?.StartsWith("cabin", StringComparison.Ordinal) == true))
            {
                var before = ways.Signs.Where(s => s.Level == b.Level && s.Link < 0 && b.Frame.In(s.At) is { Y: > 0.2f and < 8.9f } q && Math.Abs(q.X) < b.W / 2 + 0.7f).ToList();
                Assert.True(before.Count == 0, $"{code} {plan.Key} {b.Ref} at {b.At}: {string.Join(" ", before.Select(s => $"{b.Frame.In(s.At)} faces {s.Faces} {string.Join("/", s.Rows.Select(r => r.Gates))}"))}");
            }
            foreach (var s in plan.Stations.Where(s => s.Way.Gates.Length > 0))
            {
                var target = Assert.Single(ways.Targets, t => t.Kind == WayKind.Gate && t.Ref == s.Way.Gates);
                foreach (var (level, at, from) in ways.Starts())
                    if (WayPlan.Wanted(from, target, ways.LandAt(level, at))) Assert.True(WayReader.Find(ways, level, at, target.Id).Found, $"{code} {plan.Key}: gates {s.Way.Gates} from {at} on {level}; signs {said}");
            }
        }
    }

    [Theory]
    [InlineData("LSZH")]
    [InlineData("LSGG")]
    [InlineData("CYXU")]
    public void No_room_stands_before_a_gate_and_a_kiosk_building_has_no_duty_free(string code)
    {
        foreach (var t in PlannedTerminals.Airport(code).Terminals)
        {
            if (t.Plan is not { } plan) continue;
            foreach (var door in plan.Doors.Where(d => d.Kind is DoorKind.Gate or DoorKind.Apron))
                // (but its own landing)
                Assert.DoesNotContain(plan.Zones, z => !z.IsHall && !z.Patch && z.Kind != ZoneKind.Landing && z.Level == door.Level && z.Holds(door.At - door.Out * 1.5f));
            // and a door to the outside is not one into another part of the building
            foreach (var door in plan.Doors.Where(d => d.To == TerminalDoor.Outside && d.Kind != DoorKind.Opening))
                Assert.False(plan.Outline.Contains(door.At + door.Out * 0.5f), $"{code} {t.Place.Terminal.Id}: {door.Kind} {door.Ref} at {door.At} opens into the building");
            if (t.Place.Input.Role == TerminalRole.Satellite && plan.Outline.Area < 2500) Assert.DoesNotContain(plan.Zones, z => z.Kind == ZoneKind.DutyFree);
        }
    }
}
