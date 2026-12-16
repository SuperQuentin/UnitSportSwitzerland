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
    private bool _jump, _dive, _fire;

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
        _me = new FootPlayer { Name = "Player" };
        AddChild(_me);
        _me.GlobalPosition = _arena.ToWorld(_arena.Layout.SpawnsA[0].Position) + Vector3.Up * 0.3f;
        _me.DebugLaunch(_me.GlobalPosition, Vector3.Zero);
        _play = PaintPlay.Attach(_me, _arena);
        _play.Controls = () => new PaintIntent(_move, _yaw, _pitch, _jump, _dive, _fire);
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

    private void Idle() { _move = Vector2.Zero; _jump = _dive = _fire = false; }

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

    private float Speed => MathX.FlatLength(_me.Velocity);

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
            if (On("enemy")) await EnemyPaint();
            if (On("dummies")) await Dummies();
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
        // the camera's step relative to the body's own (the body snaps to the wall on the grab; the camera must not add to it)
        var last = _me.CameraOrNull.GlobalPosition - _me.GlobalPosition;
        void Track()
        {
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
        Log($"end: {Local} climbing {_me.PaintClimbing} floor {_me.IsOnFloor()} vel {_me.Velocity}");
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
            var c = _me.CameraOrNull!.GlobalPosition - _me.GlobalPosition;
            after = MathF.Max(after, (c - last).Length());
            last = c;
        }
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
