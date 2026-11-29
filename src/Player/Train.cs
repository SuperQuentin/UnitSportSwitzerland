using Godot;
using UnitSport.World.Rail;

namespace UnitSport.Player;

/// <summary>
/// A train driven from its leading cab along the track (#71): one <see cref="RideKind.Train"/> for all rolling stock, its consist
/// (<see cref="RollingStock.Consists"/>) replicated in <c>FootPlayer.TrailerCode</c> (consist + 1). It does not roll on the
/// ground: <c>FootPlayer.TrainPhysics</c> steps its <see cref="Dynamics"/> and moves the head along its <see cref="Path"/>, the
/// body and the cars placed on the track each step. <see cref="Step"/> is never the train's motion.
/// </summary>
public sealed class Train : Rideable
{
    /// <summary>The consist the next train put down takes (the picker's by gauge; <c>--seat train:N</c> sets it).</summary>
    public static int Requested = -1;

    public Train() : this(RollingStock.InterCity) { }

    public Train(int consist)
    {
        Consist = Mathf.Clamp(consist, 0, RollingStock.Consists.Length - 1);
        Dynamics = new TrainDynamics(Spec);
    }

    public int Consist { get; private set; }
    public ConsistSpec Spec => RollingStock.Consists[Consist];
    public TrainDynamics Dynamics { get; private set; }

    /// <summary>The route the owner drives; null until the train is put on a track (and on a remote copy).</summary>
    public TrackPath? Path { get; set; }
    public ITrackNetwork? Tracks { get; set; }

    /// <summary>The doors: 0 shut, 1 open; opening or shutting, they move at <see cref="DoorRate"/>.</summary>
    public float Doors;
    public bool DoorsWanted;
    public const float DoorRate = 0.5f;

    /// <summary>Another consist, at a standstill only (a remote copy told of one, or the owner putting a new train down).</summary>
    public void UseConsist(int consist)
    {
        Consist = Mathf.Clamp(consist, 0, RollingStock.Consists.Length - 1);
        Dynamics = new TrainDynamics(Spec);
        Path = null;
    }

    public override RideKind Kind => RideKind.Train;
    public override string Label => "Train";
    public override string Blurb =>
        "A Swiss train on the nearest track, driven from its cab. {throttle} / {brake} work the controller lever (power "
        + "notches, brake notches), {jump} the emergency brake, {move_left} / {move_right} set the next switch, any control "
        + "answers the deadman.";

    public override bool IsVehicle => true;
    public override bool HasEngine => true;
    public override bool CanHop => false;
    public override float DismountSpeed => 1f;
    public override float ChaseDistance => 24f;
    public override float ChaseHeight => 6.5f;
    public override float BaseFov => 62f;
    public override float MaxFov => 75f;
    public override float BodyRadius => 1.4f;

    public override Node3D BuildVisual(int riderIndex, Avatar.Outfit outfit = default) => Avatar.TrainVisual.Create(Consist);

    /// <summary>Never the train's motion (see the class); keeps the speed the HUD and the feel read.</summary>
    public override void Step(in RideInput input, in RideGround ground, float dt, ref RideMotion motion) =>
        motion.Speed = Mathf.Abs(Dynamics.Speed);

    /// <summary>
    /// What a remote copy needs beyond where the first car is: the lever (X), the doors (Y), the way it runs (Z: +1 forward,
    /// -1 backing) and the alarms (W).
    /// </summary>
    public override Vector4 WritePose(Node3D visual, in RideMotion motion, in FlightMotion flight) =>
        new(Dynamics.Lever, Doors, Dynamics.Speed < -0.05f ? -1f : 1f, (float)Dynamics.Alarm);

    public override void AnimateRemote(Node3D visual, Vector4 pose, float dt)
    {
        if (visual is not Avatar.TrainVisual train) return;
        train.SetLever(pose.X);
        train.SetDoors(pose.Y);
        train.SetDirection(pose.Z >= 0f);
        // the cab's dials (#2135): the speed it is drawn at (its velocity is not sent), the rest from the pose
        var at = visual.GlobalPosition;
        // (a jump of more than 10 m in a frame is an origin shift or a new train, not speed)
        float moved = at.DistanceTo(_last);
        if (_hasLast && dt > 0f && moved < 10f) _remoteSpeed = Mathf.Lerp(_remoteSpeed, moved / dt, Core.MathX.Damp(3f, dt));
        (_last, _hasLast) = (at, true);
        // W's low five bits are the alarms (#2145 packs more flags over them)
        train.SetCab(CabReading.Remote(pose.X, pose.Y, (TrainAlarm)(Mathf.RoundToInt(pose.W) & 31), _remoteSpeed * 3.6f));
    }

    private Vector3 _last;
    private bool _hasLast;
    private float _remoteSpeed;

    /// <summary>The consist for a track of this kind when nothing asked for one: the metre-gauge unit on metre gauge and racks, else the InterCity.</summary>
    public static int ConsistFor(TrackKind kind) => Requested >= 0 ? Requested
        : kind is TrackKind.Metre or TrackKind.Rack ? RollingStock.MetreGauge : RollingStock.InterCity;

    /// <summary><c>train</c> or <c>train:N</c> (<see cref="RollingStock.Consists"/>[N]) for <c>--ride</c> / <c>--seat</c>.</summary>
    public static RideKind Named(string name)
    {
        if (name.Length > 6 && int.TryParse(name[6..], out int n)) Requested = Mathf.Clamp(n, 0, RollingStock.Consists.Length - 1);
        return RideKind.Train;
    }
}
