using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The few solids the film's sets are made of, built once into one vertex-coloured mesh in the piece's own frame.
/// Every face is wound by an outward hint, so none is inside out.
/// </summary>
internal sealed class FilmMesh
{
    private readonly List<Vector3> _vertices = [], _normals = [];
    private readonly List<Color> _colors = [];

    /// <summary>Set: the light is painted into the colours, from this way (for an unshaded material).</summary>
    public Vector3? Bake;

    /// <summary>Plain toon-lit vertex colours, the figures' own material.</summary>
    public static Material Lit => Avatar.HumanMeshBuilder.Material();

    public static StandardMaterial3D Glow() => new() { VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };

    public void Tri(Vector3 a, Vector3 b, Vector3 c, Color colour, Vector3 outward)
    {
        var n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-14f) return;
        n = n.Normalized();
        // Godot's front face is clockwise seen from outside
        if (n.Dot(outward) > 0f) (b, c) = (c, b);
        else n = -n;
        Point(a, n, colour);
        Point(b, n, colour);
        Point(c, n, colour);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour, Vector3 outward)
    {
        Tri(a, b, c, colour, outward);
        Tri(a, c, d, colour, outward);
    }

    public void Box(Vector3 centre, Vector3 size, Color colour, Basis? turn = null)
    {
        var basis = turn ?? Basis.Identity;
        var h = size / 2f;
        for (int axis = 0; axis < 3; axis++)
            for (int side = -1; side <= 1; side += 2)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                Vector3 At(float su, float sv)
                {
                    var p = Vector3.Zero;
                    p[axis] = side * h[axis];
                    p[u] = su * h[u];
                    p[v] = sv * h[v];
                    return centre + basis * p;
                }
                var normal = Vector3.Zero;
                normal[axis] = side;
                Quad(At(-1, -1), At(1, -1), At(1, 1), At(-1, 1), colour, basis * normal);
            }
    }

    /// <summary>A box between two corners.</summary>
    public void Block(float x0, float x1, float y0, float y1, float z0, float z1, Color colour) =>
        Box(new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (z0 + z1) / 2f), new Vector3(x1 - x0, y1 - y0, z1 - z0), colour);

    /// <summary>A tapered round bar from <paramref name="a"/> to <paramref name="b"/>, capped.</summary>
    public void Cone(Vector3 a, Vector3 b, float ra, float rb, Color colour, int sides = 8, bool smooth = true)
    {
        var axis = (b - a).Normalized();
        var u = axis.Cross(Mathf.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
        var v = axis.Cross(u);
        for (int i = 0; i < sides; i++)
        {
            Vector3 o0 = Round(i), o1 = Round(i + 1), mid = (o0 + o1).Normalized();
            Vector3 p = a + o0 * ra, q = a + o1 * ra, r = b + o1 * rb, s = b + o0 * rb;
            if (smooth)
            {
                float slope = (ra - rb) / (b - a).Length();
                Vector3 n0 = (o0 + axis * slope).Normalized(), n1 = (o1 + axis * slope).Normalized();
                Smooth(p, q, r, n0, n1, n1, colour, mid);
                Smooth(p, r, s, n0, n1, n0, colour, mid);
            }
            else
                Quad(p, q, r, s, colour, mid);
            Tri(a, p, q, colour, -axis);
            Tri(b, r, s, colour, axis);
        }
        Vector3 Round(int i) => u * Mathf.Cos(Mathf.Tau * i / sides) + v * Mathf.Sin(Mathf.Tau * i / sides);
    }

    /// <summary>A ball of three radii, round-shaded; <paramref name="lumps"/> (a fraction) makes it uneven.</summary>
    public void Ball(Vector3 centre, Vector3 radii, Color colour, int around = 10, int down = 6, Basis? turn = null, float lumps = 0f, int seed = 0)
    {
        var basis = turn ?? Basis.Identity;
        (Vector3 P, Vector3 N) At(int i, int j)
        {
            float theta = Mathf.Pi * j / down, phi = Mathf.Tau * (i % around) / around;
            var d = new Vector3(Mathf.Sin(theta) * Mathf.Cos(phi), Mathf.Cos(theta), Mathf.Sin(theta) * Mathf.Sin(phi));
            float bump = j == 0 || j == down ? 1f : 1f + lumps * (Noise(seed + (i % around) * 13 + j * 71) - 0.5f) * 2f;
            return (centre + basis * (d * radii * bump), (basis * (d / radii)).Normalized());
        }
        for (int j = 0; j < down; j++)
            for (int i = 0; i < around; i++)
            {
                var (a, na) = At(i, j);
                var (b, nb) = At(i + 1, j);
                var (c, nc) = At(i + 1, j + 1);
                var (d, nd) = At(i, j + 1);
                var out_ = na + nb + nc + nd;
                if (j > 0) Smooth(a, b, c, na, nb, nc, colour, out_);
                if (j < down - 1) Smooth(a, c, d, na, nc, nd, colour, out_);
            }
    }

    /// <summary>A ring in the XY plane of <paramref name="at"/>.</summary>
    public void Torus(Transform3D at, float radius, float tube, Color colour, int around = 14, int sides = 6, float from = 0f, float arc = Mathf.Tau)
    {
        (Vector3 P, Vector3 N) At(int i, int j)
        {
            float a = from + arc * i / around, b = Mathf.Tau * j / sides;
            var ring = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            var n = ring * Mathf.Cos(b) + Vector3.Back * Mathf.Sin(b);
            return (at * (ring * radius + n * tube), (at.Basis * n).Normalized());
        }
        for (int i = 0; i < around; i++)
            for (int j = 0; j < sides; j++)
            {
                var (a, na) = At(i, j);
                var (b, nb) = At(i + 1, j);
                var (c, nc) = At(i + 1, j + 1);
                var (d, nd) = At(i, j + 1);
                var out_ = na + nb + nc + nd;
                Smooth(a, b, c, na, nb, nc, colour, out_);
                Smooth(a, c, d, na, nc, nd, colour, out_);
            }
    }

    public ArrayMesh Build()
    {
        Core.ShowcaseTrace.Mark();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public MeshInstance3D Node(Material? material = null) => new() { Mesh = Build(), MaterialOverride = material ?? Lit };

    /// <summary>A fixed number in 0..1 for <paramref name="n"/>.</summary>
    public static float Noise(int n) => Mathf.PosMod(Mathf.Sin(n * 127.1f + 311.7f) * 43758.547f, 1f);

    public static float Noise(int n, float low, float high) => Mathf.Lerp(low, high, Noise(n));

    private void Smooth(Vector3 a, Vector3 b, Vector3 c, Vector3 na, Vector3 nb, Vector3 nc, Color colour, Vector3 outward)
    {
        var n = (b - a).Cross(c - a);
        if (n.LengthSquared() < 1e-14f) return;
        if (n.Dot(outward) > 0f) (b, c, nb, nc) = (c, b, nc, nb);
        Point(a, na, colour);
        Point(b, nb, colour);
        Point(c, nc, colour);
    }

    private void Point(Vector3 p, Vector3 n, Color colour)
    {
        _vertices.Add(p);
        _normals.Add(n);
        if (Bake is { } light)
        {
            float k = 0.6f + 0.4f * Mathf.Max(n.Dot(light.Normalized()), 0f);
            colour = new Color(colour.R * k, colour.G * k, colour.B * k, colour.A);
        }
        _colors.Add(colour.SrgbToLinear());
    }
}
