using System;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Lifts that run like the real ones (#3383): carriers slow in the stations and go round the bull wheels without a jump,
/// a cabin's doors, the next carrier at a loading line, and a lift that is slowed, stopped or closed.
/// </summary>
public class LiftMotionTests
{
    private static RopewayLine Line(RopewayKind kind, double length = 1200, string? osm = null, float minutes = 0, bool? detachable = null)
    {
        var line = new RopewayLine(kind, [0, 0], [0, length], [1000, 1000 + (float)length / 4]);
        if (osm != null) line.Apply(new RopewayInfo(0, 0, 0, length, osm, minutes, 0, detachable, ""));
        return line;
    }

    public static TheoryData<RopewayKind, double> Every()
    {
        var all = new TheoryData<RopewayKind, double>();
        // (a magic carpet has no carriers: LiftCarpetTests)
        foreach (var kind in Enum.GetValues<RopewayKind>().Where(k => k != RopewayKind.Carpet))
            foreach (double length in new[] { 30.0, 90, 400, 1200, 4000 }) all.Add(kind, length);
        return all;
    }

    private static RopewayLine Of(RopewayKind kind, double length) =>
        kind == RopewayKind.CableCar ? Line(RopewayKind.Gondola, length, "cable_car") : Line(kind, length);

    [Theory]
    [MemberData(nameof(Every))]
    public void No_carrier_ever_jumps_and_its_speed_is_the_one_it_moves_at(RopewayKind kind, double length)
    {
        var line = Of(kind, length);
        const double dt = 0.05;
        var last = RopewayMotion.Place(line, 1, 0);
        for (double t = dt; t < Math.Min(line.Profile.Period * 1.1, 3000); t += dt)
        {
            var now = RopewayMotion.Place(line, 1, t);
            double moved = Math.Sqrt((now.E - last.E) * (now.E - last.E) + (now.N - last.N) * (now.N - last.N));
            double said = RopewayMotion.Speed(line, 1, t - dt / 2) * dt;
            Assert.True(Math.Abs(moved - said) < 0.02, $"{kind} {length} m at {t:0.00} s: moved {moved:0.000} m, says {said:0.000}");
            last = now;
        }
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_time_at_a_place_is_the_inverse_of_the_place_at_a_time(RopewayKind kind, double length)
    {
        var p = Of(kind, length).Profile;
        for (double q = 0; q < p.Round; q += p.Round / 97) Assert.Equal(q, p.Where(p.TimeAt(q)).Q, 3);
        Assert.Equal(p.Period, p.Count * p.Interval, 6);
    }

    [Fact]
    public void A_gondola_creeps_past_the_platform_with_its_doors_open_and_shuts_them_before_it_speeds_up()
    {
        var line = Line(RopewayKind.Gondola);
        var p = line.Profile;
        Assert.InRange(p.StationSpeed, 0.29, 0.4);   // as slow as cabins that must not touch on the turn can go
        Assert.Equal(5, p.LineSpeed, 3);
        double loading = p.TimeAt(4);
        Assert.Equal(1f, p.Doors(loading));
        Assert.Equal(1f, p.Doors(p.TimeAt(p.Length + 1)));           // at the top too
        Assert.Equal(0f, p.Doors(p.TimeAt(p.Platform) + 0.01));
        Assert.Equal(0f, p.Doors(p.TimeAt(600)));
        // the doors never open at a speed one could not step out at
        for (double t = 0; t < p.Period; t += 0.25)
            if (p.Doors(t) > 0) Assert.True(p.Where(t).Speed <= p.StationSpeed + 0.01);
    }

    [Theory]
    [InlineData(RopewayKind.Gondola)]
    [InlineData(RopewayKind.Chair)]
    public void Carriers_bunched_up_in_a_station_never_touch(RopewayKind kind)
    {
        foreach (float minutes in new[] { 0f, 4, 8, 20 })
        {
            var line = Line(kind, 1800, kind == RopewayKind.Chair ? "chair_lift" : "gondola", minutes, true);
            var p = line.Profile;
            Assert.True(p.StationSpeed * p.Interval >= line.CarrierRoom * 0.97 || p.StationSpeed >= line.Speed,
                $"{kind} {minutes} min: {p.StationSpeed * p.Interval:0.00} m apart");
        }
    }

    [Theory]
    [InlineData(RopewayKind.Gondola)]
    [InlineData(RopewayKind.Chair)]
    public void Carriers_pass_the_platforms_level_and_never_jump_in_height(RopewayKind kind)
    {
        // a steep one: 50 %
        var line = new RopewayLine(kind, [0, 0], [0, 900], [1000, 1450]);
        for (float s = 0; s <= line.Platform; s += 0.5f)
        {
            Assert.Equal(1000, line.Rail(s), 2);
            Assert.Equal(1450, line.Rail(line.Length - s), 2);
        }
        Assert.Equal(line.At(450).Alt, line.Rail(450), 2);
        for (float s = 0.5f; s <= line.Length; s += 0.5f)
            Assert.InRange(line.Rail(s) - line.Rail(s - 0.5f), -0.001f, 0.5f * 1.1f);
        // a carrier drawn anywhere round goes on from where it was a moment ago
        float last = RopewayMotion.Place(line, 0, 0).Alt;
        for (double t = 0.25; t < line.Profile.Period; t += 0.25)
        {
            float alt = RopewayMotion.Place(line, 0, t).Alt;
            Assert.True(Math.Abs(alt - last) < line.Speed * 0.25f * 1.1f, $"{alt - last} m at {t} s");
            last = alt;
        }
    }

    [Fact]
    public void Chairs_going_up_and_down_pass_clear_of_each_other()
    {
        for (int seats = 1; seats <= 8; seats++)
        {
            var line = new RopewayLine(RopewayKind.Chair, [0, 0], [0, 900], [1000, 1200]);
            line.Apply(new RopewayInfo(0, 0, 0, 900, "chair_lift", 0, seats, null, ""));
            Assert.True(line.Side - seats * 0.6f >= 1.4f, $"{seats} seats: {line.Side} m between the sides");
        }
    }

    [Fact]
    public void A_slow_chair_has_fixed_grips_unless_osm_says_otherwise()
    {
        Assert.False(Line(RopewayKind.Chair, 1200, "chair_lift", 10).Detachable);     // 2 m/s
        Assert.True(Line(RopewayKind.Chair, 1200, "chair_lift", 4.5f).Detachable);    // 4.4 m/s
        Assert.True(Line(RopewayKind.Chair, 1200, "chair_lift", 10, true).Detachable);
        var chair = Line(RopewayKind.Chair);
        Assert.Equal(1, chair.Profile.StationSpeed, 3);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_next_carrier_at_a_loading_line_is_there_when_it_says(RopewayKind kind, double length)
    {
        var line = Of(kind, length);
        double q = Math.Min(3, length / 4);
        for (double t = 0; t < 200; t += 7.3)
        {
            var (carrier, wait) = RopewayMotion.NextAt(line, q, t);
            Assert.InRange(wait, 0, line.Profile.Interval + 1e-6);
            Assert.Equal(q, RopewayMotion.Loop(line, carrier, t + wait + 1e-4), 1);
        }
    }

    [Fact]
    public void An_untouched_lift_keeps_the_shared_clock()
    {
        Assert.Equal(123456.789, LiftRun.Normal.TimeAt(123456.789));
        Assert.Equal(1f, LiftRun.Normal.RateAt(99));
    }

    [Fact]
    public void A_lift_that_is_stopped_and_started_again_never_jumps_nor_goes_back()
    {
        var stop = LiftRun.Normal.Then(100, 0, true);
        var again = stop.Then(130, 1, true);
        double Time(double sim) => sim < 130 ? stop.TimeAt(sim) : again.TimeAt(sim);
        double last = Time(90);
        for (double sim = 90.1; sim < 150; sim += 0.1)
        {
            double now = Time(sim);
            Assert.InRange(now - last, -1e-9, 0.1 + 1e-9);
            last = now;
        }
        Assert.Equal(95, stop.TimeAt(95), 6);          // before it begins, the old run
        Assert.Equal(102, stop.TimeAt(120), 6);        // four seconds of braking are two of travel
        Assert.Equal(0f, stop.RateAt(120));
        Assert.Equal(1f, again.RateAt(140));
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void A_closed_lift_stops_with_nobody_left_on_the_way(RopewayKind kind, double length)
    {
        var line = Of(kind, length);
        var p = line.Profile;
        for (double t = 0; t < p.Period; t += p.Period / 41)
        {
            double empty = RopewayMotion.EmptyBy(line, t);
            Assert.InRange(empty - t, 0, p.Period + 1);
            for (int i = 0; i < p.Count; i++)
            {
                if (line.Shuttle)
                {
                    var (s, _, _) = RopewayMotion.Carrier(line, i, empty);
                    Assert.True(s < 0.01f || s > line.Length - 0.01f, $"cabin {i} at {s:0.0} m of {line.Length}");
                    continue;
                }
                // who was on the way up is past the top by then
                if (RopewayMotion.Carrier(line, i, t).Up)
                    Assert.True(empty - t >= p.RideTime - p.TimeAt(RopewayMotion.Loop(line, i, t)) - 1e-3);
            }
        }
    }
}
