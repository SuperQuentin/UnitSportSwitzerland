using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A piece knocked out of somebody's pocket (#3121): hidden until <c>at</c>, then thrown from <c>from</c> to <c>to</c>
/// (metres, the last on the ground), tumbling, one small bounce, and lying at its <c>rest</c> angles (degrees).
/// </summary>
public sealed partial class Dropped : Node3D, IFilmPiece
{
    private const float Fall = 0.55f, Bounce = 0.25f, BounceHeight = 0.12f, Throw = 0.35f;

    private readonly Node3D _node;
    private readonly IFilmPiece _piece;
    private readonly double _at;
    private readonly Vector3 _from, _to, _rest;
    private Func<Vector3, float>? _floor;

    public Func<Vector3, float>? Floor { set { _floor = value; _piece.Floor = value; } }

    public Dropped(Node3D piece, double at, Vector3 from, Vector3 to, Vector3 rest)
    {
        _node = piece;
        _piece = (IFilmPiece)piece;
        (_at, _from, _to, _rest) = (at, from, to, rest);
        AddChild(piece);
    }

    public void Show(double t)
    {
        float s = (float)(t - _at);
        Visible = s >= 0f;
        _piece.Show(t);
        if (!Visible) return;
        var ground = _to with { Y = _to.Y + (_floor?.Invoke(_to) ?? 0f) };
        float a = Mathf.Clamp(s / Fall, 0f, 1f), b = Mathf.Clamp((s - Fall) / Bounce, 0f, 1f);
        // up a little out of the pocket, then down faster and faster; the bounce is a small arc on the spot
        float up = Throw * 4f * a * (1f - a) + BounceHeight * 4f * b * (1f - b);
        _node.Position = _from.Lerp(ground, a) + Vector3.Up * up;
        _node.RotationDegrees = _rest + new Vector3(-540f * (1f - a) + 25f * Mathf.Sin(b * Mathf.Pi), 90f * (1f - a), 0f);
    }
}
