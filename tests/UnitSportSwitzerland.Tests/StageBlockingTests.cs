using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The lead's blocking and footwork (#2597), over many seeds, tempos and stages.</summary>
public class StageBlockingTests
{
    private static StageFloor End(float w, float d, float catwalk = 0f)
    {
        float z = -d * 0.35f;
        var areas = w < 18f
            ? new[] { new StageArea(-3.5f, z, 1.7f, 0.95f, true), new StageArea(3.5f, z, 1.7f, 0.95f, true) }
            : new[]
            {
                new StageArea(-5f, z, 1f, 0.55f, true), new StageArea(5f, z, 1f, 0.55f, true), new StageArea(-1.5f, z - 4f, 1.2f, 1.2f, false),
            };
        return new StageFloor(w, d, false, catwalk, catwalk > 0 ? 12f : 0f, 0.6f, 0f, z, areas);
    }

    internal static IEnumerable<StageFloor> Floors()
    {
        yield return End(16f, 11f);
        yield return End(26f, 16f);
        yield return End(40f, 18f);
        yield return End(30f, 16f, 30f);
        yield return End(16f, 12f, 14f);
        yield return new StageFloor(20f, 20f, true, 0f, 0f, 0f, 0f, 0f,
            new[] { new StageArea(-3.5f, 0f, 1.7f, 0.95f, true), new StageArea(3.5f, 0f, 1.7f, 0.95f, true) });
    }

    internal static StageSong Song(float bpm, uint seed, int bars = 96)
    {
        var rng = new Random((int)seed);
        var kinds = new ShowSection[bars];
        var sung = new float[bars];
        var drops = new List<double>();
        var form = new[] { ShowSection.Calm, ShowSection.Groove, ShowSection.Chorus, ShowSection.Peak };
        var kind = ShowSection.Calm;
        for (int b = 0; b < bars; b++)
        {
            if (b % 8 == 0 && b > 0)
            {
                kind = form[rng.Next(4)];
                if (kind == ShowSection.Peak) drops.Add(b * 4.0);
            }
            kinds[b] = kind;
            sung[b] = rng.NextDouble() < 0.6 ? (float)rng.NextDouble() : 0f;
        }
        return new StageSong(bpm, kinds, sung, drops.ToArray(), seed % 5 == 0, seed % 3 == 0, seed);
    }

    private static readonly float[] Tempos = { 60f, 76f, 96f, 120f, 140f, 160f, 175f, 190f };

    private static IEnumerable<(StageFloor Floor, ShowBlocking Plan, float Bpm)> Plans()
    {
        uint seed = 1;
        foreach (var floor in Floors())
            foreach (float bpm in Tempos)
                for (int i = 0; i < 3; i++, seed++)
                    yield return (floor, new ShowBlocking(floor, Song(bpm, seed * 977u)), bpm);
    }

    [Fact]
    public void StaysOnTheDeckClearOfTheBandAtAWalkingPaceWithoutJumps()
    {
        foreach (var (floor, plan, bpm) in Plans())
        {
            double dt = bpm / 60.0 * 0.02;   // 20 ms in beats
            var last = plan.At(-4.0);
            for (double beat = -4.0; beat < plan.Beats + 8.0; beat += dt)
            {
                var s = plan.At(beat);
                Assert.True(floor.OnDeck(s.X, s.Z), $"off the deck at {beat:F1}: {s.X:F2}, {s.Z:F2} on {floor.Width}x{floor.Depth} {floor.Catwalk}");
                Assert.True(floor.Clear(s.X, s.Z), $"into the band at {beat:F1}: {s.X:F2}, {s.Z:F2}");
                bool air = false;
                plan.HeightAt(beat, out air);
                if (!air)
                {
                    Assert.True(s.Speed <= 1.75f, $"too fast: {s.Speed:F2} at {beat:F1}");
                    Assert.True(s.Speed / s.StepsPerSecond <= ShowBlocking.StepForward + 0.01f, $"step {s.Speed / s.StepsPerSecond:F2}");
                }
                float moved = MathF.Sqrt((s.X - last.X) * (s.X - last.X) + (s.Z - last.Z) * (s.Z - last.Z));
                Assert.True(moved <= (air ? 0.12f : 0.04f), $"jumped {moved:F2} m at {beat:F1}");
                Assert.True(MathF.Sqrt((s.Vx - last.Vx) * (s.Vx - last.Vx) + (s.Vz - last.Vz) * (s.Vz - last.Vz)) <= (air ? 1f : 0.3f), $"velocity jumped at {beat:F1}: {last.Vx:F2},{last.Vz:F2} to {s.Vx:F2},{s.Vz:F2} bpm {bpm} {floor.Width} {floor.Catwalk} {floor.Round}");
                Assert.True(MathF.Abs(MathF.IEEERemainder(s.Yaw - last.Yaw, MathF.Tau)) < 0.25f, $"yaw jumped at {beat:F1}");
                Assert.InRange(s.StepsPerSecond, 1.25f, 2.7f);
                last = s;
            }
            var end = plan.At(plan.Beats + 1.0);
            Assert.Equal(floor.HomeX, end.X, 2);
            Assert.Equal(floor.HomeZ, end.Z, 2);
        }
    }

    [Fact]
    public void IsTheSameEveryTimeAndAtRandom()
    {
        var floor = End(30f, 16f, 30f);
        var a = new ShowBlocking(floor, Song(124f, 7u));
        var b = new ShowBlocking(floor, Song(124f, 7u));
        var rng = new Random(3);
        var seq = Enumerable.Range(0, 1500).Select(i => a.At(i * 0.25)).ToArray();
        for (int i = 0; i < 1500; i++)
        {
            int k = rng.Next(1500);
            Assert.Equal(seq[k], b.At(k * 0.25));
        }
    }

    [Fact]
    public void GetsAboutPlaysToTheLensAQuarterAtMostAndJumpsOnDrops()
    {
        var floor = End(26f, 16f);
        int walked = 0, jumps = 0, moves = 0;
        var seen = new HashSet<StageMove>();
        for (uint seed = 1; seed <= 40; seed++)
        {
            var song = Song(120f, seed * 131u);
            var plan = new ShowBlocking(floor, song);
            float left = 0f, right = 0f, far = 0f;
            int lens = 0;
            StageMove move = StageMove.Dance;
            double since = 0;
            for (double beat = 0; beat < plan.Beats; beat += 0.25)
            {
                var s = plan.At(beat);
                left = MathF.Min(left, s.X);
                right = MathF.Max(right, s.X);
                far += s.Speed * 0.125f;
                if (s.ToCamera > 0f) lens++;
                if (s.Move != move)
                {
                    // held two bars unless a one-shot cut it or it is one
                    move = s.Move;
                    since = beat;
                    moves++;
                    seen.Add(move);
                }
            }
            Assert.True(song.Ballad || left < -4f && right > 4f, $"seed {seed} stayed between {left:F1} and {right:F1}");
            Assert.InRange(lens / (plan.Beats * 4.0), 0.0, 0.27);
            walked += (int)far;
            foreach (double d in song.Drops.Where(d => d >= 8 && d < plan.Beats - 16))
                if (plan.At(d + 0.1).Move == StageMove.JumpOnDrop) jumps++;
        }
        Assert.True(walked / 40 > 40, $"walked {walked / 40} m a song");
        Assert.True(jumps > 20, $"{jumps} jumps");
        Assert.True(seen.Count > 18, string.Join(",", seen));
    }

    [Fact]
    public void FeetLandOnTheStepGridAndNeverSlide()
    {
        foreach (var (_, plan, bpm) in Plans().Where((_, i) => i % 3 == 0))
        {
            double sb = plan.StepBeats;
            var last = StageFeet.At(plan, 0, sb);
            double dt = sb / 40.0;
            for (double beat = dt; beat < Math.Min(plan.Beats, 200.0); beat += dt)
            {
                var feet = StageFeet.At(plan, beat, sb);
                foreach (var (now, was, parity) in new[] { (feet.Right, last.Right, 0), (feet.Left, last.Left, 1) })
                {
                    if (now.Planted && was.Planted)
                        Assert.True(MathF.Abs(now.X - was.X) + MathF.Abs(now.Z - was.Z) < 1e-4f, $"slid at {beat:F2}");
                    if (now.Planted && !was.Planted)
                    {
                        // it came down on a step of its own parity
                        double u = beat / sb;
                        Assert.True(u - Math.Floor(u) < 0.05, $"landed off the beat at {u:F2}");
                        Assert.Equal(parity, (int)((long)Math.Floor(u) % 2));
                        Assert.True(MathF.Abs(now.X - was.X) + MathF.Abs(now.Z - was.Z) < 0.05f, $"snapped at {beat:F2}");
                    }
                }
                last = feet;
            }
        }
    }

    [Fact]
    public void ACatchUpWalkStaysBetweenItsEnds()
    {
        var floor = End(48f, 16f);
        var plan = new ShowBlocking(floor, Song(128f, 11u));
        for (double to = 8.0; to < plan.Beats; to += 13.0)
        {
            var from = plan.At(2.0) with { X = -20f, Z = -0.45f, Vx = 1.1f, Vz = 0.6f };
            var walk = new StageCatchUp(from, to, plan, 128f, floor);
            var end = walk.At(walk.Until);
            for (double beat = to; beat < walk.Until; beat += 0.1)
            {
                var s = walk.At(beat);
                Assert.InRange(s.Z, MathF.Min(from.Z, end.Z) - 0.1f, MathF.Max(from.Z, end.Z) + 0.1f);
                Assert.InRange(s.X, MathF.Min(from.X, end.X) - 0.1f, MathF.Max(from.X, end.X) + 0.1f);
            }
        }
    }

    [Fact]
    public void CatchesUpAfterASeekWithoutAJump()
    {
        var floor = End(30f, 16f);
        var plan = new ShowBlocking(floor, Song(128f, 11u));
        for (double to = 8.0; to < plan.Beats; to += 33.0)
        {
            var from = plan.At(2.0);
            var walk = new StageCatchUp(from, to, plan, 128f, floor);
            var last = walk.At(to);
            Assert.Equal(from.X, last.X, 3);
            for (double beat = to; beat < walk.Until + 4.0; beat += 0.04)
            {
                var s = walk.At(beat);
                Assert.True(MathF.Abs(s.X - last.X) + MathF.Abs(s.Z - last.Z) < 0.08f, $"jumped at {beat:F1} after a seek to {to}");
                last = s;
            }
        }
    }

    // the walk back to the plan must not cross the crowd (a catwalk's lip) nor the band, on any layout
    [Fact]
    public void ACatchUpWalkNeverLeavesTheFloor()
    {
        var rng = new Random(5);
        foreach (var floor in Floors())
        {
            var plan = new ShowBlocking(floor, Song(128f, 11u));
            var other = new ShowBlocking(floor, Song(128f, 912u));
            for (int i = 0; i < 400; i++)
            {
                double beat = rng.NextDouble() * (plan.Beats - 80.0);
                var from = other.At(rng.NextDouble() * other.Beats);
                var walk = new StageCatchUp(from, beat, plan, 128f, floor);
                for (double b = beat; b < walk.Until + 1.0; b += 0.1)
                {
                    var s = walk.At(b);
                    Assert.True(floor.OnDeck(s.X, s.Z) && floor.Clear(s.X, s.Z),
                        $"{s.X:F2}, {s.Z:F2} from {from.X:F2}, {from.Z:F2} on {floor.Width}x{floor.Depth} catwalk {floor.Catwalk}");
                }
            }
        }
    }

    [Fact]
    public void TheBounceGrowsWithTheTempoAndStaysHumanWhenVeryFast()
    {
        Assert.Equal(0f, StageBounce.Height(60f));
        Assert.Equal(0f, StageBounce.Height(100f));
        float last = 0f, top = 0f;
        bool falling = false;
        for (float bpm = 100f; bpm <= 220f; bpm += 0.5f)
        {
            float h = StageBounce.Height(bpm), w = MathF.Tau * bpm / 60f;
            Assert.InRange(h, 0f, StageBounce.MaxHeight);
            Assert.True(h / 2f * w * w <= StageBounce.MaxAccel + 0.01f, $"{h / 2f * w * w:F1} m/s^2 at {bpm}");
            Assert.True(MathF.Abs(h - last) < 0.001f, $"a step at {bpm}: {last} to {h}");
            if (h < last - 1e-6f) falling = true;
            else if (h > last + 1e-6f) Assert.False(falling, $"up again at {bpm}");
            top = MathF.Max(top, h);
            last = h;
        }
        Assert.Equal(StageBounce.MaxHeight, top, 3);
        Assert.InRange(StageBounce.Height(150f), 0.045f, 0.05f);
        Assert.InRange(StageBounce.Height(174f), 0.04f, 0.05f);
        Assert.InRange(StageBounce.Height(190f), 0.03f, 0.04f);
    }

    [Fact]
    public void TheBounceIsLowOnTheBeatAndSmallInAVerse()
    {
        Assert.Equal(1f, StageBounce.Dip(12.0), 4);
        Assert.Equal(0f, StageBounce.Dip(12.5), 4);
        Assert.Equal(1f, StageBounce.Dip(-3.0), 4);
        Assert.True(StageBounce.Push(ShowSection.Calm, false) < StageBounce.Push(ShowSection.Groove, false));
        Assert.True(StageBounce.Push(ShowSection.Groove, false) < StageBounce.Push(ShowSection.Chorus, false));
        Assert.True(StageBounce.Push(ShowSection.Chorus, true) < StageBounce.Push(ShowSection.Groove, false));

        var floor = End(26f, 16f);
        double Mean(ShowSection kind, float bpm, float felt = 0f)
        {
            var kinds = Enumerable.Repeat(kind, 64).ToArray();
            var plan = new ShowBlocking(floor, new StageSong(bpm, kinds, new float[64], Array.Empty<double>(), false, false, 9u, felt));
            return Enumerable.Range(0, 1000).Average(i => plan.BounceAt(i * 0.25));
        }
        Assert.True(Mean(ShowSection.Groove, 160f) < 0.6 * Mean(ShowSection.Chorus, 160f));
        Assert.Equal(0.0, Mean(ShowSection.Chorus, 90f));
        // a grid at half the heard tempo bounces for the heard one, on every kick
        Assert.True(Mean(ShowSection.Chorus, 85f, 170f) > 0.02);
        var half = new ShowBlocking(floor, new StageSong(85f, new[] { ShowSection.Chorus }, new float[1], Array.Empty<double>(), false, false, 1u, 170f));
        Assert.Equal(1f, half.DipAt(0.5), 4);
    }

    [Fact]
    public void TheBounceEasesAcrossSectionsAndMoves()
    {
        foreach (var (_, plan, bpm) in Plans())
        {
            float last = plan.BounceAt(0.0);
            for (double beat = 0.0; beat < plan.Beats; beat += 0.05)
            {
                float h = plan.BounceAt(beat);
                Assert.True(MathF.Abs(h - last) < 0.006f, $"{last:F3} to {h:F3} at {beat:F2}, {bpm} bpm");
                last = h;
            }
        }
    }
}
