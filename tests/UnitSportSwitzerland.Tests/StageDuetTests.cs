using System;
using System.Collections.Generic;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The duet's choreography and the lead's place beside the partner (#2888).</summary>
public class StageDuetTests
{
    private static StageSong Song(uint seed, double[] drops, int bars = 64, bool ballad = false, ShowSection kind = ShowSection.Chorus)
    {
        var kinds = new ShowSection[bars];
        for (int b = 0; b < bars; b++) kinds[b] = (b / 8 % 3) switch { 0 => ShowSection.Calm, 1 => ShowSection.Groove, _ => kind };
        return new StageSong(128f, kinds, new float[bars], drops, ballad, false, seed);
    }

    [Fact]
    public void IsAFunctionOfTheBeatAloneForTwoReaders()
    {
        var a = new StageDuet(Song(7, new[] { 64.0, 160.0 }));
        var b = new StageDuet(Song(7, new[] { 64.0, 160.0 }));
        var rng = new Random(1);
        var seen = new List<double>();
        for (int i = 0; i < 2000; i++) seen.Add(rng.NextDouble() * 280.0 - 8.0);
        var forward = seen.ConvertAll(a.At);
        for (int i = seen.Count - 1; i >= 0; i--) Assert.Equal(forward[i], b.At(seen[i]));
    }

    [Fact]
    public void NeverTheSameMoveTwoCellsRunningAndGentleOnABallad()
    {
        for (uint seed = 1; seed < 40; seed++)
        {
            var duet = new StageDuet(Song(seed, Array.Empty<double>(), ballad: seed % 4 == 0));
            var last = StageMove.Dance;
            for (int c = 0; c < 32; c++)
            {
                var move = duet.At(c * 8 + 1).Move;
                Assert.NotEqual(last, move);
                // (pointing out: only beside a walking cell, where a second sweep would repeat)
                if (seed % 4 == 0) Assert.Contains(move, new[] { StageMove.StepTouch, StageMove.HeadNodGroove, StageMove.ArmSweep, StageMove.PointOut });
                last = move;
            }
        }
    }

    [Fact]
    public void AWalksNeighbourNeverNodsNorRepeats()
    {
        var chorus = new ShowSection[64];
        Array.Fill(chorus, ShowSection.Chorus);
        int walks = 0;
        for (uint seed = 1; seed < 200; seed++)
        {
            // every cell from the big moves, which have no nod: one can only be the walk's doing
            var duet = new StageDuet(new StageSong(128f, chorus, new float[64], Array.Empty<double>(), false, false, seed));
            var last = StageMove.Dance;
            for (int c = 0; c < duet.Cells; c++)
            {
                var move = duet.At(c * 8 + 1).Move;
                Assert.NotEqual(StageMove.HeadNodGroove, move);
                Assert.NotEqual(last, move);
                if (duet.Travels(c)) walks++;
                last = move;
            }
        }
        Assert.True(walks > 1000, $"{walks} walking cells");
    }

    [Fact]
    public void GlancesAtTheEndOfEverySecondCell()
    {
        var duet = new StageDuet(Song(3, Array.Empty<double>()));
        for (int c = 0; c < 20; c++)
        {
            var mid = duet.At(c * 8 + 6.5);
            if (c % 2 == 0) Assert.Equal((0f, 0f, false), (mid.Face, mid.Look, mid.Eyes));
            else
            {
                Assert.True(mid.Eyes);
                Assert.Equal(StageDuet.GlanceFace, mid.Face, 3);
            }
            Assert.Equal(0f, duet.At(c * 8 + 2).Look);
        }
    }

    [Fact]
    public void ADropIsFaceToFaceWindUpJumpBounceAndClapOut()
    {
        const double d = 64;
        var duet = new StageDuet(Song(5, new[] { d }));
        Assert.Equal(0f, duet.At(d - 9).Face);
        Assert.True(duet.At(d - 5).Face >= 0.99f && duet.At(d - 5).Eyes);
        Assert.Equal(StageMove.CrouchToCrowd, duet.At(d - 3).Move);
        foreach (double b in new[] { d - 1, d, d + 2.9 }) Assert.Equal(StageMove.JumpOnDrop, duet.At(b).Move);
        Assert.Equal(1f, duet.At(d).Face);
        Assert.Equal(StageMove.Pogo, duet.At(d + 4).Move);
        int clap = 0;
        double last = 0;
        for (double b = d + 7; b < d + 20; b += 0.25)
            if (duet.At(b).Move == StageMove.OverheadClap && duet.At(b).Face < 1f) { clap++; last = duet.At(b).Face; }
        Assert.True(clap > 6 && last < 0.2, $"claps out: {clap}, {last}");
    }

    [Fact]
    public void CloseDropsDoNotOverlapAndNothingSnaps()
    {
        var duet = new StageDuet(Song(11, new[] { 40.0, 44.0, 49.0, 60.0, 72.0 }));
        float face = 0, look = 0;
        for (double b = 0; b < 120; b += 0.05)
        {
            var s = duet.At(b);
            Assert.True(Math.Abs(s.Face - face) < 0.05f && Math.Abs(s.Look - look) < 0.11f, $"a snap at {b:F2}: {face} {s.Face} {look} {s.Look}");
            Assert.True(s.MoveBeats >= 0);
            (face, look) = (s.Face, s.Look);
        }
        // 44 is too near 40 and is one drop with it; the next ones each jump
        foreach (double d in new[] { 40.0, 49.0, 60.0, 72.0 }) Assert.Equal(StageMove.JumpOnDrop, duet.At(d).Move);
    }

    [Fact]
    public void ASongWithNoDropsOrNoBarsStillDances()
    {
        Assert.NotEqual(StageMove.Dance, new StageDuet(Song(2, Array.Empty<double>())).At(100).Move);
        var none = new StageDuet(new StageSong(120f, Array.Empty<ShowSection>(), Array.Empty<float>(), Array.Empty<double>(), false, false, 1));
        Assert.NotEqual(StageMove.Dance, none.At(1000).Move);
    }

    [Fact]
    public void BothSidesTurnAlikeAndReachEachOtherWhereTheChoreographySays()
    {
        const float side = 1.5708f;
        foreach (var (face, look) in new[] { (StageDuet.GlanceFace, 1f), (1f, 1f), (0f, 0f) })
        {
            var a = StageDuet.Turn(side, face, look);
            var b = StageDuet.Turn(-side, face, look);
            Assert.Equal(a.Body, -b.Body, 4);
            Assert.Equal(a.Head, -b.Head, 4);
            if (look == 1f) Assert.True(Math.Abs(a.Body + a.Head - side) < 0.2f, $"head on the other: {a.Body + a.Head}");
            else Assert.Equal((0f, 0f), a);
        }
    }

    [Theory]
    [InlineData(16f, 11f, 0f, false)]
    [InlineData(30f, 16f, 30f, false)]
    [InlineData(20f, 20f, 0f, true)]
    public void TheLeadStandsBesideThePartnerOnClearDeck(float w, float d, float catwalk, bool round)
    {
        float homeZ = round ? 0f : -d * 0.35f;
        var areas = new[] { new StageArea(-3.5f, homeZ, 1.7f, 0.95f, true), new StageArea(3.5f, homeZ, 1.7f, 0.95f, true) };
        var floor = new StageFloor(w, d, round, catwalk, catwalk > 0 ? 12f : 0f, 0.6f, 0f, homeZ, areas)
        {
            Zones = new[] { new SafeZone(2f, -0.6f, 2f, -0.6f, 1.6f, 0, default) },
        };
        int placed = 0, asked = 0;
        for (float x = -w / 2; x <= w / 2; x += 0.5f)
            for (float z = round ? -w / 2 : -d; z <= (round ? w / 2 : catwalk > 0 ? catwalk + 8f : 0f); z += 0.5f)
            {
                if (!floor.OnDeck(x, z)) continue;
                asked++;
                if (StageDuet.Place(floor, 0f, homeZ, x, z) is not { } at) continue;
                placed++;
                Assert.True(floor.OnDeck(at.X, at.Z) && floor.Clear(at.X, at.Z), $"{x},{z}: {at}");
                Assert.Equal(StageDuet.Beside, Math.Abs(at.X - x), 3);
                Assert.True(Math.Abs(at.Z - z) < 0.01f || at.Z == floor.Front, $"the partner's depth: {z} {at.Z}");
            }
        Assert.True(placed > asked / 2, $"{placed} of {asked}");
    }
}
