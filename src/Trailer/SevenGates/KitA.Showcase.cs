using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Trailer;

// The people and the moves of parts 3 to 6 in the model viewer:
//   --models,<dir> --modelsonly "Kit A" --modelsclear --modelsyaw 180
public sealed partial class FilmFigure
{
    /// <summary><paramref name="n"/> young soldiers with faces, hair and head covers of their own, for the caller to give beats.</summary>
    internal static FilmFigure[] Soldiers(int n, int seed = 0, int white = 0)
    {
        var all = new FilmFigure[n];
        for (int i = 0; i < n; i++) all[i] = new FilmFigure(HumanMeshBuilder.Soldier(seed * 37 + i) with { White = white });
        return all;
    }

    // a move at t, seen from the front (0), a three quarter (40) and the side (90)
    private static Node3D Views(string cast, Move move, double t, FaceExpression face = FaceExpression.Neutral, float gap = 1.3f, bool shield = false, float travel = 0f)
    {
        return Strip(gap, new[] { 0f, 40f, 90f }.Select(yaw =>
        {
            var f = new FilmFigure(cast)
            {
                Shield = shield,
                Beats = travel == 0f ? [new Beat(0, Vector2.Zero, 0f, move, face, 0f)]
                    : [new Beat(0, Vector2.Zero, 0f, move, face, 0f), new Beat(10, new Vector2(0f, -travel * 10f), 0f, Move.Stand)],
            };
            f.ShieldCracked = shield && move == Move.HitFall;
            f.Show(t);
            f.Position = new Vector3(0f, 0f, travel * (float)t);
            var holder = new Node3D { RotationDegrees = new Vector3(0f, -yaw, 0f) };
            holder.AddChild(f);
            return (Node3D)holder;
        }));
    }

    private static Node3D Times(string cast, Move move, double[] at, float yaw, FaceExpression face = FaceExpression.Neutral, float gap = 1.3f, bool shield = false, float travel = 0f) =>
        Strip(gap, at.Select(t =>
        {
            var f = new FilmFigure(cast)
            {
                Shield = shield,
                Beats = travel == 0f ? [new Beat(0, Vector2.Zero, 0f, move, face, 0f)]
                    : [new Beat(0, Vector2.Zero, 0f, move, face, 0f), new Beat(10, new Vector2(0f, -travel * 10f), 0f, Move.Stand)],
            };
            f.Show(t);
            f.Position = new Vector3(0f, 0f, travel * (float)t);
            var holder = new Node3D { RotationDegrees = new Vector3(0f, -yaw, 0f) };
            holder.AddChild(f);
            return (Node3D)holder;
        }));

    // two figures facing each other or side by side, one beat each
    private static Node3D Pair(float yaw, double t, (string Cast, Move Move, Vector2 At, float Heading) a, (string Cast, Move Move, Vector2 At, float Heading) b, float travel = 0f)
    {
        var pair = new Node3D { RotationDegrees = new Vector3(0f, -yaw, 0f) };
        foreach (var (cast, move, at, heading) in new[] { a, b })
        {
            var f = new FilmFigure(cast)
            {
                Beats = [new Beat(0, at, heading, move, null, 0f), new Beat(10, at + new Vector2(0f, -travel * 10f), heading, Move.Stand)],
            };
            f.Show(t);
            f.Position = new Vector3(0f, 0f, travel * (float)t);
            pair.AddChild(f);
        }
        return pair;
    }

    [Showcase("Seven Gates moves")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseKitA()
    {
        (string, Func<Node3D>) V(string cast, Move move, double t, FaceExpression face = FaceExpression.Neutral, float gap = 1.3f, bool shield = false, float travel = 0f) =>
            ($"Kit A {move}", () => Views(cast, move, t, face, gap, shield, travel));

        yield return V("Kai", Move.KneelReach, 0.9, FaceExpression.Terrified, 1.7f);
        yield return V("Kai", Move.KneelFrozen, 0.5, FaceExpression.Terrified, 1.5f);
        yield return ("Kit A KneelFrozen up", () => Views("Kai", Move.KneelFrozen, 1.5, FaceExpression.Terrified, 1.5f));
        yield return V("Kai", Move.VoidWalk, 1.2, FaceExpression.Calm, travel: 1.0f);
        yield return ("Kit A VoidWalk strip", () => Times("Kai", Move.VoidWalk, [1.0, 1.125, 1.25, 1.375, 1.5], 90f, travel: 1.0f));
        yield return V("Soldier", Move.RopePull, 0.5, FaceExpression.Determined, 1.6f);
        yield return V("Collector", Move.Cling, 0.4, gap: 2.2f);
        yield return V("Nora", Move.GrabScarf, 0.8, FaceExpression.Shocked, 1.6f);
        yield return V("Kai", Move.GrabbedBack, 0.8, FaceExpression.Surprised, 1.4f);
        yield return V("Nora", Move.ShareOut, 1.0, FaceExpression.Happy);
        yield return V("Kai", Move.TakeShare, 0.5, FaceExpression.Calm);
        yield return ("Kit A share pair", () => Pair(70f, 0.55, ("Nora", Move.ShareOut, Vector2.Zero, 0f), ("Kai", Move.TakeShare, new Vector2(0f, -0.85f), 180f)));
        yield return V("Kai", Move.PushAway, 0.6, FaceExpression.Sad);
        yield return V("Nora", Move.ShieldHold, 0.8, FaceExpression.Determined, shield: true);
        yield return V("Nora", Move.HitFall, 2.0, FaceExpression.Pain, 2.2f, shield: true);
        yield return ("Kit A HitFall strip", () => Times("Nora", Move.HitFall, [0.15, 0.5, 0.75, 1.0, 1.7], 20f, FaceExpression.Pain, 1.8f, shield: true));
        yield return V("Kai", Move.WallHold, 0.8, FaceExpression.Furious, 1.5f);
        yield return V("Kai", Move.HelpUp, 0.45, FaceExpression.Calm, 1.5f);
        yield return V("Nora", Move.HelpedUp, 0.45, gap: 1.5f);
        yield return ("Kit A HelpedUp strip", () => Times("Nora", Move.HelpedUp, [0.2, 0.5, 0.75, 1.0, 1.35], 75f));
        foreach (var t in new[] { 0.45, 0.9, 1.3 })
            yield return ($"Kit A help pair {t}", () => Pair(90f, t, ("Kai", Move.HelpUp, Vector2.Zero, 0f), ("Nora", Move.HelpedUp, new Vector2(0f, -HelpApart), 180f)));
        yield return V("Kai", Move.PunchGround, 0.8, FaceExpression.Furious, 1.5f);
        yield return ("Kit A PunchGround strip", () => Times("Kai", Move.PunchGround, [0.0, 0.2, 0.34, 0.4, 0.45], 50f));
        yield return V("Kai", Move.RubArm, 1.0, FaceExpression.Thinking);
        yield return V("CreditorHat", Move.Greet, 1.2, FaceExpression.Smug);
        yield return ("Kit A Greet strip", () => Times("CreditorHat", Move.Greet, [0.0, 0.3, 0.45, 0.6, 1.0], 25f, FaceExpression.Smug));
        yield return V("Nora", Move.Point, 0.6, FaceExpression.Determined);
        yield return ("Kit A TakeHand pair", () => Pair(0f, 1.0, ("Nora", Move.TakeHand, Vector2.Zero, 0f), ("Girl", Move.HandHeld, new Vector2(HandSpacing, 0f), 0f)));
        yield return ("Kit A TakeHand pair 40", () => Pair(40f, 1.0, ("Kai", Move.TakeHand, Vector2.Zero, 0f), ("Girl", Move.HandHeld, new Vector2(HandSpacing, 0f), 0f)));
        yield return ("Kit A TakeHand walking", () => Pair(15f, 1.2, ("Kai", Move.TakeHand, Vector2.Zero, 0f), ("Mila", Move.HandHeld, new Vector2(HandSpacing, 0f), 0f), 0.9f));
        // the two hand-holding shots, as cast and placed (part 6 "Mila", part 4 "Debout")
        yield return ("Kit A shot Mila", () => Pair(0f, 1.0, ("Kai", Move.TakeHand, new Vector2(0.31f, 0f), 180f), ("Mila", Move.HandHeld, new Vector2(-0.31f, 0f), 180f)));
        foreach (var t in new[] { 0.2, 0.45, 0.8, 1.3, 2.0, 3.0 })
            yield return ($"Kit A shot Debout {t}", () => Pair(0f, t, ("Kai", Move.HelpUp, new Vector2(-0.65f, 0f), 90f), ("Nora", Move.HelpedUp, new Vector2(-0.65f + HelpApart, 0f), 270f)));
        yield return V("Noe", Move.HoldBook, 1.0, FaceExpression.Happy);
        yield return V("Collector", Move.ClawSlam, 1.3, gap: 2.4f);
        yield return ("Kit A ClawSlam strip", () => Times("Collector", Move.ClawSlam, [0.3, 0.7, 0.88, 1.0, 1.4], 80f, gap: 2.4f));
    }

    [Showcase("Seven Gates props")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseKitAPeople()
    {
        yield return ("Kit A soldiers", () => Strip(0.85f, Soldiers(6, 1).Select(f => (Node3D)f)));
        foreach (var cast in new[] { "Soldier", "Girl", "Nora", "CreditorHat" })
            yield return ($"Kit A {cast}", () => Views(cast, Move.Stand, 1.0, FaceExpression.Happy, 0.9f));
        yield return ("Kit A white", () => Strip(0.8f, new[] { "Kai", "Nora", "Mother", "Noe", "Girl" }.Select(c => (Node3D)new FilmFigure(c, c == "Kai" ? 7 : 1))
            .Append(Soldiers(1, 2, 1)[0]).Append(Crowd(1, 4, 1)[0])));
    }
}
