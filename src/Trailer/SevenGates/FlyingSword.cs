using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The red sword knocked out of a hand (#3150): hidden before <c>at</c>, then spinning on a high arc from <c>from</c> to
/// <c>to</c> (a point on the ground; its Y is over the floor), where it sticks point down and quivers.
/// </summary>
public sealed partial class FlyingSword : Node3D, IFilmPiece
{
    // along the blade from the mesh's origin: the point it spins round, the tip, and how deep it goes in
    private const float Balance = 0.3f, Tip = 0.89f, Sunk = 0.2f;

    private readonly double _at;
    private readonly Vector3 _from, _to;
    private readonly float _apex, _flight, _spins;
    private readonly Node3D _pivot = new();
    private Func<Vector3, float>? _floor;

    public Func<Vector3, float>? Floor { set => _floor = value; }

    /// <param name="apex">Metres over the straight line at the middle of the flight.</param>
    public FlyingSword(double at, Vector3 from, Vector3 to, float apex = 3f, float flight = 1.3f, float spins = 3f)
    {
        (_at, _from, _to, _apex, _flight, _spins) = (at, from, to, apex, flight, spins);
        float sign = Items.SwordBlade.BladeSign;
        // the blade down the pivot's -Y, the flat of the guard to the front
        var basis = new Basis(new Quaternion(Vector3.Back * sign, Vector3.Down));
        _pivot.AddChild(new MeshInstance3D
        {
            Mesh = Items.ItemDefs.HandMesh(Items.ItemId.Sword),
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color("e0141c"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded },
            Transform = new Transform3D(basis, Vector3.Up * Balance),
        });
        AddChild(_pivot);
    }

    public void Show(double t)
    {
        float s = (float)(t - _at);
        Visible = s >= 0f;
        if (!Visible) return;
        var ground = _to with { Y = _to.Y + (_floor?.Invoke(_to) ?? 0f) };
        var flat = (_to - _from) with { Y = 0f };
        var axis = flat.LengthSquared() > 0.01f ? Vector3.Up.Cross(flat.Normalized()) : Vector3.Back;
        float depth = Tip - Balance - Sunk, k = Mathf.Min(s / _flight, 1f);
        const float lean = 0.14f;
        if (k < 1f)
        {
            var end = ground + new Basis(axis, lean) * Vector3.Up * depth;
            _pivot.Position = _from.Lerp(end, k) + Vector3.Up * (_apex * 4f * k * (1f - k));
            _pivot.Basis = new Basis(axis, lean + Mathf.Tau * _spins * (k - 1f));
            return;
        }
        // stuck: it swings about where it went in
        float after = s - _flight;
        var turn = new Basis(axis, lean + 0.22f * Mathf.Exp(-after * 3.5f) * Mathf.Sin(after * 34f));
        _pivot.Basis = turn;
        _pivot.Position = ground + turn * Vector3.Up * depth;
    }
}
