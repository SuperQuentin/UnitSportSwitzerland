using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The Echallens bakery cut open (#3150): the earth under it in section, a cave in it where a red Gate tears at
/// <see cref="OpensAt"/>, the bakery on top. 9 m wide, 14 m to the ridge, the cut face toward -Z at z = -3, origin at its foot.
/// </summary>
public sealed partial class BakeryCut : Node3D, IFilmPiece
{
    public const float Ground = 6.5f;
    private const float Face = -3f, HalfW = 4.5f, Deep = -1f;
    private static readonly Vector2 Heart = new(0f, 2.9f);

    private readonly BakeryFront _house = new() { Position = new Vector3(0f, Ground, 0f) };
    private readonly GateRift _rift;
    private readonly ShaderMaterial _glow;
    private static readonly StringName Energy = "energy";

    public double OpensAt { get; }
    public Func<Vector3, float>? Floor { set { } }

    public BakeryCut(double opensAt = 0.0)
    {
        OpensAt = opensAt;
        AddChild(_house);
        var earth = new FilmMesh { Bake = new Vector3(-0.3f, 0.5f, -0.8f) };
        Section(earth);
        AddChild(earth.Node(FilmMesh.Glow()));

        // the cave's floor glows when the Gate is open
        _glow = new ShaderMaterial { Shader = new Shader { Code = GlowCode } };
        var halo = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(5.2f, 3.4f) }, Position = new Vector3(0f, Heart.Y, Deep - 0.12f),
            Rotation = new Vector3(0f, Mathf.Pi, 0f), MaterialOverride = _glow, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(halo);
        _rift = new GateRift(1.7f, 2.7f, opensAt) { Position = new Vector3(0f, Heart.Y, Deep - 0.35f), LightEnergy = 2f };
        AddChild(_rift);
    }

    private const string GlowCode = """
        shader_type spatial;
        render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled;
        uniform float energy = 0.0;
        void fragment() {
            float r = length(UV * 2.0 - 1.0);
            ALBEDO = vec3(0.7, 0.015, 0.01) * max(1.0 - r, 0.0) * energy;
        }
        """;

    public void Show(double t)
    {
        _house.Show(t);
        _rift.Show(t);
        float open = Mathf.Clamp((float)(t - OpensAt) / 0.6f, 0f, 1f);
        _glow.SetShaderParameter(Energy, open * (1f + 0.15f * Mathf.Sin((float)t * 7f)));
    }

    // the cave's outline, anticlockwise seen from the front, jagged
    private static Vector2 Cave(int i, int n)
    {
        float a = Mathf.Tau * (i % n) / n;
        var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
        float jag = 1f + 0.22f * (FilmMesh.Noise((i % n) * 7 + 2) - 0.5f) * 2f;
        float low = d.Y < 0f ? Mathf.Max(d.Y * 2.0f, -1.6f) : d.Y * 2.3f;
        return Heart + new Vector2(d.X * 2.7f * jag, low * jag);
    }

    private static void Section(FilmMesh m)
    {
        const int n = 40, rings = 9;
        // the earth's layers, from the floor up
        Color[] layers = [new("3f2b22"), new("5a3b28"), new("493027"), new("6e4a2c"), new("58402f"), new("7c5631"), new("5f4126")];
        float top = Ground - 0.02f;
        Vector2 Edge(int i)
        {
            var d = Cave(i, n) - Heart;
            float k = Mathf.Min(HalfW / Mathf.Max(Mathf.Abs(d.X), 1e-4f), d.Y > 0f ? (top - Heart.Y) / d.Y : Heart.Y / Mathf.Max(-d.Y, 1e-4f));
            var e = Heart + d * k;
            return e;
        }
        Vector2 At(int i, int r)
        {
            if (r == 0) return Cave(i, n);
            var e = Edge(i);
            if (r == rings) return e;
            var p = Cave(i, n).Lerp(e, r / (float)rings);
            float wave = 0.07f * (FilmMesh.Noise((i % n) * 31 + r * 5) - 0.5f);
            return new(Mathf.Clamp(p.X, -HalfW, HalfW), Mathf.Clamp(p.Y + wave, 0f, top));
        }
        static Vector3 V(Vector2 p, float z) => new(p.X, p.Y, z);
        for (int i = 0; i < n; i++)
        {
            for (int r = 0; r < rings; r++)
            {
                Vector2 a = At(i, r), b = At(i + 1, r), c = At(i + 1, r + 1), d = At(i, r + 1);
                void Flat(Vector2 p, Vector2 q, Vector2 s)
                {
                    var mid = (p + q + s) / 3f;
                    float y = mid.Y + 0.35f * Mathf.Sin(mid.X * 1.3f);
                    var colour = layers[Mathf.PosMod((int)(y / 0.85f), layers.Length)];
                    if (r == 0) colour = new Color("8a2a1c");
                    m.Tri(V(p, Face), V(q, Face), V(s, Face), colour, Vector3.Forward);
                }
                Flat(a, b, c);
                Flat(a, c, d);
            }
            // where the ray meets a corner of the block, the corner itself
            Vector2 e0 = Edge(i), e1 = Edge(i + 1);
            if (Mathf.Abs(Mathf.Abs(e0.X) - HalfW) < 1e-3f != (Mathf.Abs(Mathf.Abs(e1.X) - HalfW) < 1e-3f))
            {
                var corner = new Vector2(Mathf.Sign(e0.X + e1.X) * HalfW, (e0.Y + e1.Y) / 2f > Heart.Y ? top : 0f);
                m.Tri(V(e0, Face), V(corner, Face), V(e1, Face), layers[corner.Y > 1f ? 5 : 0], Vector3.Forward);
            }
            // the cave's walls, back into the earth, redder the deeper
            Vector2 o0 = Cave(i, n), o1 = Cave(i + 1, n);
            var inward = V(Heart - (o0 + o1) / 2f, 0f);
            float mz = (Face + Deep) / 2f;
            m.Quad(V(o0, Face), V(o1, Face), V(o1, mz), V(o0, mz), (new Color("4a1812") * (0.85f + 0.3f * FilmMesh.Noise(i))) with { A = 1f }, inward);
            m.Quad(V(o0, mz), V(o1, mz), V(o1, Deep), V(o0, Deep), (new Color("7a150f") * (0.85f + 0.3f * FilmMesh.Noise(i + 50))) with { A = 1f }, inward);
            m.Tri(V(Heart, Deep), V(o0, Deep), V(o1, Deep), new Color("24060a"), Vector3.Forward);
        }
        // the block's sides and back, and the turf with its fringe
        m.Quad(new(-HalfW, 0f, Face), new(-HalfW, top, Face), new(-HalfW, top, 3f), new(-HalfW, 0f, 3f), layers[1], Vector3.Left);
        m.Quad(new(HalfW, 0f, Face), new(HalfW, top, Face), new(HalfW, top, 3f), new(HalfW, 0f, 3f), layers[1], Vector3.Right);
        m.Quad(new(-HalfW, 0f, 3f), new(HalfW, 0f, 3f), new(HalfW, top, 3f), new(-HalfW, top, 3f), layers[0], Vector3.Back);
        m.Quad(new(-HalfW, top, Face), new(HalfW, top, Face), new(HalfW, top, 3f), new(-HalfW, top, 3f), new Color("5f9a3a"), Vector3.Up);
        for (int i = 0; i < 36; i++)
        {
            float x0 = -HalfW + i * HalfW / 18f, w = HalfW / 18f, drop = 0.2f + 0.3f * FilmMesh.Noise(i + 9);
            var green = (new Color("6cab3c") * (0.85f + 0.3f * FilmMesh.Noise(i + 3))) with { A = 1f };
            m.Block(x0, x0 + w, top - 0.14f, top, Face - 0.07f, Face - 0.02f, green);
            m.Tri(new(x0, top - 0.14f, Face - 0.045f), new(x0 + w, top - 0.14f, Face - 0.045f), new(x0 + w / 2f, top - drop - 0.14f, Face - 0.045f), green, Vector3.Forward);
        }
        // stones in the earth and roots from the turf
        for (int i = 0; i < 46; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 13 + k + 400);
            var p = new Vector2((N(0) * 2f - 1f) * (HalfW - 0.3f), 0.25f + N(1) * (top - 0.9f));
            var d = p - Heart;
            if (d.X * d.X / 10.5f + d.Y * d.Y / (d.Y > 0f ? 7.5f : 4f) < 1f) continue;
            float r = 0.09f + 0.2f * N(2) * N(2);
            m.Ball(new(p.X, p.Y, Face - 0.01f), new(r * 1.3f, r, 0.07f), (new Color("9a8a78") * (0.7f + 0.5f * N(3))) with { A = 1f }, 7, 4, lumps: 0.3f, seed: i);
        }
        for (int i = 0; i < 9; i++)
        {
            float x = -3.8f + i * 0.95f + FilmMesh.Noise(i + 77, -0.3f, 0.3f), y = top - 0.15f;
            for (int k = 0; k < 4; k++)
            {
                var next = new Vector2(x + FilmMesh.Noise(i * 5 + k, -0.22f, 0.22f), y - FilmMesh.Noise(i * 5 + k + 1, 0.12f, 0.28f));
                m.Cone(new(x, y, Face - 0.03f), new(next.X, next.Y, Face - 0.03f), 0.04f - k * 0.008f, 0.032f - k * 0.008f, new Color("b08a5a"), 5);
                (x, y) = (next.X, next.Y);
            }
        }
        // teeth of rock round the mouth
        for (int i = 0; i < n; i += 2)
        {
            Vector2 o = Cave(i, n);
            var to = o.Lerp(Heart, 0.12f + 0.12f * FilmMesh.Noise(i + 200));
            m.Cone(new(o.X, o.Y, Face + 0.15f), new(to.X, to.Y, Face + 0.1f), 0.16f, 0.005f, new Color("2c1a17"), 5, false);
        }
    }
}
