using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A slab of mountain <c>size</c> m across breaking off (#3150): faceted rocks that hang together at <c>from</c> until
/// <c>at</c>, then slide and fall onto <c>to</c> within 1.6 s and stay there as a heap, with dust. Positions are in the piece's frame.
/// </summary>
public sealed partial class RockSlide : Node3D, IFilmPiece
{
    public const float Fall = 1.6f;
    private const int Rocks = 22;

    private readonly double _at;
    private readonly float _size;
    private readonly Vector3 _from, _to;
    private readonly MeshInstance3D[] _rocks = new MeshInstance3D[Rocks];
    private readonly Vector3[] _start = new Vector3[Rocks], _end = new Vector3[Rocks], _axis = new Vector3[Rocks];
    private readonly float[] _turn = new float[Rocks], _late = new float[Rocks];
    private readonly DustBurst _torn, _landed;

    public Func<Vector3, float>? Floor { set { } }

    public RockSlide(double at, Vector3 from, Vector3 to, float size)
    {
        (_at, _from, _to, _size) = (at, from, to, size);
        Color[] stone = [new("8a8078"), new("6e655f"), new("a0958a"), new("5a5450"), new("7b6a58")];
        for (int i = 0; i < Rocks; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 19 + k + 5);
            // two big ones make the slab, the rest break off round them
            float r = size * (i < 2 ? 0.27f : i < 8 ? 0.17f : 0.09f) * (0.8f + 0.4f * N(0));
            var mesh = Rock(r, i * 41 + 3, stone[i % stone.Length]);
            AddChild(_rocks[i] = new MeshInstance3D { Mesh = mesh, MaterialOverride = FilmMesh.Lit });
            // together: a leaning slab; landed: a mound, the big ones at the bottom
            float a = i * 2.39996f, out_ = Mathf.Sqrt((i + 0.5f) / Rocks);
            _start[i] = from + new Vector3(Mathf.Cos(a) * out_ * size * 0.55f, Mathf.Sin(a) * out_ * size * 0.48f, (N(1) - 0.5f) * size * 0.16f);
            float spread = size * (i < 2 ? 0.18f : 0.55f) * out_;
            float high = i < 2 ? r * 0.55f : r * 0.4f + (1f - out_) * size * 0.22f * N(2);
            _end[i] = to + new Vector3(Mathf.Cos(a) * spread, high, Mathf.Sin(a) * spread);
            _axis[i] = new Vector3(N(3) - 0.5f, N(4) - 0.5f, N(5) - 0.5f).Normalized();
            _turn[i] = 1f + 3.5f * N(6);
            _late[i] = i < 2 ? 0f : 0.22f * N(7);
        }
        _torn = new DustBurst(at, size * 0.35f) { Position = from + Vector3.Down * size * 0.25f };
        _landed = new DustBurst(at + Fall - 0.15, size * 0.75f) { Position = to };
        AddChild(_torn);
        AddChild(_landed);
    }

    public void Show(double t)
    {
        float since = (float)(t - _at);
        for (int i = 0; i < Rocks; i++)
        {
            // it cracks, leans out, then drops with gathering speed
            float u = Mathf.Clamp((since - _late[i]) / (Fall - _late[i]), 0f, 1f);
            float fall = u * u * (0.4f + 0.6f * u);
            var p = _start[i].Lerp(_end[i], fall);
            // over the lip before it falls
            p.Y += Mathf.Max(_start[i].Y - _end[i].Y, 0f) * (u - fall) * 0.55f;
            float shake = since is > -0.3f and < 0f ? _size * 0.008f * Mathf.Sin(since * 70f + i * 2f) : 0f;
            p.X += shake;
            // flat while it is the slab, round once broken
            _rocks[i].Transform = new Transform3D(new Basis(_axis[i], _turn[i] * fall) * Basis.FromScale(new Vector3(1f, 1f, Mathf.Lerp(0.55f, 1f, fall))), p);
        }
        _torn.Show(t);
        _landed.Show(t);
    }

    /// <summary>A flat-faced boulder of about radius <paramref name="r"/>.</summary>
    internal static ArrayMesh Rock(float r, int seed, Color colour)
    {
        float g = (1f + Mathf.Sqrt(5f)) / 2f;
        var v = new List<Vector3>
        {
            new(-1, g, 0), new(1, g, 0), new(-1, -g, 0), new(1, -g, 0), new(0, -1, g), new(0, 1, g),
            new(0, -1, -g), new(0, 1, -g), new(g, 0, -1), new(g, 0, 1), new(-g, 0, -1), new(-g, 0, 1),
        };
        int[] f = [0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
            3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1];
        Vector3 Out(Vector3 d)
        {
            var n = d.Normalized();
            // the same point gives the same lump, whichever face asks
            int key = Mathf.RoundToInt(n.X * 37f) * 7 + Mathf.RoundToInt(n.Y * 37f) * 113 + Mathf.RoundToInt(n.Z * 37f) * 1009;
            return n * r * (0.68f + 0.6f * FilmMesh.Noise(seed + key));
        }
        var m = new FilmMesh();
        for (int i = 0; i < f.Length; i += 3)
        {
            Vector3 a = v[f[i]], b = v[f[i + 1]], c = v[f[i + 2]];
            Vector3 ab = Out(a + b), bc = Out(b + c), ca = Out(c + a), pa = Out(a), pb = Out(b), pc = Out(c);
            int k = 0;
            foreach (var (x, y, z) in new[] { (pa, ab, ca), (ab, pb, bc), (ca, bc, pc), (ab, bc, ca) })
                m.Tri(x, y, z, (colour * (0.9f + 0.2f * FilmMesh.Noise(seed + i * 4 + k++))) with { A = 1f }, x + y + z);
        }
        return m.Build();
    }
}
