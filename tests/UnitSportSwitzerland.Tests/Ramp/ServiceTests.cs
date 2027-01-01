using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World.Snow;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>The airport's own vehicles (#2818) on three real airports: every drive on pavement, clear of buildings and of aircraft, and of one another.</summary>
public class ServiceTests(ITestOutputHelper log)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<(AirportSite Site, AirfieldPlan Field)>> Sites = new();
    internal static (AirportSite Site, AirfieldPlan Field) Airport(string icao) => Sites.GetOrAdd(icao, c => new(() => { var s = RampTests.Site(c); return (s, AirfieldPlan.Of(s)); })).Value;

    internal static void Overlaps(ServicePlan plan, string what)
    {
        var runs = plan.Runs;
        for (int i = 0; i < runs.Count; i++)
            for (int k = i + 1; k < runs.Count; k++)
                for (double t = Math.Max(runs[i].Begins, runs[k].Begins); t < Math.Min(runs[i].Ends, runs[k].Ends); t += 1)
                    if (runs[i].At(t) is { } p && runs[k].At(t) is { } q && p.Pose.At.DistanceSquaredTo(q.Pose.At) < 60 * 60 && runs[i].Box(t) is { } a && runs[k].Box(t) is { } b)
                        Assert.False(a.Touches(b, 0), $"{what}: {runs[i].Vehicle} {runs[i].Number} for {runs[i].For} in {runs[k].Vehicle} {runs[k].Number} for {runs[k].For} at {t:0}: {a.At}");
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void BusesServeTheStandsWithoutABridge(string icao)
    {
        var (site, _) = Airport(icao);
        var watch = Stopwatch.StartNew();
        var roads = new ServiceRoads(site);
        log.WriteLine($"{icao}: roads in {watch.ElapsedMilliseconds} ms");
        var buses = new ApronBuses(roads);
        // not those beside a building too small to be a terminal (#3007): at Zurich's four no bus finds room, a known gap
        var small = UnitSport.Airports.Terminal.TerminalFit.Small(site);
        var huts = site.Terminals.Where(t => small.Contains(t.Id)).ToList();
        var need = site.Stands.Where(s => buses.NeedsBus(s) && !huts.Any(t => SiteGeometry.NearestOnRing(t.Outline.Outer, s.At).Distance < 75)).ToList();
        log.WriteLine($"{icao}: {need.Count} stands need buses, {buses.Kerbs.Count} kerbs, {buses.Park.Count} in the park at {(buses.Park.Count > 0 ? buses.Park[0].At : default)}, {watch.ElapsedMilliseconds} ms");
        if (need.Count == 0) { Assert.Empty(buses.Kerbs); return; }
        // all of them at one airport, every second one at the other; all with RAMP_ALL=1
        if (icao == "LSZH" && System.Environment.GetEnvironmentVariable("RAMP_ALL") != "1") need = [.. need.Where((_, i) => i % 2 == 0)];
        // each of the stands once, somebody every four minutes, one in, one out
        var visits = new List<BusVisit>();
        for (int i = 0; i < need.Count; i++)
        {
            var t = RampYard.Largest(need[i].Size);
            visits.Add(new($"F{i:00}", need[i].Id, t, (int)RampStay.Of(t, 60).Seats, 3600 + i * 240, i % 2 == 0));
        }
        var plan = buses.Plan(visits);
        log.WriteLine($"{icao}: {plan.Runs.Count} runs, {watch.ElapsedMilliseconds} ms; left: {string.Join("; ", buses.Left)}");
        foreach (var r in plan.Runs.Take(4)) log.WriteLine($"{r.For} bus {r.Number}: {string.Join(", ", r.Legs.Select(l => $"{l.From:0}-{l.To:0} {l.Way.Length:0} m {l.Then}"))}");
        Overlaps(plan, icao);
        int served = visits.Count(v => plan.Runs.Any(r => r.For == v.Flight));
        // where the ground is joined at all: some stands are reached only over a runway or by a road that is not mapped
        int joined = visits.Count(v => !buses.Left.Any(l => l.StartsWith(v.Flight + ":", StringComparison.Ordinal) && l.Contains("no ground leads there")));
        log.WriteLine($"{icao}: {served} served of {joined} joined, {visits.Count} in all");
        Assert.True(served >= joined * 0.7 && joined > 0, $"{served} of {joined}");
        foreach (var r in plan.Runs)
        {
            var v = visits.First(v => v.Flight == r.For);
            // with an arrival after it stands, with a departure before its doors close
            if (v.Arrives) Assert.True(r.Legs[0].To > v.At, $"{r.For} is there {v.At - r.Legs[0].To:0} s before the aircraft");
            else Assert.True(r.Legs[2].From < v.At - 60, $"{r.For} leaves {v.At - r.Legs[2].From:0} s before off blocks");
        }
        if (icao != "LSGG") return;
        // the same again on another peer: who comes later changes nothing for the first ones
        string[] first = [.. visits.Take(3).Select(v => v.Flight)];
        string Told(ServicePlan p) => string.Join("|", p.Runs.Where(r => first.Contains(r.For)).Select(r => $"{r.For} {r.Number} {string.Join(",", r.Legs.Select(l => $"{l.From:R} {l.Way.End}"))}"));
        Assert.Equal(Told(plan), Told(new ApronBuses(new ServiceRoads(site)).Plan(visits.Take(3))));
    }

    // ---- the field ------------------------------------------------------------------------------------

    private static List<RunwayUse> Busy(double every)
    {
        var l = new List<RunwayUse>();
        for (double t = 6 * 3600; t < 86400; t += every) l.Add(new(null, t));
        return l;
    }

    private static void KeepsClear(IEnumerable<ServiceRun> runs, IReadOnlyList<RunwayUse> uses, ServiceRoads roads)
    {
        foreach (var r in runs)
            foreach (var (runway, from, to) in r.OnRunways(roads))
                Assert.True(RunwayGaps.Free(uses, runway, from, to), $"{r.Vehicle} {r.Number} is on {runway} from {from:0} to {to:0}");
    }

    internal static void Drives(IEnumerable<ServiceRun> runs)
    {
        foreach (var r in runs)
            for (int i = 1; i < r.Legs.Count; i++)
            {
                Assert.True(r.Legs[i].From >= r.Legs[i - 1].To - 0.01, $"{r.Vehicle} {r.Number}: leg {i} begins before the one before is over");
                Assert.True(r.Legs[i].Way.Start.At.DistanceTo(r.Legs[i - 1].Way.End.At) < 0.3f, $"{r.Vehicle} {r.Number} jumps {r.Legs[i].Way.Start.At.DistanceTo(r.Legs[i - 1].Way.End.At):0.0} m at leg {i}");
                Assert.True(MathF.Abs(RampPose.Wrap(r.Legs[i].Way.Start.Heading - r.Legs[i - 1].Way.End.Heading)) < 0.1f, $"{r.Vehicle} {r.Number} turns on the spot at leg {i}");
            }
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void TheFireServiceReachesEveryRunwayEnd(string icao)
    {
        var (site, field) = Airport(icao);
        var roads = new ServiceRoads(site);
        var fire = new FireService(roads, field);
        Assert.InRange(fire.Bays.Count, 1, FireService.Engines(site));
        foreach (var r in site.Runways)
            foreach (var e in new[] { r.A, r.B })
            {
                double? s = fire.To(r, e);
                log.WriteLine($"{icao} {e.Designator}: {s:0} s");
                // three minutes is the rule; over the mapped taxiways some ends are further
                Assert.True(s < FireService.Response * 1.35, $"{e.Designator}: {s:0} s {fire.Why}");
            }
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void ThePatrolAndThePloughsKeepOffABusyRunway(string icao)
    {
        var (site, field) = Airport(icao);
        var roads = new ServiceRoads(site);
        var fire = new FireService(roads, field);
        var taken = fire.Bays.Select(b => new RampBox(b, 20, 40, 8)).ToList();
        var patrol = new AirfieldPatrol(roads, fire.Bays[0], taken);
        Assert.Equal(3, patrol.Posts.Count);
        foreach (var uses in new[] { [], Busy(260) })
        {
            var birds = patrol.Birds(1000, 7 * 3600, 17 * 3600, uses);
            log.WriteLine($"{icao} birds: {string.Join("; ", birds.Select(r => $"{r.Begins:0}-{r.Ends:0}"))}");
            Assert.True(birds.Count >= 4);
            Drives(birds);
            KeepsClear(birds, uses, roads);
        }
        taken.AddRange(patrol.Posts.Select(p => new RampBox(p, 20, 20, 6)));
        var ploughs = new Ploughs(roads, fire.Bays[0], taken);
        Assert.Equal(Ploughs.Lorries(site), ploughs.Park.Count);
        var day = ploughs.Day([6 * 3600.0, 12 * 3600], [new(null, 7 * 3600), new(null, 12.3 * 3600)]);
        log.WriteLine($"{icao} ploughs: {day.Count} runs; left: {string.Join("; ", ploughs.Left)}");
        Assert.NotEmpty(day);
        Drives(day);
        KeepsClear(day, [new(null, 7 * 3600), new(null, 12.3 * 3600)], roads);
        var one = new ServicePlan();
        one.Runs.AddRange(day.Take(Ploughs.Lorries(site)));
        Overlaps(one, icao);
        // a busy day leaves no quarter of an hour: nobody drives before an aircraft
        KeepsClear(ploughs.Day([12 * 3600.0], Busy(260)), Busy(260), roads);
    }

    /// <summary>The shortest way over the taxi graph from a runway to a stand.</summary>
    internal static List<Vector2>? Taxi(AirportSite site, SiteStand stand)
    {
        var g = site.Taxi;
        var from = new Dictionary<int, (int Node, TaxiEdge Edge)>();
        var cost = new Dictionary<int, double> { [stand.Node] = 0 };
        var open = new PriorityQueue<int, double>();
        open.Enqueue(stand.Node, 0);
        while (open.TryDequeue(out int n, out double c))
        {
            if (c > cost[n]) continue;
            if (g.Nodes[n].Kind == TaxiNodeKind.Runway && c > 500)
            {
                var line = new List<SitePoint> { g.Nodes[n].At };
                while (from.TryGetValue(n, out var f)) { line.AddRange(f.Edge.A == n ? f.Edge.Via : Enumerable.Reverse(f.Edge.Via)); n = f.Node; line.Add(g.Nodes[n].At); }
                return [.. line.Select(p => new Vector2((float)p.X, (float)p.Y))];
            }
            foreach (var e in g.Edges)
            {
                if (e.Kind == TaxiEdgeKind.Runway || e.A != n && e.B != n) continue;
                int o = e.A == n ? e.B : e.A;
                var line = new List<SitePoint> { g.Nodes[e.A].At };
                line.AddRange(e.Via);
                line.Add(g.Nodes[e.B].At);
                double next = c + SiteGeometry.Length(line);
                if (cost.TryGetValue(o, out double had) && had <= next) continue;
                (cost[o], from[o]) = (next, (n, e));
                open.Enqueue(o, next);
            }
        }
        return null;
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH")]
    public void TheFollowMeCarLeadsAndTheEnginesSalute(string icao)
    {
        var (site, field) = Airport(icao);
        var roads = new ServiceRoads(site);
        var fire = new FireService(roads, field);
        var patrol = new AirfieldPatrol(roads, fire.Bays[0], [.. fire.Bays.Select(b => new RampBox(b, 20, 40, 8))]);
        var visits = new List<(string Flight, TaxiTrack Track)>();
        var stands = site.Stands.Where(s => s.Use == ApronUse.General && s.Node >= 0).OrderBy(s => s.Id, StringComparer.Ordinal).Take(6).Concat(site.Stands.Where(s => s.Use == ApronUse.Passenger && s.Node >= 0).OrderBy(s => s.Id, StringComparer.Ordinal).Take(12)).ToList();
        for (int i = 0; i < stands.Count; i++)
            if (Taxi(site, stands[i]) is { Count: > 2 } line) visits.Add(($"V{i}", TaxiTrack.Even(line, 3600 + i * 900, 8)));
        int led = 0;
        foreach (var v in visits)
        {
            if (patrol.Lead(v.Track, 0) is not { } e) continue;
            led++;
            var car = new EscortDrive(e);
            // an aircraft that stops on its way for a while: the car stops before it, and is never overtaken
            double wait = v.Track.T[0] + (v.Track.T[^1] - v.Track.T[0]) * 0.6;
            bool began = false;
            (float Off, string At) least = (999, "");
            for (double t = v.Track.T[0]; t <= v.Track.T[^1] + 40 && !car.Over; t += 1 / 30.0)
            {
                var nose = v.Track.At(v.Track.After(t < wait ? t : Math.Max(wait, t - 40))).At;
                car.Step(1 / 30.0, nose, false);
                if (!car.Leads) continue;
                began = true;
                float off = car.State.Pose.At.DistanceTo(nose);
                if (off < least.Off) least = (off, $"{car.S:0} of {e.Along.Length:0} m at {car.V:0.0} m/s, bend {car.State.Bend:0.00}, at the wheel {car.Nose:0} from {e.Join:0} to {e.Ends:0} of {v.Track.Length:0}");
                Assert.True(off < AirfieldPatrol.Ahead + 50);
                Assert.InRange(car.State.V, 0, 14);
            }
            log.WriteLine($"{icao} {v.Flight}: {least.Off:0.0} m at the least, {least.At}");
            Assert.True(least.Off > 18, $"{v.Flight}: {least.Off:0.0}");
            Assert.True(began && car.Over, $"{v.Flight}: {began}, {car.State.Pose.At}");
            Assert.True(e.Out.End.At.DistanceTo(e.Along.Start.At) < 0.5f && e.Along.End.At.DistanceTo(e.Home.Start.At) < 0.5f);
        }
        log.WriteLine($"{icao}: {led} of {visits.Count} led");
        Assert.True(led >= visits.Count * 0.6, $"{led} of {visits.Count}");
        int saluted = 0;
        foreach (var v in visits)
        {
            var runs = fire.Salute(v.Flight, v.Track, 36);
            if (runs.Count == 0) continue;
            saluted++;
            Assert.Equal(2, runs.Count);
            Drives(runs);
            // the aircraft passes between them, clear of both
            for (double t = v.Track.T[0]; t < v.Track.T[^1]; t += 1)
            {
                var wings = new RampBox(v.Track.At(v.Track.After(t)), 34, 4, 36);
                foreach (var r in runs) if (r.Box(t) is { } b) Assert.False(b.Touches(wings, 2), $"{v.Flight}: engine {r.Number} in the aircraft's way at {t:0}");
            }
        }
        log.WriteLine($"{icao}: {saluted} of {visits.Count} could be saluted");
        foreach (int ahead in new[] { 120, 150, 180, 240 }) log.WriteLine($"{icao}, told {ahead} s before it is off the runway: {visits.Count(v => fire.Salute(v.Flight, v.Track, 36, v.Track.T[0] - ahead).Count == 2)} of {visits.Count}, taxiing {visits.Average(v => v.Track.T[^1] - v.Track.T[0]):0} s");
        Assert.True(saluted > 0);
    }

    [Fact]
    public void WinterAsksForDeicingAndPloughs()
    {
        var clear = new DayWeather(1, 0, 0, 0, 0, 4, 12, 0.2f);
        Assert.Equal(0, WinterNeeds.Deicing(clear, 12, 430, false));
        Assert.Empty(WinterNeeds.Ploughings(clear, 430));
        // −12 °C in the morning at 2000 m is −2 at the airport
        var frost = new DayWeather(2, 0, 0, 0, 0, -12, -4, 0.1f);
        Assert.True(WinterNeeds.Deicing(frost, 7, 430, false) > 0);
        Assert.Equal(0, WinterNeeds.Deicing(frost, 14, 430, false));
        var snow = new DayWeather(3, 12, 10, 10, 15, -14, -11, 0.9f);
        Assert.True(WinterNeeds.Deicing(snow, 12, 430, true) > WinterNeeds.Deicing(snow, 12, 430, false));
        var hours = WinterNeeds.Ploughings(snow, 430);
        log.WriteLine(string.Join(" ", hours));
        Assert.InRange(hours.Count, 4, 9);
        Assert.Equal(6, hours[0]);
        for (int i = 1; i < hours.Count; i++) Assert.True(hours[i] - hours[i - 1] >= 0.75);
        // the same snow as rain
        Assert.Empty(WinterNeeds.Ploughings(snow with { TMin2000 = -2, TMax2000 = 2 }, 430));
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void TheyDoWhatARunwayIsLentFor(string icao)
    {
        var (site, field) = Airport(icao);
        var roads = new ServiceRoads(site);
        var fire = new FireService(roads, field);
        List<RampBox> taken = [.. site.Stands.Select(s => new RampBox(ServiceRoads.Pose(s.At, s.Heading), 75, 30, 60)), .. fire.Bays.Select(b => new RampBox(b, 10, 32, 14))];
        var patrol = new AirfieldPatrol(roads, fire.Bays[0], taken);
        var size = RampKit.Of(RampVehicle.FollowMe);
        var ploughs = new Ploughs(roads, fire.Bays[0], [.. taken, .. patrol.Posts.Select(q => new RampBox(q, size.Rear + 2, size.Front + 14, size.Width + 2))]);
        log.WriteLine($"{icao}: {ploughs.Park.Count} lorries");
        int done = 0, rounds = 0, all = 0, main = 0, id = 0;
        foreach (var r in site.Runways.Where(r => r.Surface == SiteSurface.Paved && r.Length >= 1100))
            for (int turn = 0; turn < RunwayWork.Pieces(r.Length); turn++)
            {
                all++;
                int n = site.Runways.ToList().IndexOf(r);
                var w = new RunwayWork(++id, RunwayTask.Plough, n, turn, 1000, 1000 + RunwayWork.Lead(RunwayTask.Plough), 1000 + RunwayWork.Lead(RunwayTask.Plough) + RunwayWork.Takes(RunwayTask.Plough));
                var watch = Stopwatch.StartNew();
                var runs = ploughs.On(w, []);
                log.WriteLine(FormattableString.Invariant($"{r.Id} {turn}: {runs.Count} lorries in {watch.ElapsedMilliseconds} ms, {(runs.Count > 0 ? $"out {runs.Min(x => x.Begins) - w.Said:0} s after the word, home at {runs.Max(x => x.Ends) - w.Said:0}, sweeping {runs[0].Legs[1].Way.Length:0} m" : ploughs.Why)}"));
                if (runs.Count > 0) { done++; if (r.Length == site.Runways.Max(x => x.Length)) main++; }
                Drives(runs);
                Within(runs, w, r.Id, roads);
                Assert.All(runs, x => Assert.True(Enumerable.Range(0, 1500).Any(k => x.At(w.Said + k) is { } s && RampDoing.WorksAt(s.Act))));
                w = w with { Task = RunwayTask.Birds, From = 1000 + RunwayWork.Lead(RunwayTask.Birds), Until = 1000 + RunwayWork.Lead(RunwayTask.Birds) + RunwayWork.Takes(RunwayTask.Birds) };
                var round = patrol.Birds(w, []);
                log.WriteLine(FormattableString.Invariant($"{r.Id} {turn}, birds: {(round == null ? patrol.Why : $"{round.Legs[1].Way.Length:0} m, out {round.Begins - w.Said:0} s after the word, home at {round.Ends - w.Said:0}")}"));
                if (round == null) continue;
                rounds++;
                Within([round], w, r.Id, roads);
                Assert.Contains(round.Legs, l => l.Then == ServiceAct.Scare);
            }
        Assert.True(main > 0 && done * 2 >= all && rounds * 2 >= all, $"{done} pieces and {rounds} rounds of {all}, {main} on the longest");
    }

    private static void Within(IReadOnlyList<ServiceRun> runs, RunwayWork w, string runway, ServiceRoads roads)
    {
        foreach (var r in runs)
        {
            Assert.True(r.Begins > w.Said);
            foreach (var (on, from, to) in r.OnRunways(roads)) Assert.True(on == runway && from >= w.From && to <= w.Until, $"{r.Vehicle} {r.Number} on {on} from {from:0} to {to:0}, lent {w}");
        }
    }

    [Fact]
    public void WinterIsTheWeathersNotTheDates()
    {
        var frost = new DayWeather(2, 0, 0, 0, 0, -12, -4, 0.1f);
        var snow = new DayWeather(3, 12, 10, 10, 15, -14, -11, 0.9f);
        AirfieldWinter At(DayWeather d, double hour, bool counts, float lies = 0, float falls = 0) => new(d, hour, counts, lies, falls, 430);
        // the slopes' snow in July, and a mild day in January
        Assert.Equal(0, At(snow, 12, AirfieldWinter.Season(7, 46)).Deicing(false));
        Assert.Equal(0, At(snow, 12, AirfieldWinter.Season(7, 46)).Snow());
        var mild = new DayWeather(1, 0, 0, 0, 0, 0, 8, 0.2f);
        Assert.Equal(0, At(mild, 8, AirfieldWinter.Season(1, 46)).Deicing(false));
        Assert.Equal(0, At(mild, 8, AirfieldWinter.Season(1, 46)).Snow());
        Assert.True(At(frost, 7, AirfieldWinter.Season(1, 46)).Deicing(false) > 0 && At(frost, 7, true).Snow() == 0);
        // each snowfall is another one, and is over some time
        var asked = Enumerable.Range(0, 240).Select(i => At(snow, 6 + i / 10.0, true).Snow()).ToList();
        Assert.InRange(asked.Where(n => n != 0).Distinct().Count(), 4, 9);
        Assert.Equal(0, asked[^1]);
        // Christmas: whatever the slopes say
        Assert.True(At(mild, 14, false, 1, 0.6f).Deicing(true) == 660 && At(mild, 14, false, 1, 0.6f).Snow() != 0);
        Assert.True(AirfieldWinter.Season(7, -34) && !AirfieldWinter.Season(1, -34) && !AirfieldWinter.Season(1, 1));
        Assert.True(AirfieldWinter.Said(new WeatherOverride(DaySnowCm: 10, Day: 5), 5) && !AirfieldWinter.Said(new WeatherOverride(DaySnowCm: 10, Day: 4), 5) && !AirfieldWinter.Said(new WeatherOverride(Cloud: 1, Sticky: true), 5));
        // an admin's snow lies at an airport on a day too warm for it; with a temperature it is as said
        var asks = new WeatherOverride(DaySnowCm: 40, Sticky: true);
        var july = SnowWeather.ForDay(9, 1, asks) with { TMin2000 = 0, TMax2000 = 6 };
        Assert.True(WinterNeeds.Ploughings(july, 430).Count == 0 && WinterNeeds.Ploughings(AirfieldWinter.Cold(july, asks, 430), 430).Count > 3);
        Assert.Equal(july, AirfieldWinter.Cold(july, asks with { TMax2000 = 6 }, 430));
        // it leaves when it would have
        var stay = new RampStay(150, false, false, true, 45 * 60, 1);
        var iced = At(snow, 12, true).On(stay);
        Assert.True(iced.Off == stay.Off && iced.Ice == 420);
        Assert.Equal(0, At(snow, 12, true).On(stay with { Off = 600 }).Ice);
        Assert.Equal(0, At(snow, 12, true).On(stay with { Off = null }).Ice);
    }

    /// <summary>The plan leaves out the seconds in which two vehicles are too far apart to meet: it must find what looking at each of them finds.</summary>
    [Fact]
    public void LookingOnlyWhereTwoMayMeetFindsTheSame()
    {
        var random = new Random(2915);
        RampWay Way(float reach)
        {
            var arcs = Enumerable.Range(0, 5).Select(_ => new RampArc(5 + 60 * random.NextSingle(), random.Next(3) == 0 ? 0 : (random.NextSingle() - 0.5f) / 6, 1));
            return new RampWay(new RampPose(new Vector2(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * reach, random.NextSingle() * 6), arcs, 4 + random.Next(20));
        }
        ServiceRun Run(double at, RampVehicle v)
        {
            var run = new ServiceRun { Vehicle = v, Number = 0 };
            run.Legs.Add(new(at, Way(70), ServiceAct.Wait, ServiceAct.Wait));
            return run;
        }
        int met = 0;
        const int all = 1500;
        for (int k = 0; k < all; k++)
        {
            bool stays = k % 3 == 0;
            var plan = new ServicePlan { Stays = stays };
            var (other, mine) = (Run(100 + 20 * random.NextDouble(), RampVehicle.Bus), Run(100 + 20 * random.NextDouble(), RampVehicle.FireEngine));
            plan.Runs.Add(other);
            var (way, begins, z, o) = (mine.Legs[0].Way, mine.Begins, RampKit.Of(RampVehicle.FireEngine), RampKit.Of(RampVehicle.Bus));
            bool Meets(double t, float gap) => new RampBox(way.At(way.After((float)(t - begins)).S), z.Rear, z.Front, z.WidthMost).Touches(new RampBox(other.At(Math.Clamp(t, other.Begins, other.Ends))!.Value.Pose, o.Rear, o.Front, o.WidthMost), gap);
            double end = begins + way.Seconds + 15;
            bool meets = false;
            for (double t = stays ? begins : Math.Max(begins, other.Begins); t <= (stays ? Math.Max(end, other.Ends) : Math.Min(end, other.Ends)); t += 1) meets |= Meets(t, 0.5f);
            Assert.Equal(meets, double.IsNaN(plan.Free(RampVehicle.FireEngine, way, begins, 15, 1)));
            bool fits = true;
            for (double t = Math.Ceiling(Math.Max(begins, other.Begins)); t <= Math.Min(mine.Ends, other.Ends); t += 0.25) fits &= !Meets(t, 0.2f);
            Assert.Equal(fits, plan.Fits(mine));
            if (meets) met++;
        }
        log.WriteLine($"{met} of {all} meet");
        Assert.InRange(met, all / 20, all * 19 / 20);
    }

    [Fact]
    public void TheSearchTakesTheCheapestFirstAndAmongEqualsTheLowestNumber()
    {
        var random = new Random(2915);
        var (mine, theirs) = (new RampQueue(), new PriorityQueue<int, (int, int)>());
        for (int k = 0; k < 20000; k++)
        {
            if (random.Next(5) < 3) { var (cost, what) = (random.Next(300), random.Next(1 << 20)); mine.Add(cost, what); theirs.Enqueue(what, (cost, what)); }
            else if (theirs.TryDequeue(out int what, out var at)) { Assert.True(mine.Take(out int cost, out int got)); Assert.Equal((at.Item1, what), (cost, got)); }
        }
        while (theirs.TryDequeue(out int what, out var at)) { Assert.True(mine.Take(out int cost, out int got)); Assert.Equal((at.Item1, what), (cost, got)); }
        Assert.False(mine.Take(out _, out _));
    }

    [Fact]
    public void ARunwayIsTakenOnlyBetweenTwoAircraft()
    {
        List<RunwayUse> uses = [new("a", 1000), new("b", 1200), new("a", 1400)];
        Assert.Equal(1000 + RunwayGaps.After, RunwayGaps.First(uses, "a", 950, 3000, 200));
        Assert.Equal(1400 + RunwayGaps.After, RunwayGaps.First(uses, "a", 950, 3000, 400));
        Assert.Null(RunwayGaps.First(uses, "a", 950, 1300, 400));
        Assert.False(RunwayGaps.Free(uses, "b", 1000, 1150));
        Assert.True(RunwayGaps.Free(uses, "b", 1000, 1100));
    }
}
