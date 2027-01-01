using System;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Getting on a chair or a bar (#3383): the gates' timing, the seats, the safety bar, and how a rider is taken along.</summary>
public class LiftBoardingTests
{
    private static RopewayLine Line(string osm = "chair_lift", int seats = 4, bool? detachable = true, double length = 900, float minutes = 0)
    {
        var line = new RopewayLine(RopewayKind.Chair, [0, 0], [0, length], [1000, 1000 + (float)length / 4]);
        line.Apply(new RopewayInfo(0, 0, 0, length, osm, minutes, seats, detachable, ""));
        return line;
    }

    public static TheoryData<string, int, bool, double, float> Every() => new()
    {
        { "chair_lift", 4, true, 900, 0 }, { "chair_lift", 6, true, 2400, 0 }, { "chair_lift", 8, true, 1200, 4 },
        { "chair_lift", 2, false, 700, 0 }, { "chair_lift", 4, false, 1100, 0 }, { "chair_lift", 1, false, 400, 0 },
        { "chair_lift", 4, true, 60, 0 }, { "t-bar", 2, false, 500, 0 }, { "platter", 1, false, 300, 0 }, { "rope_tow", 1, false, 120, 0 },
    };

    /// <summary>The map draws the middle of a lift; who waits, sits down and gets off does so at the cable beside it, where the carriers are.</summary>
    [Theory]
    [MemberData(nameof(Every))]
    public void Loading_and_unloading_are_at_the_cable_not_at_the_maps_line(string osm, int seats, bool detachable, double length, float minutes)
    {
        var line = Line(osm, seats, detachable, length, minutes);   // on the map from (0, 0) due north
        var at = LiftLoading.Of(line);
        LiftStationPlan bottom = LiftStationPlan.Of(line, false), top = LiftStationPlan.Of(line, true);
        Assert.True(line.Side > 0.5f);
        for (int i = 0; i < at.Waits.Length; i++)
        {
            Assert.Equal(line.Side / 2 + at.Waits[i].Right, bottom.InWorld(at.Waits[i]).E, 2);
            Assert.Equal(line.Side / 2 + LiftBoarding.Across(line, i), bottom.InWorld(new LiftSpot(LiftBoarding.Across(line, i), at.Load, 0, 0, 1)).E, 2);
        }
        Assert.Equal(line.Side / 2, line.At(at.Load).E, 2);
        Assert.Equal(line.Side / 2, line.At(at.Unload).E, 2);
        if (top.Exit is { } way) Assert.Equal(line.Side / 2 + way.Start.Right, top.InWorld(way.Start).E, 2);
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void The_gates_open_once_between_two_carriers_and_shut(string osm, int seats, bool detachable, double length, float minutes)
    {
        var line = Line(osm, seats, detachable, length, minutes);
        var at = LiftLoading.Of(line);
        const double dt = 0.02;
        int opened = 0;
        double open = 0, shut = 0, span = line.Profile.Interval * 10;
        float last = LiftBoarding.Gates(line, at, 0, true);
        for (double t = dt; t < span; t += dt)
        {
            float g = LiftBoarding.Gates(line, at, t, true);
            Assert.InRange(g, 0, 1);
            Assert.True(Math.Abs(g - last) <= dt / LiftBoarding.Swing + 1e-3, $"the gate jumped from {last} to {g}");
            if (last <= 0 && g > 0) opened++;
            if (g >= 1) open += dt;
            if (g <= 0) shut += dt;
            last = g;
        }
        Assert.InRange(opened, 9, 11);
        Assert.True(open / 10 > 0.5, $"open {open / 10:0.0} s for each carrier");
        Assert.True(shut / 10 > 0.3, $"shut {shut / 10:0.0} s for each carrier");
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void Whoever_sets_off_as_a_gate_opens_is_at_the_loading_line_before_the_carrier(string osm, int seats, bool detachable, double length, float minutes)
    {
        var line = Line(osm, seats, detachable, length, minutes);
        var at = LiftLoading.Of(line);
        double t = 0;
        while (LiftBoarding.Gates(line, at, t, true) > 0) t += 0.01;
        while (LiftBoarding.Gates(line, at, t, true) < 0.8f) t += 0.01;
        var (carrier, wait) = LiftBoarding.Served(line, at, t);
        Assert.True(wait >= at.Walk / LiftBoarding.Hurry - 0.1, $"{wait:0.0} s to walk {at.Walk:0.0} m");
        // and that carrier is the one that takes them there
        Assert.True(LiftBoarding.Takes(line, carrier, at.Load, t + wait + 0.05));
        Assert.False(LiftBoarding.Takes(line, carrier, at.Load, t + wait - 0.05));
    }

    [Fact]
    public void A_closed_lift_keeps_its_gates_shut()
    {
        var line = Line();
        for (double t = 0; t < 30; t += 0.1) Assert.Equal(0, LiftBoarding.Gates(line, LiftLoading.Of(line), t, false));
    }

    [Fact]
    public void Each_stands_at_the_mark_of_its_own_seat()
    {
        foreach (int seats in new[] { 1, 2, 3, 4, 6, 8 })
        {
            var line = Line(seats: seats);
            float sum = 0;
            for (int i = 0; i < seats; i++)
            {
                Assert.Equal(i, LiftBoarding.PlaceAt(line, LiftBoarding.Across(line, i) + 0.2f));
                Assert.True(LiftBoarding.OnLoadingLine(line, LiftLoading.Of(line), 2.5f, LiftBoarding.Across(line, i)));
                sum += LiftBoarding.Across(line, i);
            }
            Assert.Equal(0, sum, 3);
            Assert.False(LiftBoarding.OnLoadingLine(line, LiftLoading.Of(line), 2.5f, seats * 0.3f + 0.6f));
        }
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void One_waits_out_of_the_chairs_way_and_no_two_ways_to_a_seat_cross(string osm, int seats, bool detachable, double length, float minutes)
    {
        var line = Line(osm, seats, detachable, length, minutes);
        var at = LiftLoading.Of(line);
        Assert.Same(at, LiftLoading.Of(line));
        for (int i = 0; i < at.Waits.Length; i++)
        {
            Assert.Equal(i, at.WaitAt(at.Waits[i].Up, at.Waits[i].Right));
            Assert.False(at.Inside(at.Waits[i].Up, at.Waits[i].Right));
            Assert.False(LiftBoarding.OnLoadingLine(line, at, at.Waits[i].Up, at.Waits[i].Right), "somebody waiting would be picked up");
            Assert.False(LiftBoarding.OnCarpet(at, at.Waits[i].Up, at.Waits[i].Right));
            // the place on the line they go to: everybody else's way passes behind it
            for (int k = i + 1; k < at.Waits.Length && at.Gated; k++) Assert.True(at.Waits[k].Up < at.Waits[i].Up);
        }
        // whoever stands on the loading line is past the gates (on a rope tow the two edges are the same)
        Assert.True(at.Leaf >= LiftBoarding.Across(line, LiftBoarding.Places(line) - 1) + 0.349f);
    }

    [Theory]
    [InlineData(2, 0b0000, 2)]
    [InlineData(2, 0b0100, 1)]
    [InlineData(2, 0b0110, 3)]
    [InlineData(0, 0b0111, 3)]
    [InlineData(3, 0b1110, 0)]
    [InlineData(1, 0b1111, -1)]
    public void The_nearest_free_seat_is_given(int wanted, int taken, int expected) =>
        Assert.Equal(expected, LiftBoarding.NearestFree(wanted, 4, taken));

    [Fact]
    public void The_way_out_of_a_closed_station_is_the_nearest_clear_spot()
    {
        // a building 20 m deep past the end and 12 m wide, more of it on the left
        static bool Clear(float right, float up) => right < -9 || right > 3 || up < -5 || up > 15;
        Assert.Equal((0f, 17f), LiftBoarding.WayOut(17, 60, Clear)!.Value);
        var (r, u) = LiftBoarding.WayOut(5, 60, Clear)!.Value;
        Assert.True(Clear(r, u) && r > 3, $"out at {r:0.0}/{u:0.0}, the near side");
        // straight on when that is as near
        Assert.Equal(0f, LiftBoarding.WayOut(5, 60, (_, up) => MathF.Abs(up - 5) >= 8)!.Value.Right, 3);
        Assert.Null(LiftBoarding.WayOut(5, 60, (_, _) => false));
    }

    [Fact]
    public void Two_riders_never_get_one_seat_and_a_full_chair_takes_nobody_more()
    {
        var seats = new LiftSeats();
        Assert.Equal(1, seats.Claim("a", 7, 3, 1, 3, 0, 100));
        Assert.Equal(0, seats.Claim("b", 7, 3, 1, 3, 0, 100));
        Assert.Equal(2, seats.Claim("c", 7, 3, 1, 3, 0, 100));
        Assert.Equal(-1, seats.Claim("d", 7, 3, 1, 3, 0, 100));
        // the same question again: the same seat; another chair and another lift are free
        Assert.Equal(1, seats.Claim("a", 7, 3, 2, 3, 1, 100));
        Assert.Equal(1, seats.Claim("d", 7, 4, 1, 3, 1, 100));
        Assert.Equal(1, seats.Claim("e", 8, 3, 1, 3, 1, 100));
    }

    [Fact]
    public void A_seat_is_free_again_when_given_back_when_its_rider_asks_elsewhere_and_after_the_ride()
    {
        var seats = new LiftSeats();
        seats.Claim("a", 7, 3, 0, 1, 0, 100);
        Assert.Equal(-1, seats.Claim("b", 7, 3, 0, 1, 50, 150));
        seats.Leave("a");
        Assert.Equal(0, seats.Claim("b", 7, 3, 0, 1, 50, 150));
        Assert.Equal(0, seats.Claim("b", 7, 2, 0, 1, 51, 151));
        Assert.Equal(0, seats.Claim("c", 7, 3, 0, 1, 52, 152));
        // c never said it got off: its seat is free once the ride is over
        Assert.Equal(0, seats.Claim("d", 7, 3, 0, 1, 153, 300));
        Assert.Equal(1, seats.Count);
    }

    [Theory]
    [InlineData(4, true, 900)]
    [InlineData(2, false, 440)]
    [InlineData(6, true, 120)]
    public void The_bar_is_up_in_the_stations_and_down_between(int seats, bool detachable, double length)
    {
        var line = Line(seats: seats, detachable: detachable, length: length);
        var at = LiftLoading.Of(line);
        var p = line.Profile;
        Assert.Equal(0, LiftBoarding.Bar(line, at, 0, p.TimeAt(at.Load)));
        Assert.Equal(0, LiftBoarding.Bar(line, at, 0, p.TimeAt(at.Unload)));
        Assert.Equal(1, LiftBoarding.Bar(line, at, 0, p.TimeAt(length / 2)));
        Assert.Equal(0, LiftBoarding.Bar(line, at, 0, p.TimeAt(p.Round * 0.75)));
    }

    [Theory]
    [MemberData(nameof(Every))]
    public void A_rider_sets_off_from_standing_still_and_never_goes_backwards(string osm, int seats, bool detachable, double length, float minutes)
    {
        var line = Line(osm, seats, detachable, length, minutes);
        var at = LiftLoading.Of(line);
        double from = line.Profile.TimeAt(LiftBoarding.TakesAt(line, at.Load)) + 1e-3;
        double Along(double t) => RopewayMotion.Loop(line, 0, t) - LiftBoarding.Behind(line, at, 0, t);
        double last = Along(from);
        for (double t = from + 0.02; t < from + 4; t += 0.02)
        {
            double now = Along(t);
            Assert.True(now >= last - 1e-3, $"back by {last - now:0.000} m after {t - from:0.00} s");
            last = now;
        }
        Assert.True(Along(from + 0.02) - Along(from) < 0.15 * 0.02 * line.Profile.StationSpeed + 1e-3, "it is not snatched away");
        Assert.True(LiftBoarding.Behind(line, at, 0, from + 3.9) < 0.05);
        Assert.Equal(1, LiftBoarding.Settling(0));
        Assert.True(LiftBoarding.Settling(2) < 0.01);
    }

    [Theory]
    [InlineData("t-bar", 2, 500)]
    [InlineData("platter", 1, 300)]
    [InlineData("rope_tow", 1, 120)]
    public void A_drag_lifts_stem_comes_to_the_hand_and_is_let_go_at_the_end(string osm, int seats, double length)
    {
        var line = Line(osm, seats, false, length);
        var at = LiftLoading.Of(line);
        double taken = 0;
        while (!LiftBoarding.Takes(line, 0, at.Load, taken)) taken += 0.01;
        float last = LiftBoarding.Lean(line, at, 0, taken), most = 0;
        Assert.InRange(last, 0, 0.05f);
        double t = taken;
        // up to where the riders are let go; past the cable's end the carrier is on its way round
        for (; RopewayMotion.Loop(line, 0, t) < at.Unload; t += 0.02)
        {
            float lean = LiftBoarding.Lean(line, at, 0, t);
            Assert.InRange(lean, 0, 1);
            Assert.True(Math.Abs(lean - last) < 0.1f, $"the stem jumped from {last} to {lean}");
            (last, most) = (lean, Math.Max(most, lean));
            Assert.True(t < taken + 1000, "never at the top");
        }
        Assert.Equal(1, most);
        Assert.True(last < 0.1f, $"still held at the end: {last}");
    }
}
