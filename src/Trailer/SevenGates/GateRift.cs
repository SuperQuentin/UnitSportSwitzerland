using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A Gate (#3121): a vertical wound in the sky, origin at its centre, seen from both sides (−Z is its front).
/// It tears open at <c>opensAt</c>; from <c>cutAt</c> a slash splits it and the halves burn away.
/// </summary>
public sealed partial class GateRift : Node3D, IFilmPiece
{
    private static readonly StringName TimeParam = "t", OpeningParam = "opening", CracksParam = "cracks",
        CutParam = "cut", CutOnParam = "cut_on", ExtentParam = "extent", GrowParam = "grow", FadeParam = "fade",
        HalfParam = "half_size";
    private static readonly Vector2 Extent = new(2.0f, 1.6f);

    private readonly double _opensAt;
    private readonly double? _cutAt;
    private readonly MeshInstance3D _wound;
    private readonly MultiMeshInstance3D _shards;
    private readonly ShaderMaterial _material, _shardMaterial;
    private readonly OmniLight3D _light;

    /// <summary>Energy of the red light when fully open; 0 puts it out.</summary>
    public float LightEnergy { get; init; } = 2.5f;

    public Func<Vector3, float>? Floor { set { } }

    public GateRift(float width, float height, double opensAt, double? cutAt = null)
    {
        _opensAt = opensAt;
        _cutAt = cutAt;
        var half = new Vector2(width, height) / 2f;

        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_rift.gdshader") };
        _material.SetShaderParameter(ExtentParam, Extent);
        // the quad is in the oval's own units, so the shader's picture does not depend on its size
        _wound = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = Extent * 2f }, MaterialOverride = _material, Scale = new Vector3(half.X, half.Y, 1f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_wound);

        _shardMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_rift_shard.gdshader"), RenderPriority = 1 };
        _shardMaterial.SetShaderParameter(HalfParam, half);
        var shard = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-0.6f, -0.5f, 0f), new Vector3(0.9f, -0.1f, 0f), new Vector3(-0.2f, 1.2f, 0f) };
        arrays[(int)Mesh.ArrayType.Color] = new[] { new Color(1, 0, 0), new Color(0, 1, 0), new Color(0, 0, 1) };
        shard.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = shard, InstanceCount = 46 };
        for (int i = 0; i < multi.InstanceCount; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-width, -height * 0.9f, -width * 0.2f), new Vector3(width * 2f, height * 1.8f, width * 0.4f));
        _shards = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = _shardMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_shards);

        _light = new OmniLight3D { LightColor = new Color("d2161d"), OmniRange = Mathf.Max(width, height) * 2.5f, ShadowEnabled = false };
        AddChild(_light);
    }

    public void Show(double t)
    {
        float since = (float)(t - _opensAt);
        float cut = _cutAt is { } at ? (float)(t - at) : -1f;
        bool alive = since >= 0f && cut < 2.8f;
        _wound.Visible = alive;
        _shards.Visible = alive;
        _light.Visible = alive && LightEnergy > 0f;
        if (!alive) return;

        // a thin crack shoots up first, then it rips wide with an overshoot
        float tall = Mathf.Clamp(since / 0.22f, 0f, 1f);
        float wide = Mathf.Clamp((since - 0.18f) / 0.45f, 0f, 1f);
        float back = 1f + 2.6f * Mathf.Pow(wide - 1f, 3f) + 1.6f * Mathf.Pow(wide - 1f, 2f);
        var opening = new Vector2(0.025f + 0.975f * back, 1f - Mathf.Pow(1f - tall, 3f));
        float burnt = Mathf.Clamp((cut - 0.4f) / 2.2f, 0f, 1f);

        _material.SetShaderParameter(TimeParam, (float)t);
        _material.SetShaderParameter(OpeningParam, opening);
        _material.SetShaderParameter(CracksParam, Mathf.Clamp((since - 0.25f) / 0.6f, 0f, 1f));
        _material.SetShaderParameter(CutParam, Mathf.Max(cut, 0f));
        _material.SetShaderParameter(CutOnParam, cut >= 0f ? 1f : 0f);
        _shardMaterial.SetShaderParameter(TimeParam, (float)t);
        _shardMaterial.SetShaderParameter(GrowParam, Mathf.Clamp((since - 0.3f) / 0.5f, 0f, 1f));
        _shardMaterial.SetShaderParameter(FadeParam, burnt);
        _light.LightEnergy = LightEnergy * Mathf.Min(since / 0.3f, 1f) * (1f - burnt);
    }
}
