using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The killing blow (#3121): a red crescent with a white core sweeping round the origin in its XY plane at <c>at</c>,
/// lingering as a line, then breaking into shards. Turn and tilt the node to aim it.
/// </summary>
public sealed partial class StrikeSlash : Node3D, IFilmPiece
{
    private const float From = 3.55f, To = -0.40f, Thick = 0.36f;
    private const float Sweep = 0.15f, Linger = 0.75f, Shatter = 0.8f;
    private static readonly StringName HeadParam = "head", ThinParam = "thin", SinceParam = "since";

    private readonly double _at;
    private readonly Node3D _scaled = new();
    private readonly MeshInstance3D _arc;
    private readonly MultiMeshInstance3D _shards;
    private readonly ShaderMaterial _blade, _broken;
    private float _radius = 6f;

    /// <summary>The crescent's outer radius in metres.</summary>
    public float Radius
    {
        get => _radius;
        init { _radius = value; _scaled.Scale = Vector3.One * value; }
    }

    public Func<Vector3, float>? Floor { set { } }

    public StrikeSlash(double at)
    {
        _at = at;
        _scaled.Scale = Vector3.One * _radius;
        AddChild(_scaled);
        _blade = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_slash.gdshader"), RenderPriority = 10 };
        _arc = new MeshInstance3D { Mesh = Crescent(), MaterialOverride = _blade, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _scaled.AddChild(_arc);

        _broken = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_slash_shard.gdshader") };
        _broken.SetShaderParameter("life", Shatter);
        _broken.SetShaderParameter("from_angle", From);
        _broken.SetShaderParameter("to_angle", To);
        _broken.SetShaderParameter("line_radius", 1f - Thick * 0.3f);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-0.8f, -0.4f, 0f), new Vector3(1f, -0.1f, 0f), new Vector3(-0.1f, 0.8f, 0f) };
        var shard = new ArrayMesh();
        shard.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = shard, InstanceCount = 90 };
        for (int i = 0; i < multi.InstanceCount; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-1.3f, -1f, -0.3f), new Vector3(2.6f, 2.3f, 0.6f));
        _shards = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = _broken, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _scaled.AddChild(_shards);
    }

    public void Show(double t)
    {
        float since = (float)(t - _at);
        _arc.Visible = since >= 0f && since < Linger;
        _shards.Visible = since >= Linger && since < Linger + Shatter;
        if (_arc.Visible)
        {
            float k = Mathf.Clamp(since / Sweep, 0f, 1f);
            _blade.SetShaderParameter(HeadParam, 1f - (1f - k) * (1f - k));
            _blade.SetShaderParameter(ThinParam, Mathf.SmoothStep(0f, 1f, (since - Sweep - 0.08f) / 0.3f));
        }
        if (_shards.Visible) _broken.SetShaderParameter(SinceParam, since - Linger);
    }

    // a unit arc, pointed at both ends, with a margin on each side for the glow
    private static ArrayMesh Crescent()
    {
        const int along = 96, across = 4;
        float[] v = [-0.3f, 0f, 0.6f, 1f, 1.3f];
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var index = new List<int>();
        for (int i = 0; i <= along; i++)
        {
            float u = i / (float)along;
            float angle = Mathf.Lerp(From, To, u);
            // thickest past the middle: the tail thins slowly, the point sharply
            float thick = Thick * Mathf.Max(Mathf.Pow(Mathf.Max(Mathf.Sin(Mathf.Pi * Mathf.Pow(u, 1.35f)), 0f), 0.85f), 0.012f);
            foreach (float x in v)
            {
                float r = 1f - thick * (1f - x);
                vertices.Add(new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, 0f));
                uv.Add(new Vector2(u, x));
            }
        }
        for (int i = 0; i < along; i++)
            for (int j = 0; j < across; j++)
            {
                int k = i * (across + 1) + j;
                index.AddRange([k, k + 1, k + across + 1, k + 1, k + across + 2, k + across + 1]);
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
