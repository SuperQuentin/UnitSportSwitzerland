using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>Another film piece played at <c>pace</c> times the shot's clock, from <c>from</c> seconds of its own (#3150): a giant moves heavily.</summary>
public sealed partial class Slowed : Node3D, IFilmPiece
{
    private readonly IFilmPiece _piece;
    private readonly float _pace;
    private readonly double _from;

    public Func<Vector3, float>? Floor { set => _piece.Floor = value; }

    public Slowed(Node3D piece, float pace, double from = 0)
    {
        _piece = piece as IFilmPiece ?? throw new ArgumentException($"not a film piece: {piece.GetType().Name}");
        _pace = pace;
        _from = from;
        AddChild(piece);
        Show(0);
    }

    public void Show(double t) => _piece.Show(_from + (t - _from) * _pace);
}
