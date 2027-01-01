using System;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>What a lift's stations and pylons are made of (#3383, R3): nothing stands where carriers and riders pass.</summary>
public class LiftPartsTests
{
    private static string Osm(RopewayKind kind) => kind switch
    {
        RopewayKind.CableCar => "cable_car", RopewayKind.Gondola => "gondola", RopewayKind.Chair => "chair_lift", RopewayKind.TBar => "t-bar", _ => "rope_tow",
    };

    private static RopewayLine Line(RopewayKind kind, int seats, bool? detachable)
    {
        var line = new RopewayLine(kind == RopewayKind.CableCar ? RopewayKind.Gondola : kind, [2600000, 2600000, 2600000, 2600000], [1130000, 1130150, 1130450, 1130600], [1500, 1530, 1580, 1600]);
        line.Apply(new RopewayInfo(2600000, 1130000, 2600000, 1130600, Osm(kind), 0, seats, detachable, "") { Ground0 = 1494, Ground1 = 1594 });
        return line;
    }

    public static TheoryData<RopewayKind, int, bool?, bool, float> Stations()
    {
        var data = new TheoryData<RopewayKind, int, bool?, bool, float>();
        foreach (var (kind, seats, detachable) in new (RopewayKind, int, bool?)[]
            { (RopewayKind.Chair, 1, false), (RopewayKind.Chair, 2, false), (RopewayKind.Chair, 4, true), (RopewayKind.Chair, 8, true), (RopewayKind.Gondola, 8, null), (RopewayKind.CableCar, 60, null), (RopewayKind.TBar, 2, null), (RopewayKind.RopeTow, 1, null) })
            foreach (bool top in new[] { false, true })
                foreach (float slope in new[] { 0f, -0.25f })
                    data.Add(kind, seats, detachable, top, slope);
        return data;
    }

    /// <summary>The cable cars with no room outside their tracks: a platform between them, or one cabin alone.</summary>
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    public void ACableCarShortOfRoomHasAPlatformOneCanStepFrom(bool island, int? only)
    {
        var line = Line(RopewayKind.CableCar, 60, null);
        line.Apply(new RopewayInfo(2600000, 1130000, 2600000, 1130600, "cable_car", 0, 60, null, "") { Ground0 = 1494, Ground1 = 1594, Island = island, Only = only });
        foreach (bool top in new[] { false, true })
            foreach (float slope in new[] { 0f, -0.25f })
            {
                var plan = LiftStationPlan.Of(line, top);
                float Ground(float r, float u) => Math.Min(0, slope * Math.Abs(r));
                var parts = LiftStationParts.Build(plan, Ground);
                var walks = plan.Walks(Ground);
                foreach (var p in parts)
                    if (p.Box.End.Y >= plan.Floor + 0.1f && p.Box.Position.Y <= plan.Cable - 0.1f)
                        Assert.False(LiftStationParts.Swept(plan, Under(p)), $"{p.Shape} {p.Surface} {p.Box} top={top} slope={slope}");
                // from the way in to every cabin, and to the way out, nothing solid at a person's height
                var way = plan.WayOut!.Value;
                foreach (var s in plan.Loading.Select(b => b.Stand).Append(plan.Queue!.Head).Append(plan.Queue.Back(0.8f)).Append(way))
                {
                    float y = plan.Height(walks, s, Ground);
                    Assert.DoesNotContain(parts, p => p.Solid && p.Box.End.Y > y + 0.3f && p.Box.Position.Y < y + 1.8f && Under(p).Contains(s.Right, s.Up, 0.2f));
                    // on the ground, or on something as high
                    if (Math.Abs(Ground(s.Right, s.Up) - y) > 0.1f) Assert.Contains(parts, p => p.Solid && Under(p).Contains(s.Right, s.Up) && p.Box.End.Y > y - 0.05f && p.Box.End.Y < y + 0.3f);
                }
            }
    }

    /// <summary>
    /// A station worked out where the terrain may not be asked, its questions answered in between, is the one built on the terrain
    /// itself, and few rounds do.
    /// </summary>
    [Theory, MemberData(nameof(Stations))]
    public void AStationBuiltFromAnswersIsTheOneBuiltOnTheTerrain(RopewayKind kind, int seats, bool? detachable, bool top, float slope)
    {
        var plan = LiftStationPlan.Of(Line(kind, seats, detachable), top);
        float Terrain(float r, float u) => slope * Math.Abs(r) + 0.7f * MathF.Sin(r * 0.31f + u * 0.17f) - 0.4f;
        foreach (bool covered in new[] { false, true })
        {
            var ground = new LiftGround();
            var parts = LiftStationParts.Build(plan, ground.At, covered);
            int rounds = 1;
            for (; ground.Asked.Count > 0; rounds++)
            {
                Assert.True(rounds < 30, $"still {ground.Asked.Count} questions after {rounds} rounds");
                while (ground.Answer(Terrain)) { }
                parts = LiftStationParts.Build(plan, ground.At, covered);
            }
            Assert.Equal(LiftStationParts.Build(plan, Terrain, covered), parts);
        }
    }

    private static LiftRect Under(in LiftPart p) => LiftRect.Between(p.Box.Position.X, -p.Box.Position.Z, p.Box.End.X, -p.Box.End.Z);

    [Theory, MemberData(nameof(Stations))]
    public void NothingStandsInTheCarriersWay(RopewayKind kind, int seats, bool? detachable, bool top, float slope)
    {
        var plan = LiftStationPlan.Of(Line(kind, seats, detachable), top);
        var parts = LiftStationParts.Build(plan, (r, u) => Math.Min(0, slope * Math.Abs(r)));
        Assert.NotEmpty(parts);
        foreach (var p in parts)
        {
            if (p.Box.End.Y < plan.Floor + 0.1f || p.Box.Position.Y > plan.Cable - 0.1f) continue;
            Assert.False(LiftStationParts.Swept(plan, Under(p)), $"{p.Shape} {p.Surface} {p.Box} of the {kind}'s {(top ? "top" : "bottom")}");
        }
    }

    [Theory, MemberData(nameof(Stations))]
    public void PeopleStandOnThePlatformAndNotInsideAnything(RopewayKind kind, int seats, bool? detachable, bool top, float slope)
    {
        var plan = LiftStationPlan.Of(Line(kind, seats, detachable), top);
        var parts = LiftStationParts.Build(plan, (r, u) => Math.Min(0, slope * Math.Abs(r)));
        foreach (var berth in plan.Loading.Concat(plan.Unloading))
        {
            var s = berth.Stand;
            if (!plan.Graded)
            {
                // on the snow as it lies: nothing is built there
                Assert.DoesNotContain(parts, p => p.Solid && p.Box.Position.Y < 1.8f && Under(p).Contains(s.Right, s.Up, 0.2f));
                continue;
            }
            Assert.Contains(parts, p => p.Solid && p.Box.End.Y <= s.Y + 0.1f && p.Box.End.Y > s.Y - 0.25f && Under(p).Contains(s.Right, s.Up));
            Assert.DoesNotContain(parts, p => p.Solid && p.Box.End.Y > s.Y + 0.3f && p.Box.Position.Y < s.Y + 1.8f && Under(p).Contains(s.Right, s.Up, 0.2f));
        }
    }

    /// <summary>On a hillside (#3383): a deck is walled down into the ground everywhere, and none stands where the ground will do.</summary>
    [Theory]
    [InlineData(RopewayKind.Chair, 4)]
    [InlineData(RopewayKind.Gondola, 8)]
    [InlineData(RopewayKind.CableCar, 60)]
    public void DecksStandOnTheGroundAndOnlyWhereItFallsAway(RopewayKind kind, int seats)
    {
        foreach (bool top in new[] { false, true })
            foreach (int turn in new[] { 0, 1, 2 })
                foreach (float slope in new[] { 0.02f, 0.2f, 0.4f })
                {
                    var line = Line(kind, seats, null);
                    line.Apply(new RopewayInfo(2600000, 1130000, 2600000, 1130600, Osm(kind), 0, seats, null, "") { Ground0 = 1494, Ground1 = 1594, Turn0 = turn, Turn1 = turn });
                    var plan = LiftStationPlan.Of(line, top);
                    // falling away all round
                    float Ground(float r, float u) => -slope * MathF.Sqrt(r * r + u * u);
                    var parts = LiftStationParts.Build(plan, Ground);
                    foreach (var p in parts.Where(p => p.Surface == LiftSurface.Concrete && p.Shape == LiftShape.Box && p.Solid))
                    {
                        var at = Under(p);
                        Assert.True(p.Box.Position.Y < Math.Min(Ground(at.Right0, at.Up0), Ground(at.Right1, at.Up1)), $"{kind} {turn} {slope}: a foot in the air, {p.Box}");
                    }
                    foreach (var walk in plan.Walks(Ground))
                    {
                        if (slope < 0.05f) Assert.True(walk.Highest < 1, $"{kind} {turn}: a deck {walk.Highest} m high on level ground");
                        if (walk.Leads) Assert.True(walk.Places[^1].Y - walk.Places[^1].High < 0.06f, $"{kind} {turn} {slope}: it ends in the air");
                    }
                }
    }

    [Theory]
    [InlineData(RopewayKind.Chair, 2, 6)]
    [InlineData(RopewayKind.Chair, 6, 14)]
    [InlineData(RopewayKind.Gondola, 8, 20)]
    [InlineData(RopewayKind.Gondola, 8, 45)]
    [InlineData(RopewayKind.CableCar, 60, 30)]
    [InlineData(RopewayKind.CableCar, 60, 70)]
    [InlineData(RopewayKind.TBar, 2, 7)]
    public void CarriersPassAPylon(RopewayKind kind, int seats, float drop)
    {
        var line = Line(kind, seats, null);
        float half = LiftStationPlan.Of(line, false).HalfWidth;
        foreach (var p in LiftPylon.Build(line, drop))
        {
            float top = Math.Min(p.Box.End.Y, -0.7f), low = Math.Max(p.Box.Position.Y, -line.Hang - 0.3f);
            if (top <= low) continue;
            var (left, right) = (p.Box.Position.X, p.Box.End.X);
            if (p.Shape == LiftShape.Tube)
            {
                // a leaning leg is wide apart far below: only what of it is as high as the carriers
                Vector3 along = p.At.Basis.Y * (p.Size.Y / 2), a = p.At.Origin - along, b = p.At.Origin + along;
                if (Math.Abs(b.Y - a.Y) > 0.01f)
                {
                    float X(float y) => Mathf.Lerp(a.X, b.X, Math.Clamp((y - a.Y) / (b.Y - a.Y), 0, 1));
                    float round = Math.Max(p.Size.X, p.Size.Z);
                    (left, right) = (Math.Min(X(low), X(top)) - round, Math.Max(X(low), X(top)) + round);
                }
            }
            foreach (float x in new[] { 0f, -line.Side })
                Assert.False(left < x + half && right > x - half, $"{p.Shape} {p.Surface} {p.Box} in the way of a {kind}");
        }
    }
}
