using Godot;
using UnitSport.Ui;

namespace UnitSport.Build;

/// <summary>What the ghost is told every frame: the piece, where it would stand, the grid it sits on, why not, how far from the ground.</summary>
public readonly record struct GhostView(
    PieceKind Kind, BuildMaterial Material, Transform3D World, Transform3D Frame, Slot Slot, string Reason, int Distance, bool Extras);

/// <summary>
/// The hammer's ghost and what explains it (#2429), all display. The piece itself is tinted by how well it would stand
/// (green solid, yellow weak, orange the last one the span allows, red and hatched when it cannot be built); around
/// the aimed cell a faint grid of the 2.4 m cells on that storey; on stairs and roofs an arrow (the way up, the
/// ridge's axis) where turning matters; above it a world-space tag (so it reads in a headset and needs no screen
/// layout): a word and a bar for the stability, or the reason with a cross. Nothing is colour alone.
/// Everything is built once (meshes, shaders); a frame only moves nodes and sets a value when it changed
/// (<c>docs/notes/general/no-mesh-rebuild-per-frame.md</c>). What it decides is <see cref="BuildGhostLogic"/>.
/// </summary>
public partial class BuildGhost : Node3D
{
    private const float S = BuildGrid.Cell, H = BuildGrid.Storey;
    /// <summary>Cells of grid drawn each side of the aimed one.</summary>
    private const int Radius = 3;

    private static readonly StringName NColour = "colour", NHatch = "hatch", NFill = "fill", NNight = "night";

    private static readonly Color Green = new(0.22f, 0.92f, 0.34f), Yellow = new(1f, 0.80f, 0.12f),
        Orange = new(1f, 0.45f, 0.12f), Red = new(1f, 0.25f, 0.20f);

    private const string BodyCode = @"
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never;
uniform vec4 colour : source_color = vec4(0.3, 1.0, 0.4, 0.35);
uniform float hatch = 0.0;
uniform float night = 0.0;
varying vec3 lp;
void vertex() { lp = VERTEX; }
void fragment() {
	float stripe = step(fract((lp.x + lp.y + lp.z) * 5.0), 0.4);
	ALBEDO = colour.rgb * mix(1.0, mix(0.7, 1.0, stripe), hatch) * mix(1.0, 0.75, night);
	ALPHA = colour.a * mix(1.0, mix(0.45, 1.8, stripe), hatch) * mix(1.0, 0.8, night);
}";

    private const string GridCode = @"
shader_type spatial;
render_mode unshaded, blend_mix, cull_disabled, depth_draw_never;
uniform float fade_end = 8.0;
uniform float night = 0.0;
varying vec3 lp;
void vertex() { lp = VERTEX; }
void fragment() {
	float fade = 1.0 - smoothstep(fade_end * 0.3, fade_end, length(lp.xz));
	vec2 q = abs(lp.xz);
	float aimed = step(max(q.x, q.y), 1.28);
	ALBEDO = COLOR.rgb;
	ALPHA = COLOR.a * fade * mix(1.0, 1.8, aimed) * mix(1.0, 0.35, night);
}";

    // a screen-facing quad that keeps its scale: the stability bar and the cross
    private const string TagCode = @"
shader_type spatial;
render_mode unshaded, depth_test_disabled, cull_disabled, blend_mix;
uniform vec4 colour : source_color = vec4(0.3, 1.0, 0.4, 1.0);
uniform float fill = 1.0;
uniform float cross_mode = 0.0;
varying vec2 uv;
void vertex() {
	MODELVIEW_MATRIX = VIEW_MATRIX * mat4(INV_VIEW_MATRIX[0], INV_VIEW_MATRIX[1], INV_VIEW_MATRIX[2], MODEL_MATRIX[3]);
	MODELVIEW_MATRIX = MODELVIEW_MATRIX * mat4(vec4(length(MODEL_MATRIX[0].xyz), 0.0, 0.0, 0.0), vec4(0.0, length(MODEL_MATRIX[1].xyz), 0.0, 0.0), vec4(0.0, 0.0, length(MODEL_MATRIX[2].xyz), 0.0), vec4(0.0, 0.0, 0.0, 1.0));
	uv = UV;
}
void fragment() {
	if (cross_mode > 0.5) {
		vec2 p = uv * 2.0 - 1.0;
		float arm = step(min(abs(p.x - p.y), abs(p.x + p.y)) * 0.7071, 0.13) * step(max(abs(p.x), abs(p.y)), 0.62);
		float ring = step(length(p), 1.0);
		vec3 c = mix(colour.rgb * 0.8, vec3(1.0), arm);
		ALBEDO = mix(vec3(0.05), c, step(length(p), 0.88));
		ALPHA = ring * 0.95;
	} else {
		float inner = step(0.06, uv.y) * step(uv.y, 0.94) * step(0.015, uv.x) * step(uv.x, 0.985);
		float on = inner * step(uv.x, fill);
		ALBEDO = mix(vec3(0.04, 0.05, 0.07), colour.rgb, on);
		ALPHA = mix(0.95, 0.9, on);
		ALBEDO = mix(vec3(1.0), ALBEDO, inner);
	}
}";

    private static Shader? _bodyShader, _gridShader, _tagShader;
    private static ArrayMesh? _gridMesh, _climbMesh, _ridgeMesh, _leftMesh, _rightMesh;

    private readonly MeshInstance3D _body, _grid, _arrow, _bar, _cross;
    private readonly ShaderMaterial _bodyMat, _barMat, _crossMat;
    private readonly Node3D _tag;
    private readonly Label3D _word, _why;

    private (PieceKind, BuildMaterial) _meshOf = ((PieceKind)255, 0);
    private Transform3D _lastWorld, _lastGrid;
    private (bool Refused, Stability Level, bool Extras)? _look;
    private (bool, string, Stability, float)? _tagOf;
    private GhostArrow _arrowOf;
    private float _tagScale;
    private bool _bodyOn, _extrasOn, _takeOn;
    private (bool, string, string, string)? _takeOf;
    private readonly ShaderMaterial _gridMat;
    private float _night;
    private Vector3 _lastTag;

    public BuildGhost()
    {
        Name = "BuildGhost";
        _bodyMat = new ShaderMaterial { Shader = _bodyShader ??= new Shader { Code = BodyCode } };
        _body = new MeshInstance3D
        {
            Name = "Piece", MaterialOverride = _bodyMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true, Visible = false,
        };
        AddChild(_body);

        _arrow = new MeshInstance3D
        {
            Name = "Arrow", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                NoDepthTest = true, RenderPriority = 2,
            },
        };
        _body.AddChild(_arrow);

        _grid = new MeshInstance3D
        {
            Name = "Grid", Mesh = _gridMesh ??= BuildGridMesh(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, TopLevel = true, Visible = false,
            MaterialOverride = _gridMat = new ShaderMaterial { Shader = _gridShader ??= new Shader { Code = GridCode } },
        };
        AddChild(_grid);

        _tag = new Node3D { Name = "Tag", TopLevel = true, Visible = false };
        AddChild(_tag);
        _word = Text("Word", 48, 0.0028f);
        _why = Text("Why", 40, 0.0026f);
        _why.Width = 760f;
        _why.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _barMat = Tag(Green, 0f);
        _crossMat = Tag(Red, 1f);
        _bar = new MeshInstance3D { Name = "Bar", Mesh = new QuadMesh { Size = new Vector2(0.8f, 0.12f) }, MaterialOverride = _barMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _cross = new MeshInstance3D { Name = "Cross", Mesh = new QuadMesh { Size = new Vector2(0.3f, 0.3f) }, MaterialOverride = _crossMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _tag.AddChild(_bar);
        _tag.AddChild(_cross);
    }

    private Label3D Text(string name, int size, float pixel)
    {
        var l = new Label3D
        {
            Name = name, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, Shaded = false, FontSize = size, PixelSize = pixel,
            OutlineSize = 14, OutlineModulate = new Color(0, 0, 0, 0.9f), Font = UiTheme.Bold, RenderPriority = 3, OutlineRenderPriority = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        _tag.AddChild(l);
        return l;
    }

    private static ShaderMaterial Tag(Color c, float cross) =>
        new ShaderMaterial { Shader = _tagShader ??= new Shader { Code = TagCode }, RenderPriority = 1 }.With(c, cross);

    // ---- what it shows now (for probes) -------------------------------------------------------

    /// <summary>The ghost piece is drawn.</summary>
    public bool PieceOn => _bodyOn;
    /// <summary>It is red and hatched: it cannot be built.</summary>
    public bool Refused => _look is { Refused: true };
    /// <summary>The stability word's level while it can be built.</summary>
    public Stability? Level => _look is { Refused: false } l ? l.Level : null;
    /// <summary>The arrow on the ghost.</summary>
    public GhostArrow Arrow => _arrowOf;
    /// <summary>The grid and the tag are drawn.</summary>
    public bool ExtrasOn => _extrasOn;
    /// <summary>The words over the ghost: the reason with a cross, or the stability word.</summary>
    public string TagText => _takeOn ? (_word.Visible ? _word.Text + "\n" : "") + _why.Text : !_extrasOn ? "" : _why.Visible ? _why.Text : _word.Text;
    /// <summary>The tag is the take-back mode's (#2434), not a ghost's.</summary>
    public bool TakeBackOn => _takeOn;
    /// <summary>The cross is drawn at the ghost.</summary>
    public bool CrossOn => (_extrasOn || _takeOn) && _cross.Visible;

    // ---- the frame ------------------------------------------------------------------------------

    public void Hide()
    {
        if (!_bodyOn && !_extrasOn && !_takeOn) return;
        _body.Visible = _grid.Visible = _tag.Visible = false;
        _bodyOn = _extrasOn = _takeOn = false;
        _takeOf = null;
        _look = null;
        _tagOf = null;
    }

    /// <summary>
    /// Take-back mode (#2434): no ghost, grid or arrow, only the tag over the piece looked at: "Take back" and what comes back
    /// (and what falls), or a cross and the reason it cannot go. <paramref name="refusal"/> empty: it can.
    /// </summary>
    public void ShowTakeBack(in Transform3D world, PieceKind kind, float lift, string refusal, string refund, string falls, Camera3D? camera)
    {
        if (!_takeOn)
        {
            _body.Visible = _grid.Visible = false;
            _bodyOn = _extrasOn = false;
            _look = null;
            _tagOf = null;
            _takeOn = _tag.Visible = true;
        }
        bool refused = refusal.Length > 0;
        var key = (refused, refusal, refund, falls);
        if (_takeOf != key)
        {
            _takeOf = key;
            _word.Visible = !refused;
            _bar.Visible = false;
            _why.Visible = true;
            _cross.Visible = refused;
            _why.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            if (refused)
            {
                _why.VerticalAlignment = VerticalAlignment.Center;
                _why.Text = refusal;
                _why.Modulate = new Color(0.88f, 0.9f, 0.94f);
                _why.Position = new Vector3(0, -0.02f, 0);
                _cross.Position = new Vector3(0, 0.4f, 0);
            }
            else
            {
                _word.Text = "Take back";
                _word.Modulate = new Color(1f, 0.42f, 0.36f);
                _word.Position = new Vector3(0, 0.34f, 0);
                _why.VerticalAlignment = VerticalAlignment.Top;
                _why.Text = falls.Length > 0 ? refund + "\n" + falls : refund;
                _why.Modulate = new Color(1f, 0.95f, 0.9f);
                _why.Position = new Vector3(0, 0.16f, 0);
            }
        }
        PlaceTag(world * StructureMeshes.Middle(kind) + Vector3.Up * (TagTop(kind) + lift), camera);
    }

    public void Show(in GhostView v, Camera3D? camera)
    {
        if (_takeOn)
        {
            _takeOn = false;
            _tag.Visible = _extrasOn = false;
            _takeOf = null;
            _tagOf = null;
        }
        if (_meshOf != (v.Kind, v.Material))
        {
            _meshOf = (v.Kind, v.Material);
            _body.Mesh = StructureMeshes.Mesh(v.Kind, v.Material);
        }
        // calmer in the dark, where unshaded colours and white lines glare
        float night = World.DayNight.Instance?.Night ?? 0f;
        if (Mathf.Abs(night - _night) > 0.03f)
        {
            _gridMat.SetShaderParameter(NNight, _night = night);
            _bodyMat.SetShaderParameter(NNight, night);
        }
        if (!_bodyOn) { _body.Visible = _bodyOn = true; _lastWorld = default; }
        if (_lastWorld != v.World) _body.GlobalTransform = _lastWorld = v.World;

        bool refused = v.Reason.Length > 0;
        int span = BuildGrid.Spec(v.Material).Span;
        var level = refused ? Stability.Weak : BuildGhostLogic.Level(v.Distance, span);   // level only means something when it can be built
        float support = refused ? 0f : Mathf.Max(BuildGhostLogic.Support(v.Distance, span), 0.1f);
        var look = (refused, level, v.Extras);
        if (_look != look)
        {
            _look = look;
            var c = refused ? Red : level switch { Stability.Solid => Green, Stability.Weak => Yellow, _ => Orange };
            _bodyMat.SetShaderParameter(NColour, new Color(c, 0.44f));
            _bodyMat.SetShaderParameter(NHatch, refused ? 1f : 0f);
        }

        // the grid: the aimed cell's storey in the structure's frame
        if (_extrasOn != v.Extras) _grid.Visible = _tag.Visible = _extrasOn = v.Extras;
        if (v.Extras)
        {
            var at = v.Frame * new Transform3D(Basis.Identity, new Vector3((v.Slot.X + 0.5f) * S, v.Slot.Y * H + 0.03f, (v.Slot.Z + 0.5f) * S));
            if (_lastGrid != at) _grid.GlobalTransform = _lastGrid = at;
        }

        // the arrow, only where turning changes something
        var arrow = v.Extras ? BuildGhostLogic.Arrow(v.Kind) : GhostArrow.None;
        if (arrow != _arrowOf)
        {
            _arrowOf = arrow;
            _arrow.Visible = arrow != GhostArrow.None;
            if (arrow == GhostArrow.Climb)
            {
                // the stairs climb toward +Z in their own frame: painted on the cell's floor like the grid, which
                // is what an eye 1.6 m up sees at a useful angle (a flat arrow at eye height would be edge-on)
                _arrow.Mesh = _climbMesh ??= BuildArrowMesh(false);
                _arrow.Transform = new Transform3D(Basis.Identity, new Vector3(0, 0.06f, 0));
            }
            else if (arrow == GhostArrow.Ridge)
            {
                // the ridge runs along X: a double arrow on the floor below it
                _arrow.Mesh = _ridgeMesh ??= BuildArrowMesh(true);
                _arrow.Transform = new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), new Vector3(0, 0.06f, 0));
            }
            else if (arrow is GhostArrow.TurnLeft or GhostArrow.TurnRight)
            {
                // the bent way up, lying just over the steps and the platform
                _arrow.Mesh = arrow == GhostArrow.TurnLeft ? _leftMesh ??= BuildTurnArrow(1) : _rightMesh ??= BuildTurnArrow(-1);
                _arrow.Transform = Transform3D.Identity;
            }
        }

        // the tag above it: stability, or why not
        if (!v.Extras) return;
        var key = (refused, v.Reason, level, support);
        if (_tagOf != key)
        {
            _tagOf = key;
            _word.Visible = _bar.Visible = !refused;
            _why.Visible = _cross.Visible = refused;
            if (refused)
            {
                _why.VerticalAlignment = VerticalAlignment.Center;
                _why.Text = v.Reason;
                _why.Modulate = new Color(1f, 0.82f, 0.8f);
                _why.Position = new Vector3(0, -0.02f, 0);
                _cross.Position = new Vector3(0, 0.4f, 0);
            }
            else
            {
                var c = level switch { Stability.Solid => Green, Stability.Weak => Yellow, _ => Orange };
                _word.Text = BuildGhostLogic.Word(level);
                _word.Modulate = c;
                _word.Position = new Vector3(0, 0.16f, 0);
                _bar.Position = Vector3.Zero;
                _barMat.SetShaderParameter(NColour, c);
                _barMat.SetShaderParameter(NFill, support);
            }
        }
        PlaceTag(v.World * StructureMeshes.Middle(v.Kind) + Vector3.Up * TagTop(v.Kind), camera);
    }

    /// <summary>How far above a piece's origin its tag floats.</summary>
    internal static float TagTop(PieceKind kind) =>
        BuildGrid.ClassOf(kind) == SlotClass.Floor ? 0.45f : kind == PieceKind.Roof ? H / 2 + 0.7f : H + 0.3f;

    private void PlaceTag(Vector3 tagAt, Camera3D? camera)
    {
        if (_lastTag != tagAt) _tag.GlobalPosition = _lastTag = tagAt;
        if (camera != null)
        {
            // the same size on screen near and far (a headset reads it too), within reason
            float scale = Mathf.Clamp(camera.GlobalPosition.DistanceTo(_tag.GlobalPosition) / 2.85f, 0.5f, 3.2f);
            if (Mathf.Abs(scale - _tagScale) > 0.02f) _tag.Scale = Vector3.One * (_tagScale = scale);
        }
    }

    // ---- built once -----------------------------------------------------------------------------

    private static ArrayMesh BuildGridMesh()
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float half = (Radius + 0.5f) * S;
        // a dark band under a light line, so it reads on snow and on grass; each of the four layers (band along Z,
        // band along X, line along Z, line along X) 1.2 cm above the last, so nothing is coplanar (z-fight, crossings)
        float y = 0f;
        foreach (var (w, col) in new[] { (0.17f, new Color(0.05f, 0.07f, 0.12f, 0.34f)), (0.045f, new Color(1f, 1f, 1f, 0.30f)) })
            for (int axis = 0; axis < 2; axis++, y += 0.012f)
                for (int k = -Radius; k <= Radius + 1; k++)
                {
                    float c = (k - 0.5f) * S;
                    if (axis == 0) Quad(st, c - w / 2, c + w / 2, -half, half, y, col);   // along Z
                    else Quad(st, -half, half, c - w / 2, c + w / 2, y, col);   // along X
                }
        return st.Commit();
    }

    /// <summary>An arrow lying in the XZ plane pointing +Z (a double one: both ways), white on a dark edge.</summary>
    private static ArrayMesh BuildArrowMesh(bool both)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        float tail = both ? -0.7f : -0.95f, tip = both ? 1.1f : 1.05f;
        void Shape(float grow, float y, Color c)
        {
            float neck = both ? 0.7f : 0.45f;
            Quad(st, -0.16f - grow, 0.16f + grow, tail - grow, neck + grow, y, c);   // the shaft
            Tri(st, new Vector3(-0.5f - grow * 1.6f, y, neck), new Vector3(0.5f + grow * 1.6f, y, neck), new Vector3(0, y, tip + grow * 2f), c);
            if (both) Tri(st, new Vector3(-0.5f - grow * 1.6f, y, -neck), new Vector3(0.5f + grow * 1.6f, y, -neck), new Vector3(0, y, -tip - grow * 2f), c);
        }
        Shape(0.05f, 0f, new Color(0.04f, 0.06f, 0.10f, 0.85f));
        Shape(0f, 0.012f, new Color(1f, 1f, 1f, 0.95f));
        return st.Commit();
    }

    /// <summary>
    /// Corner stairs' arrow, in the piece's frame: up the first flight, round the platform, up the second toward
    /// <paramref name="side"/> (+X: left), each leg following its surface.
    /// </summary>
    private static ArrayMesh BuildTurnArrow(int side)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        void Shape(float grow, float lift, Color c)
        {
            float w = 0.16f + grow, low = lift, mid = H / 2 + lift;
            float tail = -0.95f - grow, x1 = side * S / 2, x2 = side * (S + 0.4f), tip = side * (S + 1.05f + grow * 2f);
            float y2 = mid + (Mathf.Abs(x2) - S / 2) / 2, yTip = mid + (Mathf.Abs(tip) - S / 2) / 2;
            // the first flight (z -S/2..S/2 climbs), then flat to the corner
            Ramp(new(-w, low + (tail + S / 2) / 2, tail), new(w, low + (tail + S / 2) / 2, tail), new(w, low, -S / 2), new(-w, low, -S / 2));
            Ramp(new(-w, low, -S / 2), new(w, low, -S / 2), new(w, mid, S / 2), new(-w, mid, S / 2));
            Quad(st, -w, w, S / 2, S - w, mid, c);
            // the corner and the platform's half, then up the second flight
            Quad(st, -side * w, x1, S - w, S + w, mid, c);
            Ramp(new(x1, mid, S - w), new(x2, y2, S - w), new(x2, y2, S + w), new(x1, mid, S + w));
            Tri(st, new Vector3(x2, y2, S - 0.5f - grow * 1.6f), new Vector3(x2, y2, S + 0.5f + grow * 1.6f), new Vector3(tip, yTip, S), c);

            void Ramp(Vector3 a, Vector3 b, Vector3 d, Vector3 e) { Tri(st, a, b, d, c); Tri(st, a, d, e, c); }
        }
        Shape(0.05f, 0.12f, new Color(0.04f, 0.06f, 0.10f, 0.85f));
        Shape(0f, 0.135f, new Color(1f, 1f, 1f, 0.95f));
        return st.Commit();
    }

    private static void Quad(SurfaceTool st, float x0, float x1, float z0, float z1, float y, Color c)
    {
        Tri(st, new Vector3(x0, y, z0), new Vector3(x1, y, z0), new Vector3(x1, y, z1), c);
        Tri(st, new Vector3(x0, y, z0), new Vector3(x1, y, z1), new Vector3(x0, y, z1), c);
    }

    private static void Tri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c, Color col)
    {
        st.SetColor(col); st.AddVertex(a);
        st.SetColor(col); st.AddVertex(b);
        st.SetColor(col); st.AddVertex(c);
    }
}

internal static class GhostMaterialExt
{
    private static readonly StringName NColour = "colour", NCross = "cross_mode";

    public static ShaderMaterial With(this ShaderMaterial m, Color c, float cross)
    {
        m.SetShaderParameter(NColour, c);
        m.SetShaderParameter(NCross, cross);
        return m;
    }
}
