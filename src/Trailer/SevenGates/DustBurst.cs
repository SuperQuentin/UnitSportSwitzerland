using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A giant coming down (#3150): from <c>at</c> a ring of dust puffs, straw and clods of earth bursting from the origin,
/// <c>size</c> metres the ring's radius, gone 2.5 s later.
/// </summary>
public sealed partial class DustBurst : Node3D, IFilmPiece
{
    private const float Last = 2.5f;
    private const int Puffs = 52, Straws = 110, Clods = 34;

    private readonly double _at;
    private readonly float _size;
    private readonly MultiMeshInstance3D _puffs, _straws, _clods;

    public Func<Vector3, float>? Floor { set { } }

    /// <param name="straw">The wheat field's dust, with straw in it; false: grey dust and stones.</param>
    public DustBurst(double at, float size, bool straw = true)
    {
        (_at, _size) = (at, size);
        var puff = new FilmMesh();
        puff.Ball(Vector3.Zero, Vector3.One, new Color(straw ? "d9bd8a" : "b9aea6"), 9, 6, lumps: 0.22f, seed: 3);
        var stalk = new FilmMesh();
        stalk.Box(Vector3.Zero, new Vector3(0.075f, 0.8f, 0.04f), new Color("e6b94a"));
        var clod = new FilmMesh();
        clod.Ball(Vector3.Zero, new Vector3(1f, 0.7f, 0.85f), new Color(straw ? "6a4a30" : "5c5350"), 6, 4, lumps: 0.35f, seed: 9);
        _puffs = Many(puff, Puffs);
        _straws = Many(stalk, Straws);
        _clods = Many(clod, Clods);
        _straws.Visible = straw;
    }

    public void Show(double t)
    {
        float s = (float)(t - _at);
        Visible = s >= 0f && s < Last;
        if (!Visible) return;
        float scale = _size / 6f;
        for (int i = 0; i < Puffs; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 17 + k);
            // two rows: a low fast ring and slower billows inside it
            bool inner = i % 4 == 0;
            float a = i * 2.39996f;
            float reach = _size * (inner ? 0.25f + 0.35f * N(0) : 0.85f + 0.35f * N(0));
            float out_ = _size * 0.15f + reach * (1f - Mathf.Exp(-s * 3.2f));
            float grow = 1f - Mathf.Exp(-s * 14f);
            float shrink = 1f - Mathf.SmoothStep(0.9f + 0.6f * N(1), Last, s);
            float radius = scale * (inner ? 1.1f + 0.7f * N(2) : 0.65f + 0.7f * N(2)) * grow * shrink * (1f + 0.25f * Mathf.Min(s, 1.5f));
            radius = Mathf.Max(radius, 0.001f);
            float rise = scale * (inner ? 0.8f + 2.2f * N(3) : 0.1f + 0.5f * N(3)) * (1f - Mathf.Exp(-s * 1.8f));
            var turn = new Basis(new Vector3(N(4) - 0.5f, 1f, N(5) - 0.5f).Normalized(), N(6) * Mathf.Tau + s * (N(7) - 0.5f) * 2f);
            _puffs.Multimesh.SetInstanceTransform(i, new Transform3D(turn.Scaled(new Vector3(radius, radius * 0.82f, radius)),
                new Vector3(Mathf.Cos(a) * out_, radius * 0.45f + rise, Mathf.Sin(a) * out_)));
        }
        Throw(_straws.Multimesh, Straws, s, 41, scale, 1f, 2.2f);
        Throw(_clods.Multimesh, Clods, s, 997, scale, 0.16f, 0f);
    }

    // ballistic bits, lying where they land, shrinking away at the end
    private void Throw(MultiMesh multi, int count, float s, int seed, float scale, float size, float drag)
    {
        float shrink = 1f - Mathf.SmoothStep(Last - 0.6f, Last, s);
        for (int i = 0; i < count; i++)
        {
            float N(int k) => FilmMesh.Noise(seed + i * 23 + k);
            float a = N(0) * Mathf.Tau, out_ = _size * (0.25f + 0.75f * N(1));
            float up = Mathf.Sqrt(_size) * (1.6f + 2.6f * N(2));
            // straw is slowed by the air
            float time = drag > 0f ? (1f - Mathf.Exp(-s * drag)) / drag * 2f : s;
            float land = 2f * up / 9.8f;
            float u = Mathf.Min(time, land);
            float y = up * u - 4.9f * u * u + 0.05f;
            float at = _size * 0.15f + out_ * (u / Mathf.Max(land, 0.1f));
            var turn = time >= land ? new Basis(Vector3.Up, N(3) * Mathf.Tau) * new Basis(Vector3.Right, Mathf.Pi / 2f)
                : new Basis(new Vector3(N(3) - 0.5f, N(4) - 0.5f, N(5) - 0.5f).Normalized(), time * (5f + 9f * N(6)));
            float big = Mathf.Max(scale, 0.35f) * (size < 0.5f ? size * 2f * (0.5f + N(7)) : 0.7f + 0.7f * N(7)) * shrink;
            multi.SetInstanceTransform(i, new Transform3D(turn.Scaled(Vector3.One * Mathf.Max(big, 0.001f)), new Vector3(Mathf.Cos(a) * at, y, Mathf.Sin(a) * at)));
        }
    }

    private MultiMeshInstance3D Many(FilmMesh mesh, int count)
    {
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = mesh.Build(), InstanceCount = count };
        for (int i = 0; i < count; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-2f * _size, -1f, -2f * _size), new Vector3(4f * _size, 2.5f * _size, 4f * _size));
        var node = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = FilmMesh.Lit };
        AddChild(node);
        return node;
    }
}
