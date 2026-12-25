using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Styles;

namespace UnitSport.Terrain.Village;

/// <summary>
/// What the realistic styles draw a cell's dressing with beside its prop mesh (#2885): laid stone and concrete under
/// <see cref="RealPlants.Masonry"/>, leaves under <see cref="RealPlants.Baked"/>, each one more surface of the cell's mesh. Any thread;
/// what the vertex streams hold is in the two shaders' heads.
/// </summary>
public sealed class RealGeo
{
    /// <summary>What a masonry face is made of: UV2.y in <c>shaders/real_masonry.gdshader</c>.</summary>
    public enum Kind { Laid, Slab, Earth }

    // linear, as the vertices take them: old mortared limestone, its coping, cast concrete; the Valais' schist; the Jura's pale stone
    public static readonly Color Lavaux = new(0.285f, 0.238f, 0.175f), Schist = new(0.205f, 0.190f, 0.165f), Jura = new(0.330f, 0.295f, 0.230f);
    public static readonly Color Coping = new(0.205f, 0.185f, 0.150f), Cement = new(0.225f, 0.207f, 0.172f);

    private sealed class Surface
    {
        public readonly List<Vector3> V = new(), N = new();
        public readonly List<float> T = new();
        public readonly List<Color> C = new();
        public readonly List<Vector2> U = new(), U2 = new();
        public readonly List<int> I = new();
    }

    private readonly Surface _stone = new(), _plants = new();

    public bool Empty => _stone.I.Count == 0 && _plants.I.Count == 0;

    /// <summary>Triangles: of masonry, of plants.</summary>
    public (int Masonry, int Plants) Triangles => (_stone.I.Count / 3, _plants.I.Count / 3);

    /// <summary>The masonry's box, and its normals. For the tests.</summary>
    public (Vector3 Lo, Vector3 Hi) Bounds => (_stone.V.Aggregate((a, b) => a.Min(b)), _stone.V.Aggregate((a, b) => a.Max(b)));
    public IReadOnlyList<Vector3> StoneNormals => _stone.N;

    private void Corner(Vector3 p, Vector3 n, Color c, Vector2 uv, float high, Kind kind)
    {
        _stone.V.Add(p); _stone.N.Add(n); _stone.C.Add(c with { A = 1f }); _stone.U.Add(uv); _stone.U2.Add(new Vector2(high, (float)kind));
    }

    private void Join(int from, bool quad)
    {
        _stone.I.Add(from); _stone.I.Add(from + 1); _stone.I.Add(from + 2);
        if (!quad) return;
        _stone.I.Add(from); _stone.I.Add(from + 2); _stone.I.Add(from + 3);
    }

    /// <summary>A run of wall between two of its stations, its own metres along (<paramref name="s0"/>, <paramref name="s1"/>) and up.</summary>
    public void Run(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 n0, Vector3 n1, Color col, Kind kind, float s0, float s1,
        (float A, float B, float C, float D) up, (float A, float B, float C, float D) high)
    {
        int i = _stone.V.Count;
        Corner(a, n0, col, new Vector2(s0, up.A), high.A, kind);
        Corner(b, n1, col, new Vector2(s1, up.B), high.B, kind);
        Corner(c, n1, col, new Vector2(s1, up.C), high.C, kind);
        Corner(d, n0, col, new Vector2(s0, up.D), high.D, kind);
        Join(i, true);
    }

    /// <summary>A flat face of a piece, in its frame <paramref name="t"/>: its pictures run level along it and up, on through the
    /// next piece in line; its foot is the frame's.</summary>
    public void Quad(in Transform3D t, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col, Kind kind) => Flat(t, [a, b, c, d], col, kind);

    public void Tri(in Transform3D t, Vector3 a, Vector3 b, Vector3 c, Color col, Kind kind) => Flat(t, [a, b, c], col, kind);

    private void Flat(in Transform3D t, System.ReadOnlySpan<Vector3> p, Color col, Kind kind)
    {
        var n = (p[1] - p[0]).Cross(p[2] - p[0]);
        if (n.LengthSquared() < 1e-10f && p.Length > 3) n = (p[2] - p[0]).Cross(p[3] - p[0]);
        if (n.LengthSquared() < 1e-10f) return;
        n = n.Normalized();
        bool level = Mathf.Abs(n.Y) > 0.7f;
        var along = level ? Vector3.Right : Vector3.Up.Cross(n).Normalized();
        // a face and the one that goes on from it on the next piece show one picture
        float shift = t.Origin.Dot(t.Basis * along), shiftZ = t.Origin.Dot(t.Basis.Z);
        int i = _stone.V.Count;
        var world = t.Basis * n;
        foreach (var q in p)
            Corner(t * q, world, col, level ? new Vector2(q.X + shift, q.Z + shiftZ) : new Vector2(q.Dot(along) + shift, q.Y), level ? 2f : q.Y, kind);
        Join(i, p.Length > 3);
    }

    /// <summary>A block standing in the ground: its top and four sides.</summary>
    public void Box(in Transform3D t, Vector3 centre, Vector3 size, Color col, Kind kind)
    {
        var h = size * 0.5f;
        Vector3 P(float x, float y, float z) => centre + new Vector3(x * h.X, y * h.Y, z * h.Z);
        Quad(t, P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), col, kind);
        Quad(t, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), col, kind);
        Quad(t, P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), col, kind);
        Quad(t, P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), col, kind);
        Quad(t, P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), col, kind);
    }

    /// <summary>A model of the leaf atlas, stretched by <paramref name="scale"/> and stood at <paramref name="t"/>.</summary>
    public void Model(RealPlants.Piece piece, in Transform3D t, Vector3 scale, Color tint)
    {
        int from = _plants.V.Count;
        for (int i = 0; i < piece.Vertices.Length; i++)
        {
            _plants.V.Add(t * (piece.Vertices[i] * scale));
            _plants.N.Add((t.Basis * piece.Normals[i]).Normalized());
            var tan = (t.Basis * new Vector3(piece.Tangents[i * 4], piece.Tangents[i * 4 + 1], piece.Tangents[i * 4 + 2])).Normalized();
            _plants.T.Add(tan.X); _plants.T.Add(tan.Y); _plants.T.Add(tan.Z); _plants.T.Add(piece.Tangents[i * 4 + 3]);
            _plants.C.Add(tint with { A = 1f });
            _plants.U.Add(piece.Uvs[i]);
            _plants.U2.Add(piece.Uv2s[i]);
        }
        foreach (int i in piece.Indices) _plants.I.Add(from + i);
    }

    /// <summary>An upright leaf card on its foot's middle, <paramref name="cell"/> its place in the atlas (0..1).</summary>
    public void Card(in Transform3D t, Vector3 foot, Vector3 along, Vector3 up, Rect2 cell, float sky, float number, Color tint)
    {
        int i = _plants.V.Count;
        var tan = (t.Basis * along).Normalized();
        System.ReadOnlySpan<(float X, float Y)> corners = [(-0.5f, 0), (0.5f, 0), (0.5f, 1), (-0.5f, 1)];
        foreach (var (x, y) in corners)
        {
            _plants.V.Add(t * (foot + along * x + up * y));
            _plants.N.Add((t.Basis * new Vector3(along.Z * 0.2f, 1f, -along.X * 0.2f + x * 0.4f)).Normalized());
            _plants.T.Add(tan.X); _plants.T.Add(tan.Y); _plants.T.Add(tan.Z); _plants.T.Add(1f);
            _plants.C.Add(tint with { A = 1f });
            _plants.U.Add(new Vector2(cell.Position.X + cell.Size.X * (x + 0.5f), cell.End.Y - cell.Size.Y * y));
            _plants.U2.Add(new Vector2(Mathf.Lerp(sky * 0.5f, sky, y), number));
        }
        _plants.I.Add(i); _plants.I.Add(i + 1); _plants.I.Add(i + 2);
        _plants.I.Add(i); _plants.I.Add(i + 2); _plants.I.Add(i + 3);
    }

    /// <summary>The surfaces, onto a cell's prop mesh or a mesh of their own (a tile worker: only the mesh store's calls are gated).</summary>
    public ArrayMesh? Onto(ArrayMesh? mesh)
    {
        mesh = Add(mesh, _stone, RealPlants.Masonry);
        return Add(mesh, _plants, RealPlants.Baked);
    }

    private static ArrayMesh? Add(ArrayMesh? mesh, Surface s, Material? material)
    {
        if (s.I.Count == 0 || material == null) return mesh;
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = s.V.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = s.N.ToArray();
        if (s.T.Count > 0) arrays[(int)Mesh.ArrayType.Tangent] = s.T.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = s.C.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = s.U.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = s.U2.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = s.I.ToArray();
        using var gate = Core.RenderGate.Hold();
        mesh ??= new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
        return mesh;
    }
}
