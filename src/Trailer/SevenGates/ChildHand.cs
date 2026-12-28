using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A child's printing (#3150), pen stroke by pen stroke, the French alphabet, digits and punctuation: a flat mesh
/// facing -Z whose UV.x is the pen's travel, so <c>film_ink</c> writes it out. With <c>fair</c> the same letters are a
/// grown, elegant hand: slanted, rounded, a broad nib.
/// </summary>
internal static class ChildHand
{
    // strokes apart by '|', points "x,y"; the small letters are 1 high, the capitals 1.65
    private static readonly Dictionary<char, (float Wide, string Strokes)> Glyphs = new()
    {
        ['a'] = (0.9f, "0.75,0.75 0.55,0.98 0.25,0.95 0.03,0.65 0.03,0.3 0.22,0.03 0.52,0.02 0.76,0.28|0.78,1.02 0.76,0.18 0.92,0"),
        ['b'] = (0.82f, "0,1.65 0,0|0,0.72 0.24,0.98 0.55,0.97 0.8,0.7 0.8,0.3 0.56,0.03 0.26,0.02 0,0.24"),
        ['c'] = (0.8f, "0.8,0.82 0.55,1 0.25,0.95 0.04,0.66 0.02,0.32 0.2,0.06 0.52,0 0.8,0.17"),
        ['d'] = (0.82f, "0.78,0.75 0.55,0.98 0.25,0.95 0.03,0.65 0.03,0.3 0.22,0.03 0.52,0.02 0.78,0.28|0.8,1.65 0.8,0"),
        ['e'] = (0.85f, "0.04,0.5 0.84,0.54 0.76,0.85 0.5,1.01 0.22,0.94 0.04,0.66 0.02,0.32 0.2,0.06 0.52,0 0.82,0.16"),
        ['f'] = (0.6f, "0.6,1.55 0.42,1.68 0.24,1.55 0.2,1.25 0.2,0|0,1 0.5,1.02"),
        ['g'] = (0.8f, "0.76,0.75 0.55,0.98 0.25,0.95 0.03,0.65 0.03,0.3 0.22,0.05 0.52,0.04 0.76,0.3|0.78,1.02 0.77,-0.3 0.62,-0.6 0.35,-0.66 0.1,-0.5"),
        ['h'] = (0.75f, "0,1.65 0,0|0,0.62 0.22,0.95 0.52,1 0.72,0.78 0.74,0"),
        ['i'] = (0.14f, "0.06,1 0.06,0|0.06,1.32 0.08,1.4"),
        ['j'] = (0.42f, "0.38,1 0.38,-0.4 0.22,-0.64 0.02,-0.55|0.38,1.32 0.4,1.4"),
        ['k'] = (0.7f, "0,1.65 0,0|0.66,1 0.02,0.4|0.24,0.56 0.7,0"),
        ['l'] = (0.3f, "0.03,1.65 0.02,0.2 0.1,0.02 0.28,0.06"),
        ['m'] = (1.15f, "0,1 0,0|0,0.62 0.18,0.95 0.42,0.98 0.55,0.74 0.55,0.04|0.55,0.64 0.74,0.95 0.98,0.97 1.12,0.72 1.12,0"),
        ['n'] = (0.75f, "0,1 0,0|0,0.62 0.22,0.95 0.52,1 0.72,0.78 0.74,0"),
        ['o'] = (0.85f, "0.45,1 0.18,0.91 0.02,0.6 0.06,0.24 0.3,0 0.6,0.03 0.82,0.3 0.84,0.66 0.66,0.94 0.4,1.01"),
        ['œ'] = (1.5f, "0.4,1 0.18,0.91 0.02,0.6 0.06,0.24 0.3,0 0.56,0.05 0.72,0.3 0.74,0.66 0.6,0.94 0.36,1.01|0.74,0.5 1.5,0.54 1.42,0.85 1.18,1.01 0.92,0.93 0.76,0.66|0.74,0.34 0.9,0.07 1.18,0 1.48,0.16"),
        ['p'] = (0.85f, "0.02,1.02 0,-0.65|0.02,0.72 0.24,0.98 0.55,0.97 0.82,0.7 0.8,0.3 0.56,0.03 0.26,0.02 0.02,0.24"),
        ['q'] = (0.82f, "0.8,0.72 0.56,0.97 0.26,0.98 0.02,0.7 0.02,0.3 0.26,0.03 0.56,0.02 0.8,0.24|0.8,1.02 0.8,-0.65"),
        ['r'] = (0.6f, "0.02,1 0.02,0|0.02,0.62 0.2,0.92 0.4,1 0.6,0.88"),
        ['s'] = (0.75f, "0.72,0.86 0.48,1 0.18,0.93 0.07,0.71 0.24,0.56 0.54,0.46 0.73,0.3 0.66,0.08 0.38,0 0.05,0.11"),
        ['t'] = (0.65f, "0.28,1.5 0.26,0.22 0.4,0.02 0.64,0.1|0,1.04 0.62,1.08"),
        ['u'] = (0.76f, "0,1 0.02,0.28 0.22,0.02 0.48,0.02 0.73,0.32|0.74,1 0.76,0"),
        ['v'] = (0.76f, "0,1 0.38,0 0.76,1"),
        ['w'] = (1.12f, "0,1 0.28,0 0.56,0.8 0.84,0 1.12,1"),
        ['x'] = (0.72f, "0,1 0.72,0|0.72,1 0,0"),
        ['y'] = (0.78f, "0,1 0.4,0.06|0.78,1 0.4,0.06 0.14,-0.65"),
        ['z'] = (0.74f, "0.02,1 0.7,1 0,0 0.74,0"),

        ['A'] = (1f, "0,0 0.5,1.65 1,0|0.2,0.58 0.8,0.58"),
        ['B'] = (0.85f, "0,1.65 0,0|0,1.65 0.5,1.62 0.72,1.38 0.62,1 0.3,0.86 0,0.86|0.3,0.86 0.7,0.76 0.85,0.46 0.74,0.14 0.44,0 0,0"),
        ['C'] = (0.95f, "0.95,1.38 0.7,1.63 0.36,1.62 0.1,1.3 0,0.82 0.1,0.34 0.36,0.03 0.7,0 0.95,0.26"),
        ['D'] = (0.95f, "0,1.65 0,0|0,1.65 0.45,1.6 0.8,1.3 0.95,0.82 0.8,0.34 0.45,0.03 0,0"),
        ['E'] = (0.78f, "0.75,1.65 0,1.65 0,0 0.78,0|0,0.86 0.6,0.86"),
        ['F'] = (0.75f, "0.75,1.65 0,1.65 0,0|0,0.86 0.6,0.86"),
        ['G'] = (0.95f, "0.95,1.38 0.7,1.63 0.36,1.62 0.1,1.3 0,0.82 0.1,0.34 0.36,0.03 0.7,0 0.95,0.26 0.95,0.72 0.55,0.72"),
        ['H'] = (0.85f, "0,1.65 0,0|0.85,1.65 0.85,0|0,0.86 0.85,0.86"),
        ['I'] = (0.4f, "0.2,1.65 0.2,0|0,1.65 0.4,1.65|0,0 0.4,0"),
        ['J'] = (0.7f, "0.7,1.65 0.7,0.35 0.5,0.04 0.24,0.02 0.02,0.3"),
        ['K'] = (0.85f, "0,1.65 0,0|0.82,1.65 0.02,0.72|0.3,0.96 0.85,0"),
        ['L'] = (0.72f, "0,1.65 0,0 0.72,0"),
        ['M'] = (1.1f, "0,0 0.04,1.65 0.55,0.7 1.06,1.65 1.1,0"),
        ['N'] = (0.95f, "0,0 0,1.6|0,1.6 0.95,0|0.95,0 0.95,1.65"),
        ['O'] = (1f, "0.5,1.65 0.2,1.52 0.02,1.1 0.02,0.55 0.2,0.14 0.5,0 0.8,0.14 0.98,0.55 0.98,1.1 0.8,1.52 0.46,1.66"),
        ['P'] = (0.8f, "0,1.65 0,0|0,1.65 0.5,1.62 0.78,1.4 0.78,1.05 0.52,0.82 0,0.8"),
        ['Q'] = (1.05f, "0.5,1.65 0.2,1.52 0.02,1.1 0.02,0.55 0.2,0.14 0.5,0 0.8,0.14 0.98,0.55 0.98,1.1 0.8,1.52 0.46,1.66|0.6,0.45 1.05,-0.1"),
        ['R'] = (0.82f, "0,1.65 0,0|0,1.65 0.5,1.62 0.78,1.4 0.78,1.05 0.52,0.82 0,0.8|0.35,0.81 0.82,0"),
        ['S'] = (0.85f, "0.82,1.42 0.55,1.64 0.22,1.6 0.06,1.34 0.18,1.04 0.55,0.86 0.82,0.62 0.82,0.28 0.6,0.04 0.26,0 0.02,0.2"),
        ['T'] = (0.9f, "0,1.65 0.9,1.65|0.45,1.65 0.45,0"),
        ['U'] = (0.88f, "0,1.65 0,0.5 0.14,0.14 0.44,0 0.74,0.14 0.88,0.5 0.88,1.65"),
        ['V'] = (0.96f, "0,1.65 0.48,0 0.96,1.65"),
        ['W'] = (1.32f, "0,1.65 0.32,0 0.66,1.2 1,0 1.32,1.65"),
        ['X'] = (0.85f, "0,1.65 0.85,0|0.85,1.65 0,0"),
        ['Y'] = (0.9f, "0,1.65 0.45,0.85 0.9,1.65|0.45,0.85 0.45,0"),
        ['Z'] = (0.85f, "0,1.65 0.82,1.65 0,0 0.85,0"),

        ['0'] = (0.75f, "0.38,1.65 0.14,1.48 0.02,1.05 0.02,0.55 0.14,0.14 0.38,0 0.62,0.14 0.74,0.55 0.74,1.05 0.62,1.48 0.36,1.66"),
        ['1'] = (0.45f, "0.06,1.28 0.42,1.65 0.42,0"),
        ['2'] = (0.82f, "0.04,1.32 0.24,1.62 0.58,1.64 0.78,1.36 0.7,1 0,0 0.82,0"),
        ['3'] = (0.8f, "0.06,1.5 0.34,1.66 0.66,1.56 0.72,1.24 0.5,0.92 0.24,0.88|0.5,0.92 0.78,0.66 0.78,0.28 0.56,0.02 0.24,0 0.02,0.18"),
        ['4'] = (0.84f, "0.6,0 0.6,1.65 0,0.48 0.84,0.48"),
        ['5'] = (0.8f, "0.72,1.65 0.1,1.65 0.06,0.94 0.44,1.06 0.74,0.84 0.78,0.42 0.56,0.05 0.24,0 0.02,0.18"),
        ['6'] = (0.78f, "0.66,1.62 0.34,1.42 0.1,0.95 0.04,0.45 0.2,0.08 0.5,0 0.74,0.2 0.76,0.6 0.54,0.86 0.26,0.84 0.06,0.55"),
        ['7'] = (0.8f, "0,1.65 0.8,1.65 0.28,0|0.18,0.84 0.66,0.84"),
        ['8'] = (0.8f, "0.42,0.9 0.14,1.1 0.14,1.45 0.4,1.66 0.68,1.46 0.66,1.1 0.42,0.9 0.1,0.68 0.06,0.26 0.36,0 0.66,0.06 0.8,0.36 0.72,0.7 0.42,0.9"),
        ['9'] = (0.76f, "0.74,1.15 0.52,0.88 0.24,0.9 0.06,1.15 0.1,1.48 0.34,1.66 0.62,1.58 0.76,1.2 0.72,0.6 0.5,0.14 0.18,0"),

        ['.'] = (0.14f, "0.03,0.02 0.1,0.09"),
        [','] = (0.16f, "0.1,0.1 0.1,0 0,-0.28"),
        ['!'] = (0.14f, "0.07,1.65 0.07,0.45|0.06,0.02 0.08,0.08"),
        ['?'] = (0.74f, "0.02,1.35 0.2,1.62 0.5,1.65 0.72,1.44 0.68,1.14 0.38,0.9 0.36,0.45|0.35,0.02 0.38,0.08"),
        [':'] = (0.14f, "0.06,0.1 0.08,0.16|0.06,0.76 0.08,0.82"),
        [';'] = (0.16f, "0.1,0.12 0.1,0.02 0,-0.26|0.08,0.76 0.1,0.82"),
        ['-'] = (0.52f, "0.02,0.55 0.5,0.58"),
        ['/'] = (0.6f, "0.02,-0.05 0.58,1.55"),
        ['\u2019'] = (0.2f, "0.16,1.68 0.04,1.28"),
        ['\''] = (0.2f, "0.16,1.68 0.04,1.28"),
        ['«'] = (0.74f, "0.34,0.85 0.04,0.52 0.34,0.2|0.72,0.85 0.42,0.52 0.72,0.2"),
        ['»'] = (0.74f, "0.02,0.85 0.32,0.52 0.02,0.2|0.4,0.85 0.7,0.52 0.4,0.2"),
        [' '] = (0.5f, ""),
    };

    static ChildHand()
    {
        // the accents, over the middle of their letter
        void With(char made, char letter, float up, string mark, string? body = null)
        {
            var (wide, strokes) = Glyphs[letter];
            var moved = mark.Split(' ');
            for (int i = 0; i < moved.Length; i++)
            {
                var p = Point(moved[i]) + new Vector2(wide / 2f, up);
                moved[i] = FormattableString.Invariant($"{p.X},{p.Y}");
            }
            Glyphs[made] = (wide, (body ?? strokes) + "|" + string.Join(' ', moved));
        }
        const string Acute = "-0.1,1.2 0.2,1.52", Grave = "-0.2,1.52 0.1,1.2", Hat = "-0.24,1.2 0,1.5 0.24,1.2";
        With('é', 'e', 0f, Acute);
        With('è', 'e', 0f, Grave);
        With('ê', 'e', 0f, Hat);
        With('à', 'a', 0f, Grave);
        With('â', 'a', 0f, Hat);
        With('î', 'i', 0f, Hat, "0.06,1 0.06,0");
        With('ô', 'o', 0f, Hat);
        With('û', 'u', 0f, Hat);
        With('ù', 'u', 0f, Grave);
        With('É', 'E', 0.65f, Acute);
        With('È', 'E', 0.65f, Grave);
        With('À', 'A', 0.65f, Grave);
        With('ç', 'c', 0f, "0.06,0 0.02,-0.2 0.16,-0.34 0.04,-0.52 -0.14,-0.46");
        With('Ç', 'C', 0f, "0.06,0 0.02,-0.2 0.16,-0.34 0.04,-0.52 -0.14,-0.46");
    }

    private static Vector2 Point(string pair)
    {
        var xy = pair.Split(',');
        return new Vector2(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture),
            float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    private const float Gap = 0.27f, Slant = 0.14f;

    /// <summary>
    /// <paramref name="lines"/> as one mesh in metres round its own middle, small letters <paramref name="small"/> high
    /// and no line wider than <paramref name="width"/> (all lines shrink alike); <paramref name="travel"/> is the pen's
    /// whole way. <paramref name="left"/>: the lines start together on the left of the width. <paramref name="path"/>
    /// gets the pen's points as a reader sees them, for a hand that follows the writing (<see cref="Pen"/>).
    /// </summary>
    public static ArrayMesh Write(string[] lines, float small, float width, float pitch, out float travel,
        bool left = false, float ink = 0.075f, bool fair = false, List<(float Run, Vector2 At)>? path = null)
    {
        // every letter's strokes first, in small-letter units: the fit is of what is really drawn
        var written = new List<List<Vector2[]>>[lines.Length];
        var from = new float[lines.Length];
        float widest = 0f, gap = fair ? 0.18f : Gap;
        int seed = 0;
        for (int l = 0; l < lines.Length; l++)
        {
            written[l] = [];
            float x = 0f, min = float.MaxValue, max = float.MinValue;
            foreach (char raw in lines[l])
            {
                char c = raw is '\u00a0' or '\u202f' ? ' ' : raw;
                var (w, strokes) = Glyphs[c];
                seed++;
                float N(int k) => fair ? 0f : FilmMesh.Noise(seed * 31 + k) - 0.5f;
                float tilt = N(1) * 0.14f, lift = N(2) * 0.16f, grow = 1f + N(3) * 0.14f;
                var letter = new List<Vector2[]>();
                int point = 0;
                foreach (string stroke in strokes.Split('|', StringSplitOptions.RemoveEmptyEntries))
                {
                    var points = Array.ConvertAll(stroke.Split(' '), pair =>
                    {
                        point++;
                        // an unsteady hand
                        var p = Point(pair) + new Vector2(N(10 + point), N(40 + point)) * 0.09f;
                        p = ((p - new Vector2(w / 2f, 0f)) * grow).Rotated(tilt) + new Vector2(w / 2f, lift);
                        p.X += p.Y * (fair ? 0.34f : Slant) + x;
                        return p;
                    });
                    if (fair) points = Rounded(points);
                    foreach (var p in points) { min = Mathf.Min(min, p.X - ink); max = Mathf.Max(max, p.X + ink); }
                    letter.Add(points);
                }
                written[l].Add(letter);
                x += w + gap;
            }
            if (min > max) { min = 0f; max = 0f; }
            from[l] = min;
            widest = Mathf.Max(widest, max - min);
        }

        float s = Mathf.Min(small, width / Mathf.Max(widest, 0.01f));
        var vertices = new List<Vector3>();
        var uv = new List<Vector2>();
        float run = 0f;
        for (int l = 0; l < lines.Length; l++)
        {
            float max = from[l];
            foreach (var letter in written[l])
                foreach (var points in letter)
                    foreach (var p in points) max = Mathf.Max(max, p.X + ink);
            var origin = new Vector2(left ? -width / 2f - from[l] * s : -(from[l] + max) / 2f * s, ((lines.Length - 1) / 2f - l) * pitch);
            foreach (var letter in written[l])
            {
                foreach (var points in letter)
                {
                    Vector2? last = null;
                    foreach (var p in points)
                    {
                        var at = origin + p * s;
                        if (last is { } a)
                        {
                            float next = run + a.DistanceTo(at);
                            // a broad nib held at 40 degrees: thick down, thin across
                            float half = s * ink * (fair ? 0.45f + 1.2f * Mathf.Abs(Mathf.Sin((at - a).Angle() - 0.7f)) : 1f);
                            Segment(vertices, uv, a, at, half, run, next);
                            run = next;
                        }
                        path?.Add((run, at));
                        last = at;
                    }
                    // the pen lifts
                    run += s * 0.4f;
                }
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

    /// <summary>Where the pen is when it has travelled <paramref name="run"/> along <paramref name="path"/>.</summary>
    public static Vector2 Pen(List<(float Run, Vector2 At)> path, float run)
    {
        if (path.Count == 0) return Vector2.Zero;
        int low = 0, high = path.Count - 1;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (path[mid].Run < run) low = mid + 1;
            else high = mid;
        }
        if (low == 0) return path[0].At;
        var (r0, a) = path[low - 1];
        var (r1, b) = path[low];
        return a.Lerp(b, Mathf.Clamp((run - r0) / Mathf.Max(r1 - r0, 1e-6f), 0f, 1f));
    }

    // a Catmull-Rom line through the points
    private static Vector2[] Rounded(Vector2[] p)
    {
        if (p.Length < 3) return p;
        const int Parts = 6;
        var round = new Vector2[(p.Length - 1) * Parts + 1];
        for (int i = 0; i + 1 < p.Length; i++)
            for (int k = 0; k < Parts; k++)
                round[i * Parts + k] = p[i].CubicInterpolate(p[i + 1], p[Math.Max(i - 1, 0)], p[Math.Min(i + 2, p.Length - 1)], k / (float)Parts);
        round[^1] = p[^1];
        return round;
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
