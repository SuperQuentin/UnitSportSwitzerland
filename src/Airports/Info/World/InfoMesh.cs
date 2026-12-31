using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Info;

/// <summary>
/// Plain arrays for boards and signs (#2608): solid shapes in one surface, words in another cut glyph by glyph from the shared
/// atlas. Filled on any thread once <see cref="Warm"/> has run on the main one; <see cref="Commit"/> makes the mesh there.
/// </summary>
public sealed class InfoMesh
{
    /// <summary>A flat face to write on: its lower left corner, across, up; what is drawn stands a little in front.</summary>
    public readonly record struct Face(Vector3 Origin, Vector3 Right, Vector3 Up)
    {
        public Vector3 Out => Right.Cross(Up);
        public Vector3 At(float x, float y, float off = 0) => Origin + Right * x + Up * y + Out * off;
    }

    private sealed class Part
    {
        public readonly List<Vector3> V = [];
        public readonly List<Vector3> Normals = [];
        public readonly List<Color> C = [];
        public readonly List<Vector2> U = [];
        public readonly List<int> I = [];
    }

    private readonly Part _solid = new(), _words = new();
    public bool Empty => _solid.I.Count == 0 && _words.I.Count == 0;

    /// <summary>The atlas laid out: the first time on the main thread, for its font.</summary>
    public static void Warm() => _ = ShopSignAtlas.SpaceAdvance;

    public static Color Srgb(float r, float g, float b) => new Color(r, g, b).SrgbToLinear();

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        int k = _solid.V.Count;
        var n = (c - a).Cross(b - a).Normalized();
        foreach (var p in (ReadOnlySpan<Vector3>)[a, b, c, d]) { _solid.V.Add(p); _solid.Normals.Add(-n); _solid.C.Add(col); }
        // (Godot's front is clockwise)
        foreach (int i in (ReadOnlySpan<int>)[0, 2, 1, 0, 3, 2]) _solid.I.Add(k + i);
    }

    public void Rect(Face f, float x0, float y0, float x1, float y1, float off, Color col) => Quad(f.At(x0, y0, off), f.At(x1, y0, off), f.At(x1, y1, off), f.At(x0, y1, off), col);

    /// <summary>A convex shape of points round it, counter-clockwise as seen.</summary>
    public void Poly(Face f, float off, Color col, params ReadOnlySpan<Vector2> p)
    {
        int k = _solid.V.Count;
        foreach (var q in p) { _solid.V.Add(f.At(q.X, q.Y, off)); _solid.Normals.Add(f.Out); _solid.C.Add(col); }
        for (int i = 1; i + 1 < p.Length; i++) { _solid.I.Add(k); _solid.I.Add(k + i + 1); _solid.I.Add(k + i); }
    }

    /// <summary>
    /// A box whose front is the face, <paramref name="deep"/> behind it, in a case of another colour. Its back is the case's too, or in
    /// <paramref name="back"/>'s colour within a frame of the case, <paramref name="frame"/> wide (0: none).
    /// </summary>
    public void Box(Face f, float w, float h, float deep, Color col, Color? cased = null, Color? back = null, float frame = 0)
    {
        Rect(f, 0, 0, w, h, 0, col);
        var dark = cased ?? col * 0.7f;
        var b = Back(f, w, deep);
        float e = back == null ? 0 : frame;
        // (frame and panel lie side by side in one plane: nothing one could flicker through)
        Rect(b, e, e, w - e, h - e, 0, back ?? dark);
        if (e > 0)
        {
            Rect(b, 0, 0, w, e, 0, dark);
            Rect(b, 0, h - e, w, h, 0, dark);
            Rect(b, 0, e, e, h - e, 0, dark);
            Rect(b, w - e, e, w, h - e, 0, dark);
        }
        Quad(f.At(0, 0, -deep), f.At(0, 0), f.At(0, h), f.At(0, h, -deep), dark);
        Quad(f.At(w, 0), f.At(w, 0, -deep), f.At(w, h, -deep), f.At(w, h), dark);
        Quad(f.At(0, 0, -deep), f.At(w, 0, -deep), f.At(w, 0), f.At(0, 0), dark);
        Quad(f.At(0, h), f.At(w, h), f.At(w, h, -deep), f.At(0, h, -deep), dark);
    }

    /// <summary>The other side of a panel <paramref name="w"/> wide and <paramref name="deep"/> thick, to write on.</summary>
    public static Face Back(Face f, float w, float deep) => new(f.At(w, 0, -deep), -f.Right, f.Up);

    /// <summary>For the check: how many glyphs look this way, and how much of the solid shapes.</summary>
    public (int Glyphs, float Solid) Facing(Vector3 way)
    {
        float solid = 0;
        for (int i = 0; i < _solid.I.Count; i += 3)
            if (_solid.Normals[_solid.I[i]].Dot(way) > 0.99f)
                solid += (_solid.V[_solid.I[i + 1]] - _solid.V[_solid.I[i]]).Cross(_solid.V[_solid.I[i + 2]] - _solid.V[_solid.I[i]]).Length() / 2;
        return (_words.Normals.Count(n => n.Dot(way) > 0.99f) / 4, solid);
    }

    // ── words ──

    private const float Dash = 0.42f, Dot = 0.3f;

    /// <summary>The nearest thing the atlas has: a letter without its accent for the few it lacks.</summary>
    private static string Drawable(string s)
    {
        bool plain = true;
        foreach (char c in s) plain &= c is ' ' or '–' or '·' || ShopSignAtlas.Glyphs.Contains(c);
        if (plain) return s;
        var o = new StringBuilder();
        foreach (char c in s)
        {
            if (c is ' ' or '–' or '·' || ShopSignAtlas.Glyphs.Contains(c)) { o.Append(c); continue; }
            string one = c switch { 'ł' => "l", 'Ł' => "L", 'đ' => "d", 'Đ' => "D", 'ı' => "i", '‘' => "’", '\u00a0' or '\u202f' => " ", _ => c.ToString().Normalize(NormalizationForm.FormD) };
            foreach (char d in one) if (CharUnicodeInfo.GetUnicodeCategory(d) != UnicodeCategory.NonSpacingMark) o.Append(d == ' ' || ShopSignAtlas.Glyphs.Contains(d) ? d : '?');
        }
        return o.ToString();
    }

    /// <summary>A text's width at letters' band <paramref name="h"/> high.</summary>
    public static float Width(string s, float h)
    {
        float w = 0;
        foreach (char c in Drawable(s)) w += c switch { ' ' => ShopSignAtlas.SpaceAdvance, '–' => Dash, '·' => Dot, _ => ShopSignAtlas.Glyph(c)!.Value.Advance };
        return w * h;
    }

    /// <summary>Writes a text from its lower left corner; <paramref name="h"/> is the letters' band, a capital about 0.6 of it.</summary>
    public void Text(Face f, float x, float y, string s, float h, Color col, float off = 0.006f)
    {
        foreach (char c in Drawable(s))
        {
            if (c == ' ') { x += ShopSignAtlas.SpaceAdvance * h; continue; }
            if (c == '–') { Rect(f, x + 0.06f * h, y + 0.43f * h, x + (Dash - 0.06f) * h, y + 0.5f * h, off, col); x += Dash * h; continue; }
            if (c == '·') { Rect(f, x + 0.1f * h, y + 0.42f * h, x + 0.2f * h, y + 0.52f * h, off, col); x += Dot * h; continue; }
            var g = ShopSignAtlas.Glyph(c)!.Value;
            float x0 = x - g.Pad * h, x1 = x0 + g.Cell.Aspect * h;
            int k = _words.V.Count;
            _words.V.Add(f.At(x0, y, off)); _words.V.Add(f.At(x1, y, off)); _words.V.Add(f.At(x1, y + h, off)); _words.V.Add(f.At(x0, y + h, off));
            _words.U.Add(new(g.Cell.U0, g.Cell.V1)); _words.U.Add(new(g.Cell.U1, g.Cell.V1)); _words.U.Add(new(g.Cell.U1, g.Cell.V0)); _words.U.Add(new(g.Cell.U0, g.Cell.V0));
            for (int i = 0; i < 4; i++) { _words.Normals.Add(f.Out); _words.C.Add(col); }
            foreach (int i in (ReadOnlySpan<int>)[0, 2, 1, 0, 3, 2]) _words.I.Add(k + i);
            x += g.Advance * h;
        }
    }

    // ── the mesh ──

    private static ShaderMaterial? _wordsLook;
    private static StandardMaterial3D? _solidLook;

    /// <summary>The mesh, on the main thread; null when nothing was drawn.</summary>
    public ArrayMesh? Commit(Node host)
    {
        if (Empty) return null;
        _solidLook ??= new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true };
        if (_wordsLook == null)
        {
            _wordsLook = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/airport_info.gdshader") };
        }
        // (asked each time: whoever draws the atlas first makes its texture)
        _wordsLook.SetShaderParameter("atlas", ShopSignAtlas.Material(host).GetShaderParameter("atlas"));
        var mesh = new ArrayMesh();
        foreach (var (p, look) in new (Part, Material)[] { (_solid, _solidLook), (_words, _wordsLook) })
        {
            if (p.I.Count == 0) continue;
            var a = new Godot.Collections.Array();
            a.Resize((int)Mesh.ArrayType.Max);
            a[(int)Mesh.ArrayType.Vertex] = p.V.ToArray();
            a[(int)Mesh.ArrayType.Normal] = p.Normals.ToArray();
            a[(int)Mesh.ArrayType.Color] = p.C.ToArray();
            if (p.U.Count > 0) a[(int)Mesh.ArrayType.TexUV] = p.U.ToArray();
            a[(int)Mesh.ArrayType.Index] = p.I.ToArray();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, a);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, look);
        }
        return mesh;
    }
}
