using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Hundreds of Collectors charging toward -Z (#3150): four poses of the real Collector's run, baked once and drawn by
/// instances. They start in <c>area</c> (x across, z deep, from <see cref="From"/> toward +Z), run at
/// <see cref="Speed"/>, pile up behind <see cref="StopsAt"/> and, from <see cref="BurnFrom"/>, burn away like paper in a
/// wave from the front, with embers rising off them.
/// </summary>
public sealed partial class Horde : Node3D, IFilmPiece
{
    private const int Poses = 4, Embers = 12;
    private const float BurnSeconds = 1.3f, WaveSpeed = 14f;
    private static readonly StringName TimeParam = "t";
    private static ArrayMesh[]? _baked;
    private static float _cycle;

    private readonly int _count;
    private readonly float[] _x, _z, _phase, _size;
    private readonly MultiMesh[] _poses = new MultiMesh[Poses];
    private readonly int[] _used = new int[Poses];
    private readonly MultiMesh _embers;
    private readonly ShaderMaterial _emberMaterial;
    private bool _placed;

    /// <summary>Where the front rank's middle starts, in the piece's frame.</summary>
    public Vector3 From { get; init; }
    /// <summary>Metres a second toward -Z.</summary>
    public float Speed { get; init; } = 5f;
    /// <summary>The z the front rank does not pass; the ranks pile up behind it.</summary>
    public float StopsAt { get; init; } = float.NegativeInfinity;
    /// <summary>When the burning starts: the front first, then back at 14 m a second.</summary>
    public double BurnFrom { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { private get; set; }

    public Horde(int count, Vector2 area, int seed)
    {
        _count = count;
        (_x, _z, _phase, _size) = (new float[count], new float[count], new float[count], new float[count]);
        Bake();
        // jittered ranks, so no two stand in each other
        int across = Math.Max(1, Mathf.RoundToInt(Mathf.Sqrt(count * area.X / Math.Max(area.Y, 0.1f))));
        int deep = (count + across - 1) / across;
        for (int i = 0; i < count; i++)
        {
            float N(int k) => FilmMesh.Noise(seed * 131 + i * 11 + k);
            int column = i % across, rank = i / across;
            _x[i] = ((column + 0.5f + (N(0) - 0.5f) * 0.8f) / across - 0.5f) * area.X;
            _z[i] = (rank + N(1) * 0.8f) / deep * area.Y;
            _phase[i] = N(2);
            _size[i] = 0.85f + 0.3f * N(3);
        }
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_horde.gdshader") };
        for (int p = 0; p < Poses; p++)
        {
            _poses[p] = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = _baked![p], InstanceCount = count, VisibleInstanceCount = 0 };
            AddChild(new MultiMeshInstance3D { Multimesh = _poses[p], MaterialOverride = material, CustomAabb = new Aabb(Vector3.One * -500f, Vector3.One * 1000f) });
        }
        _emberMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_embers.gdshader") };
        var shard = new ArrayMesh();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new[] { new Vector3(-0.2f, -0.13f, 0f), new Vector3(0.26f, -0.06f, 0f), new Vector3(-0.02f, 0.24f, 0f) };
        shard.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _embers = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true, Mesh = shard, InstanceCount = count * Embers, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _embers, MaterialOverride = _emberMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(Vector3.One * -500f, Vector3.One * 1000f),
        });
    }

    // four steps of the real Collector's run, once for every horde
    private static void Bake()
    {
        if (_baked != null) return;
        const float pace = 4f;
        var figure = new FilmFigure("Collector") { Beats = [new(0, Vector2.Zero, 0f, Move.Run, Blend: 0f), new(10, new Vector2(0f, -pace * 10f), 0f, Move.Run)] };
        // a stride of the rig at this pace (its legs are 1.05 and it is 1.35 times a man)
        _cycle = 1f / (Avatar.HumanMeshBuilder.Cadence(pace / (1.35f * 1.05f)) * 0.5f);
        var meshes = new ArrayMesh[Poses];
        for (int p = 0; p < Poses; p++)
        {
            double t = 1.0 + p * _cycle / Poses;
            figure.Show(t);
            meshes[p] = figure.BakeStillAtOrigin(0.035f);
        }
        figure.Free();
        _baked = meshes;
    }

    private Vector3 At(int i, double t)
    {
        float z = From.Z + _z[i] - Speed * (float)t;
        // the ones behind stop further back, squeezed together
        float stop = StopsAt + _z[i] * 0.45f;
        z = Mathf.Max(z, stop);
        var at = new Vector3(From.X + _x[i], From.Y, z);
        at.Y += Floor?.Invoke(at) ?? 0f;
        return at;
    }

    private double BurnsAt(int i) => BurnFrom + _z[i] / WaveSpeed + _phase[i] * 0.25f;

    public void Show(double t)
    {
        if (!_placed && !double.IsPositiveInfinity(BurnFrom)) PlaceEmbers();
        for (int p = 0; p < Poses; p++) _used[p] = 0;
        for (int i = 0; i < _count; i++)
        {
            double burns = BurnsAt(i);
            float burn = t > burns ? (float)(t - burns) / BurnSeconds : 0f;
            if (burn >= 1f) continue;
            // a burning one halts where it caught
            double when = Math.Min(t, burns);
            var at = At(i, when);
            bool stopped = at.Z <= StopsAt + _z[i] * 0.45f + 0.001f;
            float beat = (float)when / _cycle * (stopped ? 0.5f : 1f) * (Speed > 0f ? 1f : 0f) + _phase[i];
            int pose = (int)(Mathf.PosMod(beat, 1f) * Poses) % Poses;
            float lean = stopped ? -0.05f : -0.2f;
            // the crushed ones heave
            float shove = stopped ? 0.12f * Mathf.Sin((float)when * 9f + _phase[i] * 20f) : 0f;
            var basis = (new Basis(Vector3.Up, (_phase[i] - 0.5f) * 0.3f) * new Basis(Vector3.Right, lean)).Scaled(Vector3.One * _size[i]);
            int k = _used[pose]++;
            _poses[pose].SetInstanceTransform(k, new Transform3D(basis, at + new Vector3(0f, 0f, shove)));
            _poses[pose].SetInstanceCustomData(k, new Color(burn, _phase[i], 0f, 0f));
        }
        for (int p = 0; p < Poses; p++) _poses[p].VisibleInstanceCount = _used[p];
        _embers.VisibleInstanceCount = double.IsPositiveInfinity(BurnFrom) ? 0 : _count * Embers;
        _emberMaterial.SetShaderParameter(TimeParam, (float)t);
    }

    // where each burns is fixed, so its embers are laid once
    private void PlaceEmbers()
    {
        _placed = true;
        for (int i = 0; i < _count; i++)
        {
            double burns = BurnsAt(i);
            var at = At(i, burns);
            for (int e = 0; e < Embers; e++)
            {
                float N(int k) => FilmMesh.Noise(i * 97 + e * 7 + k);
                var p = at + new Vector3((N(0) - 0.5f) * 1.0f, 0.3f + N(1) * 2.0f, (N(2) - 0.5f) * 0.8f) * _size[i];
                _embers.SetInstanceTransform(i * Embers + e, new Transform3D(Basis.Identity, p));
                _embers.SetInstanceCustomData(i * Embers + e, new Color((float)burns + N(3) * 0.8f, N(4), N(5), N(6)));
            }
        }
    }
}
