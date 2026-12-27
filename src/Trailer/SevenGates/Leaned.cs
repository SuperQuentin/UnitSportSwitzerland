using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>A piece leaned by its own angles (degrees), which a bearing alone cannot say.</summary>
public sealed partial class Leaned : Node3D, IFilmPiece
{
    private readonly IFilmPiece _piece;
    public Leaned(Node3D piece, Vector3 degrees)
    {
        _piece = (IFilmPiece)piece;
        piece.RotationDegrees = degrees;
        AddChild(piece);
    }
    public Func<Vector3, float>? Floor { set => _piece.Floor = value; }
    public void Show(double t) => _piece.Show(t);
}
