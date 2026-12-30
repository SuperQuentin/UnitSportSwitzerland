using Godot;

namespace UnitSport.Avatar.Fleet;

/// <summary>What a piece of a realistic aircraft is made of: <c>shaders/real_aircraft.gdshader</c> reads it from the vertex colour's alpha, fifteenths.</summary>
internal enum Airframe : byte
{
    /// <summary>The fuselage: all of its paint, windows and joints are drawn by the shader. UV: metres behind the nose, height; UV2: metres to the left, metres from the crown.</summary>
    Hull,
    /// <summary>Wing and tail panels. UV: metres along the span, share of the chord; UV2: the chord, m, and 1 above, −1 below, 0 a fin.</summary>
    Panel,
    /// <summary>An engine's cowl. UV: share of its length, turn round it (0..1); UV2: its length and radius, m.</summary>
    Cowl,
    Paint,
    /// <summary>Bare polished metal, and dull.</summary>
    Bright, Metal,
    Rubber,
    /// <summary>The inside of an intake, a bay: no light of its own to throw back.</summary>
    Dark,
    /// <summary>Fan blades; the spinner with its painted curl (UV: share of its length, turn).</summary>
    Blade, Spinner,
    Glass,
    /// <summary>The grey lining of an engine's intake, darker towards the fan. UV: share of the engine's length, turn.</summary>
    Lining,
}

/// <summary>
/// Smooth surfaces with true normals for the realistic aircraft (#3351), authored facing +Z like every avatar mesh. Each is a grid of points; its
/// normals are the grid's own, its triangles face away from the core line it is given.
/// </summary>
internal sealed class AirframeMesh
{
    private readonly List<Vector3> _at = [], _normal = [];
    private readonly List<Color> _colour = [];
    private readonly List<Vector2> _uv = [], _uv2 = [];
    private readonly List<int> _index = [];
    private readonly Transform3D _into;

    public int Triangles => _index.Count / 3;

    /// <param name="node">Where the node of these points hangs (node space).</param>
    public AirframeMesh(Transform3D node) => _into = node.AffineInverse();
    public AirframeMesh() : this(Transform3D.Identity) { }

    private static Vector3 Flip(Vector3 v) => new(-v.X, v.Y, -v.Z);

    private int Point(Vector3 p, Vector3 n, Color c, Airframe of, Vector2 uv, Vector2 uv2)
    {
        if (!p.IsFinite() || !n.IsFinite()) throw new ArgumentException($"a point of an aircraft at {p}, its normal {n}");
        _at.Add(_into * Flip(p));
        _normal.Add((_into.Basis * Flip(n)).Normalized());
        _colour.Add(c.SrgbToLinear() with { A = (int)of / 15f });
        _uv.Add(uv);
        _uv2.Add(uv2);
        return _at.Count - 1;
    }

    private void Join(int a, int b, int c)
    {
        var cross = (_at[b] - _at[a]).Cross(_at[c] - _at[a]);
        if (cross.LengthSquared() < 1e-14f) return;
        // clockwise from outside is a cross product pointing in
        if (cross.Dot(_normal[a] + _normal[b] + _normal[c]) > 0f) (b, c) = (c, b);
        _index.Add(a); _index.Add(b); _index.Add(c);
    }

    /// <summary>A surface of rows by columns, seen from the side away from <paramref name="core"/> (a point for each row).</summary>
    /// <param name="ring">The last column is the first again.</param>
    /// <param name="open">Where there is a hole: the square that begins at a row and a column.</param>
    public void Grid(int rows, int cols, Func<int, int, Vector3> at, Func<int, Vector3> core, Color colour, Airframe of, Func<int, int, (Vector2, Vector2)>? uv = null, bool ring = false, bool inside = false,
        Func<int, int, bool>? open = null, Func<int, int, Vector3>? normal = null)
    {
        var p = new Vector3[rows, cols];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) p[r, c] = at(r, c);
        int first = _at.Count;
        for (int r = 0; r < rows; r++)
        {
            var middle = core(r);
            for (int c = 0; c < cols; c++)
            {
                var along = p[Math.Min(r + 1, rows - 1), c] - p[Math.Max(r - 1, 0), c];
                var across = ring ? p[r, c == cols - 1 ? 1 : c + 1] - p[r, c == 0 ? cols - 2 : c - 1] : p[r, Math.Min(c + 1, cols - 1)] - p[r, Math.Max(c - 1, 0)];
                var outward = p[r, c] - middle;
                var n = along.Cross(across);
                // a row drawn together to a point has no way across
                n = across.LengthSquared() < 1e-9f || n.LengthSquared() < 1e-14f ? outward : n;
                if (n.Dot(outward) < 0f) n = -n;
                if (inside) n = -n;
                if (normal != null) n = normal(r, c);
                var (a, b) = uv?.Invoke(r, c) ?? (Vector2.Zero, Vector2.Zero);
                Point(p[r, c], n.Normalized(), colour, of, a, b);
            }
        }
        for (int r = 0; r < rows - 1; r++)
            for (int c = 0; c < cols - 1; c++)
            {
                if (open?.Invoke(r, c) == true) continue;
                int a = first + r * cols + c;
                Join(a, a + 1, a + cols);
                Join(a + 1, a + cols + 1, a + cols);
            }
    }

    /// <summary>
    /// A body turned round an axis: a profile of (metres along it, radius), whose outside is the one away from the axis where it goes along
    /// (so a face looks along the axis where the profile comes in to it). A corner is where one call ends and the next begins.
    /// </summary>
    /// <param name="length">What the UV's share along is of; 0: it is the share of the radius instead.</param>
    public void Lathe(Vector3 from, Vector3 axis, ReadOnlySpan<(float Along, float R)> profile, int sides, Color colour, Airframe of, float length = 1f, Func<float, float>? flat = null)
    {
        axis = axis.Normalized();
        var side = (Mathf.Abs(axis.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(axis).Normalized();
        var up = axis.Cross(side);
        var row = profile.ToArray();
        float most = row.Max(r => r.R);
        // the lower half of a flattened one is a squarer oval: its place and its normal, for a circle's
        (Vector3 At, Vector3 N) Turned(int r, int c)
        {
            float cos = Mathf.Cos(Mathf.Tau * c / sides), sin = Mathf.Sin(Mathf.Tau * c / sides), f = cos < 0f ? flat?.Invoke(row[r].Along) ?? 0f : 0f;
            if (f <= 0f) { var round = up * cos + side * sin; return (round, round); }
            float p = 1f - 1.6f * f, less = 1f - f, s = Mathf.Abs(sin);
            return (up * (-less * Mathf.Pow(-cos, p)) + side * (Mathf.Sign(sin) * Mathf.Pow(s, p)),
                (up * (-Mathf.Pow(-cos, 2f - p) / less) + side * (Mathf.Sign(sin) * Mathf.Pow(s, 2f - p))).Normalized());
        }
        Grid(row.Length, sides + 1, (r, c) => from + axis * row[r].Along + Turned(r, c).At * row[r].R, r => from + axis * row[r].Along, colour, of,
            (r, c) => (new Vector2(length > 0f ? row[r].Along / length : row[r].R / most, c / (float)sides), new Vector2(length, most)), ring: true,
            normal: (r, c) =>
            {
                var (a, b) = (row[Math.Max(r - 1, 0)], row[Math.Min(r + 1, row.Length - 1)]);
                return (Turned(r, c).N * (b.Along - a.Along) - axis * (b.R - a.R)).Normalized();
            });
    }

    /// <summary>A flat face, its corners in order round it.</summary>
    public void Face(ReadOnlySpan<Vector3> corners, Vector3 normal, Color colour, Airframe of, Vector2 uv2 = default)
    {
        int first = _at.Count;
        foreach (var p in corners) Point(p, normal, colour, of, Vector2.Zero, uv2);
        for (int i = 1; i + 1 < corners.Length; i++) Join(first, first + i, first + i + 1);
    }

    /// <summary>A flat-coloured polygon with a normal at each corner.</summary>
    public void Face(ReadOnlySpan<Vector3> corners, ReadOnlySpan<Vector3> normals, Color colour, Airframe of)
    {
        int first = _at.Count;
        for (int i = 0; i < corners.Length; i++) Point(corners[i], normals[i], colour, of, Vector2.Zero, Vector2.Zero);
        for (int i = 1; i + 1 < corners.Length; i++) Join(first, first + i, first + i + 1);
    }

    public void Disc(Vector3 centre, Vector3 normal, float radius, int sides, Color colour, Airframe of)
    {
        normal = normal.Normalized();
        var side = (Mathf.Abs(normal.Y) > 0.9f ? Vector3.Right : Vector3.Up).Cross(normal).Normalized();
        var up = normal.Cross(side);
        Span<Vector3> round = stackalloc Vector3[sides];
        for (int i = 0; i < sides; i++) round[i] = centre + (up * Mathf.Cos(Mathf.Tau * i / sides) + side * Mathf.Sin(Mathf.Tau * i / sides)) * radius;
        Face(round, normal, colour, of);
    }

    public void Tube(Vector3 a, Vector3 b, float ra, float rb, int sides, Color colour, Airframe of, bool ends = true)
    {
        float l = a.DistanceTo(b);
        if (l < 0.001f) return;
        var axis = (b - a) / l;
        Lathe(a, axis, [(0f, ra), (l, rb)], sides, colour, of);
        if (!ends) return;
        if (ra > 0.005f) Disc(a, -axis, ra, sides, colour, of);
        if (rb > 0.005f) Disc(b, axis, rb, sides, colour, of);
    }

    public void Box(Vector3 centre, Vector3 size, Color colour, Airframe of, Basis? turned = null)
    {
        var b = turned ?? Basis.Identity;
        var half = size / 2;
        foreach (int axis in new[] { 0, 1, 2 })
            foreach (int s in new[] { -1, 1 })
            {
                Vector3 n = Vector3.Zero, u = Vector3.Zero, v = Vector3.Zero;
                n[axis] = s;
                u[(axis + 1) % 3] = half[(axis + 1) % 3];
                v[(axis + 2) % 3] = half[(axis + 2) % 3];
                var m = n * half[axis];
                Face([centre + b * (m - u - v), centre + b * (m + u - v), centre + b * (m + u + v), centre + b * (m - u + v)], b * n, colour, of);
            }
    }

    /// <summary>The surface these are of a node's mesh.</summary>
    public const string Surface = "airframe";

    /// <summary>These as one more surface of <paramref name="mesh"/>, with lighter levels of detail.</summary>
    public ArrayMesh AddTo(ArrayMesh mesh)
    {
        if (_index.Count == 0) return mesh;
        Core.ShowcaseTrace.Mark();
        var at = _at.ToArray();
        MeshBounds.Meshed(mesh, at);
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = at;
        arrays[(int)Mesh.ArrayType.Normal] = _normal.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colour.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = _uv.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = _uv2.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _index.ToArray();
        using var levels = Triangles > 400 ? Levels(arrays) : null;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, levels);
        mesh.SurfaceSetName(mesh.GetSurfaceCount() - 1, Surface);
        return mesh;
    }

    private static Godot.Collections.Dictionary Levels(Godot.Collections.Array arrays)
    {
        using var maker = new ImporterMesh();
        maker.AddSurface(Mesh.PrimitiveType.Triangles, arrays);
        maker.GenerateLods(25f, 60f, []);
        var levels = new Godot.Collections.Dictionary();
        for (int i = 0; i < maker.GetSurfaceLodCount(0); i++) levels[maker.GetSurfaceLodSize(0, i)] = maker.GetSurfaceLodIndices(0, i);
        return levels;
    }
}
