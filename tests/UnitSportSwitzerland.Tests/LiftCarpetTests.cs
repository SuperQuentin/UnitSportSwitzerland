using System;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Magic carpets and bubbles (#3383): where a belt carries whom and how it lies, and when a bubble is over its riders.</summary>
public class LiftCarpetTests
{
    private static RopewayLine Carpet(float minutes = 0, double length = 100)
    {
        var line = new RopewayLine(RopewayKind.TBar, [0, 0], [0, length], [1000, 1010]);
        line.Apply(new RopewayInfo(0, 0, 0, length, "magic_carpet", minutes, 0, null, ""));
        return line;
    }

    [Fact]
    public void It_lies_where_the_map_draws_it_and_carries_people()
    {
        var line = Carpet();
        Assert.Equal(RopewayKind.Carpet, line.Kind);
        Assert.False(line.Goods);
        Assert.Equal((0.0, 0.0), line.Point(0));
        Assert.Equal((0.0, 100.0), line.Point(^1));
    }

    [Theory]
    [InlineData(0, 0.7f)]
    [InlineData(3, 0.556f)]    // 100 m in 3 minutes, as two real ones
    [InlineData(2, 0.833f)]
    [InlineData(220, 0.7f)]    // a real one's, and not true
    [InlineData(0.5f, 0.7f)]
    public void Its_speed_is_the_maps_where_that_can_be_true(float minutes, float speed) => Assert.Equal(speed, Carpet(minutes).Speed, 2);

    [Fact]
    public void Every_real_one_runs_at_a_speed_a_belt_may()
    {
        var real = KnownLifts.All.Where(l => l.Type == "magic_carpet").ToList();
        Assert.NotEmpty(real);
        foreach (var l in real)
        {
            var line = new RopewayLine(RopewayKind.TBar, [l.E0, l.E1], [l.N0, l.N1], [1000, 1010]);
            line.Apply(l);
            Assert.InRange(line.Speed, LiftCarpet.Slowest, LiftCarpet.Fastest);
        }
    }

    [Fact]
    public void It_takes_who_stands_on_it_and_lets_go_past_its_top_and_to_the_sides()
    {
        var line = Carpet();
        float Push(double e, double n)
        {
            var (along, across, de, dn) = LiftCarpet.On(line, e, n);
            Assert.Equal((0f, 1f), (de, dn));
            return LiftCarpet.Push(line, along, across);
        }
        Assert.Equal(line.Speed, Push(0.3, 50));
        Assert.Equal(line.Speed, Push(-0.3, 1));
        Assert.Equal(0, Push(0.9, 50));
        Assert.Equal(0, Push(-0.9, 50));
        Assert.Equal(0, Push(0, -0.5));
        Assert.InRange(Push(0, 101), 0.1f, line.Speed);
        Assert.Equal(0, Push(0, 100 + LiftCarpet.RunOut + 0.1));
        // nobody is left in the way at the end
        double at = 99, t = 0;
        while (Push(0, at) is > 0 and var v && t < 60) (at, t) = (at + v * 0.05, t + 0.05);
        Assert.InRange(at, 100 + LiftCarpet.RunOut, 104);
        Assert.True(t < 15, $"{t:F0} s to be off it");
    }

    [Fact]
    public void Round_a_bend_the_belt_is_followed()
    {
        var line = new RopewayLine(RopewayKind.TBar, [0, 0, 30], [0, 50, 50], [1000, 1005, 1010]);
        line.Apply(new RopewayInfo(0, 0, 30, 50, "magic_carpet", 0, 0, null, ""));
        var (along, across, de, dn) = LiftCarpet.On(line, 10, 49.8);
        Assert.Equal(60, along, 2);
        Assert.Equal(0.2f, across, 2);
        Assert.Equal((1f, 0f), (de, dn));
        Assert.Equal(5.5f, LiftCarpet.Distance(line, 20, 56), 2);
    }

    [Fact]
    public void The_belt_is_never_under_the_snow_nor_raised_on_an_even_slope()
    {
        var even = Enumerable.Range(0, 60).Select(i => 0.3f * i).ToArray();
        Assert.All(LiftCarpet.Lay(even).Zip(even), p => Assert.Equal(p.Second, p.First, 3));
        var rough = Enumerable.Range(0, 60).Select(i => 0.15f * i + 0.2f * MathF.Sin(i * 1.7f)).ToArray();
        var laid = LiftCarpet.Lay(rough);
        for (int i = 0; i < rough.Length; i++) Assert.InRange(laid[i] - rough[i], -1e-4f, 0.5f);
        Assert.Equal((rough[0], rough[^1]), (laid[0], laid[^1]));
        // the corners kept describe it
        var x = Enumerable.Range(0, 60).Select(i => (float)i).ToArray();
        var keep = LiftCarpet.Corners(x, laid, 0.015f);
        for (int k = 1; k < keep.Count; k++)
            for (int i = keep[k - 1]; i <= keep[k]; i++)
                Assert.Equal(laid[i], laid[keep[k - 1]] + (laid[keep[k]] - laid[keep[k - 1]]) * (i - keep[k - 1]) / (keep[k] - keep[k - 1]), 0.0151f);
        Assert.Equal([0, 59], LiftCarpet.Corners(x, even, 0.015f));
    }

    // ---- bubbles ----

    [Theory]
    [InlineData(6, 1200, 0)]
    [InlineData(4, 700, 0)]
    [InlineData(8, 2400, 6)]
    [InlineData(4, 90, 0)]
    public void A_bubble_is_open_in_both_stations_and_whenever_the_bar_moves(int seats, double length, float minutes)
    {
        var line = new RopewayLine(RopewayKind.Chair, [0, 0], [0, length], [1000, 1000 + (float)length / 4]);
        line.Apply(new RopewayInfo(0, 0, 0, length, "chair_lift", minutes, seats, true, "") { Bubble = true });
        var at = LiftLoading.Of(line);
        var p = line.Profile;
        double shutUp = 0, shutDown = 0, last = 0;
        for (double t = 0; t < p.Period; t += 0.05)
        {
            double q = RopewayMotion.Loop(line, 0, t), shut = LiftBoarding.Bubble(line, at, 0, t);
            Assert.InRange(shut, 0, 1);
            Assert.True(Math.Abs(shut - last) < 0.05, $"it jumped from {last} to {shut}");
            last = shut;
            if (shut <= 0) continue;
            bool up = q < p.Length, down = q > p.Length + p.Turn && q < 2 * p.Length + p.Turn;
            Assert.True(up || down, $"shut at {q:F0} m, round a wheel");
            if (up)
            {
                Assert.Equal(1, LiftBoarding.Bar(line, at, 0, t));
                Assert.InRange(q, at.Load + 3, at.Unload - 3);
                shutUp += shut >= 1 ? 0.05 : 0;
            }
            else shutDown += shut >= 1 ? 0.05 : 0;
        }
        if (length < 100) return;
        Assert.True(shutUp > p.RideTime * 0.5 && shutDown > p.RideTime * 0.5, $"shut {shutUp:F0} s up and {shutDown:F0} s down of {p.RideTime:F0} s");
    }

    [Fact]
    public void A_chair_without_a_bubble_has_none()
    {
        var line = new RopewayLine(RopewayKind.Chair, [0, 0], [0, 900], [1000, 1200]);
        line.Apply(new RopewayInfo(0, 0, 0, 900, "chair_lift", 0, 4, true, ""));
        for (double t = 0; t < 400; t += 5) Assert.Equal(0, LiftBoarding.Bubble(line, LiftLoading.Of(line), 0, t));
    }
}
