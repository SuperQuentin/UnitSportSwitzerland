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
    /// <summary>Driven from its last slot's end (#2135: got into at the far cab), its cars in the other order.</summary>
    public bool Reversed { get; private set; }
    public ConsistSpec Spec => RollingStock.Spec(Consist, Reversed);

    /// <summary>Where each car sits as it runs (<see cref="RollingStock.Layout"/>), laid out once per consist.</summary>
    public CarPlace[] Places => _places ??= RollingStock.Layout(Spec);
    private CarPlace[]? _places;

    /// <summary>The replicated code (<see cref="TrainParking.Code"/>): the consist + 1, and which end leads.</summary>
    public int Code => TrainParking.Code(Consist, Reversed);

    /// <summary>
    /// A parked train got back into (#2135): put down where there is track keeps its own consist, never the one the track's
    /// kind would pick.
    /// </summary>
    public bool KeepConsist { get; set; }
    public TrainDynamics Dynamics { get; private set; }

    /// <summary>The route the owner drives; null until the train is put on a track (and on a remote copy).</summary>
    public TrackPath? Path { get; set; }
    public ITrackNetwork? Tracks { get; set; }

    /// <summary>The doors: 0 shut, 1 open; opening or shutting, they move at <see cref="DoorRate"/>.</summary>
    public float Doors;
    public bool DoorsWanted;
    public const float DoorRate = 0.5f;

    /// <summary>Another consist, at a standstill only (a remote copy told of one, or the owner putting a new train down).</summary>
    public void UseConsist(int consist, bool reversed = false)
    {
        Consist = Mathf.Clamp(consist, 0, RollingStock.Consists.Length - 1);
        Reversed = reversed;
        _places = null;
        Dynamics = new TrainDynamics(Spec);
        Path = null;
    }

    public override RideKind Kind => RideKind.Train;
    public override string Label => "Train";
    public override string Blurb =>
        "A Swiss train on the nearest track, driven from its cab. {throttle} / {brake} work the controller lever (power "
        + "notches, brake notches), {jump} the emergency brake, {move_left} / {move_right} set the next switch, {horn} the horn (held), any "
        + "control answers the deadman.";

    public override bool IsVehicle => true;
    public override bool HasEngine => true;
    public override bool CanHop => false;
    public override float DismountSpeed => 1f;
    public override float ChaseDistance => 24f;
    public override float ChaseHeight => 6.5f;
    public override float BaseFov => 62f;
    public override float MaxFov => 75f;
    public override float BodyRadius => 1.4f;

    public override Node3D BuildVisual(int riderIndex, Avatar.Outfit outfit = default) => Avatar.TrainVisual.Create(Consist, Reversed);

    /// <summary>
    /// A parked train (#2135, <c>VehicleBody.Train.cs</c>): its own cars, solid, posed on the track by every peer. The body is
    /// the first car's frame.
    /// </summary>
    public override Node3D BuildParkedVisual(int riderIndex) => Avatar.TrainVisual.Create(Consist, Reversed);

    /// <summary>The first car's box in its own frame (origin at its pivots' middle on the rail head, -Z ahead): the reach and the size it presents.</summary>
    public override (Vector3 Centre, Vector3 Size) ParkedBox => CarBox(0);

    /// <summary>
    /// The cars behind the first, in a line (a parked train's boxes where nothing draws it, the dedicated server's: it has no
    /// rails to put them on). A drawn parked train collides with its cars' own boxes instead, on the track.
    /// </summary>
    public override IEnumerable<(Transform3D Pose, Vector3 Centre, Vector3 Size)> ExtraBoxes()
    {
        var places = Places;
        for (int k = 1; k < places.Length; k++)
        {
            var (centre, size) = CarBox(k);
            yield return (new Transform3D(Basis.Identity, Vector3.Back * (places[k].Mid - places[0].Mid)), centre, size);
        }
    }

    /// <summary>Car <paramref name="k"/>'s box in its own frame, from its published figures.</summary>
    private (Vector3 Centre, Vector3 Size) CarBox(int k)
    {
        var place = Places[k];
        var v = RollingStock.Vehicles[place.Vehicle];
        // its front is (Mid - Front) ahead of its pivots' middle, its rear the rest of its length behind
        float ahead = place.Mid - place.Front;
        return (new Vector3(0f, v.Roof * 0.5f, (v.Length - 2f * ahead) * 0.5f), new Vector3(v.Width, v.Roof, v.Length));
    }

    // ---- walking aboard (#2135) ----------------------------------------------------------------

    /// <summary>
    /// A deck per car with a saloon (<see cref="Avatar.TrainSaloon.Deck"/>), section = the car's index as the train runs, in its
    /// rig's frame (a turned car's deck turned with it): the gangways open between walkable cars, shut at a loco or the end.
    /// </summary>
    public override Avatar.VehicleDeck[] Decks => Aboard.Decks;

    /// <summary>The driver's seat in the leading cab first, then every passenger seat car by car (<see cref="TrainInterior.SeatIndices"/>), each knowing its car.</summary>
    public override Avatar.SeatAnchor[] Seats => Aboard.Seats;

    /// <summary>In the aisle in front of the seat (its knee room), in its car's frame.</summary>
    public override Vector3? StandSpot(int i) => i > 0 && i < Aboard.Stand.Length ? Aboard.Stand[i] : null;

    /// <summary>The seat's hip in the first car's frame, the train straight.</summary>
    public override Vector3 SeatPosition(int i)
    {
        var s = Seats[i];
        var places = Places;
        return s.Hip + Vector3.Back * (places[Mathf.Clamp(s.Section, 0, places.Length - 1)].Mid - places[0].Mid);
    }

    /// <summary>The cab is got into from its own door outside (<c>TrainCabs</c>), never from the saloon: riders cannot walk into it.</summary>
    public override bool DrivenFromInside => false;

    private (Avatar.SeatAnchor[] Seats, Vector3[] Stand, Avatar.VehicleDeck[] Decks) Aboard =>
        _aboard.TryGetValue(Code, out var known) ? known : _aboard[Code] = BuildAboard(Spec);

    private static readonly Dictionary<int, (Avatar.SeatAnchor[], Vector3[], Avatar.VehicleDeck[])> _aboard = new();

    private static (Avatar.SeatAnchor[], Vector3[], Avatar.VehicleDeck[]) BuildAboard(ConsistSpec spec)
    {
        var places = RollingStock.Layout(spec);
        var open = TrainInterior.OpenEnds(spec);
        var seats = new List<Avatar.SeatAnchor>();
        var stand = new List<Vector3>();
        var decks = new List<Avatar.VehicleDeck>();
        for (int k = 0; k < places.Length; k++)
        {
            var place = places[k];
            bool flip = place.Flipped;
            Vector3 Turn(Vector3 p) => flip ? new Vector3(-p.X, p.Y, -p.Z) : p;
            var parts = Avatar.TrainMeshBuilder.For(place.Vehicle);
            if (k == 0)
            {
                // the driver's seat: the cab at the train's front end, facing along it
                int end = flip ? 1 : 0;
                var hip = Turn(Avatar.TrainMeshBuilder.Node(parts.DriverHip[end]));
                seats.Add(new Avatar.SeatAnchor(0, hip, 0.22f, hip.Y - 0.72f));
                stand.Add(hip);
            }
            if (TrainInterior.Of(place.Vehicle) is not { } layout) continue;
            var deck = Avatar.TrainSaloon.DeckOf(layout, open[k].Front, open[k].Rear);
            decks.Add((flip ? deck.HalfTurned() : deck) with { Section = k });
            var (own, spots) = Avatar.TrainSaloon.SeatsOf(layout);
            for (int i = 0; i < own.Length; i++)
            {
                seats.Add(own[i] with { Section = k, Hip = Turn(own[i].Hip), Yaw = Mathf.Wrap(own[i].Yaw + (flip ? Mathf.Pi : 0f), -Mathf.Pi, Mathf.Pi) });
                stand.Add(Turn(spots[i]));
            }
        }
        return (seats.ToArray(), stand.ToArray(), decks.ToArray());
    }

    private static readonly Dictionary<int, Train> _ofCode = new();

    /// <summary>A train for a replicated code (<see cref="TrainParking.Code"/>), one per code: what a copy's decks and seats are read from.</summary>
    public static Train OfCode(int code)
    {
        if (_ofCode.TryGetValue(code, out var known)) return known;
        var (consist, reversed) = TrainParking.FromCode(code);
        var train = new Train(consist);
        train.UseConsist(consist, reversed);
        return _ofCode[code] = train;
    }

    /// <summary>A parked train's ride from its state's flags (<see cref="TrainParking.Pack"/>): its consist, the end it leads from, the reverser and doors.</summary>
    public static Train Parked(int flags)
    {
        var (consist, reversed, reverser, doors) = TrainParking.Unpack(flags);
        var train = new Train(consist);
        train.UseConsist(consist, reversed);
        train.Dynamics.Reverser = reverser;
        train.DoorsWanted = doors;
        train.Doors = doors ? 1f : 0f;
        train.KeepConsist = true;
        return train;
    }

    /// <summary>The flags a parked train keeps (<see cref="TrainParking.Pack"/>).</summary>
    public int PackFlags() => TrainParking.Pack(Consist, Reversed, Dynamics.Reverser, DoorsWanted);

    /// <summary>Never the train's motion (see the class); keeps the speed the HUD and the feel read.</summary>
    public override void Step(in RideInput input, in RideGround ground, float dt, ref RideMotion motion) =>
        motion.Speed = Mathf.Abs(Dynamics.Speed);

    /// <summary>The horn sounding (#2135): the horn action held, or <see cref="HornHeld"/>. Set each step by the owner.</summary>
    public bool Horn;
    /// <summary>A bot's or a check's hand on the horn (#837), as the steamer's <c>WhistleHeld</c>.</summary>
    public bool HornHeld;

    /// <summary>W's bits over the alarms' five (#2135): the horn, the emergency brake.</summary>
    public const int HornBit = 32, EmergencyBit = 64;

    /// <summary>
    /// What a remote copy needs beyond where the first car is: the lever (X), the doors (Y), the signed speed along the track
    /// (Z: its sign the way it runs, 0 standing counts forward) and in W the alarms (bits 0-4) + 32 the horn + 64 emergency.
    /// </summary>
    public override Vector4 WritePose(Node3D visual, in RideMotion motion, in FlightMotion flight) =>
        new(Dynamics.Lever, Doors, Dynamics.Speed < -0.05f ? Dynamics.Speed : Mathf.Max(0f, Dynamics.Speed),
            (float)Dynamics.Alarm + (Horn ? HornBit : 0) + (Dynamics.Emergency ? EmergencyBit : 0));

    public static TrainAlarm AlarmOf(Vector4 pose) => (TrainAlarm)(Mathf.RoundToInt(pose.W) & 31);
    public static bool HornOf(Vector4 pose) => (Mathf.RoundToInt(pose.W) & HornBit) != 0;
    public static bool EmergencyOf(Vector4 pose) => (Mathf.RoundToInt(pose.W) & EmergencyBit) != 0;

    /// <summary>The owner's sound cue this step, from its dynamics (#2135).</summary>
    public TrainSoundCue SoundCue() =>
        TrainSoundCue.From(Dynamics.Lever, Dynamics.Alarm, Dynamics.Emergency, Horn, Dynamics.Speed, Doors, Spec);

    public override void AnimateRemote(Node3D visual, Vector4 pose, float dt)
    {
        if (visual is not Avatar.TrainVisual train) return;
        train.SetLever(EmergencyOf(pose) ? -1f : pose.X);
        train.SetDoors(pose.Y);
        train.SetDirection(pose.Z >= 0f);
        // the cab's dials (#2135): the speed from the pose's signed speed (#2145), the alarms from W's low five bits, emergency from its bit
        train.SetCab(CabReading.Remote(EmergencyOf(pose) ? -1f : pose.X, pose.Y, AlarmOf(pose), Mathf.Abs(pose.Z) * 3.6f));
        // the same train heard as its driver hears it, from what the pose carries (the consist the visual was built for)
        var spec = RollingStock.Consists[Mathf.Clamp(train.Consist, 0, RollingStock.Consists.Length - 1)];
        train.Sound(dt, TrainSoundCue.From(pose.X, AlarmOf(pose), EmergencyOf(pose), HornOf(pose), pose.Z, pose.Y, spec));
    }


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
