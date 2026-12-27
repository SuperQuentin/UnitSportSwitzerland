using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>Another film piece, held still from <c>at</c> seconds of the shot on (#3121).</summary>
public sealed partial class Frozen : Node3D, IFilmPiece
{
    private readonly IFilmPiece _piece;
    private readonly double _at;

    public Func<Vector3, float>? Floor { set => _piece.Floor = value; }

    public Frozen(Node3D piece, double at)
    {
        _piece = piece as IFilmPiece ?? throw new ArgumentException($"not a film piece: {piece.GetType().Name}");
        _at = at;
        AddChild(piece);
    }

    public void Show(double t) => _piece.Show(Math.Min(t, _at));
}
