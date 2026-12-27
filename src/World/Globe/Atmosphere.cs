using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// The air seen from high up (#1430 H4; docs/plans/ellipsoid-handover.md §6): a scattering shell
/// round the globe (<c>shaders/atmosphere.gdshader</c>: the blue limb, the haze over the Earth, the
/// dark sky above) fading in as the camera climbs from <see cref="FromM"/> to <see cref="FullM"/>,
/// while the style's own sky (a procedural gradient, or PS1's flat colour) dims to black under it:
/// above the air there is no sky to draw, only what the shell scatters and the stars, which come out by
/// day there (the <c>world_space</c> global, read by <c>sky_point.gdshader</c>). Client only, with the
/// globe.
/// </summary>
public partial class Atmosphere : Node3D
{
    /// <summary>The shell starts showing, and the sky dimming, above this camera altitude, metres.</summary>
    public const double FromM = 15_000;

    /// <summary>All shell, no sky, above this one.</summary>
    public const double FullM = 40_000;

    /// <summary>The top of the shell above the ground, metres.</summary>
    public const double ThicknessM = 100_000;

    public WorldOrigin? Origin { get; set; }

    /// <summary>The shell quad's culling box half side, metres: past the largest body and its shell, so it is never culled.</summary>
    private const float ShellBoxM = 1e9f;

    private static readonly StringName SkyEnergy = "energy", PlanetCentre = "planet_centre", PlanetR = "planet_r", AtmoR = "atmo_r",
        SunDir = "sun_dir", Intensity = "intensity", WorldSpace = "world_space", SkyFloor = "world_sky_floor", SkyDown = "world_sky_down", TrueSunParam = "world_true_sun",
        BetaR = "beta_r", BetaM = "beta_m", HeightR = "h_r", HeightM = "h_m", GM = "g_m", MExt = "m_ext",
        AbsorbR = "absorb_r", SunPower = "sun_power", MaxMarch = "max_march", Pole = "pole", Squash = "squash";

    /// <summary>
    /// A body flatter than this has its shell an ellipsoid of its own shape (#2036: the giants; Saturn 9.8 %, Jupiter 6.5 %,
    /// Uranus 2.3 %, Neptune 1.7 %). A sphere at the radius under the camera stood 6,000 km proud of Saturn's poles from its
    /// equator, a pale band over them; the Earth (0.34 %), Mars (0.59 %), Venus and Titan keep it.
    /// </summary>
    public const double SquashFlattening = 0.01;

    private Vector3 _pole = new(float.NaN, 0, 0);
    private float _squash = -1;

    /// <summary>The march's cap written last (0: none).</summary>
    private float _maxMarch;

    /// <summary>The body whose air the shell has now (its uniforms written when it changes).</summary>
    private BodyId _airOf = (BodyId)255;

    private MeshInstance3D _shell = null!;
    private ShaderMaterial _material = null!;
    private float _space = -1, _skyEnergy = 1, _radius;
    private Vector3 _centre = new(float.NaN, 0, 0), _sun;
    private Color _bgBase, _bgWritten;
    private Godot.Environment? _env;

    /// <summary>How far into space a camera altitude is: 0 in the air, 1 above it (smooth).</summary>
    public static float SpaceAt(double altitude) =>
        (float)Mathf.SmoothStep(FromM, FullM, altitude);

    public override void _Ready()
    {
        // drawn after the stand-ins of far bodies (#2051): the air is in front of them
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/atmosphere.gdshader"), RenderPriority = Bodies.BodyLook.AirPriority };
        _shell = new MeshInstance3D
        {
            Name = "Shell",
            // a quad the shader lays over the whole screen (atmosphere.gdshader), never culled: the air is marched
            // per pixel from the screen and the depth; a sphere's clamped back faces were clipped round the view (#1528)
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) },
            // a box far larger than any body (#1854): placed at the body's centre, the Earth's own radius left the camera
            // outside it over a giant (Jupiter's centre 71,000 km away), and the shell was culled
            CustomAabb = new Aabb(new Vector3(-ShellBoxM, -ShellBoxM, -ShellBoxM), new Vector3(2 * ShellBoxM, 2 * ShellBoxM, 2 * ShellBoxM)),
            MaterialOverride = _material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            IgnoreOcclusionCulling = true,
            Visible = false,
        };
        AddChild(_shell);
    }

    /// <summary>How far into space the camera is this frame (<see cref="SpaceAt"/>; 0 without a globe): the moon reads it.</summary>
    public static float Space { get; private set; }

    /// <summary>
    /// The anchor's body has no air (#1989: the Moon, Mercury, the airless moons): no shell, so nothing but
    /// <see cref="SunDisc"/> draws the sun, and the sky is black by day.
    /// </summary>
    public static bool Airless { get; private set; }

    /// <summary>The last <c>world_true_sun</c> written, in world axes (zero before the first): <c>--fly --flyterminator</c> reads it.</summary>
    public static Vector3 TrueSunWritten { get; private set; }

    private Vector3 _trueSun = Vector3.Up, _fixedSun = Vector3.Up;
    private EcefPos _sunEcef;
    private bool _realSun, _sunWritten;

    /// <summary>
    /// Toward the real sun, not the scene's light: at night that is the moon. Under the fixed sun of checks and
    /// shots there is no real one: the light it is. The ephemeris is read every frame as an Earth-fixed direction
    /// and turned into <paramref name="axes"/>, the axes the globe's tiles are placed in (#1798). Read twice a
    /// second in world axes, the terminator lagged twice over: it stayed behind each re-anchor while the globe
    /// turned under it (20 km a turn in Space), and the game's day, faster than the wall clock, moved it 13 km a
    /// read. A few trigonometric calls, no allocation; written every frame the game's clock runs.
    /// </summary>
    private Vector3 TrueSun(FrameAxes axes)
    {
        if (DayNight.Instance is { Sky: { } sky })
        {
            // from the Earth's centre: the parallax of a place on it is 4e-5 rad
            var s = Ephemeris.Ecef(Core.SkyBody.Sun, sky.Moment);
            double l = s.Length;
            (_sunEcef, _realSun) = (new EcefPos(s.X / l, s.Y / l, s.Z / l), true);
        }
        else
        {
            _realSun = false;
            if (DayNight.Instance?.Sun is { } light && IsInstanceValid(light)) _fixedSun = light.GlobalBasis.Z.Normalized();
        }
        // another body's own sun (#1853): from that body to the Sun, in its fixed axes. The Earth's direction turned into
        // its axes was near enough from the Moon (0.15°) and tens of degrees off from Mars
        var sunDir = _sunEcef;
        if (_realSun && axes.Body != BodyId.Earth)
        {
            var at = SkyClock.Now;
            sunDir = Frames.Orientation(axes.Body, at).ApplyInverse(Frames.Offset(axes.Body, BodyId.Sun, at)).Normalized().AsEcef;
        }
        var sun = _realSun
            ? new Vector3((float)FrameAxes.Dot(sunDir, axes.X), (float)FrameAxes.Dot(sunDir, axes.Y), (float)FrameAxes.Dot(sunDir, axes.Z))
            : _fixedSun;
        if (_sunWritten && sun == _trueSun) return _trueSun;
        _sunWritten = true;
        RenderingServer.GlobalShaderParameterSet(TrueSunParam, TrueSunWritten = _trueSun = sun);
        return _trueSun;
    }

    public override void _Process(double delta)
    {
        if (Origin == null || GetViewport()?.GetCamera3D() is not { } cam)
        {
            _floorOf = null;
            WriteAnchor(null, 0);
            return;
        }
        var c = cam.GlobalPosition;
        // the anchor body's air (#1853): the Earth's fades in over the style's sky from 15 km; another body with air (Mars)
        // has its sky from the shell at every height (the style's sky is the Earth's), its stars by day above its own
        // band; an airless one (the Moon, #1848) is space whatever the height, with no shell
        var body = CelestialBody.Of(Origin.Body);
        bool home = body.Id == BodyId.Earth;
        var air = body.Air;
        double altitude = Origin.AltitudeOf(c);
        float space = home ? (Globe.Present ? SpaceAt(altitude) : 0) : air == null ? 1f : (float)air.SpaceAt(altitude);
        float shell = home ? space : air != null ? 1f : 0f;
        // the globe's sun at every height the globe draws, in the axes it is placed in this frame (the
        // atmosphere runs after the globe, which places its tiles again at a re-anchor)
        var axes = !home && Origin.Frame.Axes is { } there ? there : Globe.Axes ?? Origin.EcefAxes;
        var sun = TrueSun(axes);
        Space = space;
        Airless = !home && air == null;
        OnSun = body.Id == BodyId.Sun;
        // the body's disc hides the sky behind it (#1989): its centre from the camera, its angular radius; near its ground
        // the eye is dazzled by it by day (StarField), not from far out (#1989 follow-up: thin stars 68,000 km off the Moon)
        // the Earth's too once in space (#2051): its bulk hides the stars wherever its depth rounds to nothing high up
        bool floor = !home || space >= 0.5f;
        _floorOf = floor ? (axes, body.Shape.A) : null;
        if (floor) WriteSkyFloor(axes, body.Shape.A, c);
        else WriteSkyFloor(-1f, Vector3.Down);
        // what stands in for a far body steps aside behind the anchor's bulk (shaders/common/sky_cover.gdshaderinc)
        WriteAnchor(axes, body.Shape.B * AnchorShrink);
        NearGround = home ? 0f : 1f - Mathf.SmoothStep(0.05f, 0.5f, (float)(Math.Max(altitude, 0) / body.Shape.A));
        DimSky(home ? space : 1f);
        // the stars by day up here (sky_point.gdshader)
        if (space != _space) RenderingServer.GlobalShaderParameterSet(WorldSpace, space);
        _shell.Visible = shell > 0;
        if (shell <= 0 || air == null)
        {
            _space = space;
            return;
        }
        if (body.Id != _airOf) WriteAir(body.Id, air);

        // the planet's centre and its radius under the camera, in this world
        var (px, py, pz) = axes.FromEcef(new EcefPos(0, 0, 0));
        var centre = new Vector3((float)px, (float)py, (float)pz);
        _shell.GlobalPosition = centre;
        var eye = axes.ToEcef(c.X, c.Y, c.Z);
        var shape = axes.Shape;
        // a giant's shell is its ellipsoid (the shader stretches its pole to the equator's radius); any other body's a
        // sphere at the radius under the camera
        bool squashed = 1 - shape.B / shape.A > SquashFlattening;
        double r;
        if (squashed) r = shape.A;
        else
        {
            var nadir = shape.ToEcef(shape.ToGeodetic(eye) with { H = 0 });
            r = Math.Sqrt(FrameAxes.Dot(nadir, nadir));
        }
        float squash = squashed ? (float)(shape.A / shape.B) : 1f;
        if (squash != _squash) _material.SetShaderParameter(Squash, _squash = squash);
        if (squashed)
        {
            // the body's axis (its fixed Z) in world axes
            var pole = new Vector3((float)axes.X.Z, (float)axes.Y.Z, (float)axes.Z.Z).Normalized();
            if (!pole.IsEqualApprox(_pole)) _material.SetShaderParameter(Pole, _pole = pole);
        }

        // written on change only (perf-no-per-frame-allocations): the centre moves with a shift, the
        // radius and the sun slowly, the far plane with the altitude
        if (centre != _centre) _material.SetShaderParameter(PlanetCentre, _centre = centre);
        float radius = (float)r;
        if (Mathf.Abs(radius - _radius) > 1f)
        {
            _material.SetShaderParameter(PlanetR, _radius = radius);
            _material.SetShaderParameter(AtmoR, (float)(r + air.ThicknessM));
        }
        if (!sun.IsEqualApprox(_sun)) _material.SetShaderParameter(SunDir, _sun = sun);
        if (shell != _intensity) _material.SetShaderParameter(Intensity, _intensity = shell);
        // inside a giant's cloud deck (#1854): the march stops 15 of the clouds' scale heights along, where nothing
        // comes back any more
        float march = !body.Landable && altitude < 0 ? (float)(15 * air.CoarseHeightM) : 0f;
        if (march != _maxMarch) _material.SetShaderParameter(MaxMarch, _maxMarch = march);
        _space = space;
    }

    // the body whose disc hides the sky, its axes and radius this frame; again from the camera where it is drawn from
    private (FrameAxes Axes, double Radius)? _floorOf;

    public override void _EnterTree() => RenderingServer.FramePreDraw += OnPreDraw;

    public override void _ExitTree() => RenderingServer.FramePreDraw -= OnPreDraw;

    /// <summary>
    /// The sky's floor again from the camera after every node moved (#2036): written in <c>_Process</c> only it was a frame's
    /// travel of the fly camera behind, the stars hidden off the body's disc at full speed.
    /// </summary>
    private void OnPreDraw()
    {
        if (_floorOf is not { } f || GetViewport()?.GetCamera3D() is not { } cam) return;
        WriteSkyFloor(f.Axes, f.Radius, cam.GlobalPosition);
    }

    private void WriteSkyFloor(FrameAxes axes, double radius, Vector3 c)
    {
        var (bx, by, bz) = axes.FromEcef(new EcefPos(0, 0, 0));
        var toCentre = new Vector3((float)(bx - c.X), (float)(by - c.Y), (float)(bz - c.Z));
        double d = toCentre.Length();
        WriteSkyFloor(d > 1 ? DiscRadius(radius, d) : -1f, d > 1 ? toCentre / (float)d : Vector3.Down);
    }

    /// <summary>
    /// The anchor's sphere for the sky's stand-ins (#2051) as a share of its polar radius: under its lowest basins (the
    /// Moon's 9 km, the Earth's seabed), so the camera is always outside it.
    /// </summary>
    public const double AnchorShrink = 0.995;

    private static readonly StringName AnchorSphere = "world_anchor_sphere";
    private Vector4 _anchorWritten = new(float.NaN, 0, 0, 0);

    /// <summary><c>world_anchor_sphere</c>: the anchor body's centre in world space and a radius under its least, or none.</summary>
    private void WriteAnchor(FrameAxes? axes, double radius)
    {
        var v = Vector4.Zero;
        if (axes != null)
        {
            var (x, y, z) = axes.FromEcef(new EcefPos(0, 0, 0));
            v = new Vector4((float)x, (float)y, (float)z, (float)radius);
        }
        if (v == _anchorWritten) return;
        _anchorWritten = v;
        RenderingServer.GlobalShaderParameterSet(AnchorSphere, v);
    }

    /// <summary>The air shell's centre in world space while it is drawn (the placement check, #2036).</summary>
    internal Vector3? ShellCentre => _shell.Visible ? _shell.GlobalPosition : null;

    private float _skyFloor = float.NaN;
    private Vector3 _skyDown = Vector3.Zero;

    /// <summary>
    /// How near the anchor's body's ground the camera is (#1989): 1 up to 5 % of its radius, 0 from half of it, 0 on the
    /// Earth. The stars' daytime dazzle follows it (<see cref="StarField.DazzleOf"/>): far out the sunlit ground is small.
    /// </summary>
    public static float NearGround { get; private set; }

    /// <summary>
    /// A body's angular radius from <paramref name="distance"/> metres off its centre, radians (#1989): what is within that
    /// of the direction to its centre is its ground (asin(R/d): the horizon 3.4° under the horizontal at 3 km over the Moon,
    /// a disc 1.5° across from 68,000 km).
    /// </summary>
    public static float DiscRadius(double radius, double distance) =>
        (float)Math.Asin(Math.Min(1, radius / Math.Max(distance, radius)));

    /// <summary>
    /// <c>world_sky_floor</c> and <c>world_sky_down</c> (<c>sky_point.gdshader</c>), written when they move by more than
    /// about a hundredth of a degree.
    /// </summary>
    /// <summary>
    /// Off the Earth (#2035): the direction to the anchor body's centre and its angular radius (rad; -1 on the Earth): what is
    /// within it is behind the body. <see cref="SunDisc"/> hides the sun by it there, never by world Y (anchored on the Sun,
    /// the Sun is "down": it was faded to a grey glow 5 AU out).
    /// </summary>
    public static (Vector3 Down, float Radius) BodyDisc { get; private set; } = (Vector3.Down, -1f);

    /// <summary>The anchor's body is the Sun (between the planets, #2035): its own sun is never behind it.</summary>
    public static bool OnSun { get; private set; }

    private void WriteSkyFloor(float floor, Vector3 down)
    {
        BodyDisc = (down, floor);
        if (Mathf.Abs(floor - _skyFloor) >= 2e-4f)
        {
            _skyFloor = floor;
            RenderingServer.GlobalShaderParameterSet(SkyFloor, floor);
        }
        if (down.DistanceSquaredTo(_skyDown) >= 3e-8f)
        {
            _skyDown = down;
            RenderingServer.GlobalShaderParameterSet(SkyDown, down);
        }
    }

    /// <summary>The shell's intensity written last (-1: none yet).</summary>
    private float _intensity = -1;

    /// <summary>The shell takes a body's air (on a change of the anchor's body only).</summary>
    private void WriteAir(BodyId id, BodyAir air)
    {
        _airOf = id;
        _material.SetShaderParameter(BetaR, new Vector3((float)air.Fine.R, (float)air.Fine.G, (float)air.Fine.B));
        _material.SetShaderParameter(BetaM, new Vector3((float)air.Coarse.R, (float)air.Coarse.G, (float)air.Coarse.B));
        _material.SetShaderParameter(HeightR, (float)air.FineHeightM);
        _material.SetShaderParameter(HeightM, (float)air.CoarseHeightM);
        _material.SetShaderParameter(GM, (float)air.CoarseG);
        _material.SetShaderParameter(MExt, (float)air.CoarseExtinction);
        _material.SetShaderParameter(AbsorbR, new Vector3((float)air.FineAbsorption.R, (float)air.FineAbsorption.G, (float)air.FineAbsorption.B));
        _material.SetShaderParameter(SunPower, (float)air.SunPower);
        // the radius is written again with the new air's top
        _radius = 0;
    }

    /// <summary>
    /// The sky's ground half's curve (<c>ProceduralSkyMaterial.GroundCurve</c>, #1802): at 8° under the horizontal (the
    /// limb's dip at 60 km) still two thirds the horizon's colour. Only the Earth's limb lets it be seen.
    /// </summary>
    public const float LimbGroundCurve = 0.3f;

    /// <summary>The style's sky, dimmed by <paramref name="space"/>; written only when it changes or the style rewrote it.</summary>
    private void DimSky(float space)
    {
        if (GetViewport()?.FindWorld3D()?.Environment is not { } env) return;
        float keep = 1 - space;
        if (env.Sky?.SkyMaterial is ProceduralSkyMaterial sky)
        {
            // the style sets the sky's energy to 1 on a palette change: rewrite it when it differs
            if (env != _env || Mathf.Abs(sky.SkyEnergyMultiplier - _skyEnergy) > 1e-4f || Mathf.Abs(_skyEnergy - keep) > 1e-3f)
            {
                sky.SkyEnergyMultiplier = keep;
                // its ground half (below the horizontal) shows between the horizontal and the Earth's limb, which dips
                // 3° at 10 km and 8° at 60 km: dimmed as the sky is, never sooner (#1802: dimmed as keep³ it stood out
                // as a dark band with a hard edge at eye level from 15 km), the shell's own glow drawn over both
                sky.GroundEnergyMultiplier = keep;
                _skyEnergy = keep;
            }
            // and the horizon's haze down to the limb: the gradient's default curve (0.02) reached the ground's dark
            // bottom colour within 2°, a grey band under the limb's haze
            if (sky.GroundCurve != LimbGroundCurve) sky.GroundCurve = LimbGroundCurve;
        }
        else if (env.Sky?.SkyMaterial is ShaderMaterial air)
        {
            // the realistic styles' sky (#2731) is right at any height in the air; over it the shell draws
            if (env != _env || Mathf.Abs(_skyEnergy - keep) > 1e-3f || (keep is 0f or 1f && _skyEnergy != keep))
                air.SetShaderParameter(SkyEnergy, _skyEnergy = keep);
        }
        else if (env.BackgroundMode == Godot.Environment.BGMode.Color)
        {
            // the style writes its colour on a palette change: that is the new base
            if (env != _env || env.BackgroundColor != _bgWritten) _bgBase = env.BackgroundColor;
            var want = _bgBase * keep;
            want.A = 1;
            if (env.BackgroundColor != want) env.BackgroundColor = want;
            _bgWritten = want;
        }
        _env = env;
    }
}
