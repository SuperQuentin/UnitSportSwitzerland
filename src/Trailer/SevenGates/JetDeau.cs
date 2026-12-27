using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Geneva's Jet d'Eau (#3121): 140 m of white water from the origin, its veil falling back towards +X.
/// From <c>cutAt</c> it is severed on a slant at mid height and the top falls.
/// </summary>
public sealed partial class JetDeau : Node3D, IFilmPiece
{
    private const float Height = 140f, CutY = 66f, Slope = 1.1f;
    private static readonly StringName TimeParam = "t", PartParam = "part", SinceParam = "since", DropParam = "drop",
        GoneParam = "gone", CutYParam = "cut_y", SlopeParam = "cut_slope", HeightParam = "height";

    private readonly double? _cutAt;
    private readonly Node3D _upper = new();
    private readonly MeshInstance3D _top;
    private readonly ShaderMaterial _lowerWater, _upperWater, _veil;

    public Func<Vector3, float>? Floor { set { } }

    public JetDeau(double? cutAt = null)
    {
        _cutAt = cutAt;
        var column = Column();
        var shader = GD.Load<Shader>("res://shaders/film_jet.gdshader");
        ShaderMaterial Water(float part)
        {
            var m = new ShaderMaterial { Shader = shader };
            m.SetShaderParameter(PartParam, part);
            m.SetShaderParameter(CutYParam, CutY);
            m.SetShaderParameter(SlopeParam, Slope);
            m.SetShaderParameter(HeightParam, Height);
            return m;
        }
        _lowerWater = Water(cutAt == null ? 0f : 1f);
        _upperWater = Water(2f);
        _veil = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_jet_veil.gdshader") };
        AddChild(new MeshInstance3D { Mesh = column, MaterialOverride = _lowerWater, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        AddChild(_upper);
        _top = new MeshInstance3D { Mesh = column, MaterialOverride = _upperWater, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _upper.AddChild(_top);
        _upper.AddChild(new MeshInstance3D { Mesh = Veil(), MaterialOverride = _veil, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    public void Show(double t)
    {
        float cut = _cutAt is { } at ? (float)(t - at) : -1f;
        float since = Mathf.Max(cut, 0f);
        float drop = 7f * since * since + 2f * since;
        var pivot = new Vector3(0f, CutY, 0f);
        var turn = new Basis(Vector3.Back, Mathf.Min(since * since * 0.06f, 0.7f));
        _upper.Transform = new Transform3D(turn, pivot - turn * pivot + new Vector3(-7f * (1f - Mathf.Exp(-since * 2f)), -drop, 0f));
        // whole until the cut: one column, the veil hanging from its top, which falls with the upper part
        _upper.Visible = drop < Height;
        _top.Visible = cut >= 0f;

        _lowerWater.SetShaderParameter(TimeParam, (float)t);
        _lowerWater.SetShaderParameter(PartParam, cut >= 0f ? 1f : 0f);
        _lowerWater.SetShaderParameter(SinceParam, since);
        _upperWater.SetShaderParameter(TimeParam, (float)t);
        _upperWater.SetShaderParameter(SinceParam, since);
        _upperWater.SetShaderParameter(DropParam, drop);
        _veil.SetShaderParameter(TimeParam, (float)t);
        _veil.SetShaderParameter(DropParam, drop);
        _veil.SetShaderParameter(GoneParam, Mathf.Clamp((since - 0.6f) / 3f, 0f, 1f));
    }

    /// <summary>The tube from the water to the crown: narrow at the foot, fanned at the top, closed in a dome; a foam mound round its foot.</summary>
    private static ArrayMesh Column()
    {
        const int sides = 28, rings = 70;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var index = new List<int>();
        void Tube(Func<float, (float Y, float R)> profile, int count)
        {
            int start = vertices.Count;
            for (int j = 0; j <= count; j++)
            {
                var (y, r) = profile(j / (float)count);
                for (int i = 0; i <= sides; i++)
                {
                    float a = i % sides * Mathf.Tau / sides;
                    vertices.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                    normals.Add(new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
                }
            }
            for (int j = 0; j < count; j++)
                for (int i = 0; i < sides; i++)
                {
                    int k = start + j * (sides + 1) + i;
                    index.AddRange([k, k + 1, k + sides + 1, k + 1, k + sides + 2, k + sides + 1]);
                }
        }
        Tube(v =>
        {
            float fan = 2.9f + 4.6f * Mathf.Pow(v, 2.2f);
            float dome = v > 0.93f ? Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow((v - 0.93f) / 0.07f, 2f))) : 1f;
            return (v * Height, fan * Mathf.Max(dome, 0.05f));
        }, rings);
        Tube(v => (v * 11f, Mathf.Lerp(14f, 0.5f, Mathf.Sqrt(v))), 6);   // foam at the foot
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>Three curtains between the column and the arc the water falls by, a little apart in depth.</summary>
    private static ArrayMesh Veil()
    {
        const int across = 24, down = 48;
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        var uv2 = new List<Vector2>();
        var index = new List<int>();
        for (int layer = 0; layer < 3; layer++)
        {
            int start = vertices.Count;
            float reach = 46f - layer * 8f;
            for (int j = 0; j <= down; j++)
                for (int i = 0; i <= across; i++)
                {
                    float k = i / (float)across, s = j / (float)down;
                    float x = 3.5f + k * reach * Mathf.Pow(s, 0.55f);
                    // the outer water leaves the top sideways before it drops
                    float y = (Height - 2f - layer * 3f) * (1f - Mathf.Pow(s, 1f + 0.9f * k));
                    vertices.Add(new Vector3(x, y, (layer - 1) * (1f + 6f * s)));
                    uv.Add(new Vector2(k, s));
                    uv2.Add(new Vector2(layer / 3f, 0f));
                }
            for (int j = 0; j < down; j++)
                for (int i = 0; i < across; i++)
                {
                    int q = start + j * (across + 1) + i;
                    index.AddRange([q, q + 1, q + across + 1, q + 1, q + across + 2, q + across + 1]);
                }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = uv2.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
