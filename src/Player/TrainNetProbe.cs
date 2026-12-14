using System.Globalization;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Vehicles;
using UnitSport.World.Rail;

namespace UnitSport.Player;

/// <summary>
/// <c>--trainnet A|B</c> with <c>--connect</c> (driven by <c>tools/trainnetcheck.sh</c>, #71): A lays the fixture course
/// (<see cref="FixtureTracks"/>) beside where it stands and tells B where (ECEF); both use it as their rail network. A puts a
/// FLIRT on the track and drives off; B must see A's copy as a train of that consist, every car's front pivot on the track
/// line within 10 cm (posed from the legs A sends, not in a line behind the first car), and moving; and hear it (#2135): its
/// motors, its horn high then low while A holds it, its air brake.
/// line within 10 cm (posed from the legs A sends, not in a line behind the first car), and moving. Then (#2135) A stops and
/// gets out (admin through <c>/login test</c>, so the server keeps what it conjured): B must see the parked train with every
/// car on the track here; A gets back in at the cab, on the same track facing the same way, and B sees its train driven again
/// and the parked one gone.
/// </summary>
public partial class TrainNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--trainnet");

    public TrainNetProbe(ItemController items) : base(items, "trainnet", "TN", "trainnet_") { }
    public TrainNetProbe() : this(null!) { }

    protected override void Fail(string why) => Expect(false, why);

    private bool _aboardOnly;

    public override async void _Ready()
    {
        // "A,ABOARD" / "B,ABOARD": the walk aboard alone (#2135, TRAINNET_ONLY=aboard), right after the train is put down
        var parts = (Role ?? "A").Split(',');
        _role = parts[0];
        _aboardOnly = parts.Contains("ABOARD");
        if (!await Joined(150)) { await Finish(0); return; }
        if (_role == "A") await RunA(Me!); else await RunB(Me!);
        FootPlayer.TrackOverride = null;
        await Finish(2.0);
    }

    private async Task RunA(FootPlayer me)
    {
        bool ready = false;
        for (int i = 0; i < 40 && !ready; i++)
        {
            Say("hello");
            ready = await Heard("B", "ready", 3);
        }
        if (!ready) { Fail("B never got ready"); return; }
        // an admin may leave what it conjured in the world (the train it parks, #2135)
        Expect(await LogIn("test"), "A is an admin");
        // the course from beside A, its first straight north (-Z)
        // on the ground there (#2135): a metre under A's feet, the cars stood sunk in it and a walker met the doors' lintels
        var origin = me.GlobalPosition + new Vector3(6f, 0f, 40f);
        var ray = PhysicsRayQueryParameters3D.Create(origin + Vector3.Up * 20f, origin + Vector3.Down * 40f);
        ray.Exclude = [me.GetRid()];
        var ground = me.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        if (ground.Count > 0) origin.Y = ground["position"].AsVector3().Y;
        // no 60 km/h zone beside the loop: the walk aboard runs at 80 along the main (#2135)
        FootPlayer.TrackOverride = new FixtureTracks(origin, me.Origin!.Frame, AboardKmh);
        var p = me.Origin!.ToGlobal(origin).Ecef;
        Say(string.Create(CultureInfo.InvariantCulture, $"track {p.X:R} {p.Y:R} {p.Z:R}"));
        if (!await Heard("B", "laid", 30)) { Fail("B never laid the course"); return; }

        Train.Requested = RollingStock.Flirt;
        Expect(me.SetRide(RideKind.Train), "A mounted a train");
        // it is put on the track at its first physics step
        Expect(await Until(() => me.TrainState is { Path: not null }, 5), "A put a FLIRT on the track");
        if (_aboardOnly)
        {
            await AboardA(me);
            Say("done");
            return;
        }
        me.RideControls = () => new RideInput(1f, 0f, 0f, true);
        Expect(await Until(() => me.TrainState is { Dynamics.Speed: > 8f }, 30), "A drives off");
        Say("driving");
        Expect(await Heard("B", "seen", 40), "B saw A's train on the track");
        // the horn (#2135): held until B hears it on A's copy
        if (me.Vehicle is Train train)
        {
            train.HornHeld = true;
            Say("horn");
            Expect(await Heard("B", "heard", 20), "B heard A's horn");
            train.HornHeld = false;
        }
        me.RideControls = () => new RideInput(0f, 1f, 0f, true);
        Say("braking");
        await Until(() => me.TrainState is { Dynamics.Speed: < 0.1f }, 40);

        // ---- parked (#2135): out at a stand, B sees it on the track, back in at the cab ----------------
        if (me.TrainState is not { Path: { } path }) { Fail("A's train has no track"); return; }
        var head = path.At(0f);
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        me.ExitVehicle();
        Expect(await Until(() => me.Ride == RideKind.OnFoot && Parked() is { TrainOnTrack: true }, 10),
            $"A got out and its train is parked on the track ({me.Ride}, {Parked()?.Name})");
        Say("parked");
        Expect(await Heard("B", "seen parked", 30), "B saw the parked train on the track");
        Expect(me.TryGetIn(), "A at the cab");
        bool back = await Until(() => me.TrainState is { Path: not null } && Parked() == null, 10);
        var again = me.TrainState?.Path?.At(0f);
        Expect(back && again is { } h && h.Pos.DistanceTo(head.Pos) < 0.05f && h.Dir.Dot(head.Dir) > 0.999f,
            $"A is back in the cab on the same track, facing the same way ({(again is { } g ? g.Pos.DistanceTo(head.Pos) * 100f : -1f):F1} cm)");
        Say("back in");
        Expect(await Heard("B", "seen back", 30), "B saw A's train driven again");
        await AboardA(me);
        Say("done");
    }

    /// <summary>The parked train here, if any (#2135).</summary>
    private static VehicleBody? Parked()
    {
        if (VehicleManager.Instance is not { } vehicles) return null;
        foreach (var node in vehicles.GetChildren())
            if (node is VehicleBody { Ride: Train } v && !v.IsQueuedForDeletion() && v.Visible) return v;
        return null;
    }

    /// <summary>The worst front pivot of <paramref name="vis"/>'s cars off the course's line, over a second.</summary>
    private async Task<float> WorstOff(TrainVisual vis, FixtureTracks tracks, int frames = 60)
    {
        float worst = 0f;
        for (int f = 0; f < frames; f++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            for (int k = 0; k < vis.Cars.Length; k++)
            {
                var t = vis.Cars[k].GlobalTransform;
                var front = t.Origin - t.Basis.Z.Normalized() * vis.Places[k].Half - Vector3.Up * TrainVisual.Lift;
                float off = tracks.Nearest(front, 50f) is { } s ? s.Leg.Piece.Sample(s.S).Pos.DistanceTo(front) : 50f;
                worst = Mathf.Max(worst, off);
            }
        }
        return worst;
    }

    private async Task RunB(FootPlayer me)
    {
        if (!await Heard("A", "hello", 60)) { Fail("A never said hello"); return; }
        Say("ready");
        var line = await HeardStarting("A", "track", 30);
        if (line == null) { Fail("A never laid the course"); return; }
        var parts = line.Split(' ');
        var at = me.Origin!.ToWorld(GlobalPos.FromWire(double.Parse(parts[1], CultureInfo.InvariantCulture),
            double.Parse(parts[2], CultureInfo.InvariantCulture), double.Parse(parts[3], CultureInfo.InvariantCulture)));
        var tracks = new FixtureTracks(at, me.Origin!.Frame, AboardKmh);
        FootPlayer.TrackOverride = tracks;
        Say("laid");
        if (_aboardOnly)
        {
            await AboardB(me);
            await Heard("A", "done", 60);
            return;
        }
        if (!await Heard("A", "driving", 60)) { Fail("A never drove"); return; }

        Expect(await Until(() => Copy() is { Ride: RideKind.Train }, 15), $"A's copy is a train (sees {Copy()?.Ride})");
        Expect(await Until(() => Copy()?.Visual is TrainVisual { Consist: RollingStock.Flirt } && Copy()!.TrackLegs.Length > 0, 10),
            $"drawn as the FLIRT, with its legs ({(Copy()?.Visual as TrainVisual)?.Consist}, {Copy()?.TrackLegs.Length} legs)");
        if (Copy() is not { Visual: TrainVisual vis } copy) return;
        float worst = await WorstOff(vis, tracks);
        Expect(worst < 0.1f, $"every car of A's copy on the track here (worst front pivot {worst * 100f:F1} cm off the line)");
        var from = copy.GlobalPosition;
        await Seconds(1.5);
        float speed = (copy.GlobalPosition - from).Length() / 1.5f;
        Expect(speed > 5f, $"A's copy moves at {speed * 3.6f:F0} km/h");
        // the sounds of A's copy here (#2135), from what its pose carries: the motors under power, the horn, the brakes
        Expect(vis.Sounds is { MotorPlaying: true, MotorPitchNow: > 0.5f },
            $"A's copy's motors whine here (playing {vis.Sounds?.MotorPlaying}, pitch {vis.Sounds?.MotorPitchNow:F2})");
        Say("seen");
        if (!await Heard("A", "horn", 30)) { Fail("A never sounded its horn"); return; }
        bool high = await Until(() => vis.Sounds is { HornHighPlaying: true } && Train.HornOf(copy.Anim), 5);
        bool low = await Until(() => vis.Sounds is { HornLowPlaying: true }, 5);
        Expect(high && low, $"B hears A's horn on its copy, high then low (high {high}, low {low})");
        Say("heard");
        if (!await Heard("A", "braking", 20)) { Fail("A never braked"); return; }
        Expect(await Until(() => vis.Sounds is { HornHighPlaying: false, HornLowPlaying: false }, 5), "and it stops when A lets go");
        Expect(await Until(() => vis.Sounds is { AirPlaying: true }, 10), "B hears A's air brake apply");

        // ---- A's parked train (#2135): on the track here, then driven again ------------------------------
        if (!await Heard("A", "parked", 60)) { Fail("A never parked"); return; }
        bool parked = await Until(() => Parked() is { TrainOnTrack: true, Visual: TrainVisual }, 15);
        var pv = Parked()?.Visual as TrainVisual;
        Expect(parked && pv is { Consist: RollingStock.Flirt }, $"A's parked train here, a FLIRT on the track ({Parked()?.Name}, {pv?.Consist})");
        if (pv == null) return;
        float still = await WorstOff(pv, tracks, 30);
        Expect(still < 0.1f, $"every car of the parked train on the track here (worst front pivot {still * 100f:F1} cm off the line)");
        Say("seen parked");
        if (!await Heard("A", "back in", 40)) { Fail("A never got back in"); return; }
        Expect(await Until(() => Copy() is { Ride: RideKind.Train, Visual: TrainVisual } && Parked() == null, 15),
            $"A's copy drives a train again and the parked one is gone ({Copy()?.Ride}, {Parked()?.Name})");
        Say("seen back");
        await AboardB(me);
        await Heard("A", "done", 60);
    }

    /// <summary>The other player's copy here: the one player node that is not ours.</summary>
    private FootPlayer? Copy()
    {
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer p && p != Me && !p.IsMultiplayerAuthority()) return p;
        return null;
    }
}
