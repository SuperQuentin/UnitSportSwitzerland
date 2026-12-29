using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Mila's small hand takes Kai's (#3150): from the lower left into the big one, which closes on it from <c>takesAt</c>;
/// her other hand, below on the right, holds her blue pencil. Origin at the clasp, seen from -Z, about 0.5 m wide.
/// </summary>
public sealed partial class HeldHands : Node3D, IFilmPiece
{
    private const float ChildScale = 0.72f, Slope = 0.19f;
    private static readonly Color Jacket = new("3a3846"), Pale = new("7fd3e2"), Blue = new("2456c8");

    private readonly double _takesAt;
    private readonly FilmHand _grown = new(1, armTo: 0.04f), _child = new(1, 1.12f, armTo: 0.04f);
    private readonly Node3D _childSide = new(), _other;

    public Func<Vector3, float>? Floor { set { } }

    /// <summary>Her other hand with the pencil, below on the right.</summary>
    public bool Pencil { init => _other.Visible = value; }

    public HeldHands(double takesAt = 0.3)
    {
        _takesAt = takesAt;
        // drawn as seen: x to the reader's right, z toward the reader
        var scene = new Node3D { Rotation = new Vector3(0f, Mathf.Pi, 0f) };
        AddChild(scene);
        scene.AddChild(_childSide);
        SlippingHands.Place(_grown, scene, Vector3.Left, new Vector3(0f, -1f, 0f), -0.15f, new Vector3(0.022f, 0.022f, -0.004f), 1f);
        _grown.AddChild(FilmHand.Sleeve(Jacket, 0.022f, 0.34f, 0.036f, 0.026f, rolled: false));
        SlippingHands.Place(_child, _childSide, Vector3.Right, Vector3.Up, 0.55f, new Vector3(-0.022f, -0.024f, 0.018f), ChildScale);
        _child.AddChild(FilmHand.Sleeve(Pale, 0.012f, 0.36f, 0.036f, 0.027f, rolled: false));

        (_other, var hand) = Grip.Writing(1, ChildScale, Blue, new Vector3(-0.30f, 0.95f, 0.10f), new Vector3(0.35f, -0.92f, -0.15f));
        hand.AddChild(FilmHand.Sleeve(Pale, 0.012f, 0.36f, 0.036f, 0.027f, rolled: false));
        _other.Position = new Vector3(0.14f, -0.13f, 0.01f);
        scene.AddChild(_other);
    }

    public void Show(double t)
    {
        float since = (float)(t - _takesAt);
        float come = Mathf.SmoothStep(0f, 1f, since / 0.6f);
        float close = Mathf.SmoothStep(0f, 1f, (since - 0.45f) / 0.45f);
        var along = new Vector3(Mathf.Cos(Slope), Mathf.Sin(Slope), 0f);
        _childSide.Position = (-along * 0.10f + Vector3.Down * 0.045f) * (1f - come);
        _child.Pose(Mathf.Lerp(0.08f, 0.50f, close), Mathf.Lerp(0.05f, 0.45f, close));
        _grown.Pose(Mathf.Lerp(0.18f, 0.56f, close), Mathf.Lerp(0.1f, 0.5f, close));
    }
}
