using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A wall of white-gold light (#3150), <c>size</c> metres, its foot on the origin, curved (its ends come back toward +Z,
/// where the monsters come from). It bursts up in 0.25 s at <c>at</c>; <see cref="Hits"/> flare where something crashes into it.
/// </summary>
public sealed partial class LightWall : Node3D, IFilmPiece
{
    private const int Most = 40;
    private const float HitLife = 0.7f;
    private static readonly StringName TimeParam = "t", RiseParam = "rise", HitsParam = "hits", CountParam = "hit_count";

    private readonly Vector2 _size;
    private readonly double _at;
    private readonly ShaderMaterial _material;
    private readonly Vector4[] _hits = new Vector4[Most];

    /// <summary>Where (x from the middle, y over the ground, metres) and when something hits it.</summary>
    public IReadOnlyList<(Vector2 Where, double When)> Hits { get; init; } = [];

    public Func<Vector3, float>? Floor { set { } }

    /// <summary>The wall's z at <paramref name="x"/> m from its middle: what a monster stops against.</summary>
    public float DepthAt(float x)
    {
        float u = 2f * x / _size.X;
        return _size.X * 0.08f * u * u;
    }

    public LightWall(Vector2 size, double at)
    {
        (_size, _at) = (size, at);
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_lightwall.gdshader"), RenderPriority = 1 };
        _material.SetShaderParameter("size", size);
        const int across = 24;
        var vertices = new Vector3[across * 6];
        var uvs = new Vector2[across * 6];
        for (int i = 0; i < across; i++)
        {
            float x0 = size.X * ((float)i / across - 0.5f), x1 = size.X * ((float)(i + 1) / across - 0.5f);
            Vector3 a = new(x0, 0f, DepthAt(x0)), b = new(x1, 0f, DepthAt(x1)), c = b + Vector3.Up * size.Y * 1.15f, d = a + Vector3.Up * size.Y * 1.15f;
            Vector3[] p = [a, b, c, a, c, d];
            for (int k = 0; k < 6; k++)
            {
                vertices[i * 6 + k] = p[k];
                uvs[i * 6 + k] = new Vector2(p[k].X, p[k].Y);
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        AddChild(new MeshInstance3D { Mesh = mesh, MaterialOverride = _material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public void Show(double t)
    {
        float since = (float)(t - _at);
        Visible = since >= 0f;
        if (!Visible) return;
        float u = Mathf.Clamp(since / 0.25f, 0f, 1f);
        float rise = (1f - Mathf.Pow(1f - u, 3f)) * (1f + (since > 0.25f ? 0.08f * Mathf.Exp(-(since - 0.25f) * 8f) : 0f));
        int n = 0;
        // the newest first, should there be more than the shader takes
        for (int i = Hits.Count - 1; i >= 0 && n < Most; i--)
        {
            float age = (float)(t - Hits[i].When);
            if (age >= 0f && age < HitLife) _hits[n++] = new Vector4(Hits[i].Where.X, Hits[i].Where.Y, age / HitLife, i);
        }
        _material.SetShaderParameter(TimeParam, (float)t);
        _material.SetShaderParameter(RiseParam, rise);
        _material.SetShaderParameter(CountParam, n);
        _material.SetShaderParameter(HitsParam, _hits);
    }
}
