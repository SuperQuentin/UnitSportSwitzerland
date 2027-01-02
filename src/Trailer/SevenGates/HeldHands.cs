using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Mila's small hand takes Kai's (#3150): from <c>takesAt</c> from the lower left into the big one, which closes on it (<see cref="HandClasp"/>);
/// her other hand, below on the right, holds her blue pencil. Origin at the clasp, seen from -Z, about 0.5 m wide.
/// </summary>
public sealed partial class HeldHands : Node3D, IFilmPiece
{
    private const float ChildScale = HandClasp.ChildScale;
    private static readonly Color Jacket = new("3a3846"), Pale = new("7fd3e2"), Blue = new("2456c8");

    private readonly double _takesAt;
    private readonly FilmHand _grown = new(1, armTo: 0.04f), _child = new(1, HandClasp.ChildGirth, armTo: 0.04f);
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
        HandClasp.Place(_grown, scene, _child, _childSide);
        _grown.AddChild(FilmHand.Sleeve(Jacket, 0.022f, 0.50f, 0.036f, 0.026f, rolled: false));
        _child.AddChild(FilmHand.Sleeve(Pale, 0.030f, 0.60f, 0.034f, 0.025f, rolled: false));

        (_other, var hand) = Grip.Writing(1, ChildScale, Blue, new Vector3(-0.30f, 0.95f, 0.10f), new Vector3(0.35f, -0.92f, -0.15f));
        hand.AddChild(FilmHand.Sleeve(Pale, 0.012f, 0.36f, 0.036f, 0.027f, rolled: false));
        _other.Position = new Vector3(0.14f, -0.13f, 0.01f);
        scene.AddChild(_other);
    }

    public void Show(double t)
    {
        HandClasp.At(_grown, _child, _childSide, 0.13f * (1f - Mathf.SmoothStep(0f, 1f, (float)(t - _takesAt) / 0.9f)));
    }
}
