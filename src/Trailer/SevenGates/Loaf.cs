using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The baker's round country loaf (part 7): 0.30 m wide, 0.14 high, the Swiss cross in its crust, floured; origin at the middle of
/// its underside. From <see cref="BittenAt"/> a big bite is missing from its -Z edge. As <see cref="Dough"/>, the unbaked ball.
/// </summary>
public sealed partial class Loaf : Node3D, IFilmPiece
{
    /// <summary>The loaf's half width, half depth and height, metres.</summary>
    public const float HalfWidth = 0.15f, HalfDepth = 0.135f, Height = 0.14f;

    /// <summary>The dough's half width and height, metres.</summary>
    public const float DoughHalfWidth = 0.13f, DoughHeight = 0.10f;

    private const int Around = 48;
    private static readonly Vector3 BiteCentre = new(0.015f, 0.085f, -0.145f);
    private const float BiteRadius = 0.075f;

    // the profile, from the middle of the underside to the top: (height, radius) as shares of the height and half width
    private static readonly (float Y, float R)[] Profile =
    [
        (0f, 0f), (0f, 0.30f), (0f, 0.55f), (0f, 0.78f), (0.04f, 0.90f), (0.14f, 0.985f), (0.26f, 1f), (0.38f, 0.985f), (0.50f, 0.945f),
        (0.62f, 0.875f), (0.73f, 0.775f), (0.83f, 0.635f), (0.91f, 0.47f), (0.97f, 0.29f), (1f, 0.12f), (1f, 0f),
    ];

    private static ArrayMesh? _whole, _bitten, _dough;
    private MeshInstance3D? _loaf, _bite;
    private readonly bool _isDough;

    public double BittenAt { get; init; } = double.PositiveInfinity;

    public Func<Vector3, float>? Floor { set { } }

    public Loaf() => Build(false);

    private Loaf(bool dough)
    {
        _isDough = dough;
        Build(dough);
    }

    /// <summary>The pale unbaked ball, slightly flat.</summary>
    public static Loaf RawDough() => new(true);

    public bool Dough
    {
        get => _isDough;
        init
        {
            if (value == _isDough) return;
            _isDough = value;
            _loaf!.Mesh = value ? _dough ??= Make(false, true) : _whole;
        }
    }

    private void Build(bool dough)
    {
        AddChild(_loaf = new MeshInstance3D { Mesh = dough ? _dough ??= Make(false, true) : _whole ??= Make(false, false), MaterialOverride = FilmMesh.Lit });
    }

    public void Show(double t) => SetBitten(t >= BittenAt);

    internal void SetBitten(bool bitten)
    {
        if (_isDough) return;
        if (bitten && _bite == null) AddChild(_bite = new MeshInstance3D { Mesh = _bitten ??= Make(true, false), MaterialOverride = _loaf!.MaterialOverride });
        if (_bite != null) _bite.Visible = bitten;
        _loaf!.Visible = !bitten;
    }

    /// <summary>Draws it with <paramref name="material"/> (the burning figure's).</summary>
    internal void Paint(Material material)
    {
        if (_loaf!.MaterialOverride == material) return;
        _loaf.MaterialOverride = material;
        if (_bite != null) _bite.MaterialOverride = material;
    }

    private static Vector3 Surface(int i, int k, bool dough)
    {
        var (y, r) = Profile[k];
        float a = Mathf.Tau * (i % Around) / Around;
        float lump = r > 0f ? 1f + (dough ? 0.018f : 0.03f) * Mathf.Sin(a * 5f + k * 0.7f) * Mathf.Sin(a * 3f - k * 1.3f) : 1f;
        float half = dough ? DoughHalfWidth : HalfWidth, deep = dough ? DoughHalfWidth * 0.95f : HalfDepth, tall = dough ? DoughHeight : Height;
        return new Vector3(Mathf.Cos(a) * r * half * lump, y * tall, Mathf.Sin(a) * r * deep * lump);
    }

    // the top's height over (x, z)
    private static float TopAt(float x, float z, bool dough)
    {
        float half = dough ? DoughHalfWidth : HalfWidth, deep = dough ? DoughHalfWidth * 0.95f : HalfDepth, tall = dough ? DoughHeight : Height;
        float r = Mathf.Sqrt(x * x / (half * half) + z * z / (deep * deep));
        for (int k = Profile.Length - 1; k > 6; k--)
            if (r <= Profile[k - 1].R)
                return tall * Mathf.Lerp(Profile[k].Y, Profile[k - 1].Y, Mathf.Clamp((r - Profile[k].R) / (Profile[k - 1].R - Profile[k].R), 0f, 1f));
        return tall * 0.26f;
    }

    // pushed into the loaf to the bite's scalloped hollow, if inside it
    private static bool Bite(ref Vector3 p)
    {
        var d = p - BiteCentre;
        float radius = BiteRadius * (1f + 0.09f * Mathf.Abs(Mathf.Sin(Mathf.Atan2(d.Y, d.X) * 4f)));
        float inside = radius * radius - d.X * d.X - d.Y * d.Y;
        if (inside <= 0f) return false;
        float floor = BiteCentre.Z + Mathf.Sqrt(inside);
        if (p.Z >= floor) return false;
        p.Z = floor;
        p.Y = Mathf.Min(p.Y, TopAt(p.X, p.Z, false));
        return true;
    }

    private static ArrayMesh Make(bool bitten, bool dough)
    {
        var m = new FilmMesh();
        var crust = new Color(dough ? "ecdcb8" : "a85e18");
        var deep = new Color(dough ? "e4d1a8" : "80440f");
        var gold = new Color(dough ? "f2e6c8" : "c07c24");
        var crumb = new Color("f6e6bc");
        var flour = new Color("fbf4e4");
        var score = new Color("f0d59a");
        var middle = new Vector3(0f, (dough ? DoughHeight : Height) * 0.45f, 0f);
        void Face(Vector3 a, Vector3 b, Vector3 c, Color colour)
        {
            var out_ = (a + b + c) / 3f - middle;
            bool inside = false;
            if (bitten)
            {
                inside = Bite(ref a) | Bite(ref b) | Bite(ref c);
                if (inside)
                {
                    colour = crumb.Darkened(0.10f * FilmMesh.Noise((int)((a.X * 913f + b.Y * 517f + c.Z * 331f) * 10f)));
                    out_ = BiteCentre - (a + b + c) / 3f;
                    out_.Z = -Mathf.Abs(out_.Z);
                }
            }
            m.Tri(a, b, c, colour, out_);
        }
        for (int k = 0; k + 1 < Profile.Length; k++)
        {
            var colour = k < 4 ? deep : k < 8 ? crust : k < 11 ? gold : crust.Lerp(gold, 0.4f);
            for (int i = 0; i < Around; i++)
            {
                Vector3 a = Surface(i, k, dough), b = Surface(i + 1, k, dough), c = Surface(i + 1, k + 1, dough), d = Surface(i, k + 1, dough);
                Face(a, b, c, colour);
                Face(a, c, d, colour);
            }
        }
        // the Swiss cross scored into the crust: five squares of a plus, laid just over the dome
        if (!dough)
            for (int u = -6; u < 6; u++)
                for (int v = -6; v < 6; v++)
                {
                    const float cell = 0.011f, lift = 0.0035f;
                    float x = u * cell, z = v * cell;
                    if (Mathf.Abs(u + 0.5f) > 2f && Mathf.Abs(v + 0.5f) > 2f) continue;
                    if (bitten && new Vector2(x - BiteCentre.X, z - BiteCentre.Z).Length() < BiteRadius + 0.012f) continue;
                    Vector3 P(float px, float pz) => new(px, TopAt(px, pz, false) + lift, pz);
                    var rim = Mathf.Abs(u + 0.5f) > 4f || Mathf.Abs(v + 0.5f) > 4f ? score.Darkened(0.08f) : score;
                    m.Tri(P(x, z), P(x + cell, z), P(x + cell, z + cell), rim, Vector3.Up);
                    m.Tri(P(x, z), P(x + cell, z + cell), P(x, z + cell), rim, Vector3.Up);
                }
        // flour dusted over it
        for (int n = 0; n < 70; n++)
        {
            float a = FilmMesh.Noise(n * 3 + 1) * Mathf.Tau, r = 0.25f + 0.6f * Mathf.Sqrt(FilmMesh.Noise(n * 3 + 2));
            float half = dough ? DoughHalfWidth : HalfWidth;
            var at = new Vector3(Mathf.Cos(a) * r * half, 0f, Mathf.Sin(a) * r * half * 0.9f);
            if (bitten && new Vector2(at.X - BiteCentre.X, at.Z - BiteCentre.Z).Length() < BiteRadius + 0.01f) continue;
            if (!dough && (Mathf.Abs(at.X) < 0.028f || Mathf.Abs(at.Z) < 0.028f) && Mathf.Max(Mathf.Abs(at.X), Mathf.Abs(at.Z)) < 0.072f) continue;
            float size = 0.0016f + 0.0026f * FilmMesh.Noise(n * 3 + 3);
            Vector3 P(float dx, float dz) => new(at.X + dx, TopAt(at.X + dx, at.Z + dz, dough) + 0.0016f, at.Z + dz);
            m.Tri(P(-size, 0f), P(size * 0.7f, -size * 0.8f), P(size * 0.3f, size), flour, Vector3.Up);
        }
        return m.Build();
    }
}
