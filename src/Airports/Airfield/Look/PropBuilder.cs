using Godot;
using UnitSport.Terrain;

namespace UnitSport.Airports.Airfield;

/// <summary>
/// Flat-coloured solids for the airfield's furniture, as arrays a worker can fill. A model faces -Z, its right hand is +X. Colours are
/// given as seen (sRGB); alpha is how much of a lamp a face is (the prop shader's glow at night).
/// </summary>
public sealed class PropBuilder
{
    private readonly List<Vector3> _vertices = [];
    private readonly List<Color> _colors = [];
    private readonly List<int> _indices = [];

    /// <summary>Where what is drawn next stands.</summary>
    public Transform3D Place { get; set; } = Transform3D.Identity;

    public bool Empty => _indices.Count == 0;
    public int Triangles => _indices.Count / 3;

    public static Color Paint(float r, float g, float b, float lamp = 0) => new(r, g, b, lamp);

    /// <summary>A face, its corners anticlockwise seen from the front.</summary>
    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour)
    {
        int n = _vertices.Count;
        var linear = colour.SrgbToLinear() with { A = colour.A };
        foreach (var p in (ReadOnlySpan<Vector3>)[a, b, c, d]) { _vertices.Add(Place * p); _colors.Add(linear); }
        foreach (int i in (ReadOnlySpan<int>)[0, 2, 1, 0, 3, 2]) _indices.Add(n + i);
    }

    /// <summary>A box by its middle and size; the bottom is left out where <paramref name="floor"/> is false (it stands on the ground).</summary>
    public void Box(Vector3 middle, Vector3 size, Color colour, bool floor = false)
    {
        var h = size / 2;
        Vector3 P(int x, int y, int z) => middle + new Vector3(x * h.X, y * h.Y, z * h.Z);
        Quad(P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), colour);   // front, seen from -z
        Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), colour);
        Quad(P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), colour);
        Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), colour);
        Quad(P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1), colour);
        if (floor) Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), colour);
    }

    /// <summary>An upright drum between two heights, its radius at each; the ends are closed unless told not to.</summary>
    public void Drum(Vector3 foot, float height, float radius, float top, Color colour, int sides = 6, bool lid = true, bool floor = false, Func<int, Color>? each = null)
    {
        Vector3 P(int i, float r, float y) => foot + new Vector3(r * Mathf.Sin(Mathf.Tau * i / sides), y, -r * Mathf.Cos(Mathf.Tau * i / sides));
        for (int i = 0; i < sides; i++)
        {
            Quad(P(i + 1, radius, 0), P(i, radius, 0), P(i, top, height), P(i + 1, top, height), each?.Invoke(i) ?? colour);
            if (lid && top > 0.001f) Quad(foot + Vector3.Up * height, P(i + 1, top, height), P(i, top, height), foot + Vector3.Up * height, colour);
            if (floor) Quad(foot, P(i, radius, 0), P(i + 1, radius, 0), foot, colour);
        }
    }

    /// <summary>A text's strokes on a wall that faces -Z: <paramref name="foot"/> is under its middle.</summary>
    public void Text(string text, Vector3 foot, float height, float stroke, Color colour)
    {
        float width = height * 0.55f;
        foreach (var (x0, y0, x1, y1, w) in PaintFont.Lay(text, height, width, width * 0.4, stroke, stroke))
        {
            // seen from the front, right is -x
            var a = foot + new Vector3((float)-x0, (float)y0, 0);
            var b = foot + new Vector3((float)-x1, (float)y1, 0);
            var side = (b - a).Normalized().Cross(Vector3.Back) * (float)(w / 2);
            Quad(a - side, a + side, b + side, b - side, colour);
        }
    }

    public PierMeshBuilder.MeshData Data() => new(_vertices.ToArray(), _colors.ToArray(), _indices.ToArray());

    /// <summary>A place on the ground looking along a heading (degrees clockwise from north, -Z).</summary>
    public static Transform3D Stand(Vector3 at, double heading) => new(new Basis(Vector3.Up, (float)(-heading * Math.PI / 180)), at);
}
