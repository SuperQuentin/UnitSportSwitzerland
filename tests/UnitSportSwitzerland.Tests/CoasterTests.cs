using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.World.Coasters;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Roller coasters (#2585): the closed track, the train's physics, and Blue Fire against its published figures.</summary>
public class CoasterTests(ITestOutputHelper log)
{
    private static readonly CoasterTrainSpec Free = new(1, 2f, 1f, 1000f, 0f, 0f);

    /// <summary>A flat ring, radius <paramref name="r"/>, waved up and down by <paramref name="wave"/> m, banked by <paramref name="bank"/> rad into the turn.</summary>
    private static CoasterTrack Ring(float r, float wave = 0, float bank = 0)
    {
        var at = new List<Vector3>();
        var up = new List<Vector3>();
        for (int i = 0; i < 200; i++)
        {
            float a = i * Mathf.Tau / 200;
            var outward = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            at.Add(outward * r + Vector3.Up * (5 + wave * Mathf.Cos(2 * a)));
            up.Add(Vector3.Up * Mathf.Cos(bank) - outward * Mathf.Sin(bank));
        }
        return new CoasterTrack(at, up, 1.1f);
    }

    [Fact]
    public void A_ring_has_its_length_and_its_curvature()
    {
        var ring = Ring(50);
        Assert.Equal(Math.Tau * 50, ring.Length, 0.05);
        for (double s = 0; s < ring.Length; s += 7)
        {
            var f = ring.At(s);
            Assert.Equal(1 / 50.0, f.Curve.Length(), 1e-4);
            Assert.Equal(0, f.Up.Dot(f.Forward), 1e-4);
        }
    }

    [Fact]
    public void The_circuit_closes_smoothly()
    {
        var t = BlueFire.Track;
        for (double s = -3; s < 3; s += 0.1)
        {
            var (a, b) = (t.At(s), t.At(s + 0.1));
            Assert.InRange((b.At - a.At).Length(), 0.09, 0.11);
            Assert.True(a.Forward.Dot(b.Forward) > 0.9999f && a.Up.Dot(b.Up) > 0.999f);
        }
    }

    [Fact]
    public void Without_friction_the_energy_stays()
    {
        var hills = Ring(60, wave: 4);
        var run = new CoasterRun(hills, Free, [new(CoasterDrive.Launch, 0, 10, 15, 20), new(CoasterDrive.Tyres, hills.Length - 30, 0, 2, 8)], hills.Length - 1, (0, 0));
        double e0 = double.NaN;
        for (double t = 0; t < run.Duration; t += 0.1)
        {
            var (s, v) = run.At(t);
            double into = s - hills.Length;
            if (into < 12 || into > hills.Length - 32) continue;
            double e = v * v / 2 + CoasterRun.Gravity * hills.At(s).At.Y;
            if (double.IsNaN(e0)) e0 = e;
            Assert.Equal(e0, e, e0 * 0.002);
        }
        Assert.False(double.IsNaN(e0));
    }

    [Fact]
    public void A_turn_banked_for_its_speed_has_nothing_sideways()
    {
        const float R = 40, V = 14;
        float bank = Mathf.Atan(V * V / (R * (float)CoasterRun.Gravity));
        foreach (var (track, sideways) in new[] { (Ring(R, bank: bank), 0.0), (Ring(R), V * V / R / CoasterRun.Gravity) })
        {
            var run = new CoasterRun(track, Free, [new(CoasterDrive.Launch, 0, 5, V, 30), new(CoasterDrive.Tyres, track.Length - 40, 0, 2, 6)], track.Length - 1, (0, 0));
            double t = run.Duration / 3;
            Assert.Equal(V, run.At(t).Speed, 0.2);
            Assert.Equal(sideways, Math.Abs(run.Felt(t, 0).Lateral), 0.02);
        }
    }

    [Fact]
    public void A_train_too_slow_for_a_hill_is_refused()
    {
        var hills = Ring(60, wave: 12);
        Assert.Throws<InvalidOperationException>(() => new CoasterRun(hills, Free, [new(CoasterDrive.Launch, hills.Length / 4, hills.Length / 4 + 10, 8, 20)], hills.Length / 4, (0, 0)));
    }

    // ---- Blue Fire ----------------------------------------------------------------------------------------

    [Fact]
    public void Blue_Fire_has_its_published_size()
    {
        var t = BlueFire.Track;
        double Highest(double around) => Enumerable.Range(-120, 241).Max(i => (double)t.RailAt(around + i * 0.25).Y);
        log.WriteLine($"rails {t.RailLength:F1} m, heartline {t.Length:F1} m, top {Highest(BlueFire.TopAt):F1} m, loop {Highest(BlueFire.LoopAt):F1} m");
        Assert.Equal(1056, t.RailLength, 1056 * 0.02);
        Assert.Equal(38, Highest(BlueFire.TopAt), 1.0);
        Assert.Equal(32, Highest(BlueFire.LoopAt), 1.2);
        for (double s = 0; s < t.Length; s++) Assert.True(t.RailAt(s).Y is > 1f and < 39f, $"rail at {t.RailAt(s).Y} m, {s} m along");
    }

    [Fact]
    public void Blue_Fire_turns_its_riders_over_four_times()
    {
        var t = BlueFire.Track;
        var over = new List<double>();
        bool was = false;
        for (double s = 0; s < t.Length; s += 0.5)
        {
            bool now = t.At(s).Up.Y < -0.5f;
            if (now && !was) over.Add(s);
            was = now;
        }
        log.WriteLine(string.Join(", ", over));
        Assert.Equal(4, over.Count);
    }

    [Fact]
    public void Blue_Fire_launches_to_100_in_two_and_a_half_seconds()
    {
        var run = BlueFire.Timetable.Run;
        double t = run.LaunchAt;
        while (run.At(t).Speed < BlueFire.LaunchSpeed - 0.05 && t < run.LaunchAt + 10) t += 1 / 60.0;
        log.WriteLine($"launch in {t - run.LaunchAt:F2} s, lap {run.Duration:F1} s");
        Assert.InRange(t - run.LaunchAt, 2.2, 2.8);
    }

    /// <summary>Where the ride may push sideways, and how hard (g): over its first crest and in its quick rolls. Everywhere else the default limit holds.</summary>
    private static double LateralLimit(double s) =>
        Math.Abs(s - BlueFire.TopAt) < 22 ? 0.4            // the front and back rows cross the steep crest at another speed than the middle
        : Math.Abs(s - BlueFire.RollAt) < 26 || Math.Abs(s - BlueFire.SecondCorkscrewAt) < 18 ? 0.35 : 0.25;

    [Fact]
    public void Blue_Fire_stays_in_its_G_envelope_in_every_row()
    {
        var run = BlueFire.Timetable.Run;
        var bad = new List<string>();
        foreach (int row in new[] { 0, 5, 9 })
        {
            var (up, down, side, sideAt) = (0f, 9f, 0f, 0.0);
            for (double t = 0; t < run.Duration; t += 0.05)
            {
                double s = run.Track.Wrap(run.At(t).S + run.Train.RowOffset(row));
                var g = run.Felt(t, row);
                (up, down) = (Math.Max(up, g.Vertical), Math.Min(down, g.Vertical));
                if (LateralLimit(s) < 0.3 && Math.Abs(g.Lateral) > side) (side, sideAt) = (Math.Abs(g.Lateral), s);
                if (Math.Abs(g.Lateral) > LateralLimit(s)) bad.Add($"row {row}: {g.Lateral:F2} g sideways at {s:F0} m");
                if (g.Vertical is > 3.8f or < -1.0f) bad.Add($"row {row}: {g.Vertical:F2} g at {s:F0} m");
            }
            log.WriteLine($"row {row}: {down:F2} to {up:F2} g, {side:F2} g sideways outside the rolls (at {sideAt:F0} m)");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(12)));
    }

    [Fact]
    public void Blue_Fires_trains_keep_apart()
    {
        var table = BlueFire.Timetable;
        // the blocks: station, launch, up to the half-way brake, on to the final brakes, up to the station
        int Block(double s) => s < 60 && s >= BlueFire.LaunchAt - 8 ? 1 : s >= 60 && s < 455 ? 2 : s >= 455 && s < 864 ? 3 : s >= 864 && s < 925 ? 4 : 0;
        for (double now = 0; now < table.Cycle; now += 0.1)
        {
            var at = Enumerable.Range(0, table.Trains).Select(i => table.Run.Track.Wrap(table.At(i, now).S)).ToArray();
            for (int i = 1; i < at.Length; i++)
                Assert.True(Block(at[i]) != Block(at[0]), $"two trains in block {Block(at[0])} at {now:F1} s ({at[0]:F0} and {at[i]:F0} m)");
        }
    }

    [Fact]
    public void A_train_is_never_off_the_timetable()
    {
        var table = BlueFire.Timetable;
        for (int i = 0; i < table.Trains; i++)
            for (double now = 1000; now < 1000 + table.Cycle; now += 0.25)
            {
                var (a, b) = (table.At(i, now), table.At(i, now + 1 / 60.0));
                double moved = table.Run.Track.Wrap(b.S - a.S);
                Assert.True(moved < 30 / 60.0 || moved > table.Run.Track.Length - 0.01, $"jumped {moved} m");
            }
    }

    [Fact]
    public void Blue_Fires_supports_hold_it_up_and_keep_out_of_the_riders_reach()
    {
        var track = BlueFire.Track;
        var supports = BlueFire.Supports;
        Assert.InRange(supports.Count, 80, 140);
        foreach (var s in supports)
        {
            for (int k = 0; k <= 20; k++)
            {
                Assert.False(CoasterSupports.InReach(track, s.Foot.Lerp(s.Head, k / 20f)), $"the column at {s.Foot} is in the way");
                Assert.False(CoasterSupports.InReach(track, s.Head.Lerp(s.Spine, k / 20f)), $"the arm at {s.Head} is in the way");
                if (s.Brace is { } b) Assert.False(CoasterSupports.InReach(track, b.Lerp(s.Foot with { Y = s.Head.Y * 0.82f }, k / 20f)), $"the leg at {b} is in the way");
            }
        }
        // no stretch hangs far from a support, the station's own floor holding it there
        var station = CoasterStation.Frame(track, BlueFire.StationAt).AffineInverse();
        double free = 0, worst = 0, at = 0;
        for (double s = 0; s < track.Length; s += 0.5)
        {
            var spine = CoasterSupports.SpineAt(track.At(s), track.Heart);
            bool held = supports.Any(p => p.Spine.DistanceTo(spine) < 1f) || CoasterStation.Covers(station * (spine with { Y = 0 }));
            free = held ? 0 : free + 0.5;
            if (free > worst) (worst, at) = (free, s);
        }
        Assert.True(worst < 30, $"{worst} m without a support up to {at} m");
    }

    [Fact]
    public void Blue_Fires_station_is_level_with_the_cars_and_clear_of_other_track()
    {
        var track = BlueFire.Track;
        for (double s = BlueFire.PlatformFrom; s <= BlueFire.PlatformTo; s += 0.5)
        {
            var f = track.At(s);
            Assert.InRange(f.At.Y - 2.5f - track.Heart, -0.05f, 0.05f);
            Assert.True(f.Up.Y > 0.999f && Math.Abs(f.Forward.Dot(track.At(BlueFire.StationAt).Forward) - 1) < 0.001f, $"the station is straight at {s}");
        }
        var station = CoasterStation.Frame(track, BlueFire.StationAt).AffineInverse();
        for (double s = 0; s < track.Length; s += 0.5)
        {
            if (Math.Abs(s - BlueFire.StationAt) < 16) continue;
            var p = station * track.At(s).At;
            Assert.False(CoasterStation.Covers(p, 1.6f), $"the track at {s} m passes the station at {p}");
        }
    }
}
