using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// <c>--paintcheck --world flat[,dir]</c> (#2408): the paint arena's body played from <see cref="PaintIntent"/>s, no keys. It paints the
/// ground by holding the trigger while walking, swims faster than it runs and slower off paint, refills in 3 s swimming and 10 s standing,
/// climbs a painted wall of the high lane and lands on top, cannot climb a bare wall, is slowed and hurt by enemy paint but not below 40,
/// bursts a dummy in 3 near and 4 far hits, is splatted by the shooting dummy and respawns protected on the platform, cannot jump up onto a
/// spawn platform, and walks every ramp. Waits for events, never a fixed time. Windowed with <c>,dir</c> it also takes pictures into
/// <c>dir</c>. Prints <c>[paintcheck] RESULT: ok</c> and exits non-zero on a failure.
/// </summary>
public partial class PaintCheck : Node3D
{
    public static bool Requested => CmdArgs.FlagWithShot("--paintcheck").Requested;

    private const float ArenaY = 100f;
    private readonly string? _shotDir = CmdArgs.FlagWithShot("--paintcheck").Shot;
    private readonly bool _headless = DisplayServer.GetName() == "headless";
    private ArenaNode _arena = null!;
    private FootPlayer _me = null!;
    private PaintPlay _play = null!;
    private int _failed;
    private Vector2 _move;
    private float _yaw, _pitch;
    private bool _jump, _dive, _fire, _charge;

    private static void Log(string what) => GD.Print($"[paintcheck] {what}");

    private void Expect(bool ok, string what)
    {
        if (ok) Log($"ok   {what}");
        else
        {
            _failed++;
            GD.PrintErr($"[paintcheck] FAIL {what}");
        }
    }

    private static string F(float v) => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

    public override void _Ready()
    {
        MouseCapture.Disabled = true;
        if (GetParent()?.GetNodeOrNull<DirectionalLight3D>("Sun") is { } sun)
        {
            sun.ShadowEnabled = true;
            sun.LightEnergy = 0.8f;
            sun.ShadowBias = 0.05f;
            sun.ShadowNormalBias = 1.5f;
            sun.DirectionalShadowMaxDistance = 90f;
            sun.RotationDegrees = new Vector3(-52, -35, 0);
        }
        _arena = ArenaNode.Create(ArenaLayout.Dorfplatz());
        AddChild(_arena);
        _arena.Position = new Vector3(0, ArenaY, 0);
        // --paintturn deg: the arena stands turned (a peer's world has any yaw); every result must stay what it is unturned
        _arena.RotationDegrees = new Vector3(0, CmdArgs.Float("--paintturn") ?? 0f, 0);
        _me = new FootPlayer { Name = "Player" };
        AddChild(_me);
        _me.GlobalPosition = _arena.ToWorld(_arena.Layout.SpawnsA[0].Position) + Vector3.Up * 0.3f;
        _me.DebugLaunch(_me.GlobalPosition, Vector3.Zero);
        _play = PaintPlay.Attach(_me, _arena);
        _play.Controls = () => new PaintIntent(_move, _yaw, _pitch, _jump, _dive, _fire, _charge);
        _ = Run();
    }

    // ---- helpers -------------------------------------------------------------------------------------------------

    private async Task Tick(int n = 1)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private async Task Wait(double seconds)
    {
        double until = GameClock.Now + seconds;
        while (GameClock.Now < until) await Tick();
    }

    /// <summary>Waits for <paramref name="cond"/> (polled every tick) up to <paramref name="max"/> game seconds; the seconds it took, or -1.</summary>
    private async Task<double> Until(Func<bool> cond, double max)
    {
        double t0 = GameClock.Now;
        while (GameClock.Now - t0 < max)
        {
            if (cond()) return GameClock.Now - t0;
            await Tick();
        }
        return cond() ? GameClock.Now - t0 : -1;
    }

    private Vector3 Local => _arena.ToLocal(_me.GlobalPosition);

    private void Idle() { _move = Vector2.Zero; _jump = _dive = _fire = _charge = false; }

    /// <summary>Stands the player on <paramref name="local"/> (arena-local feet), facing <paramref name="yaw"/>, still, and waits for it to settle on the floor.</summary>
    private async Task Place(Vector3 local, float yaw, float pitch = 0f, bool fresh = true)
    {
        Idle();
        _yaw = yaw; _pitch = pitch;
        _me.PaintPlace(_arena.ToWorld(local) + Vector3.Up * 0.05f, yaw);
        await Tick(2);
        await Until(() => _me.IsOnFloor(), 3);
        await Tick(2);
        if (fresh) _play.Vitals.Respawn();
        await Tick();
    }

    private static float YawTo(Vector3 d) => MathF.Atan2(-d.X, -d.Z);
    private static float PitchTo(Vector3 d) => MathF.Atan2(d.Y, MathF.Sqrt(d.X * d.X + d.Z * d.Z));

    private void AimAt(Vector3 localTarget)
    {
        var d = localTarget - (Local + Vector3.Up * (_me.PaintDiving ? 0.4f : 1.45f));
        _yaw = YawTo(d);
        _pitch = PitchTo(d);
    }

    private void Strip(Vector3 from, Vector3 to, float radius, PaintTeam team)
    {
        float len = (to - from).Length();
        for (float s = 0; s <= len + 0.01f; s += radius * 0.9f)
            _arena.Paint(Splat.At(from.Lerp(to, len < 0.01f ? 0f : s / len), radius, team, (ushort)(1000 + (int)(s * 10))));
    }

    private float Speed => MathX.FlatLength(_me.PaintVelocity);

    private async Task Shot(string name, float settle = 0.5f)
    {
        if (_shotDir == null || _headless) return;
        await Wait(settle);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Directory.CreateDirectory(_shotDir);
        string file = Path.Combine(_shotDir, $"{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(file);
        Log($"wrote {file}");
    }

    /// <summary>A picture from a camera of the check's own (eye height over the paint), then back to the player's view.</summary>
    private async Task ShotFrom(string name, Vector3 localAt, Vector3 localLook, float fov = 70f)
    {
        if (_shotDir == null || _headless) return;
        var cam = new Camera3D { Fov = fov, Far = 300f };
        AddChild(cam);
        cam.GlobalPosition = _arena.ToWorld(localAt);
        cam.LookAt(_arena.ToWorld(localLook), Vector3.Up);
        cam.MakeCurrent();
        await Tick(3);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Directory.CreateDirectory(_shotDir);
        string file = Path.Combine(_shotDir, $"{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(file);
        Log($"wrote {file}");
        _me.CameraOrNull?.MakeCurrent();
        cam.QueueFree();
    }

    // ---- the run ---------------------------------------------------------------------------------------------------

    private async Task Run()
    {
        await Until(() => _me.IsOnFloor(), 5);
        await Tick(5);
        try
        {
            string? only = CmdArgs.Value("--paintonly");   // a stage or two by name while tuning: --paintonly dummies,shooter
            bool On(string name) => only == null || ("," + only + ",").Contains("," + name + ",");
            if (On("spawn")) await Spawn();
            if (On("paint")) await PaintsTheGround();
            if (On("swim")) await RunsAndSwims();
            if (On("refill")) await Refills();
            if (On("climb")) await Climbs();
            if (On("climb") || On("climbcam")) await ClimbCamera();
            if (only != null && On("hands")) await Hands();
            if (only != null && On("diveframes")) await DiveFrames();
            if (On("camera")) await Camera();
            if (On("aim")) await Aim();
            if (only != null && On("shoulder")) await ShoulderPictures();
            if (On("dive")) await DiveNeedsPaint();
            if (On("shootdive")) await ShootFromDive();
            if (On("wall")) await JumpAndWall();
            if (On("enemy")) await EnemyPaint();
            if (On("dummies")) await Dummies();
            if (On("charge")) await ChargedShot();
            if (On("grip")) await Grip();
            if (On("shooter")) await ShooterSplatsAndRespawn();
            if (On("jump")) await CannotJumpOntoPlatforms();
            if (On("ramps")) await Ramps();
            if (only != null && On("perf")) await Perf();
        }
        catch (Exception e)
        {
            _failed++;
            GD.PrintErr($"[paintcheck] FAIL exception {e}");
        }
        Idle();
        GD.Print(_failed == 0 ? "[paintcheck] RESULT: ok" : $"[paintcheck] RESULT: FAILED {_failed}");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }

    private async Task Spawn()
    {
        var p = Local;
        Expect(p.X < -18f && MathF.Abs(p.Y - 1.5f) < 0.2f && _me.IsOnFloor(), $"starts on spawn A's platform ({F(p.X)}, {F(p.Y)}, {F(p.Z)})");
        Expect(!_me.PaintDiving && _play.Vitals.Alive && _play.Vitals.Tank >= 99.9f, "standing, alive, a full tank");
        await Task.CompletedTask;
    }

    private async Task PaintsTheGround()
    {
        await Place(new Vector3(-21f, 1.5f, -0.5f), -MathF.PI / 2, -0.45f);
        int before = _arena.Grid.Count(PaintTeam.A);
        float tank = _play.Vitals.Tank;
        _move = new Vector2(0, -1);
        _fire = true;
        bool shot = false;
        double t = await Until(() => Local.X > -13f, 12);
        Expect(t > 0, $"walks 8 m firing in {F((float)t)} s");
        float speedFiring = Speed;
        Expect(speedFiring < 4.2f, $"slower while firing ({F(speedFiring)} m/s, 3.8 expected)");
        if (!shot) { await Shot("fire_hud"); shot = true; }
        await Until(() => Local.X > -10.5f, 6);
        _fire = false;
        _move = Vector2.Zero;
        await Tick(10);
        int painted = _arena.Grid.Count(PaintTeam.A) - before;
        Expect(painted > 150, $"a held burst paints the floor ({painted} cells of team A)");
        // a continuous path: every half metre of the walked line is own paint
        int gaps = 0, samples = 0;
        for (float x = -16.5f; x <= -12.5f; x += 0.5f)
        {
            samples++;
            if (_arena.Grid.Near(new Vector3(x, 0.02f, -0.5f), Vector3.Up, 0.1f, out _) != PaintTeam.A) gaps++;
        }
        Expect(gaps == 0, $"the path is continuous ({gaps} gaps in {samples} samples)");
        Expect(_play.Vitals.Tank < tank - 10f && _play.ShotsFired >= 10, $"the tank went down ({F(tank)} to {F(_play.Vitals.Tank)}, {_play.ShotsFired} shots)");
        await ShotFrom("wet_paint_eye", new Vector3(-16.4f, 0.55f, -0.5f), new Vector3(-10f, 0.15f, -0.7f));
        await ShotFrom("wet_paint_eye_high", new Vector3(-17.5f, 1.6f, 1.4f), new Vector3(-10f, 0f, -0.5f));
    }

    private async Task RunsAndSwims()
    {
        // a long own-paint strip along +Z on the east side, a bare floor after it
        Strip(new Vector3(16.5f, 0f, -8f), new Vector3(16.5f, 0f, 0f), 1.2f, PaintTeam.A);
        await Place(new Vector3(16.5f, 0f, -8.2f), MathF.PI);
        _move = new Vector2(0, -1);
        float peakRun = 0f;
        await Until(() => { peakRun = MathF.Max(peakRun, Speed); return Local.Z > -5.5f; }, 5);
        Expect(MathF.Abs(peakRun - 5f) < 0.3f, $"runs at 5 m/s (peak {F(peakRun)})");
        await Place(new Vector3(16.5f, 0f, -8.2f), MathF.PI);
        _dive = true;
        _move = new Vector2(0, -1);
        float peakSwim = 0f;
        bool bumpSeen = false;
        await Until(() => { peakSwim = MathF.Max(peakSwim, Speed); return Local.Z > -4.5f; }, 5);
        Expect(_me.PaintDiving && _me.PaintInPaint, "dive on own paint: a swimmer in paint");
        Expect(peakSwim > 8.5f && peakSwim > peakRun * 1.5f, $"swims faster than it runs ({F(peakSwim)} against {F(peakRun)} m/s)");
        bumpSeen = _play.BumpVisible;
        Expect(bumpSeen, "above 3 m/s only a bump shows in paint");
        await Shot("swim_bump", 0.0f);
        // leaving paint: the speed is kept for a moment, then the marmot walks at 2 m/s in plain sight
        await Until(() => !_me.PaintInPaint && Local.Z > 0f, 3);
        float leaving = Speed;
        Expect(leaving > 5f, $"leaves paint with its speed ({F(leaving)} m/s)");
        await Shot("marmot_off_paint", 0.35f);
        await Until(() => Speed < 2.3f, 3);
        Expect(Speed < 2.3f && Speed > 1.5f, $"then walks at about 2 m/s off paint ({F(Speed)})");
        Expect(_me.PaintDiving && !_me.PaintInPaint, "a visible marmot off paint");
        _dive = false;
        await Until(() => !_me.PaintDiving, 2);
        Expect(!_me.PaintDiving, "releasing dive pops up (room above)");
        // a pop-up shoots within 0.1 s
        _fire = true;
        long shots = _play.ShotsFired;
        await Until(() => _play.ShotsFired > shots, 0.5);
        Expect(_play.ShotsFired > shots, "shooting is ready right after the pop-up");
        _fire = false;
        Idle();
    }

    private async Task Refills()
    {
        // swimming: 60 missing, 3 s for a whole tank
        Strip(new Vector3(16.5f, 0f, -8f), new Vector3(16.5f, 0f, -1f), 1.2f, PaintTeam.A);
        await Place(new Vector3(16.5f, 0f, -6f), MathF.PI);
        _play.Vitals.Drain(60f);
        _dive = true;
        double swim = await Until(() => _play.Vitals.Tank >= 99.9f, 6);
        Expect(swim > 1.4 && swim < 2.4, $"a swimming refill of 60 takes {F((float)swim)} s (1.8 expected, 3 for all)");
        _dive = false;
        await Until(() => !_me.PaintDiving, 2);
        // standing, off paint: 10 s for all
        await Place(new Vector3(7f, 0f, -8.5f), MathF.PI);
        _play.Vitals.Drain(60f);
        double stand = await Until(() => _play.Vitals.Tank >= 99.9f, 12);
        Expect(stand > 5f && stand < 7.5f, $"a standing refill of 60 takes {F((float)stand)} s (6 expected, 10 for all)");
        // not while firing
        _play.Vitals.Drain(30f);
        float held = _play.Vitals.Tank;
        _fire = true;
        _pitch = 0.2f;
        await Wait(1.0);
        Expect(_play.Vitals.Tank <= held, $"no refill while firing ({F(held)} then {F(_play.Vitals.Tank)})");
        _fire = false;
    }

    private async Task Climbs()
    {
        // the high lane's west end wall (x = -22, facing -X), painted to the top; the floor in front of it is 2 m of corridor
        foreach (float y in new[] { 0.4f, 1.5f, 2.6f })
            _arena.Paint(Splat.At(new Vector3(-22.05f, y, -14f), 2.4f, PaintTeam.A, (ushort)(40 + (int)(y * 10))));
        Strip(new Vector3(-24f, 0f, -14f), new Vector3(-22.6f, 0f, -14f), 1.0f, PaintTeam.A);   // a dive needs paint under the feet
        await Place(new Vector3(-23.2f, 0f, -14f), -MathF.PI / 2);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        bool grabbed = await Until(() => _me.PaintClimbing, 2) >= 0;
        Expect(grabbed, "swimming into a painted wall climbs it");
        if (grabbed)
        {
            await Until(() => Local.Y > 1.2f, 2);
            await Shot("climb_cover_behind", 0.0f);
            Expect(CamDistance() is > 0f and < 2.6f, $"with cover 2 m behind the camera shortens ({F(CamDistance())} m), not through it");
            double maxSide = 0, minX = 99;
            float lastY = Local.Y;
            bool regressed = false;
            double top = await Until(() =>
            {
                var l = Local;
                maxSide = Math.Max(maxSide, Math.Abs(l.Z + 14f));
                minX = Math.Min(minX, l.X);
                if (l.Y < lastY - 0.05f && _me.PaintClimbing) regressed = true;
                lastY = l.Y;
                return _me.IsOnFloor() && l.Y > 2.9f;
            }, 4);
            var p = Local;
            Expect(top > 0 && p.X > -22.2f && MathF.Abs(p.Y - 3f) < 0.15f, $"hops over the top and lands on the high lane ({F(p.X)}, {F(p.Y)}) in {F((float)top)} s");
            Expect(!regressed, "no jitter on the way up (never slid down)");
            Expect(minX > -24.1, $"stayed in the corridor ({F((float)minX)})");
            Expect(Speed > 1f || top > 0, $"keeps going on top ({F(Speed)} m/s)");
            await Shot("high_lane", 0.9f);
        }
        _move = Vector2.Zero;
        _dive = false;
        await Until(() => !_me.PaintDiving, 2);

        // a wall that is not painted: the east end wall of the other high lane
        Strip(new Vector3(24f, 0f, 14f), new Vector3(23.3f, 0f, 14f), 0.9f, PaintTeam.A);   // not up to the wall: its face stays bare
        await Place(new Vector3(23.2f, 0f, 14f), MathF.PI / 2);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        await Wait(1.5);
        Expect(!_me.PaintClimbing && Local.Y < 0.5f, $"cannot climb an unpainted wall (y {F(Local.Y)})");
        _move = Vector2.Zero;
        _dive = false;
        await Until(() => !_me.PaintDiving, 2);

        // losing the paint under you drops you: a wall painted low only
        _arena.Paint(Splat.At(new Vector3(22.05f, 0.4f, 14f), 1.6f, PaintTeam.A, 77));
        await Place(new Vector3(23.2f, 0f, 14f), MathF.PI / 2);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        await Until(() => _me.PaintClimbing, 2);
        double fell = await Until(() => !_me.PaintClimbing, 3);
        Expect(fell > 0 && Local.Y < 2.4f, $"climbing stops where the paint does (y {F(Local.Y)})");
        _move = Vector2.Zero;
        _dive = false;
        await Until(() => !_me.PaintDiving, 3);
    }

    private float CamDistance() => _me.CameraOrNull is { } c && c.IsInsideTree() ? (c.GlobalPosition - (_me.GlobalPosition + Vector3.Up * 0.3f)).Length() : -1f;

    /// <summary>A wall with open ground behind it (a stall's west face): the camera backs off, shows the top, and never jumps.</summary>
    private async Task ClimbCamera()
    {
        for (float y = 0.4f; y <= 2.0f; y += 0.8f)
            _arena.Paint(Splat.At(new Vector3(-13.55f, y, -10.2f), 1.6f, PaintTeam.A, (ushort)(90 + (int)(y * 10))));
        Strip(new Vector3(-17f, 0f, -10.2f), new Vector3(-13.6f, 0f, -10.2f), 1.2f, PaintTeam.A);
        await Place(new Vector3(-16.5f, 0f, -10.2f), -MathF.PI / 2);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        bool grabbed = await Until(() => _me.PaintClimbing, 3) >= 0;
        Expect(grabbed, "the stall's painted west face can be climbed");
        if (!grabbed || _me.CameraOrNull == null || !_me.CameraOrNull.IsInsideTree())
        {
            Log("no camera in this run: the camera checks are skipped");
            _move = Vector2.Zero; _dive = false;
            return;
        }
        float maxJump = 0f, maxDist = 0f;
        // The camera moves when a frame is drawn: a slow run draws one every 6 to 8 physics ticks (125 ms), and its eased move over all of
        // them read as a jump. The check drives it itself, one step of 1/60 s a tick, so the limit below means the same on any machine.
        float dt = 1f / Engine.PhysicsTicksPerSecond;
        _me.CameraByCheck = true;
        // the camera's step relative to the body's own (the body snaps to the wall on the grab; the camera must not add to it)
        var last = _me.CameraOrNull.GlobalPosition - _me.GlobalPosition;
        void Track()
        {
            _me.CheckCameraStep(dt);
            var c = _me.CameraOrNull!.GlobalPosition - _me.GlobalPosition;
            float step = (c - last).Length();
            if (step > 0.2f) Log($"  camera moved {F(step)} m against the body at {Local}, climbing {_me.PaintClimbing}, dist {F(CamDistance())}, arm {_me.DebugArm}");
            maxJump = MathF.Max(maxJump, step);
            last = c;
            if (_me.PaintClimbing && Local.Y > 0.9f) maxDist = MathF.Max(maxDist, CamDistance());
        }
        await Until(() => { Track(); return Local.Y > 0.9f; }, 3);
        Log($"mid: {Local} climbing {_me.PaintClimbing}");
        await Shot("climb_mid", 0.0f);
        last = _me.CameraOrNull.GlobalPosition - _me.GlobalPosition;
        await Until(() => { Track(); return Local.Y > 1.55f; }, 3);
        await Shot("climb_lip", 0.0f);
        last = _me.CameraOrNull.GlobalPosition - _me.GlobalPosition;
        double done = await Until(() => { Track(); return _me.IsOnFloor() && Local.Y > 1.9f; }, 4);
        Log($"end: {Local} climbing {_me.PaintClimbing} floor {_me.IsOnFloor()} vel {_me.PaintVelocity}");
        Expect(done > 0, $"climbs onto the stall ({F((float)done)} s)");
        Expect(maxDist > 3.3f, $"camera backs off the wall while climbing with room behind (up to {F(maxDist)} m from the body)");
        Expect(maxJump < 0.3f, $"no camera jump from the grab to the landing (largest step against the body {F(maxJump)} m in a physics frame)");
        // after landing the camera eases back, still without a jump
        float after = 0f;
        _move = Vector2.Zero;
        double t0 = GameClock.Now;
        while (GameClock.Now - t0 < 1.5)
        {
            await Tick();
            _me.CheckCameraStep(dt);
            var c = _me.CameraOrNull!.GlobalPosition - _me.GlobalPosition;
            after = MathF.Max(after, (c - last).Length());
            last = c;
        }
        _me.CameraByCheck = false;
        Expect(after < 0.45f, $"and eases back after the lip (largest step {F(after)} m)");
        _dive = false;
        await Until(() => !_me.PaintDiving, 2);
    }

    private async Task EnemyPaint()
    {
        Strip(new Vector3(16.5f, 0f, 3.5f), new Vector3(16.5f, 0f, 8.5f), 1.5f, PaintTeam.B);
        await Place(new Vector3(16.5f, 0f, 1.9f), MathF.PI);
        // walking in: slowed to 2 m/s
        _move = new Vector2(0, -1);
        float peak = 0f;
        await Until(() => _me.PaintOnEnemy, 3);
        await Wait(0.3);
        peak = Speed;
        Expect(_me.PaintOnEnemy && peak < 2.3f, $"enemy paint slows to about 2 m/s ({F(peak)})");
        _move = Vector2.Zero;
        // no diving in it
        _dive = true;
        await Wait(0.3);
        Expect(!_me.PaintDiving, "no diving in enemy paint");
        _dive = false;
        float h0 = _play.Vitals.Health;
        double t = await Until(() => _play.Vitals.Health <= 40.2f, 10);
        Expect(t > 0, $"it hurts down to 40 (health {F(_play.Vitals.Health)} after {F((float)t)} s from {F(h0)})");
        await Wait(2.0);
        Expect(_play.Vitals.Health >= 39.9f, $"but never below 40 ({F(_play.Vitals.Health)})");
        // out of it, unhurt for 3 s, health comes back
        await Place(new Vector3(17.5f, 0f, -3f), 0f, 0f, fresh: false);
        double heal = await Until(() => _play.Vitals.Health >= 99.9f, 10);
        Expect(heal > 0, $"health refills out of it ({F((float)heal)} s)");
    }

    // ---- both palms on the marker's two grips, at every aim pitch and in every pose (#2408) ------------------------------

    private async Task Grip()
    {
        // the maths alone: the gait at ten phases of a run, the standing gait and the air pose, three pitches
        float worst = 0f;
        string where = "";
        foreach (float deg in new[] { -50f, 0f, 50f })
        {
            var (g, f) = PaintGrip.Sockets(deg * MathF.PI / 180f);
            var arms = new UnitSport.Avatar.HumanMeshBuilder.GripArms(PaintGrip.Snap(g), PaintGrip.Snap(f));
            for (int i = 0; i < 12; i++)
            {
                foreach (var (name, speed, pose) in new (string, float, UnitSport.Avatar.HumanPose?)[] { ("idle", 0f, null), ("run", 6f, null), ("jump", 0f, UnitSport.Avatar.HumanPose.Running) })
                {
                    var (r, l) = UnitSport.Avatar.HumanMeshBuilder.FistCentres(speed, i / 12f, pose, arms);
                    float miss = MathF.Max((r - arms.Right).Length(), (l - arms.Left).Length());
                    if (miss > worst) { worst = miss; where = $"{name} at {deg} deg, phase {i}/12"; }
                }
            }
        }
        Expect(worst < 0.04f, $"both fists on the marker's two grips in idle, run and jump at -50, 0 and +50 degrees (worst miss {F(worst * 100f)} cm, {where})");

        // in the game: the figure's own pose and state, driven through its input
        var states = new (string Name, Action Set)[]
        {
            ("idle", () => { }),
            ("run", () => _move = new Vector2(0, -1)),
            ("fire", () => _fire = true),
            ("charge", () => _charge = true),
            ("jump", () => { }),
        };
        await Place(new Vector3(-21f, 1.5f, 0f), -MathF.PI / 2);
        foreach (var (name, set) in states)
        {
            foreach (float deg in new[] { -50f, 0f, 50f })
            {
                Idle();
                _pitch = deg * MathF.PI / 180f;
                await Wait(0.3);
                set();
                if (name == "jump") { _jump = true; await Tick(); _jump = false; await Wait(0.2); }
                else await Wait(0.45);
                var rep = _me.PaintFistReport();
                Expect(rep is { } x && x.Miss < 0.04f, $"{name} at {deg} degrees: both palms on the marker's grips ({(rep is { } y ? F(y.Miss * 100f) + " cm" : "no grip")}, figure pose {_me.PoseKind})");
                await Until(() => _me.IsOnFloor(), 2);
            }
        }
        Log($"DBG visual {_me.Visual!.Transform} sockets {PaintGrip.Sockets(0f)} rotY {_me.Rotation.Y}");
        Log($"DBG marker {_play.MarkerNode.Transform} aabb {PaintMeshes.Marker().GetAabb()} tank {PaintMeshes.Tank().GetAabb()} global marker {_play.MarkerNode.GlobalPosition} me {_me.GlobalPosition} meFwd {-_me.GlobalBasis.Z} visualFwd {-_me.Visual!.GlobalBasis.Z}");
        Idle();
        _pitch = 0f;
    }

    // ---- the marker in the hands: close-ups for a person to look at (windowed, `--paintonly hands`) ------------------

    private async Task HandsShots(string pose, bool moving = false, string? only = null)
    {
        // a runner is where it will be when the picture is taken
        var feet = moving ? Local + (new Basis(Vector3.Up, _me.Rotation.Y) * Vector3.Forward) * (Speed * 0.1f) : Local;
        var turn = new Basis(Vector3.Up, _me.Rotation.Y);
        var f = turn * Vector3.Forward;
        var r = turn * Vector3.Right;
        var chest = feet + Vector3.Up * 1.1f + f * 0.15f;
        if (only is null or "right") await ShotFrom($"hands_{pose}_right", feet + Vector3.Up * 1.2f + r * 1.5f + f * 0.7f, chest, 62f);
        if (only is null or "left") await ShotFrom($"hands_{pose}_left", feet + Vector3.Up * 1.2f - r * 1.5f + f * 0.7f, chest, 62f);
        if (only is null or "front") await ShotFrom($"hands_{pose}_front", feet + Vector3.Up * 1.35f + f * 1.7f + r * 0.4f, chest, 62f);
    }

    private async Task Hands()
    {
        if (_shotDir == null || _headless) { Log("hands: needs a window and a picture directory"); return; }
        await Place(new Vector3(-21f, 1.5f, 0f), -MathF.PI / 2);   // a spawn platform: open air all round
        await Wait(0.8);
        await HandsShots("idle");
        {
            // the marker alone, to judge its own shape
            _me.Visual!.Visible = false;
            var fe = Local; var tu = new Basis(Vector3.Up, _me.Rotation.Y); var rr = tu * Vector3.Right; var ff = tu * Vector3.Forward;
            await ShotFrom("hands_marker_alone", fe + Vector3.Up * 1.3f + rr * 1.2f + ff * 0.2f, fe + Vector3.Up * 1.25f + ff * 0.3f, 50f);
            _me.Visual!.Visible = true;
        }
        foreach (var view in new[] { "right", "left", "front" })
        {
            // a fresh run for each picture, from the platform's far end, so the runner stays in the same place for the lens
            await Place(new Vector3(-21f, 1.5f, 0f), -MathF.PI / 2);
            _move = new Vector2(0, -1);
            await Wait(0.55);
            await HandsShots("run", true, view);
            _move = Vector2.Zero;
        }
        _move = Vector2.Zero;
        await Wait(0.5);
        _fire = true;
        await Wait(0.35);
        await HandsShots("fire");
        _fire = false;
        _charge = true;
        await Wait(0.7);
        await HandsShots("charge");
        _charge = false;
        await Wait(0.6);
        _pitch = 0.8f;
        _fire = true;
        await Wait(0.5);
        await HandsShots("up");
        _pitch = -0.7f;
        await Wait(0.5);
        await HandsShots("down");
        _fire = false;
        _pitch = 0f;
        await Wait(0.4);
        foreach (var view in new[] { "right", "left", "front" })
        {
            // a fresh jump for each picture, taken near its top
            await Place(new Vector3(-21f, 1.5f, 0f), -MathF.PI / 2);
            await Wait(0.3);
            _jump = true;
            await Tick();
            _jump = false;
            await Wait(0.2);
            await HandsShots("jump", false, view);
        }
        Idle();

        // the game's own camera from behind the shoulder: idle, firing, charging, aiming up and down
        await Place(new Vector3(-21f, 1.5f, 0f), -MathF.PI / 2);
        await Wait(0.6);
        await Shot("grip_shoulder_idle", 0.1f);
        _fire = true;
        await Wait(0.3);
        await Shot("grip_shoulder_fire", 0f);
        _fire = false;
        _charge = true;
        await Wait(0.75);
        await Shot("grip_shoulder_charge", 0f);
        _charge = false;
        await Wait(0.5);
        _pitch = 0.6f;
        await Wait(0.5);
        await Shot("grip_shoulder_up", 0f);
        _pitch = -0.5f;
        await Wait(0.5);
        await Shot("grip_shoulder_down", 0f);
        _pitch = 0f;
        _move = new Vector2(0, -1);
        await Wait(0.5);
        await Shot("grip_shoulder_run", 0f);
        Idle();
    }

    // ---- the dive's pictures as frame sequences (windowed, `--fixed-fps 60 --paintonly diveframes`) -----------------------

    private async Task Frames(string name, int count, Func<(Vector3 At, Vector3 Look)> cam, Action? each = null)
    {
        for (int i = 0; i < count; i++)
        {
            var (at, look) = cam();
            await ShotFrom($"{name}_{i:00}", at, look, 50f);
            each?.Invoke();
        }
    }

    private async Task DiveFrames()
    {
        if (_shotDir == null || _headless) { Log("diveframes: needs a window and a picture directory"); return; }
        _arena.Grid.Clear();
        _arena.Paint(Splat.At(new Vector3(16.5f, 0f, -4f), 3.2f, PaintTeam.A, 3));
        Strip(new Vector3(16.5f, 0f, -8f), new Vector3(16.5f, 0f, 1f), 1.4f, PaintTeam.A);
        (Vector3, Vector3) Side() { var f = Local; return (f + new Vector3(2.4f, 0.9f, 0f), f + Vector3.Up * 0.25f); }
        // 1. going under: a standing player dives
        await Place(new Vector3(16.5f, 0f, -6f), MathF.PI);
        await Wait(0.5);
        await Frames("dive_enter_a", 1, Side);
        _dive = true;
        await Frames("dive_enter", 7, Side);
        // 2. swimming straight, then turning, in sight of a camera that follows at a distance
        _move = new Vector2(0, -1);
        await Wait(0.15);
        await Frames("dive_swim", 6, () => { var f = Local; return (f + new Vector3(2.6f, 1.2f, 0.8f), f + Vector3.Up * 0.15f); });
        // a long turn: the view yaw sweeps while the stick stays forward
        for (int i = 0; i < 6; i++)
        {
            _yaw += 0.25f;
            await Frames($"dive_turn{i}", 1, () => { var f = Local; return (f + new Vector3(0.1f, 2.6f, 2.4f), f); });
            if (i == 0) await Tick();
        }
        // 3. standing still under the paint: nothing at all
        _move = Vector2.Zero;
        await Until(() => Speed < 0.3f, 2);
        await Frames("dive_idle", 1, Side);
        // 4. coming up
        _dive = false;
        await Frames("dive_leave", 7, Side);
        Idle();
    }

    // ---- the camera (#2408 tuning) -------------------------------------------------------------------------------

    /// <summary>The camera does not zoom, sits close over the shoulder, shows the crosshair's point to the shots even against a wall, and never clips.</summary>
    private async Task Camera()
    {
        await Place(new Vector3(-19.5f, 1.5f, 0f), MathF.PI / 2);
        float zoom = _me.ViewZoom;
        _me.ZoomView(4f);
        _me.ZoomView(-9f);
        await Wait(0.6);
        Expect(!_me.ZoomsView && MathF.Abs(_me.ViewZoom - zoom) < 1e-4f, $"no input zooms the arena camera (zoom {F(zoom)} then {F(_me.ViewZoom)})");
        if (_headless || _me.CameraOrNull is not { } cam || !cam.IsInsideTree())
        {
            Log("no camera in this run: the shoulder and crosshair checks are skipped");
            return;
        }
        float dist = CamDistance();
        Expect(dist is > 1.1f and < 2.0f, $"the lens is a shoulder camera's distance, {F(dist)} m from the body (arm {F(PaintTuning.CameraArm)} m, was 2.3 m)");
        var body = cam.GlobalTransform.AffineInverse() * (_me.GlobalPosition + Vector3.Up * 1.0f);
        Expect(body.X < -0.3f && MathF.Abs(body.X) < 1.0f, $"the figure stands left of the cross-hair ({F(body.X)} m left of the view's axis)");
        // the aim ray places the lens from the view now with the camera's own maths: at rest it is the camera's centre line
        _play.ForceCameraAim = true;
        var rest = _me.PaintAimRay(new PaintIntent(Vector2.Zero, _yaw, _pitch, false, false, false));
        _play.ForceCameraAim = false;
        float restAngle = rest.Dir.AngleTo(-cam.GlobalBasis.Z);
        float restOff = (cam.GlobalPosition - rest.Origin).Cross(rest.Dir).Length();   // distance of the camera's position from the ray's line
        Expect(restAngle < 0.002f && restOff < 0.02f, $"the aim ray is the camera's centre line (off by {F(Mathf.RadToDeg(restAngle))} deg and {F(restOff)} m)");
        await Shot("shoulder_idle", 0.2f);

        // shots land on the cross-hair, close to a wall and far from it; the lens stays out of the wall
        _play.ForceCameraAim = true;
        var wallFace = new Vector3(-13.55f, 0f, -10.2f);   // the stall's west face
        foreach (float standoff in new[] { 0.55f, 1.2f, 3f, 8f })
        {
            _arena.Grid.Clear();
            await Place(wallFace + new Vector3(-standoff, 0f, 0f), -MathF.PI / 2, 0f);
            await Wait(0.9);
            var intent = new PaintIntent(Vector2.Zero, _yaw, _pitch, false, false, false);
            var (from, d) = _me.PaintAimRay(intent);
            bool hitWall = _arena.Layout.Raycast(from, from + d * 60f, out var p, out var n, out _);
            var lens = _arena.ToLocal(cam.GlobalPosition);
            var pivot = _arena.ToLocal(_me.GlobalPosition) + Vector3.Up * 1.55f;
            bool clipped = _arena.Layout.Raycast(pivot, lens, out var cut, out _, out _) && (cut - lens).Length() > 0.08f;
            Expect(!clipped, $"the lens is not inside cover {F(standoff)} m from a wall (camera {F((lens - pivot).Length())} m from the shoulder)");
            if (!hitWall) { Expect(false, $"the cross-hair meets the wall from {F(standoff)} m"); continue; }
            if (standoff < 1f) await Shot("shoulder_wall_close", 0.0f);
            long before = _play.ShotsFired;
            _fire = true;
            await Until(() => _play.ShotsFired > before, 0.6);
            _fire = false;
            Log($"  shot fired: {_play.ShotsFired > before}, firing {_play.Firing}, alive {_play.Vitals.Alive}");
            double got = await Until(() => _arena.Grid.Near(p + n * 0.05f, n, 0.12f, out _) == PaintTeam.A, 1.2);
            await Wait(0.3);
            float sy = 0, sz = 0; int cnt = 0;
            for (float yy = 0.1f; yy < 3f; yy += 0.1f)
                for (float zz = p.Z - 2f; zz < p.Z + 2f; zz += 0.1f)
                    if (_arena.Grid.Near(new Vector3(p.X + n.X * 0.05f, yy, zz), n, 0.12f, out _) == PaintTeam.A) { sy += yy; sz += zz; cnt++; }
            float off = cnt > 0 ? MathF.Sqrt(MathF.Pow(sy / cnt - p.Y, 2) + MathF.Pow(sz / cnt - p.Z, 2)) : 99f;
            Expect(got >= 0 && off < 0.4f, $"a shot {F(standoff)} m from the wall lands on the cross-hair ({F(p.Z)}, {F(p.Y)}): its paint is centred {F(off)} m from it");
        }
        _play.ForceCameraAim = false;
        Idle();

        // leaving the mode gives the player's own zoom back untouched
        _me.PaintMode = null;
        await Wait(0.6);
        Expect(MathF.Abs(_me.ViewZoom - zoom) < 0.02f, $"the player's zoom is as they left it ({F(zoom)} then {F(_me.ViewZoom)})");
        _me.PaintMode = _play;
        await Tick(3);
    }

    // ---- the cross-hair is where the paint goes (#2408 tuning) ----------------------------------------------------

    /// <summary>
    /// Shots fired while running every way, jumping and turning fast land on the cross-hair's point of the instant they leave: the closest the path
    /// came to it, at about 4, 10 and 15 m (the pitch sets the floor point the cross-hair touches), and the body faces the view within 2 degrees.
    /// With a window the aim ray is the camera's, on both shoulders.
    /// </summary>
    private async Task Aim()
    {
        bool cam = !_headless && _me.CameraOrNull is { } c && c.IsInsideTree();
        var sides = cam ? new[] { false, true } : new[] { false };
        _play.ForceCameraAim = cam;
        float worst = 0f, worstYaw = 0f;
        int shots = 0, unsettled = 0;
        foreach (bool left in sides)
        {
            GameSettings.Current.LeftShoulder = left;
            foreach (var move in new[] { "idle", "forward", "backward", "left", "right", "jump", "turn" })
            {
                foreach (float d in new[] { 4f, 10f, 15f })
                {
                    _arena.Grid.Clear();
                    await Place(new Vector3(17f, 0f, 10.5f), 0f, -MathF.Atan2(1.55f, d));   // facing -Z down the open lane x = 17 (18 m clear)
                    await Wait(0.6);
                    switch (move)
                    {
                        case "forward": _move = new Vector2(0, -1); break;
                        case "backward": _move = new Vector2(0, 1); break;
                        case "left": _move = new Vector2(-1, 0); break;
                        case "right": _move = new Vector2(1, 0); break;
                        case "jump": _move = new Vector2(0, -1); break;
                    }
                    if (move != "idle" && move != "turn") await Until(() => Speed > PaintTuning.RunSpeedFiring - 0.3f, 1);
                    if (move == "jump") { _jump = true; await Tick(); _jump = false; await Tick(4); }
                    int finished = _play.Shots.Finished;
                    long before = _play.ShotsFired;
                    _fire = true;
                    double t0 = GameClock.Now;
                    float yawErr = 0f;
                    while (_play.ShotsFired == before && GameClock.Now - t0 < 1.0)
                    {
                        if (move == "turn") _yaw += MathF.PI / 60f;   // 180 degrees a second
                        await Tick();
                    }
                    _fire = false;
                    bool fired = _play.ShotsFired > before;
                    yawErr = MathF.Abs(Mathf.Wrap(_me.PaintBodyYaw - _me.PaintView.Yaw, -MathF.PI, MathF.PI));
                    var local = Local;
                    float distance = new Vector2(_play.Shots.LastAim.X - local.X, _play.Shots.LastAim.Z - local.Z).Length();
                    bool landed = await Until(() => _play.Shots.Finished > finished, 2.0) >= 0;
                    float miss = _play.Shots.LastMiss;
                    Idle();
                    if (!fired || !landed) { unsettled++; Expect(false, $"{move} {(left ? "left" : "right")} shoulder, {F(d)} m: a shot left ({fired}) and finished ({landed})"); continue; }
                    shots++;
                    worst = MathF.Max(worst, miss);
                    worstYaw = MathF.Max(worstYaw, yawErr);
                    Log($"  {(left ? "left " : "right")} {move,-8} aim {F(distance)} m away: path misses the cross-hair's point by {F(miss)} m, body yaw off the view by {F(Mathf.RadToDeg(yawErr))} deg");
                    Expect(miss < 0.3f, $"{move} ({(left ? "left" : "right")} shoulder), cross-hair {F(distance)} m away: the paint lands {F(miss)} m from it");
                    Expect(yawErr < Mathf.DegToRad(2f), $"{move} ({(left ? "left" : "right")} shoulder): the body faces the view ({F(Mathf.RadToDeg(yawErr))} deg off)");
                }
            }
        }
        GameSettings.Current.LeftShoulder = false;
        _play.ForceCameraAim = false;
        _play.Dummies.Reset();   // the lane has a dummy in it: the shots may have hurt it
        Log($"aim: {shots} shots, worst miss {F(worst)} m, worst body yaw error {F(Mathf.RadToDeg(worstYaw))} deg{(cam ? " (camera aim, both shoulders)" : " (no camera in this run)")}");
        Idle();
    }

    /// <summary>Windowed, <c>--paintonly shoulder</c>: the pictures of the shoulder camera, judged by eye (idle, firing and strafing, running backward, up, down, at a wall, the left shoulder, swimming).</summary>
    private async Task ShoulderPictures()
    {
        if (_shotDir == null || _headless) return;
        _arena.Grid.Clear();
        Strip(new Vector3(17f, 0f, 11f), new Vector3(17f, 0f, -8f), 1.5f, PaintTeam.A);
        await Place(new Vector3(17f, 0f, 10.5f), 0f, 0f);
        await Wait(0.8);
        await Shot("shoulder_idle", 0.3f);
        _pitch = Mathf.DegToRad(35); await Wait(0.5); await Shot("shoulder_up", 0.1f);
        _pitch = -Mathf.DegToRad(35); await Wait(0.5); await Shot("shoulder_down", 0.1f);
        _pitch = -0.05f;
        _fire = true;
        _move = new Vector2(-1, 0); await Until(() => Speed > 3.3f, 1); await Wait(0.2); await Shot("shoulder_fire_strafe_left", 0.0f);
        _move = new Vector2(1, 0); await Wait(0.3); await Until(() => Speed > 3.3f, 1); await Wait(0.2); await Shot("shoulder_fire_strafe_right", 0.0f);
        Idle();
        await Wait(0.3);
        _move = new Vector2(0, -1); await Until(() => Speed > 4.5f, 1); await Shot("shoulder_run_forward", 0.0f);
        Idle();
        await Place(new Vector3(17f, 0f, -2.5f), MathF.PI, 0f);   // facing +Z with open lane behind
        _move = new Vector2(0, 1); await Until(() => Speed > 4.5f, 1); await Wait(0.1); await Shot("shoulder_run_back", 0.0f);
        Idle();
        // the stall's west face at close range
        await Place(new Vector3(-14.1f, 0f, -10.2f), -MathF.PI / 2, 0f);
        await Wait(1.0);
        await Shot("shoulder_wall", 0.2f);
        await Place(new Vector3(-14.1f, 0f, -10.2f), MathF.PI / 2, 0f);   // the same face, the wall now behind the player
        await Wait(1.0);
        await Shot("shoulder_back_to_wall", 0.2f);
        await Place(new Vector3(17f, 0f, 10.5f), 0f, 0f);
        GameSettings.Current.LeftShoulder = true;
        await Wait(0.8);
        await Shot("shoulder_left", 0.2f);
        _move = new Vector2(-1, 0); _fire = true; await Until(() => Speed > 3.3f, 1); await Wait(0.2); await Shot("shoulder_left_fire_strafe", 0.0f);
        Idle();
        GameSettings.Current.LeftShoulder = false;
        // swimming in own paint
        await Place(new Vector3(17f, 0f, 10.5f), 0f, 0f);
        _dive = true;
        await Wait(0.4);
        _move = new Vector2(0, -1);
        await Until(() => Speed > 7f, 2);
        await Wait(0.3);
        await Shot("shoulder_swim", 0.0f);
        Idle();
        await Until(() => !_me.PaintDiving, 2);
    }

    // ---- diving needs paint (#2408 tuning) ---------------------------------------------------------------------

    /// <summary>One cell is no puddle; going under needs more paint than staying under; the speed eases out of a stretch without paint.</summary>
    private async Task DiveNeedsPaint()
    {
        _arena.Grid.Clear();
        var spot = new Vector3(16.5f, 0f, -8f);
        _arena.Paint(Splat.At(spot, 0.14f, PaintTeam.A, 5));
        await Place(spot, MathF.PI);
        int refusals = _play.DiveRefusals;
        _dive = true;
        await Wait(0.5);
        float lone = _me.PaintDiveFraction;
        Expect(!_me.PaintDiving && _play.DiveRefusals > refusals && lone < PaintTuning.DiveEnterFraction,
            $"a lone cell (share {F(lone)}) is no dive: refused with a cue ({_play.DiveRefusals - refusals} cues)");
        _dive = false;
        await Tick(3);

        // a sparse stretch: dots, between the two thresholds
        for (float z = -6.2f; z <= -0.8f; z += 0.7f) _arena.Paint(Splat.At(new Vector3(16.5f, 0f, z), 0.3f, PaintTeam.A, (ushort)(200 + (int)(z * 10))));
        float lo = 9f, hi = -1f;
        for (float z = -5.6f; z <= -1.4f; z += 0.1f)
        {
            float f = PaintDiveRules.OwnFraction(_arena.Grid, new Vector3(16.5f, 0f, z), PaintTeam.A);
            lo = MathF.Min(lo, f); hi = MathF.Max(hi, f);
        }
        Log($"the sparse stretch holds {F(lo)} to {F(hi)} of own paint under the feet (enter {PaintTuning.DiveEnterFraction}, stay {PaintTuning.DiveStayFraction})");
        Expect(lo >= PaintTuning.DiveStayFraction && hi < PaintTuning.DiveEnterFraction, "the dotted stretch is between the stay and the enter share");
        await Place(new Vector3(16.5f, 0f, -4f), MathF.PI);
        refusals = _play.DiveRefusals;
        _dive = true;
        await Wait(0.4);
        Expect(!_me.PaintDiving && _play.DiveRefusals > refusals, "starting a dive on the sparse stretch is refused");
        _dive = false;
        await Tick(3);

        // a puddle, then the sparse stretch under way: kept (the stay share), then bare ground
        _arena.Paint(Splat.At(new Vector3(16.5f, 0f, -8f), 1.0f, PaintTeam.A, 6));
        await Place(new Vector3(16.5f, 0f, -8f), MathF.PI);
        _dive = true;
        await Wait(0.3);
        Expect(_me.PaintDiving && _me.PaintInPaint, $"a puddle (share {F(_me.PaintDiveFraction)}) is a dive");
        _move = new Vector2(0, -1);
        float last = Speed, worstStep = 0f, minSwimInSparse = 99f;
        bool lost = false, sawSwimBlend1 = false;
        double t = GameClock.Now + 4.0;
        while (GameClock.Now < t && Local.Z < 3.2f)
        {
            await Tick();
            float sp = Speed;
            worstStep = MathF.Max(worstStep, MathF.Abs(sp - last));
            last = sp;
            float z = Local.Z;
            if (z > -5.5f && z < -1.5f)
            {
                lost |= !_me.PaintDiving;
                minSwimInSparse = MathF.Min(minSwimInSparse, sp);
                sawSwimBlend1 |= _me.PaintSwimBlend >= 1f;
            }
        }
        Expect(!lost && sawSwimBlend1, "a dive kept across the dotted stretch");
        Expect(minSwimInSparse > 7.5f, $"the speed holds over it (slowest {F(minSwimInSparse)} m/s, a swimmer's 9)");
        Expect(worstStep < 1.6f, $"the speed never steps (largest change in a physics tick {F(worstStep)} m/s; swimming accelerates at most {F(PaintTuning.SwimAccel / 60f)})");
        await Until(() => Speed < 2.3f, 3);
        Expect(!_me.PaintInPaint && Speed < 2.4f, $"past the paint it eases down to a marmot's walk ({F(Speed)} m/s)");
        Idle();
        await Until(() => !_me.PaintDiving, 2);
    }

    // ---- shooting with the dive key held (#2408) -----------------------------------------------------------------

    /// <summary>
    /// Dive held and fire pressed in own paint: the marmot pops out and shoots within 0.25 s, the paint lands on the cross-hair, it is back under within
    /// 0.5 s of the release, and no shot ever leaves while diving. Taps do not flicker; a swimmer keeps its speed through the pop; a wall climber
    /// is shot off the wall keeping its velocity; an empty tank never pops and never oscillates.
    /// </summary>
    private async Task ShootFromDive()
    {
        _arena.Grid.Clear();
        Strip(new Vector3(17f, 0f, 11f), new Vector3(17f, 0f, -2f), 1.5f, PaintTeam.A);
        float pitch = -MathF.Atan2(1.55f, 10f);
        int whileDiving = 0;
        long seen = _play.ShotsFired;
        bool Watch() { if (_play.ShotsFired != seen) { seen = _play.ShotsFired; if (_me.PaintDiving) whileDiving++; } return false; }
        async Task<double> UntilW(Func<bool> cond, double max) => await Until(() => { Watch(); return cond(); }, max);

        // 1. held: hidden, fire pressed, first shot
        await Place(new Vector3(17f, 0f, 10.5f), 0f, pitch);
        _dive = true;
        await UntilW(() => _me.PaintDiving && _me.PaintInPaint, 1);
        await Wait(0.2);
        Expect(_me.PaintDiving && _me.PaintInPaint, "in paint with the dive key held: hidden");
        long before = _play.ShotsFired;
        int finished = _play.Shots.Finished;
        _fire = true;
        double popped = await UntilW(() => !_me.PaintDiving, 0.5);
        double first = await UntilW(() => _play.ShotsFired > before, 0.5);
        Expect(popped >= 0 && first >= 0 && first < 0.25, $"hidden to first shot in {F((float)first)} s (pop after {F((float)popped)} s; limit 0.25)");
        bool landed = await UntilW(() => _play.Shots.Finished > finished, 2.0) >= 0;
        Expect(landed && _play.Shots.LastMiss < 0.3f, $"the first shot lands {F(_play.Shots.LastMiss)} m from the cross-hair (limit 0.3)");
        await Wait(0.6);
        Watch();
        Expect(_play.ShotsFired - before >= 3 && !_me.PaintDiving, $"holding fire stays up and keeps shooting ({_play.ShotsFired - before} shots)");
        _fire = false;
        double under = await UntilW(() => _me.PaintDiving && _me.PaintInPaint, 1.0);
        Expect(under >= 0 && under < 0.5, $"back under {F((float)under)} s after the release (limit 0.5)");

        // 2. taps: one shot each, no flicker between figure and marmot
        await Wait(0.3);
        before = _play.ShotsFired;
        int changes = 0;
        bool last = _me.PaintDiving;
        async Task Hold(double seconds) { double u = GameClock.Now + seconds; while (GameClock.Now < u) { await Tick(); Watch(); if (_me.PaintDiving != last) { changes++; last = _me.PaintDiving; } } }
        for (int i = 0; i < 3; i++) { _fire = true; await Hold(0.04); _fire = false; await Hold(0.2); }
        await Hold(0.8);
        Expect(_play.ShotsFired - before >= 2 && _play.ShotsFired - before <= 3, $"three taps shoot ({_play.ShotsFired - before} shots)");
        Expect(changes == 2 && _me.PaintDiving, $"taps pop once and dive once ({changes} changes of figure and marmot)");

        // 3. a charge fills standing and fires on the release before going back under
        await Wait(0.3);
        before = _play.ShotsFired;
        int charged = _play.ChargedShots;
        _charge = true;
        await UntilW(() => !_me.PaintDiving, 0.5);
        await UntilW(() => _play.Charge > 0.5f, 1.5);
        Expect(!_me.PaintDiving && _play.Charge > 0.5f, $"a charge with dive held fills standing ({F(_play.Charge)})");
        _charge = false;
        double got = await UntilW(() => _play.ChargedShots > charged, 0.3);
        Expect(got >= 0, $"the release shot gets out ({F((float)got)} s)");
        under = await UntilW(() => _me.PaintDiving, 1.0);
        Expect(under >= 0, $"and then back under ({F((float)under)} s)");

        // 4. a swimmer keeps its speed through the pop: eased, never a stop
        _arena.Grid.Clear();
        Strip(new Vector3(17f, 0f, 11f), new Vector3(17f, 0f, -8f), 1.5f, PaintTeam.A);
        await Place(new Vector3(17f, 0f, 10.5f), 0f, pitch);
        _dive = true;
        await Wait(0.3);
        _move = new Vector2(0, -1);
        await UntilW(() => Speed > 8.5f, 2);
        float entry = Speed;
        _fire = true;
        float lastSpeed = Speed, worstStep = 0f, minSpeed = 99f;
        double u2 = GameClock.Now + 0.15;
        while (GameClock.Now < u2) { await Tick(); Watch(); worstStep = MathF.Max(worstStep, MathF.Abs(Speed - lastSpeed)); lastSpeed = Speed; minSpeed = MathF.Min(minSpeed, Speed); }
        Expect(entry > 8.5f && minSpeed > PaintTuning.RunSpeedFiring + 0.3f && worstStep < 0.6f,
            $"swimming {F(entry)} m/s then shooting: eases down ({F(minSpeed)} m/s lowest in 0.15 s, largest step {F(worstStep)})");
        Idle();
        await UntilW(() => _me.PaintDiving, 1.5);

        // 5. a wall: fire pops off it, keeping the velocity, with the shot
        _arena.Grid.Clear();
        foreach (float y in new[] { 0.4f, 1.5f, 2.6f })
            _arena.Paint(Splat.At(new Vector3(-22.05f, y, -14f), 2.4f, PaintTeam.A, (ushort)(60 + (int)(y * 10))));
        Strip(new Vector3(-24f, 0f, -14f), new Vector3(-22.2f, 0f, -14f), 0.9f, PaintTeam.A);
        await Place(new Vector3(-23.2f, 0f, -14f), -MathF.PI / 2, 0f);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        await UntilW(() => _me.PaintClimbing && Local.Y > 1.0f, 3);
        Expect(_me.PaintClimbing, "on the wall");
        before = _play.ShotsFired;
        _fire = true;
        _move = Vector2.Zero;
        double off = await UntilW(() => !_me.PaintClimbing, 0.3);
        float vy = _me.Velocity.Y;
        double shot = await UntilW(() => _play.ShotsFired > before, 0.4);
        Expect(off >= 0 && !_me.PaintDiving && vy > 1f, $"fire pops off the wall ({F((float)off)} s) keeping its climb speed ({F(vy)} m/s up)");
        Expect(shot >= 0, $"with a shot ({F((float)shot)} s)");
        _fire = false;
        double regrab = await UntilW(() => _me.PaintDiving, 2.5);
        Expect(regrab >= 0, $"released, it dives again ({F((float)regrab)} s) and can re-grab as before");
        Idle();
        await UntilW(() => !_me.PaintDiving, 2);

        // 6. an empty tank never pops
        _arena.Grid.Clear();
        Strip(new Vector3(17f, 0f, 11f), new Vector3(17f, 0f, -2f), 1.5f, PaintTeam.A);
        await Place(new Vector3(17f, 0f, 10.5f), 0f, pitch);
        _dive = true;
        await UntilW(() => _me.PaintDiving && _me.PaintInPaint, 1);
        before = _play.ShotsFired;
        _play.Vitals.Drain(100f);
        _fire = true;
        changes = 0; last = _me.PaintDiving;
        await Hold(0.8);
        Expect(_me.PaintDiving && changes == 0 && _play.ShotsFired == before, $"an empty tank stays under ({changes} changes, {_play.ShotsFired - before} shots, tank {F(_play.Vitals.Tank)} refilling)");
        _fire = false;
        await Hold(0.3);
        _fire = true;
        double again = await UntilW(() => _play.ShotsFired > before, 0.6);
        Expect(again >= 0, $"let go and pressed afresh, it pops and shoots ({F((float)again)} s)");
        _fire = false;

        // 7. the tank runs dry while up: back under, no oscillation while the trigger stays down
        await UntilW(() => _me.PaintDiving, 1.0);
        await Wait(0.3);
        _play.Vitals.Drain(_play.Vitals.Tank - 2.5f);
        before = _play.ShotsFired;
        _fire = true;
        changes = 0; last = _me.PaintDiving;
        await Hold(2.0);
        Expect(_play.ShotsFired - before is >= 1 and <= 4 && _me.PaintDiving && changes <= 2, $"a tank that runs dry goes back under and stays ({_play.ShotsFired - before} shots, {changes} changes)");
        _fire = false;
        Idle();
        await UntilW(() => _me.PaintDiving, 1.5);
        Expect(whileDiving == 0, $"no shot was ever fired while diving ({whileDiving})");
        _dive = false;
        await UntilW(() => !_me.PaintDiving, 1.5);
    }

    // ---- jumping at and on a wall (#2408 tuning) ----------------------------------------------------------------

    private async Task JumpAndWall()
    {
        _arena.Grid.Clear();
        foreach (float y in new[] { 0.4f, 1.5f, 2.6f })
            _arena.Paint(Splat.At(new Vector3(-22.05f, y, -14f), 2.4f, PaintTeam.A, (ushort)(40 + (int)(y * 10))));
        Strip(new Vector3(-24f, 0f, -14f), new Vector3(-23.0f, 0f, -14f), 0.9f, PaintTeam.A);
        var start = new Vector3(-23.2f, 0f, -14f);

        // 1. the first press at the wall, diving but still: a jump that grabs it, with a small boost up
        await Place(start, -MathF.PI / 2);
        _dive = true;
        await Wait(0.3);
        Expect(_me.PaintDiving && !_me.PaintClimbing, "diving at the foot of the wall, not on it");
        _jump = true;
        await Tick();
        _jump = false;
        double got = await Until(() => _me.PaintClimbing, 0.4);
        float peak = 0f;
        await Until(() => { peak = MathF.Max(peak, Local.Y); return false; }, 0.3);
        Expect(got >= 0 && Local.X > -22.6f, $"the first press at the wall grabs it ({F((float)got)} s), no kick-off");
        Expect(_me.PaintClimbing && peak > 0.5f, $"with a small boost up (reached {F(peak)} m)");

        // 2. a jump while climbing and pushing on: a hop up, never a detach
        _move = Vector2.Zero;
        await Wait(0.55);
        float y1 = Local.Y;
        _jump = true;
        await Tick();
        _jump = false;
        float peakV = 0f;
        await Until(() => { peakV = MathF.Max(peakV, _me.PaintVelocity.Y); return false; }, 0.25);
        Expect(_me.PaintClimbing || Local.Y > 2.8f, "a jump on the wall keeps you on it");
        Expect(peakV > PaintTuning.ClimbHopBoost - 1f, $"and hops up (peak {F(peakV)} m/s)");
        _move = new Vector2(0, -1);
        await Wait(0.05);
        Idle();

        // 3. a jump pulling away from the wall kicks off
        _arena.Grid.Clear();
        foreach (float y in new[] { 0.4f, 1.5f, 2.6f })
            _arena.Paint(Splat.At(new Vector3(-22.05f, y, -14f), 2.4f, PaintTeam.A, (ushort)(50 + (int)(y * 10))));
        Strip(new Vector3(-24f, 0f, -14f), new Vector3(-23.0f, 0f, -14f), 0.9f, PaintTeam.A);
        await Place(start, -MathF.PI / 2);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        bool on = await Until(() => _me.PaintClimbing && Local.Y > 0.7f, 2) >= 0;
        _move = new Vector2(0, 1);
        _jump = true;
        await Tick();
        _jump = false;
        double off = await Until(() => !_me.PaintClimbing, 0.3);
        await Tick(3);
        Expect(on && off >= 0 && _me.PaintVelocity.X < -2.5f, $"a jump pulling away kicks off the wall (velocity away {F(-_me.PaintVelocity.X)} m/s)");
        Idle();
        await Until(() => _me.IsOnFloor(), 3);
        await Until(() => !_me.PaintDiving, 2);

        // 4. letting go of dive drops you
        await Place(start, -MathF.PI / 2);
        _dive = true;
        await Tick(3);
        _move = new Vector2(0, -1);
        on = await Until(() => _me.PaintClimbing && Local.Y > 0.7f, 2) >= 0;
        _dive = false;
        double dropped = await Until(() => !_me.PaintClimbing && !_me.PaintDiving, 0.5);
        Expect(on && dropped >= 0, "releasing dive drops you off the wall");
        Idle();
        await Until(() => _me.IsOnFloor(), 3);
    }

    // ---- the charged shot (#2408 tuning) ---------------------------------------------------------------------------

    private async Task ChargedShot()
    {
        await Until(() => _play.Dummies.IsAlive(0), 8);
        var d0 = _play.Dummies.FeetOf(0);
        await Place(d0 + new Vector3(4f, 0f, 0f), MathF.PI / 2);
        AimAt(d0 + Vector3.Up * 1.1f);
        await Tick(3);
        float h0 = _play.Dummies.HealthOf(0), tank0 = _play.Vitals.Tank;

        // let go too soon: nothing leaves, nothing is paid
        long shots = _play.ShotsFired;
        _charge = true;
        await Wait(PaintTuning.ChargeSeconds * PaintTuning.ChargeMin * 0.5);
        _charge = false;
        await Wait(0.3);
        Expect(_play.ShotsFired == shots && _play.Vitals.Tank >= tank0 - 0.01f && _play.Charge == 0f, "a charge let go under the minimum fizzles for free");

        // walking while charging is slow
        _move = new Vector2(1, 0);
        _charge = true;
        await Wait(0.45);
        float walk = Speed;
        _move = Vector2.Zero;
        Expect(walk < PaintTuning.ChargeWalkSpeed + 0.4f && walk > 1f, $"charging walks slowly ({F(walk)} m/s, {F(PaintTuning.ChargeWalkSpeed)} tuned)");
        _charge = false;
        await Wait(0.3);
        await Place(d0 + new Vector3(4f, 0f, 0f), MathF.PI / 2);
        AimAt(d0 + Vector3.Up * 1.1f);
        await Tick(3);
        tank0 = _play.Vitals.Tank;

        // a full charge first, on a whole dummy
        long charged0 = _play.ChargedShots;
        _charge = true;
        double full = await Until(() => _play.Charge >= 0.999f, 2);
        Expect(full > PaintTuning.ChargeSeconds * 0.5 && full < PaintTuning.ChargeSeconds + 0.5, $"a full charge takes {F((float)full)} s");
        await Shot("charge_full", 0.0f);
        _charge = false;
        double hit = await Until(() => _play.Dummies.HealthOf(0) < h0 - 1f, 1.5);
        float dmg = h0 - _play.Dummies.HealthOf(0);
        float cost = tank0 - _play.Vitals.Tank;
        Expect(hit >= 0 && MathF.Abs(dmg - PaintTuning.ChargeDamageMax) < 1f && _play.Dummies.IsAlive(0),
            $"a full charge hits for {F(dmg)} ({F(PaintTuning.ChargeDamageMax)} tuned) and does not burst a whole dummy");
        Expect(MathF.Abs(cost - PaintTuning.TankMax * PaintTuning.ChargeTankShare) < 1.2f, $"and takes {F(cost)} of the tank ({F(PaintTuning.TankMax * PaintTuning.ChargeTankShare)} tuned)");
        Expect(_play.ChargedShots == charged0 + 1, "one charged shot");
        // the second one, only a part-charge, bursts it: two charged shots are the floor
        await Wait(PaintTuning.ChargeRecover + 0.2);
        AimAt(d0 + Vector3.Up * 1.1f);
        _charge = true;
        await Until(() => _play.Charge >= 0.6f, 1.5);
        _charge = false;
        double burst = await Until(() => !_play.Dummies.IsAlive(0), 1.5);
        Expect(burst >= 0, "a second, part-filled charge bursts it (two charged hits at most)");

        // a bigger splash and a trail on the floor: far more paint than a plain shot
        _arena.Grid.Clear();
        await Place(new Vector3(7f, 0f, -8.5f), -MathF.PI / 2);
        _yaw = -MathF.PI / 2; _pitch = -0.12f;
        await Wait(0.6);
        int c0 = _arena.Grid.Count(PaintTeam.A);
        long s0 = _play.ShotsFired;
        _fire = true; await Tick(); _fire = false;
        await Wait(1.2);
        int plain = _arena.Grid.Count(PaintTeam.A) - c0;
        _arena.Grid.Clear();
        await Wait(0.6);
        _charge = true;
        await Until(() => _play.Charge >= 0.999f, 2);
        _charge = false;
        await Wait(1.5);
        int big = _arena.Grid.Count(PaintTeam.A);
        Expect(big > plain * 2 && plain > 0, $"a charged shot paints much more ({big} cells against {plain} for a plain one)");

        // a dive cancels it for free; an empty tank cannot start one
        Strip(new Vector3(7f, 0f, -8.5f), new Vector3(7f, 0f, -8.5f), 1.2f, PaintTeam.A);
        await Wait(0.8);
        float tankBefore = _play.Vitals.Tank;
        long chargedBefore = _play.ChargedShots;
        _charge = true;
        await Wait(0.5);
        Expect(_play.Charging, "charging");
        _dive = true;
        await Wait(0.25);
        Expect(_me.PaintDiving && _play.Charge == 0f, "diving cancels the charge");
        _charge = false;
        _dive = false;
        await Wait(0.3);
        Expect(_play.ChargedShots == chargedBefore && _play.Vitals.Tank >= tankBefore - 0.01f, "at no cost");
        await Until(() => !_me.PaintDiving, 2);
        _play.Vitals.Drain(1000f);
        _charge = true;
        await Wait(0.12);
        Expect(_play.Charge == 0f, "an empty tank cannot charge");
        _charge = false;
        Idle();
    }

    /// <summary>Fires single shots at dummy <paramref name="i"/> from where the player stands until it bursts; the shots that hit.</summary>
    private async Task<int> ShootDown(int i)
    {
        int hits = 0;
        for (int n = 0; n < 12 && _play.Dummies.IsAlive(i); n++)
        {
            AimAt(_play.Dummies.FeetOf(i) + Vector3.Up * 1.1f);
            float h = _play.Dummies.HealthOf(i);
            _fire = true;
            await Tick();
            _fire = false;
            double got = await Until(() => _play.Dummies.HealthOf(i) < h || !_play.Dummies.IsAlive(i), 1.0);
            Log($"  shot {n}: health {F(h)} -> {F(_play.Dummies.HealthOf(i))}, waited {F((float)got)}");
            if (got >= 0) hits++;
            await Wait(0.18);
        }
        return hits;
    }

    /// <summary>A spot on the ground <paramref name="range"/> m from <paramref name="target"/> with a clear line to its chest and a clear metre around it.</summary>
    private Vector3 FarSpot(Vector3 target, float range)
    {
        var layout = _arena.Layout;
        for (int k = 0; k < 24; k++)
        {
            float a = k * MathF.Tau / 24f;
            var p = target + new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * range;
            if (p.X < -22f || p.X > 22f || p.Z < -14f || p.Z > 14f) continue;
            if (!layout.Raycast(p + Vector3.Up * 1.0f, p + Vector3.Down * 0.5f, out var floor, out _, out _) || floor.Y > 0.05f) continue;
            var eye = p + Vector3.Up * 1.45f;
            if (layout.Raycast(eye, target + Vector3.Up * 1.1f, out _, out _, out _)) continue;
            bool room = true;
            for (int m = 0; m < 8 && room; m++)
            {
                float b = m * MathF.Tau / 8f;
                room = !layout.Raycast(p + Vector3.Up * 0.8f, p + Vector3.Up * 0.8f + new Vector3(MathF.Cos(b), 0, MathF.Sin(b)) * 1.0f, out _, out _, out _);
            }
            if (room) return p;
        }
        Log($"no clear spot {range} m from {target}");
        return target + new Vector3(12.1f, 0f, 0f);
    }

    private async Task Dummies()
    {
        // near: 34 a hit, three hits
        var d0 = _play.Dummies.FeetOf(0);
        await Place(d0 + new Vector3(4f, 0f, 0f), MathF.PI / 2);
        AimAt(d0 + Vector3.Up * 1.1f);
        await Tick(3);
        int near = await ShootDown(0);
        Expect(near == 3 && !_play.Dummies.IsAlive(0), $"a dummy 4 m away bursts in 3 hits ({near})");
        Expect(_arena.Grid.Near(d0 + Vector3.Up * 0.02f, Vector3.Up, 0.1f, out _) == PaintTeam.A, "its burst is a splat of the attacker's colour");
        await Shot("dummy_burst", 0.12f);
        double back = await Until(() => _play.Dummies.IsAlive(0), 7);
        Expect(back > 3.5 && back < 6.5, $"it comes back after 5 s ({F((float)back)})");
        // far: 26 a hit, four hits
        var d2 = _play.Dummies.FeetOf(2);
        var far = FarSpot(d2, 12.1f);
        await Place(far, YawTo(d2 - far));
        AimAt(d2 + Vector3.Up * 1.1f);
        await Tick(3);
        int farHits = await ShootDown(2);
        Expect(farHits == 4 && !_play.Dummies.IsAlive(2), $"a dummy 12 m away bursts in 4 hits ({farHits})");
        // one that slides
        float x0 = _play.Dummies.FeetOf(1).X, lo = x0, hi = x0;
        await Until(() => { float x = _play.Dummies.FeetOf(1).X; lo = MathF.Min(lo, x); hi = MathF.Max(hi, x); return hi - lo > 2.5f; }, 8);
        Expect(hi - lo > 2.5f, $"a dummy slides side to side ({F(hi - lo)} m)");
    }

    private async Task ShooterSplatsAndRespawn()
    {
        var shooter = _play.Dummies.FeetOf(4);
        Expect(_play.Dummies.IsShooter(4), "one dummy shoots");
        await Place(shooter + new Vector3(3f, 0f, 5f), YawTo(new Vector3(-3f, 0f, -5f)));
        int splats0 = _play.Vitals.Splats;
        double t = await Until(() => !_play.Vitals.Alive, 40);
        Expect(t > 0, $"its slow shots splat the player ({F((float)t)} s)");
        var at = Local;
        Expect(_arena.Grid.Near(at + Vector3.Up * 0.02f, Vector3.Up, 0.15f, out _) == PaintTeam.B, "the splat bursts in the attacker's colour");
        Expect(_play.Vitals.Splats == splats0 + 1 && _play.Vitals.SplatLeft > 4f, $"a 5 s countdown ({F(_play.Vitals.SplatLeft)})");
        double back = await Until(() => _play.Vitals.Alive, 7);
        Expect(back > 3.5 && back < 6.5, $"respawns after 5 s ({F((float)back)})");
        await Tick(5);
        var p = Local;
        Expect(p.X < -18f && MathF.Abs(p.Y - 1.5f) < 0.3f && _play.Vitals.Protected > 1f && _play.Vitals.Health >= 99.9f,
            $"on the platform, protected, whole ({F(p.X)}, {F(p.Y)}, protected {F(_play.Vitals.Protected)})");
    }

    private async Task CannotJumpOntoPlatforms()
    {
        // on foot: run at the platform and jump, over and over
        await Place(new Vector3(-16.5f, 0f, 0f), MathF.PI / 2);
        _move = new Vector2(0, -1);
        float maxY = 0f;
        bool onTop = false;
        double until = GameClock.Now + 4;
        while (GameClock.Now < until)
        {
            _jump = true;
            await Tick();
            _jump = false;
            await Until(() => { maxY = MathF.Max(maxY, Local.Y); onTop |= _me.IsOnFloor() && Local.Y > 1.3f && Local.X < -17.9f; return false; }, 0.4);
        }
        Expect(!onTop && maxY < 1.45f, $"a running jump does not reach a spawn platform (highest feet {F(maxY)}, platform 1.5)");
        // a marmot's leap, at full speed in paint
        Strip(new Vector3(-17.5f, 0f, 0f), new Vector3(-12.2f, 0f, 0f), 1.4f, PaintTeam.A);
        await Place(new Vector3(-12.6f, 0f, 0f), MathF.PI / 2);
        _dive = true;
        _move = new Vector2(0, -1);
        maxY = 0f;
        onTop = false;
        until = GameClock.Now + 4;
        while (GameClock.Now < until)
        {
            _jump = true;
            await Tick();
            _jump = false;
            await Until(() => { maxY = MathF.Max(maxY, Local.Y); onTop |= _me.IsOnFloor() && Local.Y > 1.3f && Local.X < -17.9f; return false; }, 0.5);
        }
        Expect(!onTop && maxY < 1.45f, $"nor does a marmot's leap (highest feet {F(maxY)})");
        _dive = false;
        Idle();
        await Until(() => !_me.PaintDiving, 2);
    }

    /// <summary>Frame time idle, firing while walking, and swimming (windowed, <c>--disable-vsync</c>): <c>--paintonly perf</c>.</summary>
    private async Task Perf()
    {
        async Task<float> Mean(string what)
        {
            await Wait(0.5);
            double t0 = Time.GetTicksMsec();
            int frames = 0;
            while (Time.GetTicksMsec() - t0 < 4000)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                frames++;
            }
            float ms = (float)((Time.GetTicksMsec() - t0) / frames);
            Log($"frame time {what}: {F(ms)} ms ({F(1000f / ms)} fps), renderer {RenderingServer.GetCurrentRenderingMethod()}");
            return ms;
        }
        Strip(new Vector3(16.5f, 0f, -8f), new Vector3(16.5f, 0f, 3f), 1.4f, PaintTeam.A);
        await Place(new Vector3(16.5f, 0f, -8f), MathF.PI);
        await Mean("idle");
        _yaw = MathF.PI; _pitch = -0.2f; _fire = true;
        _move = new Vector2(0, -1);
        await Mean("firing and walking");
        _fire = false; _move = Vector2.Zero;
        _dive = true;
        float m = 0f;
        for (int k = 0; k < 4; k++)
        {
            Strip(new Vector3(-5f, 0f, -9f), new Vector3(5f, 0f, -9f), 1.4f, PaintTeam.A);
        }
        await Place(new Vector3(-6f, 0f, -9f), -MathF.PI / 2);
        _dive = true; _move = new Vector2(0, -1);
        m = await Mean("swimming");
        Idle();
    }

    private async Task Ramps()
    {
        int n = 0, ok = 0;
        foreach (var box in _arena.Layout.Boxes)
        {
            if (box.Ramp == ArenaRamp.None) continue;
            n++;
            bool alongX = box.Ramp is ArenaRamp.PosX or ArenaRamp.NegX;
            bool rises = box.Ramp is ArenaRamp.PosX or ArenaRamp.PosZ;
            float run = alongX ? box.Size.X : box.Size.Z;
            float dir = rises ? 1f : -1f;
            var start = box.Center - (alongX ? new Vector3(dir * (run / 2 + 0.8f), 0, 0) : new Vector3(0, 0, dir * (run / 2 + 0.8f)));
            start.Y = 0f;
            var forward = alongX ? new Vector3(dir, 0, 0) : new Vector3(0, 0, dir);
            await Place(start, YawTo(forward));
            _move = new Vector2(0, -1);
            float top = box.Max.Y;
            double t = await Until(() => _me.IsOnFloor() && Local.Y > top - 0.25f, 8);
            Expect(t > 0, $"ramp at ({F(box.Center.X)}, {F(box.Center.Z)}) rising {F(top)} m walks up in {F((float)t)} s");
            if (t > 0) ok++;
            _move = Vector2.Zero;
        }
        Expect(n == 4 && ok == n, $"every ramp can be walked ({ok} of {n})");
    }
}
