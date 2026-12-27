using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UnitSport.Concert;
using UnitSport.Terrain.Stadiums;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The safe zones round what stands on the deck (#2597): on every stage layout, nobody of the show is planned into one.</summary>
public class StageZonesTests
{
    private static readonly StadiumSpec[] Venues =
    {
        StadiumCatalog.Geneva, StadiumCatalog.Wankdorf, StadiumCatalog.StJakobPark, StadiumCatalog.Letzigrund, StadiumCatalog.Kybunpark,
        StadiumCatalog.Swissporarena, StadiumCatalog.StockhornArena, StadiumCatalog.Tourbillon, StadiumCatalog.Tuiliere,
    };

    private static IEnumerable<(ConcertEvent Event, StagePlan Plan)> Stages()
    {
        var had = new Dictionary<StageLayout, int>();
        foreach (var venue in Venues)
            for (int seed = 1; seed <= 24; seed++)
            {
                var e = ConcertPlanner.Plan(venue, seed);
                had.TryGetValue(e.Layout, out int n);
                if (n >= 8) continue;
                had[e.Layout] = n + 1;
                yield return (e, new StagePlan(e));
            }
        Assert.Equal(Enum.GetValues<StageLayout>().Length, had.Count);
    }

    /// <summary>The floor as <c>ConcertPerformers.FloorOf</c> makes it for a three-strong show.</summary>
    private static StageFloor Floor(ConcertEvent e, StagePlan plan, out (float X, float Z, float Roam)[] dancers)
    {
        float z = e.Layout == StageLayout.Center ? 0f : -e.Depth * 0.35f;
        dancers = new[] { StageZones.Settle(plan.SafeZones, -3.5f, z, 1.7f), StageZones.Settle(plan.SafeZones, 3.5f, z, 1.7f) };
        var home = StageZones.Settle(plan.SafeZones, 0f, z, 0f);
        var areas = dancers.Select(d => new StageArea(d.X, d.Z, d.Roam, d.Roam * 0.55f, true)).ToArray();
        return StageFloor.Of(e, areas, home.X, home.Z, plan.SafeZones);
    }

    private static StageSong Song(float bpm, uint seed)
    {
        var rng = new Random((int)seed);
        var kinds = new ShowSection[64];
        var sung = new float[64];
        var drops = new List<double>();
        var form = new[] { ShowSection.Calm, ShowSection.Groove, ShowSection.Chorus, ShowSection.Peak };
        var kind = ShowSection.Calm;
        for (int b = 0; b < 64; b++)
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

    private static string Nearest(SafeZone[] zones, float x, float z)
    {
        var s = zones.MinBy(s => s.Off(x, z));
        return $"{s.Off(x, z) + s.R:F2} m from {s.Kind} {s.Fixture}";
    }

    [Fact]
    public void TheLeadIsNeverPlannedIntoAZoneAndStillGetsToTheFrontAndTheBStage()
    {
        var front = new Dictionary<StageLayout, int>();
        int bStage = 0, thrusts = 0;
        foreach (var (e, plan) in Stages())
        {
            var floor = Floor(e, plan, out _);
            Assert.NotEmpty(plan.SafeZones);
            for (uint seed = 1; seed <= 6; seed++)
            {
                float bpm = new[] { 72f, 96f, 120f, 140f, 172f, 128f }[seed - 1];
                var walk = new ShowBlocking(floor, Song(bpm, seed * 977u));
                double dt = bpm / 60.0 * 0.02;
                float maxZ = float.MinValue, maxOut = 0f;
                var last = walk.At(-4.0);
                for (double beat = -4.0; beat < walk.Beats + 8.0; beat += dt)
                {
                    var s = walk.At(beat);
                    Assert.True(StageZones.Free(plan.SafeZones, s.X, s.Z, StageZones.Body - 0.02f),
                        $"{e.Layout} {e.Width:F0}x{e.Depth:F0} at beat {beat:F1}: {s.X:F2}, {s.Z:F2}, {Nearest(plan.SafeZones, s.X, s.Z)}");
                    Assert.True(floor.OnDeck(s.X, s.Z) && floor.Clear(s.X, s.Z), $"{e.Layout} off the floor at {beat:F1}: {s.X:F2}, {s.Z:F2}, front {floor.Front:F2}");
                    walk.HeightAt(beat, out bool air);
                    if (!air) Assert.True(s.Speed <= 1.75f && s.Speed / s.StepsPerSecond <= ShowBlocking.StepForward + 0.01f, $"too fast at {beat:F1}");
                    Assert.True(Vector2.Distance(new(s.X, s.Z), new(last.X, last.Z)) <= (air ? 0.12f : 0.04f), $"jumped at {beat:F1}");
                    last = s;
                    maxZ = MathF.Max(maxZ, s.Z);
                    maxOut = MathF.Max(maxOut, MathF.Max(MathF.Abs(s.X), MathF.Abs(s.Z)));
                }
                bool atFront = floor.Round ? maxOut > floor.Rim - 0.4f : maxZ > floor.Front - 0.5f;
                front[e.Layout] = front.GetValueOrDefault(e.Layout) + (atFront ? 1 : 0);
                if (floor.Catwalk > 0f) { thrusts++; if (maxZ > floor.Catwalk + 0.5f) bStage++; }
                // a seek to anywhere: the walk back to the plan keeps out too
                for (double to = 20.0; to < walk.Beats; to += 41.0)
                {
                    var caught = new StageCatchUp(walk.At(to * 0.37), to, walk, bpm, floor);
                    for (double beat = to; beat < caught.Until; beat += 0.1)
                    {
                        var s = caught.At(beat);
                        Assert.True(StageZones.Free(plan.SafeZones, s.X, s.Z, StageZones.Body - 0.1f), $"{e.Layout} catching up into {Nearest(plan.SafeZones, s.X, s.Z)}");
                    }
                }
            }
        }
        foreach (var layout in Enum.GetValues<StageLayout>())
            Assert.True(front.GetValueOrDefault(layout) >= 24, $"{layout}: at the front in {front.GetValueOrDefault(layout)} of 48 songs");
        // a chorus or a peak goes out there: as often as before the zones (8 of 48)
        Assert.True(bStage >= 8, $"the B-stage in {bStage} of {thrusts} songs");
    }

    [Fact]
    public void TheDancersRoamClearOfEveryZone()
    {
        foreach (var (e, plan) in Stages())
        {
            var floor = Floor(e, plan, out var dancers);
            float hw = floor.Round ? MathF.Min(e.Width / 2f, floor.Rim + 1f) : e.Width / 2f;
            foreach (var (x, z, roam) in dancers)
            {
                var path = new RoamPath
                {
                    MarkX = x, MarkZ = z, Roam = roam, Phase = x, MinX = -hw + 1f, MaxX = hw - 1f,
                    MinZ = floor.Round ? -hw + 1f : -e.Depth + 1f, MaxZ = floor.Round ? hw - 1f : MathF.Min(-1f, floor.Front),
                };
                for (double step = 0; step < 4000; step += 0.5)
                {
                    var s = path.At(step);
                    Assert.True(StageZones.Free(plan.SafeZones, s.X, s.Z), $"{e.Layout}: a dancer {Nearest(plan.SafeZones, s.X, s.Z)}");
                }
            }
        }
    }

    [Fact]
    public void TheOperatorsKeepTheirCameraAndThemselvesOutOfTheZones()
    {
        Span<Keepout> around = stackalloc Keepout[SteadicamWalker.MaxKeepouts];
        var techniques = Enum.GetValues<Technique>();
        foreach (var (e, plan) in Stages())
        {
            var floor = Floor(e, plan, out _);
            float hw = e.Width / 2f;
            var whole = new DeckRect(-hw, hw, floor.Round ? -hw : -e.Depth, floor.Round ? hw : 0f);
            var deck = SteadicamPlan.Behind(whole, plan.SafeZones, floor.Round);
            var keep = around[..SteadicamPlan.Around(deck, plan.SafeZones, around)].ToArray();
            Assert.True(deck.X1 - deck.X0 > 6f && deck.Z1 - deck.Z0 > 6f, $"no room left: {deck}");
            var lead = new ShowBlocking(floor, Song(120f, 977u));
            var walker = new SteadicamWalker();
            walker.Reset(SteadicamWalker.PushedOut(SteadicamPlan.Corner(deck, 1f).At, deck, keep), SteadicamPlan.Low);
            var rng = new Random(e.Seed);
            var technique = Technique.Orbit;
            for (int frame = 0; frame < 20 * 240; frame++)
            {
                double beat = frame / 20.0 * 2.0;
                var s = lead.At(beat);
                var at = new Vector2(s.X, s.Z);
                if (frame % 160 == 0) technique = techniques[rng.Next(techniques.Length)];
                var mark = (frame / 160) % 4 == 3 ? SteadicamPlan.StandBy(deck, 1f, at)
                    : SteadicamPlan.Mark(technique, ShotKind.Full, frame % 160 / 160f, 1f, at, new Vector2(MathF.Sin(s.Yaw), MathF.Cos(s.Yaw)));
                walker.Step(mark, 1f, deck, keep, 1f / 20f);
                var p = walker.At;
                var to = at - p;
                var body = to.LengthSquared() > 1e-4f ? p - Vector2.Normalize(to) * CameraSight.OperatorBack : p;
                foreach (var (who, spot) in new[] { ("the camera", p), ("the operator", body) })
                    Assert.True(StageZones.Free(plan.SafeZones, spot.X, spot.Y, 0f), $"{e.Layout}: {who} {Nearest(plan.SafeZones, spot.X, spot.Y)} at frame {frame}");
            }
        }
    }

    [Fact]
    public void ARowOpensAtTheCatwalksMouthAndKeepsItsCountAndOrder()
    {
        foreach (var (e, plan) in Stages())
        {
            if (e.Layout != StageLayout.Thrust) continue;
            var floor = Floor(e, plan, out _);
            for (float z = floor.Line; z <= -0.3f; z += 0.1f)
                Assert.True(floor.OnDeck(0f, z) && StageZones.Free(plan.SafeZones, 0f, z), $"the way to the catwalk is shut at {z:F2}: {Nearest(plan.SafeZones, 0f, z)}");
            var flames = plan.Patch.Fixtures.Where(f => f.Type.Kind == FixtureKind.Flame).ToArray();
            Assert.Equal(e.Flames, flames.Length);
            var middle = plan.StagePoint(0f, 0f, 0f);
            var across = flames.Select(f => (f.Position - middle).Dot(plan.StagePoint(1f, 0f, 0f) - middle)).ToArray();
            Assert.True(across.Zip(across.Skip(1)).All(p => p.Second > p.First), "the row is out of order");
        }
    }
}
