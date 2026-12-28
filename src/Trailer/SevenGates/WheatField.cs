using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Ripe wheat 0.9 m high (#3150) over <c>size</c> metres (x, z), centred on the origin, swaying. Clumps stand on
/// <see cref="Floor"/>, placed once at the first <see cref="Show"/>; <see cref="Clear"/> circles stay bare.
/// </summary>
public sealed partial class WheatField : Node3D, IFilmPiece
{
    /// <summary>
    /// Stalks pressed down from <paramref name="At"/> within an ellipse at <paramref name="Centre"/> (x, z) of half
    /// axes <paramref name="Half"/> (across, along), its long axis turned <paramref name="Heading"/> degrees clockwise
    /// from -Z; they lie away from the middle and, with <paramref name="Sweep"/> above 0, toward the heading.
    /// </summary>
    public readonly record struct Flattening(double At, Vector2 Centre, Vector2 Half, float Heading = 0f, float Sweep = 0f);

    private const float Spacing = 0.36f, Wave = 0.35f;
    private const int Flats = 4;
    private static readonly StringName TimeParam = "t", SinceParam = "since";

    private readonly Vector2 _size;
    private readonly int _seed;
    private readonly ShaderMaterial _material;
    private readonly MultiMesh _multi;
    private readonly float[] _since = new float[Flats];
    private Func<Vector3, float>? _floor;
    private Flattening[] _flatten = [];
    private bool _placed;

    public Func<Vector3, float>? Floor { set { _floor = value; _placed = false; } }

    /// <summary>Circles (x, z, radius) left bare, for actors and the camera.</summary>
    public IReadOnlyList<Vector3> Clear { get; init; } = [];

    /// <summary>Up to four landings.</summary>
    public IReadOnlyList<Flattening> FlattenAt
    {
        get => _flatten;
        init
        {
            _flatten = [.. value];
            var centres = new Vector4[Flats];
            var axes = new Vector4[Flats];
            for (int i = 0; i < Math.Min(Flats, _flatten.Length); i++)
            {
                var f = _flatten[i];
                float a = Mathf.DegToRad(f.Heading);
                centres[i] = new Vector4(f.Centre.X, f.Centre.Y, f.Half.X, f.Half.Y);
                axes[i] = new Vector4(Mathf.Sin(a), -Mathf.Cos(a), f.Sweep, 0f);
            }
            _material.SetShaderParameter("centres", centres);
            _material.SetShaderParameter("axes", axes);
            _material.SetShaderParameter("flats", Math.Min(Flats, _flatten.Length));
        }
    }

    public WheatField(Vector2 size, int seed)
    {
        (_size, _seed) = (size, seed);
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_wheat.gdshader") };
        _material.SetShaderParameter("wave", Wave);
        _multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = Clump(seed) };
        AddChild(new MultiMeshInstance3D { Multimesh = _multi, MaterialOverride = _material });
    }

    public void Show(double t)
    {
        if (!_placed) Place();
        _material.SetShaderParameter(TimeParam, (float)t);
        for (int i = 0; i < Flats; i++) _since[i] = i < _flatten.Length ? (float)(t - _flatten[i].At) : -1f;
        _material.SetShaderParameter(SinceParam, _since);
    }

    private void Place()
    {
        _placed = true;
        var spots = new List<Color>();
        int across = Mathf.CeilToInt(_size.X / Spacing), deep = Mathf.CeilToInt(_size.Y / Spacing);
        float low = 0f, high = 0f;
        for (int j = 0; j < deep; j++)
            for (int i = 0; i < across; i++)
            {
                int n = _seed * 7919 + j * across + i;
                float x = -_size.X / 2f + (i + 0.5f + FilmMesh.Noise(n * 3, -0.4f, 0.4f)) * _size.X / across;
                float z = -_size.Y / 2f + (j + 0.5f + FilmMesh.Noise(n * 3 + 1, -0.4f, 0.4f)) * _size.Y / deep;
                bool bare = false;
                foreach (var c in Clear)
                    if (new Vector2(x - c.X, z - c.Y).LengthSquared() < (c.Z + 0.2f) * (c.Z + 0.2f)) { bare = true; break; }
                if (bare) continue;
                float y = _floor?.Invoke(new Vector3(x, 0f, z)) ?? 0f;
                (low, high) = (Mathf.Min(low, y), Mathf.Max(high, y));
                spots.Add(new Color(x, y, z, FilmMesh.Noise(n * 3 + 2)));
            }
        _multi.InstanceCount = 0;
        _multi.InstanceCount = spots.Count;
        // the shader places each clump from its custom data
        for (int i = 0; i < spots.Count; i++)
        {
            _multi.SetInstanceTransform(i, Transform3D.Identity);
            _multi.SetInstanceCustomData(i, spots[i]);
        }
        _multi.CustomAabb = new Aabb(new Vector3(-_size.X / 2f - 1f, low - 0.1f, -_size.Y / 2f - 1f), new Vector3(_size.X + 2f, high - low + 1.5f, _size.Y + 2f));
    }

    // a sheaf of stalks, each with its ear and a blade of leaf
    private static ArrayMesh Clump(int seed)
    {
        var m = new FilmMesh();
        Color stalk = new("c29a3c"), ear = new("e8b643"), deep = new("c98a2a"), leaf = new("a9902f");
        for (int i = 0; i < 9; i++)
        {
            float N(int k) => FilmMesh.Noise(seed * 101 + i * 13 + k);
            float a = i * 2.4f, r = 0.04f + 0.17f * Mathf.Sqrt((i + 0.5f) / 9f);
            var foot = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            var lean = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (0.03f + 0.09f * N(0));
            float height = 0.68f + 0.14f * N(1);
            var neck = foot + lean + Vector3.Up * height;
            var mid = foot + lean * 0.35f + Vector3.Up * height * 0.55f;
            m.Cone(foot, mid, 0.015f, 0.013f, stalk * (0.8f + 0.3f * N(2)), 3, smooth: false);
            m.Cone(mid, neck, 0.013f, 0.01f, stalk, 3, smooth: false);
            var nod = (Vector3.Up + lean * (2f + 2f * N(3))).Normalized();
            var colour = (N(4) < 0.3f ? deep : ear) * (0.92f + 0.2f * N(5));
            var basis = new Basis(new Quaternion(Vector3.Up, nod));
            m.Ball(neck + nod * 0.075f, new Vector3(0.034f, 0.095f, 0.028f), colour, 5, 4, basis);
            // the beard
            foreach (float side in new[] { -1f, 0f, 1f })
            {
                var from = neck + nod * 0.11f;
                var to = from + (nod + basis.X * side * 0.4f).Normalized() * 0.11f;
                m.Tri(from - basis.X * 0.006f, from + basis.X * 0.006f, to, colour * 1.1f, basis.Z);
                m.Tri(from - basis.X * 0.006f, from + basis.X * 0.006f, to, colour * 1.1f, -basis.Z);
            }
            var tip = mid + new Vector3(Mathf.Cos(a + 1.7f), 0.35f, Mathf.Sin(a + 1.7f)) * 0.17f;
            var wide = (tip - mid).Cross(Vector3.Up).Normalized() * 0.014f;
            var low = mid - Vector3.Up * (0.15f * N(6));
            m.Tri(low - wide, low + wide, tip, leaf, Vector3.Up);
            m.Tri(low - wide, low + wide, tip, leaf, Vector3.Down);
        }
        return m.Build();
    }
}
