using Godot;

namespace UnitSport.Build;

/// <summary>How a marked piece looks in take-back mode: the one that would go, one that cannot, one that would fall with it.</summary>
public enum MarkLook : byte { Target, Refused, Falling }

/// <summary>
/// The outline of take-back mode (#2434), all display: over each marked piece a translucent tint on its own mesh and a frame
/// round its box. Never colour alone: the target is red with a thick frame, a piece that cannot go is grey, hatched and thin,
/// a piece that would fall is orange and thin (and the tag at the target says which is which in words). The frame is unshaded
/// and drawn over everything, so it reads in Cartoon, PS1 and Realistic, by day and at night. Pooled nodes; the meshes are built
/// once per piece and material and a frame only moves nodes when the structure moved (<c>docs/notes/general/no-mesh-rebuild-per-frame.md</c>).
/// </summary>
public partial class TakeBackMarks : Node3D
{
    /// <summary>Marked at once: the target and as many falling pieces (a bigger collapse is counted in the tag, not drawn).</summary>
    public const int Max = 25;

    private static readonly StringName NColour = "colour", NHatch = "hatch", NNight = "night";

    private static readonly Color Red = new(1f, 0.16f, 0.12f), Grey = new(0.78f, 0.80f, 0.84f), Orange = new(1f, 0.62f, 0.10f);

    // the tint sits 2.5 cm off the piece's own surfaces so it does not z-fight with the piece it covers
    private const string FillCode = @"
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never;
uniform vec4 colour : source_color = vec4(1.0, 0.2, 0.15, 0.3);
uniform float hatch = 0.0;
uniform float night = 0.0;
varying vec3 lp;
void vertex() { lp = VERTEX; VERTEX += NORMAL * 0.025; }
void fragment() {
	float stripe = step(fract((lp.x + lp.y + lp.z) * 5.0), 0.4);
	ALBEDO = colour.rgb * mix(1.0, mix(0.7, 1.0, stripe), hatch) * mix(1.0, 0.8, night);
	ALPHA = colour.a * mix(1.0, mix(0.4, 1.8, stripe), hatch) * mix(1.0, 0.75, night);
}";

    // the frame: a dark band (vertex red 0) under a bright bar (vertex red 1), over everything
    private const string FrameCode = @"
shader_type spatial;
render_mode unshaded, depth_test_disabled, cull_disabled, blend_mix;
uniform vec4 colour : source_color = vec4(1.0, 0.2, 0.15, 1.0);
void fragment() {
	ALBEDO = mix(vec3(0.04, 0.03, 0.04), colour.rgb, COLOR.r);
	ALPHA = 0.97;
}";

    private static Shader? _fillShader, _frameShader;
    private static readonly Dictionary<(PieceKind, BuildMaterial, bool), ArrayMesh> Frames = new();

    private readonly ShaderMaterial[] _fillMat = new ShaderMaterial[3], _frameMat = new ShaderMaterial[3];
    private readonly Mark[] _marks = new Mark[Max];
    private int _shown;
    private Transform3D _frame;
    private bool _placed;
    private float _night;

    private sealed class Mark
    {
        public MeshInstance3D Fill = null!, Frame = null!;
        public Transform3D Local;
        public (PieceKind, BuildMaterial, MarkLook)? Of;
    }

    public TakeBackMarks()
    {
        Name = "TakeBackMarks";
        TopLevel = true;
        _fillShader ??= new Shader { Code = FillCode };
        _frameShader ??= new Shader { Code = FrameCode };
        foreach (var look in new[] { MarkLook.Target, MarkLook.Refused, MarkLook.Falling })
        {
            var c = look switch { MarkLook.Target => Red, MarkLook.Refused => Grey, _ => Orange };
            var fill = new ShaderMaterial { Shader = _fillShader };
            fill.SetShaderParameter(NColour, new Color(c, look == MarkLook.Target ? 0.32f : look == MarkLook.Refused ? 0.4f : 0.26f));
            fill.SetShaderParameter(NHatch, look == MarkLook.Refused ? 1f : 0f);
            _fillMat[(int)look] = fill;
            var frame = new ShaderMaterial { Shader = _frameShader, RenderPriority = 0 };
            frame.SetShaderParameter(NColour, c);
            _frameMat[(int)look] = frame;
        }
    }

    /// <summary>How many pieces are marked now (for probes).</summary>
    public int Shown => _shown;

    /// <summary>The look of mark <paramref name="i"/> (for probes), null when it is not drawn.</summary>
    public MarkLook? LookOf(int i) => i < _shown ? _marks[i].Of?.Item3 : null;

    /// <summary>The piece mark <paramref name="i"/> covers (for probes).</summary>
    public (PieceKind, BuildMaterial)? PieceOf(int i) => i < _shown && _marks[i].Of is { } o ? (o.Item1, o.Item2) : null;

    /// <summary>Marks nothing.</summary>
    public void Clear() => Count(0);

    /// <summary>Marks only the first <paramref name="n"/>.</summary>
    public void Count(int n)
    {
        n = Math.Clamp(n, 0, Max);
        for (int i = n; i < _shown; i++) _marks[i].Fill.Visible = _marks[i].Frame.Visible = false;
        _shown = n;
    }

    /// <summary>Marks slot <paramref name="i"/> (0 is the target) as <paramref name="look"/>; <paramref name="local"/> is the piece's place in its structure's frame.</summary>
    public void Set(int i, PieceKind kind, BuildMaterial material, MarkLook look, Transform3D local)
    {
        var m = _marks[i] ??= Create();
        if (m.Of != (kind, material, look))
        {
            m.Of = (kind, material, look);
            var mesh = StructureMeshes.Mesh(kind, material);
            m.Fill.Mesh = mesh;
            m.Fill.MaterialOverride = _fillMat[(int)look];
            m.Frame.Mesh = FrameOf(kind, material, mesh, look == MarkLook.Target);
            m.Frame.MaterialOverride = _frameMat[(int)look];
        }
        m.Local = local;
        m.Fill.Visible = m.Frame.Visible = true;
        if (i >= _shown) _shown = i + 1;
        _placed = false;
    }

    /// <summary>Puts every mark where its structure is now: only does anything when the frame moved or a mark was set.</summary>
    public void Place(Transform3D frame)
    {
        // calmer in the dark, where unshaded tints glare
        float night = World.DayNight.Instance?.Night ?? 0f;
        if (Mathf.Abs(night - _night) > 0.03f)
        {
            _night = night;
            foreach (var m in _fillMat) m.SetShaderParameter(NNight, night);
        }
        if (_placed && _frame == frame) return;
        _placed = true;
        _frame = frame;
        for (int i = 0; i < _shown; i++)
        {
            var at = frame * _marks[i].Local;
            _marks[i].Fill.GlobalTransform = at;
            _marks[i].Frame.GlobalTransform = at;
        }
    }

    private Mark Create()
    {
        var m = new Mark
        {
            Fill = new MeshInstance3D { Name = "Tint", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true, Visible = false },
            Frame = new MeshInstance3D { Name = "Frame", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true, Visible = false },
        };
        AddChild(m.Fill);
        AddChild(m.Frame);
        return m;
    }

    // ---- built once -----------------------------------------------------------------------------

    private static ArrayMesh FrameOf(PieceKind kind, BuildMaterial material, ArrayMesh mesh, bool thick)
    {
        if (Frames.TryGetValue((kind, material, thick), out var cached)) return cached;
        return Frames[(kind, material, thick)] = BuildFrame(StructureMeshes.Outline(kind) ?? new[] { mesh.GetAabb() }, thick ? 0.07f : 0.035f);
    }

    /// <summary>The twelve edges of each box as bars: a dark band a little wider under a bright bar (every band first).</summary>
    private static ArrayMesh BuildFrame(Aabb[] boxes, float t)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var (w, red) in new[] { (t + 0.05f, 0f), (t, 1f) })
        foreach (var box in boxes)
        {
            var lo = box.Position;
            var hi = box.End;
            float h = w / 2;
            var c = new Color(red, 0f, 0f);
            foreach (float y in new[] { lo.Y, hi.Y })
                foreach (float z in new[] { lo.Z, hi.Z })
                    Bar(st, new Vector3(lo.X - h, y - h, z - h), new Vector3(hi.X + h, y + h, z + h), c);   // along X
            foreach (float x in new[] { lo.X, hi.X })
                foreach (float z in new[] { lo.Z, hi.Z })
                    Bar(st, new Vector3(x - h, lo.Y - h, z - h), new Vector3(x + h, hi.Y + h, z + h), c);   // along Y
            foreach (float x in new[] { lo.X, hi.X })
                foreach (float y in new[] { lo.Y, hi.Y })
                    Bar(st, new Vector3(x - h, y - h, lo.Z - h), new Vector3(x + h, y + h, hi.Z + h), c);   // along Z
        }
        return st.Commit();
    }

    private static void Bar(SurfaceTool st, Vector3 a, Vector3 b, Color c)
    {
        Vector3 P(int i) => new(i % 2 == 0 ? a.X : b.X, (i / 2) % 2 == 0 ? a.Y : b.Y, i / 4 == 0 ? a.Z : b.Z);
        foreach (var (i, j, k, l) in new[] { (0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3) })
            foreach (var v in new[] { i, j, k, i, k, l })
            {
                st.SetColor(c);
                st.AddVertex(P(v));
            }
    }
}
