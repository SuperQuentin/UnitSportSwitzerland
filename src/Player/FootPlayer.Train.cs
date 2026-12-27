using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Vehicles;
using UnitSport.World.Rail;

namespace UnitSport.Player;

/// <summary>
/// Driving a train (#71): the body rides the leading car, which the train's <see cref="TrackPath"/> places on the track each
/// step; the cars are top-level solid sections (<see cref="TrainVisual"/>). The owner sends the legs it runs on
/// (<see cref="TrackLegs"/>, only when they change); a remote copy resolves them in its own rail network and finds the head
/// from where the first car is, so every peer draws the cars on the same track.
/// </summary>
public partial class FootPlayer
{
    /// <summary>
    /// The legs a driven train covers, rearmost first, each piece's id (its complement where the leg runs against the piece's
    /// drawing): sent when they change, on every peer resolved in its own rail network (#71).
    /// </summary>
    [Export] public long[] TrackLegs { get; set; } = [];

    /// <summary>The track network driven trains use here: the check's fixture when one is set, else the traffic's rails.</summary>
    public static ITrackNetwork? TrackOverride;
    private static LaneGraphTracks? _laneTracks;
    /// <summary>The rails here, for the driven train, its copies and the parked trains (<c>VehicleBody.Train.cs</c>).</summary>
    internal static ITrackNetwork RailNetwork => TrackOverride ?? (_laneTracks ??= new LaneGraphTracks(() => World.Traffic.Current?.Rails));

    /// <summary>
    /// The network's rebuild count (<see cref="GraphTracks.Generation"/>) after taking the traffic's newest rails: each user
    /// compares its own last seen (#2135), since only the first to refresh a shared network learns it changed.
    /// </summary>
    internal static int RailGeneration(ITrackNetwork net)
    {
        if (net is LaneGraphTracks lanes) lanes.Refresh();
        return (net as GraphTracks)?.Generation ?? 0;
    }

    /// <summary>The timetabled trips this driver takes (#76 T3).</summary>
    public PlayerTrainTrips Trips => _trips ??= new PlayerTrainTrips(this);
    private PlayerTrainTrips? _trips;

    private int _trainGen = -1, _remoteGen = -1;

    /// <summary>A train is put down on a track this near the body, or not at all.</summary>
    public const float TrainReach = 30f;

    private readonly List<long> _legIds = new();
    private bool _trainLeftHeld, _trainRightHeld, _trainDoorHeld, _trainRevUpHeld, _trainRevDownHeld;
    private TrackPath? _remoteTrack;
    private long[] _remoteLegs = [];
    private Label? _trainHud;
    private readonly System.Text.StringBuilder _trainText = new();
    private string _trainShown = "";

    /// <summary>The train's state for the checks and the HUD: its route, dynamics and the limit it holds now and ahead (m/s).</summary>
    public (TrackPath? Path, TrainDynamics Dynamics, float Limit, float Target)? TrainState =>
        _ride is Train t ? (t.Path, t.Dynamics, _trainLimit, _trainTarget) : null;
    private float _trainLimit, _trainTarget;

    /// <summary>The cab's controls on the HUD, named per device (#71, `new-action-three-devices`).</summary>
    private const string ControlsLine = "{throttle} / {brake} lever   {jump} emergency   {move_left} / {move_right} next switch   "
        + "{shift_up} / {shift_down} reverser   {car_door} doors   {horn} horn";

    private void TrainPhysics(float dt, Train train)
    {
        Velocity = Vector3.Zero;
        if (_visual is not TrainVisual vis) { UpdateRideCamera(dt); return; }
        var net = RailNetwork;
        int gen = RailGeneration(net);
        if (gen != _trainGen) { _trainGen = gen; train.Path?.Resolve(); }
        if (train.Path is null && !PutTrainDown(train, net, vis)) return;
        var path = train.Path!;
        var dyn = train.Dynamics;
        var spec = train.Spec;
        float length = RollingStock.Length(spec);

        var input = SeatIndex == 0 ? RideInputNow() : new RideInput(0f, 0f, 0f, false);
        if (Drunk is { } drunk) input = drunk.Ride(input, dt);
        bool answer = input.Effort;

        // the next facing switch: A / D (stick left / right) set it, the same side again back to straight
        bool left = input.Steer < -0.5f, right = input.Steer > 0.5f;
        if (left && !_trainLeftHeld) { path.SetChoice(path.Choice == RouteChoice.Left ? RouteChoice.Straight : RouteChoice.Left); answer = true; }
        if (right && !_trainRightHeld) { path.SetChoice(path.Choice == RouteChoice.Right ? RouteChoice.Straight : RouteChoice.Right); answer = true; }
        (_trainLeftHeld, _trainRightHeld) = (left, right);

        // the reverser (shift up / down: RB / LB, a VR lever) and the doors (the door action: G / X, a VR poke), standing
        // only; a bot works the same through TrainReverser / TrainDoors
        bool standing = Mathf.Abs(dyn.Speed) < 0.1f;
        if (RideControls == null && SeatIndex == 0)
        {
            bool up = PlayerInput.Held(PlayerInput.ShiftUp), down = PlayerInput.Held(PlayerInput.ShiftDown);
            if (up && !_trainRevUpHeld) answer |= TrainReverser(+1);
            if (down && !_trainRevDownHeld) answer |= TrainReverser(-1);
            (_trainRevUpHeld, _trainRevDownHeld) = (up, down);
            bool door = PlayerInput.Held(PlayerInput.CarDoor);
            if (door && !_trainDoorHeld) answer |= TrainDoors();
            _trainDoorHeld = door;
        }
        // the horn (#2135): held to sound, H / D-pad left / VR R stick left or the desk's horn lever; a bot's HornHeld. Its
        // press answers the deadman as any control does
        bool horn = SeatIndex == 0 && (train.HornHeld || RideControls == null && PlayerInput.Held(PlayerInput.Horn));
        if (horn && !train.Horn) answer = true;
        train.Horn = horn;
        // pulling away shuts the doors; the traction waits for them
        if (!standing) train.DoorsWanted = false;
        train.Doors = Mathf.MoveToward(train.Doors, train.DoorsWanted ? 1f : 0f, Train.DoorRate * dt);
        float leverRate = (input.Throttle - input.Brake) * 1.2f;
        if (train.Doors > 0f && leverRate > 0f) leverRate = 0f;

        // the gravity along the track under each car, and the limits under the train and ahead of it
        float grade = 0f;
        for (int k = 0; k < vis.Places.Length; k++)
        {
            var (_, d, _) = path.At(vis.Places[k].Mid);
            grade -= RollingStock.Vehicles[vis.Places[k].Vehicle].MassT * 1000f * TrainDynamics.Gravity * d.Y;
        }
        float top = spec.TopKmh / 3.6f;
        float brakeAhead = spec.BrakeDecel * 0.5f;   // the target the cab shows: half the service brake, room for the air to build up
        _trainLimit = path.Limit(0f, length, brakeAhead, (_, _) => top);
        _trainTarget = path.Limit(dyn.StopDistance(Mathf.Abs(dyn.Speed)) + 300f, length, brakeAhead, (_, _) => top);
        bool onRack = path.Piece.Kind == TrackKind.Rack;
        // the train's own top speed (and on a rack its rack speed) caps both: the protection reads the same
        float own = onRack && spec.RackKmh > 0f ? Mathf.Min(top, spec.RackKmh / 3.6f) : top;
        _trainLimit = Mathf.Min(_trainLimit, own);
        _trainTarget = Mathf.Min(_trainTarget, own);
        dyn.Step(dt, leverRate, input.Handbrake, answer, grade, _trainLimit, onRack);

        // on along the track; the end of the loaded track or a buffer stop stops it dead
        float want = dyn.Speed * dt;
        float moved = path.Advance(want);
        if (Mathf.Abs(moved - want) > 1e-4f)
        {
            if (Mathf.Abs(dyn.Speed) > 3f) Announce("End of the track", false);
            dyn.Speed = 0f;
        }
        path.Ensure(Mathf.Max(400f, dyn.StopDistance(Mathf.Abs(dyn.Speed)) + 400f), length + 30f);
        path.Trim(Mathf.Max(600f, dyn.StopDistance(Mathf.Abs(dyn.Speed)) + 700f), length + 80f);

        var first = vis.Pose(path);
        vis.SetDirection(dyn.Speed >= -0.05f);
        vis.SetLever(dyn.Emergency ? -1f : dyn.Lever);
        vis.SetDoors(train.Doors);
        vis.SetCab(CabReading.Of(dyn, _trainLimit, train.Doors));
        vis.Sound(dt, train.SoundCue());
        PlaceOnTrain(first);
        _motion.Speed = Mathf.Abs(dyn.Speed);
        _motion.YawRate = 0f;
        LastRideInput = input;

        path.WriteIds(_legIds);
        if (!SameLegs(_legIds, TrackLegs)) TrackLegs = _legIds.ToArray();
        // a timetabled trip (#76 T3): offers, arrival, dwell, departure and the rating
        if (SeatIndex == 0) Trips.Step(dt, train, path);
        TrainHud(train, path);
        UpdateRideCamera(dt);
    }

    /// <summary>
    /// The reverser a step forward (+1) or back (-1) between F, 0 and R: standing only. The keyboard's, pad's and VR's way and a
    /// bot's (#837). True when it moved (that answers the deadman).
    /// </summary>
    public bool TrainReverser(int step)
    {
        if (_ride is not Train { Dynamics: var d } || Mathf.Abs(d.Speed) >= 0.1f) return false;
        int was = d.Reverser;
        d.Reverser = Mathf.Clamp(d.Reverser + Math.Sign(step), -1, 1);
        return d.Reverser != was;
    }

    /// <summary>Opens or shuts the doors, standing only ("Stop to open the doors" otherwise). A bot's way too (#837).</summary>
    public bool TrainDoors()
    {
        if (_ride is not Train train) return false;
        if (Mathf.Abs(train.Dynamics.Speed) >= 0.1f) { Announce("Stop to open the doors", false); return true; }
        train.DoorsWanted = !train.DoorsWanted;
        return true;
    }

    /// <summary>The train's doors asked open (a scripted driver reads it, #76 T3).</summary>
    public bool TrainDoorsOpen => _ride is Train { DoorsWanted: true };
    /// <summary>The doors still moving or open (the traction waits for them).</summary>
    public bool TrainDoorsMoving => _ride is Train { Doors: > 0f };

    /// <summary>The body on the first car, level, facing along it; the car's pitch in the (empty) visual's pose.</summary>
    private void PlaceOnTrain(Transform3D first)
    {
        var fwd = -first.Basis.Z;
        float yaw = Mathf.Atan2(-fwd.X, -fwd.Z);
        GlobalPosition = first.Origin;
        Rotation = new Vector3(0, yaw, 0);
        _motion.Yaw = yaw;
    }

    /// <summary>
    /// The train put on the nearest track within <see cref="TrainReach"/>, facing the way the body looks, its head moved on
    /// until the whole train is on track; refused ("No track here") with the body back on foot.
    /// </summary>
    /// <summary>
    /// A check's seam (#76 T3, <see cref="TrainServiceCheck"/>): the next train put down has its head on this piece, run this
    /// way, this far along it, instead of the nearest track the way the body looks. Taken once.
    /// </summary>
    internal static (long Piece, bool Forward, float Arc)? PutNextAt;

    private bool PutTrainDown(Train train, ITrackNetwork net, TrainVisual vis)
    {
        if (PutNextAt is { } at && net.Resolve(at.Piece, out var placed))
        {
            PutNextAt = null;
            return PutTrainOn(train, net, vis, new TrackLeg(placed, at.Forward), at.Arc);
        }
        if (net.Nearest(GlobalPosition, TrainReach) is not { } spot)
        {
            Announce("No track here", false);
            ApplyRide(RideKind.OnFoot, Vector3.Zero);
            return false;
        }
        var heading = -GlobalTransform.Basis.Z;
        var (_, along) = spot.Leg.Piece.Sample(spot.S);
        bool forward = along.Dot(heading) >= 0f;
        return PutTrainOn(train, net, vis, new TrackLeg(spot.Leg.Piece, forward), forward ? spot.S : spot.Leg.Piece.Length - spot.S);
    }

    private bool PutTrainOn(Train train, ITrackNetwork net, TrainVisual vis, TrackLeg leg, float arc)
    {
        // a parked train got back into keeps its consist (#2135); a new one takes the track's
        if (!train.KeepConsist && Train.ConsistFor(leg.Piece.Kind) is var want && want != train.Consist) train.UseConsist(want);
        if (vis.Consist != train.Consist || vis.Reversed != train.Reversed) vis.Build(train.Consist, train.Reversed);
        TrailerCode = train.Code;
        var path = new TrackPath(net, new TrackSpot(leg, arc));
        float length = RollingStock.Length(train.Spec);
        path.Ensure(500f, length + 30f);
        // not enough track behind (a buffer stop, the end of what is loaded): the head on until the last car is on it
        float behind = path.Arc;
        for (int i = 0; i < path.Leg; i++) behind += path.Legs[i].Piece.Length;
        if (behind < length + 1f) path.Advance(length + 1f - behind);
        train.Path = path;
        train.Tracks = net;
        foreach (var car in vis.Cars) AddCollisionExceptionWith(car);
        return true;
    }

    /// <summary>
    /// A remote copy's cars (#71): the legs it was sent, resolved in this peer's rail network, the head found from where the
    /// first car is (the body), every car posed on them; where a leg is not loaded here, in a line behind the first car.
    /// </summary>
    private void AnimateRemoteTrain()
    {
        if (_remoteRide is not Train train || _visual is not TrainVisual vis) return;
        var (consist, reversed) = TrainParking.FromCode(TrailerCode);
        // the copy's ride is the consist drawn (#2135): its decks and seats are read from it
        if (train.Code != TrailerCode) train.UseConsist(consist, reversed);
        if (vis.Consist != consist || vis.Reversed != reversed)
        {
            vis.Build(consist, reversed);
            foreach (var car in vis.Cars) AddCollisionExceptionWith(car);
        }
        var net = RailNetwork;
        int gen = RailGeneration(net);
        if (gen != _remoteGen) { _remoteGen = gen; _remoteLegs = []; }
        if (!ReferenceEquals(_remoteLegs, TrackLegs))
        {
            _remoteLegs = TrackLegs;
            _remoteTrack = TrackPath.FromIds(net, TrackLegs);
        }
        var bodyAt = GlobalPosition;
        if (_remoteTrack is { } path && path.Project(bodyAt - Vector3.Up * TrainVisual.Lift, vis.Places[0].Mid, 3f))
            vis.Pose(path);
        else
            vis.PoseStraight(new Transform3D(GlobalTransform.Basis, bodyAt));
        _ = train;
    }

    /// <summary>The cab or the chase camera for a check's pictures (#71); the player's own choice is V.</summary>
    public void SetTrainView(bool cockpit) => _thirdPerson = !cockpit;

    /// <summary>The leading cab's eye in the visual's frame (the body's: the visual sits at its origin), for the cockpit camera.</summary>
    private Transform3D? TrainEye() => (_visual as TrainVisual)?.EyeFrame is { } eye ? GlobalTransform.AffineInverse() * eye : null;

    private static bool SameLegs(List<long> a, long[] b)
    {
        if (a.Count != b.Length) return false;
        for (int i = 0; i < b.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    /// <summary>
    /// The driver's line on the screen: the notch, the speed against the limit now and ahead, the next switch and how it is set,
    /// the reverser, the doors and the alarms. Set only when it changes.
    /// </summary>
    private void TrainHud(Train train, TrackPath path)
    {
        if (Npc || Bot || !IsMultiplayerAuthority()) return;
        if (_trainHud == null)
        {
            var layer = new CanvasLayer { Name = "TrainHud", Layer = 5 };
            _trainHud = new Label
            {
                AnchorLeft = 0.5f, AnchorRight = 0.5f, AnchorTop = 1f, AnchorBottom = 1f,
                OffsetLeft = -480, OffsetRight = 480, OffsetTop = -140, OffsetBottom = -82,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            _trainHud.AddThemeFontSizeOverride("font_size", 20);
            _trainHud.AddThemeColorOverride("font_outline_color", new Color(0, 0, 0, 0.85f));
            _trainHud.AddThemeConstantOverride("outline_size", 6);
            layer.AddChild(_trainHud);
            AddChild(layer);
        }
        var d = train.Dynamics;
        var t = _trainText.Clear();
        int notch = d.Notch;
        t.Append(d.Emergency ? "EB" : notch > 0 ? $"P{notch}" : notch < 0 ? $"B{-notch}" : "N");
        t.Append("   ").Append(Mathf.RoundToInt(Mathf.Abs(d.Speed) * 3.6f)).Append(" / ").Append(Mathf.RoundToInt(_trainLimit * 3.6f)).Append(" km/h");
        if (_trainTarget < _trainLimit - 0.5f) t.Append(" (ahead ").Append(Mathf.RoundToInt(_trainTarget * 3.6f)).Append(')');
        t.Append(d.Reverser > 0 ? "   F" : d.Reverser < 0 ? "   R" : "   0");
        foreach (var sw in path.SwitchesAhead(800f))
        {
            t.Append("   switch ").Append(Mathf.RoundToInt(sw.Distance)).Append(" m: ")
                .Append(sw.Role == SwitchRole.Diverging ? $"diverging {sw.DivergingKmh:0}" : "straight");
            break;
        }
        if (path.Choice != RouteChoice.Straight) t.Append(path.Choice == RouteChoice.Left ? "   next: left" : "   next: right");
        if (train.Doors > 0f) t.Append("   DOORS");
        if ((d.Alarm & (TrainAlarm.DeadmanLamp | TrainAlarm.DeadmanBuzzer)) != 0) t.Append("   DEADMAN");
        if ((d.Alarm & TrainAlarm.DeadmanTripped) != 0) t.Append("   DEADMAN BRAKE");
        if ((d.Alarm & TrainAlarm.Intervention) != 0) t.Append("   OVERSPEED BRAKE");
        else if ((d.Alarm & TrainAlarm.Overspeed) != 0) t.Append("   OVERSPEED");
        if (path.Follow is not null) t.Append("   route: the service's");
        Trips.Hud(t);
        // the controls, as this device names them (InputHints, memoised): the lever, emergency, the next switch, reverser, doors
        t.AppendLine().Append(InputHints.Format(ControlsLine));
        if (t.Length != _trainShown.Length || !t.Equals(_trainShown)) _trainHud.Text = _trainShown = t.ToString();
    }

    /// <summary>
    /// Out of the cab (#2135): refused above <see cref="Train.DismountSpeed"/> ("Stop the train to get out"); stopped, the train
    /// is parked where it stands, rail-locked (<c>VehicleBody.Train.cs</c>: its legs and the head's place, posed on the track by
    /// every peer), and the driver steps down beside the cab. False when refused.
    /// </summary>
    private bool ParkTrain(Train train)
    {
        if (Mathf.Abs(train.Dynamics.Speed) > train.DismountSpeed)
        {
            Announce("Stop the train to get out", false);
            return false;
        }
        if (train.Path is { } path && Vehicles is { } vehicles)
        {
            // only the track under the train and a little either side: every leg must resolve on a peer to pose it there
            path.Trim(30f, RollingStock.Length(train.Spec) + 30f);
            // its riders go with it (#2135): the service moves them to the parked train's key in the same tick
            vehicles.Park(CaptureVehicle(wrecked: false) with { Velocity = Vector3.Zero, EngineOn = false }, this);
        }
        LeaveTrain(train);
        return true;
    }

    /// <summary>A train's place for its <see cref="VehicleState"/>: the legs' ids and the head's <see cref="TrackPath.Along"/>; none off the track.</summary>
    private (long[]? Ids, float Along) TrainPlace()
    {
        if (_ride is not Train { Path: { } path }) return (null, 0f);
        path.WriteIds(_legIds);
        return (_legIds.ToArray(), path.Along);
    }

    /// <summary>
    /// Back in a parked train (#2135, from <see cref="EnterVehicle"/>): the same consist on the same track, facing the same way,
    /// its reverser and doors as left; at the far end's cab (where <paramref name="stood"/> is nearer its door and the train has
    /// one there) it is driven from that end, the consist and the route turned round. Where its track is not loaded here, it
    /// is put down on the nearest track as a new one is, keeping its consist.
    /// </summary>
    private void ResumeTrain(VehicleState state, Vector3 stood)
    {
        var train = Train.Parked(state.Flags);
        var net = RailNetwork;
        _trainGen = RailGeneration(net);
        var path = state.Track is { Length: > 0 } ids ? TrackPath.FromIds(net, ids) : null;
        if (path != null)
        {
            path.PlaceAt(state.TrackArc);
            float length = RollingStock.Length(train.Spec);
            var lead = path.At(TrainParking.CabDoor).Pos;
            Vector3? far = RollingStock.CabAtRear(train.Spec) ? path.At(length - TrainParking.CabDoor).Pos : null;
            if (TrainParking.AtFarCab(stood, lead, far))
            {
                path = path.Reversed(length);
                // the other end leads: its own reverser, forward from its cab
                train.UseConsist(train.Consist, !train.Reversed);
            }
            path.Ensure(500f, length + 30f);
        }
        train.Path = path;
        train.Tracks = net;
        _ride = train;
        TrailerCode = train.Code;
        RefreshVisual(force: true);
        if (_visual is TrainVisual vis) foreach (var car in vis.Cars) AddCollisionExceptionWith(car);
    }

    /// <summary>Down from the cab (#71): beside its door on the ground, where getting in again finds it (#2135).</summary>
    private void LeaveTrain(Train train)
    {
        var frame = GlobalTransform;
        var right = frame.Basis.X with { Y = 0 };
        right = right.LengthSquared() > 1e-6f ? right.Normalized() : Vector3.Right;
        var door = (_visual as TrainVisual)?.CabDoor(far: false) ?? frame.Origin;
        var spot = door + right * 2.4f + Vector3.Up * 0.5f;
        // out of the cab: a trip driven ends here (#76 T3)
        Trips.End(completed: false);
        Trips.Offers.Clear();
        train.Path = null;
        train.Horn = false;
        TrackLegs = [];
        if (_trainHud?.GetParent() is { } layer) { layer.QueueFree(); _trainHud = null; _trainShown = ""; }
        ApplyRide(RideKind.OnFoot, Vector3.Zero);
        GlobalPosition = spot;
    }
}
