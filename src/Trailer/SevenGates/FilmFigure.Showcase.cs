using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Core;

namespace UnitSport.Trailer;

// The crowd of the street shots, and the moves in the model viewer:
//   --models,<dir> --modelsonly "Seven Gates moves" --modelsclear --modelsyaw 180
public sealed partial class FilmFigure
{
    /// <summary><paramref name="n"/> varied passers-by in ordinary clothes (the street's own looks), for the caller to give beats.</summary>
    internal static FilmFigure[] Crowd(int n, int seed = 0, int white = 0)
    {
        var crowd = new FilmFigure[n];
        for (int i = 0; i < n; i++)
        {
            var p = StreetPeople.Adult(seed * 31 + i * 7 + 3);
            crowd[i] = new FilmFigure(p.Look with { Bag = default }, p.Scale, white);
        }
        return crowd;
    }

    // one move held still at its telling moment
    private static Node3D Pose(string cast, Move move, double t, float yaw = 30f, FaceExpression? face = null)
    {
        var f = new FilmFigure(cast) { Beats = [new Beat(0, Vector2.Zero, 0f, move, face, 0f)] };
        f.Show(t);
        f.RotationDegrees = new Vector3(0f, -yaw, 0f);
        return f;
    }

    // a gait, travelling at speed, caught at t: put back over the origin
    private static Node3D Going(string cast, Move move, float speed, double t, float yaw = 70f, FaceExpression? face = null)
    {
        var f = new FilmFigure(cast)
        {
            Beats = [new Beat(0, Vector2.Zero, 0f, move, face, 0f), new Beat(10, new Vector2(0f, -speed * 10f), 0f, Move.Stand)],
        };
        f.Show(t);
        var holder = new Node3D();
        f.Position = new Vector3(0f, 0f, speed * (float)t);
        holder.AddChild(f);
        holder.RotationDegrees = new Vector3(0f, -yaw, 0f);
        return holder;
    }

    private static Node3D Strip(float gap, IEnumerable<Node3D> figures)
    {
        var row = new Node3D();
        var all = figures.ToArray();
        for (int i = 0; i < all.Length; i++)
        {
            var slot = new Node3D { Position = new Vector3(((all.Length - 1) * 0.5f - i) * gap, 0f, 0f) };
            slot.AddChild(all[i]);
            row.AddChild(slot);
        }
        return row;
    }

    [Showcase("Seven Gates moves")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseMoves()
    {
        yield return ("Stand", () => Pose("Kai", Move.Stand, 1.0));
        yield return ("Walk", () => Going("Nora", Move.Walk, 1.4f, 1.0));
        yield return ("Run", () => Going("Kai", Move.Run, 4.5f, 1.05));
        yield return ("Flee", () => Going("Mila", Move.Flee, 3.6f, 1.0, 45f, FaceExpression.Terrified));
        yield return ("PhoneUp", () => Pose("Noe", Move.PhoneUp, 1.0, 55f, FaceExpression.Starstruck));
        yield return ("LookUp", () => Pose("Mila", Move.LookUp, 1.0, 55f, FaceExpression.Surprised));
        yield return ("Cower", () => Pose("Noe", Move.Cower, 1.0, 35f, FaceExpression.Terrified));
        yield return ("Cower side", () => Pose("Nora", Move.Cower, 1.0, 90f, FaceExpression.Terrified));
        yield return ("Shield", () => Pose("Nora", Move.Shield, 1.0, 20f, FaceExpression.Determined));
        yield return ("Shield back", () => Pose("Kai", Move.Shield, 1.0, 150f, FaceExpression.Determined));
        yield return ("Hit", () => Pose("Kai", Move.Hit, 0.18, 75f, FaceExpression.Pain));
        yield return ("Kneel", () => Pose("Kai", Move.Kneel, 1.0, 55f, FaceExpression.Pain));
        yield return ("KneelLookUp", () => Pose("Kai", Move.KneelLookUp, 1.0, 55f, FaceExpression.Furious));
        yield return ("SwordRise", () => Pose("Kai", Move.SwordRise, 0.62, 40f, FaceExpression.Determined));
        yield return ("SwordStrike", () => Pose("Kai", Move.SwordStrike, 0.53, 20f, FaceExpression.Furious));
        yield return ("SwordAfter", () => Pose("Kai", Move.SwordAfter, 1.0, 30f, FaceExpression.Determined));
        yield return ("HoldOut", () => Pose("Creditor", Move.HoldOut, 1.0, 60f, FaceExpression.Smug));
        yield return ("HoldPhone", () => Pose("Mila", Move.HoldPhone, 1.0, 45f, FaceExpression.Thinking));
        yield return ("Drop", () => Pose("Collector", Move.Drop, 0.4, 25f));
        yield return ("Land", () => Pose("Collector", Move.Land, 0.5, 30f));
        yield return ("Stalk", () => Going("Collector", Move.Stalk, 1.1f, 1.0, 55f));
        yield return ("Tilt", () => Pose("Collector", Move.Tilt, 1.2, 15f));
        yield return ("ClawRaise", () => Pose("Collector", Move.ClawRaise, 1.2, 25f));
        yield return ("ClawStrike", () => Pose("Collector", Move.ClawStrike, 0.55, 50f));
        yield return ("Severed", () => Pose2("Collector", Move.ClawRaise, Move.Severed, 1.2, 15f));
        yield return ("Burn", () => Pose2("Collector", Move.ClawRaise, Move.Burn, 1.3, 15f));
        yield return ("Strip Stalk", () => Strip(1.7f, Enumerable.Range(0, 6).Select(i => Going("Collector", Move.Stalk, 1.1f, 1.0 + i * 0.24, 90f))));
        yield return ("Strip Land", () => Strip(1.8f, new[] { 0.0, 0.12, 0.5, 1.1, 1.5, 2.1 }.Select(t => Pose("Collector", Move.Land, t, 40f))));
        yield return ("Strip ClawStrike", () => Strip(1.9f, new[] { 0.0, 0.26, 0.34, 0.38, 0.44, 0.8 }.Select(t => Pose("Collector", Move.ClawStrike, t, 55f))));
        yield return ("Strip SwordStrike", () => Strip(1.6f, new[] { 0.0, 0.3, 0.46, 0.51, 0.57, 0.9 }.Select(t => Pose("Kai", Move.SwordStrike, t, 20f))));
        yield return ("Strip SwordRise", () => Strip(1.2f, new[] { 0.1, 0.5, 0.85, 1.1, 1.6 }.Select(t => Pose("Kai", Move.SwordRise, t, 40f))));
        yield return ("Strip Severed", () => Strip(2.0f, new[] { 0.0, 0.4, 0.9, 1.3, 1.8 }.Select(t => Pose2("Collector", Move.ClawRaise, Move.Severed, t, 0f))));
        yield return ("Strip Burn", () => Strip(1.8f, new[] { 0.2, 0.8, 1.4, 1.9, 2.4 }.Select(t => Pose2("Collector", Move.ClawRaise, Move.Burn, t, 10f))));
        yield return ("Crowd", () => Strip(0.9f, Crowd(6).Select((f, i) =>
        {
            f.Beats = [new Beat(0, Vector2.Zero, 0f, (i % 3) switch { 0 => Move.LookUp, 1 => Move.PhoneUp, _ => Move.Stand }, Blend: 0f)];
            return (Node3D)f;
        })));
    }

    // ---- part 2 (#3150) ----

    [Showcase("Seven Gates moves")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcasePart2()
    {
        yield return ("Mother", () => Pose("Mother", Move.Stand, 1.0, 25f, FaceExpression.Happy));
        yield return ("Mother front", () => Pose("Mother", Move.Stand, 1.0, 0f, FaceExpression.Happy));
        yield return ("Mother side", () => Pose("Mother", Move.Stand, 1.0, 90f, FaceExpression.Calm));
        yield return ("Mother back", () => Pose("Mother", Move.Stand, 1.0, 160f));
        yield return ("Mother run", () => Going("Mother", Move.Run, 3.4f, 1.0, 75f, FaceExpression.Terrified));
        yield return ("Strip Mother run", () => Strip(1.3f, Enumerable.Range(0, 5).Select(i => Going("Mother", Move.Run, 3.4f, 1.0 + i * 0.08, 90f, FaceExpression.Terrified))));
        foreach (var yaw in new[] { 30f, 90f, 160f, -75f })
            yield return ($"Hug {yaw}", () => Hugs(1.2, yaw));
        yield return ("Strip Hug", () => Strip(1.3f, new[] { 0.0, 0.12, 0.2, 0.3, 1.0 }.Select(t => Hugs(t, 80f))));
        foreach (var yaw in new[] { 20f, 80f })
        {
            yield return ($"ChainThrow {yaw}", () => Pose("Kai", Move.ChainThrow, 1.0, yaw, FaceExpression.Furious));
            yield return ($"ChainPull {yaw}", () => Pose("Kai", Move.ChainPull, 0.5, yaw, FaceExpression.Furious));
            yield return ($"ChainPull hauled {yaw}", () => Pose("Kai", Move.ChainPull, 1.4, yaw, FaceExpression.Furious));
        }
        yield return ("Strip ChainPull", () => Strip(1.6f, new[] { 0.3, 0.65, 0.8, 0.95, 1.2 }.Select(t => Pose("Kai", Move.ChainPull, t, 60f))));
        yield return ("Hugged", () => Pose("Kai", Move.Hugged, 1.0, 20f, FaceExpression.Surprised));
        yield return ("ShoutBack", () => Pose("Kai", Move.ShoutBack, 1.0, 15f, FaceExpression.Furious));
        yield return ("ShoutBack side", () => Pose("Kai", Move.ShoutBack, 1.0, 80f, FaceExpression.Furious));
        yield return ("StepBack", () => Pose("Kai", Move.StepBack, 1.0, 20f, FaceExpression.Confused));
        yield return ("StepBack side", () => Pose("Kai", Move.StepBack, 1.0, 80f, FaceExpression.Confused));
        foreach (var yaw in new[] { 20f, 75f, -60f })
            yield return ($"Write {yaw}", () => Pose("Noe", Move.Write, 1.0, yaw, FaceExpression.Thinking));
        yield return ("Write glance", () => Pose("Noe", Move.Write, 1.55, 30f, FaceExpression.Neutral));
        yield return ("Bound", () => Pose("Collector", Move.Bound, 0.3, 20f));
        yield return ("Topple lying", () => Pose("Collector", Move.Topple, 3.0, 90f));
        yield return ("Strip Topple", () => Strip(2.6f, new[] { 0.4, 1.4, 1.8, 2.05, 3.0 }.Select(t => Pose("Collector", Move.Topple, t, 90f))));
        yield return ("Giant and Kai", () =>
        {
            var both = new Node3D();
            var giant = new FilmFigure(HumanMeshBuilder.GateCast().First(r => r.Name == "Collector") with { Scale = 12f })
            {
                Beats = [new Beat(0, Vector2.Zero, 0f, Move.ClawRaise, Blend: 0f)],
            };
            giant.Show(1.0);
            giant.RotationDegrees = new Vector3(0f, -35f, 0f);
            both.AddChild(giant);
            var kai = Pose("Kai", Move.ChainThrow, 1.0, 180f);
            kai.Position = new Vector3(3f, 0f, -8f);
            both.AddChild(kai);
            return both;
        });
    }

    // the mother's arms round Kai, 0.34 m in front of her
    private static Node3D Hugs(double t, float yaw)
    {
        var pair = new Node3D { RotationDegrees = new Vector3(0f, -yaw, 0f) };
        var mother = new FilmFigure("Mother") { Beats = [new Beat(0, Vector2.Zero, 0f, Move.Hug, FaceExpression.Crying, 0f)] };
        var kai = new FilmFigure("Kai") { Beats = [new Beat(0, new Vector2(0f, -0.34f), 180f, Move.Hugged, FaceExpression.Surprised, 0f)] };
        mother.Show(t);
        kai.Show(t);
        pair.AddChild(mother);
        pair.AddChild(kai);
        return pair;
    }

    // the second move <paramref name="t"/> seconds after it takes over from the first
    private static Node3D Pose2(string cast, Move first, Move then, double t, float yaw)
    {
        var f = new FilmFigure(cast) { Beats = [new Beat(-1.2, Vector2.Zero, 0f, first, Blend: 0f), new Beat(0, Vector2.Zero, 0f, then)] };
        f.Show(t);
        f.RotationDegrees = new Vector3(0f, -yaw, 0f);
        return f;
    }
}
