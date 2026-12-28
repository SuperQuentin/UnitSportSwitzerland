using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>Who drives out onto the airfield (#3006) on three real airports: the day's drives, an aircraft in trouble, a wreck, somebody on a taxiway.</summary>
public class AirCallTests(ITestOutputHelper log)
{
    private static readonly RampSize Engine = RampKit.Of(RampVehicle.FireEngine);
    private static ServiceRoads Roads(string icao, out FireService fire)
    {
        var (site, field) = ServiceTests.Airport(icao);
        var roads = new ServiceRoads(site);
        fire = new FireService(roads, field);
        return roads;
    }

    private static string Told(IEnumerable<ServiceRun> runs) => string.Join("|", runs.Select(r => $"{r.Vehicle} {r.Number} {string.Join(",", r.Legs.Select(l => $"{l.From:R} {l.Way.End}"))}"));

    /// <summary>Clear of every building and every stand's aircraft, all the way from its door on.</summary>
    private static void Clear(ServiceRoads roads, IEnumerable<ServiceRun> runs, string what)
    {
        foreach (var r in runs)
            for (double t = r.Begins + 12; t < r.Ends - 40; t += 1)
                if (r.Box(t) is { } b) Assert.True(roads.Hits(b, RampKit.Of(r.Vehicle).Height, 0) is not { } hit, $"{what}: {r.Vehicle} {r.Number} in {roads.Hits(b, 3, 0)} {t - r.Begins:0} s after it left");
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void TheEnginesDriveOutSomeTimesADayAndNobodyWaitsForThem(string icao)
    {
        var roads = Roads(icao, out var fire);
        var watch = Stopwatch.StartNew();
        var day = fire.Day(1000, 0);
        log.WriteLine($"{icao}: {day.Count} in {watch.ElapsedMilliseconds} ms: {string.Join("; ", day.Select(r => $"{r.For} {r.Number} {r.Begins / 3600:0.00} for {(r.Ends - r.Begins) / 60:0.0} min"))}");
        Assert.True(day.Count >= 5);
        Assert.Contains(day, r => r.For == "drill");
        ServiceTests.Drives(day);
        Clear(roads, day, icao);
        Assert.All(day, r => Assert.Empty(r.OnRunways(roads)));
        var plan = new ServicePlan();
        plan.Runs.AddRange(day);
        ServiceTests.Overlaps(plan, icao);
        int backwards = day.Count(r => r.Legs[1].Way.End.At.DistanceTo(fire.Home(r.Number).At) < 0.5f && MathF.Abs(RampPose.Wrap(r.Legs[1].Way.End.Heading - fire.Home(r.Number).Heading)) < 0.05f);
        log.WriteLine($"{icao}: {backwards} of {day.Count} back in their place as they stood");
        Roads(icao, out var same);
        Assert.Equal(Told(day), Told(same.Day(1000, 0)));
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void TheyWaitForAnAircraftInTroubleBesideItsRunway(string icao)
    {
        var roads = Roads(icao, out var fire);
        var watch = Stopwatch.StartNew();
        int id = 0, places = 0;
        foreach (var r in roads.Site.Runways.Where(r => r.Surface == SiteSurface.Paved && r.Length > 600))
            foreach (var e in new[] { r.A, r.B })
            {
                var c = new AirCall(++id, AirCallKind.Trouble, new Vector2((float)e.At.X, (float)e.At.Y), 5000);
                var open = fire.On(c, []);
                log.WriteLine($"{icao} {e.Designator}: {open.Count} engines there after {(open.Count > 0 ? open.Min(x => x.Legs[0].To) - 5000 : 0):0} s, {watch.ElapsedMilliseconds} ms");
                if (open.Count == 0) continue;
                places++;
                // the engines' own drives later that day do not keep them at home
                foreach (double later in new[] { 5060.0, 5600, 9000, 30000 })
                {
                    List<ServiceRun> day = [.. Enumerable.Range(0, fire.Bays.Count).Select(n => { var d = new ServiceRun { Vehicle = RampVehicle.FireEngine, Number = n, For = "drive" }; d.Legs.Add(open[0].Legs[0] with { From = later }); return d; })];
                    Assert.Equal(open.Select(x => x.Legs[0].From), fire.On(c, day).Select(x => x.Legs[0].From));
                }
                ServiceTests.Drives(open);
                Clear(roads, open, $"{icao} {e.Designator}");
                var over = fire.On(c with { Over = 5700 }, []);
                // the same way out, whenever it is over
                Assert.Equal(open.Select(x => x.Legs[0].From), over.Select(x => x.Legs[0].From));
                Assert.All(over, x => Assert.InRange(x.Legs[1].From, 5710, 5860));
                var plan = new ServicePlan();
                plan.Runs.AddRange(over);
                ServiceTests.Overlaps(plan, icao);
            }
        Assert.True(places >= 1);
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void TheyPutOutAWreckWhereverItIsOnTheField(string icao)
    {
        var roads = Roads(icao, out var fire);
        var g = roads.Site.Taxi;
        var random = new Random(3006);
        var wrecks = Enumerable.Range(0, 8).Select(_ => g.Nodes[random.Next(g.Nodes.Count)].At).Select(p => new Vector2((float)p.X, (float)p.Y)).ToList();
        wrecks.Add(new Vector2((float)(roads.Site.Runways[0].A.At.X + roads.Site.Runways[0].B.At.X) / 2, (float)(roads.Site.Runways[0].A.At.Y + roads.Site.Runways[0].B.At.Y) / 2));
        int came = 0;
        foreach (var at in wrecks)
        {
            var watch = Stopwatch.StartNew();
            var runs = fire.On(new AirCall(7, AirCallKind.Crash, at, 100, 190), []);
            log.WriteLine($"{icao} {at}: {runs.Count} engines, there after {(runs.Count > 0 ? runs.Min(x => x.Legs[0].To) - 100 : 0):0} s, {watch.ElapsedMilliseconds} ms");
            if (runs.Count == 0) continue;
            came++;
            ServiceTests.Drives(runs);
            foreach (var r in runs)
            {
                var stands = r.Legs[0].Way.End;
                Assert.InRange(stands.Move(Engine.Front).At.DistanceTo(at), 16, 25);
                Assert.True((at - stands.At).Normalized().Dot(stands.Ahead) > 0.99f);
            }
        }
        Assert.True(came >= wrecks.Count * 0.7, $"{came} of {wrecks.Count}");
    }

    [Theory, InlineData("LSGG"), InlineData("LSZH"), InlineData("CYXU")]
    public void ACarAsksWhoStandsOnATaxiwayToLeaveAndGoes(string icao)
    {
        var roads = Roads(icao, out var fire);
        var patrol = new AirfieldPatrol(roads, fire.Bays[0], [.. fire.Bays.Select(b => new RampBox(b, 20, 40, 8))]);
        var g = roads.Site.Taxi;
        var random = new Random(1);
        int came = 0;
        const int all = 12;
        for (int k = 0; k < all; k++)
        {
            var e = g.Edges[random.Next(g.Edges.Count)];
            var p = (g.Nodes[e.A].At + g.Nodes[e.B].At) * 0.5;
            var c = new AirCall(k, AirCallKind.Blocked, new Vector2((float)p.X, (float)p.Y), 1000);
            var watch = Stopwatch.StartNew();
            var open = patrol.On(c, []);
            log.WriteLine($"{icao} {c.At}: {(open == null ? "nobody" : $"there after {open.Legs[0].To - 1000:0} s, gone after {open.Legs[1].From - 1000:0}")}, {watch.ElapsedMilliseconds} ms");
            if (open == null) continue;
            came++;
            ServiceTests.Drives([open]);
            Assert.True(open.Legs[0].Way.End.At.DistanceTo(c.At) is > 7 and < 19);
            Assert.False(open.Box(open.Legs[0].To)!.Value.Has(c.At));
            Assert.Equal(4, AirfieldPatrol.Says(c, open, false).Count);
            // who leaves after the first word is thanked, and it goes at once
            var left = c with { Over = open.Legs[0].To + 9 };
            var run = patrol.On(left, [])!;
            Assert.Equal(open.Legs[0].From, run.Legs[0].From);
            Assert.Equal(left.Over + 5, run.Legs[1].From, 3);
            var says = AirfieldPatrol.Says(left, run, false);
            Assert.Equal(2, says.Count);
            Assert.True(says[1].At < run.Legs[1].From);
            // who left before it came hears nothing
            Assert.Empty(AirfieldPatrol.Says(c with { Over = 1010 }, patrol.On(c with { Over = 1010 }, [])!, false));
        }
        Assert.True(came >= all * 0.7, $"{came} of {all}");
    }

    [Fact]
    public void AWayIsReadAsItWasWritten()
    {
        var c = new TaxiCall(513, true, 35.8f, [new(0, 0), new(100.25f, -20), new(-3000, 4000.5f)], 1.8e9, 240);
        var d = TaxiCall.Read(c.Write())!;
        Assert.Equal(c.Line, d.Line);
        Assert.Equal((c.Craft, c.Salute, c.Span, c.From, c.Takes), (d.Craft, d.Salute, d.Span, d.From, d.Takes));
        Assert.Null(TaxiCall.Read([1, 2, 3]));
        Assert.Null(TaxiCall.Read((c with { Takes = 0 }).Write()));
    }
}
