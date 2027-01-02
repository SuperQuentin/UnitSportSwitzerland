using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>A small thing carried in a figure's hand (#3150); goes after the figure in a <see cref="Together"/>.</summary>
public sealed partial class InHand : Node3D, IFilmPiece
{
    private readonly FilmFigure _who;
    private readonly bool _left;

    public Func<Vector3, float>? Floor { set { } }

    public InHand(Node3D thing, FilmFigure who, bool left)
    {
        (_who, _left) = (who, left);
        AddChild(thing);
    }

    public void Show(double t) => Transform = new Transform3D(_who.ChestTransform().Basis, _who.HandAt(_left));
}
