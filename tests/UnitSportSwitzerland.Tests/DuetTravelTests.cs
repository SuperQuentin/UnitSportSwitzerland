using System;
using System.Collections.Generic;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The duet walking the stage and dancing in canon (#3058).</summary>
public class DuetTravelTests
{
    private static StageSong Song(uint seed, float bpm = 128f, bool ballad = false)
    {
        var kinds = new ShowSection[96];
        for (int b = 0; b < kinds.Length; b++) kinds[b] = (b / 8 % 3) switch { 0 => ShowSection.Calm, 1 => ShowSection.Groove, _ => ShowSection.Chorus };
        return new StageSong(bpm, kinds, new float[96], new[] { 64.0, 160.0, 290.0 }, ballad, false, seed);
    }

    private static StageFloor Floor(bool round = false, float w = 16f, float d = 11f)
    {
        float homeZ = round ? 0f : -d * 0.35f;
        var areas = new[] { new StageArea(-3.5f, homeZ, 1.7f, 0.95f, true), new StageArea(3.5f, homeZ, 1.7f, 0.95f, true) };
        return new StageFloor(w, d, round, 0f, 0f, 0.6f, 0f, homeZ, areas) { Zones = new[] { new SafeZone(2f, -0.6f, 2f, -0.6f, 1.6f, 0, default) } };
    }

    [Theory]
    [InlineData(false, 128f, false)]
    [InlineData(false, 70f, true)]
    [InlineData(false, 174f, false)]
    [InlineData(true, 120f, false)]
    public void StationsAreClearSlowEnoughAndTheSameForTwoReaders(bool round, float bpm, bool ballad)
    {
        int moved = 0;
        float swapped = 0;
        for (uint seed = 1; seed < 30; seed++)
        {
            var floor = Floor(round, round ? 16f : 16f);
            var song = Song(seed, bpm, ballad);
            var duet = new StageDuet(song);
            var travel = new DuetTravel(duet, song, floor);
            var again = new DuetTravel(new StageDuet(song), song, floor);
            Assert.True(travel.Fits);
            float top = (ballad ? DuetTravel.BalladSpeed : DuetTravel.Speed) * 1.01f;
            var was = (Lead: travel.Spot(0, true), Partner: travel.Spot(0, false));
            const double step = 0.05;
            for (double b = step; b < 380; b += step)
            {
                var now = (Lead: travel.Spot(b, true), Partner: travel.Spot(b, false));
                Assert.Equal(now.Lead, again.Spot(b, true));
                foreach (var (a, c) in new[] { (was.Lead, now.Lead), (was.Partner, now.Partner) })
                {
                    float v = MathF.Sqrt((c.X - a.X) * (c.X - a.X) + (c.Z - a.Z) * (c.Z - a.Z)) / (float)(step * 60.0 / bpm);
                    Assert.True(v <= top, $"seed {seed}: {v:F2} m/s at {b:F2}");
                    Assert.True(floor.OnDeck(c.X, c.Z) && floor.Clear(c.X, c.Z), $"seed {seed}: off the deck at {b:F2}: {c}");
                    if (v > 0.05f)
                    {
                        moved++;
                        // standing through every glance and drop sequence
                        Assert.False(StageDuet.GlanceIn(b, b + 1.01) && duet.At(b).Eyes, $"walking at a glance, {b:F2}");
                        Assert.Equal(-1, duet.DropOver(b, b + 0.001));
                        Assert.Contains(duet.At(b).Move, new[] { StageMove.StepTouch, StageMove.Grapevine });
                    }
                }
                float apart = MathF.Sqrt(MathF.Pow(now.Lead.X - now.Partner.X, 2) + MathF.Pow(now.Lead.Z - now.Partner.Z, 2));
                Assert.InRange(apart, 1.2f, 1.6f);
                if (now.Lead.X < now.Partner.X) swapped++;
                was = now;
            }
        }
        Assert.True(moved > 5000, $"they walk: {moved}");
        // only a slow song leaves the time to go round each other
        if (bpm <= DuetTravel.SwapBpm) Assert.True(swapped > 0, "they change sides now and then");
        else Assert.Equal(0f, swapped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACanonEasesInAndOutNeverBackwardsAndTheTwoTakeTurns(bool ballad)
    {
        int cells = 0, canon = 0, lateLead = 0, lateOther = 0;
        for (uint seed = 1; seed < 60; seed++)
        {
            var song = Song(seed, 128f, ballad);
            var duet = new StageDuet(song);
            const double step = 0.02;
            (double Lead, double Other) was = (-duet.Lag(0, true), -duet.Lag(0, false));
            bool? lastLate = null;
            for (double b = step; b < duet.Cells * StageDuet.Cell; b += step)
            {
                float lead = duet.Lag(b, true), other = duet.Lag(b, false);
                Assert.True(lead == 0f || other == 0f);
                foreach (var (lag, before) in new[] { (lead, was.Lead), (other, was.Other) })
                {
                    double rate = (b - lag - before) / step;
                    Assert.InRange(rate, 0.15, 1.85);
                    Assert.InRange(Math.Abs(lag), 0f, 2f);
                }
                if (duet.DropOver(b, b + 0.001) >= 0 || StageDuet.GlanceIn(b, b + 1.01) && duet.At(b).Look > 0f) Assert.Equal((0f, 0f), (lead, other));
                was = (b - lead, b - other);
            }
            for (int c = 0; c < duet.Cells; c++)
            {
                cells++;
                float lead = duet.Lag(c * 8 + 4, true), other = duet.Lag(c * 8 + 4, false);
                if (lead == 0f && other == 0f) continue;
                canon++;
                bool leadLate = lead > 0f || other < 0f;
                if (leadLate) lateLead++; else lateOther++;
                Assert.NotEqual(lastLate, leadLate);
                lastLate = leadLate;
                Assert.Equal((0f, 0f), (duet.Lag(c * 8, true) + duet.Lag(c * 8 + 7.9999, true), duet.Lag(c * 8, false) + duet.Lag(c * 8 + 7.9999, false)), new Near());
            }
        }
        float share = canon / (float)cells;
        Assert.InRange(share, ballad ? 0.08f : 0.22f, ballad ? 0.2f : 0.4f);
        Assert.True(lateLead > canon / 3 && lateOther > canon / 3, $"{lateLead} {lateOther}");
    }

    private sealed class Near : IEqualityComparer<(float, float)>
    {
        public bool Equals((float, float) a, (float, float) b) => Math.Abs(a.Item1 - b.Item1) < 0.001f && Math.Abs(a.Item2 - b.Item2) < 0.001f;
        public int GetHashCode((float, float) x) => 0;
    }

    [Fact]
    public void APlaceIsTheChoreographysMoveShiftedOnlyByItsOwnCanon()
    {
        var song = Song(4);
        var duet = new StageDuet(song);
        var travel = new DuetTravel(duet, song, Floor());
        var lead = new DuetPlace(duet, travel, song, 0, true, false, 0);
        var other = new DuetPlace(duet, travel, song, 0, false, false, 0);
        int shifted = 0;
        for (double b = 8; b < 380; b += 0.1)
        {
            var d = duet.At(b);
            StageState a = lead.At(b), o = other.At(b);
            Assert.Equal((d.Move, d.Move), (a.Move, o.Move));
            Assert.Equal(Math.Max(0f, d.MoveBeats - duet.Lag(b, true)), a.MoveBeats);
            Assert.Equal(Math.Max(0f, d.MoveBeats - duet.Lag(b, false)), o.MoveBeats);
            if (a.MoveBeats != o.MoveBeats) shifted++;
        }
        Assert.True(shifted > 100);
    }

    [Fact]
    public void ByAPartnerWhoStaysTheLeadKeepsThePairsSide()
    {
        var song = Song(9, 85f);
        var duet = new StageDuet(song);
        // an empty deck: room to go all the way round them
        var floor = Floor() with { Areas = Array.Empty<StageArea>() };
        var travel = new DuetTravel(duet, song, floor);
        var place = new DuetPlace(duet, song, floor, 0, true, StageDuet.Beside, -4.5f, 0f, -4.5f, 0, travel);
        int left = 0;
        for (double b = 0; b < 380; b += 0.1)
        {
            var s = place.At(b);
            float apart = MathF.Sqrt(MathF.Pow(s.X, 2) + MathF.Pow(s.Z + 4.5f, 2));
            Assert.InRange(apart, 1.2f, 1.6f);
            Assert.True(s.Speed <= 1.7f, $"{s.Speed} at {b}");
            // at the start of every cell the lead is on the side of them the way has them
            if (b % 8 < 0.05) Assert.Equal(MathF.Cos(travel.Side(b)) > 0, s.X > 0f);
            if (s.X < 0f) left++;
        }
        Assert.True(left > 0, "round to the other side with the pair's way");
    }

    [Theory]
    [InlineData(128f)]
    [InlineData(70f)]
    public void ByAPartnerWhoStaysTheLeadStepsRoundThemAndComesBack(float bpm)
    {
        var song = Song(9, bpm);
        var duet = new StageDuet(song);
        var floor = Floor();
        var place = new DuetPlace(duet, song, floor, 0, true, -0.75f + StageDuet.Beside, -4.5f, -0.75f, -4.5f, 0);
        float far = 0f;
        var was = place.At(0);
        for (double b = 0.1; b < 380; b += 0.1)
        {
            var s = place.At(b);
            float apart = MathF.Sqrt(MathF.Pow(s.X + 0.75f, 2) + MathF.Pow(s.Z + 4.5f, 2));
            Assert.InRange(apart, 1.2f, 1.6f);
            Assert.True(s.Speed <= DuetTravel.Speed * 1.05f, $"{s.Speed} at {b}");
            Assert.True(floor.OnDeck(s.X, s.Z) && floor.Clear(s.X, s.Z), $"{s.X} {s.Z} at {b} {floor.OnDeck(s.X, s.Z)}");
            if (StageDuet.GlanceIn(b, b + 0.01) && duet.At(b).Eyes) Assert.Equal(0f, s.Speed, 2);
            far = MathF.Max(far, MathF.Abs(s.Z + 4.5f));
        }
        Assert.True(far > 0.6f, $"round them: {far}");
    }
}
