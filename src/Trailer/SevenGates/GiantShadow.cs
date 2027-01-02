using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The shadow of a horned head and shoulders on a facade (#3150): a plane <c>size</c> metres standing on the origin,
/// <see cref="Proud"/> in front of it toward -Z, the silhouette rising into it from below between <c>from</c> and <c>to</c>.
/// </summary>
public sealed partial class GiantShadow : Node3D, IFilmPiece
{
    private static readonly StringName RiseParam = "rise", TimeParam = "t";

    private readonly double _from, _to;
    private readonly MeshInstance3D _plane;
    private readonly ShaderMaterial _material;
    private readonly Vector2 _size;
    private float _proud = 0.03f;

    /// <summary>Metres in front of the wall; more than what sticks out of it, if the shadow is to lie over that.</summary>
    public float Proud
    {
        get => _proud;
        init { _proud = value; _plane.Position = new Vector3(0f, _size.Y / 2f, -value); }
    }

    public Func<Vector3, float>? Floor { set { } }

    public GiantShadow(Vector2 size, double from, double to)
    {
        (_size, _from, _to) = (size, from, to);
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_shadow.gdshader"), RenderPriority = 4 };
        _material.SetShaderParameter("aspect", size.X / size.Y);
        _plane = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = size, Orientation = PlaneMesh.OrientationEnum.Z }, MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(0f, size.Y / 2f, -_proud),
        };
        AddChild(_plane);
    }

    public void Show(double t)
    {
        float k = Mathf.Clamp((float)((t - _from) / Math.Max(_to - _from, 0.01)), 0f, 1f);
        _plane.Visible = k > 0f;
        _material.SetShaderParameter(RiseParam, 1f - (1f - k) * (1f - k));
        _material.SetShaderParameter(TimeParam, (float)t);
    }
}
