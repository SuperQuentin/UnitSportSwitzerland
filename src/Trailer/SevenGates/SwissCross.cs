using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>Two white blows that cross like the cross of the flag (#3150): the upright at <c>at</c>, the arm 0.25 s later; faces +Z and -Z.</summary>
public sealed partial class SwissCross : Node3D, IFilmPiece
{
    private readonly double _at;
    private readonly MeshInstance3D _up, _arm;

    public Func<Vector3, float>? Floor { set { } }

    public SwissCross(double at, float size)
    {
        _at = at;
        var white = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.White, EmissionEnabled = true, Emission = Colors.White, EmissionEnergyMultiplier = 1.6f };
        // the flag's own proportions: an arm is 6 wide for a cross of 20; the bars lie one before the other
        AddChild(_up = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(size * 0.3f, size, size * 0.02f), Material = white } });
        AddChild(_arm = new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(size, size * 0.3f, size * 0.03f), Material = white } });
        Show(-1);
    }

    public void Show(double t)
    {
        Grow(_up, (float)(t - _at), true);
        Grow(_arm, (float)(t - _at - 0.25), false);
    }

    private static void Grow(MeshInstance3D bar, float s, bool upright)
    {
        bar.Visible = s > 0f;
        float k = 1f - Mathf.Pow(1f - Mathf.Clamp(s / 0.18f, 0.02f, 1f), 3f);
        bar.Scale = upright ? new Vector3(1f, k, 1f) : new Vector3(k, 1f, 1f);
    }
}
