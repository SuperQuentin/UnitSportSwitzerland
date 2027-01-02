using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The red chain (#3150): glowing oval links, each through the next, laid at equal steps along <see cref="Path"/>
/// (smoothed here), in the piece's frame. <see cref="Grown"/> lets it shoot out, <see cref="ShattersAt"/> breaks it.
/// </summary>
public sealed partial class RedChain : Node3D, IFilmPiece
{
    // of a link 1 long: its wire's radius, its half width, and the step to the next link
    private const float Wire = 0.11f, HalfWidth = 0.32f, Pitch = 0.57f;
    private const int Smoothing = 8;
    private const float ShatterLife = 1.6f;
    private static readonly StringName TimeParam = "t", FadeParam = "fade";

    private readonly float _length;
    private readonly MultiMesh _links, _halos;
    private readonly ShaderMaterial _metal, _halo;
    private readonly MeshInstance3D _tip;
    private Vector3[] _points = new Vector3[512];
    private float[] _run = new float[512];
    private int _samples;

    /// <summary>
    /// The points the chain runs through at a time, from its first end; fill the same list each call. Unset: nothing shows.
    /// </summary>
    public Func<double, IReadOnlyList<Vector3>>? Path { get; set; }

    /// <summary>How much of the path's length is out, 0..1; unset: all of it.</summary>
    public Func<double, float>? Grown { get; init; }

    /// <summary>A link's size as a multiple of the link length, at so many metres along; unset: 1.</summary>
    public Func<float, float>? Size { get; init; }

    public double ShattersAt { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { set { } }

    public RedChain(int maxLinks, float linkLength)
    {
        _length = linkLength;
        _metal = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_chain.gdshader") };
        _halo = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_chain_halo.gdshader"), RenderPriority = 2 };
        _links = Many(Link(Wire, 10), maxLinks, _metal);
        _halos = Many(Link(Wire * 2.6f, 8), maxLinks, _halo);
        var flare = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_chain_flare.gdshader"), RenderPriority = 3 };
        _tip = new MeshInstance3D { Mesh = new QuadMesh { Size = Vector2.One }, MaterialOverride = flare, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(_tip);
    }

    /// <summary>Points of a helix round the Y axis of <paramref name="centre"/>, from -height/2 up to +height/2.</summary>
    public static Vector3[] Coil(Transform3D centre, float radius, float height, float turns, int points)
    {
        var coil = new Vector3[points];
        for (int i = 0; i < points; i++)
        {
            float k = i / (points - 1f), a = Mathf.Tau * turns * k;
            coil[i] = centre * new Vector3(Mathf.Cos(a) * radius, (k - 0.5f) * height, Mathf.Sin(a) * radius);
        }
        return coil;
    }

    public static Vector3[] Join(params IReadOnlyList<Vector3>[] parts)
    {
        var all = new List<Vector3>();
        foreach (var part in parts)
            for (int i = 0; i < part.Count; i++)
                if (all.Count == 0 || all[^1].DistanceSquaredTo(part[i]) > 1e-6f)
                    all.Add(part[i]);
        return [.. all];
    }

    public void Show(double t)
    {
        float broken = (float)(t - ShattersAt);
        var path = Path?.Invoke(Math.Min(t, ShattersAt));
        float grown = Mathf.Clamp(Grown?.Invoke(Math.Min(t, ShattersAt)) ?? 1f, 0f, 1f);
        Visible = path is { Count: > 1 } && grown > 0f && broken < ShatterLife;
        if (!Visible) return;
        Sample(path!);
        float total = _run[_samples - 1], out_ = total * grown;
        float fade = broken > 0f ? 1f - Mathf.SmoothStep(0.4f, ShatterLife, broken) : 1f;

        var normal = Vector3.Zero;
        int at = 0;
        Vector3 low = At(0f), high = low, last = low;
        float biggest = 0f, s = 0f;
        int n = 0;
        while (n < _links.InstanceCount)
        {
            float size = _length * Mathf.Max(Size?.Invoke(s) ?? 1f, 0.01f), step = size * Pitch;
            float middle = s + step * 0.5f;
            if (middle > out_) break;
            var centre = At(middle);
            var along = (At(Mathf.Min(middle + step * 0.5f, total)) - At(Mathf.Max(middle - step * 0.5f, 0f))).Normalized();
            if (along.LengthSquared() < 0.5f) along = Vector3.Down;
            // carried from link to link, so the chain never twists on itself
            var carried = normal - along * normal.Dot(along);
            normal = carried.LengthSquared() > 1e-4f ? carried.Normalized()
                : along.Cross(Mathf.Abs(along.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
            var side = n % 2 == 0 ? normal : along.Cross(normal);
            var basis = new Basis(along * size, side * size, along.Cross(side) * size);
            var place = new Transform3D(basis, centre);
            if (broken > 0f)
            {
                float N(int k) => FilmMesh.Noise(n * 7 + k) - 0.5f;
                var fly = new Vector3(N(0), N(1) + 0.4f, N(2)).Normalized() * size * (6f + 10f * FilmMesh.Noise(n * 7 + 3));
                var spin = new Basis(new Vector3(N(4), N(5), N(6)).Normalized(), broken * (3f + 8f * FilmMesh.Noise(n * 7 + 4)));
                var moved = centre + fly * (1f - Mathf.Exp(-broken * 3f)) / 2f + Vector3.Down * (broken * broken * 2.5f);
                place = new Transform3D((spin * basis).Scaled(Vector3.One * Mathf.Max(fade, 0.01f)), moved);
            }
            _links.SetInstanceTransform(n, place);
            _halos.SetInstanceTransform(n, place);
            low = low.Min(place.Origin);
            high = high.Max(place.Origin);
            biggest = Mathf.Max(biggest, size);
            last = centre;
            s += step;
            n++;
        }
        _links.VisibleInstanceCount = _halos.VisibleInstanceCount = n;
        var box = new Aabb(low, high - low).Grow(biggest * 1.5f);
        _links.CustomAabb = _halos.CustomAabb = box;
        _metal.SetShaderParameter(TimeParam, (float)t);
        _halo.SetShaderParameter(TimeParam, (float)t);
        _halo.SetShaderParameter(FadeParam, fade);

        // a flare at the flying end, and the flash of the break
        _tip.Visible = n > 0 && (grown < 0.999f && broken < 0f || broken is > 0f and < 0.2f);
        if (!_tip.Visible) return;
        _tip.Position = broken > 0f ? (low + high) * 0.5f : last;
        _tip.Scale = Vector3.One * (broken > 0f ? (high - low).Length() * 0.6f * (1f - broken / 0.2f) + 0.01f : biggest * 4f);

        Vector3 At(float run)
        {
            // runs are asked mostly in order: walk from the last one
            while (at > 0 && _run[at] > run) at--;
            while (at < _samples - 2 && _run[at + 1] < run) at++;
            float span = _run[at + 1] - _run[at];
            return _points[at].Lerp(_points[at + 1], span > 1e-6f ? Mathf.Clamp((run - _run[at]) / span, 0f, 1f) : 0f);
        }
    }

    // Catmull-Rom through the path's points, with the length run to each sample
    private void Sample(IReadOnlyList<Vector3> path)
    {
        int count = path.Count, need = (count - 1) * Smoothing + 1;
        if (need > _points.Length)
        {
            _points = new Vector3[need * 2];
            _run = new float[need * 2];
        }
        _samples = need;
        for (int i = 0; i < need; i++)
        {
            int k = Math.Min(i / Smoothing, count - 2);
            float u = (i - k * Smoothing) / (float)Smoothing;
            Vector3 b = path[k], c = path[k + 1], a = k > 0 ? path[k - 1] : b * 2f - c, d = k + 2 < count ? path[k + 2] : c * 2f - b;
            float u2 = u * u, u3 = u2 * u;
            _points[i] = 0.5f * (2f * b + (c - a) * u + (2f * a - 5f * b + 4f * c - d) * u2 + (3f * b - a - 3f * c + d) * u3);
            _run[i] = i == 0 ? 0f : _run[i - 1] + _points[i].DistanceTo(_points[i - 1]);
        }
    }

    private MultiMesh Many(ArrayMesh mesh, int count, Material material)
    {
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh, InstanceCount = count, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        return multi;
    }

    // an oval of wire in XY, 1 long on the outside
    private static ArrayMesh Link(float wire, int sides)
    {
        const int cap = 10;
        float round = HalfWidth - Wire, straight = 0.5f - Wire - round;
        var path = new List<(Vector3 At, Vector3 Out)>();
        foreach (float end in new[] { 1f, -1f })
            for (int i = 0; i <= cap; i++)
            {
                float a = -Mathf.Pi / 2f + Mathf.Pi * i / cap;
                var o = new Vector3(Mathf.Cos(a) * end, Mathf.Sin(a) * end, 0f);
                path.Add((new Vector3(straight * end, 0f, 0f) + o * round, o));
            }
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var index = new List<int>();
        for (int i = 0; i < path.Count; i++)
            for (int j = 0; j < sides; j++)
            {
                float b = Mathf.Tau * j / sides;
                var n = path[i].Out * Mathf.Cos(b) + Vector3.Back * Mathf.Sin(b);
                vertices.Add(path[i].At + n * wire);
                normals.Add(n);
            }
        for (int i = 0; i < path.Count; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = i * sides + j, b = i * sides + (j + 1) % sides;
                int c = (i + 1) % path.Count * sides + j, d = (i + 1) % path.Count * sides + (j + 1) % sides;
                Wind(a, b, d);
                Wind(a, d, c);
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;

        // clockwise seen from outside
        void Wind(int a, int b, int c)
        {
            bool turned = (vertices[b] - vertices[a]).Cross(vertices[c] - vertices[a]).Dot(normals[a] + normals[b] + normals[c]) > 0f;
            index.Add(a);
            index.Add(turned ? c : b);
            index.Add(turned ? b : c);
        }
    }
}
