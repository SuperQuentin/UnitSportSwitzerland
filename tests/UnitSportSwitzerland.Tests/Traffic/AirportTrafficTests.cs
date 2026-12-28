using System.Reflection;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>
/// Air traffic's core (#2606), replayed without the engine on the test world's airport and on London (YXU)'s real network: nobody
/// touches anybody, nobody is stuck, flights keep their times, and what stands in the way is waited for.
/// </summary>
public partial class AirportTrafficTests(ITestOutputHelper log)
{
    private static readonly List<Obstacle> Nothing = [];

    internal static AirportSite Site(string icao)
    {
        if (icao == "LSXX") return FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
        string path = Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_site_{icao}.json");
        if (File.Exists(path)) return UnitSport.Airports.Terminal.TerminalFit.Settle(AirportSite.FromJson(File.ReadAllText(path)));
        using var zip = new System.IO.Compression.GZipStream(File.OpenRead(path + ".gz"), System.IO.Compression.CompressionMode.Decompress);
        return UnitSport.Airports.Terminal.TerminalFit.Settle(AirportSite.FromJson(new StreamReader(zip).ReadToEnd()));
    }

    private sealed class Field
    {
        public required SiteFacilities Facilities;
        public required FlightPlanBook Book;
        public required AirportTraffic Traffic;
    }

    private static Field Open(string icao, DateTime start, Func<DateTime, (double, double)>? wind = null, bool reset = true)
    {
        var lib = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var site = Site(icao);
        var fac = SiteFacilities.Of(site, lib.Airports.FirstOrDefault(a => a.Icao == site.Code))!;
        lib.SetSite(fac.Airport, fac.Zone, fac.Facilities);
        var book = lib.Book(fac.Airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(start), []))!;
        var t = new AirportTraffic(fac.Map, new BookSource(book)) { Usable = fac.Usable, Standing = fac.Standing, Wind = wind, BridgeTime = Bridged(icao).Seconds, StairsRoom = Bridged(icao).RoomForStairs, Posts = Bridged(icao).Posts };
        if (reset) t.Reset(start);
        return new Field { Facilities = fac, Book = book, Traffic = t };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<SiteBridges>> Bridges = new();
    private static SiteBridges Bridged(string icao) => Bridges.GetOrAdd(icao, i => new Lazy<SiteBridges>(() => SiteBridges.Of(Site(i)))).Value;

    private static DateTime At(int hour, int minute = 0, int second = 0) => new(2027, 7, 15, hour, minute, second, DateTimeKind.Utc);

    /// <summary>Runs on, checking at every second what must always hold; returns what was said.</summary>
    private static List<TrafficEvent> Run(Field f, double minutes, Func<DateTime, IReadOnlyList<Obstacle>>? obstacles = null, double longestStop = 600)
    {
        var said = new List<TrafficEvent>();
        var had = new Dictionary<int, RailPose>();
        for (var end = f.Traffic.Now.AddMinutes(minutes); f.Traffic.Now < end;)
        {
            var now = f.Traffic.Now.AddSeconds(0.5);
            f.Traffic.Step(now, obstacles?.Invoke(now) ?? Nothing);
            said.AddRange(f.Traffic.Drain());
            var low = new List<(TrafficAircraft A, Footprint F)>();
            foreach (var a in f.Traffic.Aircraft)
            {
                var p = a.Pose;
                // nobody moves with a bridge at the door, and the door is open only while it is there
                if (a.Bridge is { } bridge)
                {
                    double clock = (now - DateTime.UnixEpoch).TotalSeconds, takes = Bridged(f.Facilities.Airport.Icao).Seconds(a.Stand.Id, a.Frame)!.Value;
                    if (a.Phase != TrafficPhase.Parked) Assert.True(bridge.Away(clock, takes), $"{now:HH:mm:ss} #{a.Number} {a.Phase} with the bridge of stand {a.Stand.Id} still out");
                    Assert.Equal(a.Phase == TrafficPhase.Parked && bridge.Docked(clock, takes), (a.Look(now) & TrafficLook.FrontDoor) != 0);
                }
                // no bridge reaches it: people use both doors (#3154)
                else if (a.Phase == TrafficPhase.Parked && a.Look(now) is var look && (look & TrafficLook.DoorsOpen) != 0)
                    Assert.Equal(Bridged(f.Facilities.Airport.Icao) is var its && its.Seconds(a.Stand.Id, a.Frame) == null && its.RoomForStairs(a.Stand.Id, a.Frame), (look & TrafficLook.FrontDoor) != 0);
                if (had.TryGetValue(a.Number, out var q))
                {
                    double moved = Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y) + (p.H - q.H) * (p.H - q.H));
                    Assert.True(moved < a.V * 0.8 + 1.5, $"{now:HH:mm:ss} #{a.Number} {a.Phase} jumps {moved:F1} m at {a.V:F1} m/s");
                    Assert.True(Math.Abs(Math.IEEERemainder(p.Heading - q.Heading, 2 * Math.PI)) < 0.3, $"{now:HH:mm:ss} #{a.Number} {a.Phase} spins round");
                }
                had[a.Number] = p;
                Assert.True(a.Stopped < longestStop || a.Obstructed, $"{now:HH:mm:ss} #{a.Number} {a.Phase} at {a.S:F0} m has stood {a.Stopped:F0} s, for #{a.WaitsFor?.Number}{(a.Aside ? ", aside" : "")}");
                if (p.H < 12) low.Add((a, a.Outline()));
            }
            for (int i = 0; i < low.Count; i++)
                for (int k = i + 1; k < low.Count; k++)
                    Assert.False(low[i].F.Touches(low[k].F), $"{now:HH:mm:ss} #{low[i].A.Number} {low[i].A.Phase} touches #{low[k].A.Number} {low[k].A.Phase}");
        }
        return said;
    }

    // ---- the airport ------------------------------------------------------------------------------

    [Theory]
    [InlineData("LSXX", 9)]
    [InlineData("CYXU", 7)]
    public void Most_stands_can_be_used_side_by_side(string icao, int atLeast)
    {
        var site = Site(icao);
        var fac = SiteFacilities.Of(site, null)!;
        Assert.InRange(fac.Usable.Count, atLeast, site.Stands.Count);
        Assert.Equal(fac.Usable.Order(), fac.Facilities.Stands.Select(s => s.Ref).Order());
        // the same again: every peer works it out for itself
        Assert.Equal(fac.Facilities.Stands.Select(s => s.Ref), SiteFacilities.Of(Site(icao), null)!.Facilities.Stands.Select(s => s.Ref));
        // a stand something is parked on is given to nobody
        string one = fac.Usable.Order().First();
        var there = ParkedAircraftTests.On(site, site.Stands.First(s => s.Id == one), UnitSport.Terrain.Format.StandUse.Airliner);
        Assert.DoesNotContain(one, SiteFacilities.Of(site, null, new ParkedAircraft(site, [there], new HashSet<string>()))!.Usable);
    }

    [Theory]
    [InlineData("LSXX")]
    [InlineData("CYXU")]
    public void Every_stand_has_a_rail_in_and_out_for_every_runway_end(string icao)
    {
        var fac = SiteFacilities.Of(Site(icao), null)!;
        var planner = new RailPlanner(fac.Map);
        var frame = AirFrame.For(AircraftCode.C);
        foreach (var stand in fac.Map.Site.Stands.Where(s => fac.Usable.Contains(s.Id)))
            for (int r = 0; r < fac.Map.Runways.Count; r++)
                foreach (var end in new[] { fac.Map.Runways[r].A, fac.Map.Runways[r].B })
                {
                    string what = $"{stand.Id} {end.Designator}";
                    var way = Assert.IsType<Rail>(planner.Arrivals(frame, r, end, stand).FirstOrDefault());
                    var nose = way.NoseWheel(way.Length);
                    Assert.True(nose.DistanceTo(stand.At) < 0.3, $"{what}: ends {nose.DistanceTo(stand.At):F1} m off the stand");
                    Assert.True(Math.Abs(Math.IEEERemainder(way.At(way.Length).Heading - stand.Heading * Math.PI / 180, 2 * Math.PI)) < 0.02, $"{what}: ends askew");
                    // three degrees, over the threshold at some fifteen metres
                    Assert.InRange(way.At(way.Threshold).H, 11, 19);
                    Assert.InRange(way.At(way.Threshold - 5000).H, 5300 * RailPlanner.Glide - 20, 5300 * RailPlanner.Glide + 20);
                    Assert.Equal(0, way.At(way.Runway + 1).H, 2);
                    Assert.True(way.Vacated > way.Runway && way.Vacated < way.Length, what);

                    var leave = planner.Departure(frame, stand, r, end);
                    Assert.True(leave != null, what);
                    Assert.Equal([StopKind.PushEnd, StopKind.EnterRunway, StopKind.TakeOff], leave!.Stops.Where(s => s.Kind != StopKind.Cross).Select(s => s.Kind));
                    Assert.True(leave.Stops.Zip(leave.Stops.Skip(1)).All(p => p.First.S < p.Second.S), $"{what}: stops out of order");
                    var line = leave.At(leave.Stops[^1].S);
                    var (along, side) = AirfieldMap.On(end, AirfieldMap.Other(fac.Map.Runways[r], end), new(line.X, line.Y));
                    Assert.True(Math.Abs(side) < 1.5 && along > 0, $"{what}: lines up {side:F1} m beside the centreline");
                    // held clear of the runway
                    var hold = leave.At(leave.Stops[^2].S);
                    Assert.True(Math.Abs(AirfieldMap.On(end, AirfieldMap.Other(fac.Map.Runways[r], end), new(hold.X, hold.Y)).Side) > 40, $"{what}: waits on the runway");
                    // off the ground before the runway ends
                    var up = leave.At(leave.Runway);
                    Assert.True(AirfieldMap.On(end, AirfieldMap.Other(fac.Map.Runways[r], end), new(up.X, up.Y)).Along < fac.Map.Runways[r].Length, $"{what}: runs out of runway");
                    Assert.InRange(leave.At(leave.Runway + 3000).H, 200, 700);

                    // the nose: 2 to 4 degrees up on the glide path, 5 to 7 at the touch, some 15 after take-off, and never a nod
                    double Nose(Rail rail, double s) => rail.At(s).Pitch * 180 / Math.PI;
                    for (double s = way.Threshold - 8000; s < way.Threshold; s += 10) Assert.InRange(Nose(way, s), 2, 4);
                    Assert.InRange(Nose(way, way.Runway), 5, 7);
                    Assert.InRange(Nose(leave, leave.Runway), 7, 10);
                    Assert.InRange(Enumerable.Range(0, 200).Max(i => Nose(leave, leave.Runway + i * 10)), 13, 15.1);
                    for (double s = leave.Runway - 600; s < leave.Runway + 1500; s += 10)
                        Assert.True(Nose(leave, s + 10) > Nose(leave, s) - 0.01, $"{what}: the nose drops from {Nose(leave, s):F1}° to {Nose(leave, s + 10):F1}° at {s - leave.Runway:F0} m from lifting off");
                }
    }

    [Theory]
    [InlineData("LSXX")]
    [InlineData("CYXU")]
    public void No_aircraft_goes_through_a_wall(string icao)
    {
        var fac = SiteFacilities.Of(Site(icao), null)!;
        var site = fac.Map.Site;
        // the walls of terminals and other buildings, a point every half metre, by the 32 m square they stand in: an aircraft
        // is only tried against those it can reach (all of them at every step was 27 s of CPU)
        const double square = 32;
        static int Square(double v) => (int)Math.Floor(v / square);
        var walls = new Dictionary<(int X, int Y), List<(string What, SitePoint At)>>();
        foreach (var (what, ring) in site.Terminals.Select(t => ($"terminal {t.Name}", t.Outline.Outer)).Concat(site.Buildings.Select(b => ($"{b.Role} {b.Id}", b.Outline.Outer))))
            for (int i = 0; i < ring.Count; i++)
            {
                SitePoint a = ring[i], b = ring[(i + 1) % ring.Count];
                int n = Math.Max(1, (int)(a.DistanceTo(b) * 2));
                for (int k = 0; k < n; k++)
                {
                    var at = new SitePoint(a.X + (b.X - a.X) * k / n, a.Y + (b.Y - a.Y) * k / n);
                    var key = (Square(at.X), Square(at.Y));
                    if (!walls.TryGetValue(key, out var here)) walls[key] = here = [];
                    here.Add((what, at));
                }
            }
        Assert.NotEmpty(walls);
        var planner = new RailPlanner(fac.Map);
        var crossed = new SortedSet<string>();
        foreach (var stand in site.Stands.Where(s => fac.Usable.Contains(s.Id)))
        {
            // as large as that stand is used for
            var frame = AirFrame.For((AircraftCode)fac.Facilities.Stands.First(s => s.Ref == stand.Id).Size);
            for (int r = 0; r < fac.Map.Runways.Count; r++)
                foreach (var end in new[] { fac.Map.Runways[r].A, fac.Map.Runways[r].B })
                    foreach (var (way, rail) in planner.Arrivals(frame, r, end, stand).Select(x => ("in", x)).Append(("out", planner.Departure(frame, stand, r, end)!)))
                        for (double s = rail.GroundFrom; s <= rail.GroundTo; s += 2)
                        {
                            var p = rail.At(s);
                            var f = new Footprint(frame, p.X, p.Y, p.Heading);
                            double reach = f.Radius + 0.05;
                            for (int x = Square(p.X - reach); x <= Square(p.X + reach); x++)
                                for (int y = Square(p.Y - reach); y <= Square(p.Y + reach); y++)
                                    if (walls.TryGetValue((x, y), out var near))
                                        foreach (var (what, at) in near)
                                            if (f.Touches(at.X, at.Y, 0.05, tall: true)) crossed.Add($"stand {stand.Id} {way}, {rail.PartAt(s)}: {what}");
                        }
        }
        Assert.True(crossed.Count == 0, string.Join("; ", crossed));
    }

    // ---- a day ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("LSXX", 4, 17)]
    [InlineData("CYXU", 9, 17)]
    public void A_day_of_flights_comes_and_goes_on_time(string icao, int from, int hours)
    {
        var f = Open(icao, At(from));
        var said = Run(f, hours * 60);
        List<double> Late(TrafficEventKind kind, Func<Flight, DateTime> due) =>
            [.. said.Where(e => e.Kind == kind).Select(e => (e.At - due(f.Book.Find(e.Flight, e.At)!)).TotalMinutes).Order()];
        var inn = Late(TrafficEventKind.OnBlocks, x => x.Blocks);
        var push = Late(TrafficEventKind.Pushback, x => x.Blocks);
        var up = Late(TrafficEventKind.Airborne, x => x.Runway);
        // every flight of the book that has a stand, but those at the two edges of the day
        var due = f.Book.Between(At(from).AddMinutes(20), At(from).AddMinutes(hours * 60 - 20)).Where(x => !x.Cancelled && x.Stand != null).ToList();
        Assert.True(due.Count >= (icao == "LSXX" ? 40 : 4), $"only {due.Count} flights");
        var did = said.Where(e => e.Kind is TrafficEventKind.OnBlocks or TrafficEventKind.Pushback).Select(e => e.Flight).ToHashSet();
        Assert.Empty(due.Where(x => !did.Contains(x.Id)).Select(x => x.Id));
        foreach (var (l, what) in new[] { (inn, "on blocks"), (push, "pushed back"), (up, "airborne") })
        {
            Assert.True(Math.Abs(l[l.Count / 2]) < 1.6, $"{what}: half are {l[l.Count / 2]:F1} min late or more");
            Assert.True(l[(int)(l.Count * 0.9)] < 5, $"{what}: one in ten is {l[(int)(l.Count * 0.9)]:F1} min late or more");
            // one may leave early to let those behind it go
            Assert.True(l[0] > -6, $"{what}: {l[0]:F1} min early");
        }
        // in the order it happens to an aircraft
        foreach (var one in said.Where(e => e.Aircraft != 0).GroupBy(e => e.Flight))
        {
            var kinds = one.Select(e => e.Kind).Where(k => k is TrafficEventKind.ClearedToLand or TrafficEventKind.Touchdown or TrafficEventKind.Vacated or TrafficEventKind.OnBlocks
                or TrafficEventKind.Pushback or TrafficEventKind.TaxiOut or TrafficEventKind.LineUp or TrafficEventKind.ClearedForTakeOff or TrafficEventKind.Airborne).ToList();
            Assert.Equal(kinds.Distinct().Order(), kinds);
        }
    }

    /// <summary>The big ones, with the real aircraft's sizes (#2637): the busiest hours, nobody touches anybody and nobody is stuck.</summary>
    [Theory]
    [InlineData("LSGG", 8, 20, 2)]
    [InlineData("LSZH", 9, 40, 3)]
    public void The_big_airports_run_with_aircraft_of_their_real_size(string icao, int from, int atLeast, int heavies)
    {
        var f = Open(icao, At(from));
        var there = new Dictionary<int, AirFrame>();
        var said = new List<TrafficEvent>();
        for (int i = 0; i < 16; i++)
        {
            said.AddRange(Run(f, 5, longestStop: 1200));
            foreach (var a in f.Traffic.Aircraft) there[a.Number] = a.Frame;
        }
        Assert.True(said.Count(e => e.Kind is TrafficEventKind.OnBlocks or TrafficEventKind.Pushback) >= atLeast, $"{said.Count(e => e.Kind is TrafficEventKind.OnBlocks or TrafficEventKind.Pushback)} came or left, {there.Values.Count(x => x.Length > 50)} long");
        Assert.True(there.Values.Count(x => x.Length > 50) >= heavies, $"{there.Values.Count(x => x.Length > 50)} longer than 50 m");
    }

    [Fact]
    public void Two_run_apart_and_one_started_later_agree()
    {
        var a = Open("LSXX", At(7));
        var b = Open("LSXX", At(7));
        Run(a, 30);
        Run(b, 30);
        Assert.Equal(a.Traffic.Aircraft.Select(x => (x.Number, x.Phase, x.Pose)), b.Traffic.Aircraft.Select(x => (x.Number, x.Phase, x.Pose)));
        // one that begins now has the same flights on their way
        var late = Open("LSXX", a.Traffic.Now);
        string[] Moving(Field f) => [.. f.Traffic.Aircraft.Where(x => x.Rail != null && x.Phase != TrafficPhase.Climb).Select(x => x.Flight!.Id).Order()];
        Assert.Equal(Moving(a), Moving(late));
    }

    /// <summary>A full airport: whoever finds its stand taken and no other free waits or does without, and all the others go on.</summary>
    [Theory]
    [InlineData("LSXX", 6, 14)]
    [InlineData("LSGG", 5, 8)]
    public void With_no_other_stand_free_it_still_runs(string icao, int from, int hours)
    {
        var open = Open(icao, At(from), reset: false);
        var t = new AirportTraffic(open.Facilities.Map, new BookSource(open.Book))
            { Usable = new HashSet<string>(), Standing = open.Facilities.Standing, BridgeTime = Bridged(icao).Seconds, StairsRoom = Bridged(icao).RoomForStairs, Posts = Bridged(icao).Posts };
        t.Reset(At(from));
        int gone = 0;
        // somebody stands in the way of one that taxies for a while, so that stands stay taken
        for (var end = At(from + hours); t.Now < end;)
        {
            var now = t.Now.AddSeconds(0.5);
            t.Step(now, now.Minute < 25 && t.Aircraft.FirstOrDefault(a => a.Phase == TrafficPhase.TaxiOut) is { } a ? [new Obstacle(a.Pose.X + Math.Sin(a.Pose.Heading) * 40, a.Pose.Y + Math.Cos(a.Pose.Heading) * 40, 1, true)] : Nothing);
            gone += t.Drain().Count(e => e.Kind == TrafficEventKind.Airborne);
        }
        Assert.True(gone > 0);
    }

    [Fact]
    public void Whenever_it_starts_no_aircraft_is_missing()
    {
        var a = Open("LSXX", At(8));
        for (int i = 0; i < 40; i++)
        {
            Run(a, 7.3);
            var late = Open("LSXX", a.Traffic.Now);
            string[] There(Field f) => [.. f.Traffic.Aircraft.Where(x => x.Departure != null && x.Phase < TrafficPhase.TakeOff && x.Departure.Blocks < f.Traffic.Now.AddMinutes(25)).Select(x => x.Departure!.Id).Order()];
            Assert.Equal(There(a), There(late));
        }
    }

    /// <summary>What switches the stop bars: leave comes with the clearance, not before, and ends once it is over the line.</summary>
    [Fact]
    public void An_aircraft_shows_its_leave_to_pass_a_holding_position()
    {
        var f = Open("LSXX", At(11));
        int given = 0, over = 0;
        var had = new HashSet<int>();
        // the bars a runway lit for low visibility has (this one is not): one at each of its holding positions
        var bars = new AirfieldGround(f.Facilities.Map.Site).Holds.Where(h => h.Runway != null && h.Kind == TaxiNodeKind.Hold).Select(h => new StopBar(h.Node, h.Runway!.Id, h.At, h.Heading)).ToList();
        Assert.NotEmpty(bars);
        for (var end = f.Traffic.Now.AddHours(2); f.Traffic.Now < end;)
        {
            var now = f.Traffic.Now.AddSeconds(0.5);
            f.Traffic.Step(now, Nothing);
            var said = f.Traffic.Drain();
            foreach (var a in f.Traffic.Aircraft)
            {
                bool leave = (a.Look(now) & TrafficLook.Leave) != 0;
                if (a.Phase == TrafficPhase.HoldShort) Assert.False(leave, $"{now:HH:mm:ss} #{a.Number} waits at the line and has leave");
                if (a.Phase is TrafficPhase.Parked or TrafficPhase.Push or TrafficPhase.TakeOff or TrafficPhase.Climb) Assert.False(leave, $"{now:HH:mm:ss} #{a.Number} {a.Phase} with leave");
                if (leave && !had.Contains(a.Number)) Assert.Contains(said, e => e.Aircraft == a.Number && e.Kind is TrafficEventKind.LineUp or TrafficEventKind.Cross);
                // and it is the bar in front of it that goes out: over it, there is one under its nose
                var nose = a.Rail?.NoseWheel(a.S) ?? default;
                int bar = leave ? AirfieldMap.BarAhead(bars, nose, a.Pose.Heading) : -1;
                if (bar >= 0 && bars[bar].At.DistanceTo(nose) < 2) over++;
                if (leave) { if (had.Add(a.Number)) given++; } else had.Remove(a.Number);
            }
        }
        Assert.True(given > 2, $"leave {given} times");
        Assert.True(over > 0, "no bar out under an aircraft that passed one with leave");
    }

    [Fact]
    public void The_wind_turns_and_they_land_from_the_other_side()
    {
        var f = Open("LSXX", At(6), now => now < At(8) ? (90, 6) : (270, 6));
        var said = Run(f, 300);
        var ends = said.Where(e => e.Kind == TrafficEventKind.Touchdown).Select(e => (e.At, e.Runway)).ToList();
        Assert.Contains(ends, e => e.At < At(8) && e.Runway == "09");
        Assert.Contains(ends, e => e.At > At(8, 25) && e.Runway == "27");
        Assert.DoesNotContain(ends, e => e.At > At(8, 25) && e.Runway == "09");
        Assert.Single(said, e => e.Kind == TrafficEventKind.RunwayInUse);
    }

    // ---- what is in the way -------------------------------------------------------------------------

    private sealed class Had(AircraftCard card) : ICarded
    {
        public BridgeOrder? Bridge { get; set; } = card.Bridge;
    }

    /// <summary>
    /// An aircraft everybody has already gets a bridge while it stands there, and it is called back before the pushback: the peer that
    /// decides must have both as a client does (its bridges, its bots and an offline game go by its own copy; lost once in a merge, #424).
    /// </summary>
    [Fact]
    public void What_a_bridge_is_told_reaches_an_aircraft_that_stands_there_already()
    {
        var f = Open("LSXX", At(6));
        var told = new CraftCards();
        Dictionary<ushort, Had> host = [], client = [];
        HashSet<ushort> sent = [], back = [];
        for (int step = 0; step < 8 * 3600; step++)
        {
            // one step of the host's: two of the controller's, its new aircraft made beforehand
            var cards = new List<AircraftCard>();
            var made = new Dictionary<ushort, Had>();
            for (int k = 0; k < 2; k++)
            {
                f.Traffic.Step(f.Traffic.Now.AddSeconds(0.5), Nothing);
                foreach (var a in f.Traffic.Aircraft)
                    if (told.Say(a, cards) is { } card && !host.ContainsKey(card.Number)) made.TryAdd(card.Number, new Had(card));
            }
            Assert.Equal(cards.Count, cards.Select(c => c.Number).Distinct().Count());
            var before = host.ToDictionary(h => h.Key, h => (Craft: h.Value, h.Value.Bridge));
            CraftCards.Take(host, cards, c => new Had(c), made);
            CraftCards.Take(client, AircraftWire.ReadCards(AircraftWire.WriteCards(cards)), c => new Had(c));
            foreach (var a in f.Traffic.Aircraft)
            {
                ushort n = (ushort)a.Number;
                string who = $"{f.Traffic.Now:HH:mm:ss} #{n} {a.Phase}";
                Assert.True(host[n].Bridge == a.Bridge, $"{who}: its bridge was told {a.Bridge}, the host has {host[n].Bridge}");
                Assert.True(client[n].Bridge?.Out == a.Bridge?.Out && Math.Abs((client[n].Bridge?.At ?? 0) - (a.Bridge?.At ?? 0)) < 0.01, $"{who}: its bridge was told {a.Bridge}, a client has {client[n].Bridge}");
                if (!before.TryGetValue(n, out var was)) continue;
                Assert.Same(was.Craft, host[n]);
                if (was.Bridge == null && a.Bridge is { Out: true }) sent.Add(n);
                if (was.Bridge is { Out: true } && a.Bridge is { Out: false }) back.Add(n);
            }
            foreach (ushort n in host.Keys.Where(n => !f.Traffic.Aircraft.Any(a => a.Number == n)).ToList()) { host.Remove(n); client.Remove(n); told.Forget(n); }
        }
        Assert.True(sent.Count > 0 && back.Count > 0, $"{sent.Count} bridges sent to an aircraft that stood there, {back.Count} called back");
    }

    private static double Clock(DateTime at) => (at - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>Where a stand's bridge is at a moment, as everybody sees it.</summary>
    private static BridgePose Seen(Field f, SiteBridges.Built b, double clock) =>
        f.Traffic.Aircraft.FirstOrDefault(a => a.Bridge != null && a.Stand.Id == b.Stand.Id) is { } a && b.Dock(a.Frame) is { } dock ? BridgeMotion.At(b.Bridge, dock, a.Bridge, clock) : b.Bridge.Parked;

    /// <summary>
    /// Whoever is in a jet bridge, wherever in it and also while it moves, is not on the ground to an aircraft (#424, #2916): the
    /// controller is ahead of the picture, and must not look for them where the bridge will be. Who stands under it is on the ground.
    /// </summary>
    [Fact]
    public void Who_is_in_a_jet_bridge_is_never_in_the_way()
    {
        var f = Open("LSXX", At(6));
        var all = Bridged("LSXX");
        // along the middle, and to the sides of it
        static Godot.Vector3[] On(BridgePlan p)
        {
            var at = BridgeWay.Points(p, p.Parked).Skip(3).SkipLast(1).ToList();
            return [.. at.Zip(at.Skip(1)).SelectMany(s => new[] { 0f, 0.25f, 0.5f, 0.75f }.Select(u => s.First.Lerp(s.Second, u)))
                .SelectMany(q => new[] { new Godot.Vector3(-0.35f, 0, 0), default, new Godot.Vector3(0.3f, 0, 0.2f) }.Select(o => q + o))];
        }
        var riding = all.ByStand.Values.Select(b => (Built: b, Was: b.Bridge.Parked, On: On(b.Bridge))).ToArray();
        var self = new Obstacle(0, 0, 0.6, false);
        int moved = 0;
        for (int step = 0; step < 2 * 7200; step++)
        {
            double seen = Clock(f.Traffic.Now) - 1.6;
            var people = new List<(UnitSport.Terrain.Format.EcefPos, Obstacle)>();
            for (int i = 0; i < riding.Length; i++)
            {
                var (b, was, on) = riding[i];
                for (int k = 9; k >= 0; k--)
                {
                    var now = Seen(f, b, seen - k * 0.05);
                    if (now == was) continue;
                    moved++;
                    for (int j = 0; j < on.Length; j++) on[j] = BridgeParts.Carry(b.Bridge, was, now, on[j]) * on[j];
                    was = now;
                }
                riding[i].Was = was;
                people.AddRange(on.Select(q => (b.Out(q), self)));
            }
            var ground = new List<Obstacle>();
            f.Traffic.Walk(all, people, ground, seen);
            Assert.True(ground.Count == 0, $"{f.Traffic.Now:HH:mm:ss}: {ground.Count} of {people.Count} in a bridge count as on the ground");
            if (step % 600 == 0)
            {
                f.Traffic.Walk(all, [.. riding.Select(r => (r.Built.Out(new Godot.Vector3(r.On[^1].X, r.Built.Bridge.Ground, r.On[^1].Z)), self))], ground, seen);
                Assert.Equal(riding.Length, ground.Count);
            }
            f.Traffic.Step(f.Traffic.Now.AddSeconds(0.5), Nothing);
        }
        Assert.True(moved > 1000, "no bridge moved");
    }

    /// <summary>Somebody in the doorway from the bridge to the aircraft: the bridge stays, and the aircraft with it, until they have gone.</summary>
    [Fact]
    public void An_aircraft_waits_for_who_is_in_its_doorway()
    {
        var all = Bridged("LSXX");
        // when each bridge goes back, with nobody and with somebody who leaves the doorway a minute and a half later
        Dictionary<int, DateTime> Backs(Dictionary<int, DateTime>? usual)
        {
            var f = Open("LSXX", At(6));
            var back = new Dictionary<int, DateTime>();
            for (int step = 0; step < 4 * 7200; step++)
            {
                double seen = Clock(f.Traffic.Now) - 1.6;
                var people = new List<(UnitSport.Terrain.Format.EcefPos, Obstacle)>();
                if (usual != null)
                    foreach (var a in f.Traffic.Aircraft)
                        if (a.Bridge is { Out: true } && usual.TryGetValue(a.Number, out var then) && f.Traffic.Now > then.AddSeconds(-20) && f.Traffic.Now < then.AddSeconds(90))
                        {
                            var b = all.ByStand[a.Stand.Id];
                            people.Add((b.Out(BridgeParts.Cab(b.Bridge, Seen(f, b, seen)) * new Godot.Vector3(0, 0, BridgeSize.Front)), new Obstacle(a.Stand.At.X, a.Stand.At.Y, 0.6, false)));
                        }
                var ground = new List<Obstacle>();
                f.Traffic.Walk(all, people, ground, seen);
                Assert.Empty(ground);
                f.Traffic.Step(f.Traffic.Now.AddSeconds(0.5), ground);
                foreach (var e in f.Traffic.Drain())
                {
                    if (e.Kind == TrafficEventKind.BridgeBack) back.TryAdd(e.Aircraft, e.At);
                    if (e.Kind == TrafficEventKind.Pushback && back.TryGetValue(e.Aircraft, out var since)) Assert.True((e.At - since).TotalSeconds > 20, $"#{e.Aircraft} is pushed back with its bridge still at it");
                }
            }
            return back;
        }
        var free = Backs(null);
        Assert.NotEmpty(free);
        // (the first of them: what comes later may have changed with it)
        var (who, at) = free.MinBy(b => b.Value);
        var held = Backs(new() { [who] = at });
        Assert.InRange((held[who] - at).TotalSeconds, 88, 95);
    }

    [Fact]
    public void An_aircraft_stops_for_a_person_and_goes_on()
    {
        var f = Open("LSXX", At(6));
        TrafficAircraft? one = null;
        for (int i = 0; i < 400 && one == null; i++)
        {
            Run(f, 0.5);
            one = f.Traffic.Aircraft.FirstOrDefault(a => a.Phase is TrafficPhase.TaxiOut && a.V > 5 && a.Rail!.Stops[^2].S - a.S > 150);
        }
        Assert.NotNull(one);
        var ahead = one.Rail!.At(one.S + 80);
        var person = new Obstacle(ahead.X, ahead.Y, 0.4, false);
        var said = Run(f, 2, _ => [person]);
        Assert.True(one.Obstructed && one.V < 0.05, $"does not stop: {one.V:F1} m/s");
        // once, not at every metre it creeps nearer
        Assert.Single(said, e => e.Kind is TrafficEventKind.Blocked or TrafficEventKind.Unblocked && e.Aircraft == one.Number);
        Assert.False(one.Outline().Touches(person.X, person.Y, person.Radius, false), "ran over");
        double at = one.S;
        said = Run(f, 1.5);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Unblocked && e.Aircraft == one.Number);
        Assert.True(one.S > at + 50, "stays where it is");
    }

    /// <summary>The first aircraft that taxis along with nothing before it for a while, and the place this far ahead of it.</summary>
    private static (TrafficAircraft Who, RailPose Ahead) Taxiing(Field f, double ahead, Func<TrafficAircraft, bool> which)
    {
        for (int i = 0; i < 2000; i++)
        {
            Run(f, 0.1, longestStop: 1200);
            foreach (var a in f.Traffic.Aircraft)
                if (a.Phase is TrafficPhase.TaxiOut or TrafficPhase.TaxiIn && a.V > 5 && a.WaitsFor == null && which(a)
                    && (a.Phase == TrafficPhase.TaxiOut ? a.Rail!.Stops[^2].S - a.S : a.Rail!.Length - a.S) > ahead + 150) return (a, a.Rail!.At(a.S + ahead));
        }
        throw new InvalidOperationException("nobody taxis");
    }

    /// <summary>
    /// Somebody stays on a taxiway of a large airport for an hour (#2916), a person or a car, seen by a player or not: nobody is run
    /// over, the place is closed after a minute, and the airport goes on.
    /// </summary>
    [Theory]
    [InlineData(0.5, false, true)]
    [InlineData(2.3, true, true)]
    [InlineData(2.3, true, false)]
    public void Who_stays_on_a_taxiway_does_not_stop_the_airport(double radius, bool tall, bool seen)
    {
        var f = Open("LSGG", At(8, 40));
        f.Traffic.Watched = (_, _) => seen;
        // where most of them pass: the middle of the long taxiway
        var (one, at) = Taxiing(f, 90, a => a.Rail!.At(a.S + 90) is var p && Math.Abs(p.X - 290) + Math.Abs(p.Y - 33) < 260);
        var there = new Obstacle(at.X, at.Y, radius, tall);
        var from = f.Traffic.Now;
        var said = Run(f, 60, _ =>
        {
            foreach (var a in f.Traffic.Aircraft) Assert.False(a.Pose.H < 3 && a.Outline().Touches(there.X, there.Y, there.Radius, there.Tall), $"#{a.Number} ran over them");
            return [there];
        }, longestStop: 1500);
        Assert.Single(said, e => e.Kind == TrafficEventKind.Blocked && e.Aircraft == one.Number);
        var closed = Assert.Single(said, e => e.Kind == TrafficEventKind.WayClosed);
        Assert.InRange((closed.At - from).TotalSeconds, 55, 110);
        Assert.True(Math.Abs(closed.X - there.X) + Math.Abs(closed.Y - there.Y) < 0.1);
        Assert.Contains(said, e => e.Kind == (seen ? TrafficEventKind.StandsAside : TrafficEventKind.TakenOver) || e.Kind == TrafficEventKind.GoesPast);
        // the others come and go
        var due = f.Book.Between(from.AddMinutes(1), from.AddMinutes(45)).Where(x => !x.Cancelled && x.Stand != null && x.Blocks > from.AddMinutes(1) && x.Blocks < from.AddMinutes(45)).ToList();
        var did = said.Where(e => e.Kind is TrafficEventKind.OnBlocks or TrafficEventKind.Pushback).Select(e => e.Flight).ToHashSet();
        Assert.True(due.Count >= 12, $"only {due.Count} flights");
        var missing = due.Where(x => !did.Contains(x.Id)).ToList();
        Assert.True(missing.Count <= 2, $"{missing.Count} of {due.Count} never came or left: {string.Join(' ', missing.Select(x => x.Id))}");
        // they leave: whoever waited goes on, and nothing is closed any more
        said = Run(f, 15, longestStop: 1500);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.WayFree);
        Assert.DoesNotContain(f.Traffic.Aircraft, a => a.Aside || a.Obstructed);
        Assert.False(f.Traffic.Planner.Shut);
    }

    /// <summary>The same on the small test airport, for as long and at every place an aircraft comes by.</summary>
    [Theory]
    [InlineData(6, 60, 0)]
    [InlineData(7, 90, 3)]
    [InlineData(9, 140, -6)]
    [InlineData(11, 200, 5)]
    public void One_aircraft_after_the_other_goes_on(int hour, double ahead, double beside)
    {
        var f = Open("LSXX", At(hour));
        f.Traffic.Watched = (_, _) => true;
        var (one, at) = Taxiing(f, ahead, _ => true);
        var there = new Obstacle(at.X + Math.Cos(at.Heading) * beside, at.Y - Math.Sin(at.Heading) * beside, 0.5, false);
        var said = Run(f, 40, _ =>
        {
            foreach (var a in f.Traffic.Aircraft) Assert.False(a.Pose.H < 3 && a.Outline().Touches(there.X, there.Y, there.Radius, there.Tall), $"#{a.Number} ran over them");
            return [there];
        }, longestStop: 2400);
        Assert.Contains(said, e => e.Aircraft == one.Number && e.Kind is TrafficEventKind.GoesPast or TrafficEventKind.StandsAside or TrafficEventKind.Rerouted);
        Run(f, 40, longestStop: 2400);
        Assert.DoesNotContain(f.Traffic.Aircraft, a => a.Aside || a.Obstructed);
        Assert.DoesNotContain(f.Traffic.Aircraft, a => a.Number == one.Number && a.Phase is TrafficPhase.TaxiIn or TrafficPhase.TaxiOut);
    }

    /// <summary>
    /// A player who flies asks for the runway again and again and never uses it (#2642), while somebody stays on a taxiway (#2916): the
    /// runway held for them is on no rail, and nothing that is done about the other trips over it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_player_has_the_runway_while_somebody_stays_on_a_taxiway(bool seen)
    {
        var f = Open("LSXX", At(6));
        var t = f.Traffic;
        t.Watched = (_, _) => seen;
        var (_, at) = Taxiing(f, 60, _ => true);
        var there = new Obstacle(at.X, at.Y, 0.5, false);
        int given = 0, taken = 0;
        bool has = false;
        var said = Run(f, 90, _ =>
        {
            // beside the holding point nearest the runway's end, wherever that is now
            var (runway, end) = t.Leaving;
            var hold = t.Map.Site.Taxi.Nodes.Where(n => n.Kind == TaxiNodeKind.Hold && n.Runway == t.Map.Runways[runway].Id).MinBy(n => n.At.DistanceTo(end.At))!.At;
            var me = new Visitor(AirportTraffic.FirstVisitor, "HB-KLA", hold.X, hold.Y, 0, 0);
            t.Visitors([me]);
            t.Ask(me, VisitorAsk.TakeOff);
            foreach (var a in t.Aircraft)
            {
                Assert.NotEqual(me.Number, a.Number);
                Assert.False(a.Pose.H < 3 && a.Outline().Touches(there.X, there.Y, there.Radius, there.Tall), $"#{a.Number} ran over them");
            }
            return [there];
        }, longestStop: 5400);
        foreach (var e in said.Where(e => e.Aircraft == AirportTraffic.FirstVisitor))
        {
            if (e.Kind == TrafficEventKind.ClearedForTakeOff) { given++; has = true; }
            if (e.Kind == TrafficEventKind.OwnCancel) { taken++; has = false; }
        }
        Assert.True(given >= 2 && given - taken == (has ? 1 : 0), $"given {given} times, taken back {taken} times");
        Assert.Contains(said, e => e.Kind == TrafficEventKind.WayClosed);
        Assert.Contains(said, e => e.Kind is TrafficEventKind.GoesPast or TrafficEventKind.StandsAside or TrafficEventKind.TakenOver or TrafficEventKind.Rerouted);
        // while they have it nobody else is let onto it
        has = false;
        foreach (var e in said)
            if (e.Aircraft == AirportTraffic.FirstVisitor) has = e.Kind == TrafficEventKind.ClearedForTakeOff || has && e.Kind != TrafficEventKind.OwnCancel;
            else Assert.False(has && e.Kind is (TrafficEventKind.LineUp or TrafficEventKind.ClearedToLand), $"{e} while a player has the runway");
        // both gone: everything flows again
        Run(f, 40, longestStop: 5400);
        Assert.DoesNotContain(t.Aircraft, a => a.Aside || a.Obstructed);
        Assert.True(f.Traffic.Order.Count(a => a.Phase == TrafficPhase.HoldShort) < 3);
    }

    /// <summary>Somebody who keeps coming back in front of the same aircraft, about 14 m before its nose, each time it moves again.</summary>
    [Fact]
    public void Who_comes_back_in_front_of_it_is_never_run_over()
    {
        var f = Open("LSGG", At(8, 40));
        f.Traffic.Watched = (_, _) => true;
        var (one, at) = Taxiing(f, 30, _ => true);
        Obstacle? there = new Obstacle(at.X, at.Y, 0.5, false);
        double stood = 0;
        int back = 0;
        for (int i = 0; i < 6000 && back < 8 && one.Rail != null; i++)
        {
            Run(f, 0.25 / 60, _ => there is { } o ? [o] : [], longestStop: 2400);
            if (there is { } p)
            {
                Assert.False(one.Outline().Touches(p.X, p.Y, p.Radius, p.Tall), $"ran over them the {back + 1}. time, at {one.V:F1} m/s");
                stood = one.V < 0.05 ? stood + 0.25 : 0;
                if (stood > 20) (there, stood) = (null, 0);
            }
            else if (one.V > 2)
            {
                var q = one.Rail.At(one.S + 30);
                there = new Obstacle(q.X, q.Y, 0.5, false);
                back++;
            }
        }
        Assert.True(back >= 3 || one.Rail == null, $"it moved again only {back} times");
    }

    /// <summary>Nobody on the ground stops an aircraft in the air: under the approach it flies on, with somebody on the runway it goes round.</summary>
    [Theory]
    [InlineData(-400, false)]
    [InlineData(700, true)]
    public void One_cleared_to_land_flies_on_or_goes_round(double past, bool round)
    {
        var f = Open("LSGG", At(8, 40));
        TrafficAircraft? one = null;
        for (int i = 0; i < 4000 && one == null; i++)
        {
            Run(f, 0.02, longestStop: 1200);
            one = f.Traffic.Aircraft.FirstOrDefault(a => a.Phase == TrafficPhase.Approach && f.Traffic.Order.Contains(a) && a.Rail!.Threshold - a.S > 1200);
        }
        Assert.NotNull(one);
        var end = one!.End!;
        double h = end.Heading * Math.PI / 180;
        var there = new Obstacle(end.At.X + Math.Sin(h) * past, end.At.Y + Math.Cos(h) * past, 0.5, false);
        double slowest = 99;
        var said = new List<TrafficEvent>();
        for (int i = 0; i < 240 && one.Pose.H > 3; i++)
        {
            said.AddRange(Run(f, 0.25 / 60, _ => [there], longestStop: 1200));
            if (one.Pose.H > 3) slowest = Math.Min(slowest, one.V);
        }
        Assert.True(slowest > 55, $"{slowest:F0} m/s in the air");
        Assert.Equal(round, said.Any(e => e.Kind == TrafficEventKind.GoAround && e.Aircraft == one.Number));
    }

    [Fact]
    public void Who_stands_beside_the_runway_closes_nothing()
    {
        var f = Open("LSXX", At(6));
        var r = f.Facilities.Map.Runways[0];
        var (mx, my) = ((r.A.At.X + r.B.At.X) / 2, (r.A.At.Y + r.B.At.Y) / 2);
        double h = r.A.Heading * Math.PI / 180, off = r.Width / 2 + 5;
        var beside = new Obstacle(mx + Math.Cos(h) * off, my - Math.Sin(h) * off, 0.5, false);
        var said = Run(f, 90, _ => [beside]);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Touchdown);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Airborne);
        Assert.DoesNotContain(said, e => e.Kind is TrafficEventKind.GoAround or TrafficEventKind.Diverts);
    }

    [Fact]
    public void Nobody_lands_on_a_car_on_the_runway()
    {
        var f = Open("LSXX", At(6));
        var r = f.Facilities.Map.Runways[0];
        var car = new Obstacle((r.A.At.X + r.B.At.X) / 2, (r.A.At.Y + r.B.At.Y) / 2, 2.5, true);
        for (int i = 0; i < 400 && !f.Traffic.Aircraft.Any(a => a.Phase == TrafficPhase.Approach && a.Rail!.Threshold - a.S is > 6000 and < 9000); i++) Run(f, 0.25);
        var from = f.Traffic.Now;
        var said = Run(f, 60, _ => [car], longestStop: 7200);
        // what had been cleared already may land or leave in the first minute
        Assert.DoesNotContain(said, e => e.Kind is TrafficEventKind.Touchdown or TrafficEventKind.ClearedForTakeOff && e.At > from.AddMinutes(1.5));
        Assert.Contains(said, e => e.Kind == TrafficEventKind.GoAround && e.Via == "runway obstructed");
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Diverts);
        // it drives away: all is well again
        said = Run(f, 60, longestStop: 7200);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Touchdown);
        Assert.Contains(said, e => e.Kind == TrafficEventKind.Airborne);
    }

    [Fact]
    public void The_wind_is_the_same_for_all_and_changes_slowly()
    {
        var had = AirportWind.At("CYXU", At(0));
        Assert.Equal(had, AirportWind.At("CYXU", At(0)));
        double most = 0;
        for (int m = 5; m < 14400; m += 5)
        {
            var w = AirportWind.At("CYXU", At(0).AddMinutes(m));
            Assert.InRange(w.Speed, 0, 9);
            Assert.True(Math.Abs(Math.IEEERemainder(w.From - had.From, 360)) < 15 && Math.Abs(w.Speed - had.Speed) < 0.8, $"jumps after {m} min");
            most = Math.Max(most, w.Speed);
            had = w;
        }
        Assert.True(most > 4, "never blows");
    }

    // ---- one that comes from elsewhere with a player aboard (#2935) -----------------------------------

    [Theory]
    [InlineData("LSXX")]
    [InlineData("CYXU")]
    public void One_that_comes_with_somebody_aboard_is_given_a_landing_and_a_stand(string icao)
    {
        var f = Open(icao, At(14));
        var kind = AircraftKind.Of("A320");
        var its = f.Book.Between(At(14), At(14).AddHours(20)).First(x => x is { Arrives: true, Cancelled: false, Stand: not null } && !x.Cargo && x.Blocks > At(14, 40)) with { Aircraft = kind };
        // it can be there half an hour from now at the soonest
        var reach = At(14, 30);
        var coming = new Expected(7, kind, its, (_, _, _) => reach, At(14, 5));
        int? number = null;
        Slot slot = default;
        for (var t = At(14); t < At(14, 28); t = t.AddSeconds(30))
        {
            f.Traffic.Expect([coming]);
            Run(f, 0.5);
            if (f.Traffic.Slots() is not { Count: > 0 } given) continue;
            Assert.Null(number);
            Assert.True(t >= At(14, 4, 30), "too early");
            slot = Assert.Single(given);
            number = slot.Number;
        }
        Assert.NotNull(number);
        Assert.Equal(7, slot.Id);
        Assert.InRange((slot.At - reach).TotalMinutes, 1, 20);
        // held there for it, unseen, until it comes; and then it lands, taxies in and stands there
        var a = f.Traffic.Aircraft.Single(x => x.Number == number);
        Assert.Equal(slot.Pose, a.Pose);
        while (f.Traffic.Now < slot.At) { f.Traffic.Expect([coming]); f.Traffic.Step(f.Traffic.Now.AddSeconds(0.5), Nothing); Assert.True(a.S < 60); }
        Assert.Equal(slot.At, f.Traffic.Now);
        Assert.Equal(0, a.S, 6);
        f.Traffic.Expect([]);
        var said = Run(f, 25);
        Assert.Equal(TrafficPhase.Parked, a.Phase);
        Assert.Single(said, e => e.Kind == TrafficEventKind.OnBlocks && e.Aircraft == number);
        // the plan's own never came
        Assert.Single(f.Traffic.Aircraft, x => x.Arrival?.Id == its.Id);
    }

    [Fact]
    public void One_that_cannot_make_it_gets_another_landing_and_one_that_no_longer_comes_none()
    {
        var f = Open("CYXU", At(14));
        var kind = AircraftKind.Of("A320");
        var its = f.Book.Between(At(14), At(14).AddHours(20)).First(x => x is { Arrives: true, Cancelled: false, Stand: not null } && x.Blocks > At(14, 40)) with { Aircraft = kind };
        var coming = new Expected(1, kind, its, (_, _, _) => At(14, 20), At(14));
        f.Traffic.Expect([coming]);
        Run(f, 1);
        var first = Assert.Single(f.Traffic.Slots());
        f.Traffic.Expect([coming with { NotBefore = first.At.AddMinutes(4) }]);
        Run(f, 1);
        var second = Assert.Single(f.Traffic.Slots());
        Assert.True(second.At >= first.At.AddMinutes(4));
        Assert.DoesNotContain(f.Traffic.Aircraft, a => a.Number == first.Number);
        f.Traffic.Expect([]);
        Assert.DoesNotContain(f.Traffic.Aircraft, a => a.Number == second.Number);
    }

    /// <summary>
    /// The quick tier's hour check wants a flight in, a pushback, a take-off and, near the player (who starts on the course's own start), an
    /// aircraft one can walk into: only those get a body. From 12:00 for twenty minutes it had none of them, on any PC (#3148): the test airport is quiet then. Set up here as the game does
    /// it, with what stays parked there: that takes four of its stands and changes its timetable.
    /// </summary>
    [Theory]
    [Trait("Reads", "Repo")]
    [InlineData(90)]
    [InlineData(270)]
    public void The_quick_check_has_flights_to_look_at(double windFrom)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        string row = File.ReadLines(Path.Combine(dir!.FullName, "tools", "lib", "checkmap.txt")).Single(l => l.Contains("--airtrafficcheck hour"));
        double Arg(string name) => double.Parse(row.Split(name + " ")[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("--date 2027-07-15", row);
        DateTime start = At(0).AddHours(Arg("--time") - 2), end = start.AddMinutes(Arg("--minutes"));   // Swiss summer time

        var place = CoursePlace.Flat(2583250, 1113250);   // SpawnPoint's
        var site = FixtureAirport.Site(place);
        var all = FixtureAirport.Plan(place).Airports.Single().Stands;
        var stay = all.Where(s => s.Use != UnitSport.Terrain.Format.StandUse.Airliner).Concat(all.Where(s => s.Use == UnitSport.Terrain.Format.StandUse.Airliner).Take(1)).ToList();
        var bridges = SiteBridges.Of(site);
        var fac = SiteFacilities.Of(site, null, new ParkedAircraft(site, stay, bridges.ByStand.Keys.ToHashSet()), bridges)!;
        Assert.Equal(7, fac.Usable.Count);   // what the game says as it loads it
        var lib = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        lib.SetSite(fac.Airport, fac.Zone, fac.Facilities);
        var book = lib.Book(fac.Airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(start), []))!;
        var t = new AirportTraffic(fac.Map, new BookSource(book)) { Usable = fac.Usable, Standing = fac.Standing, Wind = _ => (windFrom, 8), BridgeTime = bridges.Seconds, Posts = bridges.Posts };
        t.Reset(start);
        log.WriteLine($"{t.Aircraft.Count} aircraft at {start:HH:mm} UTC");
        var spawn = site.FromGeo(all[0].Place.LatDeg, all[0].Place.LonDeg);   // (metres east and north: the start is as far from this stand as its notation says)
        spawn = new SitePoint(spawn.X + place.StartE - all[0].E, spawn.Y + place.StartN - all[0].N);
        var said = new List<TrafficEvent>();
        bool near = false;
        while (t.Now < end)
        {
            t.Step(t.Now.AddSeconds(0.5), Nothing);
            said.AddRange(t.Drain());
            near |= t.Aircraft.Any(a => a.V < 1 && a.Pose.H < 1 && new SitePoint(a.Pose.X, a.Pose.Y).DistanceTo(spawn) < 130 && WalkedInto(a));   // (a body is there within 150 m)
        }
        foreach (var e in said) log.WriteLine($"{e}");
        foreach (var kind in new[] { TrafficEventKind.OnBlocks, TrafficEventKind.Pushback, TrafficEventKind.Airborne }) Assert.Contains(said, e => e.Kind == kind);
        Assert.True(near, "nothing near the player that one can walk into");
        // the check's own question: whoever is due till a quarter of an hour before its end has come or left
        DateTime from = start.AddMinutes(1), to = end.AddMinutes(-15);
        var due = book.Between(from, to).Where(x => x.Blocks > from && x.Blocks < to && x is { Stand: not null, Cancelled: false }).ToList();
        Assert.NotEmpty(due);
        foreach (var x in due) Assert.Contains(said, e => e.Flight == x.Id && e.Kind == (x.Direction == FlightDirection.Arrival ? TrafficEventKind.OnBlocks : TrafficEventKind.Pushback));
    }

    /// <summary>The types with a cabin (<c>Airliner.KindOf</c>, which needs the engine).</summary>
    private static bool WalkedInto(TrafficAircraft a) => AircraftTypes.For(a.Kind).Code is "A320" or "E75S" or "B738";
}
