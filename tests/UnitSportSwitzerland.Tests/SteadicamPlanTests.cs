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
                    Assert.True(v.Length() <= RigMotion.Limits(RigKind.Steadicam).Move.Speed, $"{v.Length()} m/s");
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

    private static readonly DeckRect Wide = new(-10, 10, -12, 0);

    /// <summary>The nearest the operator's body comes to <paramref name="at"/>, whichever way they are turned with their lens at <paramref name="lens"/>.</summary>
    private static float Body(Vector2 lens, Vector2 at)
    {
        float near = float.MaxValue;
        for (int i = 0; i < 32; i++)
        {
            var ahead = new Vector2(MathF.Cos(i * MathF.Tau / 32), MathF.Sin(i * MathF.Tau / 32));
            var right = new Vector2(-ahead.Y, ahead.X);
            near = MathF.Min(near, Vector2.Distance(lens - ahead * CameraSight.OperatorBack - right * CameraSight.OperatorAside, at));
        }
        return near;
    }

    /// <summary>One walker among people: each frame the keep-outs as the cameras make them; asserts the bodies apart, the pace and the pull.</summary>
    private static (Vector2 End, int Turns) Walk(SteadicamWalker walker, Vector2 goal, Func<float, Person[]> people, float seconds)
    {
        const float Dt = 1f / 60f;
        var keep = new Keepout[SteadicamWalker.MaxKeepouts];
        // what the show sees is the camera following the walker, braking in its box, as CameraRig does
        var camera = new Follower();
        camera.Reset(new(walker.At.X, 0f, walker.At.Y));
        var lens = SteadicamPlan.Lens(Wide);
        var box = (new System.Numerics.Vector3(lens.X0, -1f, lens.Z0), new System.Numerics.Vector3(lens.X1, 1f, lens.Z1));
        var last = walker.At;
        var pace = Vector2.Zero;
        int turns = 0, way = 0;
        for (float t = 0f; t < seconds; t += Dt)
        {
            var who = people(t);
            int n = 0;
            foreach (var p in who) SteadicamWalker.Near(keep, ref n, new Keepout(p.At, SteadicamPlan.Clear), walker.At);
            walker.Step(new SteadicamMark(goal, 1.55f), 0f, Wide, keep.AsSpan(0, n), Dt, default, who);
            camera.Follow(new(walker.At.X, 0f, walker.At.Y), RigMotion.Limits(RigKind.Steadicam).Move, Dt, false, box);
            var seen = new Vector2(camera.Value.X, camera.Value.Z);
            foreach (var p in who)
                Assert.True(Body(seen, p.At) >= 0.45f, $"{Body(seen, p.At):F3} m between the operator and somebody at {t:F2} s, camera {Vector2.Distance(seen, p.At):F3}, walker {Vector2.Distance(walker.At, p.At):F3}");
            var v = (seen - last) / Dt;
            Assert.True(v.Length() <= RigMotion.Limits(RigKind.Steadicam).Move.Speed, $"{v.Length():F2} m/s at {t:F2} s");
            if (t > 0f) Assert.True((v - pace).Length() / Dt <= RigMotion.Limits(RigKind.Steadicam).Move.Accel * 1.1f, $"a jerk of {(v - pace).Length() / Dt:F1} m/s2 at {t:F2} s");
            // side to side: how often the way across turns round
            int s = v.X > 0.3f ? 1 : v.X < -0.3f ? -1 : 0;
            if (s != 0 && way != 0 && s != way) turns++;
            if (s != 0) way = s;
            (last, pace) = (seen, v);
        }
        return (walker.At, turns);
    }

    private static SteadicamWalker At(Vector2 at)
    {
        var walker = new SteadicamWalker();
        walker.Reset(at, 1.55f);
        return walker;
    }

    [Fact]
    public void RoundAPlayerStandingInTheWayBodyAndAll()
    {
        var player = new[] { new Person(new(0f, -6f), default) };
        var (end, turns) = Walk(At(new(-6f, -6f)), new(6f, -6f), _ => player, 14f);
        Assert.True(Vector2.Distance(end, new(6f, -6f)) < 0.3f, $"stopped at {end}");
        Assert.True(turns <= 1, $"{turns} turns back");
    }

    [Fact]
    public void TheyStepAsideForOneWalkingStraightAtThemAndComeBack()
    {
        foreach (float off in new[] { 0f, 0.3f, -0.6f })
        {
            var mark = new Vector2(off, -6f);
            var (end, turns) = Walk(At(mark), mark, t => new[] { new Person(new(0f, t < 7.5f ? -11f + 1.4f * t : -0.5f), new(0f, t < 7.5f ? 1.4f : 0f)) }, 12f);
            Assert.True(Vector2.Distance(end, mark) < 0.3f, $"not back: {end}");
            Assert.True(turns <= 1, $"{turns} turns back, {off}");
        }
    }

    [Fact]
    public void TheyDoNotCutAcrossOneWalkingPast()
    {
        // somebody walks along z = -6; the operator's way to their mark crosses that line, meeting them sooner or later (#2597, concert 5)
        foreach (float speed in new[] { 0.6f, 1f, 1.4f })
            for (float from = 0.5f; from <= 6f; from += 0.25f)
            {
                var mark = new Vector2(-1f, -10f);
                var (end, _) = Walk(At(new(0f, -2f)), mark, t => new[] { new Person(new(from - speed * t, -6f), new(-speed, 0f)) }, 16f);
                Assert.True(Vector2.Distance(end, mark) < 0.3f, $"stopped at {end}, {from} at {speed}");
            }
    }

    [Fact]
    public void AmongSeveralPeople()
    {
        for (int seed = 0; seed < 40; seed++)
        {
            var rng = new Random(seed);
            var people = new List<Person>();
            while (people.Count < 6)
            {
                var p = new Vector2((float)rng.NextDouble() * 12f - 6f, -2f - (float)rng.NextDouble() * 8f);
                if (people.TrueForAll(o => Vector2.Distance(o.At, p) > 2.4f)) people.Add(new Person(p, default));
            }
            var all = people.ToArray();
            var (end, _) = Walk(At(new(-9f, -6f)), new(9f, -6f), _ => all, 25f);
            Assert.True(Vector2.Distance(end, new(9f, -6f)) < 0.4f, $"seed {seed}: stopped at {end}");
        }
    }

    [Fact]
    public void WalledInTheyWaitAndWalkThroughNobody()
    {
        // a row of people from edge to edge between them and their mark
        var row = new List<Person>();
        for (float z = -12f; z <= 0.01f; z += 1.5f) row.Add(new Person(new(0f, z), default));
        var all = row.ToArray();
        var walker = At(new(-6f, -6f));
        var (end, turns) = Walk(walker, new(6f, -6f), _ => all, 20f);
        Assert.True(end.X < -0.6f && end.X > -3f, $"at {end}");
        Assert.True(walker.Velocity.Length() < 0.05f && turns == 0, $"not at rest: {walker.Velocity}, {turns}");
    }

    [Fact]
    public void TheirFeetStayOnTheDeckAtEveryEdge()
    {
        var whole = new DeckRect(-10, 10, -12, 0);
        var walk = SteadicamPlan.Behind(whole, default, false);
        var lens = SteadicamPlan.Lens(walk);
        var box = (new System.Numerics.Vector3(lens.X0, -1f, lens.Z0), new System.Numerics.Vector3(lens.X1, 1f, lens.Z1));
        var walker = At(new(0f, -6f));
        var camera = new Follower();
        camera.Reset(new(0f, 0f, -6f));
        // marks past every edge and corner, changed while still on the way there at a run
        var marks = new[] { new Vector2(-30, -6), new(30, -6), new(0, 9), new(0, -30), new(-30, 9), new(30, -30), new(30, 9), new(-30, -30) };
        const float Dt = 1f / 60f;
        // the furthest an ankle gets from the lens: behind and aside, and a stride
        const float Feet = 0.95f;
        for (int frame = 0; frame < 60 * 120; frame++)
        {
            var mark = marks[frame / 450 % marks.Length];
            walker.Step(new SteadicamMark(mark, 1.55f), 0.2f, walk, default, Dt);
            camera.Follow(new(walker.At.X, 0f, walker.At.Y), RigMotion.Limits(RigKind.Steadicam).Move, Dt, false, box);
            var p = new Vector2(camera.Value.X, camera.Value.Z);
            Assert.True(p.X - whole.X0 >= Feet && whole.X1 - p.X >= Feet && p.Y - whole.Z0 >= Feet && whole.Z1 - p.Y >= Feet, $"the camera at {p}, frame {frame}");
        }
    }

    [Fact]
    public void MoreThanThereIsRoomForLosesOnlyTheFarthest()
    {
        var keep = new Keepout[SteadicamWalker.MaxKeepouts];
        int n = 0;
        for (int i = 60; i > 0; i--) SteadicamWalker.Near(keep, ref n, new Keepout(new(i, 0f), 1f), Vector2.Zero);
        Assert.Equal(keep.Length, n);
        for (int i = 0; i < n; i++) Assert.Equal(i + 1f, keep[i].At.X);
    }
}
