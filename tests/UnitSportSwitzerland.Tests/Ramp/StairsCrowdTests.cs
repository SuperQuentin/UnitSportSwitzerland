using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.People;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>The passengers of the stands with stairs (#3102): who walks, who goes by bus, and when they are where.</summary>
public class StairsCrowdTests(ITestOutputHelper log)
{
    private static readonly StairsWay Up = new(new Vector3(0, 0, 5.1f), new Vector3(0, 0, 4.7f), new Vector3(0, 3.4f, -2), new Vector3(0, 3.4f, -4), new Vector3(0, 3.36f, -5.15f));

    /// <summary>By the site alone: a bridge, a bus, or on foot, out of a door on the apron's own ground or down the stairs of a gate over it.</summary>
    [Theory]
    [InlineData("LSZH", 1, 35)]
    [InlineData("LSZH ground", 1, 35)]
    [InlineData("LSGG ground", 12, 0)]
    [InlineData("CYXU", 2, 0)]   // (its stands 1 and 2 are too far from their door)
    public void EveryGateHasItsWay(string code, int foot, int bus)
    {
        var site = code.EndsWith(" ground", StringComparison.Ordinal) ? PlannedTerminals.Airport(code[..4]).Site : RampTests.Site(code);
        var all = new List<GateWay>();
        var shut = new List<string>();
        foreach (var place in TerminalPlace.Of(site))
        {
            if (TerminalPlanner.Plan(place.Input, out _) is not { } plan) continue;
            var bridges = BridgeRule.Of(place, plan);
            var bridged = bridges.Select(b => b.Door).ToHashSet();
            var stairs = BridgeRule.Stairs(place, plan, bridges);
            log.WriteLine($"{code} {place.Terminal.Name}: {plan.Gates.Count} gates, {bridges.Count} bridges, {stairs.Count} stairs");
            foreach (var s in stairs) log.WriteLine($"{code} {place.Terminal.Name} gate {plan.Gates[s.Gate].Ref}: stairs {s.DoorY:0.0} to {s.RotundaY:0.0}, turn {s.Turn}, {s.Off:0.0} m off the wall");
            foreach (var (stand, way) in ApronWays.Of(place, plan, bridged, stairs))
            {
                var gate = plan.Gates.Find(g => g.Stand == stand)!;
                if (way.Way != ApronWay.Bridge) log.WriteLine($"{code} {gate.Ref} to {stand}: {way.Way}, {way.Walk / 1000} s, later {way.Later / 1000} s");
                if (way.Way != ApronWay.Bridge) Assert.DoesNotContain(gate.Door, bridged);
                if (way.Way == ApronWay.Foot) Assert.True(way.Walk < BridgeCrowd.Longest && (ApronWays.OnApron(plan, gate.Door) || stairs.Exists(s => s.Door == gate.Door)));
                else if (!bridged.Contains(gate.Door) && plan.Doors[gate.Door] is var d)
                    log.WriteLine($"{code} {gate.Ref} to {stand}: shut, floor {plan.Levels[d.Level].Y:0.0}, ground {ApronWays.Ground(plan, gate.Door):0.0}");
                // nobody is left behind a shut door for want of a bridge
                if (way.Way == ApronWay.Bridge && !bridged.Contains(gate.Door) && gate.Contact && code.StartsWith("LS", StringComparison.Ordinal)) shut.Add($"{place.Terminal.Name} {gate.Ref}");
                all.Add(way);
            }
        }
        Assert.True(shut.Count == 0, string.Join(", ", shut));
        Assert.True(all.Count(w => w.Way == ApronWay.Foot) >= foot, $"{all.Count(w => w.Way == ApronWay.Foot)} on foot");
        Assert.True(all.Count(w => w.Way == ApronWay.Bus) >= bus, $"{all.Count(w => w.Way == ApronWay.Bus)} by bus");
    }

    /// <summary>The test airport with one floor and no bridge, as <c>--airportfoot</c> has it: every gate's door is on the apron.</summary>
    [Fact]
    public void AtTheTestAirportWithoutBridgesOneWalks()
    {
        var site = UnitSport.Terrain.Fixture.FixtureAirport.Site(UnitSport.Terrain.Fixture.CoursePlace.Flat(2600000, 1200000));
        site.JetBridges.Clear();
        foreach (var t in site.Terminals) t.Levels = 1;
        var ways = TerminalPlace.Of(site).SelectMany(p => TerminalPlanner.Plan(p.Input, out _) is { } plan ? ApronWays.Of(p, plan, new HashSet<int>()) : []).ToDictionary();
        foreach (var (stand, way) in ways) log.WriteLine($"{stand}: {way}");
        Assert.True(ways.Count(w => w.Value.Way == ApronWay.Foot) >= 4);
    }

    /// <summary>Round the aircraft and what stands at it, also from a door far off its squares.</summary>
    [Fact]
    public void TheWayGoesRoundTheAircraft()
    {
        var turn = RampTests.AtStairs("A320");
        var walker = new RampWalker(turn);
        var nose = turn.Layout.Body.Shape.NoseZ;
        var foot = new Vector2(-9, nose - 6);
        foreach (var door in new[] { new Vector2(20, nose + 60), new Vector2(-15, nose + 45), new Vector2(3, nose + 20) })
        {
            var way = walker.From(door, foot, 600);
            Assert.True(way[^1].DistanceTo(foot) < 0.01f && way.Count < 25);
            var at = door;
            float gone = 0;
            foreach (var next in way) { gone += at.DistanceTo(next); at = next; }
            Assert.InRange(gone, door.DistanceTo(foot) - 0.1f, door.DistanceTo(foot) * 1.6f);
        }
    }

    [Fact]
    public void TheStairsAreClimbedAtOnePace()
    {
        Assert.Equal(Up.Foot, Up.Along(0).At);
        Assert.Equal(Up.Points[^1], Up.Along(Up.Length).At);
        float high = -1;
        for (float s = 0; s <= Up.Length; s += 0.25f)
        {
            var (at, ahead) = Up.Along(s);
            Assert.True(at.Y >= high - 0.05f && MathF.Abs(ahead.Length() - 1) < 0.01f);
            Assert.Equal(s, 5.1f - at.Z, 2);
            high = at.Y;
        }
        // on foot from a gate they take as long on them
        var level = new BridgeCrowd([new(0, 0, 40), new(0, 0, 5.1f)]);
        var stairs = new BridgeCrowd([new(0, 0, 40), .. Up.Points]);
        Assert.InRange(stairs.Takes - level.Takes, 6.7f / StairsWay.Speed * 1000, Up.Seconds * 1000 + 100);
        Assert.InRange(BusSeats.Way, Up.Seconds + 10, 90);
    }

    /// <summary>The seats empty as the buses fill and fill as they empty: nobody is in the bus and in their seat too, and all have come and gone.</summary>
    [Fact]
    public void TheCabinGoesWithItsBuses()
    {
        int seen = 0;
        foreach (var g in BusTripTests.Day.Buses.Trips.GroupBy(t => t.Visit))
        {
            var buses = new FlightBuses(g);
            int all = g.Sum(t => t.People);
            Assert.Null(BusSeats.Of(null, 100));
            var sit = BusSeats.Of(buses, all)!;
            Assert.Equal(sit.Order(), sit);
            for (double t = buses.Trips[0].Run.Begins; t < buses.Trips[^1].Run.Ends; t += 7)
            {
                int aboard = g.Sum(b => b.Aboard(t)), seated = g.Key.Arrives ? sit.Count(s => s > t) : sit.Count(s => s <= t);
                Assert.True(aboard + seated <= all + g.Count(), $"{g.Key.Flight} at {t - g.Key.At:0}: {aboard} in buses, {seated} seated of {all}");
            }
            Assert.True(g.Key.Arrives ? sit[^1] < buses.Trips[^1].In.To : sit[^1] < g.Key.At, $"{g.Key.Flight}: the last at {sit[^1] - g.Key.At:0}");
            Assert.All(BusSeats.Of(buses, 20, _ => 100)!.Zip(BusSeats.Of(buses, 20)!), p => Assert.Equal(100, p.First - p.Second, 6));
            seen++;
        }
        Assert.True(seen >= 8, $"{seen} flights");
    }

    /// <summary>The hall has the first of a landed flight by bus inside about when its first bus lets them out.</summary>
    [Fact]
    public void TheHallWaitsForTheBus()
    {
        var first = BusTripTests.Day.Buses.Trips.Where(t => t.Visit.Arrives).GroupBy(t => t.Visit).Select(g => g.Min(t => t.Out.From) - g.Key.At).Order().ToList();
        log.WriteLine($"the first bus lets them out {first[0]:0} to {first[^1]:0} s after on blocks, half of them by {first[first.Count / 2]:0}");
        double later = new GateWay(ApronWay.Bus, CabinTimes.Walk).Later / 1000.0 + 180;
        Assert.InRange(later, first[0] - 60, first[^1]);
    }

    /// <summary>The buses out let nobody onto the stairs before those who came are down them.</summary>
    [Fact]
    public void TheBusesOutWaitForTheBusesIn()
    {
        int turns = 0;
        var meet = new List<string>();
        foreach (var stand in BusTripTests.Day.Buses.Trips.GroupBy(t => t.Visit.Stand))
            foreach (var a in stand.Where(t => t.Visit.Arrives))
                foreach (var b in stand.Where(t => !t.Visit.Arrives && t.Out.From > a.In.From && t.Out.From < a.In.From + 7200))
                {
                    turns++;
                    if (b.Out.From < a.In.To) meet.Add($"{stand.Key}: {a.Visit.Flight} until {a.In.To:0}, {b.Visit.Flight} from {b.Out.From:0}");
                }
        log.WriteLine($"{turns} turns, {meet.Count} meet: {string.Join("; ", meet.Take(8))}");
        Assert.Empty(meet);
    }
}
