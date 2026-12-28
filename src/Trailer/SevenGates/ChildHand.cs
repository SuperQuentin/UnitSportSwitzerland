using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A child's printing (#3150), pen stroke by pen stroke, only the letters the film's margin note needs: a flat mesh
/// facing -Z whose UV.x is the pen's travel, so <c>film_ink</c> writes it out.
/// </summary>
internal static class ChildHand
{
    // strokes apart by '|', points "x,y"; the small letters are 1 high
    private static readonly Dictionary<char, (float Wide, string Strokes)> Glyphs = new()
    {
        ['N'] = (0.95f, "0,0 0,1.6|0,1.6 0.95,0|0.95,0 0.95,1.65"),
        ['a'] = (0.9f, "0.75,0.75 0.55,0.98 0.25,0.95 0.03,0.65 0.03,0.3 0.22,0.03 0.52,0.02 0.76,0.28|0.78,1.02 0.76,0.18 0.92,0"),
        ['c'] = (0.8f, "0.8,0.82 0.55,1 0.25,0.95 0.04,0.66 0.02,0.32 0.2,0.06 0.52,0 0.8,0.17"),
        ['e'] = (0.85f, "0.04,0.5 0.84,0.54 0.76,0.85 0.5,1.01 0.22,0.94 0.04,0.66 0.02,0.32 0.2,0.06 0.52,0 0.82,0.16"),
        ['é'] = (0.85f, "0.04,0.5 0.84,0.54 0.76,0.85 0.5,1.01 0.22,0.94 0.04,0.66 0.02,0.32 0.2,0.06 0.52,0 0.82,0.16|0.34,1.2 0.66,1.5"),
        ['h'] = (0.75f, "0,1.65 0,0|0,0.62 0.22,0.95 0.52,1 0.72,0.78 0.74,0"),
        ['i'] = (0.14f, "0.06,1 0.06,0|0.06,1.32 0.08,1.4"),
        ['l'] = (0.3f, "0.03,1.65 0.02,0.2 0.1,0.02 0.28,0.06"),
        ['m'] = (1.15f, "0,1 0,0|0,0.62 0.18,0.95 0.42,0.98 0.55,0.74 0.55,0.04|0.55,0.64 0.74,0.95 0.98,0.97 1.12,0.72 1.12,0"),
        ['n'] = (0.75f, "0,1 0,0|0,0.62 0.22,0.95 0.52,1 0.72,0.78 0.74,0"),
        ['o'] = (0.85f, "0.45,1 0.18,0.91 0.02,0.6 0.06,0.24 0.3,0 0.6,0.03 0.82,0.3 0.84,0.66 0.66,0.94 0.4,1.01"),
        ['p'] = (0.85f, "0.02,1.02 0,-0.65|0.02,0.72 0.24,0.98 0.55,0.97 0.82,0.7 0.8,0.3 0.56,0.03 0.26,0.02 0.02,0.24"),
        ['r'] = (0.6f, "0.02,1 0.02,0|0.02,0.62 0.2,0.92 0.4,1 0.6,0.88"),
        ['s'] = (0.75f, "0.72,0.86 0.48,1 0.18,0.93 0.07,0.71 0.24,0.56 0.54,0.46 0.73,0.3 0.66,0.08 0.38,0 0.05,0.11"),
        ['t'] = (0.65f, "0.28,1.5 0.26,0.22 0.4,0.02 0.64,0.1|0,1.04 0.62,1.08"),
        ['\u2019'] = (0.2f, "0.16,1.68 0.04,1.28"),
        ['.'] = (0.14f, "0.04,0.02 0.08,0.07"),
        [' '] = (0.5f, ""),
    };

    private const float Gap = 0.27f, Slant = 0.14f;

    /// <summary>
    /// <paramref name="lines"/> as one mesh in metres round its own middle, small letters <paramref name="small"/> high
    /// and no line wider than <paramref name="width"/>; <paramref name="travel"/> is the pen's whole way.
    /// </summary>
    public static ArrayMesh Write(string[] lines, float small, float width, float pitch, out float travel)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        float run = 0f;
        int seed = 0;
        for (int l = 0; l < lines.Length; l++)
        {
            float wide = -Gap;
            foreach (char c in lines[l]) wide += Glyphs[c].Wide + Gap;
            float s = Mathf.Min(small, width / wide);
            float x = -wide * s / 2f, baseline = ((lines.Length - 1) / 2f - l) * pitch;
            foreach (char c in lines[l])
            {
                var (w, strokes) = Glyphs[c];
                seed++;
                float N(int k) => FilmMesh.Noise(seed * 31 + k) - 0.5f;
                float tilt = N(1) * 0.14f, lift = N(2) * 0.16f, grow = 1f + N(3) * 0.14f;
                int point = 0;
                foreach (string stroke in strokes.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    Vector2? last = null;
                    foreach (string pair in stroke.Split(' '))
                    {
                        var xy = pair.Split(',');
                        var p = new Vector2(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture),
                            float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture));
                        point++;
                        // an unsteady hand
                        p += new Vector2(N(10 + point), N(40 + point)) * 0.09f;
                        p = ((p - new Vector2(w / 2f, 0f)) * grow).Rotated(tilt) + new Vector2(w / 2f, lift);
                        p.X += p.Y * Slant;
                        var at = new Vector2(x, baseline) + p * s;
                        if (last is { } from)
                        {
                            float next = run + from.DistanceTo(at);
                            Segment(vertices, uv, from, at, s * 0.075f, run, next);
                            run = next;
                        }
                        last = at;
                    }
                    // the pen lifts
                    run += s * 0.4f;
                }
                x += (w + Gap) * s;
            }
            run += s * 2f;
        }
        travel = run;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    // a bar of ink with round ends; x is mirrored, for a reader on the -Z side
    private static void Segment(List<Vector3> vertices, List<Vector2> uv, Vector2 a, Vector2 b, float half, float from, float to)
    {
        void Add(Vector2 p, float run)
        {
            vertices.Add(new Vector3(-p.X, p.Y, 0f));
            uv.Add(new Vector2(run, 0f));
        }
        var side = (b - a).Orthogonal().Normalized() * half;
        Add(a + side, from); Add(b + side, to); Add(b - side, to);
        Add(a + side, from); Add(b - side, to); Add(a - side, from);
        foreach (var (at, run) in new[] { (a, from), (b, to) })
            for (int i = 0; i < 8; i++)
            {
                Add(at, run);
                Add(at + Vector2.Right.Rotated(i * Mathf.Tau / 8f) * half, run);
                Add(at + Vector2.Right.Rotated((i + 1) * Mathf.Tau / 8f) * half, run);
            }
    }
}
