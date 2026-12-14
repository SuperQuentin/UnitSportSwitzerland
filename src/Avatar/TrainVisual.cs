using Godot;
using UnitSport.Player;
using UnitSport.World.Rail;

namespace UnitSport.Avatar;

/// <summary>
/// A driven train as drawn (#71): one <see cref="TrainCarRig"/> per vehicle of its consist, each in a top-level
/// <see cref="AnimatableBody3D"/> named <c>Section{k}</c> with the rig as its <c>Visual</c> (the passenger and deck lookups'
/// names), so the cars are solid and posed in world space whatever the player's body does. Freed with the ride's visual.
/// The owner poses it from its <see cref="TrackPath"/>; a remote copy from the legs it was sent and the body's place.
/// </summary>
public sealed partial class TrainVisual : Node3D
{
    /// <summary>The rail head over the lane graph's line (m): RoadMeshBuilder's raised rail, as the AI trains ride.</summary>
    public const float Lift = 0.2f;

    public int Consist { get; private set; }
    /// <summary>Drawn from its last slot's end (#2135, <see cref="RollingStock.Reversed"/>).</summary>
    public bool Reversed { get; private set; }
    public CarPlace[] Places { get; private set; } = [];
    public AnimatableBody3D[] Cars { get; private set; } = [];
    public TrainCarRig[] Rigs { get; private set; } = [];

    /// <summary>The train's sounds on its leading car (#2135), rebuilt with the cars.</summary>
    public TrainCabSounds? Sounds { get; private set; }

    private bool _reversed = true;

    public static TrainVisual Create(int consist, bool reversed = false)
    {
        var v = new TrainVisual { Name = "Train" };
        v.Build(consist, reversed);
        return v;
    }

    /// <summary>The consist's cars, built afresh (a remote copy told of another consist, or of the other end leading).</summary>
    public void Build(int consist, bool reversed = false)
    {
        foreach (var c in Cars) c.QueueFree();
        Consist = consist;
        Reversed = reversed;
        var spec = RollingStock.Spec(consist, reversed);
        Places = RollingStock.Layout(spec);
        Cars = new AnimatableBody3D[Places.Length];
        Rigs = new TrainCarRig[Places.Length];
        // the gangways between walkable cars open, the others shut (#2135)
        var open = TrainInterior.OpenEnds(spec);
        for (int k = 0; k < Places.Length; k++)
        {
            var p = Places[k];
            var rig = TrainCarRig.Create(p.Vehicle, p.Flipped, p.BogieFront, p.BogieRear);
            rig.Name = "Visual";
            rig.SetGangways(open[k].Front, open[k].Rear);
            var body = new AnimatableBody3D { Name = $"Section{k}", TopLevel = true, SyncToPhysics = false };
            body.AddChild(rig);
            var box = rig.NodeBox();
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Position = box.GetCenter() });
            AddChild(body);
            Styles.ZoomRanges.TrackTree(rig);
            Cars[k] = body;
            Rigs[k] = rig;
            rig.SetPantographs(TrainMeshBuilder.WireHeight, rig.Parts.PantoAt.Length > 1 ? (p.Flipped ? 0 : 1) : 0);
        }
        _reversed = !_reversed;
        SetDirection(forward: true);
        Sounds = Cars.Length > 0 ? TrainCabSounds.Create(Places[0].Half) : null;
        if (Sounds != null) Cars[0].AddChild(Sounds);
    }

    /// <summary>The train's sounds for this frame (#2135): the owner's cue from its dynamics, a remote copy's from the pose.</summary>
    public void Sound(float dt, in TrainSoundCue cue) => Sounds?.Step(dt, cue);

    /// <summary>The lamps for the way it runs: head lamps at the leading end, tail lamps at the other.</summary>
    public void SetDirection(bool forward)
    {
        if (forward != _reversed) return;
        _reversed = !forward;
        for (int k = 0; k < Rigs.Length; k++)
        {
            bool first = k == 0, last = k == Rigs.Length - 1;
            var head = forward ? TrainCarRig.Lamp.Head : TrainCarRig.Lamp.Tail;
            var tail = forward ? TrainCarRig.Lamp.Tail : TrainCarRig.Lamp.Head;
            Rigs[k].SetLamps(first ? head : TrainCarRig.Lamp.Off, last ? tail : TrainCarRig.Lamp.Off);
        }
    }

    /// <summary>
    /// The driver's eye in the leading cab, in world space: the first car's front cab facing along the train.
    /// Null before the cars are posed.
    /// </summary>
    public Transform3D? EyeFrame => Rigs.Length > 0 && Rigs[0].FrontEye() is { } eye && Cars[0].IsInsideTree()
        ? Cars[0].GlobalTransform * new Transform3D(Basis.Identity, eye) : null;

    /// <summary>
    /// Puts every car on <paramref name="path"/>: each a chord between its own pivots, lifted to the rail head and moved to its
    /// track (<see cref="PolylinePiece.Lateral"/>), its bogies turned to the track under them. Returns the first car's transform.
    /// </summary>
    public Transform3D Pose(TrackPath path)
    {
        var first = Transform3D.Identity;
        for (int k = 0; k < Places.Length; k++)
        {
            var p = Places[k];
            var (front, frontDir, fl) = path.At(p.Mid - p.Half);
            var (rear, rearDir, rl) = path.At(p.Mid + p.Half);
            front += Side(frontDir) * LateralOf(path.Legs[fl]);
            rear += Side(rearDir) * LateralOf(path.Legs[rl]);
            var dir = front - rear;
            if (dir.LengthSquared() < 1e-4f) dir = frontDir;
            dir = dir.Normalized();
            var at = (front + rear) * 0.5f + Vector3.Up * Lift;
            var t = new Transform3D(Flyer.Orient(dir, Vector3.Up, Vector3.Forward), at);
            Cars[k].GlobalTransform = t;
            Rigs[k].PoseBogies(YawFrom(dir, frontDir), YawFrom(dir, rearDir));
            if (k == 0) first = t;
        }
        return first;
    }

    /// <summary>Where the tracks are not loaded here (a remote copy far off): the cars in a line behind the first car's transform.</summary>
    public void PoseStraight(Transform3D head)
    {
        var back = head.Basis.Z.Normalized();
        for (int k = 0; k < Places.Length; k++)
            Cars[k].GlobalTransform = new Transform3D(head.Basis, head.Origin + back * (Places[k].Mid - Places[0].Mid));
    }

    /// <summary>
    /// Where a cab's door is in world space (#2135): the leading cab's (<paramref name="far"/> false) or the far end's, on the
    /// centre line <see cref="Player.TrainParking.CabDoor"/> from that end; null where that end has no cab or nothing is posed.
    /// </summary>
    public Vector3? CabDoor(bool far)
    {
        if (Cars.Length == 0) return null;
        var spec = RollingStock.Spec(Consist, Reversed);
        if (!(far ? RollingStock.CabAtRear(spec) : RollingStock.CabAtFront(spec))) return null;
        int k = far ? Cars.Length - 1 : 0;
        var p = Places[k];
        // the car's frame: -Z ahead, origin at its pivots' middle; its front (Mid - Front) ahead of that
        float ahead = p.Mid - p.Front;
        float z = far ? p.Length - ahead - Player.TrainParking.CabDoor : -ahead + Player.TrainParking.CabDoor;
        return Cars[k].GlobalTransform * new Vector3(0f, -Lift, z);
    }

    public void SetLever(float lever) { foreach (var r in Rigs) r.SetLever(lever); }
    public void SetDoors(float open) { foreach (var r in Rigs) r.SetDoors(open); }

    /// <summary>The leading cab's dials and lamps (#2135): the first car's front end as the train runs, the cab the driver sits in.</summary>
    public void SetCab(in CabReading reading) { if (Rigs.Length > 0) Rigs[0].SetCab(reading); }

    private static float LateralOf(TrackLeg leg) => leg.Piece is PolylinePiece p ? p.Lateral : 0f;
    private static Vector3 Side(Vector3 dir) => new Vector3(-dir.Z, 0, dir.X).Normalized();
    private static float YawFrom(Vector3 body, Vector3 track) => Mathf.Atan2(body.Cross(track).Y, body.Dot(track));
}
