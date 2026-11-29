using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.World.Rail;

namespace UnitSport.Player;

/// <summary>
/// <c>--traincheck [consist][,shots] --world flat</c> (#71): a train driven on the fixture course (<see cref="FixtureTracks"/>)
/// through <see cref="FootPlayer.RideControls"/>, as a bot drives:
/// <list type="bullet">
/// <item>put on the track facing the way the body looks, the whole train on it;</item>
/// <item>the next switch set left takes the passing loop at its diverging speed, then the main again;</item>
/// <item>a scripted driver holding the target the cab shows keeps the protection quiet through the 60 km/h zone;</item>
/// <item>from 100 km/h the full service brake stops it within its computed distance;</item>
/// <item>left alone at power over the hump, the deadman brakes it to a stand;</item>
/// <item>every car stays on the track (its pivots within 5 cm of the line);</item>
/// <item>the sounds (#2135): the horn held sounds high then low with its bit in <c>Anim</c>, the doors slide, beep closing
/// and thump shut, the motors whine climbing with the speed, the brakes hiss and squeal to the stand, the deadman buzzes.</item>
/// </list>
/// Windowed with <c>shots</c>: the cab, a chase view and the train on the loop in <c>test_output/train/</c>; the cab's dials
/// standing braked (<c>train-03-cab</c>), running with the deadman's lamp lit and standing in emergency (#2135).
/// </summary>
public partial class TrainCheck : Node
{
    public static bool Requested => CmdArgs.Has("--traincheck");
    private static string[] Args => (CmdArgs.Value("--traincheck") ?? "").Split(',');
    private static bool Shots => Args.Contains("shots");
    private static int Consist => Args.Length > 0 && int.TryParse(Args[0], out int c) ? c : RollingStock.Flirt;

    private readonly WorldOrigin _origin;
    private FootPlayer? _player;
    private FixtureTracks? _tracks;
    private int _failures, _shot;
    private bool _started;
    private float _worstOff;
    /// <summary>What the cab's sound players were seen doing (#2135), every frame: reset before a stage that wants one.</summary>
    private bool _heardMotor, _heardAir, _heardSqueal, _heardBuzzer, _heardBeeps, _heardSlide;
    private float _topMotorPitch;

    public TrainCheck(WorldOrigin origin) => _origin = origin;

    private void Expect(bool ok, string what)
    {
        GD.Print($"[train] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private async Task Seconds(double s)
    {
        double end = GameClock.Now + s;
        while (GameClock.Now < end) { await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); Watch(); }
    }

    private async Task<bool> Until(Func<bool> done, double within)
    {
        double end = GameClock.Now + within;
        while (GameClock.Now < end)
        {
            if (done()) return true;
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            Watch();
        }
        return done();
    }

    /// <summary>How far each car's pivots are off the track line (the worst seen), every frame.</summary>
    private void Watch()
    {
        if (_player?.Visual is not TrainVisual vis || _player.TrainState is not { Path: { } path }) return;
        if (vis.Sounds is { } s)
        {
            if (s.MotorPlaying) { _heardMotor = true; _topMotorPitch = Mathf.Max(_topMotorPitch, s.MotorPitchNow); }
            _heardAir |= s.AirPlaying;
            _heardSqueal |= s.SquealPlaying;
            _heardBuzzer |= s.BuzzerPlaying;
            _heardBeeps |= s.BeepsPlaying;
            _heardSlide |= s.SlidePlaying;
        }
        for (int k = 0; k < vis.Cars.Length; k++)
        {
            var p = vis.Places[k];
            var t = vis.Cars[k].GlobalTransform;
            var front = t.Origin - t.Basis.Z.Normalized() * p.Half - Vector3.Up * TrainVisual.Lift;
            var (line, _, _) = path.At(p.Mid - p.Half);
            _worstOff = Mathf.Max(_worstOff, front.DistanceTo(line));
        }
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_started) return;
        var (e, n) = SpawnPoint.ParseTarget();
        var at = _origin.ToWorld(e, n, 0);
        if (!TestWorld.TryGround(null, at, out float ground)) return;
        _started = true;
        // the course laid on the flat ground, its first straight running north (-Z) from beside the body
        _tracks = new FixtureTracks(new Vector3(at.X + 6f, ground, at.Z + 40f), _origin.Frame);
        FootPlayer.TrackOverride = _tracks;
        AddChild(new MeshInstance3D { Name = "Course", Mesh = CourseMesh(_tracks), MaterialOverride = HumanMeshBuilder.Material() });
        _player = new FootPlayer { Name = "Probe" };
        AddChild(_player);
        _player.GlobalPosition = new Vector3(at.X, ground + 1.0f, at.Z);
        _player.DebugLaunch(_player.GlobalPosition, Vector3.Zero);
        _ = Run();
    }

    private async Task Run()
    {
        var me = _player!;
        for (int i = 0; i < 300 && !me.IsOnFloor(); i++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Train.Requested = Consist;
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        Expect(me.SetRide(RideKind.Train), "mounted a train");
        await Seconds(0.5);
        if (me.TrainState is not { Path: { } path, Dynamics: var dyn } || me.Visual is not TrainVisual vis)
        {
            Expect(false, "the train is on the track");
            Finish();
            return;
        }
        var spec = RollingStock.Consists[Consist];
        Expect(vis.Consist == Consist && ReferenceEquals(path.Piece, _tracks!.Named["a1"]) && path.Forward,
            $"{spec.Name} put on the first straight, facing along it");
        Expect(path.At(RollingStock.Length(spec)).Pos.DistanceTo(path.At(0).Pos) > RollingStock.Length(spec) - 1f, "the whole train on the track");
        await Shot("standing", me, 14f, -6f, 4f);

        // ---- the horn and the doors, standing (#2135) ----------------------------------------------
        var train = (Train)me.Vehicle!;
        var sounds = vis.Sounds;
        Expect(sounds != null, "the cab's sound players are on the leading car");
        if (sounds != null)
        {
            train.HornHeld = true;
            bool high = await Until(() => sounds.HornHighPlaying && Train.HornOf(me.Anim), 1);
            bool low = await Until(() => sounds.HornLowPlaying && !sounds.HornHighPlaying, 2);
            bool still = Train.HornOf(me.Anim);
            train.HornHeld = false;
            bool quiet = await Until(() => !sounds.HornHighPlaying && !sounds.HornLowPlaying && !Train.HornOf(me.Anim), 1);
            Expect(high && low && still && quiet,
                $"held, the horn's bit reaches Anim and it sounds high then low; let go, it stops (high {high}, low {low}, bit held {still}, quiet {quiet})");

            Expect(me.TrainDoors() && await Until(() => train.Doors >= 1f, 4) && _heardSlide, "the doors open, sliding");
            _heardBeeps = _heardSlide = false;
            me.TrainDoors();
            bool shut = await Until(() => train.Doors <= 0f && sounds.ShutsPlayed == 1, 4);
            Expect(shut && _heardBeeps && _heardSlide, $"and shut: warning beeps, the slide, one thump (beeps {_heardBeeps}, slide {_heardSlide}, thumps {sounds.ShutsPlayed})");
        }

        // ---- the loop: the next switch set left, at its diverging speed ----------------------------
        me.RideControls = () => new RideInput(0f, 0f, -1f, false);
        await Seconds(0.2);
        me.RideControls = Driver(me);
        Expect(path.SwitchesAhead(400f).Any(sw => sw.Role == SwitchRole.Diverging), "A sets the next switch to the left: its diverging route");
        bool onLoop = await Until(() => ReferenceEquals(path.Piece, _tracks.Named["loop"]), 120);
        float diverging = me.TrainState?.Limit ?? 0f;
        Expect(onLoop, $"it takes the passing loop (limit there {diverging * 3.6f:F0} km/h)");
        float fastest = 0f;
        bool past = await Until(() =>
        {
            // the switch's speed holds while the train is over it: its first train length on the loop
            if (ReferenceEquals(path.Piece, _tracks.Named["loop"]) && path.Arc < RollingStock.Length(spec)) fastest = Mathf.Max(fastest, Mathf.Abs(dyn.Speed));
            return ReferenceEquals(path.Piece, _tracks.Named["a3"]);
        }, 180);
        Expect(past, "and back onto the main past the loop");
        Expect(fastest > 3f && fastest < diverging + 5f / 3.6f, $"over the switch at most {fastest * 3.6f:F0} km/h");
        Expect((dyn.Alarm & TrainAlarm.Intervention) == 0, "the protection never braked the driver who held the target");
        await Shot("loop", me, -12f, 30f, 6f);

        // ---- 100 km/h on the far straight, then the full service brake ---------------------------
        Expect(await Until(() => ReferenceEquals(path.Piece, _tracks.Named["b1"]), 240), "round the far curve onto the hump's straight");
        _heardMotor = false;
        _topMotorPitch = 0f;
        me.RideControls = () => new RideInput(1f, 0f, 0f, true);
        // 100 km/h, or 5 under its top speed (the metre-gauge unit's 65)
        float aim = Mathf.Min(100f, spec.TopKmh - 5f) / 3.6f;
        bool fast = await Until(() => dyn.Speed >= aim, 120);
        Expect(fast, $"it reaches {aim * 3.6f:F0} km/h on the straight ({dyn.Speed * 3.6f:F0} km/h)");
        Expect(_heardMotor && _topMotorPitch > 0.32f + aim / 24f - 0.1f, $"the motors whine under power, climbing to pitch {_topMotorPitch:F2}");
        _heardAir = _heardSqueal = false;
        float v0 = dyn.Speed, expect = dyn.StopDistance(v0);
        var from = me.GlobalPosition;
        float travelled = 0f;
        me.RideControls = () => new RideInput(0f, 1f, 0f, true);   // the lever right back to the seventh brake notch
        var last = from;
        await Until(() =>
        {
            travelled += me.GlobalPosition.DistanceTo(last);
            last = me.GlobalPosition;
            return Mathf.Abs(dyn.Speed) < 0.05f;
        }, 120);
        Expect(travelled < expect * 1.25f + 40f, $"stopped from {v0 * 3.6f:F0} km/h in {travelled:F0} m (computed {expect:F0} m)");
        Expect(_heardAir && _heardSqueal, $"the air brake hissed applying and the brakes squealed slowing to the stand (air {_heardAir}, squeal {_heardSqueal})");
        await Shot("cab", me, 0f, 0f, 0f, cab: true);
        _heardBuzzer = false;

        // ---- the deadman: power, nobody answering --------------------------------------------------
        // the lever out of braking to about P4 (a stand in emergency lets go with the lever out of braking)
        me.RideControls = () => new RideInput(1f, 0f, 0f, false);
        await Seconds(1.3);
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        // the cab's dials running with the deadman's lamp lit, then standing in emergency (#2135)
        if (Shots && await Until(() => (dyn.Alarm & TrainAlarm.DeadmanLamp) != 0, 60)) await Shot("cab-deadman", me, 0f, 0f, 0f, cab: true);
        bool tripped = await Until(() => (dyn.Alarm & TrainAlarm.DeadmanTripped) != 0, 60);
        bool stood = await Until(() => Mathf.Abs(dyn.Speed) < 0.05f, 60);
        Expect(tripped && stood && dyn.Emergency, $"left alone at power, the deadman braked it to a stand (tripped {tripped}, stood {stood}, emergency {dyn.Emergency})");
        await Shot("cab-emergency", me, 0f, 0f, 0f, cab: true);
        Expect(_heardBuzzer, "its buzzer sounded before it braked");
        Expect(_worstOff < 0.05f, $"every car on the track (worst pivot off the line {_worstOff * 100f:F1} cm)");
        Finish();
    }

    /// <summary>The scripted driver a bot drives with (<see cref="TrainDriver"/>).</summary>
    private static Func<RideInput> Driver(FootPlayer me) => TrainDriver.Controls(me);

    private async Task Shot(string name, FootPlayer me, float side, float back, float up, bool cab = false)
    {
        if (!Shots || DisplayServer.GetName() == "headless") return;
        string dir = ProjectSettings.GlobalizePath("res://test_output/train");
        System.IO.Directory.CreateDirectory(dir);
        Camera3D? cam = null;
        var was = GetViewport().GetCamera3D();
        if (cab) me.SetTrainView(cockpit: true);
        else
        {
            cam = new Camera3D { Fov = 55f, Near = 0.1f, Far = 4000f };
            AddChild(cam);
            var b = me.GlobalTransform.Basis;
            cam.GlobalPosition = me.GlobalPosition + b.X * side + b.Z * back + Vector3.Up * up;
            cam.LookAt(me.GlobalPosition + Vector3.Up * 2f + b.Z * 25f, Vector3.Up);
            cam.MakeCurrent();
        }
        // the cab view eases to its resting pitch over about a second: the dials where a player sees them
        for (int i = 0; i < (cab ? 75 : 12); i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = System.IO.Path.Combine(dir, $"train-{++_shot:D2}-{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[train] wrote {path}");
        if (cab) me.SetTrainView(cockpit: false);
        cam?.QueueFree();
        was?.MakeCurrent();
    }

    /// <summary>The course drawn for the shots: a ballast bed and two rails along every piece.</summary>
    private static ArrayMesh CourseMesh(FixtureTracks tracks)
    {
        var m = new MeshScratch();
        var ballast = new Color(0.55f, 0.52f, 0.48f);
        var rail = new Color(0.45f, 0.45f, 0.47f);
        foreach (var piece in tracks.Named.Values)
            for (int i = 0; i + 1 < piece.Points.Length; i++)
            {
                var a = piece.Points[i];
                var b = piece.Points[i + 1];
                var d = b - a;
                float len = d.Length();
                if (len < 0.01f) continue;
                var basis = Flyer.Orient(d / len, Vector3.Up, Vector3.Forward);
                var mid = (a + b) * 0.5f;
                // authored +Z forward, Build turns it: place in node space by flipping x and z
                Box(m, mid + Vector3.Up * 0.08f, basis, new Vector3(3.2f, 0.16f, len + 0.05f), ballast);
                foreach (float x in new[] { -0.7175f, 0.7175f })
                    Box(m, mid + basis.X * x + Vector3.Up * 0.17f, basis, new Vector3(0.07f, 0.12f, len + 0.02f), rail);
            }
        return m.Build();

        static void Box(MeshScratch m, Vector3 at, Basis basis, Vector3 size, Color c) =>
            m.Box(new Vector3(-at.X, at.Y, -at.Z), size, c, new Basis(Vector3.Up, Mathf.Pi) * basis * new Basis(Vector3.Up, Mathf.Pi));
    }

    private void Finish()
    {
        FootPlayer.TrackOverride = null;
        GD.Print(_failures == 0
            ? $"[train] RESULT: ok — driven round the fixture course from the cab (worst pivot {_worstOff * 100f:F1} cm off)"
            : $"[train] RESULT: FAILED {_failures} check(s)");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }
}
