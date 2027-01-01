using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;
using UnitSport.Avatar.Face;
using UnitSport.Cinema;
using UnitSport.Items;

namespace UnitSport.Trailer;

/// <summary>Moves what a shot's set holds on the film clock: the director calls it each frame, beside the lips.</summary>
public sealed partial class SetDriver : Node
{
    public const string NodeName = "Driver";
    private Action<double> _drive = static _ => { };

    public static SetDriver Of(Action<double> drive) => new() { Name = NodeName, _drive = drive };

    /// <summary>The set at <paramref name="t"/> seconds of the film of the shot: from that time alone, so a re-render is the same.</summary>
    public void Drive(double t) => _drive(t);
}

/// <summary>What the explainer films (#3123, docs/trailer/workshop.md) share: the host, the shot and the board.</summary>
public static class Explainer
{
    public static readonly Character Murmel = new("Murmel", new Color(0.98f, 0.72f, 0.10f), Appearance.ForSeed(1),
        [ItemId.RoundGlasses, ItemId.GletscherScarf]) { Suit = Fursuits.Murmel };

    /// <summary>The place the set stands for (Bern): any place with real ground.</summary>
    private static readonly Spot Place = new(2600000, 1200000);

    public static Cast Host(Vector3 at, FaceExpression face, string? emote) => Host(at, [new ActorCue(0, face, emote)]);

    public static Cast Host(Vector3 at, IReadOnlyList<ActorCue> cues) => new()
    {
        Who = Murmel,
        At = default,
        InSet = at,
        Heading = 180,   // facing the camera
        Cues = cues,
    };

    public static Shot Shot(Song song, int number, string name, int fromBar, int bars, CameraSetup camera, float push,
        Cast host, IReadOnlyList<Caption> captions, Func<Node3D> set) => new()
    {
        Number = number,
        Name = name,
        FromBar = fromBar,
        Bars = bars,
        Song = song,
        Hour = 23,   // the sun and the sky out: the set's own lamps light it, day or night
        Style = "cartoon",
        Set = set,
        SetAt = Place,
        Cast = [host],
        Keys = camera.Keys(song.Bar(fromBar + bars) - song.Bar(fromBar), push),
        Captions = captions,
    };

    public static readonly Color Ink = new("f4f1ea"), Paper = new("14262e"), Amber = new(0.98f, 0.72f, 0.10f),
        Stored = new("3ddc74"), GridBlue = new("8fb4e0");

    /// <summary>The explainers' lettering, on the board and on the table.</summary>
    public static readonly Font Font = new SystemFont { FontNames = ["Montserrat Black", "Arial Black", "Segoe UI Black", "Arial"], FontWeight = 900 };

    /// <summary>A board drawn in <paramref name="step"/>s; <paramref name="show"/> redraws it only when the step changes.</summary>
    public static Control Board(Action<Control, int> draw, out Action<int> show)
    {
        var board = new Control();
        int shown = 0;
        board.Draw += () =>
        {
            board.DrawRect(new Rect2(Vector2.Zero, board.Size), Paper);
            draw(board, shown);
        };
        show = step =>
        {
            if (step == shown) return;
            shown = step;
            board.QueueRedraw();
        };
        return board;
    }

    /// <summary>A line of board lettering centred on <paramref name="x"/>.</summary>
    public static void Text(Control c, string text, float x, float baseline, int size, Color colour) =>
        c.DrawString(Font, new Vector2(x - c.Size.X * 0.5f, baseline), text, HorizontalAlignment.Center, c.Size.X, size, colour);

    public static void Sun(Control c, Vector2 at, float radius)
    {
        c.DrawCircle(at, radius, Amber);
        for (int i = 0; i < 8; i++)
        {
            var dir = Vector2.Right.Rotated(i * Mathf.Tau / 8);
            c.DrawLine(at + dir * radius * 1.3f, at + dir * radius * 1.8f, Amber, radius * 0.23f, true);
        }
    }

    public static void Moon(Control c, Vector2 at, float radius)
    {
        c.DrawCircle(at, radius, Ink);
        c.DrawCircle(at + new Vector2(0.45f, -0.27f) * radius, radius * 0.82f, Paper);
    }

    public static void Arrow(Control c, Vector2 from, Vector2 to)
    {
        var dir = (to - from).Normalized();
        var side = dir.Orthogonal() * 29f;
        c.DrawLine(from, to - dir * 30f, Ink, 13, true);
        c.DrawColoredPolygon([to, to - dir * 45f + side, to - dir * 45f - side], Ink);
    }
}
