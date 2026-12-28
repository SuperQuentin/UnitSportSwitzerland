using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Trailer;

/// <summary>The sets and big effects of parts 3 to 6 in the model viewer, each held at a telling moment.</summary>
public static class KitBShowcase
{
    private static Node3D At<T>(T piece, double t) where T : Node3D, IFilmPiece
    {
        // shown once in the tree: a piece may read its own place
        piece.Show(t);
        return piece;
    }

    private static HangingCoach Coach(float tilt, double snaps = double.PositiveInfinity) =>
        new() { Tilt = _ => tilt, SnapsAt = snaps, RopeLength = 7f, Swing = 0f };

    [Showcase("Seven Gates props")]
    private static IEnumerable<(string, Func<Node3D>)> Sets()
    {
        yield return ("Coach level", () => At(Coach(0f), 1.0));
        yield return ("Coach tilted", () => At(Coach(35f), 1.3));
        yield return ("Coach nose down", () => At(Coach(90f, 0.0), 5.0));
        yield return ("Coach rope snapping", () => At(Coach(30f, 1.0), 1.25));
        yield return ("Rope", () => At(new Rope(_ => [new(-1f, 0f, 0f), new(1f, 1.6f, 0f)], 0.08f), 0));
        yield return ("Bakery cut", () => At(new BakeryCut(), 3.0));
        yield return ("Bakery cut shut", () => At(new BakeryCut(100), 0.0));
        yield return ("Drawbridge", () => At(new Drawbridge(), 0));
        foreach (var pose in new[] { DevilPose.Open, DevilPose.Point, DevilPose.Write, DevilPose.Crush })
            yield return ($"Devil hand {pose}", () => At(new DevilHand(1f, pose), 0));
        yield return ("Devil hand Crush closed", () => At(new DevilHand(12f, DevilPose.Crush) { Close = _ => 1f }, 0));
    }

    [Showcase("Seven Gates effects")]
    private static IEnumerable<(string, Func<Node3D>)> Effects()
    {
        static IReadOnlyList<(Vector3, double)> Steps(double t) =>
            [(new(-0.3f, 0f, 1.6f), 0.0), (new(0.3f, 0.1f, 0.6f), 0.3), (new(-0.3f, 0.2f, -0.4f), 0.6), (new(0.3f, 0.3f, -1.4f), 0.9)];
        yield return ("Step lights", () => At(new StepLights(Steps), 1.0));
        static LightWall Wall() => new(new Vector2(8f, 6f), 0)
        {
            Hits = [(new(-2f, 1.4f), 1.9), (new(1.6f, 2.8f), 1.75), (new(0.2f, 0.9f), 1.6)],
        };
        yield return ("White cross", () => At(new SwissCross(0, 6f), 1.0));
        yield return ("Light wall rising", () => At(Wall(), 0.08));
        yield return ("Light wall hit", () => At(Wall(), 2.0));
        static Horde Crowd() => new(300, new Vector2(16f, 30f), 3) { Speed = 5f, BurnFrom = 2.0 };
        yield return ("Horde charging", () => At(Crowd(), 0.4));
        yield return ("Horde burning", () => At(Crowd(), 2.8));
        yield return ("Horde near", () => At(new Horde(6, new Vector2(4f, 3f), 1), 0.3));
        yield return ("Rain", () => At(new Rain(new Vector3(6f, 5f, 4f), 500), 1.0));
        yield return ("Rain frozen", () => At(new Rain(new Vector3(6f, 5f, 4f), 500) { FrozenFrom = 1.0, FrozenTo = 9 }, 2.0));
        static RockSlide Slide() => new(1.0, new Vector3(-30f, 45f, 10f), Vector3.Zero, 40f);
        yield return ("Rockslide hanging", () => At(Slide(), 0.0));
        yield return ("Rockslide falling", () => At(Slide(), 2.0));
        yield return ("Rockslide heap", () => At(Slide(), 5.0));
    }
}
