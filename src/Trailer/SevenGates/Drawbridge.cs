using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A castle gate with its drawbridge down (#3150), a set for before Chillon: the gate's face at z = 0, two round towers,
/// lit windows with people above; the wooden bridge, 4 m by 8 m, runs from it toward -Z, its deck at <see cref="Deck"/>.
/// </summary>
public sealed partial class Drawbridge : Node3D, IFilmPiece
{
    public const float Deck = 0.3f, BridgeLength = 8f, BridgeWidth = 4f, Height = 11.5f;
    private const float Arch = 3f, HalfGate = 2.1f;
    private static readonly Color Stone = new("a9a093"), StoneDark = new("837b72"), Roof = new("8e3d28"),
        Wood = new("7a5130"), WoodDark = new("543620"), Iron = new("2e2a2c"), Lit = new("ffd36a");

    public Func<Vector3, float>? Floor { set { } }

    public Drawbridge()
    {
        var m = new FilmMesh();
        var glow = new FilmMesh();
        Wall(m, glow);
        Towers(m, glow);
        Bridge(m);
        AddChild(m.Node());
        AddChild(glow.Node(FilmMesh.Glow()));
    }

    public void Show(double t) { }

    private static void Wall(FilmMesh m, FilmMesh glow)
    {
        const float top = 8.6f;
        m.Block(-4.4f, -HalfGate, 0f, Arch + HalfGate * 0.6f, 0f, 1.6f, Stone);
        m.Block(HalfGate, 4.4f, 0f, Arch + HalfGate * 0.6f, 0f, 1.6f, Stone);
        m.Block(-4.4f, 4.4f, Arch + HalfGate * 0.6f, top, 0f, 1.6f, Stone);
        // the arch: stones between the opening's curve and the wall above
        const int n = 16;
        Vector3 Curve(int i, float z)
        {
            float a = Mathf.Pi * i / n;
            return new(-Mathf.Cos(a) * (HalfGate - 0.02f), Arch + Mathf.Sin(a) * HalfGate * 0.57f, z);
        }
        for (int i = 0; i < n; i++)
        {
            Vector3 a = Curve(i, 0f), b = Curve(i + 1, 0f);
            float high = Arch + HalfGate * 0.6f;
            m.Quad(a, b, new(b.X, high, 0f), new(a.X, high, 0f), Stone, Vector3.Forward);
            m.Quad(a, b, Curve(i + 1, 1.6f), Curve(i, 1.6f), StoneDark, Vector3.Down);
            var mid = (a + b) / 2f;
            var d = (mid - new Vector3(0f, Arch, 0f)).Normalized();
            m.Box(mid + d * 0.22f + Vector3.Forward * (0.05f + 0.014f * (i % 2)), new(a.DistanceTo(b) - 0.04f, 0.42f, 0.12f), i % 2 == 0 ? StoneDark : (StoneDark * 1.15f) with { A = 1f },
                new Basis(Vector3.Back, Mathf.Atan2(b.Y - a.Y, b.X - a.X)));
        }
        // the dark passage and a half raised portcullis
        glow.Quad(new(-HalfGate, 0f, 1.5f), new(HalfGate, 0f, 1.5f), new(HalfGate, 4.4f, 1.5f), new(-HalfGate, 4.4f, 1.5f), new Color("2a1710"), Vector3.Forward);
        glow.Quad(new(-1.1f, 0f, 1.45f), new(1.1f, 0f, 1.45f), new(0.8f, 2.4f, 1.45f), new(-0.8f, 2.4f, 1.45f), new Color("a85a1e"), Vector3.Forward);
        for (int i = 0; i < 9; i++)
        {
            float x = -1.8f + i * 0.45f;
            m.Block(x - 0.045f, x + 0.045f, 3.1f, 4.3f, 0.5f, 0.58f, Iron);
            m.Cone(new(x, 3.1f, 0.54f), new(x, 2.9f, 0.54f), 0.06f, 0.001f, Iron, 6);
        }
        foreach (float y in new[] { 3.4f, 3.95f })
            m.Block(-HalfGate, HalfGate, y, y + 0.08f, 0.48f, 0.6f, Iron);
        // courses, crenels and the lit windows with those hidden behind them
        for (int i = 0; i < 90; i++)
        {
            float x = FilmMesh.Noise(i * 3, -4.0f, 4.0f), y = 0.3f + FilmMesh.Noise(i * 3 + 1) * (top - 0.7f);
            if (Mathf.Abs(x) < HalfGate + 0.6f && y < Arch + HalfGate * 0.6f + 0.6f) continue;
            if (y is > 5.0f and < 7.4f) continue;
            m.Block(x - 0.32f, x + 0.32f, y, y + 0.22f, -0.035f - 0.0035f * (i % 9), 0.05f, (StoneDark * FilmMesh.Noise(i, 0.95f, 1.2f)) with { A = 1f });
        }
        m.Block(-4.4f, 4.4f, top, top + 0.3f, -0.18f, 1.7f, StoneDark);
        for (int i = 0; i < 7; i++)
        {
            float x = -3.9f + i * 1.3f;
            m.Block(x - 0.38f, x + 0.38f, top + 0.3f, top + 1.1f, -0.12f, 0.4f, Stone);
        }
        foreach (float x in new[] { -2.4f, 0f, 2.4f })
        {
            const float y = 5.4f, w = 0.55f, h = 1.2f;
            glow.Quad(new(x - w, y, -0.02f), new(x + w, y, -0.02f), new(x + w, y + h, -0.02f), new(x - w, y + h, -0.02f), Lit, Vector3.Forward);
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.Pi * i / 8, b = Mathf.Pi * (i + 1) / 8;
                glow.Tri(new(x, y + h, -0.02f), new(x + Mathf.Cos(a) * w, y + h + Mathf.Sin(a) * w, -0.02f),
                    new(x + Mathf.Cos(b) * w, y + h + Mathf.Sin(b) * w, -0.02f), Lit, Vector3.Forward);
            }
            m.Torus(new Transform3D(Basis.Identity, new(x, y + h, -0.06f)), w + 0.08f, 0.1f, StoneDark, 14, 6, 0f, Mathf.Pi);
            foreach (float s in new[] { -1f, 1f })
                m.Block(x + s * (w + 0.08f) - 0.09f, x + s * (w + 0.08f) + 0.09f, y, y + h, -0.14f, 0f, StoneDark);
            m.Block(x - w - 0.25f, x + w + 0.25f, y - 0.22f, y, -0.22f, 0f, StoneDark);
            // a grown one and a child looking out
            var dark = new Color("4a2a20");
            glow.Ball(new(x - 0.18f, y + 0.72f, -0.05f), new(0.17f, 0.19f, 0.012f), dark, 12, 8);
            glow.Ball(new(x - 0.18f, y + 0.28f, -0.05f), new(0.3f, 0.3f, 0.012f), dark, 12, 8);
            glow.Ball(new(x + 0.24f, y + 0.44f, -0.075f), new(0.13f, 0.14f, 0.012f), dark, 12, 8);
            glow.Ball(new(x + 0.24f, y + 0.13f, -0.075f), new(0.19f, 0.2f, 0.012f), dark, 12, 8);
        }
    }

    private static void Towers(FilmMesh m, FilmMesh glow)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            var at = new Vector3(s * 5.3f, 0f, 0.7f);
            m.Cone(at + Vector3.Down * 0.02f, at + Vector3.Up * 9.6f, 1.55f, 1.4f, Stone, 16);
            m.Cone(at + Vector3.Up * 9.3f, at + Vector3.Up * 9.8f, 1.65f, 1.65f, StoneDark, 16, false);
            m.Cone(at + Vector3.Up * 9.8f, at + Vector3.Up * Height + Vector3.Up * 1.5f, 1.75f, 0.03f, Roof, 16, false);
            m.Cone(at + Vector3.Down * 0.05f, at + Vector3.Up * 0.8f, 1.85f, 1.55f, StoneDark, 16);
            foreach (float y in new[] { 3.2f, 6.6f })
            {
                glow.Block(at.X - 0.16f, at.X + 0.16f, y, y + 0.75f, at.Z - 1.56f, at.Z - 1.5f, Lit);
                m.Block(at.X - 0.26f, at.X + 0.26f, y - 0.14f, y, at.Z - 1.65f, at.Z - 1.4f, StoneDark);
            }
        }
    }

    private static void Bridge(FilmMesh m)
    {
        const float half = BridgeWidth / 2f;
        const int planks = 26;
        for (int i = 0; i < planks; i++)
        {
            float z0 = -BridgeLength + i * BridgeLength / planks, w = BridgeLength / planks - 0.035f;
            m.Block(-half, half, Deck - 0.14f, Deck - FilmMesh.Noise(i + 31) * 0.012f, z0, z0 + w, (Wood * FilmMesh.Noise(i + 5, 0.82f, 1.18f)) with { A = 1f });
            foreach (float s in new[] { -1f, 1f })
                m.Ball(new(s * (half - 0.28f), Deck, z0 + w / 2f), Vector3.One * 0.03f, Iron, 6, 4);
        }
        foreach (float s in new[] { -1f, 1f })
        {
            m.Block(s * half - 0.14f, s * half + 0.14f, Deck - 0.3f, Deck + 0.06f, -BridgeLength - 0.05f, -0.06f, WoodDark);
            // the chain from over the arch to the bridge's end, each link through the next
            Vector3 a = new(s * (half + 0.02f), 4.6f, -0.12f), b = new(s * (half + 0.02f), Deck + 0.16f, -BridgeLength + 0.35f);
            var along = (b - a).Normalized();
            float length = a.DistanceTo(b);
            var side = along.Cross(Vector3.Right).Normalized();
            int links = (int)(length / 0.2f);
            for (int i = 0; i <= links; i++)
            {
                var flat = i % 2 == 0 ? side : along.Cross(side);
                var basis = new Basis(along, flat, along.Cross(flat));
                m.Torus(new Transform3D(basis.Scaled(Vector3.One), a.Lerp(b, i / (float)links)), 0.11f, 0.032f, Iron, 10, 5);
            }
            m.Torus(new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2f), a), 0.2f, 0.07f, Iron, 12, 6);
            m.Block(s * half - 0.1f, s * half + 0.1f, Deck, Deck + 0.3f, -BridgeLength + 0.25f, -BridgeLength + 0.45f, Iron);
        }
    }
}
