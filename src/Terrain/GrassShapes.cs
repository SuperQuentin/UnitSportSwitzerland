using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.Terrain;

/// <summary>
/// The tufts and flowers of the realistic ground (#2732, <see cref="GroundScatter"/>, <c>shaders/real_grass</c>): half a
/// metre of blades of height 1, built once and shared by every instance. UV: the height along the blade and the blade's own
/// chance; UV2.x: 1 on petals, 2 on a flower's heart.
/// </summary>
public static class GrassShapes
{
    /// <summary>How many tufts of each kind there are, so a field is not one stamp.</summary>
    public const int Variants = 3;

    private static readonly ArrayMesh?[] Near = new ArrayMesh?[Variants], Mid = new ArrayMesh?[Variants], Far = new ArrayMesh?[Variants], Blooms = new ArrayMesh?[Variants];

    /// <summary>A tuft by how far it stands, <see cref="GroundScatter.TierOf"/>: 0 by the feet, 1 a few steps off, 2 beyond.</summary>
    public static ArrayMesh Tuft(int i, int tier) => tier == 0 ? Tuft(i) : tier == 1 ? MidTuft(i) : FarTuft(i);

    /// <summary>By the feet: thin blades of two pieces, curved (150 triangles).</summary>
    public static ArrayMesh Tuft(int i) => Near[i] ??= Blades(i, 50, 2, 0.0038f);

    // the same width of leaf in all three, so the field is as thick where one follows the other

    /// <summary>A few steps off: blades of one triangle (26).</summary>
    public static ArrayMesh MidTuft(int i) => Mid[i] ??= Blades(i + 10, 26, 1, 0.0073f);

    /// <summary>Further, where a blade is the colour of the ground and only the tufts' tops are seen (9 triangles).</summary>
    public static ArrayMesh FarTuft(int i) => Far[i] ??= Blades(i + 20, 9, 1, 0.019f);

    /// <summary>A few flowers on their stems.</summary>
    public static ArrayMesh Flowers(int i) => Blooms[i] ??= Bloom(i);

    [Showcase("Terrain", "Realistic grass and flowers")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        for (int i = 0; i < Variants; i++)
        {
            int k = i;
            yield return ($"tuft {k + 1}", () => Shown(Tuft(k)));
            yield return ($"middle tuft {k + 1}", () => Shown(MidTuft(k)));
            yield return ($"far tuft {k + 1}", () => Shown(FarTuft(k)));
            yield return ($"flowers {k + 1}", () => Shown(Flowers(k)));
        }
    }

    private static Node3D Shown(Mesh mesh) => new MeshInstance3D
    {
        Mesh = mesh,
        MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.33f, 0.42f, 0.16f), CullMode = BaseMaterial3D.CullModeEnum.Disabled },
    };

    // an instance is stretched to its height upwards only, so how far a blade hangs over is for a usual one, metres
    private const float OverM = 0.3f;

    private sealed class Builder
    {
        public readonly List<Vector3> V = [], N = [];
        public readonly List<Vector2> Uv = [], Uv2 = [];
        public readonly List<int> I = [];

        public int Add(Vector3 v, Vector3 n, float along, float chance, float part)
        {
            V.Add(v); N.Add(n); Uv.Add(new Vector2(along, chance)); Uv2.Add(new Vector2(part, 0));
            return V.Count - 1;
        }

        /// <summary>A blade from its root: `pieces` lengths and a tip, leaning and curving over towards `lean`.</summary>
        public Vector3 Blade(Vector3 root, float yaw, float height, float width, float lean, int pieces, float chance)
        {
            var across = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));
            var over = new Vector3(-across.Z, 0, across.X);
            var face = (over + Vector3.Up * 0.3f).Normalized();
            int a = 0, b = 0;
            for (int k = 0; k < pieces; k++)
            {
                float t = k / (float)pieces;
                var at = root + Vector3.Up * height * t * (1 - lean * 0.3f * t) + over * OverM * height * lean * t * t;
                float w = width * (1 - t * 0.55f);
                int c = Add(at - across * w, (face - across * 0.5f).Normalized(), t * height, chance, 0);
                int d = Add(at + across * w, (face + across * 0.5f).Normalized(), t * height, chance, 0);
                if (k > 0) I.AddRange([a, b, d, a, d, c]);
                (a, b) = (c, d);
            }
            var tip = root + Vector3.Up * height * (1 - lean * 0.3f) + over * OverM * height * lean;
            I.AddRange([a, b, Add(tip, face, height, chance, 0)]);
            return tip;
        }

        public ArrayMesh Mesh()
        {
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = V.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Normal] = N.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.TexUV] = Uv.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.TexUV2] = Uv2.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Index] = I.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }

    private static ArrayMesh Blades(int seed, int count, int pieces, float width)
    {
        var rng = new Random(seed * 7919 + 2732);
        var m = new Builder();
        for (int i = 0; i < count; i++)
        {
            float r = 0.3f * Mathf.Sqrt((float)rng.NextDouble()), a = (float)rng.NextDouble() * Mathf.Tau;
            var root = new Vector3(Mathf.Cos(a) * r, -0.06f, Mathf.Sin(a) * r);
            // most reach two thirds, a few stand over the rest
            float h = 0.45f + 0.4f * (float)rng.NextDouble() + (rng.NextDouble() < 0.12 ? 0.2f : 0f);
            m.Blade(root, (float)rng.NextDouble() * Mathf.Tau, h, width * (0.7f + 0.6f * (float)rng.NextDouble()), 0.15f + 0.6f * (float)rng.NextDouble(), pieces, (float)rng.NextDouble());
        }
        return m.Mesh();
    }

    private static ArrayMesh Bloom(int seed)
    {
        var rng = new Random(seed * 6151 + 27320);
        var m = new Builder();
        for (int i = 0; i < 4 + seed; i++)
        {
            float r = 0.32f * Mathf.Sqrt((float)rng.NextDouble()), a = (float)rng.NextDouble() * Mathf.Tau, chance = (float)rng.NextDouble();
            var tip = m.Blade(new Vector3(Mathf.Cos(a) * r, -0.04f, Mathf.Sin(a) * r), (float)rng.NextDouble() * Mathf.Tau,
                0.8f + 0.35f * (float)rng.NextDouble(), 0.0025f, 0.12f, 1, chance);
            // a shallow cup of six petals round a heart, tipped towards a side
            var up = new Vector3((float)rng.NextDouble() - 0.5f, 1.4f, (float)rng.NextDouble() - 0.5f).Normalized();
            var x = up.Cross(Vector3.Forward).Normalized();
            var z = x.Cross(up);
            float size = 0.011f + 0.007f * (float)rng.NextDouble();
            for (int k = 0; k < 6; k++)
            {
                float p0 = k / 6f * Mathf.Tau, p1 = p0 + 0.42f, p2 = p0 - 0.42f;
                Vector3 Rim(float p, float s, float lift) => tip + (x * Mathf.Cos(p) + z * Mathf.Sin(p)) * size * s + up * size * lift;
                int c = m.Add(tip, up, 1, chance, 1), l = m.Add(Rim(p2, 0.85f, 0.25f), up, 1, chance, 1), t = m.Add(Rim(p0, 1.15f, 0.3f), up, 1, chance, 1), q = m.Add(Rim(p1, 0.85f, 0.25f), up, 1, chance, 1);
                m.I.AddRange([c, l, t, c, t, q]);
                int h0 = m.Add(tip + up * size * 0.22f, up, 1, chance, 2), h1 = m.Add(Rim(p0, 0.35f, 0.16f), up, 1, chance, 2), h2 = m.Add(Rim(p0 + Mathf.Tau / 6, 0.35f, 0.16f), up, 1, chance, 2);
                m.I.AddRange([h0, h1, h2]);
            }
        }
        return m.Mesh();
    }
}
