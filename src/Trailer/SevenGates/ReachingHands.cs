using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A girl's hand from below and Kai's inked forearm from the upper right, stretched toward each other (#3150): 20 cm
/// between the finger tips, trembling, never touching. Origin between them, seen from -Z, about 0.45 x 0.8 m.
/// </summary>
public sealed partial class ReachingHands : Node3D, IFilmPiece
{
    private static readonly Color Pale = new("7fd3e2");

    private readonly InkedArm _arm = new(lengthwise: -1);
    private readonly Node3D _his = new(), _hers = new();

    public float Gap { get; init; } = 0.2f;

    public Func<Vector3, float>? Floor { set { } }

    public ReachingHands()
    {
        // drawn as seen: x to the reader's right, z toward the reader
        var scene = new Node3D { Rotation = new Vector3(0f, Mathf.Pi, 0f) };
        AddChild(scene);
        scene.AddChild(_his);
        scene.AddChild(_hers);
        // the arm's fingers go down and left, its inner side to us: the words then read down toward the hand
        var fingers = new Vector3(-0.42f, -0.91f, 0f).Normalized();
        _arm.Show(0);
        var tip = _arm.Tip(1);
        Grip.Place(_arm, tip, Vector3.Forward, Vector3.Up, Vector3.Zero, fingers, Vector3.Back);
        _his.AddChild(_arm);

        var girl = new FilmHand(1, 0.95f, armTo: 0.05f);
        girl.Pose(0.10f, 0.06f, 0.10f, 0.20f, 0.05f);
        girl.AddChild(FilmHand.Sleeve(Pale, 0.02f, 0.55f, 0.036f, 0.027f, rolled: false));
        Grip.Place(girl, girl.Tip(1), Vector3.Forward, Vector3.Up, Vector3.Zero, -fingers, Vector3.Back, 0.72f);
        _hers.AddChild(girl);
    }

    public void Show(double t)
    {
        _arm.Show(t);
        var fingers = new Vector3(-0.42f, -0.91f, 0f).Normalized();
        // each strains a little nearer and falls back, well short of the other
        float reach = 0.008f * Mathf.Sin((float)t * 3.1f);
        var shake = new Vector3(Mathf.Sin((float)t * 41f), Mathf.Sin((float)t * 53f), 0f) * 0.0022f;
        var other = new Vector3(Mathf.Sin((float)t * 47f + 2f), Mathf.Sin((float)t * 37f + 1f), 0f) * 0.0022f;
        _his.Position = -fingers * (Gap / 2f - reach) + shake;
        _hers.Position = fingers * (Gap / 2f - reach) + other;
    }
}
