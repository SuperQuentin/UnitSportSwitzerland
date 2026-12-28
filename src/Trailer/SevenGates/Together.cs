using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>Pieces of one frame shown in order (#3150), so a later one can read where an earlier one stands (a chain, the hand it leaves).</summary>
public sealed partial class Together : Node3D, IFilmPiece
{
    private readonly IFilmPiece[] _pieces;
    private Func<Vector3, float>? _floor;

    public Func<Vector3, float>? Floor
    {
        get => _floor;
        set
        {
            _floor = value;
            foreach (var p in _pieces) p.Floor = value;
        }
    }

    public Together(params Node3D[] pieces)
    {
        _pieces = Array.ConvertAll(pieces, p => (IFilmPiece)p);
        foreach (var p in pieces) AddChild(p);
    }

    public void Show(double t)
    {
        foreach (var p in _pieces) p.Show(t);
    }
}
