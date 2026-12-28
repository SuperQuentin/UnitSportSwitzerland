using Godot;
using UnitSport.Core;
using UnitSport.Audio;
using UnitSport.Core;
using UnitSport.Avatar;
using UnitSport.Player;
using UnitSport.Terrain;
using Plane = UnitSport.Player.Plane;

namespace UnitSport.Vehicles;

/// <summary>
/// A vehicle standing (or falling, or burning) in the world with nobody in it.
///
/// <para>
/// While someone drives, the vehicle lives inside their <see cref="FootPlayer"/>: that body
/// already runs the proven ride and flight physics, the cameras and the tricks. The moment they
/// get out — or it crashes — its state (<see cref="VehicleState"/>) is handed to one of these, and
/// the vehicle carries on by itself: a bike freewheels to a stop and falls over, a plane abandoned
/// at full throttle flies on until it meets a mountain, a helicopter left in the air winds down
/// and drops. Getting in hands the state back. From the outside it is one continuous vehicle.
/// </para>
///
/// <para>
/// Physics runs on the authority only (whoever left it there) — the same client-authoritative
/// model the players use — and sleeps once the vehicle comes to rest, so a parked car park costs
/// nothing. Every peer watches <see cref="Wrecked"/>: the frame it flips, it explodes there too.
/// </para>
/// </summary>
public partial class VehicleBody : CharacterBody3D, Net.IInterestEntity, Core.IOriginShiftAware
{
    public const string Group = "vehicles";

    public RideKind Kind { get; private set; }
    public Rideable Ride { get; private set; } = null!;

    [Export] public bool Wrecked { get; set; }
    [Export] public float Health { get; set; }
    [Export] public bool EngineOn { get; set; }
    /// <summary>The craft's attitude, for a remote copy that only receives position and yaw: in this peer's world axes.</summary>
    [Export] public Quaternion Tilt { get; set; } = Quaternion.Identity;

    /// <summary>
    /// <see cref="Tilt"/> on the wire (#1503): in the local east-up-south at the body, so a peer whose axes turn from
    /// the sender's (a turned frame, the meridian convergence) draws the same attitude. Replicated after the place.
    /// </summary>
    [Export]
    public Quaternion NetTilt
    {
        get => _tiltEnu.At(Origin.Frame, Position).ToEnu(Tilt);
        // (an aircraft on rails poses itself on every peer, VehicleBody.Rail.cs)
        set { if (_place is not { Held: true }) Tilt = _tiltEnu.At(Origin.Frame, Position).FromEnu(value); }
    }
    private Core.EnuNear _tiltEnu;
    /// <summary>Rotor / prop spool as the authority simulates it; a remote copy used to guess it from <see cref="EngineOn"/>.</summary>
    [Export] public float Spool { get; set; }
    /// <summary>A car's open doors, one bit each (<see cref="CarRig.DoorLeft"/>..): left open for show, or by whoever just got out.</summary>
    [Export] public byte DoorsOpen { get; set; }
    /// <summary>
    /// The pallet in a parked tipper's body or mini dumper's skip (#615): 0, else
    /// <c>Pallets.Carried</c>. Set on its authority when the server lets someone load it
    /// (<see cref="VehicleManager.LoadBed"/>), replicated as its doors are, and in the flags it is
    /// handed to a driver with.
    /// </summary>
    [Export] public int BedLoad { get; set; }
    /// <summary>A truck's joints as its authority rolls it on (#162), for the copies: its trailer swings where it does.</summary>
    [Export] public Vector3 TrainAngles { get; set; }
    /// <summary>A boat's height over the waves (#302, <see cref="Boat.Heave"/>): copies draw it on their own waves.</summary>
    [Export] public float Heave { get; set; } = Boat.NoHeave;

    public IWorldGround? Terrain { get; set; }

    /// <summary>At rest and not simulated until someone claims it (a heartbeat replicates it).</summary>
    public bool Asleep => _asleep;

    /// <summary>This peer's origin, to put the position on the wire.</summary>
    public WorldOrigin Origin { get; private set; } = null!;

    /// <summary>The position on the wire (#185): published here after each physics step, applied on every other peer.</summary>
    private Net.NetPlace _place = null!;

    /// <summary>Where it is, origin-free: the last position published (by this peer, if it simulates it).</summary>
    public GlobalPos Global => _place.Global;

    /// <summary>Seconds since this became a wreck, on this peer — for despawning.</summary>
    public double WreckAge { get; private set; }
    /// <summary>A wreck is cleared this long after it blew up, s; on an airfield later, for the fire engines have to get there (#3006, every peer for itself).</summary>
    public double WreckStays { get; set; } = 90;

    /// <summary>Seconds with no player within range — for despawning.</summary>
    public double LonelyFor { get; set; }

    public long Owner { get; private set; }

    /// <summary>A parked bus's doors, one bit each (#162: open, they can be walked through; anyone works them by their buttons).</summary>
    public byte BusDoors => Ride is Truck { IsBus: true } or Steamer or Airliner ? DoorsOpen : (byte)0;

    /// <summary>A car's rig, for finding the door a player is at; null for anything else, or headless.</summary>
    public CarRig? Rig => _visual as CarRig;

    /// <summary>Its doors worked one by one, a car's or the pickup's (#463); null when it has none here (or headless).</summary>
    public IHingedDoors? Doors => _visual is IHingedDoors { DoorCount: > 0 } doors ? doors : null;

    /// <summary>
    /// The drawn machine, for outlining it (#261), and the frame of its first section (a parked
    /// train's others are its children named <c>Section{k}</c>). Null on a headless peer, but for a
    /// parked truck, bus or boat: an empty frame there, posed on the ground (#162) or on the waves
    /// (#378) as the model would be.
    /// </summary>
    public Node3D? Visual => _visual;

    /// <summary>
    /// Put down already standing (a dormant slot woken offline, #560): exactly where it was put and
    /// asleep, as a dedicated server places what it places. Not a hand's breadth up to fall onto
    /// the ground: the dormant copy it replaces stood there, and the drop was the wake's pop. A boat
    /// still floats: water is not a heightfield to fall through, and it rides the waves.
    /// </summary>
    public bool PlacedSettled { get; set; }

    private VehicleState _initial;
    private RideMotion _motion;
    private FlightMotion _flight;

    /// <summary>
    /// The shifter moves the body; a turning shift (an anchor frame's, #1430 H3) also turns what it
    /// keeps as directions: its velocity and its flight state. Nothing to do on a ground shift.
    /// </summary>
    public void OnOriginShifted(Core.OriginShift shift)
    {
        if (!shift.Turns) return;
        Velocity = shift.Direction(Velocity);
        _flight.Velocity = shift.Direction(_flight.Velocity);
        _flight.Yaw += shift.Yaw;
        _flight.Attitude = shift.Transform.Basis * _flight.Attitude;
    }
    private Node3D? _visual;
    private float _bikeRoll;
    private float _heavySpin;
    private float _restTime;
    private bool _asleep;
    private MultiplayerSynchronizer? _sync, _relay;

    // ---- entity interest (#689) ----
    public GlobalPos InterestAt => Global;
    /// <summary>The size it presents, m: the largest side of its parked box.</summary>
    public float InterestSize => Ride.ParkedBox.Size is var s ? Mathf.Max(s.X, Mathf.Max(s.Y, s.Z)) : 4f;
    /// <remarks>
    /// One parked in a hold (#418) goes where its carrier goes, which its own published position
    /// need not follow: it is sent to every peer, as before entity interest.
    /// </remarks>
    public float InterestRange(Net.Interest.View view) =>
        InHold ? float.MaxValue : Net.EntityInterestRules.VehicleRange(InterestSize, view.Far, view.FovDeg);
    public bool InterestBig => InHold || InterestSize > Net.EntityInterest.CellSize;
    public void RefreshInterest(long peer) => Net.EntityNet.Refresh(this, peer);
    public void RelayRate(bool moving) { if (_relay != null) _relay.ReplicationInterval = moving ? 0.05f : 2f; }

    /// <summary>
    /// Online, this peer only has the vehicle within its interest range (#689): its model fades out
    /// before that range and in after it, so it arrives invisible and leaves already gone, never popping.
    /// The range is the server's rule for this peer's own lens.
    /// </summary>
    private void FadeAtRange(Node visual)
    {
        float range = Net.EntityInterestRules.VehicleRange(InterestSize, GameSettings.Current.CameraFar, FootPlayer.BaseFov);
        foreach (var node in visual.FindChildren("*", nameof(GeometryInstance3D), recursive: true, owned: false))
            if (node is GeometryInstance3D g && g.VisibilityRangeEnd == 0f)
            {
                g.VisibilityRangeEnd = range * Net.EntityInterestRules.FadeEnd;
                g.VisibilityRangeEndMargin = range * Net.EntityInterestRules.FadeMargin;
                g.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
            }
    }
    private bool _anchored;
    private bool _charred;
    private bool _wasWrecked;
    private EngineSynth? _engineSound;
    private GpuParticles3D? _fire, _smoke;
    private readonly List<PhysicsBody3D> _ignoring = new();

    public static VehicleBody Create(VehicleState state, IWorldGround? terrain, WorldOrigin origin)
    {
        var v = new VehicleBody
        {
            Name = string.IsNullOrEmpty(state.Name) ? $"veh_local_{Interlocked.Increment(ref _localCounter)}" : state.Name,
            Terrain = terrain,
            Origin = origin,
            _initial = state,
            Kind = state.Kind,
            // the car with its preset and its garage parts on, the truck with its trailer: they are
            // part of it
            Ride = state.CreateRide() ?? new Bicycle(),
            Wrecked = state.Wrecked,
            // a car's doors, or a bus's (kept in its flags while it is driven)
            // an airliner's in its flags too (#416)
            DoorsOpen = (byte)((state.CreateRide() is Truck { IsBus: true } ? state.Flags >> 4
                : Airliner.IsAirliner(state.Kind) ? state.Flags >> 13 : state.DoorsOpen) & 15),
            Health = state.Health,
            EngineOn = state.EngineOn,
            Owner = state.Owner,
        };
        if (v.Ride is IBed { HasBed: true } bed) v.BedLoad = bed.BedLoad;
        if (v.Ride is Airliner own) own.Scheme = RailScheme(state.Name);
        if (state.Owner > 0) v.SetMultiplayerAuthority((int)state.Owner);
        return v;
    }

    private static int _localCounter;

    private bool Headless => DisplayServer.GetName() == "headless";

    public override void _Ready()
    {
        CollisionMask |= World.TreeColliders.Layer;   // a runaway car stops at a trunk
        AddToGroup(Group);
        // parked across an open doorway, it is seen on both sides of it
        AddToGroup(Interiors.DoorwayGhosts.Group);
        // the record's heading and velocity are in GlobalPos's axes at its place: this world's here (#1503)
        var s = _initial with
        {
            Yaw = Origin.Frame.WorldYawOfGrid(_initial.Position, _initial.Yaw),
            Velocity = Origin.Frame.WorldOfGrid(_initial.Position, _initial.Velocity),
        };
        // A hand's breadth up. The terrain collision is a one-sided heightfield, and a box whose
        // bottom starts exactly on it — a vehicle parked from where the rider stood — begins a
        // hair inside it and falls straight through the world (measured: a parked bike 125 m
        // under the mountain five seconds later). From just above, it settles onto it.
        Position = Origin.ToWorld(s.Position) + Vector3.Up * 0.15f;
        AddChild(_place = new Net.NetPlace(Origin, s.Position, _initial.Yaw, _initial.Velocity));
        Rotation = new Vector3(0, s.Yaw, 0);
        // a flyer's drawn attitude (replicated): its heading until its own flight model poses it. A
        // server-placed aircraft (#422) is never flown there, and its copies drew it facing north
        if (Ride is Flyer) Tilt = new Quaternion(Vector3.Up, s.Yaw);
        Velocity = s.Velocity;
        // parked in a hold (#418, VehicleBody.Hold.cs): carried, no physics of its own
        BeginHold(s);
        // a parked train (#2135, VehicleBody.Train.cs): rail-locked, asleep for good
        BeginTrain(s);

        var box = Ride.ParkedBox;
        // a ship's hull as drawn (#378), else the box
        AddChild(Ride.BuildParkedHull() is { } shaped
            ? new CollisionShape3D { Name = "Hull", Shape = shaped }
            : new CollisionShape3D { Name = "Hull", Shape = new BoxShape3D { Size = box.Size }, Position = box.Centre });
        // a parked train's trailer, a drawbar trailer's body: each section its own box, where it stands
        int extra = 0;
        foreach (var (pose, centre, size) in Ride.ExtraBoxes())
            AddChild(new CollisionShape3D
            {
                Name = $"Section{++extra}",
                Shape = new BoxShape3D { Size = size },
                Transform = pose * new Transform3D(Basis.Identity, centre),
            });
        FloorMaxAngle = Mathf.DegToRad(50f);

        _motion = new RideMotion { Speed = MathX.FlatLength(s.Velocity), Yaw = s.Yaw };
        if (Ride is Boat boat) BeginBoat(boat, s);
        if (Ride is Flyer flyer)
        {
            flyer.Begin(ref _flight, s.Velocity, s.Yaw);
            _flight.Control = s.Throttle;
            // a vehicle left running keeps turning; one left in the air is already up to speed
            _flight.Spool = s.EngineOn ? 1f : 0f;
            // an airliner left running idles; its levers are in its own state (#414)
            if (Ride is Airliner idling) _flight.Spool = idling.State.Spool = s.EngineOn ? idling.Spec.IdleSpool : 0f;
        }

        var replication = new SceneReplicationConfig();
        // the place, then its turn and velocity in the ENU there (#1503: never this world's rotation or velocity)
        foreach (var prop in Net.NetPlace.Properties.Concat(new[] { Net.NetPlace.Turn, Net.NetPlace.Velocity, ".:Wrecked", ".:Health", ".:EngineOn", ".:NetTilt", ".:Spool", ".:DoorsOpen", ".:TrainAngles", ".:Heave", ".:BedLoad" }))
            replication.AddProperty(prop);
        // states that change a few times per life of a vehicle go reliably on change; the motion
        // at 20 Hz while it moves (every frame before, for a bike standing in a field for hours)
        foreach (var prop in new[] { ".:Wrecked", ".:Health", ".:EngineOn", ".:DoorsOpen", ".:BedLoad" })
            replication.PropertySetReplicationMode(prop, SceneReplicationConfig.ReplicationMode.OnChange);
        var sync = _sync = new MultiplayerSynchronizer
        {
            Name = "Sync", RootPath = new NodePath(".."), ReplicationConfig = replication,
            ReplicationInterval = 0.05f,
        };
        sync.SetMultiplayerAuthority(GetMultiplayerAuthority());
        // only to the peers near enough to have it (#689), a client's vehicle relayed by the server
        _relay = Net.EntityNet.Add(this, sync, 0.05f);

        // Placed by the dedicated server itself (VehicleManager.Place): the server has no ground
        // collision to simulate it on, so it stands exactly where it was put, asleep, until a
        // player claims it. The hand's breadth above is for a body that falls onto the ground.
        if (PlacedSettled && IsMultiplayerAuthority())
        {
            Position = Origin.ToWorld(s.Position);
            if (Ride is not Boat) _asleep = true;
        }
        if (Net.NetworkManager.DedicatedServer && IsMultiplayerAuthority())
        {
            Position = Origin.ToWorld(s.Position);
            _asleep = true;
            sync.ReplicationInterval = 2f;
            // a boat it placed (the steamer at its pier, #303): its height over the still water, so
            // every peer draws it riding its own copy of the waves (the server never simulates it)
            if (Ride is Boat && World.WaterField.TryGetStill(Position, out float still, out _)) Heave = Position.Y - still;
        }

        if (!Headless)
        {
            _visual = Ride.BuildParkedVisual((int)Math.Max(1, Owner));
            _visual.Name = "Visual";
            AddChild(_visual);
            TrainBoxesOff();
            if (Multiplayer.MultiplayerPeer is not (null or OfflineMultiplayerPeer) && !Multiplayer.IsServer()) FadeAtRange(_visual);
            // parked near music (#734): the body bounces on its springs, the wheels and the collider stay
            if (_visual is Items.IBeatReactive reactive) Items.BeatField.Add(reactive, _visual);
            else if (_visual.FindChildren("*", "", true, false).OfType<Items.IBeatReactive>().FirstOrDefault() is { } inner)
                Items.BeatField.Add(inner, _visual);
            // (a train's cars are top-level sections, posed on the track: no one box round the frame)
            if (OnRails && Airliner.TypeOf(Ride.Kind) is { } type && Avatar.Fleet.FleetModels.Bounds(type) is { } hull) Hurtbox.Of(_visual, hull);
            else if (Ride is not Train) Hurtbox.Fit(_visual, AlikeOf(Ride), Ride);
            // (one on rails gets its engines' sound once they run, VehicleBody.Rail.cs)
            if (!OnRails && Ride is Helicopter or Plane or Airliner or IEngined)
            {
                var profile = Ride is IEngined parked ? parked.Sound
                    : Ride is Helicopter ? EngineProfile.Turboshaft : Ride is Airliner parkedJet ? parkedJet.Sound : EngineProfile.PistonAero;
                _engineSound = new EngineSynth(profile, spatial: true, seed: (int)Math.Max(1, Owner));
                AddChild(_engineSound);
            }
        }
        else if (Ride is Train)
        {
            // a parked train (#2135) headless too: its cars are its collision, posed on the track wherever there are rails
            _visual = Ride.BuildParkedVisual(1);
            _visual.Name = "Visual";
            AddChild(_visual);
            TrainBoxesOff();
        }
        else if (Ride is Truck or ParkedTrailer or Boat or Airliner { Walkable: true })
        {
            // Headless (the server, a check) nothing is drawn, but the frame the model would stand in
            // still matters: a parked bus's decks are walked in it, and its guests found by it
            // (#162). Its box rests on whatever it touches, a metre off the road at a door on a
            // crest; the frame is posed on the ground axle by axle, as the model is.
            _visual = new Node3D { Name = "Visual" };
            // (a boat: one section, posed by DrawBoat as its model is; its deck is walked in it,
            // #303, and its hull's collision box follows it, #378)
            int sections = Ride is Truck train ? train.Train.Count : Ride is ParkedTrailer lone ? lone.Bodies.Count : 1;
            for (int k = 1; k < sections; k++) _visual.AddChild(new Node3D { Name = $"Section{k}" });
            AddChild(_visual);
        }

        _wasWrecked = Wrecked;
        if (Wrecked && !Drowned)
        {
            Char();
            // A fresh wreck (a crash just now) goes up where every peer can see it. One spawned
            // for a late joiner has long since stopped exploding.
            if (VehicleState.Now - s.SpawnedAt < 3.0) Detonate();
        }

        if (!IsMultiplayerAuthority()) SetPhysicsProcess(false);
        else if (!_asleep && !OnRails) SetAnchored(true);

        // a train stands on the ground from its first drawn frame, not one frame later from _Process,
        // where it showed level at its origin first (#560)
        if (_visual != null) StandOnGround(0f);

        // Someone just got out of this car: it arrives with their door open (in the spawn state,
        // so every peer starts with it open), and the authority shuts it behind them — unless they
        // had left it open on purpose, when the state does not ask for it. Opening it here instead
        // was never seen: the synchronizer only sends changes from the values it first sees.
        if (IsMultiplayerAuthority() && (s.DoorsOpen & VehicleState.DriverDoorShuts) != 0 && VehicleState.Now - s.SpawnedAt < 3.0)
            _shutDriverIn = 1f;

        // whoever just got out is right beside (or inside) the box: ignore them while they clear it
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is PhysicsBody3D body && body.GlobalPosition.DistanceTo(Position) < 15f)
            {
                AddCollisionExceptionWith(body);
                _ignoring.Add(body);
            }
    }

    public override void _ExitTree()
    {
        TractorBeams.Unregister(this);
        SetAnchored(false);
        Unhook();
    }

    /// <summary>
    /// A moving vehicle needs ground loaded under it with collision, like a player does, or an
    /// abandoned plane flies out of the streamed world and falls through where terrain should be.
    /// Parked, it lets go of that.
    /// </summary>
    private void SetAnchored(bool on)
    {
        if (Terrain == null || on == _anchored) return;
        _anchored = on;
        if (on) Terrain.AddAnchor(this, collision: true);
        else Terrain.RemoveAnchor(this);
    }

    /// <summary>
    /// Claimed: out of the world at once, until it is freed (offline, at the end of the frame;
    /// online, when the server's despawn arrives). The driver who took it stands where its box is,
    /// and a step against it shoved the bus they had just got into up onto its roof (#323).
    /// </summary>
    public void Retire()
    {
        CollisionLayer = 0;
        CollisionMask = 0;
        Visible = false;
        SetPhysicsProcess(false);
        RemoveFromGroup(Group);
        RetireTrain();
    }

    /// <summary>What this vehicle is right now, for handing it to a driver.</summary>
    /// <remarks>
    /// Heading from the body's own yaw, which is replicated: the server captures vehicles it
    /// never simulated, so their flight state there is whatever they were parked with.
    /// </remarks>
    public VehicleState Capture() => new(Kind, Global,
        // in GlobalPos's axes at its place, as a record keeps them (#1503)
        Origin.Frame.GridYawOf(Position, Rotation.Y), _inHold ? Vector3.Zero : Origin.Frame.GridOfWorld(Position, Velocity), Health, EngineOn, Wrecked,
        _flight.Control, VehicleState.Now, Owner, Name, _initial.Headlights, _initial.RoofOpen, _initial.Tuning,
        Ride is Truck { IsBus: true } ? (byte)0 : DoorsOpen, _initial.Setup,
        // a boat's attitude as it floats now (#302; the replicated one, which the server has too)
        // an airliner's in the air (#456), none on the ground (the server never flew it: its speed says)
        _initial.Train, Ride is Boat ? new Basis(Tilt).GetEuler()
            : Ride is Airliner jet ? (jet.State.OnGround || Velocity.LengthSquared() < Airliner.FlyingSpeed * Airliner.FlyingSpeed ? default : new Basis(Tilt).GetEuler()) : _initial.Angles,
        // a bus's doors as they are now, where a truck keeps them
        Ride is Truck { IsBus: true } ? (_initial.Flags & ~(15 << 4)) | ((DoorsOpen & 15) << 4)
            : Ride is Airliner ? (_initial.Flags & ~(15 << 13)) | ((DoorsOpen & 15) << 13)
            // a tipper's or a mini dumper's pallet as it is now (#615): loaded since it was parked
            : Ride is IBed { HasBed: true } bed ? bed.FlagsWithBed(_initial.Flags, BedLoad) : _initial.Flags, _initial.Load,
        _initial.Radio, _initial.Cd,
        // in a hold (#418): its carrier now (it may have changed hands since it was parked) and its spot
        HoldPlace.Key, HoldPlace.Section, HoldPlace.Pos, HoldPlace.Yaw, _initial.Oid,
        // a parked train never moves (#2135): its place on the track as it was parked
        _initial.Track, _initial.TrackArc);

    /// <summary>Which vehicle this is to the object containers (#689); 0 = not persisted.</summary>
    public long Oid => _initial.Oid;

    /// <summary>The live station its radio plays, as the driver left it (spawn data only: nobody tunes a parked car).</summary>
    public int Radio => _initial.Radio;

    /// <summary>The CD its stereo plays (<c>Items.RadioPlay</c>), as the driver left it; empty for none. Spawn data only (#211).</summary>
    public string Cd => _initial.Cd;

    /// <summary>A lone trailer standing here, waiting for a truck; null for anything else.</summary>
    public ParkedTrailer? Trailer => Ride as ParkedTrailer;

    /// <summary>Authority: seconds until the driver's door, open from getting out, shuts.</summary>
    private float _shutDriverIn;

    /// <summary>Opens or shuts one door. The authority's call: others ask <see cref="VehicleManager.ToggleDoor"/>.</summary>
    public void ToggleDoor(byte bit)
    {
        if (Wrecked || OnRails || Ride is not (Car or Truck { IsBus: true } or Truck { CarDoors: true } or Steamer or Airliner)) return;
        DoorsOpen ^= (byte)(bit & 15);
        _shutDriverIn = 0f;   // a door someone chose to leave open stays open
    }

    private readonly HashSet<FootPlayer> _guests = new();
    private PhysicsBody3D[]? _self;
    private Func<int, Node3D?>? _frameOf;

    /// <summary>
    /// Too high to wait for the ground (#1741): more than <see cref="CollisionReach.AirGapM"/> over it, where no world
    /// builds collision for a body (the earth world's patches never come under an airborne one), or a flyer in the air
    /// over ground not streamed yet. An aircraft left flying by its pilot stood still in the sky under <c>--frame
    /// earth</c> waiting for a patch that never came, and the walker who stood up fell out of it.
    /// </summary>
    private bool Aloft()
    {
        if (IsOnFloor()) return false;
        if (Terrain!.TryGetHeight(GlobalPosition, out float ground)) return GlobalPosition.Y - ground > CollisionReach.AirGapM;
        return Ride is Flyer;
    }

    public override void _PhysicsProcess(double delta)
    {
        // a parked bus: people walking in it or up to its doors do not shove it (#162)
        // (a parked train's cars are kinematic and never shoved: nothing to watch, #2135)
        if (Ride.Walkable && Ride is not Train) FootPlayer.WatchGuests(this, Ride, _guests, _self ??= new PhysicsBody3D[] { this }, _frameOf ??= k => k == 0 ? Visual ?? this : Visual?.GetNodeOrNull<Node3D>($"Section{k}"));
        float dt = (float)delta;
        _life += dt;
        ReleaseIgnored();
        // a parked train is rail-locked (#2135): no physics at all, whatever would wake it
        if (Ride is Train) return;
        // airstairs in the way of an aircraft taxiing off are shoved clear, asleep or not (#417)
        if (Ride is Airstairs) PushAirstairs(dt);
        // an airport's aircraft (#2606, VehicleBody.Rail.cs): moved by air traffic alone
        if (OnRails) return;
        // in a UFO's tractor beam (#861, VehicleBody.Beam.cs): the beam moves it
        if (BeamHolding(dt)) return;
        // a transit vehicle's pilot on the server (#2105, VehicleBody.Transit.cs): the pilot moves it
        if (PilotHolding(dt)) return;
        if (_asleep || _inHold) return;

        // Parked in a garage or a barn: down where the interiors are, on a floor that is only there
        // while this peer has that interior built. Without it, hold still rather than fall; and the
        // terrain overhead is not ground to be rescued onto.
        bool inside = Interiors.InteriorManager.InInteriorSpace(GlobalPosition);
        if (inside && Interiors.InteriorManager.Instance?.LayoutAt(GlobalPosition) == null) return;

        // hold still until the ground is there; a vehicle dropped over unstreamed terrain would
        // otherwise fall through the world before it arrived
        if (!inside && Terrain != null && !Terrain.HasCollisionAt(GlobalPosition) && !Aloft()) return;

        // the player's safety net, for vehicles: never under the terrain surface
        if (!inside && Terrain != null && Terrain.TryGetHeight(GlobalPosition, out float ground) && GlobalPosition.Y < ground - 1f
            && !Terrain.InTunnel(GlobalPosition) && !Terrain.InPit(GlobalPosition) && !Terrain.FloorBelow(this, GlobalPosition, GetRid()))
        {
            GlobalPosition = GlobalPosition with { Y = ground + 0.2f };
            Velocity = Velocity with { Y = 0f };
            _flight.Velocity = _flight.Velocity with { Y = 0f };
        }

        bool onFloor = IsOnFloor();
        if (Wrecked) StepWreck(dt, onFloor);
        else if (Ride is Flyer flyer) StepFlyer(dt, onFloor, flyer);
        else if (Ride is Boat boat) StepBoat(dt, boat);   // #302, VehicleBody.Boat.cs
        else if (Ride.Driverless) StepDriverless(dt, onFloor);
        else StepRolling(dt, onFloor);
        _place.Publish(GlobalPosition);

        // at rest long enough: sleep, and stop asking for collision
        // (a boat: barely moving on water too flat to move it, or aground)
        bool still = Ride is Boat ? _boatCalm : onFloor && Velocity.LengthSquared() < 0.04f && _flight.Spool < 0.05f && Mathf.Abs(_spin) < 0.05f;
        _restTime = still ? _restTime + dt : 0f;
        if (_restTime > 1f)
        {
            _asleep = true;
            Velocity = Vector3.Zero;
            // asleep it cannot move until someone claims it (a new node): a heartbeat is enough
            if (_sync != null) _sync.ReplicationInterval = 2f;
            SetAnchored(false);
        }
    }

    private void StepWreck(float dt, bool onFloor)
    {
        var v = Velocity;
        v.Y = onFloor ? Mathf.Min(v.Y, 0f) : v.Y - Rideable.Gravity * dt;
        var flat = new Vector3(v.X, 0, v.Z).MoveToward(Vector3.Zero, (onFloor ? 8f : 0.5f) * dt);
        Velocity = new Vector3(flat.X, v.Y, flat.Z);
        MoveAndSlide();
    }

    /// <summary>
    /// A craft with nobody at the controls: stick centred, nothing on the collective. A plane keeps
    /// whatever throttle it was left at; a helicopter has no pilot to hold the collective, so it
    /// is flown as if its engine were off — it winds down and autorotates to the ground.
    /// </summary>
    /// <summary>Seconds since this vehicle was put into the world.</summary>
    private float _life;
    private const float SettleTime = 1f;

    private void StepFlyer(float dt, bool onFloor, Flyer flyer)
    {
        float clearance = Terrain != null && Terrain.TryGetHeight(GlobalPosition, out float g) ? GlobalPosition.Y - g : 999f;
        // on the ground nobody leaves a plane without its brakes on (lever fully back is the
        // brake); in the air the lever stays where the pilot left it
        var input = new FlightInput(Vector2.Zero, 0f, 0f, 0f, onFloor ? 1f : 0f, false, false, _flight.Yaw,
            Engine: EngineOn && Ride is not Helicopter, Piloted: false);
        // a saucer (or a shuttle, #1492) left in orbit keeps flying it on the server (#1480): in doubles, its body only following
        if (flyer is ISpacecraft { Space: { } space })
            space.Place = new Player.SpacePlace(Origin.Frame, GlobalPosition, Origin.AltitudeOf(GlobalPosition), Net.ClockSync.SimNow, Contacts: false);
        flyer.Fly(input, new FlightEnv(onFloor, clearance), dt, ref _flight);
        Rotation = new Vector3(0, _flight.Yaw, 0);

        Velocity = _flight.Velocity;
        MoveAndSlide();

        var real = GetRealVelocity();
        var lost = _flight.Velocity - real;
        float impact = IsOnFloor()
            ? Mathf.Max(MathX.FlatLength(lost), -_flight.Velocity.Y - 6f)
            : lost.Length();
        // The first second is not evidence of anything: the pilot who just got out is standing
        // in or against the box, and the solver shoving the two apart reads as an 80 m/s impact
        // — measured, and it blew up every vehicle the moment it was left.
        if (_life < SettleTime)
        {
            // Still take on the ground's word for how it is really moving, or a plane settling
            // onto its wheels "stalls" in the model for that second, builds 13 m/s of sink, and
            // the first counted frame calls that a crash. The solver's shove is the exception:
            // a difference that size is not motion, so it is not adopted.
            // Only ever slower: a real motion FASTER than the model is the solver pushing the box
            // out of a slope it started in (an 11 m plane on a hillside), and taking that on as
            // speed launched a parked plane off the mountain to crash 2.5 s later.
            if (real.Length() <= _flight.Velocity.Length() + 0.5f)
            {
                _flight.Velocity = real;
                _flight.Spin = 0f;
            }
            Velocity = _flight.Velocity;
            ApplyPose(flyer);
            return;
        }
        if (impact > flyer.CrashSpeed) { Explode(); return; }
        if (impact > 4f)
        {
            Health -= (impact - 4f) * 10f;
            if (Health <= 0f) { Explode(); return; }
        }
        if (lost.LengthSquared() > 4f) _flight.Velocity = real;
        ApplyPose(flyer);
    }

    private void ApplyPose(Flyer flyer)
    {
        var attitude = _flight.Attitude == default ? Basis.Identity : _flight.Attitude;
        Tilt = attitude.Orthonormalized().GetRotationQuaternion();
        if (_visual != null)
        {
            flyer.Pose(_visual, _flight.Yaw, _flight);
            // a walkable aircraft's deck stands in this frame (#416)
            Posed = true;
        }
    }

    /// <summary>
    /// A car, a truck or a bus nobody drives, rolling on (#162): its own physics with no input, as
    /// it does with passengers aboard and nobody at the wheel (#158): no pedal, the wheel let go,
    /// the engine dragging, a truck's automatic holding it once it stops. It used to slide straight
    /// on, losing 3 m/s every second, whatever the road did. At rest it sleeps as before.
    /// </summary>
    private void StepDriverless(float dt, bool onFloor)
    {
        var normal = onFloor ? GetFloorNormal() : Vector3.Up;
        var heading = -GlobalTransform.Basis.Z with { Y = 0 };
        heading = heading.LengthSquared() > 1e-6f ? heading.Normalized() : Vector3.Forward;
        // the slope along the way it points, as the ride feels it when driven
        float grade = onFloor ? -(heading.X * normal.X + heading.Z * normal.Z) / Mathf.Max(normal.Y, 0.15f) : 0f;
        bool inside = Interiors.InteriorManager.InInteriorSpace(GlobalPosition);
        var surface = Terrain != null ? Audio.Surfaces.At(Terrain, GlobalPosition, inside) : Audio.Surface.Asphalt;
        if (Ride is Truck truck)
        {
            // nobody's foot on anything: the engine only drags. Idling in drive, a bus's converter
            // would creep on for ever, with nobody aboard to stop it
            truck.EngineRunning = false;
            truck.Box.ClutchHeld = false;
            truck.Box.ClutchFoot = 0f;
            truck.Selector = Player.DriveSelector.None;
        }
        // nobody's hand on a selector either (#290): the parked car behaves as it always has
        if (Ride is Player.Car parkedCar) parkedCar.Selector = Player.DriveSelector.None;
        _motion.Yaw = Rotation.Y;
        Ride.Step(new RideInput(0f, 0f, 0f, false), new RideGround(onFloor, grade, surface), dt, ref _motion);
        _motion.Yaw += Spin(dt, onFloor);
        Rotation = new Vector3(0, _motion.Yaw, 0);
        heading = -GlobalTransform.Basis.Z with { Y = 0 };
        heading = heading.LengthSquared() > 1e-6f ? heading.Normalized() : Vector3.Forward;
        var v = heading.Rotated(Vector3.Up, _motion.Slip) * _motion.Speed + Slide(dt, onFloor);
        v.Y = onFloor ? Mathf.Min(Velocity.Y, 0f) : Velocity.Y - Rideable.Gravity * dt;
        Velocity = v;
        MoveAndSlide();
        // what it hit takes the speed it could not keep (a wall, a tree, another vehicle)
        var real = GetRealVelocity();
        float achieved = MathX.FlatLength(real);
        if (achieved < _motion.Speed - 1f) _motion.Speed = Mathf.Max(achieved, _motion.Speed - 25f * dt);
        if (Ride is Truck rolled) TrainAngles = rolled.Angles;
    }

    /// <summary>A riderless bike: it rolls on, slows, and falls over.</summary>
    private void StepRolling(float dt, bool onFloor)
    {
        _motion.Speed = Mathf.MoveToward(_motion.Speed, 0f, (onFloor ? 3f : 0.3f) * dt);
        var heading = -GlobalTransform.Basis.Z with { Y = 0 };
        heading = heading.LengthSquared() > 1e-6f ? heading.Normalized() : Vector3.Forward;
        var v = heading * _motion.Speed + Slide(dt, onFloor);
        v.Y = onFloor ? Mathf.Min(Velocity.Y, 0f) : Velocity.Y - Rideable.Gravity * dt;
        Velocity = v;
        MoveAndSlide();
        var real = GetRealVelocity();
        _motion.Speed = Mathf.Min(_motion.Speed, MathX.FlatLength(real) + 0.5f);
    }

    public override void _Process(double delta)
    {
        if (Net.NetLink.Dropped(this)) return;   // freed with the link a frame later
        float dt = (float)delta;

        if (Wrecked && !_wasWrecked)
        {
            _wasWrecked = true;
            // sunk (#299): a wreck on the bed, neither burnt nor blown up under water
            if (!Drowned) { Char(); Detonate(); }
        }
        if (Wrecked)
        {
            WreckAge += delta;
            Hosed(dt);
        }
        if (!IsMultiplayerAuthority())
        {
            _life += dt;
            ReleaseIgnored();
        }

        if (_shutDriverIn > 0f && (_shutDriverIn -= dt) <= 0f) DoorsOpen &= unchecked((byte)~CarRig.DriverDoor);
        // in a hold (#418): where the carrier is drawn now, before anything is drawn from it
        if (_inHold && !Wrecked) FollowCarrier(dt);
        if (RestingFar()) return;
        if (OnRails) { RailDraw(dt); return; }
        // a parked train's cars on the track (#2135), on change only
        if (Ride is Train) StandTrain(dt);

        // airstairs: posed where they stand, the platform at the sill they are docked at (#417)
        if (Ride is Airstairs stairs) StandAirstairs(stairs, dt);
        if (_visual == null) return;
        // the pallet in its body as replicated (#615): a truck's rigs are dressed from the ride below
        if (Ride is IBed { HasBed: true } bed && bed.BedLoad != BedLoad)
        {
            bed.BedLoad = BedLoad;
            _dressedAtRest = null;
            if (_visual is HeavyRig bedRig) bedRig.BedLoad = BedLoad;
        }
        if (_visual is CarRig doors) doors.DoorsOpen = DoorsOpen;
        else if (_visual is HeavyRig bus && Ride is Truck { IsBus: true } or Truck { CarDoors: true })
        {
            // the bus's leaves swing on its rig, an articulated one's on both halves
            bus.DoorsOpen = DoorsOpen;
            foreach (var half in bus.GetChildren().OfType<HeavyRig>()) half.DoorsOpen = DoorsOpen;
        }

        if (!IsMultiplayerAuthority() && Ride is Flyer remoteFlyer)
        {
            remoteFlyer.Pose(_visual, Rotation.Y, new FlightMotion { Attitude = new Basis(Tilt) });
            Posed = true;
        }
        if (Ride is Boat afloat) DrawBoat(afloat, dt);

        if (Ride is Bicycle)
        {
            // tipped over once it stops, like any bike left without its rider
            float target = Velocity.Length() < 1.5f ? 1.35f : 0f;
            _bikeRoll = Mathf.Lerp(_bikeRoll, target, MathX.Damp(4f, dt));
            _visual.Rotation = new Vector3(0, 0, _bikeRoll);
        }

        // what the engine and rotor are doing, as far as this peer can know
        if (IsMultiplayerAuthority()) Spool = _flight.Spool;
        // the doors as replicated (#416): what the rig opens and the deck walks through
        if (Ride is Airliner jetDoors) jetDoors.DoorsOpen = DoorsOpen;
        float spool = Wrecked ? 0f : Spool;
        if (Ride is Flyer f && !Wrecked) f.AnimateFlight(_visual, _flight with { Spool = spool }, dt);
        // an AN-124 kneeling or rising while parked (#419): its frame comes down with it, asleep or not
        if (Ride is Airliner { KneelMoved: true } kneeling && IsMultiplayerAuthority() && !Wrecked) ApplyPose(kneeling);
        if (_visual is Avatar.CarRig rig)
        {
            // a driverless car rolls to a stop on its own wheels; it never tips, so no roll here
            rig.WheelSpin += Velocity.Length() / 0.3f * dt;
            rig.SteerAngle = 0f;
            rig.BodyPitch = 0f;
            rig.BrakeLights = false;
            // left as the driver left them; nobody can switch them from outside, so the spawn
            // data is enough and nothing more is replicated
            rig.Headlights = _initial.Headlights && !Wrecked;
            rig.RoofOpen = _initial.RoofOpen;
        }
        // a copy's trailer swings where its authority's does
        if (!IsMultiplayerAuthority() && Ride is Truck swung && TrainAngles != default) swung.SetAngles(TrainAngles);
        // in a hold it stands on the carrier's floor, not on the ground under it
        if (!_inHold) StandOnGround(dt);
        // standing still, a parked truck's rigs were dressed with the same values every frame, the
        // sections found by name each time (#221): once at rest is enough, again if it moves or burns
        bool restDressed = _dressedAtRest == Wrecked && Velocity == Vector3.Zero;
        if (_visual is HeavyRig heavy && Ride is Truck truck && !restDressed)
        {
            // parked as the driver left it: lamps, doors, the display; every section's wheels roll
            truck.UnpackFlags(_initial.Flags);
            if (truck.HasBed) truck.BedLoad = BedLoad;
            // a bus's doors are live, worked by its buttons as it rolls: not as the driver left them
            if (truck.IsBus || truck.CarDoors) truck.DoorsOpen = DoorsOpen;
            _heavySpin += Velocity.Length() / truck.WheelRadius * dt;
            _dressedAtRest = Velocity == Vector3.Zero ? Wrecked : null;
            _heavySections ??= heavy.FindChildren("Section*", "", false, false).OfType<HeavyRig>().Prepend(heavy).ToArray();
            foreach (var section in _heavySections)
            {
                truck.Dress(section, 0, false);
                section.BrakeLights = false;
                section.Headlights = truck.Headlights && !Wrecked;
                section.WheelSpin = _heavySpin;
            }
        }
        if (_engineSound != null && Ride is IEngined)
            // ticking over while it rolls; a car at rest is asleep and silent
            _engineSound.Set(0f, 0f, 0.2f, EngineOn && !Wrecked && !_asleep && Ride is not Steamer ? 0.1f : 0f);
        else if (_engineSound != null)
        {
            _engineSound.Set(spool, spool, Ride is Airliner ? Mathf.Clamp((spool - 0.3f) / 0.7f, 0f, 1f) : 0.5f, spool * 0.7f);
        }

        // the fire burns out a minute before the wreck is cleared; the smoke lingers until the wreck is cleared
        if (_fire != null && WreckAge > WreckStays - 60) _fire.Emitting = false;
        if (_smoke != null && WreckAge > WreckStays - 15) _smoke.Emitting = false;
    }

    /// <summary>
    /// Whoever was beside it when it appeared collides with it again after <see cref="SettleTime"/>.
    /// A trailer just dropped stands over the truck that left it: it ignores it until that has driven
    /// clear, not for a second. A copy does it too, from <c>_Process</c> (#378): it has no physics
    /// step, and the players near it when it appeared there went through it for good.
    /// </summary>
    private void ReleaseIgnored()
    {
        if (_life <= SettleTime || _ignoring.Count == 0) return;
        _ignoring.RemoveAll(body =>
        {
            bool gone = !IsInstanceValid(body);
            bool clear = gone || Ride is not ParkedTrailer || body.GlobalPosition.DistanceTo(GlobalPosition) > 22f;
            if (clear && !gone) RemoveCollisionExceptionWith(body);
            return clear;
        });
    }

    private float _standIn;

    /// <summary>
    /// Its frame (<see cref="Visual"/> and its sections) stands on the ground: false until the
    /// first pose after it appears, while the frame is still the body's own, wherever its box came
    /// to rest. A deck is not walked in before (#162): one built in the unposed frame and moved onto
    /// the ground a frame later swept the driver who had just got up onto its roof.
    /// </summary>
    public bool Posed { get; private set; }
    private bool _stoodAsleep;
    /// <summary>Wrecked or not when the parked rigs were last dressed standing still; null while it moves.</summary>
    private bool? _dressedAtRest;

    /// <summary>
    /// Standing still further than this from the eye, m, a vehicle is posed once and then left as it stands, its rig
    /// with it (#1112): a parked airliner re-posed its hinges, surfaces and instruments every frame, a lorry its lamps
    /// and cockpit, and a Quest that had passed an airport spent a third of its main thread on aircraft 4 km away.
    /// </summary>
    private const float PoseWithinM = 250f;
    /// <summary>Frames it has stood still out there; posed while under <see cref="RestPoseFrames"/>.</summary>
    private int _restFrames;
    private const int RestPoseFrames = 3;
    private Vector3 _restAt;

    /// <summary>
    /// True when it has stood still, unburnt and out of the hold, far from the eye for a few frames: the rest of the
    /// frame's posing is skipped and its rig's own processing paused, until it moves or the eye comes near. By its
    /// position, not its velocity: a copy's is not replicated.
    /// </summary>
    private bool RestingFar()
    {
        var at = GlobalPosition;
        bool still = at.DistanceSquaredTo(_restAt) < 1e-4f;
        _restAt = at;
        bool far = GetViewport().GetCamera3D() is { } eye && eye.GlobalPosition.DistanceSquaredTo(at) > PoseWithinM * PoseWithinM;
        bool rest = still && far && !Wrecked && !_inHold && _shutDriverIn <= 0f;
        _restFrames = rest ? _restFrames + 1 : 0;
        if (_visual != null)
        {
            var mode = _restFrames > RestPoseFrames ? ProcessModeEnum.Disabled : ProcessModeEnum.Inherit;
            if (_visual.ProcessMode != mode) _visual.ProcessMode = mode;
        }
        return _restFrames > RestPoseFrames;
    }
    private HeavyRig[]? _heavySections;
    /// <summary>The drawn sections by index (0 the visual itself), found by name once.</summary>
    private Node3D?[]? _standSections;
    private readonly Core.RayQuery _groundRay = new();
    private Godot.Collections.Array<Rid>? _groundExclude;

    /// <summary>
    /// A truck, a bus or a trailer stands on the ground as it did when driven: every section pitched
    /// between its axles and its pin (<see cref="HeavyGround"/>), not dropped level. The drawn rigs
    /// follow at a few hertz (every frame while it rolls); its collision boxes take the pose once it
    /// is at rest — moved while it rolls, a pitched box would dig into the slope it slides on.
    /// </summary>
    private void StandOnGround(float dt)
    {
        IReadOnlyList<HeavyTrain.Body>? bodies = null;
        System.Func<int, Transform3D>? local = null;
        if (Ride is Truck t) { bodies = t.Train.Bodies; local = t.NodeLocal; }
        else if (Ride is ParkedTrailer p) { bodies = p.Bodies; local = p.NodeLocal; }
        if (bodies == null || local == null || _visual == null || Wrecked) return;
        bool rolling = Velocity.LengthSquared() > 0.01f;
        if (!rolling && (_standIn -= dt) > 0f) return;
        // at rest and stood: the ground under it is looked at again every 2 s, not 4 times a second
        // (a parked truck cast its rays for ever, #221); often enough for a road that streams in late
        _standIn = _stoodAsleep ? 2f : 0.25f;

        var poses = HeavyGround.Stand(GlobalTransform, bodies, local, Ground);
        if (_standSections?.Length != poses.Length)
            _standSections = Enumerable.Range(0, poses.Length).Select(k => k == 0 ? _visual : _visual.GetNodeOrNull<Node3D>($"Section{k}")).ToArray();
        _visual.GlobalTransform = poses[0];
        for (int k = 1; k < poses.Length; k++)
            if (_standSections[k] is { } rig) rig.GlobalTransform = poses[k];
        Posed = true;

        // the boxes, at rest only (and once more when it settles): sections from their own pose
        bool settled = _asleep || !IsMultiplayerAuthority();
        if (!settled) { _stoodAsleep = false; return; }
        if (_stoodAsleep) return;
        _stoodAsleep = true;
        if (GetNodeOrNull<CollisionShape3D>("Hull") is { } hull)
            hull.GlobalTransform = poses[0] * new Transform3D(Basis.Identity, Ride.ParkedBox.Centre);
        // the extra boxes are the sections behind, in order — after a semi-trailer's own running
        // gear, which is part of its first section
        bool gear = Ride is ParkedTrailer { HasGearBox: true };
        int extra = 0;
        foreach (var (_, centre, _) in Ride.ExtraBoxes())
        {
            extra++;
            int section = Mathf.Min(gear ? extra - 1 : extra, poses.Length - 1);
            if (GetNodeOrNull<CollisionShape3D>($"Section{extra}") is { } shape)
                shape.GlobalTransform = poses[section] * new Transform3D(Basis.Identity, centre);
        }
    }

    /// <summary>The ground's height under a point: whatever is solid there (a road, a deck) but this vehicle, else the terrain.</summary>
    private float Ground(Vector3 p) =>
        // one query for all its rays (a new one and a new exclude array per ray before, #221); not a
        // player: one standing in a parked bus by its front axle (up from the wheel, #162) was read as
        // the road, and the bus stood on their head, two metres up
        World.GroundQuery.Under(this, _groundRay, _groundExclude ??= GroundExclude(), p, Terrain, pastPlayers: true);

    /// <summary>Itself and what it carries (a boat on its trailer, #463): a parked trailer stood on its own boat's hull.</summary>
    private Godot.Collections.Array<Rid> GroundExclude()
    {
        var rids = new Godot.Collections.Array<Rid> { GetRid() };
        foreach (var c in _cargo) if (IsInstanceValid(c)) rids.Add(c.GetRid());
        return rids;
    }

    private readonly List<PhysicsBody3D> _cargo = new();

    /// <summary>A parked vehicle hooked to this carrier (<c>VehicleBody.Hold.cs</c>), or let go of it.</summary>
    internal void Cargo(PhysicsBody3D body, bool on)
    {
        if (on == _cargo.Contains(body)) return;
        if (on) _cargo.Add(body); else _cargo.Remove(body);
        // stood again, its boxes too: it may have read the cargo as its ground before it was hooked
        _groundExclude = null;
        _standIn = 0f;
        _stoodAsleep = false;
    }

    /// <summary>Blows it up: the flag every peer watches. Only the authority calls this.</summary>
    public void Explode()
    {
        if (Wrecked || OnRails) return;
        Wrecked = true;
        Health = 0f;
        EngineOn = false;
        // a little of the momentum survives the blast
        Velocity = Velocity * 0.4f + Vector3.Up * 4f;
    }

    /// <summary>Under water (#299): every peer asks its own <see cref="World.WaterField"/>, which they share.</summary>
    private bool Drowned => World.WaterField.IsUnderwater(GlobalPosition + Vector3.Up * 0.5f);

    private void Detonate()
    {
        if (Headless || GetParent() == null) return;
        Explosion.Spawn(GetParent(), GlobalPosition + Vector3.Up * 1f);
    }

    /// <summary>A burnt vehicle's paint: the figure material darkened, one for every wreck, shaded for the style.</summary>
    private static StandardMaterial3D Soot => _soot ??= Styles.StyleKit.Figure(new StandardMaterial3D
    {
        VertexColorUseAsAlbedo = true,
        AlbedoColor = new Color(0.2f, 0.18f, 0.16f),
        ShadingMode = BaseMaterial3D.ShadingModeEnum.PerPixel,
        SpecularMode = BaseMaterial3D.SpecularModeEnum.Disabled,
        Roughness = 1f,
    });
    private static StandardMaterial3D? _soot;

    /// <summary>A burnt car (its paint gone to <see cref="Soot"/>), in the model viewer.</summary>
    [Showcase("Cars", "Burnt")]
    private static Node3D ShowcaseBurnt()
    {
        var visual = Rideable.Create((RideKind)CarCatalog.First)!.BuildParkedVisual(1);
        foreach (var mesh in visual.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Append(visual as MeshInstance3D))
            if (mesh != null) mesh.MaterialOverride = Soot;
        return visual;
    }

    /// <summary>How near the water must come down, m, and how long it takes to put a wreck out, s (#3163).</summary>
    public const float WaterReaches = 7f, WaterTakes = 6f;
    private float _wet, _look;

    /// <summary>
    /// A fire engine somebody drives puts the wreck out: the water comes down on it for some seconds, and it burns no more and is cleared a minute later.
    /// Each peer sees it for itself from the engine's pose, as the server does, which clears it.
    /// </summary>
    private void Hosed(float dt)
    {
        if (WreckAge >= WreckStays - 60 || (_look += dt) < 0.5f) return;
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer { WaterFalls: { } at } && new Vector2(at.X - GlobalPosition.X, at.Z - GlobalPosition.Z).Length() < WaterReaches + Ride.ParkedBox.Size.Z * 0.3f)
            {
                _wet += _look;
                break;
            }
        _look = 0f;
        if (_wet >= WaterTakes) WreckStays = WreckAge + 60;
    }

    /// <summary>Burnt: the paint goes to soot, and the fire and smoke start.</summary>
    private void Char()
    {
        if (_charred || _visual == null) return;
        _charred = true;
        var soot = Soot;
        foreach (var mesh in _visual.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>().Append(_visual as MeshInstance3D))
            if (mesh != null) mesh.MaterialOverride = soot;

        _fire = Explosion.Burst("Fire", 40, 0.8f, 0.7f, additive: true, explosiveness: 0f,
            velocity: (0.5f, 2f), gravity: 3f, spread: 15f, oneShot: false,
            ramp: new[] { new Color(1f, 0.8f, 0.3f, 1f), new Color(1f, 0.35f, 0.05f, 0.8f), new Color(0.1f, 0.05f, 0f, 0f) });
        _fire.Position = Vector3.Up * 1f;
        AddChild(_fire);
        _smoke = Explosion.Burst("Smoke", 30, 6f, 2.5f, additive: false, explosiveness: 0f,
            velocity: (1f, 2.5f), gravity: 2f, spread: 12f, oneShot: false,
            ramp: new[] { new Color(0.12f, 0.11f, 0.1f, 0.7f), new Color(0.3f, 0.3f, 0.3f, 0f) });
        _smoke.Position = Vector3.Up * 2f;
        AddChild(_smoke);
    }
}
