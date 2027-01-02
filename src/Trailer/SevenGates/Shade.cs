using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>A piece shown as one flat shape of light or shadow (#3150): the girl held behind the Gate.</summary>
public sealed partial class Shade : Node3D, IFilmPiece
{
    private readonly IFilmPiece _piece;

    public Func<Vector3, float>? Floor { set => _piece.Floor = value; }

    public Shade(Node3D piece, Color color)
    {
        _piece = (IFilmPiece)piece;
        AddChild(piece);
        Paint(piece, new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = color });
    }

    public void Show(double t) => _piece.Show(t);

    private static void Paint(Node node, Material flat)
    {
        if (node is GeometryInstance3D shape) shape.MaterialOverride = flat;
        foreach (var child in node.GetChildren(true)) Paint(child, flat);
    }
}
