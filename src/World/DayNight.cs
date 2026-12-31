using Godot;
using UnitSport.Core;

namespace UnitSport.World;

/// <summary>
/// The time of day, and everything it colours.
///
/// <para>
/// Every world shader is unshaded and lights itself, so there is no scene light to rotate.
/// Instead this writes four global shader uniforms once a frame (declared in
/// <c>project.godot</c>'s <c>[shader_globals]</c>): the sun's direction, the colour of the
/// light, the sky the distance fades into, and a 0..1 night factor that lights windows and
/// lamps. One write reaches every tile, road and tree the streamer has loaded or will load —
/// no material is touched. The environment's background and ambient follow the same sky,
/// because the avatars and vehicles are standard materials lit by that ambient alone.
/// </para>
///
/// <para>
/// The sun and the moon are the real ones (#1430, <see cref="SunPath"/>): today's date at the
/// game's hour, from the camera's latitude and longitude, so December days are short and the
/// night's shading comes from wherever the moon really is. The hours come round at a pace you can
/// play through — 24 real minutes to the day by default (<see cref="GameSettings.DayLengthMinutes"/>,
/// 0 stops the clock). Check runs, trailers (<see cref="SunModel.Fixed"/>) and the fun world keep
/// the old fixed summer day: up at 6, due south and 62° high at noon, down at 18, the moon opposite
/// the sun, and an occasion's own short day.
/// </para>
/// </summary>
public partial class DayNight : Node
{
    /// <summary>
    /// The real sky in world axes: unit directions to the sun and the moon from the camera's place,
    /// the moon's distance (metres) and its own axes (<see cref="SunPath.MoonFace"/>), the celestial
    /// sphere's axes for the stars (<see cref="SunPath.SkyFrame"/>), and the date, hour and place
    /// it was read at, for anything else in the sky (#1444). <c>At</c> is the camera itself in an anchor frame (its
    /// height too: the moon's parallax and satellites from orbit, #1845), its LV95 kilometre on the flat ground.
    /// <c>Moment</c> is the sky's moment it was read at (#1850, <see cref="SkyClock"/>): the bodies at their own time, the
    /// Earth turned by the hour; whatever else draws a body reads it at that moment, so the Moon in the sky is the Moon the
    /// frame tree places (the Moon's globe takes over from it without a jump).
    /// </summary>
    public readonly record struct RealSky(Vector3 Sun, Vector3 Moon, double MoonDistance, Basis MoonFace, Basis Stars,
        DateOnly Date, double Hour, GlobalPos At, SkyMoment Moment);

    public static DayNight? Instance { get; private set; }

    /// <summary>A running occasion's snow on the ground, 0..1 (the <c>world_snow</c> global): skis glide on it (#899).</summary>
    public static float OccasionSnow { get; private set; }

    /// <summary>
    /// Hours, 0..24. Online it follows the server's <see cref="WorldClock"/> (#452), so setting it
    /// only holds offline.
    /// </summary>
    public double Hour { get; set; } = 10.0;

    public float SunElevationDeg { get; private set; }

    /// <summary>The real sun and moon this frame, in world axes (#1440): null under the fixed sun.</summary>
    public RealSky? Sky { get; private set; }

    /// <summary>
    /// Where the sky is read from (the camera's LV95 place) and this world's origin to find it. Bern
    /// until a camera is out in the world; a camera in the interiors' space keeps the last place.
    /// </summary>
    public WorldOrigin? Origin { get; set; }

    /// <summary>The place the sky is read at: where <c>/time</c>'s named hours and zone are read offline (#1801).</summary>
    public GlobalPos Place { get; private set; } = LocalHours.Bern;

    /// <summary>The real sun lights this world (not the fixed day, not the fun world's dusk).</summary>
    public static bool RealSun => SunPath.Model == SunModel.Real && !WorldChoice.FunActive;

    /// <summary>0 in daylight, 1 at night. Headlights, lamps and windows read this.</summary>
    public float Night { get; private set; }

    private Godot.Environment? _environment;

    /// <summary>
    /// The same, lit like a room: for any camera in the interiors' space under the terrain (see
    /// <see cref="EnvironmentAt"/>). Null on a server, which has no environment.
    /// </summary>
    private Godot.Environment? _indoor;

    private const float NoonElevation = 62f;

    /// <summary>
    /// Daylight through the windows, as seen: the hour's outdoor light a little dimmed, as the
    /// rooms' shader has it (<c>shaders/body/interior.gdshaderinc</c>, #388): an evening room is
    /// orange, a blue-hour one blue.
    /// </summary>
    private static Color RoomDaylight(Color tint) => (tint * 0.86f) with { A = 1f };

    /// <summary>Ceiling lamps, as seen: what lights a character indoors at night.</summary>
    private static readonly Color RoomLamp = new(0.92f, 0.82f, 0.66f);

    public DayNight(Godot.Environment? environment)
    {
        Name = "DayNight";
        SetEnvironment(environment);
        Hour = GameSettings.Current.StartHour;
    }

    /// <summary>
    /// The visual style's environment (<see cref="Styles.StyleKit.NewEnvironment"/>), driven from
    /// here every frame; a restyle hands over a new one. The indoor copy follows it.
    /// </summary>
    public void SetEnvironment(Godot.Environment? environment)
    {
        _environment = environment;
        _indoor = environment?.Duplicate() as Godot.Environment;
        _portalOutdoor = Flat(environment);
        _portalIndoor = Flat(environment);
        _applied = null;   // a new environment is written at once, not at the palette's next change
    }

    /// <summary>
    /// Copies of the outdoor and indoor environments for the door portals' cameras (#388): no
    /// tonemap, glow or colour adjustment, and half the exposure. A portal's picture is drawn on a
    /// doorway quad in the screen's own 3D view, which tonemaps it once more: the screen's finish
    /// must be applied once, there. The half exposure keeps highlights up to 2 in the portal's
    /// HDR picture (<c>door_portal.gdshader</c> doubles it back).
    /// </summary>
    private Godot.Environment? _portalOutdoor, _portalIndoor;

    /// <summary>What a portal camera's picture is scaled by (<see cref="Flat"/>).</summary>
    public const float PortalExposure = 0.5f;

    private static Godot.Environment? Flat(Godot.Environment? environment)
    {
        if (environment?.Duplicate() is not Godot.Environment flat) return null;
        flat.TonemapMode = Godot.Environment.ToneMapper.Linear;
        flat.TonemapExposure = PortalExposure;
        flat.TonemapWhite = 1f;
        flat.GlowEnabled = false;
        flat.AdjustmentEnabled = false;
        // a portal's small picture does without the costly effects (#2731): each would run again for it
        flat.SdfgiEnabled = false;
        flat.SsilEnabled = false;
        flat.VolumetricFogEnabled = false;
        return flat;
    }

    private readonly CanopyEye _canopy = new();

    /// <summary>The camera while it is out in the world, not in a room's own space.</summary>
    private Camera3D? OutdoorCamera() =>
        GetViewport()?.GetCamera3D() is { } cam && cam.GlobalPosition.Y >= Interiors.InteriorManager.InteriorBaseY + 1000f ? cam : null;

    private float _skyAltitude = 500f, _cloud = -1f;

    /// <summary>The camera's altitude in metres for the sky; the last one while it is indoors.</summary>
    private float SkyAltitude()
    {
        if (Origin == null || GetViewport()?.GetCamera3D() is not { } cam) return _skyAltitude;
        var at = cam.GlobalPosition;
        if (at.Y >= Interiors.InteriorManager.InteriorBaseY + 1000f) _skyAltitude = (float)Origin.AltitudeOf(at);
        return _skyAltitude;
    }

    /// <summary>The day's cloud (<see cref="Snow.SnowService"/>'s weather, 0..1), eased when <c>/weather</c> or a new day changes it.</summary>
    private float Cloud(float delta)
    {
        float want = Snow.SnowService.Instance?.Today.Cloud ?? 0f;
        return _cloud = _cloud < 0f ? want : Mathf.MoveToward(_cloud, want, delta * 0.05f);
    }

    /// <summary>
    /// <see cref="EnvironmentAt"/> for a door portal's camera: the same light, without the screen's
    /// finish (<see cref="Flat"/>). Null on a server.
    /// </summary>
    public static Godot.Environment? PortalEnvironmentAt(Vector3 at) =>
        at.Y < Interiors.InteriorManager.InteriorBaseY + 1000f ? Instance?._portalIndoor : Instance?._portalOutdoor;

    /// <summary>
    /// The visual style's sun (<see cref="Styles.StyleKit.NewSun"/>), pointed and coloured here
    /// every frame like the shaders' <c>world_sun_dir</c>; null when the style has none (PS1).
    /// </summary>
    public DirectionalLight3D? Sun { get; set; }

    /// <summary>
    /// The environment a camera at this point sees by. Rooms are lit (<c>ps1_interior</c> never
    /// darkens), so a character in one is too, by daylight through the windows or by the lamps at
    /// night; avatars and vehicles are standard materials lit by the ambient alone. It goes by
    /// where the <i>camera</i> is, not the character: a portal camera looking into a room from the
    /// street stands in the interiors' space, one looking out of a room stands in the world. Null =
    /// the world's own.
    /// </summary>
    public static Godot.Environment? EnvironmentAt(Vector3 at) =>
        at.Y < Interiors.InteriorManager.InteriorBaseY + 1000f ? Instance?._indoor : null;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        // this screen's world is going: whatever comes next starts offline until a server says
        WorldClock.Reset();
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        Apply(0);
    }

    /// <summary>
    /// Real minutes per day offline when <c>/time speed</c> has decided it; null = this player's
    /// setting (<see cref="GameSettings.DayLengthMinutes"/>).
    /// </summary>
    public float? DayLengthOverride { get; set; }

    public float MinutesPerDay => OnWorldClock ? WorldClock.MinutesPerDay
        : DayLengthOverride ?? GameSettings.Current.DayLengthMinutes;

    /// <summary>Online, with the server's clock in hand and this peer's estimate of it.</summary>
    private static bool OnWorldClock => WorldClock.Active && Net.ClockSync.Synced;

    /// <summary>
    /// Hours still between this screen's own clock and the world's when it first took the world's:
    /// eased away over a second or two, so a joiner's sky turns to the server's instead of jumping.
    /// </summary>
    private double _joinEase;

    private bool _onWorld;

    private const double JoinEaseSeconds = 0.6;

    private double Step(double delta)
    {
        if (!OnWorldClock)
        {
            _onWorld = false;
            return TimeCommand.Advance(Hour, delta, MinutesPerDay);
        }
        double world = WorldClock.Hour;
        if (!_onWorld)
        {
            _onWorld = true;
            _joinEase = TimeCommand.ShortWay(Hour, world);
        }
        if (_joinEase != 0)
        {
            _joinEase *= Math.Exp(-delta / JoinEaseSeconds);
            if (Math.Abs(_joinEase) < 1e-4) _joinEase = 0;
        }
        return TimeCommand.Wrap(world + _joinEase);
    }

    /// <summary>
    /// The movie studio replaying a recording (#775): the sky held at this hour instead of the clock's,
    /// applied at once (the game may be paused). Null gives the clock back.
    /// </summary>
    /// <summary>A world's own colours over the palette's (#1396, the fun world's dusk): sun elevation, tint, sky in; tint, sky out.</summary>
    public static Func<float, Color, Color, (Color, Color)>? WorldGrade { get; set; }

    public double? HourOverride
    {
        get => _hourOverride;
        set
        {
            _hourOverride = value;
            if (value is not { } h) return;
            Hour = TimeCommand.Wrap(h);
            Apply(0);
        }
    }
    private double? _hourOverride;

    public override void _Process(double delta)
    {
        Hour = _hourOverride ?? Step(delta);
        Apply((float)delta);
        // The sun stays up while the camera is indoors (#388): a door portal's camera looking out
        // shares it, and the street it saw from a room was sunless, a night at noon. The rooms
        // light themselves (unshaded); a character in one is in its shell's shadow, but for the
        // sun coming in at a window.
        if (GetViewport()?.GetCamera3D() is { } cam)
            cam.Environment = EnvironmentAt(cam.GlobalPosition);
    }

    /// <summary>"14:05", for the HUD and chat.</summary>
    public string Clock => $"{(int)Hour:00}:{(int)(Hour % 1 * 60):00}";

    /// <summary>Ground height at a world point, if loaded — for sitting an occasion's mist on the valley floor.</summary>
    public Func<Vector3, float?>? GroundHeight { get; set; }

    private void Apply(float delta)
    {
        // A running occasion may re-grade the colours, and under the fixed sun move it (a short winter day).
        var occasion = Occasions.OccasionManager.Instance?.Atmosphere;
        var atmo = occasion?.Atmosphere;

        // the sun's place by the hour: World/SunPath, shared with the thermals (AirLift). Below the
        // horizon the shading follows the moon instead, never lower than ~25°, so a night-time
        // mountain still has a lit side and a dark one rather than going flat.
        Vector3 sun, shade;
        if (RealSun)
        {
            TrackPlace();
            SunPath.Frame = Origin?.Frame;
            var date = SunPath.Today();
            var at = Place;
            // the bodies at their own time, the Earth turned by the hour (#1850): the sun's hour angle is today's exactly.
            // A check that moves the sky to a date of its own (SunPath.Today: the terminator against NOAA) reads it there
            var m = date == Calendar.Today
                ? SkyClock.Moment(WorldClock.BodiesUtc, date, Hour)
                : SkyMoment.Calendar(date, Hour);
            sun = SunPath.Toward(SkyBody.Sun, m, at, out float elevationDeg, out _);
            SunElevationDeg = elevationDeg;
            var moon = SunPath.Toward(SkyBody.Moon, m, at, out _, out double moonDistance);
            Sky = new RealSky(sun, moon, moonDistance, SunPath.MoonFace(m, at),
                SunPath.SkyFrame(m, at), date, Hour, at, m);
            shade = SunElevationDeg > 3f ? sun : MoonShade(moon);
            Light = SunElevationDeg > 3f ? SceneLight.Sun : SceneLight.Moon;
            // another body (#2024): the sun down to the horizon (no twilight to hand over to: its long shadows), then the
            // planet it turns round, if it is up (the Moon's earthshine), lighting the night from where it hangs
            if (Origin is { } o && o.Body != BodyId.Earth)
            {
                Light = SceneLight.None;
                if (SunElevationDeg > 0f)
                {
                    shade = sun;
                    Light = SceneLight.Sun;
                }
                else if (Planetshine(o, at, m) is { } shine)
                {
                    shade = shine.Direction;
                    PlanetLit = shine.Lit;
                    Light = SceneLight.Planet;
                }
                else if (at.Body == o.Body)
                {
                    // no planet up (the Moon's far side): the stars' faint light, from high in the north, so the relief
                    // still reads by its slopes and shadows, never a flat fill
                    var enu = at.Enu;
                    var d = new DVec3(enu.Up.X, enu.Up.Y, enu.Up.Z) * StarlightUp + new DVec3(enu.North.X, enu.North.Y, enu.North.Z) * StarlightNorth;
                    shade = o.Frame.DirectionOf(d.Normalized().AsEcef).Normalized();
                    Light = SceneLight.Stars;
                }
            }
        }
        else
        {
            Sky = null;
            Light = SceneLight.Sun;
            float rise = atmo?.Sunrise ?? 6f, set = atmo?.Sunset ?? 18f, noon = atmo?.NoonElevation ?? NoonElevation;
            sun = SunPath.Direction((float)Hour, out float elevationDeg, rise, set, noon);
            SunElevationDeg = elevationDeg;
            // the fixed day's moon: opposite the sun
            shade = SunElevationDeg > 3f ? sun
                : new Vector3(-sun.X, Mathf.Max(0.42f, -sun.Y), -sun.Z).Normalized();
        }
        if (SunElevationDeg > 0f && SunElevationDeg <= 3f)
            shade = shade with { Y = Mathf.Max(shade.Y, 0.05f) };

        // with no air (the Moon, Mercury, the airless moons; #1854) sunlight keeps its colour however low the sun: the
        // Earth's sunrise palette tinted the figures pink with the sun 1° up at the lunar south pole. Up, it is the
        // day's white; below, the night's
        float tintElevation = SunElevationDeg;
        if (Origin is { } origin && origin.Body != BodyId.Earth && CelestialBody.Of(origin.Body).Air == null && SunElevationDeg > 0f)
            tintElevation = Mathf.Max(SunElevationDeg, 45f);
        var (tint, sky) = Palette(tintElevation);
        var plain = sky;
        if (occasion is { Owner: var owner }) (tint, sky) = owner.Grade(SunElevationDeg, tint, sky);
        if (WorldGrade is { } grade) (tint, sky) = grade(SunElevationDeg, tint, sky);
        Night = Mathf.SmoothStep(4f, -7f, SunElevationDeg);

        RenderingServer.GlobalShaderParameterSet(GSunDir, shade.Normalized());
        // The palette is authored as colours you would see; the shaders multiply LINEAR
        // values, so it is converted like the sky. Unconverted, night's 0.13 displayed as
        // 0.40 — a dull dusk, with every wall still pale.
        var tintLinear = tint.SrgbToLinear();
        // the northern lights on the land (#2945), in steps of a thirtieth: the environments are written on change only
        var aurora = (Aurora.AuroraSky.Now.Glow * 30f).Round() / 30f;
        Styles.StyleKit.AuroraGlow = aurora;
        if (aurora != Vector3.Zero) tintLinear = new Color(tintLinear.R + aurora.X * 0.05f, tintLinear.G + aurora.Y * 0.05f, tintLinear.B + aurora.Z * 0.05f);
        RenderingServer.GlobalShaderParameterSet(GTint, new Vector3(tintLinear.R, tintLinear.G, tintLinear.B));
        var skyLinear = sky.SrgbToLinear();
        RenderingServer.GlobalShaderParameterSet(GSky, new Vector3(skyLinear.R, skyLinear.G, skyLinear.B));
        RenderingServer.GlobalShaderParameterSet(GNight, Night);
        ApplyOccasionGlobals(atmo, tintLinear, delta);
        // shop windows go dim after closing time (#2307); written on change only
        int open = Interiors.VenueFront.ShopsOpenAt(WorldClock.LocalHour) ? 1 : 0;
        if (open != _shopsOpen)
        {
            _shopsOpen = open;
            RenderingServer.GlobalShaderParameterSet(GShopsOpen, (float)open);
        }
        // the night windows' hour and day (#3284, NightWindows): the local hour by the minute, 1 on a Saturday or Sunday
        var clock = new Vector2(Mathf.Floor((float)WorldClock.LocalHour * 60f) / 60f,
            SunPath.Today().DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 1f : 0f);
        if (clock != _clock)
        {
            _clock = clock;
            RenderingServer.GlobalShaderParameterSet(GClock, clock);
        }

        // the visual style's sky, ambient and haze follow the palette, which is flat through most
        // of the day and night: only write them when it moved (#221). Whatever swaps an environment
        // in must reset _applied, or the new one waits for a change. The sun moves every frame.
        bool airless = Origin is { } body && body.Body != BodyId.Earth && CelestialBody.Of(body.Body).Air == null;
        // the realistic styles' sky goes by the true sun, the camera's height and the day's cloud (#2731): a new number is a change
        int look = Styles.StyleKit.TrackSky(sun, SkyAltitude(), Cloud(delta), plain, sky, Origin is not { } on || on.Body == BodyId.Earth);
        var applied = (sky, tint, Night, Styles.StyleKit.Dusk(SunElevationDeg), airless, look, aurora);
        bool moved = applied != _applied;
        _applied = applied;
        if (_environment != null)
        {
            Styles.StyleKit.DriveEnvironment(_environment, Sun, shade, tint, sky, Night, SunElevationDeg, moved);
            // no air, no sky light (#2024): the shadows of a figure, a rover, a colony are near black; what fills them is
            // the lit ground round them, a little
            if (moved && airless) _environment.AmbientLightEnergy *= AirlessAmbient;
            Styles.StyleKit.ExposeForCanopy(_environment, _canopy.Follow(OutdoorCamera(), Night, delta));
#if DEBUG
            Styles.LookLab.Drive(_environment, Sun);
#endif
        }
        // the sky draws the light's disc only while the light is the sun (#1798): at night it is the moon's shading,
        // lifted to 25° and night-tinted, and the procedural sky drew it as a dim blue blob where no body is (the moon
        // itself is MoonDisc, the sun above the air is the atmosphere's). Under the real sun never (#1479): SunDisc is
        // the sun, at the ephemeris place; the sky's disc was a 20° glow along the light, lifted 3° at sunrise.
        if (Sun != null)
        {
            var mode = Sky == null && SunElevationDeg > 3f ? DirectionalLight3D.SkyModeEnum.LightAndSky : DirectionalLight3D.SkyModeEnum.LightOnly;
            if (Sun.SkyMode != mode) Sun.SkyMode = mode;
        }
        if (_portalOutdoor != null)
            Styles.StyleKit.DriveEnvironment(_portalOutdoor, null, shade, tint, sky, Night, SunElevationDeg, moved);
        bool disco = Disco != _appliedDisco;
        _appliedDisco = Disco;
        if (_indoor != null) DriveIndoor(_indoor, tint, sky, moved, disco);
        if (_portalIndoor != null) DriveIndoor(_portalIndoor, tint, sky, moved, disco);
    }

    /// <summary>The camera's LV95 place, while it is out in the world.</summary>
    private void TrackPlace()
    {
        if (Origin == null || GetViewport()?.GetCamera3D() is not { } cam) return;
        var at = cam.GlobalPosition;
        if (at.Y < Interiors.InteriorManager.InteriorBaseY + 1000f) return;
        var place = Origin.ToGlobal(at);
        Place = place;
    }

    /// <summary>What the scene's directional light is now (#2024): the sun, the moon's night shading, another body's planet, nothing.</summary>
    public enum SceneLight { Sun, Moon, Planet, Stars, None }

    /// <summary>The starlight's direction at night with no planet up (#2024): 50° up, from the north.</summary>
    private const double StarlightUp = 0.766, StarlightNorth = 0.643;

    /// <summary>What the scene's light stands for now (#2024; the body ground's shader reads it, World/Bodies/BodyGround).</summary>
    public SceneLight Light { get; private set; } = SceneLight.Sun;

    /// <summary>While <see cref="Light"/> is <see cref="SceneLight.Planet"/>: how much of the planet's face is lit as seen from here, 0..1.</summary>
    public float PlanetLit { get; private set; }

    /// <summary>
    /// The planet the anchor's body turns round, as a light (#2024: the Moon's earthshine): its direction in world axes from
    /// <paramref name="at"/> and the share of its face lit as seen from there, or null when the body turns round the Sun or
    /// the planet is under the horizon (the far side).
    /// </summary>
    private static (Vector3 Direction, float Lit)? Planetshine(WorldOrigin origin, GlobalPos at, SkyMoment m)
    {
        if (at.Body != origin.Body || CelestialBody.Of(origin.Body).Parent is not { } parent || parent == BodyId.Sun) return null;
        var planet = Frames.Convert(parent, DVec3.Zero, origin.Body, m);
        var sunFromPlanet = Frames.Convert(BodyId.Sun, DVec3.Zero, origin.Body, m) - planet;
        var me = at.Ecef;
        var toPlanet = planet - new DVec3(me.X, me.Y, me.Z);
        double l = toPlanet.Length;
        if (l <= 0) return null;
        var dir = toPlanet / l;
        var up = at.Enu.Up;
        if (dir.X * up.X + dir.Y * up.Y + dir.Z * up.Z < 0.02) return null;
        double cos = (-dir).Dot(sunFromPlanet.Normalized());
        var world = origin.Frame.DirectionOf(dir.AsEcef);
        return (world.Normalized(), (float)((1 + Math.Clamp(cos, -1, 1)) / 2));
    }

    /// <summary>The night's shading from the real moon: its bearing, at least ~25° up (sin 25° = 0.42).</summary>
    private static Vector3 MoonShade(Vector3 moon)
    {
        var flat = new Vector2(moon.X, moon.Z);
        flat = flat.LengthSquared() > 1e-6f ? flat.Normalized() : new Vector2(0, 1);   // overhead: from the south
        float up = Mathf.Max(moon.Y, 0.42f), across = Mathf.Sqrt(1f - up * up);
        return new Vector3(flat.X * across, up, flat.Y * across);
    }

    private void DriveIndoor(Godot.Environment env, Color tint, Color sky, bool moved, bool disco)
    {
        if (moved)
        {
            env.BackgroundColor = sky;
            env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
            env.AmbientLightColor = RoomDaylight(tint).Lerp(RoomLamp, Night);
        }
        if (moved || disco) env.AmbientLightEnergy = 1.0f - 0.8f * Disco;
    }

    /// <summary>
    /// 0..1: the church the local player is in has turned night club (#370, <c>Interiors.ChurchStage</c>):
    /// characters indoors are lit by its coloured lights, not the room's lamps. Back to 0 the same frame it stops.
    /// </summary>
    public static float Disco { get; set; }
    private float _appliedDisco = -1f;

    // set every frame: a string would convert to a new StringName each call (#221)
    private static readonly StringName GLights = "world_lights", GLamps = "world_lamps", GMistColor = "world_mist_color",
        GMistDensity = "world_mist_density", GMistTop = "world_mist_top", GNight = "world_night", GSky = "world_sky",
        GSnow = "world_snow", GSunDir = "world_sun_dir", GTint = "world_tint", GShopsOpen = "world_shops_open", GClock = "world_clock";
    private int _shopsOpen = -1;
    private Vector2 _clock = new(-1f, -1f);
    private (Color, Color, float, float, bool, int, Vector3)? _applied;

    /// <summary>The style's ambient light kept on an airless body (#2024): the ground's own scattered light, no sky's.</summary>
    public const float AirlessAmbient = 0.3f;

    // ---- occasion globals (shaders/world_occasion.gdshaderinc) ------------------------------------

    private float _mistTop;
    private bool _mistTopKnown;
    private float _mistSampleIn;

    /// <summary>The hour a picture of the ground as it is takes when the sun is down (#2662).</summary>
    private const double PictureHour = 11;

    /// <summary>A picture of the ground as it is would show this world's snow or its dark.</summary>
    public static bool Veiled => OccasionSnow > 0f || Instance is { Night: > 0.02f };

    /// <summary>
    /// One frame drawn off the screen of the ground as it is (#2639): no occasion's snow, and by day while the sun is down
    /// (#2662). Then the snow and the hour are back, before the screen draws again: nothing in the world saw them go.
    /// </summary>
    public static void DrawUnveiled()
    {
        var sky = Instance is { Night: > 0.02f } d ? d : null;
        double hour = sky?.Hour ?? 0;
        try
        {
            sky?.Stand(PictureHour);
            RenderingServer.GlobalShaderParameterSet(GSnow, 0f);
            RenderingServer.ForceDraw(swapBuffers: false);
        }
        finally
        {
            if (sky != null) sky.Stand(hour);   // its snow with it
            else RenderingServer.GlobalShaderParameterSet(GSnow, OccasionSnow);
        }
    }

    /// <summary>The whole light of an hour at once, the sun's node with it (a moved node reaches the renderer only at the frame's end).</summary>
    private void Stand(double hour)
    {
        Hour = hour;
        Apply(0);
        Sun?.ForceUpdateTransform();
    }

    /// <summary>
    /// Snow, lights and valley mist. All zero with no occasion running, which the shader include
    /// treats as "change nothing".
    /// </summary>
    private void ApplyOccasionGlobals(Occasions.OccasionAtmosphere? atmo, Color tintLinear, float delta)
    {
        OccasionSnow = atmo?.Snow ?? 0f;
        RenderingServer.GlobalShaderParameterSet(GSnow, OccasionSnow);
        RenderingServer.GlobalShaderParameterSet(GLights, atmo?.Lights ?? 0f);
        RenderingServer.GlobalShaderParameterSet(GLamps, atmo?.Lamps ?? 1f);

        float density = atmo == null ? 0f : Mathf.Lerp(atmo.MistDay, atmo.MistNight, Night);
        if (density > 0f && TrackMistTop(atmo!.MistHeight, delta))
        {
            // the mist is lit like everything else, so it darkens with the evening
            var mist = atmo.MistColor.SrgbToLinear();
            RenderingServer.GlobalShaderParameterSet(GMistColor,
                new Vector3(mist.R * tintLinear.R, mist.G * tintLinear.G, mist.B * tintLinear.B));
            RenderingServer.GlobalShaderParameterSet(GMistTop, _mistTop);
        }
        else
        {
            density = 0f;
        }
        RenderingServer.GlobalShaderParameterSet(GMistDensity, density);
    }

    /// <summary>
    /// Keeps the mist's ceiling a fixed height over the <i>lowest</i> ground within ~1.5 km of the
    /// camera, so it pools in the valley rather than following the camera up a mountain. Sampled
    /// twice a second and eased, so crossing a ridge lifts or drops it gently. False until a height
    /// is known.
    /// </summary>
    private bool TrackMistTop(float height, float delta)
    {
        _mistSampleIn -= delta;
        if (_mistSampleIn <= 0f && GroundHeight != null && GetViewport()?.GetCamera3D() is { } cam)
        {
            _mistSampleIn = 0.5f;
            var c = cam.GlobalPosition;
            float? lowest = null;
            for (int i = -1; i < 8; i++)
            {
                var at = i < 0 ? c : c + new Vector3(Mathf.Cos(i * Mathf.Pi / 4f), 0, Mathf.Sin(i * Mathf.Pi / 4f)) * 1500f;
                if (GroundHeight(at) is { } g && (lowest == null || g < lowest)) lowest = g;
            }
            if (lowest is { } floor)
            {
                float target = floor + height;
                _mistTop = _mistTopKnown ? Mathf.Lerp(_mistTop, target, 0.25f) : target;
                _mistTopKnown = true;
            }
        }
        return _mistTopKnown;
    }

    /// <summary>
    /// Light and sky by sun elevation, keyed like a colour script: night, blue hour, the orange
    /// of a low sun, and plain daylight. Linear between keys.
    /// </summary>
    /// <summary>The palette's clear midday (the sun 60° up): what the globe's day side is lit by from space (#1845).</summary>
    public static (Color Tint, Color Sky) Midday => Palette(60f);

    /// <summary>The palette at the dead of night: the realistic sky's floor and its moonlight (#2731).</summary>
    public static (Color Tint, Color Sky) Midnight => Palette(-90f);

    private static (Color Tint, Color Sky) Palette(float elevation)
    {
        var keys = PaletteKeys;
        for (int i = 1; i < keys.Length; i++)
        {
            if (elevation > keys[i].El) continue;
            var a = keys[i - 1];
            var b = keys[i];
            float t = Mathf.Clamp((elevation - a.El) / (b.El - a.El), 0f, 1f);
            return (a.Tint.Lerp(b.Tint, t), a.Sky.Lerp(b.Sky, t));
        }
        return (keys[^1].Tint, keys[^1].Sky);
    }

    private static readonly (float El, Color Tint, Color Sky)[] PaletteKeys =
        {
            (-90f, new Color(0.30f, 0.33f, 0.50f), new Color(0.03f, 0.04f, 0.09f)),
            (-10f, new Color(0.30f, 0.33f, 0.50f), new Color(0.03f, 0.04f, 0.09f)),
            (-4f,  new Color(0.52f, 0.48f, 0.66f), new Color(0.22f, 0.20f, 0.35f)),   // blue hour
            (0f,   new Color(0.78f, 0.50f, 0.42f), new Color(0.88f, 0.52f, 0.40f)),   // sunset
            (6f,   new Color(1.00f, 0.78f, 0.58f), new Color(0.92f, 0.72f, 0.58f)),   // golden hour
            (18f,  new Color(1.00f, 0.96f, 0.90f), new Color(0.76f, 0.80f, 0.86f)),
            (35f,  new Color(1.00f, 1.00f, 1.00f), new Color(0.72f, 0.78f, 0.86f)),   // the old fixed look
            (90f,  new Color(1.00f, 1.00f, 1.00f), new Color(0.72f, 0.78f, 0.86f)),
        };
}
