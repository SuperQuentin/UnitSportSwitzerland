using System.Linq;
using System.Threading.Tasks;
using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Vehicles;

namespace UnitSport.Player;

/// <summary>
/// <c>--traincheck [consist],aboard --world flat</c> (#2135): walking aboard the driven train, offline, a second body as the rider.
/// At a stand with the doors open the rider walks up a door's step into the first car with a saloon; the doors shut and the
/// train runs at 80 km/h; the rider walks through the gangway into the next car without a jump and sits in its first aisle seat
/// (the seat asked of <see cref="World.TransitService"/>, the train on no line); stopped and parked, the rider stays in that
/// seat of the parked train, and stays in it when the driver gets back in and drives off. With <c>shots</c>: the saloon, the
/// rider standing in the running train, and seated. The walk's helpers are shared with <see cref="TrainNetProbe"/>.
/// </summary>
public partial class TrainCheck
{
    /// <summary><c>aboard</c>: only the walk-aboard round (#2135).</summary>
    private static bool AboardOnly => Args.Contains("aboard");

    // ---- the walk's helpers (TrainNetProbe's too) ------------------------------------------------

    /// <summary>The car a rider boards (the first with a saloon and a gangway behind it) and the car it walks into; null where none.</summary>
    internal static (int From, int To)? AboardCars(TrainVisual vis)
    {
        var open = TrainInterior.OpenEnds(RollingStock.Spec(vis.Consist, vis.Reversed));
        for (int k = 0; k + 1 < vis.Places.Length; k++)
        {
            // the end behind it as the train runs: its own rear, or its front when it is turned
            bool behind = vis.Places[k].Flipped ? open[k].Front : open[k].Rear;
            if (behind) return (k, k + 1);
        }
        return null;
    }

    /// <summary>A point of car <paramref name="k"/> in its vehicle's own terms (authored x, height over the rail head, station), in the car's rig frame.</summary>
    internal static Vector3 CarLocal(TrainVisual vis, int k, float x, float y, float station)
    {
        var p = vis.Places[k];
        var v = RollingStock.Vehicles[p.Vehicle];
        var n = TrainMeshBuilder.Node(new Vector3(x, y, (v.PivotFront + v.PivotRear) * 0.5f - station));
        return p.Flipped ? new Vector3(-n.X, n.Y, -n.Z) : n;
    }

    /// <summary>The door a rider boards car <paramref name="k"/> by: the one nearest the car behind it.</summary>
    internal static RailDoor BoardingDoor(TrainVisual vis, int k)
    {
        var p = vis.Places[k];
        var doors = RollingStock.Vehicles[p.Vehicle].Doors;
        return p.Flipped ? doors.MinBy(d => d.At) : doors.MaxBy(d => d.At);
    }

    /// <summary>The first aisle seat of car <paramref name="k"/> (its index across the train).</summary>
    internal static int SeatIn(Train train, int k)
    {
        int best = -1;
        for (int i = 1; i < train.Seats.Length; i++)
            if (train.Seats[i].Section == k && (best < 0 || Mathf.Abs(train.Seats[i].Hip.X) < Mathf.Abs(train.Seats[best].Hip.X) - 0.1f)) best = i;
        return best;
    }

    /// <summary>
    /// A walk toward a point of car <paramref name="k"/>'s frame: read in the rider's own deck frame while it is in that car (#542:
    /// the drawn frame leads it by a frame's motion), else where the car is drawn. Stops within <paramref name="stop"/>.
    /// </summary>
    internal static Func<(Vector3 Wish, bool Run)> WalkTo(FootPlayer rider, Func<TrainVisual?> vis, int k, Vector3 local, float stop = 0.08f) => () =>
    {
        if (vis() is not { } v || k >= v.Rigs.Length) return (Vector3.Zero, false);
        var frame = rider.Decks.Frame is { } f && rider.DeckSection == k ? f : v.Rigs[k].GlobalTransform.Orthonormalized();
        var d = frame * local - rider.GlobalPosition;
        d.Y = 0f;
        float len = d.Length();
        return (len > stop ? d / len * Mathf.Clamp(len, 0.3f, 1f) : Vector3.Zero, false);
    };

    /// <summary>How far the rider is from a point of car <paramref name="k"/>'s frame (level), read as <see cref="WalkTo"/> does.</summary>
    internal static float FlatFrom(FootPlayer rider, Func<TrainVisual?> vis, int k, Vector3 local)
    {
        if (vis() is not { } v || k >= v.Rigs.Length) return 99f;
        var frame = rider.Decks.Frame is { } f && rider.DeckSection == k ? f : v.Rigs[k].GlobalTransform.Orthonormalized();
        var d = frame * local - rider.GlobalPosition;
        return new Vector2(d.X, d.Z).Length();
    }

    /// <summary>
    /// Watches a walk aboard, every physics frame: the most <c>DeckPos</c> moved between two frames in one car, and the jump where
    /// the car changed (the old spot carried into the new car's frame, against the new one), and whether it ever left the deck.
    /// </summary>
    internal sealed class WalkWatch(FootPlayer rider, Func<TrainVisual?> visual, string key)
    {
        public float MaxStep, MaxCross;
        public int Crossed;
        public bool Left;
        private int _section = -1;
        private Vector3 _pos;

        public void Sample()
        {
            if (rider.DeckOn != key) { Left = true; return; }
            if (visual() is not { } vis) return;
            int s = rider.DeckSection;
            var pos = rider.DeckPos;
            if (_section >= 0 && s == _section) MaxStep = Mathf.Max(MaxStep, pos.DistanceTo(_pos));
            else if (_section >= 0 && s < vis.Rigs.Length && _section < vis.Rigs.Length)
            {
                var carried = vis.Rigs[s].GlobalTransform.Orthonormalized().AffineInverse() * (vis.Rigs[_section].GlobalTransform.Orthonormalized() * _pos);
                MaxCross = Mathf.Max(MaxCross, pos.DistanceTo(carried));
                Crossed++;
            }
            _section = s;
            _pos = pos;
        }
    }

    // ---- the round ---------------------------------------------------------------------------

    private async Task AboardRound(FootPlayer me)
    {
        var transit = World.TransitService.Instance
            ?? World.TransitService.Create(this, () => GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>());
        // the visual read afresh each time: a view toggled (V) builds the train's cars again
        TrainVisual? Vis() => me.Visual as TrainVisual;
        if (Vis() is not { } vis || me.Vehicle is not Train train || me.TrainState is not { Dynamics: var dyn })
        {
            Expect(false, "a train to walk aboard");
            return;
        }
        if (AboardCars(vis) is not { } cars) { Expect(false, $"{RollingStock.Consists[vis.Consist].Name} has a gangway between two saloons"); return; }
        var (from, to) = cars;
        var layout = TrainInterior.Of(vis.Places[from].Vehicle)!;
        var door = BoardingDoor(vis, from);
        await ShotIn("saloon", vis, to, from, TrainInterior.Of(vis.Places[to].Vehicle)!);

        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        Expect(me.TrainDoors() && await Until(() => train.Doors >= 1f, 5), "the doors open at a stand");
        Expect(await Until(() => transit.OfKey(me.Name) is { Line: null }, 2) && transit.RecordOf(me.Name) is { Kind: World.TransitKind.Train, Line: "" },
            "the driven train is the service's, on no line (#2105's contract)");
        Expect(transit.RecordOf(me.Name) is { Doors: World.TransitDwell.Phase.Open }, "its record's doors read open from the driver's");

        // the rider on the ballast beside the door, walking up its step into the car
        var rider = new FootPlayer { Name = "Rider", Npc = true, Origin = _origin };
        AddChild(rider);
        rider.DebugLaunch(vis.Rigs[from].GlobalTransform * CarLocal(vis, from, -(layout.Half + 2.4f), 0.6f, door.At), Vector3.Zero);
        await Until(() => rider.IsOnFloor(), 3);
        var vestibule = CarLocal(vis, from, 0f, layout.Floor + 0.05f, door.At);
        rider.WalkControls = WalkTo(rider, Vis, from, vestibule);
        Expect(await Until(() => rider.DeckOn == me.Name && FlatFrom(rider, Vis, from, vestibule) < 0.2f, 20),
            $"the rider walked up the door's step into car {from + 1} (aboard '{rider.DeckOn}', car {rider.DeckSection}, {FlatFrom(rider, Vis, from, vestibule):F2} m off)");
        rider.WalkControls = () => (Vector3.Zero, false);

        // the doors shut, the train runs at 80 km/h with the rider standing in the vestibule
        me.TrainDoors();
        await Until(() => train.Doors <= 0f, 5);
        var watch = new WalkWatch(rider, Vis, me.Name);
        me.RideControls = TrainDriver.Controls(me, 87f);
        bool fast = await Until(() => { watch.Sample(); return dyn.Speed >= 78f / 3.6f; }, 90);
        Expect(fast && !watch.Left, $"the train runs at {dyn.Speed * 3.6f:F0} km/h with the rider standing aboard (left the deck {watch.Left})");
        await ShotBehind("aboard-standing", rider, Vis()!, from, layout, door.At);

        // through the gangway into the next car, to its first aisle seat
        int seat = SeatIn(train, to);
        var stand = train.StandSpot(seat) ?? Vector3.Zero;
        watch = new WalkWatch(rider, Vis, me.Name);
        float slowest = float.MaxValue;
        rider.WalkControls = WalkTo(rider, Vis, to, stand, 0.05f);
        bool there = await Until(() =>
        {
            watch.Sample();
            slowest = Mathf.Min(slowest, dyn.Speed * 3.6f);
            return rider.DeckSection == to && FlatFrom(rider, Vis, to, stand) < 0.12f;
        }, 40);
        rider.WalkControls = () => (Vector3.Zero, false);
        Expect(there && !watch.Left && watch.Crossed >= 1, $"the rider walked from car {from + 1} into car {to + 1} through the gangway at {slowest:F0}+ km/h"
            + $" (car {rider.DeckSection}, {FlatFrom(rider, Vis, to, stand):F2} m from the seat's place, left {watch.Left})");
        Expect(slowest >= 75f, $"the train ran at 80 km/h all along ({slowest:F0} km/h at the slowest)");
        Expect(watch.MaxCross < 0.25f && watch.MaxStep < 0.5f, $"without a jump: {watch.MaxCross * 100f:F1} cm across the joint, {watch.MaxStep * 100f:F1} cm in a frame");

        // sat down in it
        rider.TryInteract();
        bool sat = await Until(() => rider.Sitting, 3);
        float off = FootPlayer.SeatBodySpot(me, seat) is { } spot ? spot.DistanceTo(rider.GlobalPosition) : 99f;
        Expect(sat && rider.DeckOn == me.Name && rider.DeckSection == to && off < 0.3f,
            $"the rider sits in seat {seat}, car {to + 1} (sitting {rider.Sitting}, car {rider.DeckSection}, {off * 100f:F0} cm off it)");
        Expect(await Until(() => transit.RecordOf(me.Name)?.Taken(seat) == true, 2), $"the service holds seat {seat} as taken");
        await Seconds(3);
        off = FootPlayer.SeatBodySpot(me, seat) is { } still ? still.DistanceTo(rider.GlobalPosition) : 99f;
        Expect(rider.Sitting && off < 0.3f, $"carried in it at {dyn.Speed * 3.6f:F0} km/h ({off * 100f:F0} cm off)");
        await ShotBehind("aboard-seated", rider, Vis()!, to, TrainInterior.Of(vis.Places[to].Vehicle)!, null);

        // stopped and parked: the rider stays in its seat, now the parked train's
        me.RideControls = () => new RideInput(0f, 1f, 0f, true);
        await Until(() => Mathf.Abs(dyn.Speed) < 0.05f, 90);
        me.RideControls = () => new RideInput(0f, 0f, 0f, false);
        me.ExitVehicle();
        VehicleBody? parked = null;
        bool moved = await Until(() => (parked = Parked()) != null && rider.DeckOn == "v:" + parked.Name && !rider.DeckMoving, 4);
        Expect(moved && rider.Sitting && rider.DeckSection == to,
            $"parked, the rider is the parked train's rider, still seated in car {to + 1} ('{rider.DeckOn}', sitting {rider.Sitting}, car {rider.DeckSection})");
        if (parked == null) return;
        Expect(await Until(() => transit.RecordOf("v:" + parked.Name)?.Taken(seat) == true, 2), "and its seat went with it");
        off = FootPlayer.SeatBodySpot(parked, seat) is { } p ? p.DistanceTo(rider.GlobalPosition) : 99f;
        Expect(off < 0.3f, $"in the same seat of the parked train ({off * 100f:F0} cm off)");

        // the driver back in at the cab: the rider is the driven train's again, and rides on in its seat
        if (parked.TrainCabs is { } at && parked.Visual is TrainVisual pv)
            me.GlobalPosition = at.Lead + pv.Cars[0].GlobalTransform.Basis.X.Normalized() * 2.4f + Vector3.Up * 0.5f;
        Expect(me.TryGetIn() && await Until(() => me.TrainState is { Path: not null } && Parked() == null, 3), "the driver is back in the cab");
        Expect(await Until(() => rider.DeckOn == me.Name && !rider.DeckMoving, 4) && rider.Sitting,
            $"the rider is the driven train's again, seated ('{rider.DeckOn}', sitting {rider.Sitting})");
        Expect(await Until(() => transit.RecordOf(me.Name)?.Taken(seat) == true, 2), "its seat taken over by the driven train");
        if (me.TrainState is not { Dynamics: var again }) return;
        me.RideControls = TrainDriver.Controls(me, 40f);
        await Until(() => again.Speed > 8f, 30);
        var nv = (TrainVisual)me.Visual!;
        off = FootPlayer.SeatBodySpot(me, seat) is { } q ? q.DistanceTo(rider.GlobalPosition) : 99f;
        Expect(rider.Sitting && rider.DeckOn == me.Name && off < 0.3f && nv.Cars.Length > to,
            $"and rides on in it at {again.Speed * 3.6f:F0} km/h ({off * 100f:F0} cm off)");
        me.RideControls = () => new RideInput(0f, 1f, 0f, true);
        await Until(() => Mathf.Abs(again.Speed) < 0.05f, 60);
    }

    /// <summary>A shot inside car <paramref name="k"/>, from its far end toward the gangway to car <paramref name="toward"/>, eye high.</summary>
    private async Task ShotIn(string name, TrainVisual vis, int k, int toward, SaloonLayout l)
    {
        bool ahead = toward < k == !vis.Places[k].Flipped;   // the neighbour is at this vehicle's own front end
        float fromAt = ahead ? l.To - 1.2f : l.From + 1.2f;
        float toAt = ahead ? l.BodyFront : l.BodyRear;
        await ShotLocal(name, vis.Rigs[k], CarLocal(vis, k, 0.35f, l.Floor + 1.65f, fromAt), CarLocal(vis, k, 0f, l.Floor + 1.2f, toAt));
    }

    /// <summary>A shot inside car <paramref name="k"/> of the rider, from 3 m behind and to one side of it, toward the train's rear.</summary>
    private async Task ShotBehind(string name, FootPlayer rider, TrainVisual vis, int k, SaloonLayout l, float? at)
    {
        var rig = vis.Rigs[k];
        var local = rig.GlobalTransform.AffineInverse() * rider.GlobalPosition;
        if (rider.Sitting)
        {
            // seated: from the aisle in front of its face, a little higher, looking at it
            var face = rig.GlobalTransform.Basis.Inverse() * -rider.GlobalTransform.Basis.Z;
            face = new Vector3(face.X, 0f, face.Z).Normalized();
            var seen = new Vector3(0f, l.Floor + 1.55f, local.Z + face.Z * 1.9f);
            await ShotLocal(name, rig, seen, local + new Vector3(0f, 0.75f, 0f));
            return;
        }
        // toward the train's front, 3 m off, looking back at the rider (the train's rear is +Z in the rig)
        var eye = new Vector3(0.3f, l.Floor + 1.7f, local.Z - 3.2f);
        await ShotLocal(name, rig, eye, local + new Vector3(0f, 1.0f, 0f));
        _ = at;
    }

    /// <summary>A shot from a camera riding on <paramref name="rig"/> (its frame: it moves with the car).</summary>
    private async Task ShotLocal(string name, Node3D rig, Vector3 eye, Vector3 look)
    {
        if (!Shots || DisplayServer.GetName() == "headless") return;
        string dir = ProjectSettings.GlobalizePath("res://test_output/train");
        System.IO.Directory.CreateDirectory(dir);
        var was = GetViewport().GetCamera3D();
        var cam = new Camera3D { Fov = 70f, Near = 0.05f, Far = 4000f };
        rig.AddChild(cam);
        cam.Transform = new Transform3D(Basis.LookingAt(look - eye, Vector3.Up), eye);
        cam.MakeCurrent();
        for (int i = 0; i < 12; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string path = System.IO.Path.Combine(dir, $"train-{++_shot:D2}-{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print($"[train] wrote {path}");
        cam.QueueFree();
        was?.MakeCurrent();
    }
}
