using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// Coarser index buffers for the earth world's drawn leaves (#2176). A leaf is a 513 x 513 lattice of ~1.2 m cells, ~0.5 M
/// triangles, and a few of them are in view at once: on a phone that was most of the GPU's triangles, and past 100 m a cell is
/// under a pixel. The same vertices are indexed every 2nd, 4th and 8th lattice step; Godot picks the coarsest one whose height
/// error (the key, metres) stays under <c>Viewport.MeshLodThreshold</c> pixels at the leaf's distance and the rendered size,
/// so the ground follows the pixels really drawn, shadow pass included. A coarse quad is left out where any fine quad under it
/// is a hole or any corner has no data. <c>--leaflod &lt;x&gt;</c> scales the errors (1 on a phone, 0 = off elsewhere).
/// </summary>
public static class LeafLods
{
    /// <summary>The error scale: less is coarser (the error counts for less, so a coarser buffer is drawn nearer). 0 turns the LODs off.</summary>
    public static float Scale { get; } = CmdArgs.Float("--leaflod") ?? (Platform.IsMobile ? 1f : 0f);

    /// <summary>
    /// Whether the drawn ground casts into the sun's cascade (<c>--groundshadow on|off</c>): every near leaf in the cascade's volume
    /// went into the shadow pass whole (#2176), 5.6 ms of a 37 ms GPU frame on a Mi 8, so it is off on a phone (not on a Quest).
    /// Trees, buildings and props still cast onto it.
    /// </summary>
    public static bool GroundCastsShadow { get; } = CmdArgs.Value("--groundshadow") is { } v ? v != "off" : !(Platform.IsMobile && !Platform.IsStandaloneVr);

    /// <summary>
    /// The render layer (12) of the ground's shadow-only mesh (#3115): a camera that leaves it out of its cull mask has no ground
    /// shadow (the concert's feeds). Inside the default 20 layers, so every other camera casts it.
    /// </summary>
    public const uint GroundShadowLayer = 1u << 11;

    /// <summary>
    /// The levels of a style that allows an error (<c>StyleKit.GroundErrorPx</c>, #2732): the largest cell and how far a vertex may be
    /// from it, metres. Where a level comes in, that error is <c>GroundErrorPx</c> pixels, and a cell about 20 times as many.
    /// </summary>
    private static readonly (int Cell, float Tolerance)[] Levels = [(2, 0.1f), (4, 0.2f), (8, 0.4f)];

    private const float CastTolerance = 0.3f;

    /// <summary>The error allowed now, pixels; 0 draws every leaf whole. <c>--leaflod 0</c> turns it off, another number scales it as the phone's.</summary>
    public static float ErrorPx => Styles.StyleKit.GroundErrorPx is > 0 and var px && Asked != 0 ? px / (Asked ?? 1f) : 0f;

    private static readonly float? Asked = CmdArgs.Float("--leaflod");

    /// <summary>On a worker: the coarser index buffers by the height error at which each may be drawn, for <paramref name="errorPx"/> &gt; 0.</summary>
    public static Godot.Collections.Dictionary? Build(Vector3[] pos, bool[] open, int n, LeafSimplify.Look look, float errorPx, int fullCount)
    {
        var lods = new Godot.Collections.Dictionary();
        int last = fullCount;
        foreach (var (cell, tolerance) in Levels)
        {
            var index = LeafSimplify.Index(pos, open, n, cell, tolerance, look);
            if (index.Length == 0 || index.Length > last * 0.8f) continue;   // not worth a level
            last = index.Length;
            lods[tolerance / errorPx] = index;
        }
        return lods.Count > 0 ? lods : null;
    }

    /// <summary>On a worker: a light mesh of the leaf for the sun's shadow alone. The drawn one went whole into every cascade it met.</summary>
    public static Godot.Collections.Array Caster(Vector3[] pos, bool[] open, int n)
    {
        var (vertices, index) = LeafSimplify.Caster(pos, open, n, 8, CastTolerance, CastTolerance + 0.05f);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Index] = index;
        return arrays;
    }

    private static readonly int[] Steps = [2, 4, 8];

    /// <summary>The surface's LODs for an <paramref name="n"/> x <paramref name="n"/> lattice, or null when it has none.</summary>
    public static Godot.Collections.Dictionary? Build(Vector3[] pos, int n, IReadOnlySet<int>? holes, int bits)
    {
        int cells = n - 1;
        if (cells <= 0 || pos.Length != n * n) return null;
        var lods = new Godot.Collections.Dictionary();
        float last = 0;
        foreach (int s in Steps)
        {
            if (cells % s != 0) break;
            float error = Math.Max(Error(pos, n, s), last * 1.5f + 0.02f);
            last = error;
            int m = cells / s;
            var index = new List<int>(m * m * 6);
            for (int J = 0; J < m; J++)
                for (int I = 0; I < m; I++)
                {
                    int a = J * s * n + I * s, b = a + s, c = a + s * n, d = c + s;
                    if (float.IsNaN(pos[a].Y) || float.IsNaN(pos[b].Y) || float.IsNaN(pos[c].Y) || float.IsNaN(pos[d].Y)) continue;
                    if (holes != null && AnyHole(holes, I * s, J * s, s, bits)) continue;
                    index.Add(a); index.Add(d); index.Add(b);
                    index.Add(a); index.Add(c); index.Add(d);
                }
            if (index.Count == 0) break;
            lods[error * Scale] = index.ToArray();
        }
        return lods.Count > 0 ? lods : null;
    }

    private static bool AnyHole(IReadOnlySet<int> holes, int i0, int j0, int s, int bits)
    {
        for (int j = j0; j < j0 + s; j++)
            for (int i = i0; i < i0 + s; i++)
                if (holes.Contains(LeafHoles.Quad(i, j, bits))) return true;
        return false;
    }

    /// <summary>
    /// A step's height error, metres: mean plus two deviations of the lattice vertices' distance (in height) from the
    /// bilinear surface over their coarse cell's corners. Not the worst vertex: one cliff would keep the whole leaf fine.
    /// </summary>
    private static float Error(Vector3[] pos, int n, int s)
    {
        double sum = 0, sq = 0;
        long count = 0;
        int m = (n - 1) / s;
        for (int J = 0; J < m; J++)
            for (int I = 0; I < m; I++)
            {
                float h00 = pos[J * s * n + I * s].Y, h10 = pos[J * s * n + I * s + s].Y;
                float h01 = pos[(J * s + s) * n + I * s].Y, h11 = pos[(J * s + s) * n + I * s + s].Y;
                if (float.IsNaN(h00 + h10 + h01 + h11)) continue;
                for (int j = 0; j <= s; j++)
                    for (int i = 0; i <= s; i++)
                    {
                        float h = pos[(J * s + j) * n + I * s + i].Y;
                        if (float.IsNaN(h)) continue;
                        float u = i / (float)s, v = j / (float)s;
                        double e = Math.Abs(h - (h00 * (1 - u) * (1 - v) + h10 * u * (1 - v) + h01 * (1 - u) * v + h11 * u * v));
                        sum += e; sq += e * e; count++;
                    }
            }
        if (count == 0) return 0;
        double mean = sum / count;
        return (float)(mean + 2 * Math.Sqrt(Math.Max(0, sq / count - mean * mean)));
    }
}
