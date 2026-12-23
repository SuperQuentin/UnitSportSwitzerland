using Godot;

namespace UnitSport.World.Coasters;

/// <summary>
/// Writes tubes, boxes and plates into one vertex-coloured mesh for the prop shader (which takes a facet's normal from the
/// surface, so none are stored; colour alpha 0: nothing glows). Built once, never per frame.
/// </summary>
public sealed class CoasterMesh
{
    private readonly List<Vector3> _at = new();
    private readonly List<Color> _colours = new();
    private readonly List<int> _triangles = new();

    public int Triangles => _triangles.Count / 3;

    private int Add(Vector3 p, Color c) { _at.Add(p); _colours.Add(c with { A = 0 }); return _at.Count - 1; }

    private void Quad(int a, int b, int c, int d)
    {
        _triangles.Add(a); _triangles.Add(b); _triangles.Add(c);
        _triangles.Add(a); _triangles.Add(c); _triangles.Add(d);
    }

    /// <summary>A tube through <paramref name="path"/>, whose rings stand on <paramref name="side"/> and <paramref name="up"/> at each point.</summary>
    public void Sweep(IReadOnlyList<Vector3> path, IReadOnlyList<Vector3> side, IReadOnlyList<Vector3> up, float radius, int sides, Color colour)
    {
        int first = _at.Count;
        for (int i = 0; i < path.Count; i++)
            for (int k = 0; k < sides; k++)
            {
                float a = Mathf.Tau * k / sides;
                Add(path[i] + (side[i] * Mathf.Cos(a) + up[i] * Mathf.Sin(a)) * radius, colour);
            }
        for (int i = 0; i + 1 < path.Count; i++)
            for (int k = 0; k < sides; k++)
            {
                int a = first + i * sides + k, b = first + i * sides + (k + 1) % sides;
                Quad(a, b, b + sides, a + sides);
            }
    }

    public void Tube(Vector3 a, Vector3 b, float radius, Color colour, int sides = 6, float? end = null, bool caps = false)
    {
        var along = b - a;
        if (along.LengthSquared() < 1e-8f) return;
        along = along.Normalized();
        var u = (Mathf.Abs(along.Y) < 0.9f ? Vector3.Up : Vector3.Right).Cross(along).Normalized();
        var v = along.Cross(u);
        int first = _at.Count;
        for (int i = 0; i < 2; i++)
            for (int k = 0; k < sides; k++)
            {
                float t = Mathf.Tau * k / sides;
                Add((i == 0 ? a : b) + (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * (i == 0 ? radius : end ?? radius), colour);
            }
        for (int k = 0; k < sides; k++) Quad(first + k, first + (k + 1) % sides, first + sides + (k + 1) % sides, first + sides + k);
        if (!caps) return;
        for (int i = 0; i < 2; i++)
            for (int k = 1; k + 1 < sides; k++)
            {
                _triangles.Add(first + i * sides); _triangles.Add(first + i * sides + k); _triangles.Add(first + i * sides + k + 1);
            }
    }

    public void Box(Vector3 centre, Vector3 size, Color colour, Basis? turn = null)
    {
        var b = turn ?? Basis.Identity;
        var h = size * 0.5f;
        int o = _at.Count;
        for (int i = 0; i < 8; i++)
            Add(centre + b * new Vector3((i & 1) == 0 ? -h.X : h.X, (i & 2) == 0 ? -h.Y : h.Y, (i & 4) == 0 ? -h.Z : h.Z), colour);
        Quad(o, o + 1, o + 3, o + 2); Quad(o + 4, o + 6, o + 7, o + 5); Quad(o, o + 2, o + 6, o + 4);
        Quad(o + 1, o + 5, o + 7, o + 3); Quad(o + 2, o + 3, o + 7, o + 6); Quad(o, o + 4, o + 5, o + 1);
    }

    /// <summary>Rings of the same count joined one to the next, the first and last closed.</summary>
    public void Loft(IReadOnlyList<Vector3[]> rings, Color colour)
    {
        int n = rings[0].Length, first = _at.Count;
        foreach (var ring in rings) foreach (var p in ring) Add(p, colour);
        for (int i = 0; i + 1 < rings.Count; i++)
            for (int k = 0; k < n; k++) Quad(first + i * n + k, first + i * n + (k + 1) % n, first + (i + 1) * n + (k + 1) % n, first + (i + 1) * n + k);
        foreach (int end in new[] { first, first + (rings.Count - 1) * n })
            for (int k = 1; k + 1 < n; k++) { _triangles.Add(end); _triangles.Add(end + k); _triangles.Add(end + k + 1); }
    }

    /// <summary>A plate cut to <paramref name="outline"/> (z, y), from <paramref name="x0"/> to <paramref name="x1"/>: a car's side. The outline runs along the bottom and back along the top, point for point.</summary>
    public void Side(ReadOnlySpan<(float Z, float Top)> outline, float bottom, float x0, float x1, Color colour)
    {
        for (int i = 0; i + 1 < outline.Length; i++)
        {
            var (z0, t0) = outline[i];
            var (z1, t1) = outline[i + 1];
            int o = _at.Count;
            foreach (float x in new[] { x0, x1 })
            {
                Add(new Vector3(x, bottom, z0), colour); Add(new Vector3(x, bottom, z1), colour);
                Add(new Vector3(x, t1, z1), colour); Add(new Vector3(x, t0, z0), colour);
            }
            Quad(o, o + 1, o + 2, o + 3); Quad(o + 4, o + 7, o + 6, o + 5); Quad(o + 3, o + 2, o + 6, o + 7); Quad(o, o + 4, o + 5, o + 1);
            if (i == 0) Quad(o, o + 3, o + 7, o + 4);
            if (i + 2 == outline.Length) Quad(o + 1, o + 5, o + 6, o + 2);
        }
    }

    public ArrayMesh Build()
    {
        Core.ShowcaseTrace.Mark();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _at.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colours.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _triangles.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>Its triangles as a collision shape's faces.</summary>
    public Vector3[] Faces()
    {
        var faces = new Vector3[_triangles.Count];
        for (int i = 0; i < faces.Length; i++) faces[i] = _at[_triangles[i]];
        return faces;
    }
}
