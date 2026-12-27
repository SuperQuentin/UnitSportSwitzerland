using System;
using Godot;

namespace UnitSport.Styles;

/// <summary>
/// Sets the <c>world_cam_pos</c> shader global to the player's camera just before each frame is
/// drawn, after everything has moved, so it is never a frame stale (a floating-origin shift
/// would otherwise flip near trees to billboards for one frame).
///
/// <para>
/// The tree shaders measure their near/far handover from it rather than from
/// <c>CAMERA_POSITION_WORLD</c>, so every view agrees on which trees are 3D: a cockpit
/// mirror, the zoom bubble and, in the lit styles, the sun's shadow pass.
/// </para>
///
/// <para>
/// Inside a building the camera is 3 km down with the interiors, which put every tree seen out
/// through a doorway past the handover: a billboard through the portal, 3D seen directly. So
/// there it is carried up through the building's doorway first, to where the portal camera stands.
/// </para>
///
/// <para>
/// It also sets <c>world_lod_scale</c>, how much the camera zooms over the walking view
/// (<see cref="LodScale"/>, #1433), and carries a zoom step on to the visibility ranges
/// (<see cref="ZoomRanges"/>) and to the sun's shadow distance: zoomed, the 3D trees reach
/// range x zoom, and past the 400 m cascades they lost the shade their billboards draw.
/// </para>
/// </summary>
public partial class CameraGlobal : Node
{
    public CameraGlobal() => Name = "CameraGlobal";

    /// <summary>The world's origin: the camera's altitude is read through it (#1430 H3: in an anchor frame Y is not the altitude).</summary>
    public Core.WorldOrigin? Origin { get; set; }

    /// <summary>The drop per square metre last pushed (<see cref="Core.Curvature"/>), NaN before the first push.</summary>
    private float _curvature = float.NaN;

    /// <summary><c>--curvature 0</c>: the flat world, as before #187 (a picture to compare with main's).</summary>
    public override void _Ready()
    {
        if (Core.CmdArgs.Double("--curvature") is 0) Core.Curvature.Drawn = false;
    }

    public override void _EnterTree() => RenderingServer.FramePreDraw += Push;

    public override void _ExitTree() => RenderingServer.FramePreDraw -= Push;

    private static readonly StringName WorldCamPos = "world_cam_pos", WorldLodScale = "world_lod_scale",
        CurvatureParam = "world_curvature", CurveBlendParam = "world_curve_blend", GroundYParam = "world_ground_y",
        BaseFogMeta = "base_fog_density";

    /// <summary>A new ground haze for a style whose air changes with the weather, kept thinned by the camera's altitude (metres).</summary>
    public static void SetHaze(Godot.Environment env, float perMetre, double altitude)
    {
        env.SetMeta(BaseFogMeta, perMetre);
        env.FogDensity = perMetre * HazeAt(altitude, World.Globe.Present);
    }

    private float _groundY = float.NaN;
    private float _curveBlend = float.NaN, _fogScale = float.NaN;
    private Godot.Environment? _fogEnv;
    private float _pushedScale = 1f;

    // the sun whose shadow distance follows the zoom, and its own distance (a restyle makes a new sun)
    private DirectionalLight3D? _sun;
    private float _sunBase, _sunScale = 1f;

    private void Push()
    {
        if (GetViewport()?.GetCamera3D() is { } cam)
        {
            KeepSane(cam);
            var at = cam.GlobalPosition;
            if (Interiors.InteriorManager.Instance is { } interiors) at = interiors.ThroughNearestDoor(at);
            RenderingServer.GlobalShaderParameterSet(WorldCamPos, at);
            LodScale.Update(cam);
            // the step, not the value: NearTrees and the visibility ranges gather by the step, and
            // a tree the shader made 3D past their reach would be neither 3D nor a billboard
            if (LodScale.Step != _pushedScale)
            {
                _pushedScale = LodScale.Step;
                RenderingServer.GlobalShaderParameterSet(WorldLodScale, _pushedScale);
                Terrain.NearTrees.OnZoomStep();
            }
        }
        // the Earth's curvature in every world shader (#187), by the camera's height (#1430 H1): refraction
        // fades out from 5 to 20 km, the drop gives way to the exact sphere from 20 to 50 km. Pushed when it changes.
        var camera = GetViewport()?.GetCamera3D();
        double altitude = camera == null ? 0 : Origin?.AltitudeOf(camera.GlobalPosition) ?? camera.GlobalPosition.Y;
        // the earth world's geometry is round (#1512): only refraction's lift, and no sphere wrap
        bool round = Core.Curvature.RoundGeometry;
        float curvature = Core.Curvature.Drawn ? (float)Core.Curvature.CurvaturePerM2At(altitude, round) : 0f;
        if (curvature != _curvature)
        {
            _curvature = curvature;
            RenderingServer.GlobalShaderParameterSet(CurvatureParam, curvature);
        }
        float blend = Core.Curvature.Drawn ? (float)Core.Curvature.CurveBlendAt(altitude, round) : 0f;
        if (blend != _curveBlend)
        {
            _curveBlend = blend;
            RenderingServer.GlobalShaderParameterSet(CurveBlendParam, blend);
        }
        // where sea level is in world Y: 0, but in the Space regime (the origin rises with the camera, #1430 H3)
        float groundY = (float)-(Origin?.Alt0 ?? 0);
        if (groundY != _groundY)
        {
            _groundY = groundY;
            RenderingServer.GlobalShaderParameterSet(GroundYParam, groundY);
        }
        if (camera != null)
        {
            Climb(camera, altitude);
        }
        ZoomRanges.Tick();
        ScaleShadows();
    }

    /// <summary>
    /// High up (#1430 H1): the view reaches past the geometric horizon (√(2Rh + h²) + 200 km above 5 km),
    /// and the style's haze thins with the air, kept at a sixth so the edge of the terrain data stays
    /// in the haze until the globe (H4). Below 3 km nothing changes.
    /// </summary>
    /// <summary>Above this the near plane is altitude / 10,000 (100 m at 1,000 km).</summary>
    public const double RaisedNearFromM = 1_000_000;

    private float _baseNear = -1;
    /// <summary>The camera whose near plane is raised over <see cref="_baseNear"/>.</summary>
    private Camera3D? _raisedOn;

    /// <summary>The raised camera's near plane back to its own base.</summary>
    private void LowerRaised()
    {
        if (_baseNear >= 0 && _raisedOn != null && IsInstanceValid(_raisedOn)) _raisedOn.Near = _baseNear;
        _baseNear = -1;
        _raisedOn = null;
    }

    /// <summary>Unit axes at right angles (to 1e-3), turning the right way.</summary>
    private static bool Orthonormal(Basis m)
    {
        const float tol = 1e-3f;
        return Mathf.Abs(m.Column0.LengthSquared() - 1) < tol && Mathf.Abs(m.Column1.LengthSquared() - 1) < tol
            && Mathf.Abs(m.Column2.LengthSquared() - 1) < tol && Mathf.Abs(m.Column0.Dot(m.Column1)) < tol
            && Mathf.Abs(m.Column1.Dot(m.Column2)) < tol && Mathf.Abs(m.Column0.Dot(m.Column2)) < tol && m.Determinant() > 0;
    }

    /// <summary>
    /// The deepest far plane over the near plane the renderer takes (#1811). Godot builds the frustum's planes from the
    /// projection in floats: past ~1.7e7, (far + near) / (far - near) rounds to 1, the far plane's normal is zero, and the
    /// light culler fails every frame (<c>create_frustum_points</c>) with nothing drawn. 1e7 keeps a margin: a 5 mm door
    /// lens (<c>DoorPortals.DoorwayNear</c>) under a 160 km horizon was 3.2e7. <see cref="Climb"/> raises the near plane to it,
    /// and lowers it back with the rest of its raise.
    /// </summary>
    public const float MaxFarOverNear = 1e7f;
    private bool _saidDepth;

    /// <summary>The last transform of the drawn camera that was finite, and the camera it was.</summary>
    private Transform3D _lastSane = Transform3D.Identity;
    private Camera3D? _lastSaneOf;
    private bool _saidBroken;

    /// <summary>
    /// The drawn camera, sane for the renderer (#1811): a non-finite transform (back to its last finite one), a
    /// non-orthonormal basis, a near plane not over zero or a far plane not past it make the light culler fail every
    /// frame (<c>create_frustum_points</c>) and nothing draws. Logged the first time, put right every frame.
    /// </summary>
    private void KeepSane(Camera3D camera)
    {
        var t = camera.GlobalTransform;
        string? wrong = null;
        if (!t.IsFinite())
        {
            wrong = $"transform {t}";
            if (_lastSaneOf == camera) camera.GlobalTransform = _lastSane;
        }
        else if (!Orthonormal(t.Basis))
        {
            wrong = $"basis {t.Basis}";
            camera.GlobalTransform = t.Orthonormalized();
        }
        if (!(camera.Near > 0f && float.IsFinite(camera.Near)))
        {
            wrong ??= $"near plane {camera.Near}";
            camera.Near = 0.05f;
        }
        if (!(camera.Far > camera.Near * 2f && float.IsFinite(camera.Far)))
        {
            wrong ??= $"far plane {camera.Far} (near {camera.Near})";
            camera.Far = Mathf.Max(Core.GameSettings.Current.CameraFar, camera.Near * 1000f);
        }
        if (!float.IsFinite(camera.Fov) || camera.Fov <= 1f || camera.Fov >= 179f)
        {
            wrong ??= $"field of view {camera.Fov}";
            camera.Fov = 70f;
        }
        if (camera.GlobalTransform.IsFinite())
        {
            _lastSane = camera.GlobalTransform;
            _lastSaneOf = camera;
        }
        if (wrong != null && !_saidBroken)
        {
            _saidBroken = true;
            GD.PushWarning($"[camera] {camera.GetPath()} could not be drawn ({wrong}): put right (#1811)");
        }
    }

    /// <summary>
    /// True while something stands round the camera high up (#1854: Saturn's ring chunks, 40,000 km over its clouds), set
    /// by what draws it: the far plane comes back to the game's own and the near plane down with it (by altitude it was 4
    /// km, past every chunk). The bodies far off are shrunk to any far plane (<c>BodyGlobe</c>'s scaled space).
    /// </summary>
    public static Func<bool>? CloseContent { get; set; }

    /// <summary>The near plane is at least the camera's distance from the world's origin over this (#1497).</summary>
    public const float NearOfDistance = 200_000;

    private void Climb(Camera3D camera, double altitude)
    {
        // a doorway's lens holds the camera this frame (#1811): its 5 mm near plane and its far plane cut to match are
        // the lens's, put back once drawn. Taking that near plane as the camera's own and writing it back later, under
        // a 160 km far plane, was the user's "nothing renders, any camera, low down"
        if (Interiors.DoorPortals.LensHolds(camera) == null) Planes(camera, altitude);
        Haze(altitude);
    }

    /// <summary>The camera's far and near planes by its altitude and distance from the origin.</summary>
    private void Planes(Camera3D camera, double altitude)
    {
        float far = Core.GameSettings.Current.CameraFar;
        bool close = CloseContent?.Invoke() == true;
        if (altitude > 5_000 && !close) far = Mathf.Max(far, (float)(Core.Curvature.HorizonM(altitude) + 200_000));
        if (Mathf.Abs(camera.Far - far) > far * 0.01f) camera.Far = far;
        // past 1,000 km (the spectator only: the UFO and the shuttle fly lower) the near plane follows the
        // altitude: at 12,000 km a 17,400 km far over a 1 m near broke the light culler's frustum
        // (create_frustum_points) and nothing drew; nothing is that near the camera up there (#1430 H4).
        // Nearer in, it is kept off the floats' step where the camera stands (#1497): a turned Space anchor
        // has no vertical origin, so the camera is ~altitude up in world Y; at 300 km a float steps 3 cm and a
        // 0.08 m near plane's corners fell within a few steps of the eye: the frustum degenerated and nothing
        // drew, the shuttle 50 m ahead included. 1/200,000 of its distance from the origin: 2 m at 400 km.
        float floor = camera.GlobalPosition.Length() / NearOfDistance;
        float raised = Mathf.Max(altitude > RaisedNearFromM && !close ? (float)(altitude / 10_000) : 0f, floor);
        // and never so near under the far plane that the frustum's planes degenerate (#1811)
        float deepest = camera.Far / MaxFarOverNear;
        if (deepest > raised)
        {
            raised = deepest;
            if (!_saidDepth && camera.Near < deepest)
            {
                _saidDepth = true;
                GD.PushWarning($"[camera] {camera.GetPath()}: near {camera.Near} m under a {camera.Far} m far plane is past what the renderer draws: raised to {deepest} m (#1811)");
            }
        }
        // the base belongs to the camera it was raised on (#1811): the spectator's 1 m went onto the body's camera
        // at the switch, and the spectator kept its raised plane for its next turn
        if (_raisedOn != camera) LowerRaised();
        if (raised > (_baseNear >= 0 ? _baseNear : camera.Near))
        {
            if (_baseNear < 0) { _baseNear = camera.Near; _raisedOn = camera; }
            if (Mathf.Abs(camera.Near - raised) > raised * 0.05f) camera.Near = raised;
        }
        else if (_baseNear >= 0) LowerRaised();
    }

    /// <summary>The style's haze by the camera's altitude.</summary>
    private void Haze(double altitude)
    {
        float scale = HazeAt(altitude, World.Globe.Present);
        if (GetViewport()?.FindWorld3D()?.Environment is not { } env || (scale == _fogScale && env == _fogEnv)) return;
        _fogScale = scale;
        _fogEnv = env;   // a restyle hands over a new one: its own ground haze is the base
        if (!env.HasMeta(BaseFogMeta)) env.SetMeta(BaseFogMeta, env.FogDensity);
        env.FogDensity = (float)env.GetMeta(BaseFogMeta) * scale;
    }

    /// <summary>
    /// The style's haze at a camera height, as a share of the ground's: 1 to 3 km, then thinning with
    /// the air, never under a sixth while it has to hide the edge of the data. With the globe drawn
    /// past that edge (#1430 H4) nothing needs hiding, and it thins on: depth fog counts distance, not
    /// air, so a sixth of it over the hundreds of kilometres seen from orbit drew a white wall.
    /// </summary>
    public static float HazeAt(double altitude, bool globe = false) =>
        altitude <= 3_000 ? 1f : globe
            // with the globe the air's own shell takes over the haze: thinned by e every 2 km, near the
            // aerosols' own 1.2 km (atmosphere.gdshader's H_M), as a clear day looks from a few km up. At 5 km
            // a climb through 6-20 km went all but blank, and a landing from space saw no ground up to 10 km (#1528)
            ? Mathf.Exp(-(float)(altitude - 3_000) / 2_000f)
            : Mathf.Max(1f / 6f, Mathf.Exp(-(float)(altitude - 3_000) / 10_000f));

    private void ScaleShadows()
    {
        var sun = World.DayNight.Instance?.Sun;
        if (sun != _sun)
        {
            _sun = sun;
            _sunScale = 1f;
            if (sun != null) _sunBase = sun.DirectionalShadowMaxDistance;
        }
        if (_sun == null || !IsInstanceValid(_sun) || _sunScale == LodScale.Step) return;
        _sunScale = LodScale.Step;
        _sun.DirectionalShadowMaxDistance = _sunBase * _sunScale;
    }
}
