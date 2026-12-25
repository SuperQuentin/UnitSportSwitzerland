using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The lit lenses of a tile's traffic lights (#350): one <see cref="MultiMeshInstance3D"/> per
/// lens shape (round, left and right arrows, pedestrian squares), every lens an instance whose
/// colour is its lamp, on or off. A junction's lenses are recoloured only when one of its groups
/// changes aspect (<see cref="SignalPlan.UntilChange"/>), and on each half second while one of its
/// flashers blinks; between changes a frame costs one comparison per junction. The aspect is a
/// function of simulated time (<c>ClockSync.SimNow</c>, so <c>/speed</c> slows the lights with the cars, #867),
/// which every peer agrees on, so every peer shows the same lights and nothing is replicated. A child of the tile's <see cref="ChunkNode"/>, in its tile-local frame.
/// </summary>
public partial class SignalLamps : Node3D
{
    private static readonly Color RedOn = new(1.0f, 0.10f, 0.05f), RedOff = new(0.16f, 0.03f, 0.02f);
    private static readonly Color AmberOn = new(1.0f, 0.60f, 0.04f), AmberOff = new(0.16f, 0.10f, 0.02f);
    private static readonly Color GreenOn = new(0.15f, 1.0f, 0.55f), GreenOff = new(0.02f, 0.13f, 0.08f);
    // OTM Book 12 s. 2 p. 21: the hand and numerals Portland orange, the walking person lunar white (#2242)
    private static readonly Color HandOn = new(1.0f, 0.42f, 0.04f), HandOff = new(0.13f, 0.07f, 0.03f);
    private static readonly Color WalkerOn = new(0.92f, 0.95f, 1.0f), WalkerOff = new(0.09f, 0.09f, 0.1f);

    /// <summary>Flashing yellow: on for half a second, off for half a second, on the server clock.</summary>
    private const double BlinkHalf = 0.5;

    /// <summary>
    /// What a lens shows (#759): a car lens its shape, a round one the arrow of its moves when it
    /// does not give them all (<see cref="SignalBuilder.ArrowMoves"/>); a pedestrian lens a standing
    /// figure in the red and a walking one in the green and yellow; a bike lens a bicycle. A red or
    /// yellow arrow is the inverse, as in Switzerland: the whole lens lit, the arrow dark in it
    /// (the <c>Mask</c> icons). One mesh, material and MultiMesh each.
    /// </summary>
    private enum Icon : byte
    {
        Round, LeftArrow, RightArrow, Standing, Walking, Bike, Straight, StraightLeft, StraightRight,
        LeftArrowMask, RightArrowMask, StraightMask, StraightLeftMask, StraightRightMask,
        // a tram bar signal's lamps (#1057): the bar across (stop), the dot (stop expected), the bar upright or slanted left or right (go)
        TramStop, TramDot, TramGo, TramLeft, TramRight,
        // Romandy's T head (#1057): its bar across and its bar upright, each flashing before the other comes
        TramTStop, TramTGo,
        // a North American walkers' head (#2242, OTM Book 12 s. 2 p. 21-22): the Portland orange hand, the lunar white walking person,
        // the countdown's orange numerals (s. 5.7 p. 166), drawn by their own shader from the instance's custom data
        Hand, NaWalker, Countdown,
    }
    private const int IconCount = 24;
    /// <summary>The arrows, and how many there are before their masks.</summary>
    private static readonly Icon[] Arrows = [Icon.LeftArrow, Icon.RightArrow, Icon.Straight, Icon.StraightLeft, Icon.StraightRight];

    private static Icon IconOf(SignalBuilder.Lens lens, SignalPlan plan)
    {
        if (lens.Shape == SignalBuilder.Shape.Square && plan.FarSide)
            return lens.Role switch { SignalBuilder.Role.Red => Icon.Hand, SignalBuilder.Role.Countdown => Icon.Countdown, _ => Icon.NaWalker };
        var icon = SymbolOf(lens, plan);
        int arrow = Array.IndexOf(Arrows, icon);
        // (a North American arrow is lit on black in every colour, #2242: no lit disc round a dark arrow)
        return arrow >= 0 && !plan.FarSide && lens.Role is SignalBuilder.Role.Red or SignalBuilder.Role.Amber ? (Icon)((int)Icon.LeftArrowMask + arrow) : icon;
    }

    private static Icon SymbolOf(SignalBuilder.Lens lens, SignalPlan plan) => lens.Shape switch
    {
        SignalBuilder.Shape.LeftArrow => Icon.LeftArrow,
        SignalBuilder.Shape.RightArrow => Icon.RightArrow,
        SignalBuilder.Shape.Square => lens.Role == SignalBuilder.Role.Red ? Icon.Standing : Icon.Walking,
        SignalBuilder.Shape.Bike => Icon.Bike,
        SignalBuilder.Shape.TramT => lens.Role == SignalBuilder.Role.Red ? Icon.TramTStop : Icon.TramTGo,
        SignalBuilder.Shape.Tram => lens.Role switch
        {
            SignalBuilder.Role.Red => Icon.TramStop,
            SignalBuilder.Role.Amber => Icon.TramDot,
            // the bar the way its trams go: upright straight on (or several ways), slanted for a turn alone
            _ => plan.Groups[lens.Group].Moves switch { SignalMoves.Left => Icon.TramLeft, SignalMoves.Right => Icon.TramRight, _ => Icon.TramGo },
        },
        _ when lens.Role == SignalBuilder.Role.Flash => Icon.Round,
        _ => (lens.Arrow ?? SignalBuilder.ArrowMoves(plan, lens.Group)) switch
        {
            SignalMoves.Through => Icon.Straight,
            SignalMoves.Through | SignalMoves.Left => Icon.StraightLeft,
            SignalMoves.Through | SignalMoves.Right => Icon.StraightRight,
            SignalMoves.Left => Icon.LeftArrow,
            SignalMoves.Right => Icon.RightArrow,
            _ => Icon.Round,
        },
    };

    private static Shader? _shader;
    private static readonly Material?[] Materials = new Material?[IconCount];
    private static readonly Mesh?[] Meshes = new Mesh?[IconCount];

    /// <summary>
    /// Lenses stay lit (unshaded) and show their colour whatever the light (#759):
    /// <list type="bullet">
    /// <item>The road mesh the heads are part of is pulled toward the eye by a fraction of its
    /// distance (<c>shaders/body/road.gdshaderinc</c>: <c>road_depth_bias</c>, <c>far_lift_*</c>),
    /// which put a head's housing in front of its lenses, 6 mm ahead of it, past about 15 m. A
    /// lens is pulled the same way and a hair more.</item>
    /// <item>A 90 mm lens covers less than a pixel past about 150 m, so a lit lens of a car head
    /// never covers less than <c>min_pixels</c> of radius: it grows with distance, the glare of a
    /// lamp seen from afar, and is pulled a hair further to draw over the dark lenses beside it.
    /// The glare fades between 500 m and 1 km, or a straight road with lights every kilometre
    /// stacks them into one row of dots on the horizon. Pedestrian and bike lenses keep their
    /// size: grown, a junction's crossings smeared into a band of colour.</item>
    /// <item>A lens seen from behind is not drawn: the pull would show it through its head.</item>
    /// </list>
    /// </summary>
    private static Material Material(Icon icon)
    {
        if (Materials[(int)icon] is { } done) return done;
        if (icon == Icon.Countdown) return Materials[(int)icon] = CountdownMaterial();
        _shader ??= new Shader { Code = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
#include ""res://shaders/common/curvature.gdshaderinc""
uniform float lens_radius;
uniform float min_pixels;   // the smallest radius a lit lens is drawn at; 0 keeps it at its size
// shaders/body/road.gdshaderinc's defaults: the pull of the road mesh the heads belong to
const float ROAD_DEPTH_BIAS = 0.0004, FAR_LIFT_START = 800.0, FAR_LIFT_RATE = 0.001, FAR_LIFT_MAX = 2.0;
const float LENS_BIAS = 0.0002;   // a lens's own pull past its head's, twice that for a lit lens
const float GLARE_FADE_START = 500.0, GLARE_FADE_END = 1000.0;
void vertex() {
    vec3 centre = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
    vec3 front = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 1.0, 0.0)).xyz;
    float facing = step(0.0, dot(front, -centre));
    // a masked arrow's dark vertices carry their dimming in alpha: divided out, every vertex of
    // a lens agrees on whether it is lit
    float lit = step(0.5, max(COLOR.r, max(COLOR.g, COLOR.b)) / max(COLOR.a, 0.001));
    // the world size of a pixel at the lens's depth (the projection flips y: its sign is not ours)
    float depth = max(-centre.z, 0.0);
    float pixel = 2.0 * depth / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
    float glare = min_pixels * (1.0 - smoothstep(GLARE_FADE_START, GLARE_FADE_END, depth));
    float grow = facing * mix(1.0, max(1.0, glare * pixel / lens_radius), lit);
    // on the curved Earth as the head is (#187), then pulled toward the eye like it
    vec4 view = CURVED(MODELVIEW_MATRIX * vec4(VERTEX.xy * grow, VERTEX.z, 1.0), MODEL_MATRIX[3].xyz);
    float dist = length(view.xyz);
    float lift = clamp((dist - FAR_LIFT_START) * FAR_LIFT_RATE, 0.0, FAR_LIFT_MAX);
    view.xyz *= 1.0 - lift / max(dist, 1.0) - ROAD_DEPTH_BIAS - LENS_BIAS * (1.0 + lit);
    POSITION = PROJECTION_MATRIX * view;
}
void fragment() {
    ALBEDO = COLOR.rgb;
}" };
        var m = new ShaderMaterial { Shader = _shader };
        float r = SignalBuilder.LensRadius;
        m.SetShaderParameter("lens_radius", icon == Icon.Bike ? r * 0.5f : r);
        m.SetShaderParameter("min_pixels", Blooms(icon) ? 1.5f : 0f);
        return Materials[(int)icon] = m;
    }

    private static Material? _haloMaterial;
    private static Mesh? _haloMesh;

    /// <summary>
    /// The bloom round a lit car lens (#759): a quad facing the camera at the lens, added onto
    /// what is behind it, bright in the middle and fading to nothing at its edge. It is never
    /// smaller than a few pixels and larger at night (<c>world_night</c>, set by World/DayNight),
    /// when it also reaches further. A head shines along its axis: seen from the side its bloom
    /// fades out, so the heads of the cross street do not glow down the road you are on. The pull
    /// toward the eye is the lit lens's, so the bloom hides behind what hides the lens.
    /// </summary>
    private static Material HaloMaterial() => _haloMaterial ??= new ShaderMaterial { Shader = new Shader { Code = @"
shader_type spatial;
render_mode unshaded, blend_add, depth_draw_never, cull_disabled, fog_disabled;
#include ""res://shaders/common/curvature.gdshaderinc""
global uniform float world_night;
// shaders/body/road.gdshaderinc's defaults, and the lens shader's pull of a lit lens
const float ROAD_DEPTH_BIAS = 0.0004, FAR_LIFT_START = 800.0, FAR_LIFT_RATE = 0.001, FAR_LIFT_MAX = 2.0;
const float LIT_BIAS = 0.0004;
const vec2 RADIUS_M = vec2(0.2, 0.32);        // day, night: the bloom's radius up close
const vec2 RADIUS_PX = vec2(2.5, 4.0);        // and the smallest it is drawn, in pixels
const vec2 STRENGTH = vec2(0.18, 0.45);
const vec2 FADE_START = vec2(500.0, 800.0), FADE_END = vec2(1000.0, 1500.0);
varying vec2 corner;
varying float strength;
void vertex() {
    vec3 centre = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
    vec3 front = normalize((MODELVIEW_MATRIX * vec4(0.0, 0.0, 1.0, 0.0)).xyz);
    float night = clamp(world_night, 0.0, 1.0);
    float lit = step(0.5, max(COLOR.r, max(COLOR.g, COLOR.b)));
    float beam = smoothstep(0.3, 0.85, dot(front, normalize(-centre)));
    float depth = max(-centre.z, 0.0);
    float fade = 1.0 - smoothstep(mix(FADE_START.x, FADE_START.y, night), mix(FADE_END.x, FADE_END.y, night), depth);
    float pixel = 2.0 * depth / (abs(PROJECTION_MATRIX[1][1]) * VIEWPORT_SIZE.y);
    float radius = max(mix(RADIUS_M.x, RADIUS_M.y, night), mix(RADIUS_PX.x, RADIUS_PX.y, night) * pixel);
    strength = lit * beam * fade * mix(STRENGTH.x, STRENGTH.y, night);
    corner = VERTEX.xy;
    vec4 view = CURVED(vec4(centre + vec3(VERTEX.xy * radius * step(0.001, strength), 0.0), 1.0), MODEL_MATRIX[3].xyz);
    float dist = length(view.xyz);
    float lift = clamp((dist - FAR_LIFT_START) * FAR_LIFT_RATE, 0.0, FAR_LIFT_MAX);
    view.xyz *= 1.0 - lift / max(dist, 1.0) - ROAD_DEPTH_BIAS - LIT_BIAS;
    POSITION = PROJECTION_MATRIX * view;
}
void fragment() {
    float d = clamp(1.0 - length(corner), 0.0, 1.0);
    ALBEDO = COLOR.rgb * strength * d * d;
}" } };

    /// <summary>The bloom's quad, corners at ±1 (main thread).</summary>
    private static Mesh HaloMesh()
    {
        if (_haloMesh != null) return _haloMesh;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[] { new(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0) };
        arrays[(int)Mesh.ArrayType.Normal] = new Vector3[] { Vector3.Back, Vector3.Back, Vector3.Back, Vector3.Back };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return _haloMesh = mesh;
    }

    /// <summary>A car head's lens blooms and grows with distance; a pedestrian or bike lens does not, nor Romandy's dotted tram T (#1105).</summary>
    private static bool Blooms(Icon icon) => icon is not (Icon.Standing or Icon.Walking or Icon.Bike or Icon.TramTStop or Icon.TramTGo
        or Icon.Hand or Icon.NaWalker or Icon.Countdown);

    /// <summary>
    /// The countdown's numerals (#2242, OTM Book 12 s. 5.7 p. 166): a quad whose two seven-segment digits the fragment shader draws
    /// from the instance's custom data (<c>x</c>: the seconds shown, below 0 none), lit in the instance's colour; what is not a
    /// segment is not drawn, so the head's dark digit plates show through. A count changes the instance's data, never a mesh.
    /// The pull toward the eye is a lens's (<see cref="Material"/>).
    /// </summary>
    private static Material CountdownMaterial() => new ShaderMaterial { Shader = new Shader { Code = @"
shader_type spatial;
render_mode unshaded, cull_disabled;
#include ""res://shaders/common/curvature.gdshaderinc""
const float ROAD_DEPTH_BIAS = 0.0004, FAR_LIFT_START = 800.0, FAR_LIFT_RATE = 0.001, FAR_LIFT_MAX = 2.0;
const float LENS_BIAS = 0.0004;
varying flat float shown;
void vertex() {
    shown = INSTANCE_CUSTOM.x;
    vec3 centre = (MODELVIEW_MATRIX * vec4(0.0, 0.0, 0.0, 1.0)).xyz;
    vec4 view = CURVED(MODELVIEW_MATRIX * vec4(VERTEX, 1.0), MODEL_MATRIX[3].xyz);
    float dist = length(view.xyz);
    float lift = clamp((dist - FAR_LIFT_START) * FAR_LIFT_RATE, 0.0, FAR_LIFT_MAX);
    view.xyz *= 1.0 - lift / max(dist, 1.0) - ROAD_DEPTH_BIAS - LENS_BIAS;
    POSITION = PROJECTION_MATRIX * view;
}
// a segment from a to b, w thick: 1 inside
float seg(vec2 p, vec2 a, vec2 b, float w) {
    vec2 ab = b - a;
    float t = clamp(dot(p - a, ab) / dot(ab, ab), 0.0, 1.0);
    return step(length(p - a - ab * t), w);
}
// digit d's segments at p in its cell (0..1 both ways, y up): a top, b top right, c bottom right, d bottom, e bottom left, f top left, g middle
float digit(vec2 p, int d) {
    int bits = d == 0 ? 63 : d == 1 ? 6 : d == 2 ? 91 : d == 3 ? 79 : d == 4 ? 102 : d == 5 ? 109 : d == 6 ? 125 : d == 7 ? 7 : d == 8 ? 127 : 111;
    float w = 0.09, l = 0.2, r = 0.8, b = 0.1, m = 0.5, t = 0.9;
    float on = 0.0;
    if ((bits & 1) != 0) on = max(on, seg(p, vec2(l, t), vec2(r, t), w));
    if ((bits & 2) != 0) on = max(on, seg(p, vec2(r, t), vec2(r, m), w));
    if ((bits & 4) != 0) on = max(on, seg(p, vec2(r, m), vec2(r, b), w));
    if ((bits & 8) != 0) on = max(on, seg(p, vec2(l, b), vec2(r, b), w));
    if ((bits & 16) != 0) on = max(on, seg(p, vec2(l, m), vec2(l, b), w));
    if ((bits & 32) != 0) on = max(on, seg(p, vec2(l, t), vec2(l, m), w));
    if ((bits & 64) != 0) on = max(on, seg(p, vec2(l, m), vec2(r, m), w));
    return on;
}
void fragment() {
    int n = int(round(shown));
    if (n < 0) discard;
    n = min(n, 99);
    vec2 uv = vec2(UV.x, 1.0 - UV.y);
    float on = uv.x >= 0.5 ? digit(vec2(uv.x * 2.0 - 1.0, uv.y), n % 10) : (n >= 10 ? digit(vec2(uv.x * 2.0, uv.y), n / 10) : 0.0);
    if (on < 0.5) discard;
    ALBEDO = COLOR.rgb;
}" } };

    /// <summary>The countdown's quad (<see cref="SignalBuilder.NaCountdownHalfWidth"/> by <see cref="SignalBuilder.NaCountdownHalfHeight"/>, facing +Z, UV 0..1 left to right and top to bottom).</summary>
    private static Mesh CountdownMesh()
    {
        float w = SignalBuilder.NaCountdownHalfWidth, h = SignalBuilder.NaCountdownHalfHeight;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = new Vector3[] { new(-w, -h, 0), new(w, -h, 0), new(w, h, 0), new(-w, h, 0) };
        arrays[(int)Mesh.ArrayType.Normal] = new Vector3[] { Vector3.Back, Vector3.Back, Vector3.Back, Vector3.Back };
        arrays[(int)Mesh.ArrayType.TexUV] = new Vector2[] { new(0, 1), new(1, 1), new(1, 0), new(0, 0) };
        arrays[(int)Mesh.ArrayType.Index] = new[] { 0, 1, 2, 0, 2, 3 };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private SignalPlan[] _plans = [];
    private SignalBuilder.Lens[] _lenses = [];
    /// <summary>Per lens, its index in its shape's MultiMesh.</summary>
    private int[] _slot = [];
    /// <summary>Per junction, its lenses (start, count) in <see cref="_lenses"/>, sorted by junction.</summary>
    private (int Start, int Count)[] _byJunction = [];
    private double[] _next = [];
    private readonly MultiMesh?[] _multi = new MultiMesh?[IconCount];
    /// <summary>Per lens, its <see cref="Icon"/>.</summary>
    private Icon[] _icon = [];
    /// <summary>Per lens, its index in <see cref="_halos"/>, or -1 for a lens that does not bloom.</summary>
    private int[] _haloSlot = [];
    private MultiMesh? _halos;

    /// <summary>
    /// The time source: simulated seconds, not environment ones (#867). A cycle is tens of seconds, a
    /// gameplay beat, and env time runs 60x real at the default day. A probe may pin it.
    /// </summary>
    public static Func<double> Clock { get; set; } = () => Net.ClockSync.SimNow;

    /// <summary>
    /// How fast the plans run against <see cref="Clock"/> (the model viewer's <c>--modelscycle</c>, #1105: a whole cycle in a short
    /// clip); the blinking keeps its own pace.
    /// </summary>
    public double PlanSpeed { get; set; } = 1;

    /// <summary>Added to the plans' time after <see cref="PlanSpeed"/> (the viewer's <c>--modelscyclefrom</c>: a clip from a chosen moment).</summary>
    public double PlanShift { get; set; }

    /// <summary>The longest cycle of the lamps' plans (s).</summary>
    public float LongestCycle => _plans.Length == 0 ? 0f : _plans.Max(p => p.Cycle);

    /// <summary>
    /// For a film shot that pins the lights (#2294): the vehicle lens nearest <paramref name="near"/> across the ground that faces
    /// <paramref name="viewer"/>, how far it is from it (<paramref name="off"/>, m) and the plan time its group goes from amber
    /// to red (<paramref name="planT"/>); false when no such lens is within <paramref name="reach"/> m or its group never turns red.
    /// </summary>
    public bool RedTurnNear(Vector3 near, Vector3 viewer, float reach, out double planT, out float off)
    {
        planT = 0;
        off = float.MaxValue;
        int best = -1;
        var xf = GlobalTransform;
        for (int i = 0; i < _lenses.Length; i++)
        {
            var lens = _lenses[i];
            if (lens.Role is not (SignalBuilder.Role.Red or SignalBuilder.Role.Amber or SignalBuilder.Role.Green)) continue;
            var at = xf * lens.Transform.Origin;
            var face = xf.Basis * lens.Transform.Basis.Z;   // +Z toward the viewer
            var to = viewer - at;
            face.Y = 0;
            to.Y = 0;
            if (face.LengthSquared() < 1e-6f || to.LengthSquared() < 1e-6f || face.Normalized().Dot(to.Normalized()) < 0.5f) continue;
            float d = new Vector2(at.X - near.X, at.Z - near.Z).Length();
            if (d < off)
            {
                off = d;
                best = i;
            }
        }
        if (best < 0 || off > reach) return false;
        var plan = _plans[_lenses[best].Junction];
        int group = _lenses[best].Group;
        if (plan.Cycle <= 0) return false;
        const double Step = 0.05;
        for (double t = Step; t <= plan.Cycle + Step; t += Step)
            if (plan.State(group, t - Step) == SignalAspect.Amber && plan.State(group, t) == SignalAspect.Red)
            {
                planT = t;
                return true;
            }
        return false;
    }

    /// <summary>Recolours every lens on the next frame: the clock was moved (#2294, a film shot pinning the lights).</summary>
    public void Resync() => Array.Fill(_next, double.NegativeInfinity);

    public static SignalLamps Create(SignalBuilder.Lamps lamps)
    {
        var node = new SignalLamps { Name = "SignalLamps" };
        node.Fill(lamps);
        node.FillBeacons(lamps);
        return node;
    }

    // ---- a crossover's flashers (#2242) ---------------------------------------------------------

    /// <summary>The crossovers' flashers: one MultiMesh, per lamp its crossing and which of its pair it is.</summary>
    private MultiMesh? _beacons;
    private SignalBuilder.Beacon[] _beaconLamps = [];
    private (Vector3 Centre, float Reach, float Flash)[] _crossings = [];
    /// <summary>Per crossing, the clock time its flashers stop (a walker at its kerb started them).</summary>
    private double[] _flashUntil = [];
    private double _nextBeacon, _nextSense;

    /// <summary>How often a crossing looks for a walker at its kerb, s (a push button's press, O.Reg. 402/15 s. 4(9)).</summary>
    private const double SenseEvery = 0.25;

    /// <summary>Forces every crossover's flashers on until a clock time (the model viewer and shots).</summary>
    public void FlashCrossovers(double until) => Array.Fill(_flashUntil, until);

    private void FillBeacons(SignalBuilder.Lamps lamps)
    {
        if (lamps.Beacons.Count == 0) return;
        _beaconLamps = lamps.Beacons.ToArray();
        _crossings = lamps.Crossings.ToArray();
        _flashUntil = new double[_crossings.Length];
        Array.Fill(_flashUntil, double.NegativeInfinity);
        _beacons = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = LensMesh(Icon.Round),
            InstanceCount = _beaconLamps.Length,
        };
        AddChild(new MultiMeshInstance3D
        {
            Name = "Beacons", Multimesh = _beacons, MaterialOverride = Material(Icon.Round),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        for (int i = 0; i < _beaconLamps.Length; i++)
        {
            // a 300 mm overhead beacon, a bar's 180 mm lamp (the lens mesh is 180 mm)
            float scale = _beaconLamps[i].Round ? OtmSigns.OverheadLamp / (2 * SignalBuilder.LensRadius) : 1f;
            var t = _beaconLamps[i].Transform;
            _beacons.SetInstanceTransform(i, new Transform3D(t.Basis.Scaled(new Vector3(scale, scale, 1)), t.Origin));
            _beacons.SetInstanceColor(i, AmberOff);
        }
        // shots and films of a crossover (#2242): its flashers on with no one at its kerb
        if (Core.CmdArgs.Has("--flash-crossovers")) FlashCrossovers(double.PositiveInfinity);
    }

    /// <summary>Looks for walkers at the crossings now and then, and sets the flashers' halves at each blink.</summary>
    private void ProcessBeacons(double now)
    {
        if (_beacons is null) return;
        if (now >= _nextSense)
        {
            _nextSense = now + SenseEvery;
            foreach (var node in GetTree().GetNodesInGroup(Player.FootPlayer.Group))
            {
                if (node is not Node3D walker) continue;
                var at = ToLocal(walker.GlobalPosition);
                for (int c = 0; c < _crossings.Length; c++)
                {
                    var (centre, reach, flash) = _crossings[c];
                    if (new Vector2(at.X - centre.X, at.Z - centre.Z).Length() <= reach && Math.Abs(at.Y - centre.Y) < 4f
                        && _flashUntil[c] < now + flash - 1)
                        _flashUntil[c] = now + flash;
                }
            }
        }
        if (now < _nextBeacon) return;
        long half = (long)Math.Floor(now / BlinkHalf);
        _nextBeacon = (half + 1) * BlinkHalf + 0.005;
        for (int i = 0; i < _beaconLamps.Length; i++)
        {
            var b = _beaconLamps[i];
            bool on = now < _flashUntil[b.Crossing] && (half + b.Phase) % 2 == 0;   // the pair alternates
            _beacons.SetInstanceColor(i, on ? AmberOn : AmberOff);
        }
    }

    private void Fill(SignalBuilder.Lamps lamps)
    {
        _plans = lamps.Plans.ToArray();
        _lenses = lamps.Lenses.OrderBy(l => l.Junction).ToArray();
        _slot = new int[_lenses.Length];
        _icon = new Icon[_lenses.Length];
        var counts = new int[IconCount];
        for (int i = 0; i < _lenses.Length; i++) _slot[i] = counts[(int)(_icon[i] = IconOf(_lenses[i], _plans[_lenses[i].Junction]))]++;
        for (int s = 0; s < IconCount; s++)
        {
            if (counts[s] == 0) continue;
            var multi = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                UseCustomData = s == (int)Icon.Countdown,
                Mesh = LensMesh((Icon)s),
                InstanceCount = counts[s],
            };
            _multi[s] = multi;
            AddChild(new MultiMeshInstance3D
            {
                Multimesh = multi, MaterialOverride = Material((Icon)s),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        for (int i = 0; i < _lenses.Length; i++)
            _multi[(int)_icon[i]]!.SetInstanceTransform(_slot[i], _lenses[i].Transform);

        _haloSlot = new int[_lenses.Length];
        int halos = 0;
        for (int i = 0; i < _lenses.Length; i++) _haloSlot[i] = Blooms(_icon[i]) ? halos++ : -1;
        if (halos > 0)
        {
            _halos = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                Mesh = HaloMesh(),
                InstanceCount = halos,
            };
            AddChild(new MultiMeshInstance3D
            {
                Name = "Halos", Multimesh = _halos, MaterialOverride = HaloMaterial(),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            for (int i = 0; i < _lenses.Length; i++)
                if (_haloSlot[i] >= 0) _halos.SetInstanceTransform(_haloSlot[i], _lenses[i].Transform);
        }

        _byJunction = new (int, int)[_plans.Length];
        for (int i = 0; i < _lenses.Length; i++)
        {
            int j = _lenses[i].Junction;
            if (_byJunction[j].Count == 0) _byJunction[j].Start = i;
            _byJunction[j].Count++;
        }
        _next = new double[_plans.Length];
        Array.Fill(_next, double.NegativeInfinity);
    }

    public override void _Process(double delta)
    {
        double now = Clock();
        for (int j = 0; j < _plans.Length; j++)
            if (now >= _next[j]) _next[j] = Recolour(j, now);
        ProcessBeacons(now);
    }

    /// <summary>Sets a junction's lenses for <paramref name="now"/>; returns when they next change.</summary>
    private double Recolour(int j, double now)
    {
        var plan = _plans[j];
        var (start, count) = _byJunction[j];
        bool blinkOn = (long)Math.Floor(now / BlinkHalf) % 2 == 0, blinking = false;
        double t = now * PlanSpeed + PlanShift;
        double until = double.PositiveInfinity;
        for (int i = start; i < start + count; i++)
        {
            var lens = _lenses[i];
            var aspect = plan.State(lens.Group, t);
            if (aspect == SignalAspect.FlashingAmber) blinking = true;
            if (_icon[i] >= Icon.Hand)
            {
                // a North American walkers' head (#2242): the hand steady on red, flashing through the clearance with the countdown
                // of its seconds beside it, the walking person on the walk
                if (aspect == SignalAspect.FlashingDontWalk) blinking = true;
                var mm = _multi[(int)_icon[i]]!;
                if (_icon[i] == Icon.Countdown)
                {
                    double left = aspect == SignalAspect.FlashingDontWalk ? plan.UntilChange(lens.Group, t) / PlanSpeed : -1;
                    mm.SetInstanceColor(_slot[i], HandOn);
                    mm.SetInstanceCustomData(_slot[i], new Color(left < 0 ? -1f : (float)Math.Ceiling(left - 1e-3), 0, 0, 0));
                    // the next whole second, never later than the blink
                    if (left >= 0) until = Math.Min(until, left - Math.Floor(left - 1e-3));
                }
                else
                    mm.SetInstanceColor(_slot[i], _icon[i] == Icon.Hand
                        ? aspect == SignalAspect.Red || aspect == SignalAspect.FlashingDontWalk && blinkOn ? HandOn : HandOff
                        : aspect == SignalAspect.Green ? WalkerOn : WalkerOff);
                until = Math.Min(until, plan.UntilChange(lens.Group, t) / PlanSpeed);
                continue;
            }
            var colour = _icon[i] >= Icon.TramTStop ? TramTColour(lens.Role, aspect, blinkOn)
                : _icon[i] >= Icon.TramStop ? TramColour(lens.Role, aspect) : Colour(lens.Role, aspect, blinkOn);
            if (_icon[i] >= Icon.TramTStop && aspect is SignalAspect.Amber or SignalAspect.RedAmber) blinking = true;
            // a yellow lens that also flashes with a flasher (#971: a bike head's during its green)
            if (lens.Flash >= 0 && plan.State(lens.Flash, t) == SignalAspect.FlashingAmber)
            {
                blinking = true;
                if (blinkOn) colour = AmberOn;
                until = Math.Min(until, plan.UntilChange(lens.Flash, t) / PlanSpeed);
            }
            // a permissive turn's flashing yellow (#1109): a ball head's own yellow lens, the lamp left of a combined arrow head, an
            // uncombined arrow's yellow in place of its green (the user: "it takes the place of the green arrow"); a head whose turn
            // gives way all through its green its amber lens in the green's place (#1165)
            if (lens.AmberGreen) colour = AmberOff;
            if (lens.Blink is { } blink)
            {
                if (plan.State(blink, t) == SignalAspect.FlashingAmber)
                {
                    blinking = true;
                    // (an amber lens in the green's place, #1165: flashing for the green it replaces)
                    if (lens.AmberGreen) colour = blinkOn ? AmberOn : AmberOff;
                    else if (lens.Role == SignalBuilder.Role.Green) colour = GreenOff;
                    else if (blinkOn) colour = AmberOn;
                }
                until = Math.Min(until, plan.UntilChange(blink, t) / PlanSpeed);
            }
            _multi[(int)_icon[i]]!.SetInstanceColor(_slot[i], colour);
            if (_haloSlot[i] >= 0) _halos!.SetInstanceColor(_haloSlot[i], colour);   // dark lenses do not bloom
            until = Math.Min(until, plan.UntilChange(lens.Group, t) / PlanSpeed);
        }
        if (blinking) until = Math.Min(until, BlinkHalf - (now % BlinkHalf));
        // a hair past the change, never a busy loop on a rounding edge
        return now + Math.Max(0.02, until + 0.005);
    }

    private static Color Colour(SignalBuilder.Role role, SignalAspect aspect, bool blinkOn) => role switch
    {
        // a two-lens pedestrian head has no yellow lens: its plan has no yellow either (#349)
        SignalBuilder.Role.Red => aspect is SignalAspect.Red or SignalAspect.RedAmber ? RedOn : RedOff,
        SignalBuilder.Role.Amber => aspect is SignalAspect.Amber or SignalAspect.RedAmber ? AmberOn : AmberOff,
        SignalBuilder.Role.Green => aspect == SignalAspect.Green ? GreenOn : GreenOff,
        _ => aspect == SignalAspect.FlashingAmber && blinkOn ? AmberOn : AmberOff,
    };

    /// <summary>A tram lamp's white (#1057): lit, or dark on the black housing.</summary>
    private static readonly Color TramOn = new(1.0f, 0.97f, 0.88f), TramOff = new(0.09f, 0.09f, 0.09f);

    /// <summary>
    /// A tram bar signal's lamp (#1057): the bar across on red and red-and-amber (stop), the dot on amber (stop expected: stop if
    /// it can), the go bar on green.
    /// </summary>
    private static Color TramColour(SignalBuilder.Role role, SignalAspect aspect) => role switch
    {
        SignalBuilder.Role.Red => aspect is SignalAspect.Red or SignalAspect.RedAmber ? TramOn : TramOff,
        SignalBuilder.Role.Amber => aspect == SignalAspect.Amber ? TramOn : TramOff,
        _ => aspect == SignalAspect.Green ? TramOn : TramOff,
    };

    /// <summary>Romandy's dark LEDs (#1105): a shade off the dark lens, the unlit stroke faintly seen (the photos).</summary>
    private static readonly Color TramTOff = new(0.055f, 0.055f, 0.06f);

    /// <summary>
    /// Romandy's tram head (#1057, the user; #1105 its dotted T): the stroke across lit for red, flashing before green (the
    /// red-amber); the stroke upright lit for green, flashing before red (the amber).
    /// </summary>
    private static Color TramTColour(SignalBuilder.Role role, SignalAspect aspect, bool blinkOn) => role == SignalBuilder.Role.Red
        ? aspect == SignalAspect.Red || aspect == SignalAspect.RedAmber && blinkOn ? TramOn : TramTOff
        : aspect == SignalAspect.Green || aspect == SignalAspect.Amber && blinkOn ? TramOn : TramTOff;

    /// <summary>A flat lens facing +Z, built once per icon (main thread). Figures in lens radii.</summary>
    private static Mesh LensMesh(Icon key)
    {
        if (Meshes[(int)key] is { } done) return done;
        if (key == Icon.Countdown) return Meshes[(int)key] = CountdownMesh();
        var icon = key;   // a mask draws its arrow's symbol: the cache stays under the mask
        float r = SignalBuilder.LensRadius;
        var flat = new Flat(icon == Icon.Bike ? r * 0.5f : r);   // a 100 mm bike lens (#351)
        if (icon is >= Icon.LeftArrowMask and <= Icon.StraightRightMask)
        {
            // the lit disc, and the arrow dark in it, a hair in front
            flat.Disc(Vector2.Zero, 1f, 14);
            flat.Ink();
            icon = Arrows[icon - Icon.LeftArrowMask];
        }
        switch (icon)
        {
            case Icon.LeftArrow: flat.Glyph(SignalMoves.Left); break;
            case Icon.RightArrow: flat.Glyph(SignalMoves.Right); break;
            case Icon.Straight: flat.Glyph(SignalMoves.Through); break;
            case Icon.StraightLeft: flat.Glyph(SignalMoves.Through | SignalMoves.Left); break;
            case Icon.StraightRight: flat.Glyph(SignalMoves.Through | SignalMoves.Right); break;
            case Icon.Standing:
                // the red figure: upright, arms at its sides, feet together
                flat.Disc(new(0f, 0.64f), 0.17f, 10);
                flat.Fan([new(-0.21f, 0.43f), new(0.21f, 0.43f), new(0.17f, -0.14f), new(-0.17f, -0.14f)]);
                flat.Line(new(-0.27f, 0.38f), new(-0.3f, -0.1f), 0.11f);
                flat.Line(new(0.27f, 0.38f), new(0.3f, -0.1f), 0.11f);
                flat.Line(new(-0.09f, -0.12f), new(-0.1f, -0.84f), 0.14f);
                flat.Line(new(0.09f, -0.12f), new(0.1f, -0.84f), 0.14f);
                break;
            case Icon.Hand:
                // the raised hand (OTM Book 12 Fig. 2's "don't walk"): the palm, four fingers up, the thumb out to the left
                flat.Fan([new(-0.36f, -0.55f), new(0.30f, -0.55f), new(0.34f, 0.12f), new(-0.40f, 0.12f)]);
                foreach (var (x, top) in (ReadOnlySpan<(float, float)>)[(-0.30f, 0.62f), (-0.10f, 0.76f), (0.10f, 0.72f), (0.27f, 0.55f)])
                    flat.Line(new(x, 0.05f), new(x, top), 0.15f);
                flat.Line(new(-0.36f, -0.12f), new(-0.66f, 0.22f), 0.16f);
                flat.Fan([new(-0.26f, -0.86f), new(0.22f, -0.86f), new(0.26f, -0.5f), new(-0.32f, -0.5f)]);
                break;
            case Icon.NaWalker:
            case Icon.Walking:
                // the green figure, striding to the right (shared with a flasher's plate, #1109)
                foreach (var polygon in SignalGlyphs.Walker()) flat.Fan(polygon);
                break;
            case Icon.Bike:
                foreach (var polygon in SignalGlyphs.Bike()) flat.Fan(polygon);   // two wheels, the diamond frame, saddle and bars
                break;
            // a tram bar signal's lamps (#1057): white bars and a dot on the black of the housing
            case Icon.TramStop: flat.Bar(Vector2.Right, 1.7f, 0.42f); break;
            case Icon.TramGo: flat.Bar(Vector2.Up, 1.7f, 0.42f); break;
            // Romandy's head (#1105, the user's photos): a solid white T in its lens, the stroke across (stop) above its centre,
            // the stroke upright (go) down its middle from under it
            case Icon.TramTStop: flat.Fan([new(-0.74f, 0.18f), new(0.74f, 0.18f), new(0.74f, 0.4f), new(-0.74f, 0.4f)]); break;
            case Icon.TramTGo: flat.Fan([new(-0.11f, -0.9f), new(0.11f, -0.9f), new(0.11f, 0.13f), new(-0.11f, 0.13f)]); break;
            case Icon.TramLeft: flat.Bar(new Vector2(-1f, 1f).Normalized(), 1.7f, 0.42f); break;
            case Icon.TramRight: flat.Bar(new Vector2(1f, 1f).Normalized(), 1.7f, 0.42f); break;
            case Icon.TramDot: flat.Disc(Vector2.Zero, 0.4f, 12); break;
            default: flat.Disc(Vector2.Zero, 1f, 10); break;
        }
        return Meshes[(int)key] = flat.Mesh();
    }

    /// <summary>Flat triangles in the lens plane, in units of the lens radius.</summary>
    private sealed class Flat(float radius)
    {
        private readonly List<Vector3> _vertices = new();
        private readonly List<Color> _colors = new();
        private readonly List<int> _indices = new();
        private Color _paint = Colors.White;
        private float _z, _scale = 1f;

        /// <summary>
        /// What follows is dark (its dimming in alpha too, for the lens shader), a little smaller
        /// and 2 mm in front: a red or yellow arrow's mask.
        /// </summary>
        public void Ink()
        {
            const float Dark = 0.08f;
            _paint = new Color(Dark, Dark, Dark, Dark);
            _z = 0.002f;
            _scale = 0.82f;
        }

        /// <summary>A convex polygon.</summary>
        public void Fan(Vector2[] ring)
        {
            int start = _vertices.Count;
            foreach (var p in ring)
            {
                _vertices.Add(new Vector3(p.X * radius * _scale, p.Y * radius * _scale, _z));
                _colors.Add(_paint);
            }
            for (int i = 1; i + 1 < ring.Length; i++) _indices.AddRange([start, start + i, start + i + 1]);
        }

        public void Disc(Vector2 centre, float r, int n)
        {
            var ring = new Vector2[n];
            for (int i = 0; i < n; i++) ring[i] = centre + r * new Vector2(Mathf.Cos(Mathf.Tau * i / n), Mathf.Sin(Mathf.Tau * i / n));
            Fan(ring);
        }

        /// <summary>A bar through the centre along <paramref name="dir"/>, <paramref name="length"/> long and <paramref name="width"/> wide, square-ended.</summary>
        public void Bar(Vector2 dir, float length, float width)
        {
            var a = dir * (length * 0.5f);
            var n = dir.Orthogonal() * (width * 0.5f);
            Fan([-a - n, a - n, a + n, -a + n]);
        }

        /// <summary>A stroke with round ends, so strokes that meet join cleanly.</summary>
        public void Line(Vector2 a, Vector2 b, float width)
        {
            var n = (b - a).Normalized().Orthogonal() * (width * 0.5f);
            Fan([a - n, b - n, b + n, a + n]);
            Disc(a, width * 0.5f, 6);
            Disc(b, width * 0.5f, 6);
        }

        public void Ring(Vector2 centre, float r, float width, int n)
        {
            for (int i = 0; i < n; i++)
            {
                var d0 = new Vector2(Mathf.Cos(Mathf.Tau * i / n), Mathf.Sin(Mathf.Tau * i / n));
                var d1 = new Vector2(Mathf.Cos(Mathf.Tau * (i + 1) / n), Mathf.Sin(Mathf.Tau * (i + 1) / n));
                Fan([centre + d0 * (r - width * 0.5f), centre + d0 * (r + width * 0.5f), centre + d1 * (r + width * 0.5f), centre + d1 * (r - width * 0.5f)]);
            }
        }

        /// <summary>The arrow of <paramref name="moves"/> (<see cref="SignalGlyphs"/>).</summary>
        public void Glyph(SignalMoves moves)
        {
            foreach (var polygon in SignalGlyphs.Arrow(moves)) Fan(polygon);
        }

        public Mesh Mesh()
        {
            var normals = new Vector3[_vertices.Count];
            Array.Fill(normals, Vector3.Back);
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Godot.Mesh.ArrayType.Max);
            arrays[(int)Godot.Mesh.ArrayType.Vertex] = _vertices.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Normal] = normals;
            arrays[(int)Godot.Mesh.ArrayType.Color] = _colors.ToArray();
            arrays[(int)Godot.Mesh.ArrayType.Index] = _indices.ToArray();
            var mesh = new ArrayMesh();
            mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
            return mesh;
        }
    }
}
