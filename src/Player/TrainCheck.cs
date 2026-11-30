using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Vehicles;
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
/// <item>parked (#2135): getting out at speed is refused; at a stand the train is parked with every car where it stood,
/// solid, never rolling; E at its cab resumes it on the same track facing the same way and it drives off; E at the far cab
/// drives it from that end, the head at the old rear facing back.</item>
/// </list>
/// <c>park</c> runs the parking round alone. Windowed with <c>shots</c>: the cab, a chase view and the train on the loop in <c>test_output/train/</c>; the cab's dials
/// standing braked (<c>train-03-cab</c>), running with the deadman's lamp lit and standing in emergency (#2135).
/// </summary>
public partial class TrainCheck : Node
{
    public static bool Requested => CmdArgs.Has("--traincheck");
    private static string[] Args => (CmdArgs.Value("--traincheck") ?? "").Split(',');
    private static bool Shots => Args.Contains("shots");
    /// <summary><c>park</c>: only the parking round (#2135), from where the train was put down.</summary>
    private static bool ParkOnly => Args.Contains("park");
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
        // the walk-aboard round runs at 80 km/h along the main: no 60 zone beside the loop then (#2135)
        _tracks = new FixtureTracks(new Vector3(at.X + 6f, ground, at.Z + 40f), _origin.Frame, AboardOnly ? 160f : FixtureTracks.ZoneKmh);
        FootPlayer.TrackOverride = _tracks;
        // a world's vehicles, for the parked train (#2135)
        VehicleManager.Create(this, null, _origin);
        AddChild(new MeshInstance3D { Name = "Course", Mesh = CourseMesh(_tracks), MaterialOverride = HumanMeshBuilder.Material() });
        _player = new FootPlayer { Name = "Probe", Origin = _origin };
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
        if (AboardOnly)
        {
            try { await AboardRound(me); }
            catch (Exception e) { Expect(false, $"the aboard round threw: {e}"); }
            Finish();
            return;
        }
        if (ParkOnly)
        {
            try { await ParkRound(me); }
            catch (Exception e) { Expect(false, $"the parking round threw: {e}"); }
            Finish();
            return;
        }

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
        me.ExitVehicle();
        Expect(me.Ride == RideKind.Train && me.TrainState is { Path: not null } && Parked() == null,
            $"getting out at {dyn.Speed * 3.6f:F0} km/h is refused (ride {me.Ride})");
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
        try { await ParkRound(me); }
        catch (Exception e) { Expect(false, $"the parking round threw: {e}"); }
        Finish();
    }

    /// <summary>The parked train in the world, if any (#2135).</summary>
    private static VehicleBody? Parked() => VehicleManager.Instance?.GetChildren().OfType<VehicleBody>()
        .FirstOrDefault(v => v.Ride is Train && !v.IsQueuedForDeletion());

    /// <summary>
    /// #2135: out at a stand, the train parked with every car where it stood, solid and still; back in at its cab on the same
    /// track facing the same way, driving off; parked again and got into at the far cab, driven from that end.
    /// </summary>
    private async Task ParkRound(FootPlayer me)
    {
        if (me.TrainState is not { Path: { } path } || me.Visual is not TrainVisual vis) { Expect(false, "a train to park"); return; }
        int consist = vis.Consist;
        var head = path.At(0f);
        float length = RollingStock.Length(RollingStock.Consists[consist]);
        var rear = path.At(length);
        var stood = vis.Cars.Select(c => c.GlobalTransform).ToArray();

        me.ExitVehicle();
        await Seconds(0.3);
        var parked = Parked();
        Expect(me.Ride == RideKind.OnFoot && parked != null, $"out at a stand: on foot ({me.Ride}), the train parked ({parked?.Name})");
        if (parked?.Visual is not TrainVisual pv) { Expect(false, "the parked train is drawn"); return; }
        float off = 0f, turned = 0f;
        for (int k = 0; k < stood.Length && k < pv.Cars.Length; k++)
        {
            off = Mathf.Max(off, pv.Cars[k].GlobalTransform.Origin.DistanceTo(stood[k].Origin));
            turned = Mathf.Max(turned, Mathf.RadToDeg((-pv.Cars[k].GlobalTransform.Basis.Z).AngleTo(-stood[k].Basis.Z)));
        }
        Expect(parked.TrainOnTrack && pv.Consist == consist && pv.Cars.Length == stood.Length && off < 0.01f && turned < 0.1f,
            $"every car parked on the track where it stood (worst {off * 100f:F2} cm, {turned:F2} deg)");
        bool solid = pv.Cars.All(c => c.CollisionLayer != 0 && c.GetChildren().OfType<CollisionShape3D>().Any(s => !s.Disabled));
        var middle = pv.Cars[pv.Cars.Length / 2].GlobalTransform;
        var across = middle.Basis.X.Normalized() * 6f;
        var hit = pv.GetWorld3D().DirectSpaceState.IntersectRay(
            PhysicsRayQueryParameters3D.Create(middle.Origin + Vector3.Up * 2f + across, middle.Origin + Vector3.Up * 2f - across));
        Expect(solid && hit.Count > 0 && hit["collider"].AsGodotObject() == pv.Cars[pv.Cars.Length / 2],
            "it is solid: a ray across a car hits that car");
        Expect(parked.TrainCabs is { } cabs && TrainParking.Reaches(me.GlobalPosition, cabs.Lead), "the driver stepped down at the cab's door");
        await Shot("parked", me, 0f, 0f, 0f, parked: pv);
        await Seconds(2.0);
        float drift = 0f;
        for (int k = 0; k < stood.Length; k++) drift = Mathf.Max(drift, pv.Cars[k].GlobalTransform.Origin.DistanceTo(stood[k].Origin));
        Expect(drift < 0.001f && parked.GlobalPosition.DistanceTo(stood[0].Origin) < 0.01f, $"it never rolls ({drift * 1000f:F1} mm in 2 s)");

        // ---- back in at the cab: the same track, the same way, the same consist ---------------------
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        // back where the driver stepped down: the fixture's hump stands in the air over the flat ground, which they fell to
        if (parked.TrainCabs is { } at) me.GlobalPosition = at.Lead + pv.Cars[0].GlobalTransform.Basis.X.Normalized() * 2.4f + Vector3.Up * 0.5f;
        Expect(me.TryGetIn(), "E at the cab");
        bool back = await Until(() => me.TrainState is { Path: not null } && Parked() == null, 3);
        if (!back || me.TrainState is not { Path: { } again, Dynamics: var dyn } || me.Visual is not TrainVisual nv)
        {
            Expect(false, $"back in the cab (ride {me.Ride}, parked {Parked()?.Name})");
            return;
        }
        var resumed = again.At(0f);
        Expect(nv.Consist == consist && !nv.Reversed && resumed.Pos.DistanceTo(head.Pos) < 0.05f && resumed.Dir.Dot(head.Dir) > 0.999f,
            $"back in the cab: the same consist on the same track, facing the same way (head {resumed.Pos.DistanceTo(head.Pos) * 100f:F1} cm off)");
        var from = me.GlobalPosition;
        me.RideControls = () => new RideInput(1f, 0f, 0f, true);
        bool rolling = await Until(() => dyn.Speed > 4f, 40);
        me.RideControls = () => new RideInput(0f, 1f, 0f, true);
        await Until(() => Mathf.Abs(dyn.Speed) < 0.05f, 60);
        float ahead = (me.GlobalPosition - from).Dot(head.Dir);
        Expect(rolling && ahead > 5f, $"and drives off along it ({ahead:F0} m ahead)");

        // ---- parked again, got into at the far cab: driven from that end ------------------------------
        head = again.At(0f);
        rear = again.At(length);
        me.ExitVehicle();
        await Seconds(0.3);
        parked = Parked();
        // a goods train: no cab at its far end, so nothing to get into there
        if (!RollingStock.CabAtRear(RollingStock.Consists[consist]))
        {
            Expect(parked?.TrainCabs is { Far: null }, "a goods train offers no far cab");
            if (parked?.TrainCabs is { } cab && parked.Visual is TrainVisual gv)
                me.GlobalPosition = cab.Lead + gv.Cars[0].GlobalTransform.Basis.X.Normalized() * 2.4f + Vector3.Up * 0.5f;
            Expect(me.TryGetIn() && await Until(() => me.TrainState is { Path: not null } && Parked() == null, 3), "and is got into at its engine again");
            return;
        }
        if (parked?.TrainCabs is not { Far: { } far } || parked.Visual is not TrainVisual pv2) { Expect(false, $"a cab at the far end ({parked?.Name})"); return; }
        var side = pv2.Cars[^1].GlobalTransform.Basis.X.Normalized();
        me.GlobalPosition = far + side * 2.4f + Vector3.Up * 0.5f;
        await Seconds(0.3);
        Expect(me.TryGetIn(), "E at the far cab");
        back = await Until(() => me.TrainState is { Path: not null } && Parked() == null, 3);
        if (!back || me.TrainState is not { Path: { } other } || me.Visual is not TrainVisual fv)
        {
            Expect(false, $"in the far cab (ride {me.Ride})");
            return;
        }
        var lead = other.At(0f);
        Expect(fv.Reversed && fv.Consist == consist && lead.Pos.DistanceTo(rear.Pos) < 0.05f && lead.Dir.Dot(rear.Dir) < -0.999f
            && other.At(length).Pos.DistanceTo(head.Pos) < 0.05f,
            $"in the far cab: driven from that end, its head at the old rear facing back ({lead.Pos.DistanceTo(rear.Pos) * 100f:F1} cm)");
        await Seconds(0.3);
        float worst = 0f;
        for (int k = 0; k < fv.Cars.Length; k++)
        {
            var t = fv.Cars[k].GlobalTransform;
            var front = t.Origin - t.Basis.Z.Normalized() * fv.Places[k].Half - Vector3.Up * TrainVisual.Lift;
            worst = Mathf.Max(worst, front.DistanceTo(other.At(fv.Places[k].Mid - fv.Places[k].Half).Pos));
        }
        Expect(worst < 0.05f, $"every car of the turned train on the track ({worst * 100f:F1} cm)");
    }

    /// <summary>The scripted driver a bot drives with (<see cref="TrainDriver"/>).</summary>
    private static Func<RideInput> Driver(FootPlayer me) => TrainDriver.Controls(me);

    private async Task Shot(string name, FootPlayer me, float side, float back, float up, bool cab = false, TrainVisual? parked = null)
    {
        if (!Shots || DisplayServer.GetName() == "headless") return;
        string dir = ProjectSettings.GlobalizePath("res://test_output/train");
        System.IO.Directory.CreateDirectory(dir);
        Camera3D? cam = null;
        var was = GetViewport().GetCamera3D();
        if (cab) me.SetTrainView(cockpit: true);
        else if (parked != null)
        {
            // the parked train from beside and ahead of its cab, the driver beside it
            cam = new Camera3D { Fov = 55f, Near = 0.1f, Far = 4000f };
            AddChild(cam);
            var t = parked.Cars[0].GlobalTransform;
            var ahead = -t.Basis.Z.Normalized();
            var right = t.Basis.X.Normalized();
            cam.GlobalPosition = t.Origin + ahead * 22f + right * 14f + Vector3.Up * 5f;
            cam.LookAt(t.Origin - ahead * 18f + Vector3.Up * 1.5f, Vector3.Up);
            cam.MakeCurrent();
        }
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
