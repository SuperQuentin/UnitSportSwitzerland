using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Aurora;

/// <summary>
/// The northern lights (#2945): each frame tonight's storm (<see cref="AuroraRules"/>, or the admin's from <c>/weather
/// aurora</c>), drawn by <c>shaders/common/aurora.gdshaderinc</c> into a map of the camera's view at a third of its
/// resolution, which the sky's quad lays behind the ridges, and a small dome map for the lakes (in a headset and at the
/// lowest quality for the sky too); from high up the quad marches each pixel. Only the Earth's, by night, under the real
/// sun (a check's fixed day has none unless <c>--weather "aurora strong"</c> asks); nothing is drawn or marched otherwise.
/// </summary>
public partial class AuroraSky : Node3D
{
    /// <summary>The shader's clock comes round after this many seconds, with no jump (its speeds divide it).</summary>
    private const double WrapSeconds = 16384;

    /// <summary>Above this the quad marches the sky itself: the dome map holds only what is over the horizon.</summary>
    private const double MapToM = 20_000;

    /// <summary>What they look like from where the camera stands: how strongly they show (0 none), their light on the land (linear) and the way to them.</summary>
    public readonly record struct Look(float Showing, Vector3 Glow, Vector3 Toward)
    {
        public static readonly Look None = new(0f, Vector3.Zero, Vector3.Up);
    }

    /// <summary>This frame's; <see cref="Look.None"/> without them.</summary>
    public static Look Now { get; private set; } = Look.None;

    private static readonly StringName PEye = "eye_km", PTo = "to_magnetic", PEdge = "aurora_edge", PPower = "aurora_power",
        PTime = "aurora_time", PSun = "aurora_sun", PSteps = "steps", PMarched = "marched", GAurora = "world_aurora", GDome = "world_aurora_dome",
        PViewMap = "view_map", PViewAxes = "view_axes", PViewReach = "view_reach";

    /// <summary>The view map's pixels for one of the screen's, each way, and how far past the screen's edges it goes.</summary>
    private const float ViewShare = 1f / 3f, ViewMargin = 1.04f;

    // the magnetic axes in Earth-fixed ones: Z the north geomagnetic pole
    private static readonly EcefPos MagZ = Direction(AuroraRules.PoleLat, AuroraRules.PoleLon), MagX = Direction(AuroraRules.PoleLat - 90, AuroraRules.PoleLon),
        MagY = Direction(0, AuroraRules.PoleLon + 90);

    private readonly WorldOrigin _origin;
    private SubViewport _map = null!;
    /// <summary>The view map, made when first wanted.</summary>
    private SubViewport? _view;
    private ShaderMaterial _mapMaterial = null!, _skyMaterial = null!;
    private ShaderMaterial? _viewMaterial;
    private MeshInstance3D _quad = null!;
    private AuroraRules.Storm _storm = AuroraRules.Storm.None;
    private float _shown = -1f, _power;
    private bool? _marched;
    private Vector2 _viewReach;

    public AuroraSky(WorldOrigin origin)
    {
        Name = "AuroraSky";
        _origin = origin;
        TopLevel = true;
    }

    public AuroraSky() : this(null!) { }

    /// <summary>A direction on the sphere, by latitude and longitude, in Earth-fixed axes.</summary>
    private static EcefPos Direction(double lat, double lon)
    {
        double a = double.DegreesToRadians(lat), o = double.DegreesToRadians(lon);
        return new EcefPos(Math.Cos(a) * Math.Cos(o), Math.Cos(a) * Math.Sin(o), Math.Sin(a));
    }

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        ProcessPriority = 10;   // after DayNight has read the hour and the night
        bool lean = GameSettings.Cheap;
        _mapMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/aurora_map.gdshader") };
        _mapMaterial.SetShaderParameter(PSteps, lean ? 24 : 40);
        _map = Drawn("Dome", DomeSize(false), _mapMaterial);

        _skyMaterial = new ShaderMaterial
        {
            Shader = GD.Load<Shader>("res://shaders/aurora_sky.gdshader"),
            RenderPriority = -2,   // before the lakes, which mirror them, and the air round the globe, which stands before them
        };
        _quad = new MeshInstance3D
        {
            Name = "Lights",
            Mesh = new QuadMesh { Size = new Vector2(2f, 2f) },
            CustomAabb = new Aabb(Vector3.One * -1e9f, Vector3.One * 2e9f),
            MaterialOverride = _skyMaterial,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            GIMode = GeometryInstance3D.GIModeEnum.Disabled,
            IgnoreOcclusionCulling = true,
            Visible = false,
        };
        AddChild(_quad);
        RenderingServer.GlobalShaderParameterSet(GDome, _map.GetTexture().GetRid());
        Show(0f);
    }

    /// <summary>The dome map is the sky itself, or beside a view map only what the lakes mirror.</summary>
    private static Vector2I DomeSize(bool lakesOnly) => GameSettings.Cheap ? new Vector2I(768, 192) : lakesOnly ? new Vector2I(1024, 256) : new Vector2I(2048, 512);

    /// <summary>A small viewport filled by one shader, stopped until it is wanted.</summary>
    private SubViewport Drawn(string name, Vector2I size, ShaderMaterial material)
    {
        var map = new SubViewport
        {
            Name = name,
            Size = size,
            Disable3D = true,
            UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled,
        };
        var fill = new ColorRect { Material = material, MouseFilter = Control.MouseFilterEnum.Ignore };
        fill.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        map.AddChild(fill);
        AddChild(map);
        return map;
    }

    /// <summary>The map of what this camera sees, for this frame.</summary>
    private void WriteView(Camera3D cam, Vector3 eyeKm, Basis toMagnetic, float time)
    {
        var screen = GetViewport().GetVisibleRect().Size * GetViewport().Scaling3DScale;
        var size = new Vector2I(Math.Max((int)(screen.X * ViewShare), 64), Math.Max((int)(screen.Y * ViewShare), 64));
        if (_view == null)
        {
            _viewMaterial = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/aurora_view.gdshader") };
            _view = Drawn("View", size, _viewMaterial);
            _skyMaterial.SetShaderParameter(PViewMap, _view.GetTexture());
        }
        else if (_view.Size != size) _view.Size = size;
        var lens = cam.GetCameraProjection();
        SetReach(new Vector2(ViewMargin / lens.X.X, ViewMargin / lens.Y.Y));
        var axes = cam.GlobalBasis.Orthonormalized();
        Write(_viewMaterial!, eyeKm, toMagnetic, time, Vector3.Zero);
        _viewMaterial!.SetShaderParameter(PViewAxes, axes);
        _skyMaterial.SetShaderParameter(PViewAxes, axes);
        if (_view.RenderTargetUpdateMode != SubViewport.UpdateMode.Always) _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
    }

    private void SetReach(Vector2 reach)
    {
        if (reach == _viewReach) return;
        _viewReach = reach;
        var dome = DomeSize(reach != Vector2.Zero);
        if (_map.Size != dome) _map.Size = dome;
        _skyMaterial.SetShaderParameter(PViewReach, reach);
        if (reach != Vector2.Zero) _viewMaterial!.SetShaderParameter(PViewReach, reach);
    }

    /// <summary>No view map this frame: the quad reads the dome map or marches.</summary>
    private void StopView()
    {
        SetReach(Vector2.Zero);
        if (_view != null && _view.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled) _view.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }

    public override void _ExitTree()
    {
        Now = Look.None;
        RenderingServer.GlobalShaderParameterSet(GAurora, 0f);
        RenderingServer.GlobalShaderParameterSet(GDome, default(Variant));
    }

    public override void _Process(double delta)
    {
        bool asked = AuroraNights.Asked() != null;
        if (_origin == null || _origin.Body != BodyId.Earth || WorldChoice.FunActive || DayNight.Instance is not { } day
            || !(DayNight.RealSun || asked) || GetViewport()?.GetCamera3D() is not { } cam)
        {
            Show(0f);
            return;
        }
        var eye = cam.GlobalPosition;
        if (eye.Y < Interiors.InteriorManager.InteriorBaseY + 1000f) { Show(0f); return; }
        double altitude = _origin.AltitudeOf(eye);
        var place = _origin.ToGlobal(eye).Geodetic;
        long night = AuroraNights.Night(place.LonDeg);
        var want = AuroraNights.Tonight(night);
        double magnetic = AuroraRules.MagneticLatitude(place.LatDeg, place.LonDeg);
        bool space = altitude > MapToM;

        // a new storm while they are up (a command): the old one fades, then the new one comes
        bool same = Mathf.Abs(want.Edge - _storm.Edge) < 0.01f;
        if (!same && _power <= 0f) (_storm, same) = (want, true);
        _power = Mathf.MoveToward(_power, same ? want.Power : 0f, (float)delta * 0.25f);

        bool seen = space || AuroraRules.Seen(_storm, magnetic);
        double seconds = SimClock.SimAt(Net.ClockSync.ServerNow);
        float power = seen ? _power * AuroraRules.Breath(seconds, night) : 0f;
        float dark = space ? 1f : Mathf.SmoothStep(0.45f, 1f, day.Night) * AuroraRules.Through(altitude > 5000 ? 0f : Snow.SnowService.Instance?.Today.Cloud ?? 0f);
        float show = power * dark;
        if (show <= 0.002f || Styles.StyleKit.SkyClosed && !space)
        {
            Show(0f);
            return;
        }

        var axes = _origin.EcefAxes;
        Vector3 World(EcefPos d) => new((float)FrameAxes.Dot(d, axes.X), (float)FrameAxes.Dot(d, axes.Y), (float)FrameAxes.Dot(d, axes.Z));
        var pole = World(MagZ);
        var toMagnetic = new Basis(World(MagX), World(MagY), pole).Transposed();
        // the eye on a round Earth: its own height over a ball of 6,371 km
        var at = axes.ToEcef(eye.X, eye.Y, eye.Z);
        double r = Math.Sqrt(FrameAxes.Dot(at, at)), km = 6371.0 + Math.Max(altitude, 1) / 1000.0;
        var eyeKm = new Vector3((float)(FrameAxes.Dot(at, MagX) / r * km), (float)(FrameAxes.Dot(at, MagY) / r * km), (float)(FrameAxes.Dot(at, MagZ) / r * km));
        // the sun only where a day side can be in view; on the ground the night has dimmed them already
        var sun = space && Globe.Present ? toMagnetic * Atmosphere.TrueSunWritten : Vector3.Zero;
        float time = (float)(seconds - Math.Floor(seconds / WrapSeconds) * WrapSeconds);
        Write(_skyMaterial, eyeKm, toMagnetic, time, sun);
        // a headset's two eyes share the dome map, and the lowest quality has only that one
        if (!space && !GameSettings.Cheap && !XR.XrSession.Active) WriteView(cam, eyeKm, toMagnetic, time);
        else StopView();
        // under water and out in space nothing mirrors them; else the lakes read the map whatever the sky shows
        if (!space) Write(_mapMaterial, eyeKm, toMagnetic, time, Vector3.Zero);
        if (space != _marched) _skyMaterial.SetShaderParameter(PMarched, (_marched = space).Value);
        var update = space ? SubViewport.UpdateMode.Disabled : SubViewport.UpdateMode.Always;
        if (_map.RenderTargetUpdateMode != update) _map.RenderTargetUpdateMode = update;
        Show(show * Styles.StyleKit.AuroraGain);

        float over = space ? 0f : AuroraRules.Overhead(_storm, magnetic);
        // green under them, a trace of red when they stand low
        var glow = new Vector3(0.10f, 1f, 0.42f) * over + new Vector3(0.10f, 0.012f, 0.03f) * (1f - over);
        var north = magnetic < 0 ? -pole : pole;
        var flat = new Vector3(north.X, 0f, north.Z);
        var toward = flat.LengthSquared() > 1e-6f ? flat.Normalized() : Vector3.Forward;
        Now = space ? Look.None : new Look(show, glow * show, (toward + Vector3.Up * Mathf.Lerp(0.25f, 1.4f, over)).Normalized());
    }

    private void Write(ShaderMaterial m, Vector3 eye, Basis toMagnetic, float time, Vector3 sun)
    {
        m.SetShaderParameter(PEye, eye);
        m.SetShaderParameter(PTo, toMagnetic);
        m.SetShaderParameter(PEdge, _storm.Edge);
        m.SetShaderParameter(PPower, 1f);   // how much of them shows is world_aurora, for the sky and the lakes alike
        m.SetShaderParameter(PTime, time);
        m.SetShaderParameter(PSun, sun);
    }

    /// <summary>How much of them shows; at 0 the quad and the map's drawing stop.</summary>
    private void Show(float share)
    {
        if (share <= 0f) Now = Look.None;
        if (share == _shown) return;
        _shown = share;
        RenderingServer.GlobalShaderParameterSet(GAurora, share);
        _quad.Visible = share > 0f;
        if (share > 0f) return;
        StopView();
        if (_map.RenderTargetUpdateMode != SubViewport.UpdateMode.Disabled) _map.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
    }
}
