using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Burning paper drifting down (#3121) through a box standing on the origin (x and z centred, y from 0 to its height),
/// each flake round again when it lands.
/// </summary>
public sealed partial class AshFall : Node3D, IFilmPiece
{
    private static readonly StringName TimeParam = "t", BoxParam = "box", FlakeParam = "flake";

    private readonly ShaderMaterial _material;
    private float _flake = 0.09f;

    /// <summary>A flake's middle size in metres.</summary>
    public float FlakeSize
    {
        get => _flake;
        init { _flake = value; _material.SetShaderParameter(FlakeParam, value); }
    }

    public Func<Vector3, float>? Floor { set { } }

    public AshFall(Vector3 box, int count)
    {
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_ash.gdshader") };
        _material.SetShaderParameter(BoxParam, box);
        _material.SetShaderParameter(FlakeParam, _flake);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = new QuadMesh { Size = new Vector2(2f, 2f) }, InstanceCount = count };
        for (int i = 0; i < count; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-box.X / 2f, 0f, -box.Z / 2f), box);
        AddChild(new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public void Show(double t) => _material.SetShaderParameter(TimeParam, (float)t);
}
