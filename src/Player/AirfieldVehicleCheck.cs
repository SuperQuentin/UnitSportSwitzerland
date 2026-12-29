using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Airports.Ramp;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Vehicles;
using UnitSport.XR;

namespace UnitSport.Player;

/// <summary>
/// <c>--airfieldvehicles [shots] --world flat --systems physics,ui</c> (#3163): the airport vehicles one drives. Each drives and stops; the crash tender sprays while the
/// real binding is held, where the camera looks, and puts a burning wreck out; its water stops with the key and with its driver gone; the plough's blade goes down and
/// up on the move and stays as it was when parked. Windowed with <c>shots</c>: <c>test_output/airfield/*.png</c>.
/// </summary>
public partial class AirfieldVehicleCheck : Node
{
    public static bool Requested => CmdArgs.Has("--airfieldvehicles");
    private static bool Shots => CmdArgs.Value("--airfieldvehicles") == "shots";

    private readonly WorldOrigin _origin;
    private FootPlayer? _player;
    private int _failures, _shot;
    private bool _started;

    public AirfieldVehicleCheck() : this(null!) { }
    public AirfieldVehicleCheck(WorldOrigin origin) => _origin = origin;

    private void Expect(bool ok, string what)
    {
        GD.Print($"[airfield] {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failures++;
    }

    private async Task Seconds(double s)
    {
        double end = GameClock.Now + s;
        while (GameClock.Now < end) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private async Task<bool> Until(Func<bool> done, double most)
    {
        double end = GameClock.Now + most;
        while (GameClock.Now < end && !done()) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        return done();
    }

    private async Task Tap(string action)
    {
        XrPad.Press(action, true);
        await Seconds(0.05);
        XrPad.Press(action, false);
        await Seconds(0.05);
    }

    private async Task Shot(string name, Vector3 eye, Vector3 at)
    {
        if (!Shots || DisplayServer.GetName() == "headless") return;
        var was = GetViewport().GetCamera3D();
        var cam = new Camera3D { Fov = 50, Near = 0.05f };
        AddChild(cam);
        cam.GlobalPosition = eye;
        cam.LookAt(at, Vector3.Up);
        cam.MakeCurrent();
        for (int i = 0; i < 5; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string dir = ProjectSettings.GlobalizePath("res://test_output/airfield");
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"{++_shot:D2}-{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[airfield] wrote {path}");
        cam.QueueFree();
        was?.MakeCurrent();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_started) return;
        var (e, n) = SpawnPoint.ParseTarget();
        var at = _origin.ToWorld(e, n, 0);
        if (!TestWorld.TryGround(null, at, out float ground)) return;
        _started = true;
        VehicleManager.Create(this, null, _origin);
        _player = new FootPlayer { Name = "Probe" };
        AddChild(_player);
        _player.GlobalPosition = new Vector3(at.X, ground + 1, at.Z);
        _player.DebugLaunch(_player.GlobalPosition, Vector3.Zero);
        _ = Guarded();
    }

    private async Task Guarded()
    {
        try { await Run(_player!); }
        catch (Exception e) { Expect(false, e.ToString()); }
        GD.Print(_failures == 0 ? "[airfield] RESULT: ok" : $"[airfield] RESULT: FAILED {_failures} check(s)");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private static Vector3 From(FootPlayer me, float side, float back, float up) => me.ToGlobal(new Vector3(side, up, back));
    private static readonly Func<RideInput> Go = () => new RideInput(1, 0, 0, false), Stop = () => new RideInput(0, 1, 0, false), Rest = () => new RideInput(0, 0, 0, false);

    private async Task Run(FootPlayer me)
    {
        await Until(() => me.IsOnFloor(), 5);
        foreach (var kind in new[] { HeavyCatalog.FollowMeCar, HeavyCatalog.BaggageTractor, HeavyCatalog.PloughLorry, HeavyCatalog.FireEngine })
        {
            string name = HeavyCatalog.For(kind)!.Label;
            if (!me.SetRide(kind) || me.Heavy is not { } truck || me.Visual is not HeavyRig rig) { Expect(false, $"mounted the {name}"); continue; }
            truck.ShiftOverride = HeavyShift.Automatic;
            me.RideControls = Rest;
            await Seconds(1);
            await Shot($"{kind:D}-front", From(me, -7, -10, 3), me.GlobalPosition + Vector3.Up * 1.2f);
            await Shot($"{kind:D}-side", From(me, -9, 1, 2.2f), me.GlobalPosition + Vector3.Up * 1.2f);
            await Shot($"{kind:D}-driver", me.ToGlobal(truck.FirstPersonEye + new Vector3(-2.2f, 0.2f, -1.2f)), me.ToGlobal(truck.FirstPersonEye + new Vector3(0, -0.3f, 0)));
            var start = me.GlobalPosition;
            me.RideControls = Go;
            await Seconds(5);
            float went = me.GlobalPosition.DistanceTo(start), v = me.GroundSpeed;
            if (kind == HeavyCatalog.PloughLorry)
            {
                await Tap(PlayerInput.Destination);
                Expect(truck.Tipped, $"at {me.GroundSpeed * 3.6f:0} km/h the binding lowers the blade");
                await Seconds(2);
                Expect(truck.Tipped && rig.Fitting is PloughFitting { Down: > 0.99f }, "it is down after its time, and driving on leaves it there");
                await Shot("blade-down", From(me, -7, -9, 2.5f), From(me, 0, -4, 0.8f));
            }
            me.RideControls = Stop;
            await Until(() => me.GroundSpeed < 0.3f, 8);
            me.RideControls = Rest;
            Expect(went > 4 && v > 2 && me.GroundSpeed < 0.5f, $"the {name}: {went:0.0} m and {v * 3.6f:0} km/h in five seconds, and it stops");
            if (kind == HeavyCatalog.PloughLorry)
            {
                var parked = new Truck(truck.Spec);
                parked.UnpackFlags(truck.ParkedFlags);
                Expect(parked.Tipped, "parked, its blade stays down");
                await Tap(PlayerInput.CarDoor);
                await Seconds(2);
                Expect(!truck.Tipped && rig.Fitting is PloughFitting { Down: < 0.01f }, "the pad's binding lifts it");
            }
        }
        await Water(me);
    }

    private async Task Water(FootPlayer me)
    {
        if (me.Heavy is not { } truck || me.Visual is not HeavyRig { Fitting: WaterMonitor water }) { Expect(false, "the crash tender has its monitor"); return; }
        // the hands' own controls again: the water is theirs
        me.RideControls = null;
        await Seconds(0.5);
        var place = From(me, -14, -26, 0);
        var wreck = VehicleBody.Create(new VehicleState(CarCatalog.All[0].Kind, _origin.ToGlobal(place), 0, Vector3.Zero, 0, EngineOn: false, Wrecked: true, Throttle: 0, SpawnedAt: VehicleState.Now, Name: "veh_wreck"), null, _origin);
        VehicleManager.Instance!.AddChild(wreck);
        wreck.WreckStays = 270;
        await Seconds(1);
        // a camera that looks at the wreck, as the player's would
        var cam = new Camera3D();
        AddChild(cam);
        cam.GlobalPosition = From(me, 0, 9, 6);
        cam.LookAt(wreck.GlobalPosition with { Y = me.GlobalPosition.Y }, Vector3.Up);
        cam.MakeCurrent();
        Expect(me.WaterFalls == null && !water.Sprays, "no water unasked");
        XrPad.Press(PlayerInput.Destination, true);
        Expect(await Until(() => me.WaterFalls is { } at && new Vector2(at.X - wreck.GlobalPosition.X, at.Z - wreck.GlobalPosition.Z).Length() < 4, 2),
            $"held, it sprays where one looks: {me.WaterFalls} on the wreck at {wreck.GlobalPosition}");
        await Seconds(1.2);
        Expect(water.Sprays, "and the water is there to see");
        await Shot("water", From(me, 17, 6, 7), me.GlobalPosition.Lerp(wreck.GlobalPosition, 0.45f) + Vector3.Up * 2);
        await Shot("water-near", From(me, 6, -1, 5), From(me, -3, -12, 3));
        cam.MakeCurrent();
        double burnt = wreck.WreckAge;
        Expect(await Until(() => wreck.WreckStays < 200, VehicleBody.WaterTakes + 4), $"the wreck is put out after some seconds: it would lie there {wreck.WreckStays:0} s, burnt for {burnt:0}");
        XrPad.Press(PlayerInput.Destination, false);
        await Seconds(0.3);
        Expect(me.WaterFalls == null && !water.Sprays, "let go, it stops");
        XrPad.Press(PlayerInput.CarDoor, true);
        await Seconds(0.3);
        Expect(truck.Sprays, "the pad's binding sprays too");
        var left = new Truck(truck.Spec);
        left.UnpackFlags(truck.ParkedFlags);
        Expect(!left.Tipped, "left with the water on, it is parked with it off");
        XrPad.Press(PlayerInput.CarDoor, false);
        await Seconds(0.2);
        // as a bot works it
        me.RideControls = Rest;
        me.WaterControls = () => (true, 0.6f, 40);
        await Seconds(0.3);
        var off = me.WaterFalls is { } falls ? me.ToLocal(falls) : Vector3.Zero;
        Expect(truck.Sprays && off.X < -10 && off.Z < -25, $"a bot's controls spray ahead to the left: {off}");
        me.WaterControls = null;
        await Seconds(0.2);
        Expect(!truck.Sprays, "and stop");
        cam.QueueFree();
    }
}
