using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>A monster's death (#3121): a burst of paper from the origin at <c>at</c> that burns out within two seconds.</summary>
public sealed partial class BurningShards : Node3D, IFilmPiece
{
    private const float Last = 2f;
    private static readonly StringName SinceParam = "since";

    private readonly double _at;
    private readonly MultiMeshInstance3D _pieces;
    private readonly ShaderMaterial _material;
    private float _size = 1.5f;

    /// <summary>About the radius of what bursts, metres; the fragments fly to roughly this times 1.6.</summary>
    public float Size
    {
        get => _size;
        init { _size = value; _pieces.Scale = Vector3.One * value; }
    }

    public Func<Vector3, float>? Floor { set { } }

    public BurningShards(double at)
    {
        _at = at;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_burst.gdshader") };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-0.9f, -0.6f, 0f), new Vector3(1.2f, -0.3f, 0f), new Vector3(-0.1f, 1.1f, 0f) };
        arrays[(int)Mesh.ArrayType.Color] = new[] { new Color(1, 0, 0), new Color(0, 1, 0), new Color(0, 0, 1) };
        var shard = new ArrayMesh();
        shard.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = shard, InstanceCount = 180 };
        for (int i = 0; i < multi.InstanceCount; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(Vector3.One * -1.6f, Vector3.One * 3.2f);
        _pieces = new MultiMeshInstance3D
        {
            Multimesh = multi, MaterialOverride = _material, Scale = Vector3.One * _size,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_pieces);
    }

    public void Show(double t)
    {
        float since = (float)(t - _at);
        _pieces.Visible = since >= 0f && since < Last;
        if (_pieces.Visible) _material.SetShaderParameter(SinceParam, since);
    }
}
