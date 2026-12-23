using System;
using System.Collections.Generic;
using System.Numerics;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The Steadicam operators (#2597): at their marks before the cut, never into anyone, never off the deck.</summary>
public class SteadicamPlanTests
{
    private static (DeckRect Deck, Keepout[] Keep) Stage(Random rng, bool round)
    {
        float hw = 6f + (float)rng.NextDouble() * 9f, depth = 8f + (float)rng.NextDouble() * 8f;
        var deck = round ? new DeckRect(-hw, hw, -hw, hw) : new DeckRect(-hw, hw, -depth, 0f);
        var keep = new List<Keepout>();
        int n = rng.Next(1, 6);
        for (int tries = 0; keep.Count < n && tries < 200; tries++)
        {
            var p = deck.Inside(new Vector2((float)rng.NextDouble() * 2 * hw - hw, deck.Z0 + (float)rng.NextDouble() * (deck.Z1 - deck.Z0)), 1f);
            float r = rng.Next(4) == 0 ? 1.7f : SteadicamPlan.Clear;
            if (keep.TrueForAll(k => Vector2.Distance(k.At, p) > k.Radius + r + 0.2f)) keep.Add(new Keepout(p, r));
        }
        return (deck, keep.ToArray());
    }

    private static Vector2 Free(Random rng, DeckRect deck, Keepout[] keep)
    {
        for (;;)
        {
            var p = deck.Inside(new Vector2(deck.X0 + (float)rng.NextDouble() * (deck.X1 - deck.X0), deck.Z0 + (float)rng.NextDouble() * (deck.Z1 - deck.Z0)), SteadicamPlan.Edge);
            if (Array.TrueForAll(keep, k => Vector2.Distance(k.At, p) >= k.Radius + 0.05f)) return p;
        }
    }

    [Fact]
    public void OffAirOneKeepsOutOfTheViewOfTheCameraOnAirAndNeverCrossesIt()
    {
        // the camera on air 4 m in front of the singer, 1.1 m of the picture either side of them
        Vector2 lens = new(0f, 4f), lead = Vector2.Zero, mark = new(0f, 2.3f);
        var right = SteadicamPlan.OutOfView(mark, new(3f, 1f), lens, lead, 1.1f);
        var left = SteadicamPlan.OutOfView(mark, new(-3f, 1f), lens, lead, 1.1f);
        Assert.True(right.X > 0.8f && left.X < -0.8f, $"{right} {left}");
        Assert.Equal(mark.Y, right.Y, 3);
        // already out of it, and far behind the singer: left alone
        Assert.Equal(new Vector2(3f, 1f), SteadicamPlan.OutOfView(new(3f, 1f), new(3f, 1f), lens, lead, 1.1f));
        Assert.Equal(new Vector2(0f, -4f), SteadicamPlan.OutOfView(new(0f, -4f), new(3f, 1f), lens, lead, 1.1f));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThereBeforeTheCutClearAndOnTheDeck(bool round)
    {
        int late = 0, cues = 0;
        for (int seed = 0; seed < 60; seed++)
        {
            var rng = new Random(seed);
            var (deck, keep) = Stage(rng, round);
            var walker = new SteadicamWalker();
            walker.Reset(Free(rng, deck, keep), SteadicamPlan.Low);
            for (int cue = 0; cue < 8; cue++, cues++)
            {
                var mark = new SteadicamMark(Free(rng, deck, keep), SteadicamPlan.Standing);
                float way = walker.Route(mark.At, deck, keep).Length;
                // told a while ahead: the walk, and some
                float due = way / SteadicamPlan.Walk + 4f + (float)rng.NextDouble() * 4f;
                bool gone = false;
                var last = walker.At;
                var speed = Vector2.Zero;
                for (float left = due; left > 0f; left -= 1f / 60f)
                {
                    gone |= SteadicamPlan.Departs(walker.Route(mark.At, deck, keep).Length, left);
                    if (!gone) continue;
                    walker.Step(mark, left, deck, keep, 1f / 60f);
                    var v = (walker.At - last) * 60f;
                    Assert.True(v.Length() <= SteadicamPlan.Hurry * 1.05f, $"{v.Length()} m/s");
                    foreach (var k in keep)
                        Assert.True(Vector2.Distance(k.At, walker.At) >= k.Radius - 0.02f, $"seed {seed}: {Vector2.Distance(k.At, walker.At)} from a keep-out of {k.Radius}");
                    Assert.True(walker.At.X >= deck.X0 + SteadicamPlan.Edge - 0.01f && walker.At.X <= deck.X1 - SteadicamPlan.Edge + 0.01f
                        && walker.At.Y >= deck.Z0 + SteadicamPlan.Edge - 0.01f && walker.At.Y <= deck.Z1 - SteadicamPlan.Edge + 0.01f, $"off the deck at {walker.At}");
                    (last, speed) = (walker.At, v);
                }
                if (Vector2.Distance(walker.At, mark.At) > 0.3f) late++;
            }
        }
        Assert.True(late == 0, $"{late} of {cues} cues missed");
    }

    [Fact]
    public void LeftWhereTheyMayNotStandTheyWalkOut()
    {
        var deck = new DeckRect(-10, 10, -12, 0);
        var keep = new[] { new Keepout(Vector2.Zero + new Vector2(0, -6), SteadicamPlan.Clear) };
        foreach (var at in new[] { new Vector2(0.2f, -6f), new Vector2(14f, 3f) })
        {
            var walker = new SteadicamWalker();
            walker.Reset(at, 1.55f);
            var last = at;
            for (int i = 0; i < 600; i++)
            {
                walker.Step(new SteadicamMark(new Vector2(5, -3), 1.55f), 0f, deck, keep, 1f / 60f);
                Assert.True((walker.At - last).Length() * 60f <= SteadicamPlan.Hurry * 1.05f);
                last = walker.At;
            }
            Assert.True(Vector2.Distance(walker.At, new Vector2(5, -3)) < 0.3f, $"{walker.At}");
        }
    }

    [Fact]
    public void TheyWaitLowInADownstageCornerInsideItsTower()
    {
        var deck = new DeckRect(-10, 10, -12, 0);
        var right = SteadicamPlan.Corner(deck, 1);
        var left = SteadicamPlan.Corner(deck, -1);
        Assert.True(right.At.X > 7 && left.At.X < -7 && right.At.Y > -1 && right.Height < 1f);
        Assert.False(SteadicamPlan.Departs(6f, 20f));
        Assert.True(SteadicamPlan.Departs(6f, 6f));
    }

    [Fact]
    public void TheMarksGoRoundTheLead()
    {
        var lead = Vector2.Zero;
        var face = new Vector2(0, 1);
        Assert.True(SteadicamPlan.Mark(Technique.Tracking, ShotKind.Bust, 0.5f, 1, lead, face).At is { X: 0f, Y: > 1.5f });
        Assert.True(SteadicamPlan.Mark(Technique.Silhouette, ShotKind.Bust, 0.5f, 1, lead, face).At.Y < -1.5f);
        Assert.True(SteadicamPlan.Mark(Technique.OverShoulder, ShotKind.Bust, 0.5f, 1, lead, face).At.Y < -0.8f);
        var a = SteadicamPlan.Mark(Technique.Orbit, ShotKind.Full, 0f, 1, lead, face).At;
        var b = SteadicamPlan.Mark(Technique.Orbit, ShotKind.Full, 1f, 1, lead, face).At;
        Assert.True(a.X * b.X < 0 && Vector2.Distance(a, b) > 2f);
        Assert.True(SteadicamPlan.Mark(Technique.LowAngle, ShotKind.Bust, 0.5f, 1, lead, face).Height < 1f);
    }
}
