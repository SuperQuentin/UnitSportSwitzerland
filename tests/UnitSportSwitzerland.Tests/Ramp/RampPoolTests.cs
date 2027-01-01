using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Traffic;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>
/// The airports' ramp vehicles while nobody needs them (#2818): a pool as large as the day asks for, in rows, never in an aircraft's way, and with a way from
/// there to the stands. On three real airports and the test world's. <c>RAMP_PLAN=dir</c> writes what a plan from above is drawn of.
/// </summary>
public class RampPoolTests(ITestOutputHelper log)
{
    private sealed record Airport(AirportSite Site, SiteBridges Bridges, List<Flight> Flights, double Day, RampPool Pool, double Seconds, (List<RampBox> Parked, List<RampBox> Kept) Buses)
    {
        public RampStand Gives(SiteStand s) => Bridges.ByStand.ContainsKey(s.Id) ? new RampStand(true, true) : new RampStand(false, false);
        public RampPool Again() => RampPool.Of(new ServiceRoads(Site), Flights, Day, Gives, Bridges.Standing(), new ApronBuses(new ServiceRoads(Site), Bridges.BusDoors));
    }

    private static readonly ConcurrentDictionary<string, Lazy<Airport>> Made = new();
    private static Airport Of(string icao, int date = 15) => Made.GetOrAdd($"{icao} {date}", _ => new(() =>
    {
        string c = icao;
        var site = c == "LSXX" ? FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000)) : c.EndsWith(" ground") ? PlannedTerminals.OwnSite(c[..4]) : RampTests.Site(c);
        var lib = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var bridges = SiteBridges.Of(site);
        var fac = SiteFacilities.Of(site, lib.Airports.FirstOrDefault(a => a.Icao == site.Code), null, bridges)!;
        lib.SetSite(fac.Airport, fac.Zone, fac.Facilities);
        var noon = new DateTime(2027, 7, date, 12, 0, 0, DateTimeKind.Utc);
        var flights = lib.Book(fac.Airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(noon), []))!.Between(noon.AddHours(-30), noon.AddHours(30));
        var a = new Airport(site, bridges, flights, RampPool.DayOf(RampVisit.Seconds(noon)), null!, 0, new ApronBuses(new ServiceRoads(site), bridges.BusDoors).Ground());
        var watch = System.Diagnostics.Stopwatch.StartNew();
        return a with { Pool = a.Again(), Seconds = watch.Elapsed.TotalSeconds };
    })).Value;

    /// <summary>An airport's roads with the day's rows on them, and where its security car waits (#3264).</summary>
    internal static (ServiceRoads Roads, RampPose Post) Security(string icao)
    {
        var a = Of(icao);
        var post = Assert.NotNull(a.Pool.Security);
        var own = RampSlot.BoxAt(RampVehicle.SecurityCar, post);
        var quiet = RampPool.Of(new ServiceRoads(a.Site), [], a.Day, a.Gives, a.Bridges.Standing(), new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors));
        Assert.Equal(post, quiet.Security);
        Assert.Single(a.Pool.Boxes, b => b.Touches(own, 0));
        var roads = new ServiceRoads(a.Site);
        roads.Block([.. a.Pool.Boxes.Where(b => !b.Touches(own, 0))]);
        return (roads, post);
    }

    internal static List<RampBox> Rows(string icao) => [.. Of(icao).Pool.Places.Select(v => v.Box)];

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU"), InlineData("LSXX")]
    public void IdleVehiclesStandInRowsOutOfTheWay(string icao)
    {
        var a = Of(icao);
        var places = a.Pool.Places;
        var calls = RampPool.CallsOf(a.Site, a.Flights, a.Day, a.Gives);
        int wanted = a.Pool.Wanted.Values.Sum(), before = a.Site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).Sum(s => RampYard.Fleet(s.Size, a.Gives(s)).Count);
        log.WriteLine($"{icao}: {calls.Count} stays, {RampPool.AtOnce(calls)} at once; {places.Count} of {wanted} vehicles have a place (a fleet for every stand: {before}), in {a.Seconds:0.0} s, {a.Pool.Tried} places tried");
        log.WriteLine(string.Join(", ", a.Pool.Wanted.Select(w => $"{places.Count(p => p.Vehicle == w.Key)}/{w.Value} {w.Key}")));
        Plan(icao, a);
        // where an apron has no room that is nobody's way, some come through a building's door instead; what has no other place than the apron has one
        Assert.True(places.Count >= wanted * 0.6, $"{places.Count} of {wanted}");
        Assert.True(places.Count < before * 0.45, $"{places.Count} are as many as before");
        foreach (var kind in new[] { RampVehicle.Tug, RampVehicle.Gpu }) Assert.Equal(a.Pool.Wanted[kind], places.Count(p => p.Vehicle == kind));

        var kept = RampRows.Kept(a.Site);
        var masts = AirfieldPlan.Of(a.Site).Masts;
        Assert.Equal(masts, AirfieldLights.MastsOf(a.Site));
        var roads = new ServiceRoads(a.Site);
        for (int i = 0; i < places.Count; i++)
        {
            var p = places[i];
            // never on a taxi lane's strip, a stand, the line that leads to one
            foreach (var k in kept) Assert.False(k.Touches(p.Box, 0), $"{p} stands where aircraft are");
            Assert.Null(roads.Hits(p.Box, RampKit.Of(p.Vehicle).Height, 0.5f));
            Assert.True(roads.Quiet(p.Pose.At) && RampRows.Mapped(a.Site, p.Pose.At), $"{p} is off the apron");
            foreach (var (at, heading, half, across) in a.Bridges.Standing())
                Assert.False(new RampBox(ServiceRoads.Pose(at, heading), half, half, across * 2).Touches(p.Box, 0), $"{p} stands under a jet bridge");
            foreach (var m in masts) Assert.False(new RampBox(ServiceRoads.Pose(m.At, 0), 0.6f, 0.6f, 1.2f).Touches(p.Box, 0), $"{p} stands in a mast");
            foreach (var b in a.Buses.Parked) Assert.False(b.Touches(p.Box, 0.5f), $"{p} stands in a parked bus");
            foreach (var g in a.Site.Gates) Assert.False(new RampBox(ServiceRoads.Pose(g.At, g.Facing), 0, 20, 12).Touches(p.Box, 0), $"{p} stands before gate {g.Id}");
            for (int k = 0; k < i; k++) Assert.False(places[k].Box.Touches(p.Box, 0.5f), $"{p} in {places[k]}");
        }
        // in rows: beside each there is another that looks the same way, near enough to touch both, their fronts in line
        int alone = places.Count(p => !places.Any(o => o != p && o.Pose.Heading == p.Pose.Heading && Beside(p, o)));
        log.WriteLine($"{alone} stand alone");
        Assert.True(alone <= places.Count * 0.05, $"{alone} of {places.Count} stand alone");

        static bool Beside(RampPlace p, RampPlace o)
        {
            RampSize s = RampKit.Of(p.Vehicle), z = RampKit.Of(o.Vehicle);
            var d = o.Pose.Move(z.Front).At - p.Pose.Move(s.Front).At;
            return MathF.Abs(d.Dot(p.Pose.Ahead)) < 0.1f && MathF.Abs(d.Dot(p.Pose.Right)) - (s.WidthMost + z.WidthMost) / 2 is > 0.5f and < 1.9f;
        }
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU"), InlineData("LSXX")]
    public void TheyDriveFromTheirRowsToTheStandsInTime(string icao)
    {
        var a = Of(icao);
        var calls = RampPool.CallsOf(a.Site, a.Flights, a.Day, a.Gives);
        // some stands from all over the airport
        var some = calls.GroupBy(c => c.Stand.Id).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.First()).ToList();
        some = [.. some.Where((_, i) => i % Math.Max(1, some.Count / 6) == 0).Take(7)];
        var corner = new AirportSite { Code = a.Site.Code, Aprons = a.Site.Aprons, Taxi = a.Site.Taxi, Terminals = a.Site.Terminals, Buildings = a.Site.Buildings, Runways = a.Site.Runways, Stands = a.Site.Stands };
        var yards = RampYard.Of(corner, a.Gives, a.Bridges.Standing(), [.. a.Pool.Places.Select(p => p.Box)]).ToDictionary(y => y.Stand.Id);
        var byId = a.Flights.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        int from = 0, all = 0, left = 0, tasks = 0;
        var masts = AirfieldLights.MastsOf(a.Site).Select(m => new RampBox(ServiceRoads.Pose(m.At, m.Heading), 0.5f, 0.5f, 1)).ToList();
        foreach (var c in some)
        {
            var f = byId[c.Key];
            var type = AircraftTypes.For(f.Aircraft);
            var yard = yards[c.Stand.Id];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var (slots, places) = a.Pool.SlotsFor(yard, type, a.Gives(c.Stand), c.Key, null);
            double took = watch.Elapsed.TotalSeconds;
            Assert.Equal(slots.Count, places.Count);
            var stop = ServiceRoads.Pose(c.Stand.At, c.Stand.Heading);
            double longest = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                all++;
                if (places[i] < 0) continue;
                from++;
                var (s, p) = (slots[i], a.Pool.Places[places[i]]);
                Assert.Null(s.Gate);
                Assert.True(RampPool.Out(stop, s.Pose).At.DistanceTo(p.Pose.At) < 0.05f);
                var size = RampKit.Of(s.Vehicle);
                foreach (var (way, end) in new[] { (new RampWay(s.Pose, s.Out, size.Speed), s.Exit), (new RampWay(s.Entry, s.In, size.Speed), s.Pose) })
                {
                    Assert.True(way.End.At.DistanceTo(end.At) < 0.5f && MathF.Abs(RampPose.Wrap(way.End.Heading - end.Heading)) < 0.05f, $"{s.Vehicle} ends {way.End.At.DistanceTo(end.At):0.0} m beside");
                    longest = Math.Max(longest, way.Seconds);
                    // through none of those that are parked
                    for (float d = 0; d < way.Length; d += 2)
                    {
                        var at = RampPool.Out(stop, way.At(d));
                        var box = new RampBox(at, size.Rear, size.Front, size.WidthMost);
                        foreach (var m in masts) Assert.False(m.Touches(box, 0), $"{s.Vehicle} drives through a mast to {c.Stand.Id}");
                        for (int k = 0; k < a.Pool.Places.Count; k++)
                            Assert.False(k != places[i] && a.Pool.Places[k].Box.Touches(box, 0), $"{s.Vehicle} drives through {a.Pool.Places[k]}");
                    }
                }
            }
            var visit = RampVisit.Of(f.Arrives ? f : null, f.Arrives ? f.Turn is { } t && byId.TryGetValue(t, out var o) ? o : null : f, type, f.Arrives ? null : RampVisit.Seconds(f.Blocks) - 3600)!.Value;
            var turn = RampTurn.Of(yard, yard.Layout(type, a.Gives(c.Stand)), visit.Stay, slots);
            int done = turn.Cars.SelectMany(x => x.Legs).Count(l => l.Job != null);
            (tasks, left) = (tasks + done + turn.Left.Count, left + turn.Left.Count);
            log.WriteLine($"{c.Stand.Id} {type.Code}: {places.Count(p => p >= 0)} of {slots.Count} from the rows, the longest drive {longest:0} s, {done} jobs from {turn.Begins:0} s; slots {took:0.0} s, all {watch.Elapsed.TotalSeconds:0.0} s; {string.Join("; ", turn.Left)}");
            // nor at work beside the aircraft: its legs are in the frame of the main wheels
            foreach (var car in turn.Cars)
                foreach (var leg in car.Legs)
                    for (float d = 0; leg.Way is { } w && d <= w.Length; d += 1)
                    {
                        var size = RampKit.Of(car.Vehicle);
                        var box = new RampBox(RampPool.Out(stop.Move(-type.Wheelbase), w.At(d)), size.Rear, size.Front, size.WidthMost);
                        foreach (var m in masts) Assert.False(m.Touches(box, 0), $"{car.Vehicle} at work at {c.Stand.Id} drives through a mast");
                    }
            Assert.True(longest < 300, $"{longest:0} s to {c.Stand.Id}");
        }
        log.WriteLine($"{icao}: {from} of {all} vehicles from the rows, {left} of {tasks} jobs left out");
        foreach (string l in a.Pool.Lost) log.WriteLine("lost " + l);
        // (Zurich, all 67 stands: 380 of 528 before the schedule kept to the stands with a gate, 360 after, #3007: other aircraft on other stands)
        Assert.True(from >= all * 0.65, $"{from} of {all}");
        Assert.True(left <= tasks * 0.2, $"{left} of {tasks}");
    }

    /// <summary>Who joins late sees other turnarounds first: the stands' doors and the ways to them are the same.</summary>
    [Theory, InlineData("LSXX"), InlineData("CYXU")]
    public void WhoeverAsksFirstTheWaysAreTheSame(string icao)
    {
        var a = Of(icao);
        var byId = a.Flights.GroupBy(f => f.Id).ToDictionary(g => g.Key, g => g.First());
        // stands that several stays use, with vehicles from different places
        var calls = RampPool.CallsOf(a.Site, a.Flights, a.Day, a.Gives).GroupBy(c => c.Stand.Id).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).Take(8)
            .SelectMany(g => new[] { g.First(), g.Last() }).ToList();
        Dictionary<string, string> Asked(IEnumerable<RampPool.Call> order)
        {
            var pool = a.Again();
            var yards = RampYard.Of(a.Site, a.Gives, a.Bridges.Standing(), [.. pool.Places.Select(p => p.Box)]).ToDictionary(y => y.Stand.Id);
            var told = new Dictionary<string, string>();
            foreach (var c in order)
            {
                var (slots, places) = pool.SlotsFor(yards[c.Stand.Id], AircraftTypes.For(byId[c.Key].Aircraft), a.Gives(c.Stand), c.Key, null);
                told[c.Key] = string.Join(" | ", slots.Select((s, i) => $"{places[i]} {s.Exit} {s.Entry} {string.Join(",", s.Out)} {string.Join(",", s.In)}"));
            }
            return told;
        }
        var (one, two) = (Asked(calls), Asked(Enumerable.Reverse(calls)));
        foreach (var (key, told) in one) Assert.Equal(told, two[key]);
        Assert.Contains(one.Values, t => t.Length > 200);
    }

    /// <summary>The gate on a passenger's pass is the door their bus stands at (#3010): every flight's, of a day. Geneva with its ground: without, no terminal has a plan.</summary>
    [Theory, InlineData("LSGG ground"), InlineData("LSZH")]
    public void TheGateOfAFlightIsTheDoorOfItsBus(string icao)
    {
        var a = Of(icao);
        var buses = new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors);
        var gates = TerminalPlace.BusGates(a.Site);
        int by = 0, near = 0;
        var wrong = new List<string>();
        foreach (var f in a.Flights)
        {
            if (f.Cancelled || f.Cargo || f.Stand is not { } id || a.Site.Stands.FirstOrDefault(s => s.Id == id) is not { } stand || !buses.NeedsBus(stand)) continue;
            by++;
            var door = a.Bridges.BusDoors.FirstOrDefault(d => d.Stands.Contains(id));
            string told = $"{f.Number} at {id}: gate {f.Gate}, the terminal's {(gates.TryGetValue(id, out var g) ? g.Gate : "none")}, the bus's {door?.Name ?? "none"}";
            // (two of one name in two buildings are told apart by the whole of it)
            if (door == null || door.Name != g.Gate || door.Terminal != g.Terminal || f.Gate != door.Name && f.Gate?.EndsWith(" " + door.Name, StringComparison.Ordinal) != true) { wrong.Add(told); continue; }
            var wall = ServiceRoads.Pose(door.At, 0).At;
            if (buses.Kerbs.Exists(k => k.Pose.At.DistanceTo(wall) < 40)) near++;
        }
        log.WriteLine($"{icao}: {by} flights by bus, {near} with a stop within 40 m of their door; {a.Bridges.BusDoors.Count} doors, {buses.Kerbs.Count} stops; {wrong.Count} otherwise: {string.Join("; ", wrong.Distinct().Take(12))}");
        Assert.True(by > 0);
        Assert.Empty(wrong);
        Assert.Equal(by, near);
    }

    /// <summary>
    /// A stop near the door is not yet a bus (#3082): those of a day come, to the door on the pass, for every flight whose stand any ground leads to.
    /// Zurich's stands in the west lie beyond a runway, which no bus crosses: few flights are given one. The test airport has no such flight booked, so there a day is made up.
    /// </summary>
    [Theory, InlineData("LSGG ground"), InlineData("LSZH"), InlineData("LSXX")]
    public void ABusComesToTheDoorOfEveryFlightARoadLeadsTo(string icao)
    {
        var a = Of(icao);
        var roads = new ServiceRoads(a.Site);
        var buses = new ApronBuses(roads, a.Bridges.BusDoors);
        var far = a.Site.Stands.Where(buses.NeedsBus).ToList();
        var visits = a.Flights.Where(f => !f.Cancelled && !f.Cargo && far.Exists(s => s.Id == f.Stand) && RampVisit.Seconds(f.Blocks) is var at && at >= a.Day && at < a.Day + 86400)
            .Select(f => new BusVisit(f.Id, f.Stand!, AircraftTypes.For(f.Aircraft), (int)(RampStay.Of(AircraftTypes.For(f.Aircraft), null).Seats * 0.82), RampVisit.Seconds(f.Blocks), f.Arrives)).ToList();
        if (visits.Count == 0) visits = [.. far.SelectMany((s, i) => new[] { true, false }.Select(comes => new BusVisit($"{s.Id} {comes}", s.Id, AircraftTypes.For("A320")!, 120, a.Day + 36000 + i * 1800 + (comes ? 0 : 3600), comes)))];
        // no ground from any stop to the lane behind it, or no room for a bus beside the aircraft
        bool Shut(SiteStand s, AircraftType type) => buses.Stops(s, type).Count == 0 || !buses.Kerbs.Exists(k => ApronBuses.Hubs(s).Any(h => roads.Line(k.Pose.At, h.At) != null));
        var out_ = visits.Where(v => Shut(far.First(s => s.Id == v.Stand), v.Type)).Select(v => v.Flight).ToHashSet();
        buses.Plan(visits);
        var with = buses.Trips.Select(t => t.Visit.Flight).ToHashSet();
        var size = RampKit.Of(RampVehicle.Bus);
        var away = buses.Trips.Select(t => (t.Visit.Arrives ? t.To : t.From).Move((size.Front - size.Rear) / 2).At
            .DistanceTo(ServiceRoads.Pose(a.Bridges.BusDoors.First(d => d.Stands.Contains(t.Visit.Stand)).At, 0).At)).ToList();
        int could = visits.Count - out_.Count, have = visits.Count(v => !out_.Contains(v.Flight) && with.Contains(v.Flight)), near = away.Count(d => d < 40);
        log.WriteLine($"{icao}: {visits.Count} flights by bus, {out_.Count} at stands no bus gets to ({string.Join(" ", visits.Where(v => out_.Contains(v.Flight)).Select(v => v.Stand).Distinct())}); {have} of the other {could} have one; {near} of {away.Count} buses within 40 m of the door, the furthest {away.Max():0} m; {string.Join("; ", buses.Left.Where(l => !out_.Contains(l.Split(':')[0])))}");
        // (Geneva's PC3 is a corner a bus gets into and not out of: four flights; of the test airport's four an arrival at 11 has none)
        Assert.True(could > 0 && have >= could * (icao == "LSXX" ? 0.75 : 0.85), $"{have} of {could}");
        Assert.True(near >= away.Count * 0.95, $"{near} of {away.Count}");
        // (Geneva's PC2, which no lane leads to, has 10 of the 38 since all its bridges are built)
        Assert.True(could >= visits.Count * 0.7, $"{out_.Count} of {visits.Count} at stands no bus gets to");
    }

    /// <summary>Every system that loads the airports has its own copy of them: one search for them all (#3107), none for whoever lays the streets only, another for a network that differs.</summary>
    [Fact]
    public void TheWallsAreSearchedOnceForANetworksContent()
    {
        var site = FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
        site.Name = "searched once";
        string json = site.ToJson();
        Assert.NotEmpty(TerminalPlace.Streets(AirportSite.FromJson(json)));
        Assert.False(BusWalls.Asked(site));
        var found = new IReadOnlyDictionary<string, List<BusWall>>[6];
        Parallel.For(0, found.Length, i => found[i] = BusWalls.Of(AirportSite.FromJson(json)));
        Assert.True(BusWalls.Asked(site));
        Assert.All(found, f => Assert.Same(found[0], f));
        site.Stands.RemoveAt(0);
        Assert.NotSame(found[0], BusWalls.Of(site));
    }

    /// <summary>The streets that are laid while a network is read are those before the finished buildings.</summary>
    [Theory, InlineData("LSZH"), InlineData("LSGG ground"), InlineData("CYXU ground")]
    public void TheStreetsAreThoseOfTheBuildings(string icao)
    {
        AirportSite Own() => icao.EndsWith(" ground") ? PlannedTerminals.OwnSite(icao[..4]) : RampTests.Site(icao);
        var all = TerminalPlace.Of(Own()).Where(p => p.Street != null).ToList();
        var streets = TerminalPlace.Streets(Own());
        Assert.NotEmpty(all);
        Assert.Equal(all.Count, streets.Count);
        foreach (var (p, (frame, street)) in all.Zip(streets))
        {
            Assert.Equal(p.Frame.Origin, frame.Origin);
            Assert.Equal((p.Street!.Min, p.Street.Max), (street.Min, street.Max));
            for (float t = 0; t <= 1; t += 0.1f) Assert.Equal(p.Street.Most(p.Street.Min.Lerp(p.Street.Max, t)), street.Most(p.Street.Min.Lerp(p.Street.Max, t)));
        }
    }

    /// <summary>The walls buses get to are the same for everybody who asks, and an airport where nobody is driven has none.</summary>
    [Theory, InlineData("LSZH"), InlineData("CYXU"), InlineData("LSXX")]
    public void TheWallsBusesGetToAreTheSameForAll(string icao)
    {
        AirportSite Site() => icao == "LSXX" ? FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000)) : RampTests.Site(icao);
        var (one, two) = (BusWalls.Of(Site()), BusWalls.Of(Site()));
        log.WriteLine($"{icao}: {string.Join(", ", one.Select(w => $"{w.Key} {w.Value.Count}"))}");
        Assert.Equal(one.Keys.Order(), two.Keys.Order());
        foreach (var (id, walls) in one) Assert.Equal(walls, two[id]);
        Assert.Equal(icao != "CYXU", one.Count > 0);
    }

    /// <summary>What is tried and taken back, and what is shut bit by bit, leaves the roads as if they were made with it.</summary>
    [Theory, InlineData("LSGG"), InlineData("LSXX")]
    public void RoadsChangedBitByBitAreAsMadeAnew(string icao)
    {
        var a = Of(icao);
        var boxes = a.Pool.Places.Select(p => p.Box).ToList();
        var (some, rest) = (boxes.Where((_, i) => i % 3 == 0).ToList(), boxes.Where((_, i) => i % 3 != 0).ToList());
        var stands = a.Site.Stands.Where((_, i) => i % Math.Max(1, a.Site.Stands.Count / 9) == 0).ToList();
        string Told(ServiceRoads roads)
        {
            var told = new List<string>();
            foreach (var s in stands)
                foreach (var o in stands)
                {
                    if (s == o) continue;
                    var (p, q) = (ServiceRoads.Pose(s.At, s.Heading).Move(-RampYard.Largest(s.Size).Length - 14), ServiceRoads.Pose(o.At, o.Heading).Move(-RampYard.Largest(o.Size).Length - 14));
                    float far = 0;
                    if (roads.Line(p.At, q.At) is { } line) for (int i = 1; i < line.Count; i++) far += line[i].DistanceTo(line[i - 1]);
                    told.Add(FormattableString.Invariant($"{s.Id}-{o.Id} {far:0}"));
                }
            foreach (var b in boxes) told.Add($"{roads.Quiet(b.At)} {roads.Hits(new RampBox(b.At, b.Along, 1, 1), 3) != null}");
            return string.Join("\n", told);
        }
        var bare = Told(new ServiceRoads(a.Site));
        var roads = new ServiceRoads(a.Site);
        Assert.Equal(bare, Told(roads));
        roads.Try(rest);
        Assert.NotEqual(bare, Told(roads));
        roads.Try(some);
        Assert.True(roads.Undo() && roads.Undo() && !roads.Undo());
        Assert.Equal(bare, Told(roads));
        var whole = new ServiceRoads(a.Site);
        whole.Block(boxes);
        roads.Try(some);
        roads.Block(rest);
        Assert.Equal(Told(whole), Told(roads));
        Assert.Equal(Told(whole), Told(roads.Copy()));
    }

    /// <summary>What tools draw a plan of: outlines, taxi lines, stands, vehicles; one a line.</summary>
    private static void Plan(string icao, Airport a)
    {
        if (System.Environment.GetEnvironmentVariable("RAMP_PLAN") is not { Length: > 0 } dir) return;
        var l = new List<string>();
        string Ring(IEnumerable<SitePoint> r) => string.Join(" ", r.Select(p => FormattableString.Invariant($"{p.X:0.0},{p.Y:0.0}")));
        string Box(RampBox b)
        {
            var side = new Vector2(b.Along.Y, -b.Along.X) * b.Across;
            return string.Join(" ", new[] { b.At + b.Along * b.Half + side, b.At + b.Along * b.Half - side, b.At - b.Along * b.Half - side, b.At - b.Along * b.Half + side }.Select(p => FormattableString.Invariant($"{p.X:0.00},{p.Y:0.00}")));
        }
        l.AddRange(a.Site.Aprons.Select(x => "apron " + Ring(x.Area.Outer)));
        l.AddRange(a.Site.Taxi.Edges.Select(e => $"{(e.Kind == TaxiEdgeKind.LeadIn ? "lead" : "taxi")} " + Ring([a.Site.Taxi.Nodes[e.A].At, .. e.Via, a.Site.Taxi.Nodes[e.B].At])));
        l.AddRange(a.Site.Terminals.Select(t => t.Outline).Concat(a.Site.Buildings.Select(b => b.Outline)).Select(o => "building " + Ring(o.Outer)));
        l.AddRange(a.Site.Stands.Select(s => "stand " + Box(RampYard.RoomOf(s))));
        l.AddRange(a.Buses.Parked.Select(b => "Bus " + Box(b)));
        l.AddRange(a.Pool.Places.Select(p => $"{p.Vehicle} " + Box(p.Box)));
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, icao + ".txt"), l);
    }

    // The slow ones in classes of their own: xunit runs a class's tests one after another, and all in one took 547 s, the last 150 s of the whole suite alone (#3463).
    public class BusWays(ITestOutputHelper log)
    {
        /// <summary>The 17th is a Saturday, with more flights and so more rows: looked for after those, the buses' park had no room left and no bus drove.</summary>
        [Theory, InlineData("LSGG", 15), InlineData("LSGG", 17), InlineData("LSZH", 15)]
        public void TheRowsLeaveTheBusesTheirWays(string icao, int date)
        {
            var a = Of(icao, date);
            foreach (var k in a.Buses.Kept) foreach (var p in a.Pool.Places) Assert.False(k.Touches(p.Box, 0), $"{p} stands where buses do");
            var visits = new List<BusVisit>();
            foreach (var f in a.Flights)
                if (!f.Cancelled && !f.Cargo && f.Stand is { } stand && RampVisit.Seconds(f.Blocks) is var at && at >= a.Day && at < a.Day + 86400)
                    visits.Add(new BusVisit(f.Id, stand, AircraftTypes.For(f.Aircraft), (int)(RampStay.Of(AircraftTypes.For(f.Aircraft), null).Seats * 0.82), at, f.Arrives));
            var free = new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors);
            // Zurich's day is long: a part of it
            visits = [.. visits.Where(v => free.NeedsBus(a.Site.Stands.First(s => s.Id == v.Stand))).OrderBy(v => v.At).ThenBy(v => v.Flight, StringComparer.Ordinal).Take(40)];
            var round = new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors);
            round.Around([.. a.Pool.Places.Select(p => p.Box)]);
            int before = free.Plan(visits).Runs.Count, after = round.Plan(visits).Runs.Count;
            // as the game plans them: on the roads the rows were tried on
            var own = new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Assert.True(RampPool.Of(new ServiceRoads(a.Site), a.Flights, a.Day, a.Gives, a.Bridges.Standing(), own).Same(a.Pool));
            double rows = watch.Elapsed.TotalSeconds;
            var plan = own.Plan(visits);
            log.WriteLine($"{icao}: rows in {rows:0.0} s, then the buses in {watch.Elapsed.TotalSeconds - rows:0.0} s: {plan.Runs.Count}");
            Assert.True(plan.Runs.Count >= before * 0.9, $"{plan.Runs.Count} of {before}");
            // another day and back again: nothing is left of it
            _ = RampPool.Of(new ServiceRoads(a.Site), [.. a.Flights.Where((_, i) => i % 2 == 0)], a.Day, a.Gives, a.Bridges.Standing(), own);
            Assert.True(RampPool.Of(new ServiceRoads(a.Site), a.Flights, a.Day, a.Gives, a.Bridges.Standing(), own).Same(a.Pool));
            string Ways(ServicePlan p) => string.Join("|", p.Runs.Select(r => $"{r.For} {r.Number} {string.Join(",", r.Legs.Select(l => $"{l.From:R} {l.Way.Length:R} {l.Way.End}"))}"));
            Assert.Equal(Ways(plan), Ways(own.Plan(visits)));
            log.WriteLine($"{icao}: {after} buses round the rows for {visits.Count} flights, {before} without rows; {string.Join("; ", round.Left.Except(free.Left).Take(12))}");
            Assert.True(before > 0 && after >= before * 0.9, $"{after} of {before}");
        }
    }

    public class WholeDays(ITestOutputHelper log)
    {
        /// <summary>The vehicles anybody may drive (#3163): at every airport, in nobody's way, and the same ones on a day without a flight.</summary>
        [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU"), InlineData("LSXX")]
        public void SpareVehiclesStandWhereNobodyPlansAnything(string icao)
        {
            var a = Of(icao);
            var spare = a.Pool.Spare;
            log.WriteLine($"{icao}: {string.Join(", ", spare.Select(p => $"{p.Vehicle} {p.Pose.At.X:0} {p.Pose.At.Y:0} {p.Pose.Heading:0.00}"))}");
            Assert.Equal(RampPool.SpareKinds.Order(), spare.Select(p => p.Vehicle).Order());
            var kept = RampRows.Kept(a.Site);
            var roads = new ServiceRoads(a.Site);
            foreach (var p in spare)
            {
                foreach (var k in kept) Assert.False(k.Touches(p.Box, 0), $"{p} stands where aircraft are");
                Assert.Null(roads.Hits(p.Box, RampKit.Of(p.Vehicle).Height, 0.5f));
                Assert.True(roads.Quiet(p.Pose.At) && RampRows.Mapped(a.Site, p.Pose.At), $"{p} is off the apron");
                foreach (var b in a.Buses.Parked.Concat(a.Pool.Places.Concat(spare.Where(o => o != p)).Select(o => o.Box))) Assert.False(b.Touches(p.Box, 0.5f), $"{p} in another");
            }
            // beside each other, not one here and one there
            Assert.All(spare, p => Assert.Contains(spare, o => o != p && o.Pose.At.DistanceTo(p.Pose.At) < 12));
            var quiet = RampPool.Of(new ServiceRoads(a.Site), [], a.Day, a.Gives, a.Bridges.Standing(), new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors));
            Assert.Equal(spare, quiet.Spare);
            Assert.Empty(quiet.Places);
        }

        [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU"), InlineData("LSXX")]
        public void ThePoolFollowsTheBusiestHour(string icao)
        {
            var a = Of(icao);
            var calls = RampPool.CallsOf(a.Site, a.Flights, a.Day, a.Gives);
            int atOnce = RampPool.AtOnce(calls), serving = 0;
            // no vehicle is in two places
            var had = new Dictionary<int, List<(double From, double To, string Key)>>();
            foreach (var c in calls)
            {
                var mine = a.Pool.For(c.Key, null)!;
                serving += mine.Count;
                foreach (int i in mine)
                    foreach (var (from, to) in c.Busy.Single(b => b.Kind == a.Pool.Places[i].Vehicle).Busy)
                    {
                        if (!had.TryGetValue(i, out var l)) had[i] = l = [];
                        foreach (var o in l) Assert.False(from < o.To && to > o.From, $"{a.Pool.Places[i].Vehicle} {i} serves {o.Key} and {c.Key}");
                        l.Add((from, to, c.Key));
                    }
            }
            int asked = calls.Sum(c => c.Busy.Sum(b => b.Count));
            log.WriteLine($"{icao}: {serving} of {asked} asked for come from the rows, {a.Pool.Places.Count / (double)Math.Max(1, atOnce):0.0} vehicles a turnaround of the busiest time");
            Assert.True(serving >= asked * 0.65, $"{serving} of {asked}");
            foreach (var kind in a.Pool.Wanted.Keys) Assert.True(a.Pool.Wanted[kind] <= atOnce * 2 * 1.5 + 6, $"{a.Pool.Wanted[kind]} {kind}");
            // the same on another peer, who asked at another hour
            var other = RampPool.Of(new ServiceRoads(a.Site), [.. a.Flights.Where(f => RampVisit.Seconds(f.Blocks) >= a.Day - 6 * 3600).Reverse()], a.Day, a.Gives, a.Bridges.Standing(), new ApronBuses(new ServiceRoads(a.Site), a.Bridges.BusDoors));
            Assert.True(other.Same(a.Pool));
            foreach (var c in calls) Assert.Equal(a.Pool.For(c.Key, null)!, other.For(c.Key, null)!);
        }
    }
}
