using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Audio.Cd.Motion;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The lead on the tracked place of a video (docs/notes/concert/tracked-performance.md), over tempos and stages, and the feet under a tracked body.</summary>
public class TrackedBlockingTests
{
    private const float Seconds = 92f;

    private static IEnumerable<(StageFloor Floor, float Bpm)> Shows()
    {
        foreach (float bpm in new[] { 70f, 100f, 128f, 174f })
            foreach (var floor in StageBlockingTests.Floors())
                yield return (floor, bpm);
    }

    private static ShowBlocking PlanFor(StageFloor floor, float bpm) => new(floor, StageBlockingTests.Song(bpm, (uint)bpm, (int)(Seconds * bpm / 240f)));

    private static float Far(in StageState a, in StageState b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    [Fact]
    public void The_place_never_jumps_and_stays_on_the_deck()
    {
        var track = MotionTrack.Read(MotionTrack.Synth(Seconds))!;
        foreach (var (floor, bpm) in Shows())
        {
            var plan = PlanFor(floor, bpm);
            var t = new TrackedBlocking(plan, track, floor, bpm, 0.4);
            Assert.True(t.Any);
            double per = 60.0 / bpm;
            var last = t.At(-0.4 / per);
            for (double s = 0.02; s < Seconds; s += 0.02)
            {
                double beat = (s - 0.4) / per;
                var now = t.At(beat);
                // a hop onto the catwalk is the plan's own and quicker than a walk
                float most = (t.OnPlan(beat) ? 6f : 3.5f) * 0.02f;
                Assert.True(Far(now, last) < most + 0.01f, $"{bpm} BPM, {floor.Width} m: jumped {Far(now, last):F2} m at {s:F2} s");
                Assert.True(floor.OnDeck(now.X, now.Z), $"{bpm} BPM, {floor.Width} m: off the deck at {now.X:F2}, {now.Z:F2}, {s:F2} s");
                Assert.True(MathF.Abs(StageFeet.Wrap(now.Yaw - last.Yaw)) < 0.25f, $"turned at once at {s:F2} s");
                last = now;
            }
        }
    }

    [Fact]
    public void It_follows_the_track_mirrored_to_the_artists_side_and_leaves_the_plan_alone_in_long_gaps()
    {
        // 26 m wide: nothing to scale
        var floor = StageBlockingTests.Floors().ElementAt(1);
        var track = MotionTrack.Read(MotionTrack.Synth(Seconds))!;
        var plan = PlanFor(floor, 120f);
        var t = new TrackedBlocking(plan, track, floor, 120f, 0.0);
        foreach (double s in new[] { 5.0, 8.0, 15.0, 35.0 })
        {
            Assert.True(track.SampleStage(s, out var want) > 0.99f);
            Assert.True(t.OnTrackAt(s * 2));
            var got = t.At(s * 2);
            Assert.Equal(-want.X, got.X, 1);
            Assert.Equal(-want.Yaw, got.Yaw, 1);
        }
        // no track at all: the plan, to the bit
        var none = new TrackedBlocking(plan, MotionTrack.Read(MotionTrack.Synth(1f))!, floor, 120f, 0.0);
        for (double beat = 40; beat < 120; beat += 0.37) if (none.OnPlan(beat)) Assert.Equal(plan.At(beat), none.At(beat));
        Assert.True(none.OnPlan(100));
        // after the last seen moment they are back on the plan
        var half = new TrackedBlocking(plan, MotionTrack.Read(MotionTrack.Synth(30f))!, floor, 120f, 0.0);
        Assert.False(half.OnPlan(58));
        Assert.True(half.OnPlan(140));
        Assert.Equal(plan.At(150), half.At(150));
    }

    [Fact]
    public void A_singer_who_hardly_moves_holds_the_spot_through_every_gap()
    {
        Assert.False(MotionTrack.Read(MotionTrack.Synth(Seconds))!.StaysPut);
        Assert.False(MotionTrack.Read(MotionTrack.Synth(8f, still: true))!.StaysPut);   // too little seen to say
        var track = MotionTrack.Read(MotionTrack.Synth(Seconds, still: true))!;
        Assert.True(track.StaysPut);
        Assert.True(track.HeldStage(11.0, out var held) && !track.HeldStage(5.0, out _));
        foreach (var (floor, bpm) in Shows())
        {
            var t = new TrackedBlocking(PlanFor(floor, bpm), track, floor, bpm, 0.0);
            double per = 60.0 / bpm;
            var last = t.At(0);
            // past the end of the track too
            for (double s = 0.02; s < Seconds + 20; s += 0.02)
            {
                var now = t.At(s / per);
                Assert.True(t.OnTrackAt(s / per) && !t.OnPlan(s / per), $"left the spot at {s:F2} s");
                Assert.True(Far(now, t.At(0)) < 0.7f, $"{Far(now, t.At(0)):F2} m off at {s:F2} s");
                Assert.True(Far(now, last) < 0.03f && MathF.Abs(StageFeet.Wrap(now.Yaw - last.Yaw)) < 0.1f, $"jumped at {s:F2} s");
                last = now;
            }
            Assert.True(MathF.Abs(StageFeet.Wrap(t.At(11.0 / per).Yaw)) < 0.05f, "faces the audience in the gap");
        }
        var wide = new TrackedBlocking(PlanFor(StageBlockingTests.Floors().ElementAt(1), 120f), track, StageBlockingTests.Floors().ElementAt(1), 120f, 0.0);
        Assert.Equal(-held.X, wide.At(22).X, 1);
    }

    [Fact]
    public void Those_on_the_deck_stand_aside_of_all_of_it()
    {
        var track = MotionTrack.Read(MotionTrack.Synth(Seconds))!;
        var floor = StageBlockingTests.Floors().First();
        var t = new TrackedBlocking(PlanFor(floor, 100f), track, floor, 100f, 0.0);
        foreach (var a in floor.Areas.Where(a => a.Visit))
        {
            float x = a.X + TrackedBlocking.Aside(a.X, a.Rx, t.Reach);
            Assert.True(MathF.Abs(x) - a.Rx >= t.Reach, $"{a.X}: {x} for {t.Reach}");
            Assert.True(MathF.Abs(x) + a.Rx <= floor.Width / 2f, $"{a.X}: pushed off the deck to {x}");
        }
    }

    [Fact]
    public void A_trembling_foot_is_held_and_a_step_is_not()
    {
        var foot = new FootHold();
        var rng = new Random(3);
        float moved = 0f, lastX = 0f;
        for (int i = 0; i < 200; i++)
        {
            var (x, _) = foot.Step(0.12f + (float)(rng.NextDouble() - 0.5) * 0.006f, 0f, 0.005f, 1f / 30f);
            if (i > 20) moved += MathF.Abs(x - lastX);
            lastX = x;
        }
        Assert.True(moved < 0.01f, $"slid {moved} m");
        // lifted and put down 40 cm on: it gets there, with no jump
        float most = 0f;
        for (int i = 1; i <= 60; i++)
        {
            float q = Math.Clamp(i / 20f, 0f, 1f);
            var (x, _) = foot.Step(0.12f + 0.4f * q, 0f, 0.12f * MathF.Sin(q * MathF.PI), 1f / 30f);
            most = MathF.Max(most, MathF.Abs(x - lastX));
            lastX = x;
        }
        Assert.True(most < 0.05f, $"jumped {most} m");
        Assert.Equal(0.52f, lastX, 2);
    }
}
