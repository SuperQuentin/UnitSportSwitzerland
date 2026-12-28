using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format.Airports;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests.Ramp;

/// <summary>The turnaround joined to the traffic (#2818): the same plan on every peer, vehicles that give way, the tug that goes with the push and home.</summary>
public class RampLiveTests(ITestOutputHelper log)
{
    private static readonly AircraftType A320 = AircraftTypes.For("A320")!;

    private static AircraftSample At(double t, float x, float v = 0) => new(t, x, 5, 0, v, 0, 0, 1, 0, 0, TrafficLook.None, 0, 0);

    [Fact]
    public void ATrackSaysSinceWhenAnAircraftStands()
    {
        var track = new AircraftTrack();
        track.Add(At(100, 40, 2));
        Assert.Null(track.StoodSince(100));
        track.Add(At(110, 50));
        track.Add(At(130, 50) with { Look = TrafficLook.DoorsOpen });
        Assert.Equal(110, track.StoodSince(140));
        // the one from before it, late on the way
        track.Add(At(108, 50));
        Assert.Equal(108, track.StoodSince(140));
        track.Add(At(200, 50.4f, -1));
        track.Add(At(201, 49, -1.2f));
        track.Add(At(199, 50));
        Assert.Equal(108, track.StoodSince(199.5));
        Assert.Null(track.StoodSince(200.5));
        Assert.Equal(200, track.Left);
        // where it was pushed to
        track.Add(At(260, 10));
        Assert.Equal(260, track.StoodSince(261));
        Assert.Equal(double.PositiveInfinity, track.Left);
    }

    [Fact]
    public void APacketHoldsOnlyTimesItCanSay()
    {
        var samples = new List<(ushort, AircraftSample)> { (1, At(5000, 1)), (2, At(200, 2)), (3, At(900, 3)), (4, At(1300, 4)), (5, At(1301, 5)) };
        var got = new List<(ushort, AircraftSample)>();
        var all = new List<(ushort Number, AircraftSample S)>();
        for (int i = 0, n; i < samples.Count; i += n)
        {
            n = AircraftWire.Together(samples, i);
            Assert.True(AircraftWire.Read(AircraftWire.Write(0, 1, samples, i, n), out _, out _, got));
            all.AddRange(got);
        }
        Assert.Equal(samples.Select(s => (s.Item1, s.Item2.T)), all.Select(s => (s.Number, s.S.T)));
    }

    [Fact]
    public void AStayIsPlannedFromTheFlights()
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(typeof(RampLiveTests).Assembly));
        var day = new DateTime(2027, 7, 15, 9, 0, 0, DateTimeKind.Utc);
        var book = library.Book("LSGG", new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(day), []))!;
        var flights = book.Between(day.AddHours(-12), day.AddHours(24));
        int turns = 0;
        foreach (var f in book.Between(day, day.AddHours(3)).Where(f => f.Arrives && !f.Cancelled && f.Turn != null))
        {
            double blocks = RampVisit.Seconds(f.Blocks);
            var (arrives, leaves) = RampVisit.Of(flights, f.Callsign, blocks);
            Assert.Equal(f, arrives);
            if (leaves == null) continue;
            turns++;
            var type = AircraftTypes.For(f.Aircraft);
            var due = RampVisit.Of(arrives, leaves, type, null)!.Value;
            // a few seconds late: the same turnaround, so that who planned it before it came has what one has who came after
            Assert.Equal(due.Stay, RampVisit.Of(arrives, leaves, type, blocks + 9)!.Value.Stay);
            var late = RampVisit.Of(arrives, leaves, type, blocks + 300)!.Value;
            Assert.Equal(blocks + 300, late.Zero);
            Assert.True(late.Stay.Off < due.Stay.Off || due.Stay.Off <= 15 * 60);
            // by the departure's callsign it is the same two
            Assert.Equal(leaves, RampVisit.Of(flights, leaves.Callsign, RampVisit.Seconds(leaves.Blocks)).Out);
        }
        Assert.True(turns > 5, $"{turns}");
        var alone = RampVisit.Of(null, flights.First(f => !f.Arrives), A320, 0)!.Value;
        Assert.False(alone.Stay.In);
    }

    [Fact]
    public void AVehicleWaitsAndCatchesUp()
    {
        var pace = new RampPace();
        double t = 100, at = 0;
        for (int i = 0; i < 20 * 20; i++) at = pace.Step(t += 0.05, 0.05, true, true);
        Assert.InRange(pace.Lag, 18, 20);
        double stood = at;
        for (int i = 0; i < 20 * 10; i++) at = pace.Step(t += 0.05, 0.05, true, false);
        Assert.InRange(at - stood, 10, 12.5);
        for (int i = 0; i < 20 * 10; i++) at = pace.Step(t += 0.05, 0.05, false, false);
        Assert.Equal(0, pace.Lag);
        Assert.Equal(t, at, 6);
        // nobody holds it for ever
        for (int i = 0; i < 20 * 200; i++) at = pace.Step(t += 0.05, 0.05, true, true);
        Assert.InRange(pace.Lag, 60, RampPace.Patience + 1);
    }

    /// <summary>Two peers of different frame rates, a lorry on each, and an aircraft that crosses its way: they look at the same moments, so they decide the same more often.</summary>
    [Fact]
    public void APassingAircraftHoldsALorryAlikeOnEveryPeer()
    {
        var z = RampKit.Of(RampVehicle.Water);
        var way = new RampWay(new RampPose(Vector2.Zero, 0), [new(120, 0, 1)], z.Speed);
        var rnd = new Random(3);
        const int goes = 2000, seconds = 58;
        int apart = 0;
        for (int go = 0; go < goes; go++)
        {
            double begins = rnd.NextDouble(), meets = rnd.NextDouble() * 12, speed = 1 + rnd.NextDouble() * 2;
            var seen = new float[2, seconds + 1];
            for (int who = 0; who < 2; who++)
            {
                var pace = new RampPace();
                var ahead = new List<RampHurdle>();
                double t = begins, at = t;
                long tick = -1;
                bool blocked = false;
                while (t < begins + seconds)
                {
                    double dt = (who == 0 ? 1 / 60.0 : 1 / 35.0) * (0.7 + 0.6 * rnd.NextDouble());
                    t += dt;
                    if (RampPace.Due(t, ref tick))
                    {
                        var (s, v) = way.After((float)(at - begins));
                        ahead.Clear();
                        for (int k = 0; k <= 8; k += 2) ahead.Add(new RampHurdle(new Vector2((float)(-60 + speed * (t - begins + meets + k)), 70), 20, true));
                        blocked = RampPace.Blocked(way, s, v, z, ahead);
                    }
                    at = pace.Step(t, dt, at - begins < way.Seconds, blocked);
                    seen[who, Math.Min(seconds, (int)(t - begins))] = way.After((float)(at - begins)).S;
                }
            }
            for (int i = 0; i < seconds; i++) if (Math.Abs(seen[0, i] - seen[1, i]) > 2) apart++;
        }
        log.WriteLine($"{apart} of {goes * seconds} seconds more than 2 m apart");
        // each looking when it liked: 1075 to 1366 of them, by the seed; so 626 to 691
        Assert.True(apart < 900, $"{apart}");
    }

    [Fact]
    public void OnlyWhoStandsInTheWayHoldsAVehicle()
    {
        var z = RampKit.Of(RampVehicle.Refueller);
        var way = new RampWay(new RampPose(Vector2.Zero, 0), [new(60, 0, 1)], z.Speed);
        bool At(float x, float y, float s = 0, bool wide = false, float r = 0.4f) => RampPace.Blocked(way, s, 5, z, [new RampHurdle(new Vector2(x, y), r, wide)]);
        Assert.True(At(0, z.Front + 4));
        Assert.True(At(1.2f, z.Front + 6));
        Assert.False(At(0, z.Front + 40));
        Assert.False(At(0, -z.Rear - 1));
        Assert.False(At(z.Width / 2 + 1.5f, 3));
        Assert.True(At(0, 30, 10, true, 12));
        // in an aircraft's way already: on, out of it
        Assert.False(At(0, 22, 20, true, 12));
        // backwards it looks behind
        var back = new RampWay(new RampPose(Vector2.Zero, 0), [new(20, 0, -1)], z.Speed);
        Assert.True(RampPace.Blocked(back, 0, 1, z, [new RampHurdle(new Vector2(0, -z.Rear - 2), 0.4f)]));
        Assert.False(RampPace.Blocked(back, 0, 1, z, [new RampHurdle(new Vector2(0, z.Front + 2), 0.4f)]));
    }

    [Fact]
    public void ATurnaroundGoesWithTheAircraft()
    {
        var gives = new RampStand(false, false);
        var yard = RampYard.Empty(AircraftCode.C, gives);
        var turn = RampTurn.Of(yard, yard.Layout(A320, gives), RampStay.Of(A320, 50));
        var live = new RampLive(turn, RampCrew.Of(turn));
        Assert.True(live.Tug >= 0);
        double off = turn.OffAt!.Value;
        int held = turn.Cars.FindIndex(c => c.Legs.Count > 0 && c.Vehicle == RampVehicle.Refueller);
        Assert.True(held >= 0);
        double from = turn.Cars[held].Legs[0].From + 5, t = -100;
        for (; t < off + 40; t += 0.1) live.Step(t, null, i => i == held && t > from && t < from + 25);
        // held up, and in its place again long before the aircraft goes
        Assert.Equal(0, live.Lag(held));
        // late: the tug and the two on foot wait, the others went home
        Assert.Equal(off, live.Crewed, 3);
        Assert.Equal(off, live.At(live.Tug), 3);
        Assert.Equal(t - 0.1, live.At(held), 3);
        double left = t;
        for (; t < left + 60; t += 0.1) live.Step(t, t - left);
        Assert.Equal(off + 60, live.Crewed, 0);
        // pushed 60 m back and round to the right
        var aircraft = new RampPose(new Vector2(18, -62), -0.8f);
        var tug = RampPush.Tug(A320, turn.Layout.Towbar, aircraft, 0);
        var home = turn.Home(turn.Cars[live.Tug], tug, aircraft);
        log.WriteLine($"home {home?.Length:0} m in {home?.Seconds:0} s");
        Assert.NotNull(home);
        var body = turn.Layout.Body;
        var z = RampKit.Of(RampVehicle.Tug);
        for (float s = 3; s < home.Length; s += 1)
        {
            var p = home.At(s);
            var d = p.At - aircraft.At;
            var mine = new RampBox(new RampPose(new Vector2(d.Dot(aircraft.Right), d.Dot(aircraft.Ahead)), p.Heading - aircraft.Heading), z.Rear, z.Front, z.Width);
            Assert.True(body.Hit(mine, z.Height, 0, 0) == null, $"the tug touches the aircraft after {s} m");
        }
        live.Finish(home);
        Assert.False(live.Over);
        var speaks = live.Escort(aircraft, 0, 0)!.Value;
        Assert.Equal(RampAct.Headset, speaks.Act);
        for (double end = t + RampLive.Unhook + home.Seconds + 30; t < end; t += 0.1) live.Step(t, t - left);
        Assert.True(live.Over);
        Assert.Null(live.Escort(aircraft, 0, 0));
        Assert.True(turn.Cars[live.Tug].Away(live.At(live.Tug)));
    }

    [Fact]
    public void TheMarshallerGoesByTheAircraft()
    {
        // from 9 m/s, slower and slower, to its stop
        double c = double.NaN, far = 300, was = -1000;
        for (double t = 0; far > 0.02; t += 0.05)
        {
            double v = Math.Min(9, 0.05 + Math.Sqrt(2 * 0.7 * far));
            c = RampLive.Coming(c, 0.05, far, v);
            Assert.True(c >= was);
            was = c;
            far -= v * 0.05;
        }
        Assert.InRange(c, -8, 0);
    }
}
