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

/// <summary>The buses at the terminals' own doors, and what a passenger finds there (#3010).</summary>
public class BusTripTests(ITestOutputHelper log)
{
    private static readonly RampSize Bus = RampKit.Of(RampVehicle.Bus);
    internal sealed record AirportDay(AirportSite Site, List<BusDoor> Doors, ApronBuses Buses, List<BusVisit> Visits, ServicePlan Plan);

    private static readonly Lazy<AirportDay> Zurich = new(() =>
    {
        var site = RampTests.Site("LSZH");
        var doors = BusDoors.Of(site);
        var buses = new ApronBuses(new ServiceRoads(site), doors);
        // a stand of every door, the first in, the next out
        var visits = new List<BusVisit>();
        foreach (var d in doors)
            foreach (string id in d.Stands.Take(2))
                if (site.Stands.First(s => s.Id == id) is var s && buses.NeedsBus(s))
                    visits.Add(new($"F{visits.Count:00}", id, RampYard.Largest(s.Size), 170, 3600 + visits.Count * 900, visits.Count % 2 == 0));
        return new(site, doors, buses, visits, buses.Plan(visits));
    });

    private static BusDoor DoorOf(AirportDay d, BusTrip t) => d.Doors.First(o => o.Stands.Contains(t.Visit.Stand));
    internal static AirportDay Day => Zurich.Value;
    private static RampPose Terminal(BusTrip t) => t.Visit.Arrives ? t.To : t.From;
    private static int Side(BusTrip t) => t.Visit.Arrives ? t.Second : t.First;
    private static float Off(BusDoor door, RampPose bus) => bus.Move((Bus.Front - Bus.Rear) / 2).At.DistanceTo(ServiceRoads.Pose(door.At, 0).At);

    [Fact]
    public void TheyStopBeforeTheDoorsOfTheBuilding()
    {
        var d = Zurich.Value;
        foreach (var t in d.Buses.Trips) log.WriteLine($"{t.Visit.Flight} {t.Visit.Stand} {(t.Visit.Arrives ? "in" : "out")}: door {DoorOf(d, t).Name} to its bus {Off(DoorOf(d, t), Terminal(t)):0} m, {t.With.Way.Seconds:0} s, {t.People} people");
        log.WriteLine($"park: {string.Join(" ", d.Buses.Park.Select(k => k.At))}");
        foreach (var k in d.Buses.Kerbs) log.WriteLine($"stop at {k.Pose.At} for {string.Join(" ", k.Gates)}");
        foreach (string l in d.Buses.Left) log.WriteLine(l);
        foreach (var door in d.Doors) log.WriteLine($"{door.Name}: nearest stop {d.Buses.Kerbs.Min(k => Off(door, k.Pose)):0} m");
        Assert.NotEmpty(d.Buses.Trips);
        Assert.Equal(d.Plan.Runs, d.Buses.Trips.Select(t => t.Run));
        // before the door, or for one that the buildings round it wall in a short walk along them; a few have no apron anywhere near
        int near = d.Doors.Count(o => d.Buses.Kerbs.Min(k => Off(o, k.Pose)) < 25), about = d.Doors.Count(o => d.Buses.Kerbs.Min(k => Off(o, k.Pose)) < 130);
        Assert.True(near >= 6 && about * 3 >= d.Doors.Count * 2, $"{near} of {d.Doors.Count} doors have a stop before them, {about} not far off");
        foreach (var t in d.Buses.Trips)
            if (d.Buses.Kerbs.Min(k => Off(DoorOf(d, t), k.Pose)) < 5) Assert.True(Off(DoorOf(d, t), Terminal(t)) < 60, $"{t.Visit.Flight} is {Off(DoorOf(d, t), Terminal(t)):0} m from {DoorOf(d, t).Name}");
    }

    [Fact]
    public void ItsDoorsOpenTowardTheWallAndTheAircraft()
    {
        var d = Zurich.Value;
        foreach (var t in d.Buses.Trips)
        {
            var at = Terminal(t).Move((Bus.Front - Bus.Rear) / 2);
            var door = DoorOf(d, t);
            if (Off(door, Terminal(t)) < 15) Assert.True((ServiceRoads.Pose(door.At, 0).At - at.At).Dot(at.Right) * Side(t) > 0, $"{t.Visit.Flight} opens away from {door.Name}");
            var stand = d.Site.Stands.First(s => s.Id == t.Visit.Stand);
            var bus = (t.Visit.Arrives ? t.From : t.To).Move((Bus.Front - Bus.Rear) / 2);
            // beside the aircraft or across: never with its back to it
            var nose = ServiceRoads.Pose(stand.At, stand.Heading).Move(-8);
            Assert.True((nose.At - bus.At).Normalized().Dot(bus.Right) * (t.Visit.Arrives ? t.First : t.Second) > -0.7f, $"{t.Visit.Flight} opens away from the aircraft");
        }
    }

    [Fact]
    public void ItsDoorsAreOpenOnlyWhileItStands()
    {
        foreach (var t in Zurich.Value.Buses.Trips)
        {
            Assert.True(t.In.To - t.In.From > 30 && t.Out.To - t.Out.From > 30, $"{t.Visit.Flight}: {t.In} {t.Out}");
            int most = 0;
            for (double s = t.Run.Begins; s <= t.Run.Ends; s += 0.5)
            {
                var a = t.Run.At(s)!.Value;
                if (a.V > 0) Assert.True(t.Open(s) == 0 && t.Aside(1, s) == 0 && t.Aside(-1, s) == 0, $"{t.Visit.Flight} drives with open doors at {s}");
                most = Math.Max(most, t.Aboard(s));
            }
            Assert.Equal(t.People, most);
            Assert.Equal(0, t.Aboard(t.Home.From));
            Assert.InRange(t.People, 1, ApronBuses.Seats);
        }
        foreach (var g in Zurich.Value.Buses.Trips.GroupBy(t => t.Visit).Where(g => g.Count() == 3)) Assert.Equal(g.Key.People, g.Sum(t => t.People));
    }

    [Fact]
    public void APassengerIsToldOfTheNextAndOfTheLast()
    {
        var its = new FlightBuses(Zurich.Value.Buses.Trips.Where(t => !t.Visit.Arrives).GroupBy(t => t.Visit).First(g => g.Count() > 1));
        var (first, last) = (its.Trips[0], its.Trips[^1]);
        Assert.Equal((BusWord.Comes, first), its.Now(first.In.From - 60));
        Assert.Equal((BusWord.Stands, first), its.Now(first.In.From + 5));
        Assert.Equal((BusWord.Gone, last), its.Now(last.With.From));
        Assert.Equal(BusWord.None, new FlightBuses([]).Now(0).Word);
    }

    [Fact]
    public void TheTestAirportHasABusGate()
    {
        var site = UnitSport.Terrain.Fixture.FixtureAirport.Site(UnitSport.Terrain.Fixture.CoursePlace.Flat(2600000, 1200000));
        var doors = BusDoors.Of(site);
        var buses = new ApronBuses(new ServiceRoads(site), doors);
        foreach (var st in site.Stands) log.WriteLine($"stand {st.Id} {st.Size} at {st.At} bus {buses.NeedsBus(st)}");
        foreach (var d in doors) log.WriteLine($"{d.Name} of {d.Terminal} at {d.At}: {string.Join(" ", d.Stands)}");
        foreach (var k in buses.Kerbs) log.WriteLine($"kerb {k.Pose.At} {string.Join(" ", k.Gates)}");
        log.WriteLine($"{buses.Park.Count} in the park");
        var plan = buses.Plan(site.Stands.Where(buses.NeedsBus).Select((t, i) => new BusVisit($"F{i}", t.Id, RampYard.Largest(t.Size), 100, 9000 + 3000 * i, i % 2 == 1)));
        foreach (var t in buses.Trips) log.WriteLine($"{t.Visit.Flight} {t.Visit.Stand} {t.In} {t.Out} {t.With.Way.Seconds:0} s");
        foreach (string l in buses.Left) log.WriteLine(l);
        Assert.NotEmpty(doors);
        Assert.True(buses.Trips.Count >= 3);
    }

    [Fact]
    public void EachThingIsSaidInItsTime()
    {
        var site = UnitSport.Terrain.Fixture.FixtureAirport.Site(UnitSport.Terrain.Fixture.CoursePlace.Flat(2600000, 1200000));
        var buses = new ApronBuses(new ServiceRoads(site), BusDoors.Of(site));
        var stand = site.Stands.First(buses.NeedsBus);
        buses.Plan([new BusVisit("OUT", stand.Id, RampYard.Largest(stand.Size), 100, 20000, false), new BusVisit("IN", "12", RampYard.Largest(stand.Size), 60, 30000, true)]);
        foreach (string l in buses.Left) log.WriteLine(l);
        var its = new FlightBuses(buses.Trips.Where(t => t.Visit.Flight == "OUT"));
        var back = buses.Trips.First(t => t.Visit.Arrives);
        var (first, last) = (its.Trips[0], its.Trips[^1]);
        Assert.Equal(BusNews.None, BusWords.Leaving(null, 0, null, false));
        Assert.Equal(BusNews.Comes, BusWords.Leaving(its, first.In.From - 90, null, false));
        Assert.Equal(BusNews.Stands, BusWords.Leaving(its, first.In.From + 1, null, false));
        Assert.Equal(BusNews.Gone, BusWords.Leaving(its, last.In.To + 1, null, false));
        // at the aircraft already, or in the bus: nothing of the ones that left
        Assert.Equal(BusNews.None, BusWords.Leaving(its, last.In.To + 1, null, true));
        Assert.Equal(BusNews.Rides, BusWords.Leaving(its, last.In.To + 1, (last, last.With.From + 5), false));
        Assert.Equal(BusNews.There, BusWords.Leaving(its, last.Out.From + 1, (last, last.Out.From + 1), false));
        // a bus that was held up goes by its own clock
        Assert.Equal(BusNews.Rides, BusWords.Leaving(its, last.Out.From + 1, (last, last.Out.From - 20), false));
        Assert.Equal(BusNews.Wrong, BusWords.Leaving(its, back.In.From + 1, (back, back.In.From + 1), false));
        Assert.Equal((BusNews.HomeWaits, BusNews.HomeRides, BusNews.HomeThere, BusNews.Wrong),
            (BusWords.Landed(null, true), BusWords.Landed((back, back.With.From), false), BusWords.Landed((back, back.Out.From), false), BusWords.Landed((first, first.In.From), false)));
        Assert.Equal("The last bus has left. You may still walk: out by gate B1 to stand 11, 320 m from here.", BusWords.Say(BusNews.Gone, "B1", "11", "12A", far: 318));
        Assert.Equal("The next bus to your aircraft stops outside gate B1 in 3 min.", BusWords.Say(BusNews.Comes, "B1", "11", "12A", wait: 170));
        // where the walls leave no room before the door it stops at another
        Assert.Equal("The next bus to your aircraft stops outside gate F65, 45 m from gate C59 in 3 min.", BusWords.Say(BusNews.Comes, "C59", "57", "12A", wait: 170, off: 44, by: "F65"));
        Assert.Equal("Your bus stands outside gate F65, 45 m from gate C59, with its doors open: walk in. Your seat is 12A.", BusWords.Say(BusNews.Stands, "C59", "57", "12A", off: 44, by: "F65"));
        Assert.Equal("Your bus stands 45 m from gate C59, with its doors open: walk in. Your seat is 12A.", BusWords.Say(BusNews.Stands, "C59", "57", "12A", off: 44));
        var (off, by) = BusWords.StopOf(first, BusDoors.Of(site));
        Assert.True(off < BusWords.Outside && by == "B1", $"{off:0} m, {by}");
    }
}
