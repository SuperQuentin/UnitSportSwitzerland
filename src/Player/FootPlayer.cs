using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Vehicles;

namespace UnitSport.Player;

/// <summary>What took a player's health: kept with the last attacker for the kill credit.</summary>
public enum DamageCause { Other, Weapon, Blast, Fall, Crash, Zone, Drown }

/// <summary>
/// First-person on-foot controller tuned for human scale: WASD / left stick, mouse or right
/// stick look, Shift / L3 to run, Space / A to jump, Ctrl / B to slide, jump against a wall to
/// wall jump. Every control comes through <see cref="PlayerInput"/>'s actions.
///
/// Speeds are deliberately realistic rather than arcade — at the old 6–14 m/s a player
/// covered a 10 m building's frontage in under a second, which made the whole world feel
/// miniature. Walking at ~1.6 m/s against a 10 m facade is what sells the scale.
///
/// <para>
/// Sliding and wall jumping are the two exceptions to that realism, and they are deliberate:
/// both are *momentum* moves, and momentum is what alpine terrain has to offer. A slide
/// converts a descent into speed instead of the flat 4.6 m/s the walk cycle allows, and a
/// wall jump gets you out of the gullies and off the building faces that would otherwise be
/// dead ends. Neither adds a new top speed on flat ground — see <see cref="AirDrag"/>.
/// </para>
/// </summary>
public partial class FootPlayer : CharacterBody3D, Core.IOriginShiftAware
{
    public const string Group = "players";

    /// <summary>
    /// The players in the tree, the members of <see cref="Group"/> without asking Godot: joined with
    /// the group in <c>_Ready</c>, again on re-entering the tree, left in <c>_ExitTree</c>. Per-tick code
    /// reads it through <see cref="PlayerSnapshot"/>, which walked a new Godot array each tick before
    /// (#2355: a server died in that walk). In join order, not tree order. Main thread only.
    /// </summary>
    internal static readonly List<FootPlayer> InTree = new();
    /// <summary>A vehicle's walkable deck (<c>FootPlayer.Deck.cs</c>): part of the vehicle to whatever passes through it (a thrown body).</summary>
    public const string DeckGroup = "vehicle_decks";

    [Export] public float SimWalkSpeed { get; set; } = 1.6f;   // ~5.8 km/h, brisk walk
    [Export] public float SimRunSpeed { get; set; } = 4.6f;    // ~16.6 km/h, steady run

    /// <summary>
    /// Walking and running pace for the active profile. Game runs at ~21 km/h: a game crosses a
    /// valley, and a realistic jog makes that a chore. The scale argument above still holds,
    /// because 5.8 m/s is a sprint a person recognises, not the 14 m/s giant of old. Both times an
    /// admin's <see cref="SpeedFactor"/> (#1485).
    /// </summary>
    public float WalkSpeed => (Rideable.Arcade ? 1.9f : SimWalkSpeed) * SpeedFactor;
    public float RunSpeed => (Rideable.Arcade ? 5.8f : SimRunSpeed) * SpeedFactor;
    [Export] public float JumpVelocity { get; set; } = 4.2f;

    /// <summary>Speed a slide is entered at, if you were not already going faster.</summary>
    [Export] public float SlideSpeed { get; set; } = 7.0f;

    /// <summary>Upward kick of a wall jump. Slightly over a standing jump — it has to clear a lip.</summary>
    [Export] public float WallJumpUp { get; set; } = 4.6f;

    /// <summary>
    /// Vertical launch of a bunny hop on the bike or a pop on skis (m/s). Lower than a
    /// standing jump: a rider lifts the machine with them, and 3 m/s is a kerb, not a stunt.
    /// </summary>
    [Export] public float RideJumpVelocity { get; set; } = 3.2f;

    /// <summary>Push away from the wall. Above <see cref="RunSpeed"/>, so it actually launches.</summary>
    [Export] public float WallJumpPush { get; set; } = 5.4f;

    public IWorldGround? Terrain { get; set; }

    /// <summary>
    /// The world origin, to put positions on the wire (#185): handed over by the spawner, which
    /// builds the node before it can find the terrain; else the terrain's.
    /// </summary>
    public WorldOrigin? Origin { get => _origin ?? Terrain?.Origin; set => _origin = value; }
    private WorldOrigin? _origin;

    private const float EyeHeight = 1.68f;   // average adult eye level
    public const float BaseFov = 68f;
    private const float RunFov = 76f;
    private const float SlideFov = 86f;

    /// <summary>Ground speed is scaled down on steep ground — this is alpine terrain.</summary>
    private const float MaxClimbSlowdown = 0.45f;

    // --- steep ground (#883) ---
    /// <summary>
    /// A facet up to this counts as floor to the physics. The terrain's 1 m facets tilt with the
    /// height data's noise: a 40° hillside is full of 53-60° ones, and at a 52° limit each stood
    /// in the way as a wall (Godot stops a grounded body dead at one) or popped the body into the
    /// air. Whether the ground can be stood on is <see cref="StandMaxDeg"/>'s, over a few metres.
    /// </summary>
    private const float FacetFloorDeg = 66f;
    /// <summary>Ground steeper than this, averaged over ±<see cref="SteepReachM"/>, cannot be stood on: it carries you down.</summary>
    private const float StandMaxDeg = 52f;
    private const float SteepReachM = 2f;
    /// <summary>The fastest steep ground carries you down: a scramble down scree, slow enough for floor snapping to keep you on bumpy ground (at 9 m/s every crest launched you).</summary>
    private const float SteepSlideMax = 4.5f;

    // --- body dimensions ---
    private const float StandHeight = 1.78f;
    private const float SlideHeight = 0.90f;
    internal const float BodyRadius = 0.32f;
    private const float SlideEyeHeight = 0.72f;

    // --- slide tuning ---
    private const float SlideEntrySpeed = 2.6f;     // must be moving at least this fast to start
    private const float SlideMinSpeed = 2.0f;       // below this the slide gives out
    private const float SlideFriction = 2.4f;       // m/s² lost on flat ground
    private const float SlideSteer = 3.2f;          // lateral accel from A/D while sliding
    private const float SlideMaxTime = 3.0f;        // stops a downhill slide becoming a ski run
    private const float SlideCooldown = 0.35f;      // stops slide-spam being a movement mode

    // --- wall jump tuning ---
    /// <summary>
    /// A surface counts as a wall below this |normal.y| (~70° from horizontal). Deliberately
    /// stricter than <c>FloorMaxAngle</c>: a 55° scree slope is not floor, but bouncing off it
    /// like a climbing wall would look absurd.
    /// </summary>
    private const float WallMaxNormalY = 0.35f;
    private const int MaxWallJumps = 2;             // per airtime, reset on landing
    /// <summary>Two walls must differ by this much to both be jumpable — no ladder-climbing one flat face.</summary>
    private const float WallSimilarity = 0.85f;

    /// <summary>
    /// How long a wall is still jumpable after contact is lost. Measured, not guessed:
    /// pressed flat against a building face, the solver reports contact on roughly every
    /// other frame, so a strict same-frame test simply misses half of all attempts.
    /// </summary>
    private const float WallCoyoteTime = 0.18f;

    /// <summary>How early a jump press still counts, so arriving at a wall a frame late still works.</summary>
    private const float JumpBufferTime = 0.14f;

    // --- air momentum ---
    private const float AirSteer = 1.6f;    // how fast a launch can be aimed
    private const float AirDrag = 1.1f;     // m/s² bleeding a launch back to RunSpeed

    // --- mounts ---
    /// <summary>
    /// What the player is riding, as a <see cref="RideKind"/>. Replicated, so everyone else sees
    /// you on the bike rather than walking at 40 km/h.
    ///
    /// <para>
    /// An int and not the enum because Godot's replication moves Variants: an enum property is
    /// marshalled as its underlying integer anyway, and spelling that out here keeps the wire
    /// format explicit rather than dependent on how the binding happens to marshal an enum.
    /// </para>
    /// </summary>
    [Export] public int RideKindId { get; set; }

    /// <summary>
    /// The preset on the car being driven (<see cref="CarSetups"/> id; 0 = stock, and 0 for anything
    /// but a car). Replicated beside <see cref="RideKindId"/>, whose meaning it depends on, and reset
    /// with it in <see cref="ApplyRide"/>; <see cref="SetCarSetup"/> changes it.
    /// </summary>
    [Export] public int CarSetupId { get; set; }

    /// <summary>
    /// The garage parts on the car being driven (<see cref="CarTuning"/> bits; 0 = stock, and 0 for
    /// anything but a car). Replicated beside <see cref="RideKindId"/>, whose meaning it depends on,
    /// and reset with it in <see cref="ApplyRide"/>: a new car comes stock.
    /// </summary>
    [Export] public long TuningBits { get; set; }

    /// <summary>The car's open doors (<see cref="Avatar.CarRig.DoorLeft"/>..), replicated so everyone sees them swing.</summary>
    [Export] public byte DoorsOpen { get; set; }

    // --- held item (see src/Items) ---
    /// <summary>
    /// What is in the player's hand, as an <see cref="Items.ItemId"/>. Replicated for the same
    /// reason <see cref="RideKindId"/> is: other players should see the binoculars, not an empty
    /// hand held up to a face. The inventory itself is local and is never sent.
    /// </summary>
    [Export] public int HeldItemId { get; set; }

    /// <summary>
    /// The CD a radio in the hand plays (<c>Items.RadioPlay</c>), empty when silent; written by
    /// the owner from the stack's data. Replicated so everyone near hears it (#168).
    /// </summary>
    [Export] public string HeldRadio { get; set; } = "";

    /// <summary>
    /// The live station the car or truck this player drives is tuned to (<c>Audio.Live.Stations</c>,
    /// 0 = off), set by the driver (U / P). Replicated so everyone near hears it, in sync (#179).
    /// </summary>
    [Export] public int CarRadio { get; set; }

    /// <summary>The station this body's vehicle plays, 0 when it drives none or the radio is off.</summary>
    public int PlayingCarRadio => RidingWith == 0 && CarRadio > 0 && HasCarRadio((RideKind)RideKindId) ? CarRadio : 0;

    /// <summary>Cars, trucks and buses have a radio; bikes, mounts, aircraft and trailers do not.</summary>
    public static bool HasCarRadio(RideKind kind) =>
        CarCatalog.For(kind) != null || kind != RideKind.Trailer && HeavyCatalog.For(kind) != null;

    /// <summary>Local driver: the radio was retuned, with the station's name, for a line on screen.</summary>
    public event Action<string>? CarRadioTuned;

    // --- pose, replicated (see _Ready) ---
    // Everything a remote copy draws comes from these three, written by the owner every frame.
    // Before them a remote peer rebuilt the pose from the transform stream alone, so it never saw a
    // lean, a trick, a bail, a craft's attitude, a spinning rotor, a turning crank, a slide or a
    // jump, and each peer ran its own gait phase, so the feet did not match.

    /// <summary>
    /// The body visual's local transform: lean and bank, trick flips and spins, a bail, a craft's
    /// attitude, the landing squash and a stunned figure lying flat — all of it, whatever computed
    /// it, in one value the remote copy applies as-is rather than re-deriving.
    /// </summary>
    /// Replicated as <see cref="NetPose"/>.
    public Transform3D BodyPose { get; set; } = Transform3D.Identity;

    /// <summary>
    /// <see cref="BodyPose"/> and <see cref="TrainPose"/> on the wire (#221): the rotation as a
    /// quaternion, the offset, the landing squash, then the train's three joint angles only while a
    /// train has any. 40 bytes off a train against 72 for a Transform3D and a Vector4, in every
    /// state packet to every viewer.
    /// </summary>
    [Export]
    public float[] NetPose
    {
        get
        {
            bool train = TrainPose != Vector4.Zero;
            var w = VrHands != null ? (train ? _poseTrainVr : _poseBodyVr) : train ? _poseTrain : _poseBody;
            var b = BodyPose.Basis;
            // the only scale a pose has is the landing squash, (1 + s/2, 1 - s, 1 + s/2) after the rotation
            var q = b.GetRotationQuaternion();
            var o = BodyPose.Origin;
            w[0] = q.X; w[1] = q.Y; w[2] = q.Z; w[3] = q.W;
            w[4] = o.X; w[5] = o.Y; w[6] = o.Z;
            float squash = 1f - b.Y.Length();
            w[7] = Mathf.Abs(squash) < 1e-5f ? 0f : squash;   // a ride's rounding is no squash
            if (train) { w[8] = TrainPose.X; w[9] = TrainPose.Y; w[10] = TrainPose.Z; }
            if (VrHands is { } h)
            {
                // a VR player's hands (#439) after everything else: 14 floats, 17 on a train
                int at = train ? PoseFloats + 3 : PoseFloats;
                w[at] = h.Right.X; w[at + 1] = h.Right.Y; w[at + 2] = h.Right.Z;
                w[at + 3] = h.Left.X; w[at + 4] = h.Left.Y; w[at + 5] = h.Left.Z;
            }
            return w;
        }
        set
        {
            if (value == null || value.Length < PoseFloats) return;   // a malformed packet changes nothing
            float s = value[7];
            var rot = new Basis(new Quaternion(value[0], value[1], value[2], value[3]).Normalized());
            BodyPose = new Transform3D(s == 0f ? rot : rot * Basis.FromScale(new Vector3(1f + s * 0.5f, 1f - s, 1f + s * 0.5f)),
                new Vector3(value[4], value[5], value[6]));
            // the length says what follows the pose: 8 nothing, 11 a train, 14 VR hands, 17 both (#439)
            bool train = value.Length is PoseFloats + 3 or PoseFloats + 9;
            TrainPose = train ? new Vector4(value[8], value[9], value[10], 0f) : Vector4.Zero;
            if (value.Length is PoseFloats + 6 or PoseFloats + 9)
            {
                int at = train ? PoseFloats + 3 : PoseFloats;
                VrHands = new Avatar.HumanMeshBuilder.VrArms(new Vector3(value[at], value[at + 1], value[at + 2]),
                    new Vector3(value[at + 3], value[at + 4], value[at + 5]));
            }
            else VrHands = null;
        }
    }
    private const int PoseFloats = 8;
    private readonly float[] _poseBody = new float[PoseFloats], _poseTrain = new float[PoseFloats + 3],
        _poseBodyVr = new float[PoseFloats + 6], _poseTrainVr = new float[PoseFloats + 9];

    /// <summary>
    /// A VR player's real hands (#439), relative to the eyes in the body's frame, written by the
    /// owner's <see cref="XR.XrRig"/> on foot and null otherwise. Replicated inside <see cref="NetPose"/>;
    /// every peer's figure puts its wrists there.
    /// </summary>
    public Avatar.HumanMeshBuilder.VrArms? VrHands { get; set; }

    /// <summary>
    /// <c>--vrposecheck</c> (#439): the pose with and without a train and VR hands, packed by one body
    /// and unpacked by another, comes back the same; a short packet changes nothing.
    /// </summary>
    public static bool VrPoseSelfCheck()
    {
        bool ok = true;
        var hands = new Avatar.HumanMeshBuilder.VrArms(new Vector3(0.25f, -0.4f, -0.35f), new Vector3(-0.3f, -0.55f, -0.1f));
        foreach (bool train in new[] { false, true })
            foreach (bool vr in new[] { false, true })
            {
                var a = new FootPlayer { BodyPose = new Transform3D(new Basis(Vector3.Up, 0.7f), new Vector3(0, 0.1f, 0)) };
                if (train) a.TrainPose = new Vector4(0.1f, -0.2f, 0.3f, 0f);
                if (vr) a.VrHands = hands;
                var b = new FootPlayer { NetPose = (float[])a.NetPose.Clone() };
                bool same = b.TrainPose.IsEqualApprox(a.TrainPose) && b.VrHands == a.VrHands
                            && b.BodyPose.IsEqualApprox(a.BodyPose);
                GD.Print($"[vrposecheck] train {train} vr {vr}: {a.NetPose.Length} floats, {(same ? "same" : "DIFFERENT")}");
                ok &= same;
                a.Free();
                b.Free();
            }
        var c = new FootPlayer { VrHands = hands };
        c.NetPose = new float[5];
        bool kept = c.VrHands == hands;
        GD.Print($"[vrposecheck] a short packet {(kept ? "changes nothing" : "CHANGED the hands")}");
        c.Free();
        return ok && kept;
    }

    /// <summary>On foot: <see cref="PoseStride"/>, <see cref="PoseAir"/>, <see cref="PoseFall"/>, <see cref="PoseFly"/> or <see cref="PoseTucked"/>.</summary>
    [Export] public int PoseKind { get; set; }

    /// <summary>
    /// On foot: (ground speed, gait phase). Mounted: whatever the <see cref="Rideable"/> writes in
    /// <see cref="Rideable.WritePose"/> and reads back in <see cref="Rideable.AnimateRemote"/> —
    /// cadence and crank angle for the bike, spool and throttle for a craft. A new mount that has
    /// moving parts plugs in there and never touches the sync code.
    /// </summary>
    [Export] public Vector4 Anim { get; set; }

    // --- transform, replicated (see _Ready and Net/RemoteInterpolator) ---
    // Not `position`/`rotation` themselves: a remote copy would snap to every packet, which at
    // 150 km/h is a 0.7-2 m hop and a freeze-then-jump whenever one is late. The owner writes these
    // with its own clock; a remote copy interpolates them, and the server's proxy copy applies them.
    // The position is ECEF in doubles, never world space: every peer has its own origin (#185) and
    // axes, and the server relays these unchanged, so nothing on the way rounds them. The velocity is in
    // the local east-up-south at the body and the heading from true north there (#1503, protocol 93):
    // each reader turns them into its own world with its frame at the body's place.

    /// <summary>
    /// The body whose fixed frame the three doubles are in (#1852, protocol 97: a <see cref="BodyId"/>, the Earth 0), sent
    /// before them so the position is read whole with it.
    /// </summary>
    [Export] public int NetBody { get; set; }
    [Export] public double NetX { get; set; }
    [Export] public double NetY { get; set; }

    /// <summary>The last of the position's three doubles: the position is read whole when it arrives.</summary>
    [Export]
    public double NetZ
    {
        get => _netZ;
        set { _netZ = value; _netGlobal = GlobalPos.FromWire(NetX, NetY, value, (BodyId)NetBody); }
    }
    private double _netZ;
    private GlobalPos _netGlobal;

    /// <summary>The velocity, in the local east-up-south at <see cref="NetGlobal"/> (m/s; x east, y up, z south).</summary>
    [Export] public Vector3 NetVel { get; set; }

    /// <summary>The heading from true north at <see cref="NetGlobal"/> (radians, as <c>Rotation.Y</c>: 0 faces north).</summary>
    [Export] public float NetYaw { get; set; }

    /// <summary>The position the owner last published.</summary>
    public GlobalPos NetGlobal
    {
        get => _netGlobal;
        set { _netGlobal = value; NetBody = value.WireBody; (NetX, NetY, _netZ) = value.ToWire(); }
    }

    /// <summary>
    /// Publishes a state given in the LV95 grid's axes at <paramref name="at"/> (what LV95 maths and
    /// records hold: a recording, a scripted puppet, a swarm bot): the wire's ENU velocity and true heading from them.
    /// <c>NetTime</c> is not set: the caller sets it last.
    /// </summary>
    public void SetNetState(GlobalPos at, Vector3 globalVelocity, float globalYaw)
    {
        var enu = Lv95Grid.Axes(at);
        NetGlobal = at;
        NetVel = enu.ToEnu(globalVelocity);
        NetYaw = enu.TrueYaw(globalYaw);
    }

    /// <summary>
    /// The published velocity and heading in the LV95 grid's axes at <see cref="NetGlobal"/> (what records and the
    /// server's flat-world maths hold until G2 D, #1502; a flat world's axes): worked out once per state, when asked.
    /// </summary>
    private (Vector3 Velocity, float Yaw) NetInGlobal
    {
        get
        {
            if (_inGlobalStamp != _netTime || _inGlobalFor != _netGlobal)
            {
                var grid = Lv95Grid.Axes(_netGlobal);
                _inGlobal = (grid.FromEnu(NetVel), grid.Yaw(NetYaw));
                _inGlobalStamp = _netTime;
                _inGlobalFor = _netGlobal;
            }
            return _inGlobal;
        }
    }
    private (Vector3, float) _inGlobal;
    private double _inGlobalStamp = double.NaN;
    private GlobalPos _inGlobalFor;

    /// <summary>The owner's turn from its world to the ENU, kept while it moves less than 100 m (#1503): published every frame.</summary>
    private EnuNear _enuNear;

    /// <summary>A copy's turn from this peer's world to the ENU where it is drawn, kept as <see cref="_enuNear"/>.</summary>
    private EnuNear _drawEnu;

    /// <summary>
    /// The heading in the LV95 grid's axes at <see cref="Global"/> (grid north until G2 D, #1502): what
    /// server code doing LV95 maths reads, and what a record keeps. On the owner its body's, else the published one.
    /// </summary>
    public float GlobalYaw => IsMultiplayerAuthority() || _netTime <= 0
        ? (Origin is { } origin ? origin.Frame.GridYawOf(Position, Rotation.Y) : Rotation.Y)
        : NetInGlobal.Yaw;

    /// <summary>The velocity in the LV95 grid's axes (see <see cref="GlobalYaw"/>).</summary>
    public Vector3 GlobalVelocity => IsMultiplayerAuthority() || _netTime <= 0
        ? (Origin is { } origin ? origin.Frame.GridOfWorld(Position, Velocity) : Velocity)
        : NetInGlobal.Velocity;

    /// <summary>The heading in this peer's world: the body's own on the owner, the published one turned into this frame on a copy.</summary>
    public float WorldYaw => IsMultiplayerAuthority() || _netTime <= 0 || Origin is not { } origin
        ? Rotation.Y : origin.Frame.WorldYaw(_netGlobal, NetYaw);

    /// <summary>
    /// Where this player is, origin-free: on a copy, what its owner last published (exact on the
    /// server's proxies, which is what the server measures with); on the owner, its own body.
    /// </summary>
    public GlobalPos Global
    {
        get
        {
            if (!IsMultiplayerAuthority() && _netTime > 0 || Origin is not { } origin) return NetGlobal;
            // the projection costs ~1 µs and many systems ask each frame: kept while the body and the frame stay put
            var at = GlobalPosition;
            var frame = origin.Frame;
            if (at != _globalAt || !ReferenceEquals(frame, _globalFrame))
            {
                _global = frame.ToGlobal(at);
                _globalAt = at;
                _globalFrame = frame;
            }
            return _global;
        }
    }
    private GlobalPos _global;
    private Vector3 _globalAt = new(float.NaN, 0, 0);
    private OriginFrame? _globalFrame;

    /// <summary>The owner's clock when <see cref="NetGlobal"/> was taken. Replicated LAST, so its
    /// setter sees a complete state.</summary>
    [Export]
    public double NetTime
    {
        get => _netTime;
        // a new state, not the server relaying the last one again (it does, at 30 Hz, whether or not
        // the owner still sends): only that tells a live sender from a crashed one
        set { if (value != _netTime) LastNetState = Core.RealClock.Now; _netTime = value; OnNetState(); }
    }
    private double _netTime;

    /// <summary>World velocity, for local and remote copies alike (a remote's <c>Velocity</c> is always zero): a copy's
    /// is the published one turned into this peer's frame at the body (#1503).</summary>
    public Vector3 WorldVelocity => IsMultiplayerAuthority() || Origin is not { } origin
        ? Velocity : origin.Frame.WorldOfEnu(_netGlobal, NetVel);

    /// <summary>The server's copy of a client's player: data only, never drawn or simulated.</summary>
    public bool NetProxy { get; private set; }

    /// <summary>
    /// A movie studio puppet (#638): a remote-style copy the studio drives straight from a recording.
    /// No synchronizers, no interpolation (a recording jumps back in time when scrubbed), no body
    /// to bump into. Set before it enters the tree.
    /// </summary>
    public bool Puppet { get; init; }

    private readonly Net.RemoteInterpolator _interp = new();
    /// <summary>Whose space (<see cref="Interiors.InteriorManager.SpaceOf"/>) a bot's copy is in: its own id; 0 = not read yet.</summary>
    private long _spaceId;

    /// <summary>A copy's stream as a probe logs it (#1869).</summary>
    public string InterpState => _interp.Describe(Time.GetTicksUsec() / 1e6);

    /// <summary>A copy's last draw from its stream, on the wall clock it is drawn on (s): a probe measures its steps against it (#2342).</summary>
    public double DrawnAt { get; private set; }
    private MultiplayerSynchronizer? _sync, _relayNear, _relayFar, _vis;

    /// <summary>A server-owned copy of <paramref name="source"/>'s properties, sent at <paramref name="interval"/>.</summary>
    private static MultiplayerSynchronizer MakeRelay(string name, SceneReplicationConfig source, bool spawn, float interval)
    {
        var config = new SceneReplicationConfig();
        foreach (var prop in source.GetProperties())
        {
            config.AddProperty(prop);
            config.PropertySetSpawn(prop, spawn);
            config.PropertySetReplicationMode(prop, source.PropertyGetReplicationMode(prop));
        }
        var relay = new MultiplayerSynchronizer
        {
            Name = name, RootPath = new NodePath(".."), ReplicationConfig = config, ReplicationInterval = interval,
            // the on-change properties (ride, seat, clothes, items) checked at 10 Hz, not every
            // frame for every relay: a change reaches viewers at most 0.1 s later (#221)
            DeltaInterval = 0.1f,
            // refreshed when the audience changes (RefreshRelays): Idle ran the filter every frame for every peer
            VisibilityUpdateMode = MultiplayerSynchronizer.VisibilityUpdateModeEnum.None,
        };
        relay.SetMultiplayerAuthority(1);
        return relay;
    }

    /// <summary>Server: re-evaluates who gets this player's near and far streams.</summary>
    public void RefreshRelays()
    {
        _relayNear?.UpdateVisibility();
        _relayFar?.UpdateVisibility();
    }
    private Net.InterestService? _interest;

    private void OnNetState()
    {
        if (!IsInsideTree() || NetProxy || Puppet)
        {
            // spawn state, the server's proxy or a movie puppet: exactly where the owner says, no smoothing
            if (Origin is { } origin)
            {
                Position = origin.ToWorld(NetGlobal);
                Rotation = new Vector3(0, origin.Frame.WorldYaw(NetGlobal, NetYaw), 0);
            }
            else Rotation = new Vector3(0, NetInGlobal.Yaw, 0);
            return;
        }
        if (IsMultiplayerAuthority()) return;
        double now = Time.GetTicksUsec() / 1e6;
        BridgeDoor(now);
        // in the local east-up-south and from true north, as published, where the interpolator works (GlobalPos's own
        // maths, #1502): turned into this frame only on the way out
        _interp.BeginCorrection(now);
        _interp.Push(_netTime, now, NetGlobal, NetVel, NetYaw);
        _interp.EndCorrection();
    }

    /// <summary>
    /// A copy whose new state is on the other side of a door built here (#2342: the street and its interior lie far apart): that state
    /// is first given on this side too, carried back by the door's map, just before its time. The walk up to the sill is then drawn
    /// from states (Hermite), however far apart they came, and the teleport the interpolator draws when its time comes lands on the
    /// same spot on the other side. Without it the last state on this side was carried on its velocity for at most 250 ms and the
    /// rest jumped at the cut: 0.5-1.1 m when a loaded server's states came 0.3-0.6 s apart.
    /// </summary>
    private void BridgeDoor(double now)
    {
        if (Origin is not { } origin || _interp.Newest is not { } last || _netTime <= last.T + 2e-4
            || last.P.DistanceTo(NetGlobal) <= Net.RemoteInterpolator.TeleportMetres || Interiors.InteriorManager.Instance is not { } im) return;
        // as far as it can have walked since, and the door's width
        float within = Math.Min(last.Speed * (float)(_netTime - last.T) + 1.5f, 10f);
        if (im.DoorBetween(origin.ToWorld(last.P), origin.ToWorld(NetGlobal), within) is not { } map) return;
        var back = map.AffineInverse();
        var x = back.Basis.X;
        _interp.BeginCorrection(now);
        // the velocity in the local east-up-south, turned about the vertical as the world's axes are
        _interp.Push(_netTime - 1e-4, now, origin.ToGlobal(back * origin.ToWorld(NetGlobal)), back.Basis * NetVel, NetYaw + Mathf.Atan2(-x.Z, x.X));
        _interp.EndCorrection();
        _interp.Door(map.Basis);
    }

    /// <summary>
    /// What a player node stands for in interest and races: a peer id, or a race NPC's entrant id
    /// (<c>npc_&lt;owner&gt;_&lt;n&gt;</c> → <c>-(owner * 1000 + n)</c>, negative). Null for anything else.
    /// An NPC is its own interest target: who sees it depends on where IT is, not on whichever
    /// client happens to simulate it (issue #50).
    /// </summary>
    public static long? NetId(string name)
    {
        if (long.TryParse(name, out long id)) return id;
        var parts = name.Split('_');
        return parts.Length == 3 && parts[0] == "npc" && long.TryParse(parts[1], out long owner)
            && int.TryParse(parts[2], out int n) ? Net.PlayerReplication.NpcId(owner, n) : null;
    }

    /// <summary>
    /// A race NPC's current simulator: the client that runs its physics and publishes its state,
    /// which is simply this node's multiplayer authority. The server moves it from one client to
    /// another (<see cref="World.RaceNpcs"/>, issue #50). A peer that spawns the NPC after a move
    /// gets the current one in the spawn state (a spawn-only property of <c>Sync</c>): the spawn
    /// data still names the client that asked for the NPC.
    /// </summary>
    [Export]
    public int SimPeer
    {
        get => GetMultiplayerAuthority();
        set { if (value > 0 && value != GetMultiplayerAuthority()) SetSimulator(value); }
    }

    /// <summary>Server: when the proxy last received a state from its simulator (seconds, engine clock).</summary>
    /// <summary>When a net state last arrived, on the wall clock (<c>Core.RealClock</c>): a peer
    /// that has crashed stops sending in real time, whatever the simulation is doing (#579).</summary>
    public double LastNetState { get; private set; } = Core.RealClock.Now;

    private bool _netUp;

    /// <summary>
    /// A remote copy that heard nothing for this long stops being solid (30 states a second are
    /// expected): at racing speed the field behind reaches a frozen car within 2-3 s.
    /// </summary>
    private const double SilentSeconds = 1.0;

    /// <summary>
    /// Moves a race NPC to another simulator, on this peer. The node AND its <c>Sync</c> change
    /// authority (children do not follow the parent). The peer that becomes the simulator takes
    /// the body over from the last replicated state — where it is drawn right now, the replicated
    /// velocity, the mount — so nothing jumps; a peer that stops being it turns the body into a
    /// remote copy.
    /// </summary>
    public void SetSimulator(int peer)
    {
        bool was = IsMultiplayerAuthority();
        SetMultiplayerAuthority(peer, false);
        _sync?.SetMultiplayerAuthority(peer);
        LastNetState = Core.RealClock.Now;   // the new simulator gets a fresh grace period
        if (!_netUp || NetProxy) return;   // spawn state inside _Ready, or the server's data proxy
        bool now = IsMultiplayerAuthority();
        if (now == was) { _interp.NewSender(); return; }   // another remote sender: another clock
        if (now)
        {
            var kind = (RideKind)RideKindId;
            _remoteRide = null;
            SetRemoteEngine(null);
            Rotation = new Vector3(0, Rotation.Y, 0);
            if (kind != RideKind.OnFoot)
            {
                ApplyRide(kind, WorldVelocity, TuningBits, CarSetupId);
                if (_ride is { IsVehicle: true } machine) { EngineOn = true; VehicleHealth = machine.MaxHealth; }
            }
            else { _ride = null; Velocity = WorldVelocity; }
            RefreshVisual(force: true);   // the authority animates its own mount's visual
            // it is on the ground already: no drop-onto-terrain pass, unless nothing is solid here yet
            _placed = Terrain?.HasCollisionAt(GlobalPosition) != false;
            _body.Disabled = false;
            Visible = true;
            SetPhysicsProcess(true);
            Terrain?.AddAnchor(this, collision: true);
            _sync?.UpdateVisibility();
        }
        else
        {
            RideControls = null;
            _ride = null;
            Velocity = Vector3.Zero;
            SetPhysicsProcess(false);
            Terrain?.RemoveAnchor(this);
            _interp.NewSender();
            FitRemoteBody((RideKind)RideKindId);
        }
        GD.Print($"[npc] {Name} now simulated by peer {peer}{(now ? " (here)" : "")}");
    }

    /// <summary>Server: re-evaluates whether this player exists on <paramref name="viewer"/>.</summary>
    public void RefreshNetVisibility(long viewer) => _vis?.UpdateVisibility((int)viewer);

    public const int PoseStride = 0, PoseAir = 1, PoseTucked = 2;
    /// <summary>Hanging from a zipline; climbing a ladder, <c>Anim.X</c> = which half of the step (#359).</summary>
    public const int PoseHang = 4, PoseClimb = 5;
    /// <summary>Falling from height (#1154): the arms windmill, each peer on its own clock.</summary>
    public const int PoseFall = 7;

    /// <summary>
    /// Falling this fast (m/s, about a 4 m drop) the figure starts flailing, a little before a landing
    /// hurts (11 m/s), until it lands.
    /// </summary>
    private const float FlailFallSpeed = 9f;

    /// <summary>Seconds into the fall's windmill, on this peer's own clock (#1154).</summary>
    private float _flailClock;

    /// <summary>
    /// The hat on the figure, as an <see cref="Avatar.Headwear"/> (occasions, #18). Replicated like
    /// <see cref="HeldItemId"/>; set on the owner by <c>Occasions.OccasionHats</c>.
    /// </summary>
    [Export] public int HeadwearId { get; set; }

    private Avatar.Headwear Hat => (Avatar.Headwear)HeadwearId;

    /// <summary>
    /// The clothes on the figure, an <see cref="Avatar.Outfit"/> packed into 60 bits (#251).
    /// Replicated like <see cref="HeadwearId"/>; set on the owner by <c>Occasions.OccasionHats</c>
    /// from the inventory's body slots.
    /// </summary>
    [Export] public long OutfitBits { get; set; }

    private long _poseOutfit;

    /// <summary>
    /// Who the figure is, an <see cref="Avatar.Appearance"/> packed into an int (#394): build, face,
    /// eyes, skin, hair. 0 until the player chooses (the figure then comes from its rider index).
    /// Replicated like <see cref="OutfitBits"/>; set on the owner by <c>Occasions.OccasionHats</c>
    /// from <c>GameSettings.AppearanceBits</c>.
    /// </summary>
    [Export] public int AppearanceBits { get; set; }

    /// <summary>
    /// The fursuit worn over the figure (#2178): <see cref="Avatar.Fursuit.Encode"/>, empty = none (exactly the figure without it).
    /// Replicated like <see cref="AppearanceBits"/> and relayed unchanged; every peer decodes it defensively (<see cref="Avatar.FursuitRegistry.Parse"/>:
    /// capped length, a bad code is no suit). Set on the owner by <c>ClientWorld.PublishAppearance</c> from <c>GameSettings.FursuitCode</c>.
    /// </summary>
    [Export] public string FursuitCode { get; set; } = "";

    /// <summary>What the player plays on, shown on their <see cref="NameTag"/> (#1136).</summary>
    public const int DeviceDesktop = 0, DeviceVr = 1, DeviceMobile = 2;

    /// <summary>
    /// <see cref="DeviceDesktop"/>, <see cref="DeviceVr"/> or <see cref="DeviceMobile"/>: set by the
    /// owner every frame (a headset can start mid-game), replicated on change.
    /// </summary>
    [Export] public int DeviceKind { get; set; }

    private int _visualAppearance;
    private string _visualFursuit = "";
    /// <summary>The figure the body on screen was built from (a probe checks the owner's own body follows the Character menu).</summary>
    public int DrawnAppearance => _visualAppearance;

    /// <summary>This player's look as a figure of its own (a story cutscene's, #2622): the clothes, the hat, the suit it wears now.</summary>
    public Avatar.FigureLook StageLook
    {
        get
        {
            int rider = RiderIndex();
            if (AppearanceBits != 0) Avatar.Appearance.Register(rider, AppearanceBits);
            if (FursuitKey.Length != 0) Avatar.FursuitRegistry.Register(rider, FursuitKey);
            return new(FigurePalette(rider), Hat: Hat);
        }
    }

    /// <summary>The figure's colours with what it wears: the jersey of whoever owns it, the clothes it has on.</summary>
    private Avatar.HumanPalette FigurePalette(int rider) => Avatar.HumanPalette.ForRider(rider) with { Outfit = new(OutfitBits) };

    /// <summary>The suit as a part of the keys that decide when a figure is drawn again (never null).</summary>
    private string FursuitKey => FursuitCode ?? "";

    /// <summary>
    /// The index this figure's palette is made from: its owner's peer id, so a race's riders are told
    /// apart by their jerseys. An NPC is offset from the client that asked for it (#394), so it gets a
    /// figure of its own rather than that player's chosen one (<see cref="Avatar.Appearance.For"/>).
    /// </summary>
    public int RiderIndex() => Npc && NetId(Name) is long npcId && npcId < 0
        ? unchecked((int)Net.PlayerReplication.NpcOwner(npcId) + 100 * (int)(1 + (-npcId) % 1000))
        : GetMultiplayerAuthority();

    /// <summary>
    /// The figure's right hand in this node's local space, or null when no figure is drawn
    /// (first person on foot, or mounted). Updated whenever the body mesh is posed.
    /// </summary>
    public Transform3D? HandLocal { get; private set; }

    /// <summary>The closed fist's grip frame (ring centre, handle axis along Z) while a sword is drawn, in this body's space; else null (<see cref="Avatar.HandGrip"/>).</summary>
    public Transform3D? GripLocal { get; private set; }

    /// <summary>The largest angle (degrees) and distance (cm) seen between the item hand frame used before the grip (<c>HandBasis</c>, a guessed socket) and the skinned hand bone / the closed fist's ring centre (an audit, #1371).</summary>
    public float HandBoneMaxDeg, HandSocketMaxCm;

    /// <summary>
    /// What the item hand is doing with the held item: 0 idle, 1 aim, 2 use. Replicated next to
    /// <see cref="HeldItemId"/>; written by the owner (<c>ItemController</c>). Every peer derives the
    /// arm pose (<see cref="Avatar.ItemArmPose"/>) from it plus the held item's kind.
    /// </summary>
    [Export] public int ItemAction { get; set; }

    /// <summary>
    /// 0 not dancing, 1 dancing to the nearest playing radio, 2 and up the emote
    /// <c>DanceId - 2</c> of the emote wheel (#404, <see cref="Avatar.HumanMeshBuilder.EmoteName"/>).
    /// Replicated like <see cref="ItemAction"/>; toggled by the owner with E beside a radio
    /// (<see cref="TryInteract"/>) or picked on the wheel (<see cref="EmoteWheel"/>). The beat itself
    /// is never replicated: every peer reads it off the radio and the shared clock
    /// (<c>Items.RadioBody.BeatAt</c>), or, for an emote with no music near, off the shared clock
    /// alone at <see cref="FreeBpm"/>, which is what keeps everyone on the same step.
    /// </summary>
    [Export] public int DanceId { get; set; }

    /// <summary>
    /// 1 while down (knocked out, or eliminated in a match), else 0. Replicated like
    /// <see cref="DanceId"/>; written by the owner. Other peers' hit tests skip a downed body
    /// (<c>Items.PlayerHits</c>).
    /// </summary>
    [Export] public int Down { get; set; }

    /// <summary>The arm pose currently drawn and its 0..1 blend, eased in and out on every peer.</summary>
    public Avatar.ItemArmPose DrawnArmPose => _itemArmCur;
    public float DrawnArmBlend => _itemArmBlend;
    private Avatar.ItemArmPose _itemArmCur;
    private float _itemArmBlend;
    private bool _itemArmInit;

    /// <summary>The dance's 0..1 ease, and the music it follows (kept through the ease-out).</summary>
    private float _danceWeight;
    private Items.RadioManager.Music? _danceMusic;
    /// <summary>How many are dancing to the same music, counted twice a second (#261).</summary>
    private int _danceCrowd;
    private double _danceCrowdAt;
    /// <summary>The emote before the current one and when it changed, for the crossfade between two picks (#404).</summary>
    private int _emoteDrawn = -1, _emotePrev = -1;
    private double _emoteSince;

    /// <summary>First <see cref="DanceId"/> that is an emote (#404).</summary>
    public const int EmoteDanceBase = 2;
    /// <summary>The tempo an emote keeps with no music near: the shared clock's, so every peer agrees.</summary>
    public const float FreeBpm = 120f;
    /// <summary>The dance this peer drew last frame (the owner's own or a remote copy's), null at rest: for the probes.</summary>
    public Avatar.DanceParams? DrawnDance { get; private set; }
    /// <summary>The emote being played (0-based catalog index), or -1.</summary>
    public int Emote => DanceId >= EmoteDanceBase ? DanceId - EmoteDanceBase : -1;

    /// <summary>An item asking for a narrower view (binoculars, a camera's viewfinder); null for the normal FOV.</summary>
    public float? FovOverride { get; set; }

    /// <summary>
    /// Look from the eye even in third person, with the body hidden — raising binoculars to your
    /// face over a shoulder camera would otherwise zoom into the back of your own head.
    /// </summary>
    public bool ScopeView { get; set; }

    /// <summary>Multiplies mouse and stick look; an item zoomed to 10° turns it down so aim stays steady.</summary>
    public float LookScale { get; set; } = 1f;

    public bool IsFirstPerson => !_thirdPerson;

    /// <summary>First person as the player chose it: also true while a throw has borrowed third person.</summary>
    public bool ChoseFirstPerson => !_thirdPerson || _borrowedThird;

    /// <summary>
    /// True while this owner's on-foot figure is seen from its own eye (first person, a scope, a
    /// throw's lens still in the head): built, posed and drawn on <see cref="Avatar.OwnBody.Layer"/> (#833).
    /// </summary>
    public bool BodyFromEye => _walker != null && _walker.Layers == Avatar.OwnBody.Layer;

    /// <summary>
    /// 0..1: an item held ready to throw wants the close over-the-shoulder camera (set every frame by
    /// <see cref="Items.ItemController"/>, like <see cref="FovOverride"/>). In first person the view
    /// is lent to third person for as long as it lasts, pulled out of the head and back.
    /// </summary>
    public float ThrowAim { get; set; }

    /// <summary>
    /// Third person: face where the view points, whatever the feet do, as a throw's wind-up does. Set
    /// every frame by <c>ItemController</c> while a fishing line is in use (#493): the cast goes along the view.
    /// </summary>
    public bool SquareToView { get; set; }

    /// <summary>
    /// A gun shouldered with Aim (set every frame by <see cref="Items.ItemController"/>, #460): the
    /// close shoulder camera of a throw, a little tighter, the body squared up to the view with the
    /// gun in its arms. From first person it is lent third person the same way.
    /// </summary>
    public bool GunAim { get; set; }

    /// <summary>The on-foot camera's side: 1 over the right shoulder, -1 the left, eased between on a swap (#460).</summary>
    private float _shoulderSide = Core.GameSettings.Current.LeftShoulder ? -1f : 1f;

    /// <summary>Camera tremble in radians, set every frame (a fully wound-up throw shakes).</summary>
    public float CameraShake { get; set; }

    /// <summary>The throw camera's eased weight.</summary>
    private float _throwBlend;

    /// <summary>Third person lent to a throw from first person: given back when the throw camera has eased out.</summary>
    private bool _borrowedThird;

    /// <summary>In a car's, a truck's or a bus's driver's seat, looking out through the windscreen (not the chase camera, not the garage's orbit).</summary>
    public bool InCockpit => !_thirdPerson && HasCockpit && ShowroomYaw == null && SeatIndex == 0;

    /// <summary>What is ridden has a driver's seat with a cockpit (#69 cars, #157 trucks and buses, #421 aircraft).</summary>
    private bool HasCockpit => _ride is Car or Truck or Airstairs or Airliner or Excavator or WheelLoader or CompactRoller or Telehandler or MiniDumper or Train;

    private Rideable? _ride;
    private RideMotion _motion;
    private float _slipCam;
    private Node3D? _visual;
    private RideKind _visualKind = RideKind.OnFoot;
    private int _visualSetup;
    private long _visualTuning;
    // the clothes a ride's rider was drawn in (#251): a change redraws the ride
    private long _visualOutfit;
    private readonly Avatar.FigureWind _walkWind = new();
    /// <summary>Owner: seconds until every door open while getting in (the driver's, any left open) shuts.</summary>
    private float _shutDriverIn;
    /// <summary>Doors shut by themselves above this speed, m/s (20 km/h).</summary>
    private const float DoorsShutSpeed = 20f / 3.6f;

    /// <summary>
    /// The garage's orbit of the chase camera round the car, radians from behind it, or null for the
    /// normal chase view. Set by <see cref="Vehicles.GarageUi"/> while it is open.
    /// </summary>
    public float? ShowroomYaw { get; set; }

    /// <summary>The replicated pose properties, in one place for the synchronizer and <c>--synccheck</c>.</summary>
    public static readonly string[] PoseProperties = { ".:NetPose", ".:PoseKind", ".:Anim" };

    /// <summary>
    /// The replicated properties sent only when they change (ride, seat, items, clothes, …). The movie
    /// recorder (#638) keeps the same set as events: <c>--moviecheck</c> fails if the two drift apart.
    /// </summary>
    public static readonly string[] OnChangeProperties = { ".:RideKindId", ".:CarSetupId", ".:TuningBits", ".:DoorsOpen", ".:TrailerCode", ".:RidingWith", ".:SeatIndex", ".:DeckOn", ".:DeckSection", ".:HeldItemId", ".:ItemAction", ".:PoseKind", ".:HeadwearId", ".:OutfitBits", ".:AppearanceBits", ".:FursuitCode", ".:Soaked", ".:DeviceKind", ".:DanceId", ".:FightPose", ".:AuraPose", ".:SchwingPose", ".:HeldRadio", ".:BackItemId", ".:CarRadio", ".:CarCd", ".:Down", ".:RadioVolume", ".:PhoneState", ".:LiftLine", ".:LiftCarrier", ".:CoasterSeat", ".:TrackLegs", ".:HeldFace" };

    // --- figure animation ---
    private Avatar.SkinnedFigure? _walker;
    private Avatar.HumanPalette _walkPalette = Avatar.HumanPalette.Default;
    /// <summary>The figure's colours and clothes as drawn now: the VR hands wear its skin and gloves (#648).</summary>
    public Avatar.HumanPalette WalkPalette => _walkPalette;
    private float _stridePhase;
    /// <summary>Remote: the last replicated gait phase, so a fresh one is taken and a repeat integrated.</summary>
    private float _seenPhase = float.NaN;
    /// <summary>Owner: the stunned figure's lean toward the ground, eased.</summary>
    private float _downRot;
    /// <summary>Remote: a private instance of what the owner rides, for its <see cref="Rideable.AnimateRemote"/> state.</summary>
    private Rideable? _remoteRide;
    private Audio.EngineSynth? _remoteEngine;

    /// <summary>Free look while riding. Steering owns the body's yaw, so the eyes get their own.</summary>
    private float _lookYaw;
    private bool _lookingBehind;
    /// <summary>Seconds since the mouse or the right stick last looked: the cockpit's look springs back only once they let go.</summary>
    private float _lookIdle;
    /// <summary>Seconds without mouse or stick look before a vehicle's chase camera swings back behind it.</summary>
    private const float ChaseRecentreDelay = 5f;
    /// <summary>Cockpit: the head's sway from the car's accelerations, eased (node space: +X right, +Z back).</summary>
    private Vector3 _headSway;

    // --- third person on foot ---
    /// <summary>
    /// World yaw of the on-foot view. The mouse and stick turn this, not the body: in first
    /// person the body is set to it every frame, which is the old behaviour exactly; in third
    /// person the body turns to face where it is going instead, and the camera orbits freely.
    /// Movement is always relative to this, so "forward" is into the screen either way.
    /// </summary>
    private float _viewYaw;

    /// <summary>Third person (over the shoulder / chase) or first. Toggled with V / R3, saved.</summary>
    private bool _thirdPerson = Core.GameSettings.Current.ThirdPerson && !XR.XrSession.Active;

    /// <summary>Smoothed camera pivot height, so a step up or a hop does not jerk the view.</summary>
    private float _pivotY = float.NaN;

    /// <summary>Spring-arm length as a fraction of the wanted distance: snaps in at walls, eases out.</summary>
    private float _armBlend = 1f;

    /// <summary>Seconds airborne, so a single frame off a kerb does not flash the jump pose.</summary>
    private float _airTime;

    private const float ShoulderHeight = 1.55f;
    private const float ShoulderOffset = 0.55f;
    private const float ArmLength = 3.3f;

    /// <summary>
    /// The player's own zoom of the on-foot arm (#1149), Genshin's way: from <see cref="ZoomFar"/> in
    /// to <see cref="ZoomFace"/>, where the pivot has climbed from the shoulder to the eyes and come in
    /// off the shoulder, so the nearest stop frames the face (orbit round to the front to see it).
    /// <see cref="_zoom"/> eases to <see cref="_zoomWant"/>; owner only, never sent.
    /// </summary>
    private float _zoomWant = ArmLength, _zoom = ArmLength;
    private const float ZoomFace = 0.6f, ZoomFar = 8f, ZoomStep = 1.2f;
    /// <summary>R3 held on a pad: the right stick's up and down zoom; let go without zooming, it is the view switch.</summary>
    private bool _padZoomHeld, _padZoomed;

    /// <summary>Steps the on-foot zoom in (<paramref name="steps"/> &gt; 0) or out, by a factor a step.</summary>
    public void ZoomView(float steps) => _zoomWant = Mathf.Clamp(_zoomWant / Mathf.Pow(ZoomStep, steps), ZoomFace, ZoomFar);

    /// <summary>The on-foot zoom's arm length, for a check.</summary>
    public float ViewZoom => _zoom;

    /// <summary>How fast the body swings round to face the direction of travel, 1/s.</summary>
    private const float BodyTurnRate = 12f;

    /// <summary>Camera pull-in when the chase position is inside a hillside.</summary>
    private float _chaseBlend = 1f;

    /// <summary>
    /// How far the chase camera trails round the outside of the current turn, radians. Bolted
    /// dead behind, the camera turned exactly as fast as the bike, so a corner showed up as the
    /// whole world swinging round a rider who never moved in frame — the stiffness was half the
    /// camera. Trailing it lets you see the machine carve across the picture and then reel the
    /// view in after it.
    /// </summary>
    private float _turnLag;

    /// <summary>Smoothed real ground speed, for telling an impact from terrain roughness.</summary>
    private float _realSpeed;
    /// <summary>Smoothed commanded-minus-achieved ground speed, m/s.</summary>
    private float _shortfall;

    /// <summary>How fast the smoothed real speed follows the measured one, per second.</summary>
    private const float ImpactResponse = 6f;

    /// <summary>A shortfall smaller than this is the ground, not a wall. m/s.</summary>
    private const float ImpactTolerance = 1.0f;

    /// <summary>How hard an impact bleeds the model's speed, m/s². A crash, not a brake.</summary>
    private const float ImpactDecel = 25f;

    /// <summary>What is being ridden, or null on foot. Read by the HUD and the picker.</summary>
    public RideKind Ride => (RideKind)RideKindId;

    /// <summary>The drawn body — figure, machine or craft — or null in first person on foot.</summary>
    public Node3D? Visual => _visual;

    /// <summary>Ground speed, m/s — for a speedometer, and for the trainer link later.</summary>
    public float RideSpeed => _motion.Speed;
    /// <summary>The travel off the nose, rad (+ left): a skid, a drift, a hop turn landed across (#954).</summary>
    public float RideSlip => _motion.Slip;

    // --- what the feel layer (PlayerFeel: sound, shake, particles, HUD) listens to ---
    /// <summary>Touched down; the argument is the downward speed that was arrested, m/s.</summary>
    public event Action<float>? Landed;
    public event Action? Jumped;
    public event Action? WallJumped;
    public event Action? SlideStarted;
    public event Action? Mantled;
    /// <summary>A mounted collision; the argument is the speed it took off, m/s.</summary>
    public event Action<float>? Impacted;

    /// <summary>Horizontal speed, m/s, whatever is carrying the player.</summary>
    public float GroundSpeed => _ride is Flyer ? _flight.Velocity.Length()
        : _ride != null ? _motion.Speed : MathX.FlatLength(Velocity);

    /// <summary>The vehicle's live state (bank, lean, yaw rate) — zeroed on foot.</summary>
    public RideMotion Motion => _motion;

    /// <summary>The controls the vehicle saw last step, for pedal and brake sounds.</summary>
    public RideInput LastRideInput { get; private set; }

    /// <summary>The camera this player is looking through is the one on screen.</summary>
    public bool IsViewing => _camera is { Current: true } || (_camera != null && XR.XrSession.Anchor == _camera);

    /// <summary>The building this player is inside (<see cref="Interiors.BuildingKey"/> text), or null outdoors.</summary>
    public string? InteriorKey
    {
        get => _interiorKey;
        private set
        {
            _interiorKey = value;
            // Under this angle to a wall Godot stops the body instead of sliding it. At the corner of a wall or a sofa it stood still for good, the way
            // beside it free: bots, and a player who kept walking (#2342). Indoors there is no slope it could climb by sliding (#883), so it always slides.
            WallMinSlideAngle = value != null ? 0f : OutdoorWallSlideAngle;
        }
    }
    private string? _interiorKey;
    /// <summary>Godot's own default, rad.</summary>
    internal const float OutdoorWallSlideAngle = 15f * Mathf.Pi / 180f;
    public bool Indoors => InteriorKey != null;

    /// <summary>
    /// Puts the player inside an interior. Everything that measures against the terrain — the
    /// drop-onto-the-ground pass, the under-the-terrain rescue, the base-jump height — has to stand
    /// down while this is set: the interior is thousands of metres under the ground it would test.
    /// </summary>
    public void EnterInterior(string key, Vector3 at, float yaw)
    {
        if (_sliding) EndSlide();
        InteriorKey = key;
        RequestReplacement();
        _placed = true;
        GlobalPosition = at;
        _viewYaw = yaw;
        Rotation = new Vector3(0, yaw, 0);
        RememberSafe(at);
    }

    /// <summary>
    /// Steps through an open doorway into the space on the other side: the same stride carried
    /// across by the door's map, so position, heading and momentum all come through, and nothing
    /// resets the way a teleport does. <paramref name="interiorKey"/> is null going out.
    /// </summary>
    public void CrossDoor(string? interiorKey, Vector3 at, float turn, Basis map)
    {
        InteriorKey = interiorKey;
        GlobalPosition = at;
        Velocity = map * Velocity;
        _viewYaw += turn;
        // mounted, the machine's heading is what sets the body's yaw every step
        _motion.Yaw += turn;
        Rotation = new Vector3(Rotation.X, Rotation.Y + turn, Rotation.Z);
        RememberSafe(at);
        _pivotY = float.NaN;
    }

    /// <summary>
    /// An elevator ride (#557): the same spot in the cabin, <paramref name="rise"/> metres up or down,
    /// at rest. Not a teleport to new ground: the cabin's floor is right there.
    /// </summary>
    public void RideLift(float rise)
    {
        GlobalPosition += Vector3.Up * rise;
        Velocity = Vector3.Zero;
        _fallSpeed = 0f;
        RememberSafe(GlobalPosition);
        _pivotY = float.NaN;
    }

    /// <summary>Back outside; null <paramref name="at"/> just drops the state (a teleport is moving us anyway).</summary>
    public void LeaveInterior(Vector3? at, float yaw)
    {
        InteriorKey = null;
        if (at is not { } p) return;
        RequestReplacement();
        GlobalPosition = p;
        _viewYaw = yaw;
        Rotation = new Vector3(0, yaw, 0);
        RememberSafe(p);
    }

    /// <summary>Downward speed while mounted and airborne, for the ride landing.</summary>
    private float _rideFall;
    private bool _rideWasOnFloor = true;

    // --- tricks, landings and boost (mounted) ---
    /// <summary>
    /// Trick rotation of the rider and machine, radians: a flip about the pitch axis and a spin
    /// about the vertical. Visual only: the body keeps travelling along its heading, and what
    /// matters is whether the figure comes back round to upright before the wheels or skis
    /// touch down.
    /// </summary>
    private float _airPitch, _airSpin;
    private float _rideAir;
    private float _bailTimer;

    /// <summary>Boost, 0..1. Filled by air, clean landings and tricks; spent with Q / LB. Game profile.</summary>
    public float BoostMeter { get; private set; }
    public bool Boosting { get; private set; }

    // --- flight ---
    private FlightMotion _flight;
    private Vector3 _camFwd = Vector3.Forward;

    /// <summary>The flying craft's live state (velocity, attitude, spool) — zeroed on the ground.</summary>
    public FlightMotion Flight => _flight;

    /// <summary>Height above the terrain, m, updated while flying. For the HUD and proximity.</summary>
    public float Clearance { get; private set; }

    /// <summary>The vehicle instance, for the feel layer to read its tuning (null on foot).</summary>
    public Rideable? Vehicle => _ride;

    /// <summary>
    /// Mounted on anything that rolls or slides, the box it passes a doorway with (a garage's or a
    /// barn's, <see cref="Interiors.InteriorManager"/>): half its width and length and its height,
    /// measured from its model. Null on foot, and flying: a craft never goes through a door.
    /// </summary>
    public (float HalfWidth, float HalfLength, float Height)? DoorwayBox =>
        _ride is { } ride and not Flyer
            ? (ride.ParkedBox.Size.X / 2, ride.ParkedBox.Size.Z / 2, Mathf.Max(ride.ParkedBox.Size.Y, ride.BodyHeight))
            : null;

    /// <summary>
    /// For the flight probe: put an already-mounted craft in the air at a position and velocity,
    /// as if it had taken off. A plane needs a runway and a paraglider a launch slope, and neither
    /// is what a test of the flight model is about.
    /// </summary>
    /// <summary>
    /// The body's floor contact is the old spot's until it moves: one still step where it is now clears it
    /// (#456). For a body put somewhere by hand, before a flight step reads <c>IsOnFloor</c> as the ground under it.
    /// </summary>
    private void ClearFloorContact()
    {
        Velocity = Vector3.Zero;
        MoveAndSlide();
    }

    public void DebugLaunch(Vector3 position, Vector3 velocity)
    {
        GlobalPosition = position;
        // or the first flight step at 600 m sees the runway under it, a touchdown with the gear up (#456)
        ClearFloorContact();
        // placed by hand, so it need not wait for terrain under it (a probe over no terrain at all)
        _placed = true;
        _flight.Velocity = velocity;
        Velocity = velocity;
        // pointed where it is going: a dive is a dive, not level flight with a sink rate
        if (_ride is Airliner airliner && velocity.LengthSquared() > 1f)
        {
            // flying: gear up, the attitude along the path with the angle of attack that carries it
            airliner.State.OnGround = false;
            airliner.State.GearDown = false;
            airliner.State.Gear = 0f;
            airliner.State.Lever = airliner.State.Spool = 0.6f;
            airliner.State.Velocity = velocity;
            airliner.State.Attitude = Flyer.Orient(velocity, Vector3.Up, Vector3.Forward) * new Basis(Vector3.Right, 0.05f);
            airliner.State.PathTarget = Mathf.Asin(Mathf.Clamp(velocity.Normalized().Y, -1f, 1f));
            airliner.Begin(ref _flight, velocity, Rotation.Y);
        }
        else if (_ride is Plane && velocity.LengthSquared() > 1f)
        {
            _flight.Attitude = Flyer.Orient(velocity, Vector3.Up, Vector3.Forward);
            _flight.Airspeed = velocity.Length();
            _flight.Spin = 0f;
        }
        _settle = 0f;
    }

    /// <summary>Raise an announcement from outside (the feel layer's proximity score).</summary>
    public void Announce(string text, bool good) => Announced?.Invoke(text, good);

    /// <summary>Flying anything (wingsuit, canopy, helicopter, plane).</summary>
    public bool IsFlying => _ride is Flyer;

    /// <summary>The look input turns the craft instead of looking around it (helicopter).</summary>
    private bool LookSteersRide => _ride is Flyer { LookSteers: true };

    /// <summary>Base-jump deploy needs this much air under the feet, m.</summary>
    private const float DeployClearance = 12f;

    /// <summary>A landing verdict or trick name to show; true for a good one.</summary>
    public event Action<string, bool>? Announced;

    private bool _hopWanted;

    /// <summary>
    /// A ride's hop asked for by code, as Space asks for it (#954: a bot's or a probe's hop turn):
    /// taken on this physics step if the ride is on the ground and can hop, else dropped.
    /// </summary>
    public void Hop() => _hopWanted = true;

    // --- vehicle state while driving, and the player's own health ---
    /// <summary>The engine of the vehicle being driven is running. Entering starts it.</summary>
    public bool EngineOn { get; private set; } = true;

    /// <summary>Hit points of the vehicle being driven; at zero it goes up.</summary>
    public float VehicleHealth { get; private set; } = 100f;

    public const float MaxHealth = 100f;
    public float Health { get; private set; } = MaxHealth;

    /// <summary>Hurt by this much (the feel layer flashes and shakes).</summary>
    public event Action<float>? Hurt;

    /// <summary>
    /// Health reached zero. The peer is whoever last hurt this player within
    /// <see cref="CreditSeconds"/> (0 for nobody), the cause is what finished them.
    /// </summary>
    public event Action<long, DamageCause>? Died;

    /// <summary>
    /// Asked when this player goes down: true keeps them down (<see cref="Eliminated"/>) instead
    /// of the knockout's revive a few seconds later. A Battle Royale match sets it.
    /// </summary>
    public static Func<FootPlayer, bool>? StayDown;

    /// <summary>
    /// Asked every flight step with the craft's velocity: a corrected one keeps it inside the game mode's
    /// bounds, null leaves it be. A Battle Royale sets it for gliders (#485): nobody glides out of the zone.
    /// </summary>
    public static Func<FootPlayer, Vector3, Vector3?>? FlightFence;

    /// <summary>
    /// Asked before health regenerates: false stops it. A Battle Royale match sets it (#455), where
    /// health comes back only from bandages and kits, so a fight leaves its marks.
    /// </summary>
    public static Func<FootPlayer, bool>? Regenerates;

    /// <summary>
    /// Asked every walk step: the top speed (m/s) of a body disguised as a prop (Versteckis, #1268), null when it is
    /// itself. A prop walks only: no run, jump, slide or emote, and on a desktop its view is lent third person.
    /// </summary>
    public static Func<FootPlayer, float?>? PropWalk;

    /// <summary>Down for good, until <see cref="Respawn"/>: out of the match.</summary>
    public bool Eliminated { get; private set; }

    /// <summary>Armour left, 0..<see cref="MaxArmor"/>: it takes half of every weapon hit while it lasts.</summary>
    public float Armor { get; private set; }
    public const float MaxArmor = 50f;

    /// <summary>A hit this recent still credits its shooter with the kill, whatever finishes the job.</summary>
    public const double CreditSeconds = 10;
    private long _lastAttacker;
    private double _lastAttackedAt = -99;
    /// <summary>Shaken by something nearby — an explosion — at this strength, 0..1.</summary>
    public event Action<float>? Shaken;
    public event Action<bool>? EngineToggled;

    /// <summary>The e-bike's remote stepped to a mode (#1167): the feel layer beeps it.</summary>
    public event Action<AssistLevel>? AssistChanged;

    private double _sinceHurt = 99;

    /// <summary>
    /// Seconds since being thrown from a wreck. Its own explosion goes off beside the pilot, and
    /// at full strength it would kill every time; "thrown clear, hurt" is the design, so the hit
    /// is capped — a crash costs about half your health, and only kills someone already hurt.
    /// </summary>
    private double _ejected;
    private const float EjectBlastCap = 55f;
    private Vector3 _lastSafe;
    private bool _hasSafe;
    /// <summary>The space <see cref="_lastSafe"/> was recorded in: an interior key, or null outside.</summary>
    private string? _safeSpace;
    private double _safeTimer;
    private float _deadTimer;

    /// <summary>Seconds left in which a fresh ride's contacts are not impacts (see ApplyRide).</summary>
    private float _settle;
    private const float SettleTime = 1f;

    /// <summary>How close a parked vehicle has to be to get into it, m.</summary>
    public const float EnterReach = 3.5f;

    private const float FlipRate = 5.0f;         // rad/s: a backflip in ~1.3 s of air
    private const float SpinRate = 6.5f;         // rad/s: a 360 in ~1 s
    private const float SettleRate = 3.5f;       // rad/s: an unfinished rotation eases home
    private const float CleanAngle = 0.5f;       // within ~30 deg of upright: clean
    private const float SloppyAngle = 1.1f;      // within ~63 deg: ridden away from, badly
    private const float BoostAccel = 7f;         // m/s^2 while boosting
    private const float BoostDrain = 0.4f;       // meter per second

    /// <summary>
    /// Replaces the keyboard while mounted, when set.
    ///
    /// <para>
    /// A home trainer <i>is</i> an input device: it reports watts and cadence, which is what the
    /// throttle means to <see cref="Bicycle"/>. Routing it through here rather than into the
    /// vehicle keeps one movement path for a keyboard rider and a pedalling one, so a bug can
    /// only be in one of them. <see cref="RideProbe"/> uses the same seam to ride headlessly.
    /// </para>
    /// </summary>
    public Func<RideInput>? RideControls { get; set; }

    /// <summary>
    /// A race NPC (<see cref="World.RaceNpc"/>), set before the node enters the tree. Its authority
    /// copy is simulated like a player's (physics, replication, <see cref="RideControls"/>) but has
    /// no camera, no feel layer and reads no input: the owner's keys drive the owner, not its NPCs.
    /// </summary>
    public bool Npc { get; set; }

    /// <summary>
    /// Replaces the move stick on foot, when set: a world-space wish (length up to 1) and whether to
    /// run. The scripted runner (<see cref="AutoPilot"/>) walks through it, as a rider through
    /// <see cref="RideControls"/>.
    /// </summary>
    public Func<(Vector3 Wish, bool Run)>? WalkControls { get; set; }
    /// <summary>On foot, on the ground, moving with the run intent (Shift, pad L3, a bot's Run): the item holsters on its start (#1369).</summary>
    public bool SprintIntent { get; private set; }

    /// <summary>
    /// Jump and crouch for a body that reads no keys (an <see cref="Npc"/>, a server-run bot, #837),
    /// read with <see cref="WalkControls"/>: held, as the keys would be (a jump is a press = false then
    /// true). Null: neither.
    /// </summary>
    public Func<(bool Jump, bool Crouch, bool Climb)>? FootActions { get; set; }

    /// <summary>The jump key belongs to something else this frame (the concert pogo, #1150): no jump. Owner only.</summary>
    public bool JumpTaken { get; set; }

    /// <summary>A festival game has the hands (the stone put, #1269): no item is used while it runs. Owner only; nothing is replicated.</summary>
    public bool GameBusy { get; set; }
    /// <summary>The look (mouse and right stick) belongs to something else this frame (the flag swinger's figures, #1269): the camera stays. Owner only.</summary>
    public bool LookTaken { get; set; }

    /// <summary>
    /// A bot (#837): a body the dedicated server runs itself (authority 1), an <see cref="Npc"/> with
    /// no race driver. Set from the spawn data on every peer, before the node enters the tree: clients
    /// mark it (<see cref="Bots.BotTag"/>), the server's <c>Bots.BotDirector</c> drives it.
    /// </summary>
    public bool Bot { get; set; }

    /// <summary>A bot's display name (spawn data), shown on its <see cref="Bots.BotTag"/>; empty for everyone else.</summary>
    public string BotName { get; set; } = "";

    /// <summary>
    /// Replaces the keys while flying, when set, as <see cref="RideControls"/> does on the ground: a
    /// scripted pilot (the trailer's aircraft, #706) flies through it, so several craft can fly at
    /// once without pressing the one global input map.
    /// </summary>
    public Func<FlightInput>? FlyControls { get; set; }

    private Camera3D? _camera;
    private CollisionShape3D _body = null!;
    private CapsuleShape3D _capsule = null!;
    private CapsuleShape3D? _standProbe;
    private float _pitch;

    /// <summary>Additive camera pitch (rad, + = up) from a recoil; decays on its own. Never enters <see cref="LookPitch"/>.</summary>
    private float _punch;

    /// <summary>Kicks the view up by <paramref name="radians"/>; it settles back in about a quarter of a second.</summary>
    public void Punch(float radians) => _punch = Mathf.Min(_punch + radians, 0.16f);

    private float _jolt;

    /// <summary>The body rocks back from a shot fired by this figure (every peer runs it from the Shot event; decays on its own).</summary>
    public void BodyJolt(float strength = 1f) => _jolt = Mathf.Clamp(strength, 0f, 1.5f);

    /// <summary>Where the eyes are, world space: the origin of anything you fire (third person's camera is metres behind it).</summary>
    public Vector3 EyePosition => GlobalPosition + Vector3.Up * EyeLevel;
    /// <summary>The view's pitch (radians, + up), clamped as the mouse would; for probes that aim.</summary>
    public float LookYaw { get => _viewYaw; set => _viewYaw = value; }
    public float LookPitch { get => _pitch; set => _pitch = ClampPitch(value); }
    private bool _placed;
    /// <summary>Spawned and not yet dropped onto its ground (the ground's collision is not built yet): held where it spawned, not falling.</summary>
    internal bool AwaitingGround => !_placed && !Indoors;
    private double _sinceSnapWarning = 99;

    // --- walk feel state ---
    private float _bobPhase;
    private float _bobStrength;
    private float _landingDip;
    private const float DipStep = 1f / 60f;
    private float _landingVelocity;
    private bool _wasOnFloor = true;
    private float _fallSpeed;
    private float _speedSmoothed;

    // --- slide / wall jump state ---
    private bool _sliding;
    private float _slideTime;
    private float _slideCooldown;
    private float _slideBlend;      // 0 standing, 1 fully down — drives the camera only
    private bool _jumpHeld;
    private bool _crouchHeld;

    /// <summary>
    /// Pad sprint is a click of L3 that lasts until the stick is let go, the convention on every
    /// console shooter: holding a stick button down while also steering with it is a cramp.
    /// </summary>
    private bool _sprintLatch;
    private bool _sprintHeld;
    private int _wallJumps;
    private Vector3 _lastWallNormal = Vector3.Zero;
    private float _wallCoyote;
    private Vector3 _coyoteNormal = Vector3.Zero;
    private float _jumpBuffer;

    /// <summary>
    /// Ground coyote time: a jump pressed just after running off an edge still counts. Without
    /// it a jump timed to a lip lands a frame late and the player simply walks off the edge,
    /// the commonest "the controls ate my input" complaint there is.
    /// </summary>
    private float _groundCoyote;

    /// <summary>Seconds of being dazed after a crash: no movement input, on foot.</summary>
    private float _stunTimer;
    private const float GroundCoyoteTime = 0.12f;

    // --- mantle: pulling up onto a ledge ---
    private bool _mantling;
    private float _mantleT;
    private Vector3 _mantleFrom, _mantleRise, _mantleTo, _mantleForward;
    private float _mantleExitSpeed;
    private const float MantleMin = 0.45f;   // below this it is a step, and floor snapping takes it
    private const float MantleMax = 2.1f;    // a hand over a wall a head taller than you
    private const float MantleTime = 0.36f;

    public Camera3D Camera => _camera!;
    /// <summary>The camera when this body has one: never a remote copy, an NPC or a bot (#837).</summary>
    public Camera3D? CameraOrNull => _camera;

    /// <summary>True while sliding — for footstep/scrape audio and third-person poses.</summary>
    public bool IsSliding => _sliding;

    /// <summary>Rises to 1 with each footfall — hook sounds or footstep effects here.</summary>
    public float StepPhase => _bobPhase;

    /// <summary>
    /// Re-runs the drop-onto-the-ground pass. Called after a teleport, where the body has
    /// been put down over terrain that has not streamed in yet.
    /// </summary>
    public void RequestReplacement()
    {
        _placed = false;

        // a teleport while falling is not a landing: arriving must not charge for the fall
        _fallSpeed = 0f;
        Velocity = Vector3.Zero;

        // A teleport is not a descent: arriving somewhere new at 60 km/h because that is how
        // fast you left is how a rider ends up in a lake.
        _motion.Speed = 0f;

        // a teleport mid-slide would otherwise land you crouched in the new place, with the
        // capsule still short and no ground contact to end the slide against
        if (_sliding && _body is not null)
        {
            _sliding = false;
            _slideCooldown = 0;
            SetBodyHeight(StandHeight);
        }
    }

    /// <summary>Turns the view (a probe's look around, e.g. aft down a hold), radians, + left.</summary>
    public void TurnView(float by) => _viewYaw += by;

    /// <summary>A probe's free look around a craft (the chase camera orbits by it; it recentres when left alone).</summary>
    public void OrbitView(float by) => _lookYaw += by;

    /// <summary>
    /// A teleport that also turns a mount: the body at <paramref name="at"/>, stopped, facing
    /// <paramref name="yaw"/>, put down on the ground once it is there. Setting <c>Rotation</c> alone
    /// does not turn a ridden vehicle: its step writes the rotation back from its own heading.
    /// </summary>
    public void PlaceAt(Vector3 at, float yaw)
    {
        LeaveCoaster();
        RequestReplacement();
        GlobalPosition = at;
        Rotation = new Vector3(0, yaw, 0);
        _motion.Yaw = yaw;
        _motion.YawRate = 0f;
        _motion.Slip = 0f;
        _viewYaw = yaw;
    }

    /// <summary>
    /// A body is what needs ground under it, so it registers itself as a collision anchor
    /// rather than relying on whoever spawned it to remember - the ride probe did not.
    /// </summary>
    public override void _EnterTree()
    {
        // on the dedicated server only a body the server runs itself (a bot, #837) wants collision:
        // a player's proxy re-entering the tree stays a plain anchor
        if (Terrain != null && !Terrain.HasAnchor(this))
            Terrain.AddAnchor(this, collision: !Net.NetworkManager.DedicatedServer || IsMultiplayerAuthority());
        // a body stands in a cinema's beam and shadows it (#1279)
        Interiors.InteriorNode.BeamBodies.Add(this);
        // back in the tree after a reparent: in the group again, so in the list again (#2355)
        if (IsInGroup(Group) && !InTree.Contains(this)) InTree.Add(this);
    }

    public override void _ExitTree()
    {
        // leaving the game on the bike ends the ride too (#902)
        if (_ride is Bicycle && FtpRider) Trainer.FtpWatch.RideEnded();
        Terrain?.RemoveAnchor(this);
        Interiors.InteriorNode.BeamBodies.Remove(this);
        FreeCoasterFigure();
        InTree.Remove(this);
        Explosion.Blast -= OnBlast;
        if (!NetProxy && !Puppet && !Net.NetLink.Dropped(this) && !IsMultiplayerAuthority())
            GD.Print($"[net] player {Name} left view");
    }

    /// <summary>
    /// What the camera pull-in rays test: everything the body collides with except tree trunks.
    /// A chase camera in a forest shoved into the rider's head by a trunk it can see past is
    /// worse than a trunk briefly between lens and rider — the tree shader dissolves that anyway.
    /// </summary>
    /// <summary>Probes: the third-person arm's last frame (how far it may reach, how far it is out, where it crosses a doorway).</summary>
    internal (float Want, float Blend, float Through) DebugArm { get; private set; }

    private uint CameraMask => (CollisionMask & ~World.TreeColliders.Layer) | Interiors.DoorLeaf.CameraOnlyLayer;

    /// <summary>
    /// The synchronizers: the owner's state stream, the server's two relays of it and the spawn
    /// decision. Split out of <see cref="_Ready"/> so a movie puppet (#638) can go without.
    /// </summary>
    private void SetUpNet()
    {
        // authority pushes its transform to everyone else (server relays)
        var replication = new SceneReplicationConfig();
        // ECEF: Z last of the three, its setter reads the position whole; the body first (#1852)
        replication.AddProperty(".:NetBody");
        replication.AddProperty(".:NetX");
        replication.AddProperty(".:NetY");
        replication.AddProperty(".:NetZ");
        replication.AddProperty(".:NetVel");
        replication.AddProperty(".:NetYaw");
        // What you are riding travels with where you are. Without it a remote client sees a
        // figure sprinting down a descent at 60 km/h in a running pose.
        replication.AddProperty(".:RideKindId");
        replication.AddProperty(".:CarSetupId");
        replication.AddProperty(".:TuningBits");
        replication.AddProperty(".:DoorsOpen");
        replication.AddProperty(".:TrailerCode");
        // a passenger's host and seat (#158): drawn and moved from the host's copy on every peer
        replication.AddProperty(".:RidingWith");
        replication.AddProperty(".:SeatIndex");
        // a ski lift's rider (#915): placed on its carrier from the clock on every peer
        replication.AddProperty(".:LiftLine");
        replication.AddProperty(".:LiftCarrier");
        // a coaster's rider (#2585): in its seat from the clock on every peer
        replication.AddProperty(".:CoasterSeat");
        // a train's legs (#71): resolved on every peer to put its cars on the same track
        replication.AddProperty(".:TrackLegs");
        replication.AddProperty(".:HeldItemId");
        replication.AddProperty(".:ItemAction");
        foreach (var prop in PoseProperties) replication.AddProperty(prop);
        replication.AddProperty(".:HeadwearId");
        replication.AddProperty(".:OutfitBits");
        replication.AddProperty(".:AppearanceBits");
        replication.AddProperty(".:FursuitCode");
        replication.AddProperty(".:Soaked");
        replication.AddProperty(".:DeviceKind");
        replication.AddProperty(".:DanceId");
        replication.AddProperty(".:FightPose");
        replication.AddProperty(".:AuraPose");
        replication.AddProperty(".:SchwingPose");
        replication.AddProperty(".:HeldRadio");
        replication.AddProperty(".:BackItemId");
        replication.AddProperty(".:Down");
        replication.AddProperty(".:CarRadio");
        replication.AddProperty(".:CarCd");
        replication.AddProperty(".:RadioVolume");
        replication.AddProperty(".:RadioMix");
        replication.AddProperty(".:PhoneState");
        replication.AddProperty(".:HeldFace");   // #2168: the face picked on the wheel
        if (Npc)
        {
            // spawn-only: a peer spawning this NPC after a handoff must learn who simulates it now
            replication.AddProperty(".:SimPeer");
            replication.PropertySetReplicationMode(".:SimPeer", SceneReplicationConfig.ReplicationMode.Never);
        }
        // walking about in a vehicle (#162): its key and section on change, the spot in its frame every send
        replication.AddProperty(".:DeckOn");
        replication.AddProperty(".:DeckSection");
        replication.AddProperty(".:DeckPos");
        replication.AddProperty(".:DeckYaw");
        replication.AddProperty(".:NetTime");   // last: its setter consumes the whole state
        // integers change a few times a minute: sent reliably when they change, not 30 times a second
        foreach (var prop in OnChangeProperties)
            replication.PropertySetReplicationMode(prop, SceneReplicationConfig.ReplicationMode.OnChange);
        var sync = new MultiplayerSynchronizer
        {
            // deterministic name: replication matches nodes by path across peers, and
            // auto-generated names (@MultiplayerSynchronizer@N) differ per process
            Name = "Sync",
            RootPath = new NodePath(".."),
            ReplicationConfig = replication,
            // 30 Hz is plenty once the receiver interpolates; the frame rate was the old rate,
            // which is 144 packets a second per viewer from a fast machine
            ReplicationInterval = 1f / 30f,
            // a fixed filter (the server only): Godot evaluates it on join, SetSimulator on handoff
            VisibilityUpdateMode = MultiplayerSynchronizer.VisibilityUpdateModeEnum.None,
        };
        _sync = sync;
        // the synchronizer's own authority decides who sends; children added after the
        // parent's SetMultiplayerAuthority default to server authority
        sync.SetMultiplayerAuthority(GetMultiplayerAuthority());
        _interest = GetNodeOrNull<Net.InterestService>("../../" + Net.InterestService.NodeName);
        long netId = NetId(Name) ?? 0;

        // The owner sends its state ONCE, to the server. It used to send one copy per viewer for
        // the server to relay — N·(N−1) packets into the server's socket, which overflowed at a
        // 32-car race start (thousands of UDP drops a second). The server rebroadcasts below.
        // Added on every copy: it is only consulted while this peer is the authority, which a
        // race NPC can become later (#50).
        sync.AddVisibilityFilter(Callable.From((long peer) => peer == 1));
        // a race NPC's spawn state may name another simulator than the spawn data: it is applied
        // here (SimPeer), so everything below sees the current authority
        AddChild(sync);
        NetProxy = !IsMultiplayerAuthority() && Net.NetworkManager.DedicatedServer;

        // The server's two rebroadcasts of that state (Net/InterestService decides who gets
        // which): viewers within 300 m or in the same race at 30 Hz, viewers further away who can
        // still see this player at 6 Hz — at that distance nobody can tell once interpolated.
        // Server-owned, so the server alone decides who is sent what, and the spawn and the
        // stream can never disagree about whether a peer has this node.
        _relayNear = MakeRelay("RelayNear", replication, spawn: true, 1f / 30f);
        _relayFar = MakeRelay("RelayFar", replication, spawn: false, 1f / 6f);
        // on the dedicated server for every body it relays: a player's proxy, and a bot it runs itself
        // (#837: authority 1, no proxy; without the filters it would spawn and stream to every peer)
        if (Net.NetworkManager.DedicatedServer && netId != 0)
        {
            // peer 0 = "everyone?": must be no, or Godot broadcasts; the owner has its own copy —
            // for a race NPC its CURRENT simulator, which the server can change (#50)
            _relayNear.AddVisibilityFilter(Callable.From((long peer) =>
                peer != 0 && peer != GetMultiplayerAuthority() && _interest?.RelaysNear(peer, netId) == true));
            _relayFar.AddVisibilityFilter(Callable.From((long peer) =>
                peer != 0 && peer != GetMultiplayerAuthority() && _interest?.RelaysFar(peer, netId) == true));
        }
        AddChild(_relayNear);
        AddChild(_relayFar);

        // Whether this player EXISTS on a peer is the spawner's call, and Godot only consults
        // synchronizers the server has authority over for that (SceneReplicationInterface::
        // _update_spawn_visibility skips the rest) — "Sync" above is the owner's. So a second,
        // empty one, owned by the server, carries the vision decision: out of sight, the node is
        // despawned on that peer, and spawned back with the owner's current state on return.
        _vis = new MultiplayerSynchronizer
        {
            Name = "Vis",
            RootPath = new NodePath(".."),
            ReplicationConfig = new SceneReplicationConfig(),
            // it carries no data: without this Godot would still ask its filter every frame
            // for every peer, 30 000 managed calls a second at 32 players
            ReplicationInterval = 3600f,
            DeltaInterval = 3600f,
            // refreshed per viewer when its set changes (RefreshNetVisibility), not every frame
            VisibilityUpdateMode = MultiplayerSynchronizer.VisibilityUpdateModeEnum.None,
        };
        _vis.SetMultiplayerAuthority(1);
        if (Net.NetworkManager.DedicatedServer && netId != 0)
            // peer 0 is Godot asking "visible to everyone?": the answer must be no, or it
            // broadcasts and never asks per peer. A race NPC always exists on its simulator.
            _vis.AddVisibilityFilter(Callable.From((long peer) => peer != 0
                && (peer == GetMultiplayerAuthority() || _interest?.ServerSees(peer, netId) != false)));
        AddChild(_vis);
        _netUp = true;
    }

    public override void _Ready()
    {
        CollisionMask |= World.TreeColliders.Layer;   // trunks are solid (layer 2)
        // and the decks of walkable vehicles (#162), which only exist on a walking player's own peer
        CollisionMask |= DeckLayer;
        _walkMask = CollisionMask;
        // the world's ground: the flat tiles, or the leaves under --frame earth (#1513: the flat streamer is out of the tree)
        Terrain ??= GetNodeOrNull<ChunkManager>("/root/Main/World/Terrain")?.Ground
            ?? GetNodeOrNull<UnitSport.Terrain.Earth.EarthWorld>("/root/Main/World/Earth")?.Ground;
        if (Origin is { } start)
        {
            NetGlobal = start.ToGlobal(Position);
            NetYaw = start.Frame.TrueYaw(Position, Rotation.Y);
        }
        else NetYaw = Rotation.Y;
        // a movie puppet (#638) is drawn here only: nothing to send, nothing to relay, no spawn to decide
        if (!Puppet) SetUpNet();

        AddToGroup(Group);
        if (!InTree.Contains(this)) InTree.Add(this);
        // drawn on both sides of a doorway it is stepping through
        AddToGroup(Interiors.DoorwayGhosts.Group);

        // kept in a field: sliding shrinks it, so the player fits under things a standing
        // body does not, and standing back up has to be tested against the world first
        _capsule = new CapsuleShape3D { Radius = BodyRadius, Height = StandHeight };
        _body = new CollisionShape3D
        {
            Shape = _capsule,
            Position = new Vector3(0, StandHeight * 0.5f, 0),
        };
        AddChild(_body);

        // alpine slopes are steep; without this you slide off anything interesting. The facets
        // pass, the ground's own slope decides (TooSteep). Floor snapping keeps contact when
        // walking downhill instead of hopping.
        FloorMaxAngle = Mathf.DegToRad(FacetFloorDeg);
        FloorSnapLength = 0.5f;
        FloorBlockOnWall = true;
        SlideOnCeiling = true;

        if (IsMultiplayerAuthority() && Npc)
        {
            // no camera to anchor the streamer: the body asks for its own ground and trunks
            Terrain?.AddAnchor(this, collision: true);
            SetProcessUnhandledInput(false);
            // no camera to put behind it: it faces where it goes, or where it looks (SquareToView)
            _thirdPerson = true;
            // spawned here after a handoff (#50): the spawn state put the mount in RideKindId, not under the body
            if (RideKindId != (int)RideKind.OnFoot && _ride == null) ApplyRide((RideKind)RideKindId, WorldVelocity, TuningBits, CarSetupId);
        }
        else if (IsMultiplayerAuthority())
        {
            _camera = new Camera3D
            {
                // named explicitly: auto names differ per process, which this project has
                // already been bitten by on the networking side
                Name = "Camera",
                Position = new Vector3(0, EyeHeight, 0),
                Near = 0.08f,
                Far = Core.GameSettings.Current.CameraFar,
                Fov = BaseFov,
                // the eye never sees its own body (#833): first person puts it on that layer
                CullMask = 0xFFFFFu & ~Avatar.OwnBody.Layer,
            };
            AddChild(_camera);
            _camera.Current = true;
            _viewYaw = Rotation.Y;
            Explosion.Blast += OnBlast;

            // sound, shake, speed lines, particles and the HUD - the local player only
            AddChild(new PlayerFeel(this));
        }
        else
        {
            // Remote player: a figure rather than a capsule, so you can tell which way someone
            // is facing. The transform still comes from the synchronizer; this is only what it
            // moves. Colour is derived from the peer id, which is unique and already agreed by
            // every client, so two players never end up in the same jersey.
            SetPhysicsProcess(false);
            SetProcessUnhandledInput(false);
        }

        if (NetProxy)
        {
            // the server relays and reads positions; it never draws or animates anyone
            _body.Disabled = true;
            SetProcess(false);
            SetPhysicsProcess(false);
            return;
        }

        if (!IsMultiplayerAuthority() && !Puppet)
            GD.Print($"[net] player {Name} came into view at {GlobalPosition.Round()} ({Global})");
        // someone else walking past is heard, from their feet (#375)
        if (!IsMultiplayerAuthority() && DisplayServer.GetName() != "headless") AddChild(new Audio.BodySteps(this));

        RefreshVisual();

        // every copy draws what is in the hand; only the local one also has a viewmodel. The
        // dedicated server draws nothing, even for a bot it runs (#837)
        if (!Net.NetworkManager.DedicatedServer) AddChild(new Items.HeldItemVisual(this) { Name = "HeldItem" });
        // a bot is marked over its head on every client (#837)
        if (Bot && !Net.NetworkManager.DedicatedServer) AddChild(new Bots.BotTag(this));
        // everyone else in sight carries their name, and VR / MOBILE, over their head (#1136)
        else if (!Npc && !Puppet && !IsMultiplayerAuthority() && !Net.NetworkManager.DedicatedServer) AddChild(new NameTag(this));

        if (IsMultiplayerAuthority() && !Npc && _interest != null)
            Callable.From(() => _interest.ReportView(Core.GameSettings.Current.CameraFar, BaseFov)).CallDeferred();
    }


    /// <summary>
    /// Rebuilds the body mesh when the ride changes, or the view does.
    ///
    /// <para>
    /// The local player has no visual on foot in first person — that view is from inside their
    /// own head — but has one in third person, and always has one mounted, where there would
    /// otherwise be a bicycle-shaped hole where the rider is.
    /// </para>
    /// </summary>
    private void RefreshVisual(bool force = false)
    {
        var kind = (RideKind)RideKindId;
        // a car is redrawn when its preset or garage parts change too (the garage's live preview, a remote tune)
        if (!force && _visual != null && kind == _visualKind && TuningBits == _visualTuning && CarSetupId == _visualSetup && TrailerCode == _visualTrailer
            && OutfitBits == _visualOutfit && AppearanceBits == _visualAppearance && FursuitKey == _visualFursuit) return;

        _visual?.QueueFree();
        _visual = null;
        _walker = null;
        HandLocal = null;
        _visualKind = kind;
        _visualSetup = CarSetupId;
        _visualTuning = TuningBits;
        _visualOutfit = OutfitBits;
        _visualAppearance = AppearanceBits;
        _visualFursuit = FursuitKey;
        if (!IsMultiplayerAuthority()) FitRemoteBody(kind);
        // the sections behind a truck's cab: their own bodies, whatever else is drawn
        FitSections(kind);
        // on foot the vehicle's hull goes, drawn or not: first person draws nothing and returns
        // below, and a bus's 12 m hull stayed on the walker, who was lifted onto its roof (#209)
        if (kind == RideKind.OnFoot) FitHull(null);

        // an NPC keeps its colours whoever simulates it: they come from the client that asked for it
        int rider = RiderIndex();
        // the figure a player chose, found by every ride drawn from this index (#394); an NPC's only
        // when it was given one (#880: an alien bot): unset, it keeps what a trailer actor registered
        if (!Npc || AppearanceBits != 0) Avatar.Appearance.Register(rider, AppearanceBits);
        // the suit likewise (#2178): rides draw their rider from HumanPalette.ForRider; an NPC without one keeps what a trailer actor registered
        if (!Npc || FursuitKey.Length != 0) Avatar.FursuitRegistry.Register(rider, FursuitKey);

        if (kind == RideKind.OnFoot)
        {
            // first person builds it too (#833): the eye does not see it, but its shadow and the
            // mirrors do, and in VR the monitor's third-person view (#186)
            _walkPalette = FigurePalette(rider);
            _poseOutfit = OutfitBits;
            _face.Reset();   // a new node: its face uniforms start over
            // its look's skinned mesh, built once and posed by its bones (#1202)
            _walker = new Avatar.SkinnedFigure { Name = "Body", MaterialOverride = Avatar.HumanMeshBuilder.FigureMaterial() };
            _walker.Show(new Avatar.FigureLook(_walkPalette, Hat: Hat));
            Avatar.HumanMeshBuilder.PoseStride(_walker, 0f, 0f);
            if (IsMultiplayerAuthority() && !Npc && !_thirdPerson) _walker.Layers = Avatar.OwnBody.Layer;
            _visual = _walker;
        }
        else
        {
            _walker = null;
            var drawn = _ride ?? CarSetups.Ride(kind, CarSetupId, TuningBits);
            // a board's stance and switch (#922) come in the bits
            if (drawn is Snowboard board) board.Bits = TuningBits;
            _visual = drawn?.BuildVisual(rider, new Avatar.Outfit(OutfitBits));
        }

        if (_visual != null)
        {
            _visual.Name = "Body";
            AddChild(_visual);
            // a machine is far bigger than the capsule it moves with; shots hit what is drawn
            if (kind != RideKind.OnFoot) Hurtbox.Fit(_visual);
            FitHull(kind == RideKind.OnFoot ? null : _ride ?? Rideable.Create(kind));
            // a craft's mesh is not authored level (the wingsuit is an upright figure); pose it
            // level for a remote copy, which only receives position and yaw
            if (_ride == null && Rideable.Create(kind) is Flyer remoteFlyer)
                remoteFlyer.Pose(_visual, 0f, default);
        }
    }

    /// <summary>
    /// Someone else's car must block like a car, not like the 0.3 m pedestrian capsule their node
    /// started as: the owner resizes its own body in ApplyRide, which never runs on this copy.
    /// </summary>
    private void FitRemoteBody(RideKind kind)
    {
        if (_capsule == null) return;
        var ride = kind == RideKind.OnFoot ? null : Rideable.Create(kind);
        _capsule.Radius = ride?.BodyRadius ?? BodyRadius;
        SetBodyHeight(ride?.BodyHeight ?? StandHeight);
    }

    /// <summary>Bottom of a hull, above the ground: bumps of the 1 m lattice must not catch it.</summary>
    private const float HullLift = 0.45f;

    /// <summary>Where the hull splits into body and cabin (or frame and rider), as a share of the height.</summary>
    private const float HullCut = 0.55f;

    private readonly CollisionShape3D?[] _hull = new CollisionShape3D?[2];
    private readonly Vector3[] _hullCentre = new Vector3[2];
    private bool _hullLeans;

    /// <summary>
    /// A car or a motorbike collides as what is DRAWN, never as the capsule that carries it: the
    /// user's rule is that nothing ever goes into another model. The capsule (radius 0.85 for a car)
    /// rides the ground — it glides over the terrain lattice where a box would snag — but two
    /// capsules only meet 1.7 m apart, and 4.2 m cars sank a third into each other.
    ///
    /// The hull is two boxes measured from the actual mesh of this very model (<see
    /// cref="Avatar.MeshBounds.Split"/>): the body below the belt line and the cabin above it — or a
    /// motorbike's frame and its rider — from <see cref="HullLift"/> up. Every model gets its own
    /// size (an AE86 is not an NSX), and <see cref="AlignHull"/> moves the boxes with the body's
    /// pose every frame. Built on the owner (its own physics, trees, walls) and on every remote copy
    /// so others hit what they see.
    /// </summary>
    private void FitHull(Rideable? ride)
    {
        // a craft flies as its capsule, except an airliner, which is too big not to collide as drawn (#414)
        bool wants = ride is { IsVehicle: true } && (ride is not Flyer || ride.HullBoxes != null) && _visual != null;
        if (!wants)
        {
            // out of the body now, not at the end of the frame: the next physics step is a walker's
            for (int i = 0; i < 2; i++) { if (_hull[i] is { } h) { RemoveChild(h); h.QueueFree(); } _hull[i] = null; }
            return;
        }
        // measured at rest: the pose is applied per frame, so the visual's own transform is undone
        var pose = _visual!.Transform;
        _visual.Transform = Transform3D.Identity;
        var (lower, upper) = ride!.HullBoxes ?? Avatar.MeshBounds.Split(_visual, HullCut);
        _visual.Transform = pose;
        _hullLeans = ride is not (Car or Truck);   // lean-steered: yaw and pitch only (see AlignHull)
        var parts = new[] { ride.Solid(lower, 0), ride.Solid(upper, 0) };
        for (int i = 0; i < 2; i++)
        {
            var box = parts[i];
            float bottom = Mathf.Max(box.Position.Y, ride!.HullLift);
            float top = box.End.Y;
            if (top - bottom < 0.1f || box.Size.X < 0.05f) { _hull[i]?.QueueFree(); _hull[i] = null; continue; }
            _hull[i] ??= new CollisionShape3D { Name = i == 0 ? "HullLow" : "HullHigh" };
            _hull[i]!.Shape = new BoxShape3D { Size = new Vector3(box.Size.X, top - bottom, box.Size.Z) };
            _hullCentre[i] = new Vector3(box.GetCenter().X, (top + bottom) / 2f, box.GetCenter().Z);
            if (_hull[i]!.GetParent() == null) AddChild(_hull[i]);
        }
        AlignHull();
    }

    /// <summary>
    /// Moves the hull with the body's pose (drift yaw, pitch over a crest, a flip). A leaning
    /// two-wheeler keeps its hull upright: rolled 50° into a bend, a box starting at 0.45 m would
    /// put its inside corner on the road and snag every corner.
    /// </summary>
    private void AlignHull()
    {
        if (_hull[0] == null && _hull[1] == null) return;
        var pose = BodyPose;
        if (_hullLeans)
        {
            var fwd = pose.Basis.Z;
            float yaw = Mathf.Atan2(fwd.X, fwd.Z);
            float pitch = -Mathf.Asin(Mathf.Clamp(fwd.Y, -1f, 1f));
            pose = new Transform3D(Basis.FromEuler(new Vector3(pitch, yaw, 0)), pose.Origin);
        }
        for (int i = 0; i < 2; i++)
            if (_hull[i] != null) _hull[i]!.Transform = pose * new Transform3D(Basis.Identity, _hullCentre[i]);
    }

    /// <summary>
    /// Remote players get no physics, so the replicated ride kind has to be polled. It changes
    /// perhaps twice a minute; comparing an int per frame is cheaper than an RPC to announce it.
    /// </summary>
    public override void _Process(double delta)
    {
        using var profile = Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Process, Bot);
        using var water = World.WaterField.In(RegionTerrain);
        ProcessStep(delta);
        // the local body's view: one non-finite value would latch and draw nothing ever after (#1811)
        if (_camera != null) KeepFinite();
    }

    private void ProcessStep(double delta)
    {
        if (Net.NetLink.Dropped(this)) return;   // freed with the link a frame later
        using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Wade, Bot))
            TickWade((float)delta);   // wading's spray and strides, every peer (#380, FootPlayer.Wade.cs)
        _punch *= Mathf.Exp(-12f * (float)delta);
        _jolt *= Mathf.Exp(-9f * (float)delta);
        if (IsMultiplayerAuthority())
        {
            if (Origin is { } origin) NetGlobal = origin.ToGlobal(Position);
            // the cockpits' altimeters (#421) read the height over the sea of this world's y = 0
            if (!Npc) Avatar.AircraftCockpit.WorldAltitude = Origin is { } sea ? (float)sea.ToGlobal(Vector3.Zero).Alt : 0f;
            if (!Npc) DeviceKind = XR.XrSession.Active ? DeviceVr : Core.Platform.IsMobile ? DeviceMobile : DeviceDesktop;
            // in the local east-up-south and from true north (#1503): every receiver turns them into its own frame
            if (Origin is { } published)
            {
                var enu = _enuNear.At(published.Frame, Position);
                NetVel = enu.ToEnu(Velocity);
                NetYaw = enu.TrueYaw(Rotation.Y);
            }
            else { NetVel = Velocity; NetYaw = Rotation.Y; }
            // stamped when the body was there: its last physics step, which is up to a tick before this frame (the rest
            // of the tick is the interpolation fraction). The frame's own clock put up to 128 m of jitter on an orbit's
            // states at 7.7 km/s (#1869), 0.7 m on a car at 150 km/h
            NetTime = Time.GetTicksUsec() / 1e6
                - Engine.GetPhysicsInterpolationFraction() / Engine.PhysicsTicksPerSecond / Math.Max(Engine.TimeScale, 1e-3);
            float dt = (float)delta;
            PlaceOnLiftNow();
            UpdateLiftSeat();
            UpdateCoasterSeat();
            if (_flightLeg != 0 && PhoneFlightLeg == 0) EndPhoneFlight();   // before the views below that never reach the phone's camera (#2400)
            // an NPC or a bot reads no keys (#837): a server has no look actions at all
            if (!Npc) ApplyStickLook(dt);
            TickHeldFace();   // #2168: a picked face's time, mounted or not
            HideBotElsewhere();   // mounted or not: a bot hidden on foot must show again at a wheel
            // walkable vehicles nearby: their decks where they are drawn, and this player with one it stands on
            using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Deck2, Bot)) CarryOnDeck(dt);
            if (RidingWith != 0)
            {
                // a passenger (#158): in its seat on the host's vehicle, looking out of it
                UpdateSeated();
                UpdateSeatCamera(dt);
                return;
            }
            if (_ride != null)
            {
                if (_visual != null)
                {
                    if (_ride is Flyer f) f.AnimateFlight(_visual, _flight, dt);
                    else _ride.Animate(_visual, _motion, dt);
                    BodyPose = _visual.Transform;
                    AlignHull();
                    Anim = _ride.WritePose(_visual, _motion, _flight);
                    if (_ride is Truck heavy) PublishTrain(heavy);
                }
                UpdateSeated();   // sat in it driverless, not at the wheel
                return;
            }

            // thrown from a crash (#214): limp, and the crash camera on the body
            if (TickRagdoll(dt))
            {
                UpdateCrashCamera(dt);
                return;
            }

            // published whatever the view: first person draws no body, but everyone else does
            using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Publish, Bot)) PublishFootPose(dt);
            if (InCrevasse) PublishCrevassePose();   // #1372: down a hidden crevasse
            StepThrowView(dt);
            // in a coaster's seat (#2585): the view from it
            if (CoasterView(dt)) return;
            // a fist fight (#495): its own side-on view
            if (FightView(dt)) return;
            // an aura battle (#907): the phone-filmed view over the waiting battler's shoulder
            if (AuraView(dt)) return;
            // Schwingen (#1269): side-on over the grip
            if (SchwingView(dt)) return;

            // Render rate, not physics rate: the look has to answer the mouse the frame it
            // moves, the way rotating the body directly always did.
            if (!_thirdPerson)
            {
                Rotation = new Vector3(0, _viewYaw, 0);
                // at a range's lane (#2407) no physics step places the eye: the body lies or stands still
                if (AtRange && _camera != null && !XR.XrSession.Active)
                    _camera.Transform = new Transform3D(new Basis(Vector3.Right, _pitch + _punch), new Vector3(0, EyeLevel, 0));
                // the body the eye does not see: its shadow, the mirrors and the VR monitor do (#186, #833)
                ApplyFootPose();
                SeeBodyFromEye(true);
            }
            else if (ScopeView && _camera != null)
            {
                // looking through something held to the eye: first person for as long as it lasts
                Rotation = new Vector3(0, _viewYaw, 0);
                _camera.Transform = new Transform3D(new Basis(Vector3.Right, _pitch + _punch),
                    new Vector3(0, EyeLevel + _landingDip, 0));
                ApplyFootPose();
                SeeBodyFromEye(true);
                _pivotY = float.NaN;
            }
            else
            {
                // borrowed from first person for a throw: the body only shows once the lens is out of the head
                using var pose = Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Pose, Bot);
                ApplyFootPose();
                SeeBodyFromEye(_borrowedThird && _throwBlend <= 0.3f);
                UpdateThirdPersonCamera(dt);
            }
            BlendOutCrashCamera(dt);
            PhoneCamera(dt);
            return;
        }

        // someone in another building (or out while we are in) is not here: hidden, and their
        // last replicated position must not stand in a doorway as an invisible wall
        // (a bot's own space, not that of the server that moves it: with the doors shut, every bot in the local player's building vanished, #2342)
        bool here = !Stowed && !OffStage && InLocalSpace();
        if (Visible != here)
        {
            Visible = here;
            _body.Disabled = !here;
        }
        if (!here) return;
        // A sender publishes 30 times a second, standing still or not: silent this long, it has
        // crashed or frozen, and ENet takes up to 30 s to say so. Its body, frozen mid-road, must
        // not be a wall the whole field piles into (#50: every car stopped on a crashed leader).
        bool silent = Core.RealClock.Now - LastNetState > SilentSeconds;
        // a passenger has no body of its own: it is in the vehicle; one walking about in it must not
        // be a wall the vehicle runs into on its driver's peer
        bool off = silent || RidingWith != 0 || DeckOn != "" || Puppet;
        if (_body.Disabled != off) _body.Disabled = off;

        // off a deck, the spot it last stood on one is forgotten: the next is taken as it comes
        if (DeckOn == "") (_deckShownValid, _deckHeld, _deckPosOff) = (false, 0f, DeckPos);
        if (RidingWith != 0 && Host is { } host)
        {
            // where its host's copy is, exactly: not its own interpolated stream, which would shake in the seat
            Position = host.Position;
            Rotation = host.Rotation;
        }
        else if (DeckOn != "" && PlaceOnDeck((float)delta)) { }
        else if (_interp.HasData)
        {
            // a race NPC whose simulator went silent rolls on, easing off, until the server hands it over: the
            // server waits RaceNpcs.StaleSeconds (1.2 s) and reviews every 0.25 s, so 1.6 s covers it with the
            // new simulator's first states on the way (#159: it stood still ~3 s before). Carried straight on,
            // the new simulator takes it over where it is drawn, a metre or two off the line in a bend. Not a bot (#2342): an
            // Npc too, but the server runs it and never hands it over, and its silence is a loaded server's stall. Carried
            // 1.6 s, a walker went 3 m on through a facade or a doorway's side and was pulled back when its states came
            // again, up to a metre a frame: the bots that "teleported in and out" at a door.
            _interp.MaxAhead = Npc && !Bot ? 1.6f : Net.RemoteInterpolator.MaxExtrapolation;
            DrawnAt = Time.GetTicksUsec() / 1e6;
            var (p, trueYaw) = _interp.Sample(DrawnAt, (float)delta);
            // the interpolator's heading is from true north: this frame's at the drawn place (the frame's turn there kept
            // while it moves less than 100 m: a few microseconds of geodesy otherwise, per remote per frame)
            float yaw = Origin is { } framed ? _drawEnu.At(framed.Frame, Position).Yaw(trueYaw) : trueYaw;
            if (Origin is { } origin)
            {
                var at = origin.ToWorld(p);
                // a boat rides this peer's own copy of the waves, at the owner's height over them (#302), in this
                // peer's world frame (only while it still is that boat: _remoteRide outlives the ride, and a
                // swimmer's Anim is its stroke)
                if (_remoteRide is Boat afloat && afloat.Kind == (RideKind)RideKindId) at.Y = afloat.RemoteY(at, yaw, Anim.Z);
                Position = at;
            }
            Rotation = new Vector3(0, yaw, 0);
        }
        PlaceRemoteOnLift();
        PlaceRemoteOnCoaster();
        RefreshVisual();
        AnimateRemote((float)delta);
        UpdateSeated();
        UpdateLiftSeat();
        UpdateCoasterSeat();
        StepPhone((float)delta);
    }

    /// <summary>
    /// The owner's body is held still, its node not processed (a story cutscene, #2622): each frame, what the others are sent. Fresh
    /// states of a body that stands, where the last one before would have it run on the spot, and silence make it no longer solid.
    /// </summary>
    public void PublishStill()
    {
        NetVel = Vector3.Zero;
        // the stride, the strokes and the climb take their pace from Anim.X; elsewhere it is something else (a seat's drop, an engine)
        if (_ride == null && PoseKind is PoseStride or PoseSwim or PoseWallClimb) Anim = Anim with { X = 0f };
        NetTime = Time.GetTicksUsec() / 1e6;
    }

    /// <summary>
    /// Draws a remote player from the pose its owner published, never from anything this peer
    /// guesses. The gait phase is taken fresh whenever a new one arrives and only integrated in
    /// between (updates come at the network's rate, not every frame), so the feet land when the
    /// owner's do instead of on a phase this peer made up.
    /// </summary>
    private void AnimateRemote(float dt)
    {
        if (dt <= 0) return;
        var kind = (RideKind)RideKindId;
        // thrown from a crash (#214): this peer's own ragdoll, started and stopped by the owner's pose
        bool limp = TickRagdoll(dt);
        if (kind == RideKind.OnFoot)
        {
            if (limp) { SetRemoteEngine(null); return; }
            if (Anim.Y != _seenPhase) _stridePhase = _seenPhase = Anim.Y;
            // a puppet is given its phase every frame; paused, its feet must stay where they are
            else if (PoseKind == PoseStride && !Puppet) _stridePhase = Avatar.HumanMeshBuilder.AdvancePhase(_stridePhase, Anim.X, dt);
            ApplyFootPose();
            SetRemoteEngine(null);
            return;
        }
        if (_visual == null) return;
        if (_remoteRide?.Kind != kind) _remoteRide = Rideable.Create(kind);
        _visual.Transform = BodyPose;
        AlignHull();
        _remoteRide?.AnimateRemote(_visual, Anim, dt);
        AnimateRemoteSections(dt);
        AnimateRemoteTrain();   // #71: the cars on the legs the owner runs on
        if (_visual is Avatar.CarRig rig)
        {
            rig.DoorsOpen = DoorsOpen;
            rig.DriverShown = SeatIndex == 0;
            // where the driver sits, in case the next update throws them through the windscreen
            _seenSeat = rig.DriverSeat;
            _seenSeatFrame = GlobalTransform * _visual.Transform * rig.DriverFrame;
            _seenSeatAt = GameClock.Now;
        }
        else if (_visual is Avatar.HeavyRig heavyRig)
        {
            heavyRig.DriverShown = SeatIndex == 0;
            if (heavyRig.Driver is var (seat, frame))
                (_seenSeat, _seenSeatFrame, _seenSeatAt) = (seat, GlobalTransform * _visual.Transform * frame, GameClock.Now);
        }
        else if (_visual is Avatar.BoatRig boatRig) boatRig.DriverShown = SeatIndex == 0;
        else if (_visual is Avatar.SteamerRig steamerRig) steamerRig.DriverShown = SeatIndex == 0;
        else if (_visual is Avatar.AirlinerRig { Cockpit: { } deck })
        {
            deck.PilotShown = SeatIndex == 0;
            deck.Velocity = WorldVelocity;
            if (deck.PaletteKey != (OutfitBits ^ FursuitKey.GetHashCode(), RiderIndex())) { deck.PaletteKey = (OutfitBits ^ FursuitKey.GetHashCode(), RiderIndex()); deck.Palette = FigurePalette(RiderIndex()); }
        }
        SetRemoteEngine(_remoteRide);
    }

    /// <summary>
    /// Another player's helicopter or plane is heard where it is, from the spool and throttle it
    /// publishes — the same sound a parked one makes (<c>VehicleBody</c>), driven like the pilot's own.
    /// </summary>
    private void SetRemoteEngine(Rideable? ride)
    {
        // a boat's engine (#302): its own voice, from the rpm and thrust it publishes
        if (ride is Boat boat && DisplayServer.GetName() != "headless")
        {
            if (_remoteEngine?.Profile != boat.Sound)
            {
                _remoteEngine?.QueueFree();
                _remoteEngine = new Audio.EngineSynth(boat.Sound, spatial: true, seed: GetMultiplayerAuthority()) { Name = "RemoteEngine" };
                AddChild(_remoteEngine);
            }
            // the steamer's shaft is signed, and a stopped steam engine is silent (#303)
            if (boat is Steamer) _remoteEngine.Set(Mathf.Abs(Anim.X), Mathf.Abs(Anim.X), Anim.Y, Mathf.Abs(Anim.X) > 0.02f ? 0.25f + 0.3f * Mathf.Abs(Anim.X) : 0f);
            else _remoteEngine.Set(Anim.X, Anim.Y, Anim.Y, 0.15f + 0.25f * Anim.X);
            return;
        }
        var craft = ride as Flyer;
        // the shuttle (#1492): its rockets, drive and plasma, from what its pose carries
        bool shuttle = craft is Airliner { Spec.Rocket: true } && DisplayServer.GetName() != "headless";
        RemoteShuttleAudio(shuttle ? Airliner.ShuttleLook(Airliner.LookOf(Anim)) : null);
        bool wanted = craft is { HasEngine: true } && !shuttle && DisplayServer.GetName() != "headless";
        if (!wanted)
        {
            _remoteEngine?.QueueFree();
            _remoteEngine = null;
            return;
        }
        bool heli = craft is Helicopter;
        bool jet = craft is Airliner;
        var profile = heli ? Audio.EngineProfile.Turboshaft : craft is Airliner airliner ? airliner.Sound : Audio.EngineProfile.PistonAero;
        if (_remoteEngine?.Profile != profile)
        {
            _remoteEngine?.QueueFree();
            _remoteEngine = new Audio.EngineSynth(profile, spatial: true, seed: GetMultiplayerAuthority()) { Name = "RemoteEngine" };
            AddChild(_remoteEngine);
        }
        float spool = Anim.X, control = Anim.Y;
        if (heli) _remoteEngine.Set(spool, spool, 0.35f, 0.3f + 0.6f * spool);
        else if (jet) _remoteEngine.Set(spool, control, Mathf.Clamp((spool - 0.3f) / 0.7f, 0f, 1f), spool > 0.02f ? 0.5f + 0.5f * spool : 0f);
        else _remoteEngine.Set(Mathf.Clamp((spool - 0.15f) / 0.85f, 0f, 1f), control, control,
            spool > 0.02f ? 0.35f + 0.45f * spool : 0f);
    }

    /// <summary>
    /// Records where the figure's right hand is, from the same rig the mesh was just built from,
    /// so a held item swings with the arm instead of floating beside it.
    /// </summary>
    private void PlaceHand(Avatar.HumanMeshBuilder.GaitMounts mounts)
    {
        // seated on a stand (#885): the hands rest in the lap, holding nothing
        if (_walker == null || PoseKind == PoseSit) { HandLocal = null; return; }
        // mounts are already turned to face -Z, where the figure's right is +X
        var hand = SwordDrawn ? mounts.HandR : mounts.HandL.X > mounts.HandR.X ? mounts.HandL : mounts.HandR;   // a sword is in the right hand even when the off hand crosses to the handle
        HandLocal = _walker.Transform * new Transform3D(mounts.HandBasis, hand);
        // a sword's grip (#1371): from the right hand's own frame, where its skinned bone and its fist are
        GripLocal = SwordDrawn ? _walker.Transform * new Transform3D(mounts.GripBasis, mounts.GripOrigin) : null;
        if (SwordDrawn)
        {
            // an audit: how far the hand's frame the item used to be placed from (HandBasis, from the other arm's direction and the world's up) is from the
            // skinned hand bone's real frame, and from the closed fist's ring centre
            var bone = _walker.Transform.Basis * mounts.BoneBasis;
            var old = _walker.Transform.Basis * mounts.HandBasis;
            float deg = Mathf.RadToDeg((old.Inverse() * bone).GetRotationQuaternion().GetAngle());
            if (deg > HandBoneMaxDeg) HandBoneMaxDeg = deg;
            float cm = ((hand + mounts.HandBasis * new Vector3(0, -0.05f, -0.03f)) - mounts.GripOrigin).Length() * 100f;
            if (cm > HandSocketMaxCm) HandSocketMaxCm = cm;
        }
    }

    /// <summary>The arm pose the held item and <see cref="ItemAction"/> call for, the same on every peer.</summary>
    private Avatar.ItemArmPose TargetArmPose()
    {
        // a throw (#206): wound up with anything, and the follow-through once it has left the hand
        if (ItemAction == 3) return Avatar.ItemArmPose.ThrowWindup;
        if (ItemAction == 4) return Avatar.ItemArmPose.ThrowRelease;
        // the phone (#889) is in both hands whatever the hotbar holds
        if (PhoneState != 0) return PhoneState switch
        {
            PhoneCameraState => Avatar.ItemArmPose.PhoneRaised,
            PhoneSelfieState => string.IsNullOrEmpty(FursuitCode) ? Avatar.ItemArmPose.PhoneSelfie : Avatar.ItemArmPose.PhoneSelfieFar,
            PhoneOpenState => string.IsNullOrEmpty(FursuitCode) ? Avatar.ItemArmPose.PhoneOpen : Avatar.ItemArmPose.PhoneOpenDown,
            _ => Avatar.ItemArmPose.Phone,
        };
        var def = Items.ItemDefs.Get((Items.ItemId)HeldItemId);
        if (def == null) return Avatar.ItemArmPose.None;
        bool aim = ItemAction == 1, use = ItemAction == 2;
        return def.Use switch
        {
            Items.ItemUse.Optic or Items.ItemUse.Photo => aim || use ? Avatar.ItemArmPose.TwoHandEye : Avatar.ItemArmPose.Hold,
            Items.ItemUse.Shoot => aim || use ? Avatar.ItemArmPose.ShoulderAim : Avatar.ItemArmPose.Hold,
            Items.ItemUse.Consume => use ? Avatar.ItemArmPose.Mouth : Avatar.ItemArmPose.Hold,
            Items.ItemUse.Wear => use ? Avatar.ItemArmPose.Mouth : Avatar.ItemArmPose.Hold,   // a hat goes up to the head
            Items.ItemUse.Place => use ? Avatar.ItemArmPose.Plant : Avatar.ItemArmPose.Hold,
            // a rod is held out ahead, not across the body as Hold carries things (#493)
            Items.ItemUse.Fish => Avatar.ItemArmPose.ShoulderAim,
            _ => Avatar.ItemArmPose.Hold,
        };
    }

    /// <summary>Eases the arm override toward the target pose: out of the old one, then into the new.</summary>
    private void StepArmPose(float dt)
    {
        var want = Ride == RideKind.OnFoot ? TargetArmPose() : Avatar.ItemArmPose.None;
        float target = want == Avatar.ItemArmPose.None ? 0f : 1f;
        if (!_itemArmInit)
        {
            if (!IsMultiplayerAuthority() && _netTime == 0) return;   // nothing received yet: what it holds is unknown
            // a peer that has only just started to draw this figure shows it as it is, not ramping up
            _itemArmInit = true;
            _itemArmCur = want;
            _itemArmBlend = target;
            return;
        }
        // the release whips straight out of the wind-up: no easing out of one into the other
        if (want == Avatar.ItemArmPose.ThrowRelease && _itemArmCur == Avatar.ItemArmPose.ThrowWindup) _itemArmCur = want;
        // the phone opening or closing keeps it in the hands: the other hand only slides across. Raised
        // as a camera, it is the open phone lifted: the blend runs on from 1 to 2 (HumanMeshBuilder.ApplyArms)
        if (IsPhonePose(want) && IsPhonePose(_itemArmCur))
        {
            // the lifted poses (raised as a camera, a selfie) sit on the open one: from one to the other
            // the phone comes back down to it first
            static bool Lifted(Avatar.ItemArmPose p) => p is Avatar.ItemArmPose.PhoneRaised or Avatar.ItemArmPose.PhoneSelfie or Avatar.ItemArmPose.PhoneSelfieFar;
            float goal;
            if (Lifted(want) && Lifted(_itemArmCur) && want != _itemArmCur)
            {
                goal = 1f;
                if (_itemArmBlend <= 1f) _itemArmCur = want;
            }
            else if (Lifted(want))
            {
                _itemArmCur = want;
                goal = 2f;
            }
            else
            {
                goal = 1f;
                if (_itemArmBlend <= 1f) _itemArmCur = want;
            }
            _itemArmBlend = Mathf.MoveToward(_itemArmBlend, goal, dt / (goal > 1f || _itemArmBlend > 1f ? 0.35f : 0.18f));
            return;
        }
        if (want != _itemArmCur && _itemArmBlend > 0.02f) target = 0f;   // leave the old pose first
        else if (want != _itemArmCur) _itemArmCur = want;
        // the phone comes and goes quickly (#1825): a pocket to the hands in a tenth of a second
        _itemArmBlend = Mathf.MoveToward(_itemArmBlend, target, dt / (0.18f));
        if (_itemArmBlend <= 0f && want == Avatar.ItemArmPose.None) _itemArmCur = Avatar.ItemArmPose.None;
    }

    /// <summary>
    /// The owner's on-foot pose, every frame and whatever the view: the solved gait grounded, a
    /// mid-stride leap in the air, a crouch while sliding, the landing squash and a stunned figure
    /// lying flat. Written into the replicated <see cref="PoseKind"/>, <see cref="Anim"/> and
    /// <see cref="BodyPose"/>, which <see cref="ApplyFootPose"/> draws on this peer and every other.
    /// </summary>
    private void PublishFootPose(float dt)
    {
        // The owner decides when the dance is over: out of earshot, or doing anything else.
        // Remotes only ease out on what they receive.
        if (DanceId != 0 && !DanceAllowed()) DanceId = 0;
        if (Sitting) { DanceId = 0; PublishSitPose(); return; }
        if (AtRange) { DanceId = 0; PublishRangePose(); return; }   // #2407
        if (_swimming) { PublishSwimPose(dt); return; }
        if (Floating) { PublishFloatPose(dt); return; }   // #1493
        if (_climbing) { PublishClimbPose(dt); return; }   // #1225
        if (CreativeFlying) { PublishFlyPose(dt); return; }
        _airTime = IsOnFloor() ? 0f : _airTime + dt;
        float speed = MathX.FlatLength(Velocity);

        // held by a zipline or a ladder (#359): the gadget says how to hang, everyone sees it
        if (_carried && CarriedPose != 0)
        {
            PoseKind = CarriedPose == 1 ? PoseHang : PoseClimb;
            Anim = new Vector4(CarriedPose == 1 ? 0f : ClimbStep & 1, 0f, 0f, 0f);
            BodyPose = Transform3D.Identity;
            return;
        }

        // a fighter (#495) is drawn by the dance layer, which lays over the stride only, in the air too
        PoseKind = InDuel ? PoseStride : _sliding ? PoseTucked
            : _airTime > 0.12f ? (_fallSpeed > FlailFallSpeed ? PoseFall : PoseAir) : PoseStride;
        if (PoseKind == PoseStride) _stridePhase = Avatar.HumanMeshBuilder.AdvancePhase(_stridePhase, speed, dt);
        Anim = new Vector4(speed, _stridePhase, 0f, 0f);

        // Landing squash: the same spring that dips the first-person eye, spent on the body's
        // proportions instead. Volume is roughly kept, so it reads as knees taking the weight
        // rather than the figure shrinking.
        float squash = Mathf.Clamp(-_landingDip * 1.2f, 0f, 0.22f);
        // thrown, stunned or knocked out: flat on the ground
        float down = (_stunTimer > 0 || Downed || FightPose == (int)Combat.FightStance.Down || Combat.SchwingRules.Lying(SchwingPose)) && IsOnFloor() ? -1.45f : 0f;   // downed (#475): crawling, flat; floored in a fight (#495)
        _downRot = Mathf.Lerp(_downRot, down, MathX.Damp(10f, dt));
        BodyPose = new Transform3D(
            new Basis(Vector3.Right, _downRot) * Basis.FromScale(new Vector3(1f + squash * 0.5f, 1f - squash, 1f + squash * 0.5f)),
            new Vector3(0, Mathf.Abs(_downRot) * 0.12f, 0));
        SettleFlyPose(dt);
    }

    /// <summary>
    /// Whether the owner may go on dancing: on foot, upright, and a radio still playing within a
    /// little more than the radius that let it start (hysteresis, so the edge of earshot does not
    /// flicker). Outdoors, or indoors to the chess type beat (#370): the rat dance goes anywhere.
    /// An emote off the wheel (#404) needs no music at all.
    /// </summary>
    private bool DanceAllowed() =>
        CanEmote
        && (DanceId >= EmoteDanceBase
            || Items.RadioManager.Instance?.NearestMusic(GlobalPosition, Items.RadioManager.DanceRadius * 1.15f) is { } music
            && (!Indoors || Audio.Cd.CdLibrary.IsRatBeat(music.CdId)));

    /// <summary>On foot and free to move the body: what an emote (#404), or any dance, needs.</summary>
    public bool CanEmote => Ride == RideKind.OnFoot && !KnockedOut && !Downed && !_sliding && !_swimming && !_carried && _deadTimer <= 0 && !InDuel
        && PropWalk?.Invoke(this) == null;

    /// <summary>Indoors, the chess type beat heard here (#370): E dances, as outdoors to any music.</summary>
    public bool RatBeatHere(bool heard) =>
        Indoors && Items.RadioManager.Instance?.NearestMusic(GlobalPosition, Items.RadioManager.DanceRadius, heard) is { } music
        && Audio.Cd.CdLibrary.IsRatBeat(music.CdId);

    /// <summary>
    /// The beat-driven pose for this frame, or null. Everything comes off the replicated
    /// <see cref="DanceId"/>, the nearest playing radio and the shared clock, so the owner and every
    /// remote copy compute the same move on the same beat with nothing else replicated. The
    /// figure eases in and out over a quarter second, and keeps the last radio through the ease-out.
    /// </summary>
    private Avatar.DanceParams? StepDance(float dt)
    {
        Items.RadioManager.Music? music = null;
        bool want = DanceId != 0 && Ride == RideKind.OnFoot && !KnockedOut && !_sliding;
        if (want)
        {
            // a remote copy tolerates a wider ring: its position lags the owner's a little
            music = Items.RadioManager.Instance?.NearestMusic(GlobalPosition, Items.RadioManager.DanceRadius * 1.3f);
            want = music != null || Emote >= 0;
        }
        // an emote (#404) keeps its own move through the ease-out, music or not
        if (Emote >= 0 && Emote != _emoteDrawn)
        {
            _emotePrev = _danceWeight > 0.001f ? _emoteDrawn : -1;
            _emoteDrawn = Emote;
            _emoteSince = Time.GetTicksMsec() / 1000.0;
        }
        _danceWeight = Mathf.MoveToward(_danceWeight, want ? 1f : 0f, dt * 4f);
        if (music != null) _danceMusic = music;
        // singing along to music near is the radio's dance with a microphone over it (#2501): the music's own moves
        // only to music that has a beat to dance on: a CD with no tempo yet, or one that ran out, leaves the emote's own sway, so the
        // microphone is still out (the music path below returns no pose for it and the hand would stay down)
        if (DanceId == 1 || SingingAlong && music is { } sung && IsInstanceValid(sung.Source) && sung.BeatAt(sung.Now(Net.ClockSync.ServerNow), out _, out _, out _, out _))
            _emoteDrawn = -1;
        if (_emoteDrawn >= 0) return StepEmote(music);
        if (_danceWeight <= 0.001f || _danceMusic is not { } m || !IsInstanceValid(m.Source) || !m.Source.IsInsideTree()
            || !m.BeatAt(m.Now(Net.ClockSync.ServerNow), out float phase, out int beat, out int bar, out var style))
        {
            _danceMusic = null;
            _danceWeight = 0f;
            return null;
        }

        double now = Time.GetTicksMsec() / 1000.0;
        if (now - _danceCrowdAt > 0.5)
        {
            _danceCrowdAt = now;
            _danceCrowd = DancersAround(m.Source.GlobalPosition);
        }
        // The move changes every couple of bars, and when the song moves into a new section (#728).
        // Each dancer has its own pick (Avatar.DancePick: a hash of the slot, the section, the style
        // and who it is), so a crowd is not a drill team; but with two or more dancing to the same
        // music, one slot in three is a crowd move everyone hits together (#261), and now and then,
        // in a big part of a HipHop or Electronic song, someone breaks.
        const int per = Avatar.HumanMeshBuilder.BarsPerMove;
        int slot = Mathf.FloorToInt(bar / (float)per);
        var section = m.SectionOfBar(bar, slot * per, out int sectionStart);
        int start = System.Math.Max(slot * per, sectionStart);
        int move = SingMove(style, DanceMoveAt(m, bar, style), bar), prev = SingMove(style, DanceMoveAt(m, start - 1, style), start - 1);
        if (DanceMoveOverride >= 0) move = prev = DanceMoveOverride;
        // beats into this move: the first one flows out of the last move instead of cutting to the next
        float into = (bar - start) * 4 + (beat - bar * 4) + phase;
        // the music's dynamics (#728): level, the analysed kick and section, the tempo, and the
        // melody's climb and long note. All of it from the shared clock and the burnt analysis, so
        // every peer works out the same body with nothing on the wire.
        double serverNow = m.Now(Net.ClockSync.ServerNow);   // as heard: a concert's PA is late (#2501)
        var groove = Items.RadioGroove.Of(m.CdId, m.StartedAt, serverNow);
        HearVoice(groove.Voice);
        var cd = Audio.Cd.CdLibrary.Instance?.Find(m.CdId);
        float rise = 0f, hold = 0f;
        if (cd != null) Audio.Cd.CdAnalysisRuntime.MelodyAt(cd, serverNow - m.StartedAt, out rise, out hold, out _);
        // the move's own clock (#2501): at x0.5, x1 or x2 so it runs inside the tempo it is authored for, on the beat and the bar
        float scale = DanceClockScale(style, move, section.Bpm, cd?.Bpm ?? 0f);
        Avatar.DanceClock.At(beat + (double)phase, scale, out float movePhase, out float barPhase, out int moveBar);
        return new Avatar.DanceParams(style, move, movePhase, barPhase, moveBar, _danceWeight, prev,
            Mathf.Clamp(into / 0.9f, 0f, 1f), groove.Level, groove.Kick, (int)groove.Section, (cd?.Bpm ?? 0f) * scale, rise, hold, _mic, _micLow, MicAimed);
    }

    /// <summary>
    /// The pose for an emote off the wheel (#404): the nearby music's beat when there is some,
    /// else <see cref="FreeBpm"/> off the shared clock; a new pick flows out of the last one over a
    /// quarter second. Nothing here is per-peer, so every copy dances the same step.
    /// </summary>
    private Avatar.DanceParams? StepEmote(Items.RadioManager.Music? music)
    {
        if (_danceWeight <= 0.001f)
        {
            _emoteDrawn = _emotePrev = -1;
            _danceWeight = 0f;
            return null;
        }
        double now = Net.ClockSync.ServerNow;
        float phase; int beat, bar;
        var style = Audio.Cd.MusicStyle.Pop;
        if (music is not { } m || !IsInstanceValid(m.Source) || !m.BeatAt(m.Now(now), out phase, out beat, out bar, out style))
        {
            double beats = now * FreeBpm / 60.0;
            beat = (int)System.Math.Floor(beats);
            phase = (float)(beats - beat);
            bar = (int)System.Math.Floor(beats / 4.0);
        }
        float barPhase = (beat - bar * 4 + phase) / 4f;
        int move = Avatar.HumanMeshBuilder.EmoteMoveAt(_emoteDrawn, bar);
        int prev = _emotePrev >= 0 ? Avatar.HumanMeshBuilder.EmoteMoveAt(_emotePrev, bar) : -1;
        float blend = Mathf.Clamp((float)(Time.GetTicksMsec() / 1000.0 - _emoteSince) / 0.25f, 0f, 1f);
        HearVoice(-1f);
        return new Avatar.DanceParams(style, move, phase, barPhase, bar, _danceWeight, prev, blend, Mic: _mic, MicLow: _micLow, MicAt: MicAimed);
    }

    /// <summary>A move forced on every dancer on this machine (a probe's screenshot), -1 for none.</summary>
    internal static int DanceMoveOverride = -1;

    // DanceMoveAt (the move this dancer does at a bar, #728) and DanceClockScale (#2501): FootPlayer.Dance.cs

    /// <summary>A number of this player's own, the same on every peer (FNV-1a of the node name; string.GetHashCode differs per process).</summary>
    private uint DanceSeed()
    {
        if (_danceSeed == 0)
        {
            uint h = 2166136261u;
            foreach (char c in Name.ToString()) { h ^= c; h *= 16777619u; }
            _danceSeed = h | 1u;
        }
        return _danceSeed;
    }

    private uint _danceSeed;

    /// <summary>Players (this one included) dancing within earshot of the music at <paramref name="at"/>.</summary>
    private int DancersAround(Vector3 at)
    {
        int n = 0;
        float r = Items.RadioManager.DanceRadius * 1.3f;
        foreach (var node in GetTree().GetNodesInGroup(Group))
            if (node is FootPlayer p && (p.DanceId == 1 || p.SingingAlong) && p.Ride == RideKind.OnFoot && p.GlobalPosition.DistanceTo(at) < r)
                n++;
        return n;
    }

    /// <summary>Draws the on-foot figure from the published pose — the same code for the owner and every remote copy.</summary>
    /// <summary>The figure for a hang or a climbing step (<see cref="PoseHang"/>, <see cref="PoseClimb"/>).</summary>
    private Avatar.HumanPose CarriedFigure() =>
        PoseKind == PoseHang ? Avatar.HumanPose.Hanging
        : Anim.X > 0.5f ? Avatar.HumanPose.ClimbRight : Avatar.HumanPose.ClimbLeft;

    private MeshInstance3D? _bodyShadow;

    /// <summary>The owner's figure from its eye or not (<see cref="Avatar.OwnBody"/>), after the pose: its shadow takes the mesh.</summary>
    private void SeeBodyFromEye(bool fromEye)
    {
        if (_walker != null) Avatar.OwnBody.See(_walker, fromEye && !SeenFromOutside, ref _bodyShadow, MirrorLayers);
    }

    /// <summary>
    /// Another camera shows this owner's body (the bowling camera behind the bowler, #1336): drawn as everyone sees it,
    /// whole and with what it holds, even when the player plays in first person.
    /// </summary>
    public bool SeenFromOutside
    {
        get => _seenFromOutside;
        set
        {
            _seenFromOutside = value;
            // seen through, so the lane ahead shows past it (#1336): every other pixel or so left out
            _walker?.SetInstanceShaderParameter(SeeThrough, value ? SeeThroughShare : 0f);
        }
    }

    private bool _seenFromOutside;
    private static readonly StringName SeeThrough = "see_through";
    /// <summary>The share of the body's pixels left out while another camera looks over it.</summary>
    private const float SeeThroughShare = 0.6f;

    private void ApplyFootPose()
    {
        int pose = ShownPose;   // a crevasse's figure is what its Anim.W names (#1372)
        // the figure chosen in the Character menu reaches the owner after the body was built (PublishAppearance): draw it again
        if (AppearanceBits != _visualAppearance || FursuitKey != _visualFursuit) RefreshVisual();
        if (_walker == null) return;
        ApplySoak();
        // clothes put on or taken off (#251) are a new look
        if (_poseOutfit != OutfitBits)
        {
            _poseOutfit = OutfitBits;
            _walkPalette = _walkPalette with { Outfit = new(OutfitBits) };
        }
        float dt = (float)GetProcessDeltaTime();
        // a swimmer's face lives too (#802): blinks, glances, a blow's grimace
        if (pose == PoseSwim) { ApplySwimFigure(); StepFace(dt, posed: false); return; }
        if (pose == PoseWallClimb) { ApplyClimbFigure(); StepFace(dt, posed: false); return; }   // #1225
        StepArmPose(dt);
        StepMic(dt);
        var danced = StepDance(dt);
        // a fighter's pose (#495) over any dance, which eases out underneath
        var dance = DrawnDance = StepSwordPose(dt) ?? StepFightPose(dt) ?? StepAuraPose(dt) ?? StepSchwingPose(dt) ?? danced;
        var arm = _itemArmCur;
        float blend = _itemArmBlend;
        // dancing, the hands are the dance's, unless the item is actually being aimed or used
        if (dance != null && ItemAction == 0) { arm = Avatar.ItemArmPose.None; blend = 0f; }
        bool armed = arm != Avatar.ItemArmPose.None && blend > 0.001f;
        if (!armed) { arm = Avatar.ItemArmPose.None; blend = 0f; }   // what the builder does with them anyway
        // Posed only when what it shows changes (#221), by its bones (#1202): a figure standing still
        // is posed once, and a remote one far away or out of view at most 15 times a second. The
        // speed is keyed to the centimetre per second, so a standing figure's float noise does not.
        // a skirt streams in the air the figure moves through (#251): walking, running, falling
        var wind = Avatar.HumanMeshBuilder.Flutters(_walkPalette.Outfit) ? _walkWind.Update(_walker, dt) : Vector3.Zero;
        _poseWait += dt;
        // a restyle to or from a lit style changes the figure's build (#311): a new look
        bool smooth = Avatar.HumanMeshBuilder.SmoothFigures;
        // VR hands (#439) as they are: posing the arms is bones only (#1202), no need to snap them to 2 cm
        var vr = pose == PoseStride && dance == null ? VrHands : null;
        // a finger on the phone's screen (#889): the owner's own, keyed to 4 mm
        Avatar.HumanMeshBuilder.Pointing? point = pose == PoseStride && dance == null && PhonePointTip is { } tip && PhonePointDir is { } way
            ? new((_walker.ToLocal(tip) / 0.004f).Round() * 0.004f,
                (((_walker.GlobalBasis.Inverse() * way).Normalized()) / 0.05f).Round() * 0.05f)
            : null;
        // a fall's windmill and a hover's paddle (#1219) run on this peer's clock: nothing more is replicated than the pose kind
        _flailClock = pose is PoseFall or PoseFly ? _flailClock + dt : 0f;
        float phase = pose is PoseFall or PoseFly ? _flailClock : _stridePhase;
        // a hand held by a friend's (#1266, ArmHold): keyed to 2 cm, the item hand stays the item's
        var hold = pose == PoseStride && dance == null && vr == null ? HoldPose(armed) : null;
        float breath = pose == PoseStride && dance == null ? PhoneBreath(dt) : 0f;
        var key = new FootPoseKey(_walker, pose, Mathf.Round(Anim.X * 100f), phase, arm, blend, dance, Hat, _walkPalette, smooth, vr, point, wind, hold, HeldGrip, breath);
        // the hand is placed from fresh mounts every time the pose changes, even while a throttled
        // mesh waits: what carries or aims an item stays exact (cheap: joint math, no mesh)
        if (key != _mountsKey)
        {
            _mountsKey = key;
            _poseMounts = pose switch
            {
                PoseTucked => Avatar.HumanMeshBuilder.MountsForPose(Avatar.HumanPose.Tucked, arm, blend),
                PoseAir => Avatar.HumanMeshBuilder.MountsForPose(Avatar.HumanPose.Running, arm, blend, dance?.Mic ?? 0f, dance?.MicLow ?? 0f, dance?.MicAt ?? default),
                PoseFall => Avatar.HumanMeshBuilder.MountsForFall(_flailClock, arm, blend),
                PoseFly => Avatar.HumanMeshBuilder.MountsForFly(Anim.X, _flailClock, arm, blend),
                PoseHang or PoseClimb => Avatar.HumanMeshBuilder.MountsForPose(CarriedFigure(), arm, blend),
                PoseSit => Avatar.HumanMeshBuilder.MountsForPose(Avatar.HumanPose.Standing, arm, blend),
                PoseProne => Avatar.HumanMeshBuilder.MountsForProne(),
                _ => Avatar.HumanMeshBuilder.MountsFor(Anim.X, _stridePhase, arm, blend, dance, vr, hold, breath),
            };
        }
        // the dedicated server draws nothing (#842): a bot it runs walks without its figure being posed;
        // clients pose their copy from the replicated pose, and the hand's mounts above stay exact for
        // what it holds. The own figure in VR needs no hold (#1112's): its arms are bones (#1202)
        if (key != _poseKey && !Undrawn && !HoldRemoteFigure())
        {
            _poseKey = key;
            _poseWait = 0f;
            // a new look (clothes, hat, style, a finger out to point) is the only thing that builds a mesh
            _walker.Show(new Avatar.FigureLook(_walkPalette, Hat: Hat, Point: point != null, Grip: HeldGrip) { Smooth = smooth });
            switch (pose)
            {
                case PoseTucked: Avatar.HumanMeshBuilder.PosePosed(_walker, Avatar.HumanPose.Tucked, arm, blend, wind); break;
                case PoseAir: Avatar.HumanMeshBuilder.PosePosed(_walker, Avatar.HumanPose.Running, arm, blend, wind, dance?.Mic ?? 0f, dance?.MicLow ?? 0f, dance?.MicAt ?? default); break;
                case PoseFall: Avatar.HumanMeshBuilder.PoseFalling(_walker, _flailClock, arm, blend, wind); break;
                case PoseFly: Avatar.HumanMeshBuilder.PoseFlying(_walker, Anim.X, _flailClock, arm, blend, wind); break;
                case PoseHang or PoseClimb: Avatar.HumanMeshBuilder.PosePosed(_walker, CarriedFigure(), arm, blend, wind); break;
                // seated on a stand (#885): the figure round its hip, which BodyPose lifts
                case PoseSit: Avatar.SeatedFigure.Pose(_walker, new Avatar.SeatAnchor(0, new Vector3(0, Anim.X, 0), Anim.Y, 0f)); break;
                case PoseProne: Avatar.HumanMeshBuilder.PoseProne(_walker); break;   // a range's mat (#2407)
                default: Avatar.HumanMeshBuilder.PoseStride(_walker, Anim.X, _stridePhase, arm, blend, dance, vr, point, wind, hold, breath); break;
            }
        }
        var mounts = _poseMounts;
        _walker.Transform = BodyPose;
        if (_jolt > 0.01f && pose != PoseProne)
        {
            // rock back about the hips (positive X turns the head toward +Z, behind a figure that faces -Z)
            var t = new Transform3D(new Basis(Vector3.Right, _jolt * 0.11f), Vector3.Zero);
            var hip = new Vector3(0, 0.95f, 0);
            _walker.Transform = BodyPose * new Transform3D(Basis.Identity, hip) * t * new Transform3D(Basis.Identity, -hip);
        }
        // hit by a thrown thing (#261): rocked away from the blow, then a wobble home
        _walker.Transform *= FlinchPose(dt);
        // a special spin jump turns the whole figure (#2501)
        _walker.Transform *= SpinPose(dance);
        // stood on a slope, the capsule's round bottom holds the body r(1/cos - 1) over the ground under
        // its origin (#883): the figure goes down by that, so its feet are on the slope, not over it
        _footDrop = Mathf.Lerp(_footDrop, pose is PoseStride or PoseTucked ? SlopeDrop() : 0f, MathX.Damp(12f, dt));
        if (_footDrop > 0.002f) _walker.Position += Vector3.Down * _footDrop;
        PlaceHand(mounts);
        PlaceMic(mounts);
        PlaceBack(mounts);
        if (!Undrawn) StepFace(dt);   // a face nobody sees (#842)
    }

    /// <summary>Whether this body (a remote copy, or any bot's) is where the local player can see it: in the same building or outside, or through an open door.</summary>
    private bool InLocalSpace()
    {
        if (_spaceId == 0) _spaceId = Bot && NetId(Name) is { } own ? own : GetMultiplayerAuthority();
        return Interiors.InteriorManager.Instance?.SameSpaceAsLocal(Bot ? _spaceId : GetMultiplayerAuthority()) != false;
    }

    /// <summary>
    /// A bot this peer runs (offline, or a hosting player's) that is in another building, or out while the player is in: not drawn, as a client does not draw its
    /// remote copy, and its figure not posed (#2342: thirty were, at every frame). It walks on all the same: only what is drawn changes, never its collision.
    /// </summary>
    private void HideBotElsewhere()
    {
        if (!Bot || _carried || Net.NetworkManager.DedicatedServer) return;
        bool away = !InLocalSpace();
        if (_botAway == away) return;
        _botAway = away;
        Visible = !away;
    }

    private bool _botAway;

    /// <summary>Whether nobody here can see this figure: a dedicated server's (#842), or a bot's in another building (<see cref="HideBotElsewhere"/>).</summary>
    private bool Undrawn => Net.NetworkManager.DedicatedServer || _botAway;

    /// <summary>What the figure was last built from: the same key, the same mesh (#221).</summary>
    private readonly record struct FootPoseKey(MeshInstance3D Walker, int Kind, float Speed, float Phase,
        Avatar.ItemArmPose Arm, float Blend, Avatar.DanceParams? Dance, Avatar.Headwear Hat, Avatar.HumanPalette Palette,
        bool Smooth, Avatar.HumanMeshBuilder.VrArms? Vr = null, Avatar.HumanMeshBuilder.Pointing? Point = null, Vector3 Wind = default,
        Avatar.HumanMeshBuilder.HandHold? Hold = null, Avatar.GripId Grip = Avatar.GripId.None, float Breath = 0f);

    private FootPoseKey _poseKey, _mountsKey;
    private Avatar.HumanMeshBuilder.GaitMounts _poseMounts;
    private float _poseWait;

    /// <summary>
    /// Whether a remote figure (or a bot's, run here or not) keeps last frame's pose: beyond 40 m or outside the camera's view
    /// cone it is posed at 15 Hz, not every frame. Not frozen: mirrors, portals and photos see
    /// what the main camera does not. The cone holds the whole screen and the figure's size, so a
    /// figure at the edge of the picture still counts as in view.
    /// </summary>
    private bool HoldRemoteFigure()
    {
        if (_poseWait >= 1f / 15f || !Bot && IsMultiplayerAuthority() || XR.XrSession.Active) return false;
        var cam = GetViewport().GetCamera3D();
        if (cam == null || _walker == null) return false;
        var to = _walker.GlobalPosition + new Vector3(0, 0.9f, 0) - cam.GlobalPosition;
        float d = to.Length();
        if (d > 40f) return true;
        if (d < 2f) return false;
        var size = GetViewport().GetVisibleRect().Size;
        float aspect = Mathf.Max(size.X / Mathf.Max(size.Y, 1f), size.Y / Mathf.Max(size.X, 1f));
        float halfDiagonal = Mathf.Atan(Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f) * Mathf.Sqrt(1f + aspect * aspect));
        return (-cam.GlobalBasis.Z).AngleTo(to) > halfDiagonal + Mathf.Asin(1.2f / d);
    }

    /// <summary>
    /// Over-the-shoulder camera on foot: a spring arm from a point above the right shoulder,
    /// orbiting on the view yaw and pitch, pulled in when geometry is in the way.
    ///
    /// <para>
    /// Set in global space, because the body under it turns independently to face its travel —
    /// a camera parented to that turn would swing round every time the player changed direction.
    /// </para>
    /// </summary>
    private const float ThrowCamHeight = 1.62f, ThrowCamOffset = 0.62f, ThrowCamDistance = 1.7f;
    /// <summary>A shouldered gun's camera (#460): closer than a throw's, the zoom is the weapon's aim FOV.</summary>
    private const float GunCamOffset = 0.62f, GunCamDistance = 1.5f;

    /// <summary>
    /// Eases the throw camera toward <see cref="ThrowAim"/>, lending third person to a first-person
    /// player for as long as it is out (the body has to be built to be seen) and handing it back once
    /// the lens is home in the head.
    /// </summary>
    private void StepThrowView(float dt)
    {
        // the phone (#889) lends third person too when its camera moves (the camera app, the travel curtain, touch: PhoneCamera); not in VR (#920).
        // Folded or open on desktop and pad (#1825) the gameplay camera is left exactly as it is: the phone is a viewmodel
        StepPhoneShoulder(dt);
        StepPhoneHolo(dt);
        float want = ScopeView ? 0f : GunAim ? 1f : Mathf.Max(Mathf.Clamp(ThrowAim, 0f, 1f), PhoneMovesLens || PhoneWantsShoulder || PhoneHoloOn || _holoT > 0f ? 1f : 0f);
        // a prop (#1268) is seen from behind, from the ordinary third-person camera, on a desktop; VR stays first person (comfort)
        bool prop = !XR.XrSession.Active && PropWalk?.Invoke(this) != null;
        float side = Core.GameSettings.Current.LeftShoulder ? -1f : 1f;
        _shoulderSide = Mathf.MoveToward(_shoulderSide, side, dt * 8f);
        _throwBlend = Mathf.Lerp(_throwBlend, want, MathX.Damp(want > _throwBlend ? 9f : 7f, dt));
        if (want == 0f && _throwBlend < 0.01f) _throwBlend = 0f;
        if (!_thirdPerson && (want > 0f || prop))
        {
            _borrowedThird = true;
            _thirdPerson = true;
            _pivotY = float.NaN;
            _armBlend = 1f;
            RefreshVisual(force: true);
        }
        else if (_borrowedThird && want == 0f && _throwBlend == 0f && !prop)
        {
            _borrowedThird = false;
            _thirdPerson = false;
            if (_camera != null) _camera.Transform = new Transform3D(Basis.Identity, new Vector3(0, EyeHeight, 0));
            RefreshVisual(force: true);
        }
    }

    /// <summary>
    /// Just this body, for a ray that must not hit the one casting it: one array per player, never
    /// changed (#221: a new one per ray per frame before). Callers must not add to it.
    /// </summary>
    public Godot.Collections.Array<Rid> SelfExclude => _selfExclude ??= new() { GetRid() };
    private Godot.Collections.Array<Rid>? _selfExclude;

    /// <summary>Every camera pull-in ray of this player: one query, reused (#221).</summary>
    private readonly Core.RayQuery _camRay = new();

    /// <summary><paramref name="rids"/> plus a doorway's shell, kept while neither changes (the camera's arm through a door).</summary>
    private Godot.Collections.Array<Rid> WithShell(Godot.Collections.Array<Rid> rids, Rid shell)
    {
        if (!shell.IsValid) return rids;
        if (!ReferenceEquals(rids, _shellBase) || shell != _shell || _withShell == null)
        {
            _withShell = rids.Duplicate();
            _withShell.Add(shell);
            _shellBase = rids;
            _shell = shell;
        }
        return _withShell;
    }
    private Godot.Collections.Array<Rid>? _withShell, _shellBase;
    private Rid _shell;

    /// <summary>
    /// How much of the camera arm from <paramref name="from"/> to <paramref name="to"/> is free, as a
    /// fraction: a hit at distance d gives <c>clamp((d - margin) / span * scale, min, 1)</c>. An arm
    /// reaching back through an open doorway goes on in the space on the other side: this side up
    /// to the sill (the building's shell there is the doorway, not a wall), then the rest carried
    /// across by the door's map; <paramref name="through"/> (2 when not) is where along the arm it
    /// crosses and <paramref name="across"/> the map, for a lens that gets that far. The on-foot and
    /// the chase camera share it (#221), each with its own margin, scale and minimum.
    /// </summary>
    private float ArmReach(Vector3 from, Vector3 to, Godot.Collections.Array<Rid> exclude, float margin, float scale, float min,
        out float through, out Transform3D across)
    {
        float span = Mathf.Max(0.01f, (to - from).Length());
        float Shorten(float d) => Mathf.Clamp((d - margin) / span * scale, min, 1f);
        var space = Space;
        through = 2f;
        across = Transform3D.Identity;
        if (Interiors.InteriorManager.Instance?.ArmThroughDoor(this, from, to, out float t, out var map, out var shell) == true)
        {
            exclude = WithShell(exclude, shell);
            var sill = from.Lerp(to, t);
            if (ArmHit(space, from, sill, exclude) is { } near) return Shorten(near);
            float? farHit = ArmHit(space, map * from.Lerp(to, Mathf.Min(1f, t + 0.1f / span)), map * to, exclude);
            // A lens that would stop just past the sill sits in the reveal, against the open leaf or
            // under the lintel, seeing a leaf and a dark doorway (#388): the doorway is then a wall,
            // and the lens stays on this side.
            float lensAt = farHit is { } f ? t * span + 0.1f + f - margin : span;
            if (lensAt - t * span < MinPastSill) return Shorten(t * span);
            through = t;
            across = map;
            return farHit is { } far ? Shorten(t * span + 0.1f + far) : 1f;
        }
        return ArmHit(space, from, to, exclude) is { } hit ? Shorten(hit) : 1f;
    }

    /// <summary>How far past a doorway's sill a camera arm must get to put the lens on the far side.</summary>
    private const float MinPastSill = 0.6f;

    private const float ArmRadius = 0.2f;
    private static readonly SphereShape3D ArmBall = new() { Radius = ArmRadius };
    /// <summary>The camera arm's ball sweep: one query, reused (#221).</summary>
    private readonly PhysicsShapeQueryParameters3D _armSweep = new() { Shape = ArmBall };

    /// <summary>
    /// How far the camera arm gets from <paramref name="from"/> toward <paramref name="to"/> before a
    /// ball the size of the lens touches something, or null for all the way. A thin ray slipped
    /// past door frames and ceiling edges on one frame and hit them the next; indoors, where the
    /// arm is always near a wall, that flicker made the camera shake.
    /// </summary>
    private float? ArmHit(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, Godot.Collections.Array<Rid> exclude)
    {
        var motion = to - from;
        float len = motion.Length();
        if (len < 1e-3f) return null;
        _armSweep.Transform = new Transform3D(Basis.Identity, from);
        _armSweep.Motion = motion;
        _armSweep.Exclude = exclude;
        _armSweep.CollisionMask = CameraMask;
        var f = space.CastMotion(_armSweep);
        if (f.Length >= 1 && f[0] < 1f && f[0] > 0f) return f[0] * len + ArmRadius;
        // the ball already touching at the start (a low ceiling over the shoulder): fall back to a ray
        var hit = _camRay.Cast(space, from, to, CameraMask, exclude);
        return hit.Count > 0 ? (hit["position"].AsVector3() - from).Length() : null;
    }

    private void UpdateThirdPersonCamera(float dt)
    {
        if (_camera == null) return;

        // The pivot drops with the slide, and its height is eased so a step, a kerb or the top
        // of a jump does not jerk the whole picture; far off (a teleport), it snaps.
        // A throw pulls the lens in close over the right shoulder (#206); lent from first person,
        // the arm grows out of the eye instead of shrinking from the chase distance.
        float tb = _throwBlend;
        // the player's zoom (#1149): closer than the usual arm, the pivot climbs to the eyes and the
        // shoulder offset goes, so the last metres close in on the face
        _zoom = Mathf.Lerp(_zoom, _zoomWant, MathX.Damp(10f, dt));
        float face = _borrowedThird ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp((ArmLength - _zoom) / (ArmLength - ZoomFace), 0f, 1f));
        float height = Mathf.Lerp(_borrowedThird ? EyeHeight : (Sitting ? _sitDrop + 0.55f : AtRange ? EyeLevel + 0.15f : Mathf.Lerp(ShoulderHeight, 0.95f, _slideBlend))
            + (EyeHeight - ShoulderHeight) * face, ThrowCamHeight, tb);
        float pivotTarget = GlobalPosition.Y + height;
        _pivotY = float.IsNaN(_pivotY) || Mathf.Abs(pivotTarget - _pivotY) > 6f
            ? pivotTarget
            : Mathf.Lerp(_pivotY, pivotTarget, MathX.Damp(10f, dt));
        var pivot = new Vector3(GlobalPosition.X, _pivotY, GlobalPosition.Z);

        var view = new Basis(Vector3.Up, _viewYaw) * new Basis(Vector3.Right, _pitch + _punch);
        float shake = CameraShake + SwordShake * GameSettings.Current.ScreenShake;   // a landed blow (#1371) adds to it
        if (shake > 0f)
        {
            // two incommensurate wobbles per axis: a tremble, not a wave
            float now = (float)Time.GetTicksMsec() / 1000f;
            view = view * new Basis(Vector3.Right, shake * (Mathf.Sin(now * 61f) + 0.6f * Mathf.Sin(now * 97f)))
                        * new Basis(Vector3.Up, shake * (Mathf.Sin(now * 53f + 1f) + 0.6f * Mathf.Sin(now * 89f)));
        }

        // pulled back a little with speed, so a sprint and a slide feel like they cover ground
        float speed = MathX.FlatLength(Velocity);
        float distance = Mathf.Lerp(_borrowedThird ? 0f : _zoom + Mathf.Clamp(speed / RunSpeed, 0f, 1.6f) * 0.6f * (1f - face),
            GunAim ? GunCamDistance : ThrowCamDistance, tb);

        // over the right shoulder, or the left once swapped (#460): the swap slides across in an eighth of a second
        float offset = Mathf.Lerp(_borrowedThird ? 0f : ShoulderOffset * (1f - face), GunAim ? GunCamOffset : ThrowCamOffset, tb);
        var shoulder = pivot + view.X * (offset * _shoulderSide);
        var wanted = shoulder + view.Z * distance;

        // cast from the body's centre, not the shoulder, so a wall at the player's right does not
        // leave the lens behind it
        // a quarter metre short of what it hits, never under a tenth of the arm
        float want = ArmReach(pivot, wanted, SelfExclude, 0.25f, 1f, 0.1f, out float through, out var across);
        // snap in, ease out: late at a wall is a frame with the lens inside it
        // (a small dead band: indoors the wanted length moves by centimetres every frame with the
        // stride and the speed term, and chasing each of those read as a shaking camera)
        if (want < _armBlend - 0.02f) _armBlend = want;
        else if (want > _armBlend) _armBlend = Mathf.Lerp(_armBlend, want, MathX.Damp(3f, dt));

        DebugArm = (want, _armBlend, through);
        var position = pivot.Lerp(wanted, _armBlend) + Vector3.Up * _landingDip * 0.5f;
        var lens = new Transform3D(view, position);
        _camera.GlobalTransform = _armBlend > through ? across * lens : lens;
    }

    /// <summary>Whether the player's zoom drives the camera now (#1149): on foot in third person, nothing borrowed, not in VR.</summary>
    public bool ZoomsView => _ride == null && RidingWith == 0 && _thirdPerson && !_borrowedThird && !XR.XrSession.Active;

    /// <summary>Puts the on-foot camera over the other shoulder and saves the side (#460).</summary>
    public void SwapShoulder()
    {
        var settings = Core.GameSettings.Current;
        settings.LeftShoulder = !settings.LeftShoulder;
        settings.Save();
    }

    /// <summary>
    /// Switches first/third person, rebuilding the local body and saving the choice. At the wheel
    /// of a car, a truck or a bus it is a cycle of three: chase camera, the cockpit with your own
    /// arms and legs, the cockpit without them.
    /// </summary>
    private void ToggleView()
    {
        // mid-throw from first person: the lent view is given back first, then toggled as usual
        if (_borrowedThird)
        {
            _borrowedThird = false;
            _thirdPerson = false;
        }
        var settings = Core.GameSettings.Current;
        // VR is first person only (#186): at the wheel, V still shows or hides your own body
        if (XR.XrSession.Active)
        {
            if (HasCockpit)
            {
                settings.CockpitBody = !settings.CockpitBody;
                settings.Save();
            }
            return;
        }
        if (HasCockpit && !_thirdPerson && settings.CockpitBody)
        {
            settings.CockpitBody = false;
            settings.Save();
            return;
        }
        _thirdPerson = !_thirdPerson;
        if (HasCockpit && !_thirdPerson) settings.CockpitBody = true;
        Core.GameSettings.Current.ThirdPerson = _thirdPerson;
        Core.GameSettings.Current.Save();

        if (_ride == null)
        {
            // hand the view over without a jump: first person faced where the body did
            if (!_thirdPerson && _camera != null)
                _camera.Transform = new Transform3D(Basis.Identity, new Vector3(0, EyeHeight, 0));
            _pitch = Mathf.Clamp(_pitch, -1.2f, 1.2f);
        }
        _pivotY = float.NaN;
        _armBlend = 1f;
        RefreshVisual(force: true);
    }

    /// <summary>
    /// Mounts, dismounts, or swaps. Returns false when it cannot be done right now.
    ///
    /// <para>
    /// Refused in mid-air (a swimmer may take a boat, never a land vehicle, #1777) and while sliding, and refused above <see cref="Rideable.DismountSpeed"/>:
    /// stepping off skis at 70 km/h is not a dismount, and allowing it makes the descent
    /// consequence-free. Getting <i>on</i> is refused at speed for the same reason — a bike
    /// materialising under a sprinting player is how you clip through a wall.
    /// </para>
    /// </summary>
    public bool SetRide(RideKind kind)
    {
        if (kind == (RideKind)RideKindId) return true;
        // aboard a lift (or waiting for its carrier) the body is the carrier's: no bike out of a cabin
        if (_lift != null) return false;
        // a swimmer may take a boat (#1777): it starts afloat at the surface where they are
        // (BeginBoat); anything else needs the floor under it. The same rule for a bot's server body.
        bool afloat = _swimming && Boat.IsBoat(kind);
        if ((!IsOnFloor() && !afloat) || _sliding || Indoors || Ragdolled) return false;
        // no car, motorbike or truck conjured in water deeper than it could wade (#299; boats are #302)
        if (World.WaterField.Submersion(GlobalPosition) > 0.45f && Rideable.Create(kind) is Car or Motorbike or Truck) return false;

        float speed = MathX.FlatLength(Velocity);
        float limit = _ride?.DismountSpeed ?? RunSpeed + 0.5f;
        if (speed > limit) return false;

        ApplyRide(kind, Velocity);
        if (_ride is { IsVehicle: true } fresh)
        {
            EngineOn = true;
            VehicleHealth = fresh.MaxHealth;
        }
        return true;
    }

    // ------------------------------------------------------------------------------------
    // getting in and out
    // ------------------------------------------------------------------------------------

    private VehicleManager? Vehicles => VehicleManager.Instance;

    /// <summary>
    /// E / Y. In a vehicle: get out. On foot next to one: get in. Otherwise false, and the caller
    /// opens the picker. Equipment (skis, canopies) is not a vehicle and is not left behind.
    /// </summary>
    /// <param name="byHand">A VR hand reaching out and closing (#437): only a thing, never the dance.</param>
    public bool TryInteract(bool byHand = false)
    {
        // limp after a crash, or downed (#475): nothing to do, and no picker either
        if (Ragdolled || Downed) return true;
        // in a fist fight (#495) or an aura battle (#907) the hands are busy
        if (InDuel) return true;
        // a ski lift (#912): board at its bottom station, on foot or on skis; let go of a drag lift
        if (TryLift()) return true;
        // a coaster's platform (#2585): take a seat, or get out again
        if (TryCoaster()) return true;
        // on a crane's ladder nothing; at its controls, let go of them (#618)
        if (_craneAt != CraneSeat.None) return TryCrane() || true;
        // a walkable vehicle's passenger stands up into the aisle; any other gets out
        if (RidingWith != 0) return StandUp() || TryLeaveSeat();
        if (_ride is { IsVehicle: true })
        {
            ExitVehicle();
            return true;
        }
        // at a held lane of a shooting range (#2407): get up
        if (AtRange && ShootingRange.RangeSession.TryInteract(this)) return true;
        // seated on a stand (#885): stand up; seated at a restaurant's table (#1385), E is the fondue there (start one,
        // or sit in at its pot) and standing up is walking or jumping off
        if (Sitting)
        {
            // aboard a timetabled bus or tram (#2105 B2): a VR hand on the button by the seat asks for the stop (the stick stands up)
            if (byHand && Aboard && TryRequestStop()) return true;
            // a birthday cake on the table (#1423): a slice, before the fondue
            if (Occasions.Birthdays.BirthdayService.TryInteract(this)) return true;
            if (Interiors.PotTables.Near(GlobalPosition) != null)
            {
                TryTogetherInteract();
                return true;
            }
            StandUpFromSeat();
            return true;
        }
        // a Battle Royale crate at your feet (#194), indoors or out: a death box falls where its owner did
        if (_ride == null && !_mantling && _deadTimer <= 0 && BattleRoyale.BrCrates.Instance?.TryOpen(this) == true) return true;
        // a zipline's top post, a ladder's foot, a launch pad (#275)
        if (_ride == null && !_mantling && _deadTimer <= 0 && !Indoors && Items.ItemController.Instance?.GadgetTool.TryInteract(this) == true) return true;

        // what the view points at and the border outlines (#206): a dropped item is picked up
        if (_ride == null && !_mantling && _deadTimer <= 0 && Items.Highlight.Pointed is Items.DroppedItem dropped
            && IsInstanceValid(dropped) && Items.ItemController.Instance is { } items)
        {
            items.PickUp(dropped);
            return true;
        }
        // inside, E is the front door or nothing: no mount picker in a living room
        // (or the cupboard in front of you: searching comes first, the door is by the door),
        // but a car parked in the garage is got into like anywhere else
        if (Indoors)
        {
            if (_ride == null && !_mantling && _deadTimer <= 0 && TryVehicleAt()) return true;
            var interiors = Interiors.InteriorManager.Instance;
            // an elevator's call button or cabin, a flat's front door (#557)
            if (_ride == null && interiors?.TryInside(this) == true) return true;
            if (Interiors.ChurchRadios.TryOpen(this)) return true;
            if (Interiors.CinemaBooths.TryUse(this)) return true;   // the booth's lights and screen (#1238)
            if (Interiors.BowlingLanes.TryUse(this)) return true;   // shoes, a ball, the approach (#1323)
            if (Occasions.Festivals.Furcon.FurconInside.TryUse(this)) return true;   // the convention's bar (#2342)
            if (Occasions.Festivals.Furcon.FurconStage.TryUse(this)) return true;   // the contest's sign-up and cheer (#2342)
            if (Occasions.Festivals.Furcon.FurconDen.TryUse(this)) return true;   // the dealers' stalls and player tables (#2342)
            if (Interiors.Pinball.PinballTables.TryUse(this)) return true;   // step up to a pinball machine (#1325)
            if (Interiors.Games.TableGames.TryUse(this)) return true;   // a pool table, a dartboard, a game (#1324, #1326)
            if (Interiors.Games.ArcadeCounters.TryUse(this)) return true;   // the change machine, the prize counter (#1326)
            if (Occasions.Birthdays.BirthdayService.TryInteract(this)) return true;   // a slice of a birthday cake (#1423)
            // a bank or shop counter or a PAUSA machine before a chair beside it
            if (interiors?.AtExit(this) != true && Loot.LootService.Instance?.TryService(this) == true) return true;
            // a chair or a cinema seat (#1279), but at the way out E is the door, as for a cupboard
            if (interiors?.AtExit(this) != true && TrySit()) return true;
            if (interiors?.AtExit(this) != true && Loot.LootService.Instance?.TrySearch(this) == true) return true;
            // the chess type beat in here: E dances to it, as outdoors (#370)
            if (!byHand && interiors?.AtExit(this) != true && (DanceId != 0 || RatBeatHere(heard: true)))
            {
                DanceId = DanceId == 0 ? 1 : 0;
                return true;
            }
            return interiors?.TryDoor(this) ?? true;
        }
        if (_ride != null || _mantling || _deadTimer > 0) return false;
        // a bus door's button within reach, inside or out (#162), before anything else here
        if (TryDoorButton()) return true;
        // walking about in a vehicle: a seat, or the wheel (#162)
        if (Aboard) return TryShuttleHatch() || TryRequestStop() || TryDeckSeat();

        // the radio pointed at (#725): a tap switches it on or off, a hold opens its panel (play a
        // CD, burn one, pick it up); a VR hand gripping it opens the panel straight away
        if (Items.Highlight.Pointed is Items.RadioBody pointed && IsInstanceValid(pointed))
        {
            if (byHand) Items.RadioUi.Instance?.Open(pointed);
            else Items.RadioTap.Begin(Core.PlayerInput.InteractMount, () => Items.RadioTap.Toggle(pointed),
                () => Items.RadioUi.Instance?.Open(pointed),
                () => IsInstanceValid(pointed) && Items.Highlight.Pointed == pointed);
            return true;
        }

        // swimming beside a steamer's gangway: up its ladder onto the deck (#303)
        if (TryClimbAboard()) return true;
        // a building site crane's ladder or its remote's box (#618)
        if (TryCrane()) return true;
        // a Moon colony's airlock door: cycle it (#1941)
        if (World.Moon.ColonyAirlocks.TryUse(this)) return true;
        // an empty colony's terminal: its log's next page (#1944)
        if (World.Moon.ColonyTerminals.TryUse(this)) return true;

        // a slice of a birthday cake at hand (#1423)
        if (Occasions.Birthdays.BirthdayService.TryInteract(this)) return true;
        // a farm stand at hand, or a specialty buyer's weighbridge with its goods in the pack (#494)
        if (Farming.FarmSales.TryInteract(this)) return true;
        // a set-up telescope at hand (#1440): look through it
        if (Items.Telescopes.TryInteract(this)) return true;
        // Versteckis (#1268): an objective's hold; a prop opens no door and drives nothing
        if (Adventure.Versteckis.VersteckisManager.TryInteract(this)) return true;
        // a chest, a seal's stack or cowbell, a guide's burrow, a trial's post, an offering box (#1227)
        if (Adventure.Rewards.RewardWorld.TryInteract(this)) return true;
        // a summit cross, a telescope or a stamp post at hand (#1224): look out, or stamp
        if (Adventure.Places.PoiMarkers.TryInteract(this)) return true;
        // the stone of a festival's Steinstossen at hand (#1269): lift it
        if (Occasions.Festivals.SteinGame.TryInteract(this)) return true;
        // a free lane of a shooting range at hand (#2407): take it
        if (ShootingRange.RangeSession.TryInteract(this)) return true;
        // an errand giver at hand (#1267): talk to them
        if (Adventure.Errands.ErrandGivers.TryInteract(this)) return true;
        // a lost hiker at hand (#1339): talk to them, and they follow
        if (Adventure.Errands.WorldEvents.TryInteract(this)) return true;
        // the Älplerfest's flag ground (#1269): swing the flag
        if (Occasions.Festivals.Fahnen.FahnenGame.TryInteract(this)) return true;
        // the Désalpe's herd, alp sign or fair ring (#1269 part 7): dress a cow, start the drive, vote
        if (Occasions.Festivals.Desalpe.DesalpeGame.TryInteract(this)) return true;
        // the Christmas market's stalls and the Samichlaus (#1348): a taste, a ware, his bag
        if (Occasions.Festivals.Christmas.ChristmasGame.TryInteract(this)) return true;
        // Montreux Jazz (#1394): E at the stage-front rail marks the listener
        if (Occasions.Festivals.MontreuxJazz.JazzGame.TryInteract(this)) return true;
        // the Zibelemärit's stalls (#1373): a taste, a ware
        if (Occasions.Festivals.Zibelemaerit.ZibeleGame.TryInteract(this)) return true;
        // the Escalade's Marmite, soup pot and start line (#1351)
        if (Occasions.Festivals.Escalade.EscaladeGame.TryInteract(this)) return true;
        // the Fasnacht's Larven stall, Basel's Morgestraich lantern and the Guggenmusik stage (#1357)
        if (Occasions.Festivals.Fasnacht.FasnachtGame.TryInteract(this)) return true;
        // the Sechseläuten's pyre and Weibel (#1358)
        if (Occasions.Festivals.Sechselaeuten.SechseGame.TryInteract(this)) return true;
        // the furry convention's group walk: E at the lead's flag joins (#2342)
        if (Occasions.Festivals.Furcon.FurconWalkLead.TryInteract(this)) return true;
        // the Chalandamarz's Treichel stand and the ring on the march beat (#1356)
        if (Occasions.Festivals.Chalanda.ChalandaGame.TryInteract(this)) return true;
        // the 1 August's lampion stand, fireworks stand and walk post (#1355)
        if (Occasions.Festivals.August1.August1Game.TryInteract(this)) return true;
        // the festival ground's alphorn row (#1269): a seat in the song
        if (Occasions.Festivals.Horn.HornGround.TryInteract(this)) return true;
        // a loaded tipping trailer or combine tank at hand: a sack of it (#494)
        if (TryFarmTank()) return true;
        // the door (or the machine) you are at, worked precisely (#261): no more "whatever is in 3.5 m"
        if (TryVehicleAt()) return true;
        // a building site's skip or materials faced (#627): searched in the loot panel, before a door
        if (Loot.LootService.Instance?.TrySearchYard(this) == true) return true;

        // someone else's vehicle, being driven: a seat in it (#158), standing at it
        if (OnlineSeats && DrivenVehicleInReach(EnterReach) is { } driven)
        {
            PassengerService.Instance!.AskSeat(driven);
            return true;
        }
        // a building's door in reach beats the dance: music next door must not lock you out
        if (IsOnFloor() && Interiors.InteriorManager.Instance?.TryDoor(this) == true) return true;
        // another player looked at, on foot: challenge them to a fist fight, or take their challenge (#495)
        // the sawdust ring of the Älplerfest (#1269): the queue for a bout
        if (TryJoinRing()) return true;
        if (TryEngageFighter()) return true;
        // a concert's light desk (#885): its screen, at the front-of-house console, by hand too
        if (IsOnFloor() && Concert.ConcertDeskUi.TryOpen(this)) return true;
        // a stand's row (#885): sit down, by hand too (a VR grip), before music's dance
        if (TrySit()) return true;
        // linked to a friend (#1266): hold E at the rope to haul them up, tap E to let go
        if (!byHand && TryTogetherInteract()) return true;
        if (byHand) return false;
        // music heard here: E starts the dance; stopping works for as long as it lasts
        if (Items.RadioManager.Instance?.NearestMusic(GlobalPosition, Items.RadioManager.DanceRadius, heard: DanceId == 0) != null)
        {
            DanceId = DanceId == 0 ? 1 : 0;
            return true;
        }
        if (DanceId != 0) { DanceId = 0; return true; }
        return false;
    }

    /// <summary>
    /// E at a parked vehicle (#261): at a shut car door it opens that door; at an open one it gets
    /// in; at a machine without doors it gets on. False when there is none in reach.
    /// </summary>
    private bool TryVehicleAt()
    {
        if (Vehicles is not { } vehicles) return false;
        if (vehicles.Claiming) return true;   // already asked: wait for the answer
        if ((VehicleReach.Current ?? VehicleReach.Find(this)) is not { } aim || !IsInstanceValid(aim.Vehicle) || !vehicles.Enterable(aim.Vehicle))
            return false;
        if (aim.HasDoor && !aim.DoorOpen)
        {
            vehicles.ToggleDoor(aim.Vehicle, aim.Door);
            return true;
        }
        vehicles.Claim(aim.Vehicle, EnterVehicle);
        return true;
    }

    /// <summary>
    /// For the probes: E at a car, and E again when that only opened its door (#261), so "get in"
    /// stays one call. The second only follows an own car's door, which opens at once.
    /// </summary>
    public bool TryGetIn()
    {
        if (!TryInteract()) return false;
        if (_ride == null && Vehicles is { Claiming: false } && VehicleReach.Find(this) is { HasDoor: true, DoorOpen: true })
            TryInteract();
        return true;
    }

    /// <summary>Takes over a vehicle from the world: its position, heading, momentum and damage.</summary>
    /// <summary>The name of the vehicle got into (#837): it is parked under it again (a Battle Royale match's car stays the match's).</summary>
    private string _rideName = "";

    private void EnterVehicle(VehicleState state)
    {
        // where the driver stood: a parked train is driven from the cab they got in at (#2135)
        var standing = GlobalPosition;
        _rideName = state.Name;
        if (_sliding) EndSlide();
        // off the bus's deck and out of every deck now, not in the next _Process: a physics step in
        // between stood the bus just got into on its own parked deck, 0.7 m up, then on its roof (#323)
        if (Aboard) LeaveDeck(keepVelocity: false);
        ClearDecks();
        var at = Origin!.ToWorld(state.Position);
        GlobalPosition = at;
        // the record's heading and velocity are in GlobalPos's axes at its place: this world's here (#1503)
        state = state with
        {
            Yaw = Origin.Frame.WorldYawOfGrid(state.Position, state.Yaw),
            Velocity = Origin.Frame.WorldOfGrid(state.Position, state.Velocity),
        };
        Rotation = new Vector3(0, state.Yaw, 0);
        // the same car: its preset, its garage parts and whatever doors were left open come with it; the
        // driver's door opens to let them in, and once seated every door shuts (and stays shut:
        // nobody drives with a door open, see TryToggleCarDoor)
        ApplyRide(state.Kind, state.Velocity, state.Tuning, state.Setup);
        // where it stood, on its wheels: ApplyRide lifts a body that grew (a walker's 0.32 m to a
        // bus's 1.05), and the bus got into stood 0.73 m up for a frame, then dropped (#323). A craft
        // keeps the lift, it is what keeps one on a slope from reading its first step as a crash.
        if (_ride is not Flyer) GlobalPosition = at;
        if (HeavyCatalog.For(state.Kind) != null && state.CreateRide() is Truck train)
        {
            // the truck as it was left: its trailer, its angles, its doors and display, its load
            _ride = train;
            TrailerCode = train.TrailerCode;
            RefreshVisual(force: true);
        }
        // a parked train (#2135): its consist, back on its track, from the cab got in at
        if (state.Kind == RideKind.Train) ResumeTrain(state, standing);
        if (_ride is Car)
        {
            DoorsOpen = (byte)(state.DoorsOpen | Avatar.CarRig.DriverDoor);
            _shutDriverIn = 1f;
        }
        // the pickup's doors are a car's (#463): in through the driver's, which shuts behind
        if (_ride is Truck { CarDoors: true } pickup)
        {
            pickup.DoorsOpen = (byte)((state.DoorsOpen | Avatar.CarRig.DriverDoor) & 15);
            _shutDriverIn = 1f;
        }
        _flight.Control = state.Throttle;
        // a boat as it floated: its attitude (#302)
        if (_ride is Boat boarded && state.Angles != default) boarded.State.Attitude = Quaternion.FromEuler(state.Angles);
        // an airliner's gear, flaps, brakes and doors as they were left (#414)
        if (_ride is Airliner parked)
        {
            parked.UnpackFlags(state.Flags);
            // taken over in the air (#456): its attitude, flying, not a fresh one level on the ground
            if (state.Angles != default)
            {
                parked.Aloft(state.Angles, state.Velocity);
                parked.Begin(ref _flight, state.Velocity, state.Yaw);
                // nor the deck its pilot stood on as the ground under it: a belly scrape at once
                ClearFloorContact();
            }
            // the model was built before the flags: its doors, gear and flaps as left, not swinging there (#420)
            if (_visual is Avatar.AirlinerRig rig) rig.Snap(parked.Look(parked.State));
        }
        // airstairs at the height they were left, docked or not (#417)
        if (_ride is Airstairs stood) stood.UnpackFlags(state.Flags);
        // the forklift's forks where they were left, with what was on them (#583)
        if (_ride is Forklift parkedLift) parkedLift.UnpackFlags(state.Flags);
        if (_ride is Excavator parkedArm) parkedArm.UnpackFlags(state.Flags);
        if (_ride is WheelLoader parkedLoader) parkedLoader.UnpackFlags(state.Flags);
        if (_ride is CompactRoller parkedRoller) parkedRoller.UnpackFlags(state.Flags);
        if (_ride is MiniDumper parkedDumper) parkedDumper.UnpackFlags(state.Flags);
        if (_ride is Telehandler parkedBoom) parkedBoom.UnpackFlags(state.Flags);
        // a saucer's ramp and lamps as they were left (#861)
        if (_ride is Ufo parkedUfo) parkedUfo.UnpackFlags(state.Flags);
        // an e-bike's battery and mode as they were left (#1167)
        if (_ride is Bicycle parkedBike) parkedBike.UnpackFlags(state.Flags, state.Load);
        // the steamer's gangways as they were left (#303)
        if (_ride is Steamer berthed) berthed.DoorsOpen = (byte)(state.DoorsOpen & 3);
        EngineOn = true;
        VehicleHealth = state.Health;
        if (_ride is Car car)
        {
            car.Headlights = state.Headlights;
            car.RoofOpen = state.RoofOpen && car.HasSoftTop;
        }
        CarRadio = state.Radio;
        CarCd = state.Cd;
        _placed = true;
        // parked in a hold (#418): carried again from the spot it stands on, still tied down
        ResumeHold(state);
    }

    /// <summary>The vehicle as it is right now, to hand to the world.</summary>
    internal VehicleState CaptureVehicle(bool wrecked)
    {
        var heading = -GlobalTransform.Basis.Z with { Y = 0 };
        heading = heading.LengthSquared() > 1e-6f ? heading.Normalized() : Vector3.Forward;
        var hold = HoldPlace;
        var velocity = _ride is Flyer
            ? _flight.Velocity
            : _ride is Boat afloat ? afloat.State.Velocity
            // parked in a hold (#418): it stands still in the carrier, whatever the carrier does
            : hold.Key != "" ? Vector3.Zero
            : heading.Rotated(Vector3.Up, _motion.Slip) * _motion.Speed + Vector3.Up * Velocity.Y;
        // the heading and velocity in GlobalPos's axes at its place, as a record keeps them (#1503)
        var frame = Origin!.Frame;
        // a train's place on its track (#2135)
        var track = TrainPlace();
        return new VehicleState((RideKind)RideKindId, frame.ToGlobal(GlobalPosition),
            frame.GridYawOf(GlobalPosition, _ride is Flyer ? _flight.Yaw : Rotation.Y), frame.GridOfWorld(GlobalPosition, velocity),
            wrecked ? 0f : VehicleHealth, EngineOn && !wrecked, wrecked, _flight.Control, VehicleState.Now,
            Headlights: _ride is Car { Headlights: true }, RoofOpen: _ride is Car { RoofOpen: true },
            Tuning: TuningBits, DoorsOpen: wrecked ? (byte)0 : _ride is Steamer gangways ? gangways.DoorsOpen
                : _ride is Truck { CarDoors: true } pickupDoors ? pickupDoors.DoorsOpen : DoorsOpen, Setup: CarSetupId,
            Train: _ride is Truck t ? t.TrailerCode : 0,
            // a truck's joints; a boat's attitude (Euler, #302), so it is parked as it floated
            // an airliner left in the air (stood up from its seat): its attitude, or it is put down level (#456)
            Angles: _ride is Truck ta ? ta.Angles : _ride is Boat tilted ? new Basis(tilted.State.Attitude).GetEuler()
                : _ride is Airliner { State.OnGround: false } aloft ? aloft.State.Attitude.Orthonormalized().GetEuler() : default,
            Flags: _ride is Train railf ? railf.PackFlags() : _ride is Truck tf ? tf.PackFlags() & ~5 : _ride is Ufo uf ? uf.PackFlags() : _ride is Airliner af ? af.PackFlags() : _ride is Airstairs sf ? sf.PackFlags() : _ride is Forklift lf ? lf.PackFlags() : _ride is Excavator ef ? ef.PackFlags() : _ride is WheelLoader wf ? wf.PackFlags() : _ride is CompactRoller rf ? rf.PackFlags() : _ride is MiniDumper df ? df.PackFlags() : _ride is Telehandler hf ? hf.PackFlags() : _ride is Bicycle bf ? bf.PackFlags() : 0,
            Load: _ride is Truck tl ? tl.Load : _ride is Bicycle { Spec.Assist: not null } bl ? bl.Charge : 0.5f,
            Radio: wrecked ? 0 : CarRadio, Cd: wrecked ? "" : CarCd,
            Carrier: wrecked ? "" : hold.Key, CarrierSection: hold.Section, CarrierPos: hold.Pos, CarrierYaw: hold.Yaw,
            Name: _rideName, Track: track.Ids, TrackArc: track.Along);
    }

    /// <summary>
    /// Puts a preset (<see cref="CarSetups"/>) on the car being driven, at a standstill: the car is
    /// rebuilt from the catalog with it, garage parts, lights and roof kept. False when not in a car or moving.
    /// </summary>
    public bool SetCarSetup(int id)
    {
        id = CarSetups.Clamp(id);
        if (_ride is not Car old || CarCatalog.For(old.Kind) is null) return false;
        if (id == CarSetupId) return true;
        if (GroundSpeed > 2f) return false;
        var car = (Car)CarSetups.Ride(old.Kind, id, TuningBits)!;   // the garage parts stay on
        car.Headlights = old.Headlights;
        car.RoofOpen = old.RoofOpen;
        car.Bouncing = old.Bouncing;
        _ride = car;
        CarSetupId = id;
        RefreshVisual();
        return true;
    }

    /// <summary>
    /// The garage: puts these parts on the car being driven, at once (its live preview). The car is
    /// rebuilt from the catalog with them — new tyres are new tyres, wear and all.
    /// </summary>
    public void SetTuning(CarTuning tuning)
    {
        if (_ride is not Car car || CarCatalog.For(car.Kind) is not { } stock) return;
        _ride = new Car(CarSetups.For(CarSetupId).Apply(stock), tuning);   // over the preset (#40)
        TuningBits = tuning.Pack();
        RefreshVisual();
    }

    /// <summary>The garage parts on the car being driven; Stock when not in one.</summary>
    public CarTuning Tuning => _ride is Car car ? car.Tuning : default;

    /// <summary>
    /// G / pad X: works a car door without getting in: on foot beside a parked car, the door nearest
    /// you. Not from the seat — in a car the doors are shut. False when there is none in reach.
    /// </summary>
    public bool TryToggleCarDoor()
    {
        // G works a bus door's button as E does (#162)
        if (TryDoorButton()) return true;
        // the door you are at or looking at (#261), open or shut
        if (_ride != null || Vehicles is not { } vehicles || (VehicleReach.Current ?? VehicleReach.Find(this)) is not { HasDoor: true } aim)
            return false;
        vehicles.ToggleDoor(aim.Vehicle, aim.Door);
        return true;
    }

    /// <summary>How near the middle of a car door a VR hand must be to work it, m (#243).</summary>
    private const float HandDoorReach = 0.6f;

    /// <summary>
    /// A VR hand gripping a car door (#243): as <see cref="TryToggleCarDoor()"/>, but the door the
    /// hand is at, and only when the hand is really there.
    /// </summary>
    public bool TryToggleCarDoor(Vector3 hand)
    {
        if (_ride != null || Vehicles?.Nearest(GlobalPosition, VehicleManager.DoorReach) is not { Doors: { } rig } vehicle)
            return false;
        var (bit, distance) = rig.NearestDoor(hand);
        if (bit == 0 || distance > HandDoorReach) return false;
        Vehicles.ToggleDoor(vehicle, bit);
        return true;
    }

    /// <summary>
    /// Gets out, anywhere — including in the air. The vehicle stays in the world with its
    /// momentum; the player steps out beside the seat with the same momentum and a small push
    /// clear, so jumping out of a helicopter at altitude is a skydive, and Jump opens the suit.
    /// </summary>
    public void ExitVehicle()
    {
        if (_ride is not { IsVehicle: true } vehicle) return;
        // a train (#2135) is parked on its track, rail-locked, and only at a stand
        if (vehicle is Train train) { ParkTrain(train); return; }
        var state = CaptureVehicle(wrecked: false);
        var right = GlobalTransform.Basis.X with { Y = 0 };
        right = right.LengthSquared() > 1e-6f ? right.Normalized() : Vector3.Right;
        // a left-hand-drive cab: out of the left door
        if (vehicle.ExitLeft) right = -right;
        // clear of the whole machine — past the wing of a plane, not 2 m into it
        float side = Mathf.Max(vehicle.BodyRadius, vehicle.ParkedBox.Size.X * 0.5f) + BodyRadius + 0.5f;
        // beside the door, not the middle: a bus's front door is six metres ahead of it
        var door = vehicle.EntryPoint == Vector3.Zero ? Origin!.ToWorld(state.Position) : ToGlobal(new Vector3(0, 0, vehicle.EntryPoint.Z));
        bool grounded = IsOnFloor();
        var frame = GlobalTransform;
        // out of a car through the driver's door: it opens, and shuts behind (unless left open)
        if (vehicle is Car or Truck { CarDoors: true } && (state.DoorsOpen & Avatar.CarRig.DriverDoor) == 0)
            state = state with { DoorsOpen = (byte)(state.DoorsOpen | Avatar.CarRig.DriverDoor | VehicleState.DriverDoorShuts) };

        // a vehicle you can walk about in (#162): up from the seat into it, not out beside it
        var aisle = vehicle.Walkable ? AisleSpot(this, vehicle, SeatIndex) : null;

        // with people aboard (or sat in it driverless) it is not parked: it rolls on with them (#158)
        if (OnlineSeats && (SeatIndex > 0 || Riders.Any())) PassengerService.Instance!.HostLeaving(state);
        else Vehicles?.Park(state);
        SeatIndex = 0;
        // out of the hold's frame (#418): the parked vehicle stays carried, the driver walks
        if (InHoldRide && Aboard) LeaveHold();

        // the record's velocity is in GlobalPos's axes (#1503): this world's for the body
        var velocity = Origin!.Frame.WorldOfGrid(state.Position, state.Velocity);
        ApplyRide(RideKind.OnFoot, velocity + right * 2f);
        if (aisle is { } spot) StandIn(spot, velocity, (door, right, side, frame, vehicle));
        // down the ramp of a landed saucer (#861): at its foot, if that is clear
        else if (grounded && vehicle.ExitSpot is { } foot && ClearStandAt(frame * foot) is { } stand) GlobalPosition = stand;
        else GlobalPosition = FindExit(door, right, side, frame, vehicle, grounded);
        // over the side of a boat: onto a pier or jetty alongside (#377), else into the water beside
        // it, swimming (#302, #301)
        if (vehicle is Boat && aisle == null && !StepOntoPier(door, right, side))
            IntoWater(GlobalPosition, velocity with { Y = 0 } * 0.5f);
    }

    /// <summary>
    /// A clear spot beside the vehicle: its right, else its left, else behind or in front of it (a
    /// car in a garage one car wide), else on top. In the air there is nothing to stand on either
    /// side, so the right side it is. <paramref name="at"/> is the door the sides are taken from;
    /// behind, ahead and on top are the vehicle's own box in <paramref name="frame"/>, its node.
    /// </summary>
    private Vector3 FindExit(Vector3 at, Vector3 right, float side, Transform3D frame, Rideable? vehicle, bool grounded)
    {
        if (!grounded) return at + right * side;
        _standProbe ??= new CapsuleShape3D { Radius = BodyRadius - 0.03f, Height = StandHeight };
        var ahead = -frame.Basis.Z with { Y = 0 };
        ahead = ahead.LengthSquared() > 1e-6f ? ahead.Normalized() : Vector3.Forward;
        // from the box's middle, not the door: a bus's front door is 5.6 m ahead of its middle, and
        // "behind the door" was 1.3 m inside the bus (a tractor's, inside its cab)
        var (centre, size) = vehicle?.ParkedBox ?? (new Vector3(0, 1.35f, 0), new Vector3(2f, 2.7f, 4.8f));
        var middle = frame * (centre with { Y = 0 });
        float end = size.Z * 0.5f + BodyRadius + 0.3f;
        var over = middle + Vector3.Up * (centre.Y + size.Y * 0.5f + 0.1f);
        foreach (var raw in new[] { at + right * side, at - right * side, middle - ahead * end, middle + ahead * end, over })
        {
            // the vehicle just left is not in the physics yet (online the server spawns it), so a
            // spot inside it reads clear: the player was put there, then shoved onto its roof
            if (raw != over && InsideVehicle(raw, frame, vehicle)) continue;
            // on a slope the ground beside the seat is not at the seat's height: stand on it,
            // or the uphill side reads as blocked and the player is put on the vehicle's roof
            // (indoors, or in a tunnel, the terrain is overhead: the floor is at the seat's height)
            var candidate = raw;
            // in a tunnel, out beside the vehicle only within the bore: past its wall is the hill
            if (Terrain != null && Terrain.InTunnel(at) && !Terrain.InTunnel(raw)) continue;
            // (in a pit too, #619: the height queries answer the ground at its top)
            if (raw.Y <= at.Y + 0.01f && !Indoors && Terrain != null && !Terrain.InTunnel(raw) && !Terrain.InPit(raw) && Terrain.TryGetHeight(raw, out float g))
                candidate = raw with { Y = Mathf.Max(raw.Y, g) };
            var query = new PhysicsShapeQueryParameters3D
            {
                Shape = _standProbe,
                Transform = new Transform3D(Basis.Identity, candidate + Vector3.Up * (StandHeight * 0.5f + 0.1f)),
                CollisionMask = CollisionMask,
                Exclude = new Godot.Collections.Array<Rid> { GetRid() },
            };
            if (Space.IntersectShape(query, 1).Count == 0)
                return candidate + Vector3.Up * 0.1f;
        }
        return over + Vector3.Up * 0.2f;
    }

    /// <summary>
    /// The first solid surface under <paramref name="from"/> (within <paramref name="reach"/> m) with room for a standing
    /// body on it: a floor, a stair, a roof, the ground (#1244, leaving the fly camera). A surface with too little room
    /// over it (a table under a shelf, a ceiling's top) is passed through to the next one down. Null when there is none
    /// (no collision built there yet).
    /// </summary>
    public Vector3? StandingSpotBelow(Vector3 from, float reach = 400f)
    {
        _standProbe ??= new CapsuleShape3D { Radius = BodyRadius - 0.03f, Height = StandHeight };
        var space = Space;
        var exclude = new Godot.Collections.Array<Rid> { GetRid() };
        var start = from;
        var end = from + Vector3.Down * reach;
        for (int i = 0; i < 16; i++)
        {
            var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(start, end, CollisionMask, exclude));
            if (hit.Count == 0) return null;
            var at = (Vector3)hit["position"];
            if (((Vector3)hit["normal"]).Y > 0.6f)
            {
                var query = new PhysicsShapeQueryParameters3D
                {
                    Shape = _standProbe,
                    Transform = new Transform3D(Basis.Identity, at + Vector3.Up * (StandHeight * 0.5f + 0.1f)),
                    CollisionMask = CollisionMask,
                    Exclude = exclude,
                };
                if (space.IntersectShape(query, 1).Count == 0) return at + Vector3.Up * 0.05f;
            }
            start = at + Vector3.Down * 0.05f;
        }
        return null;
    }

    /// <summary>Whether a player standing at <paramref name="feet"/> would be in one of the vehicle's own boxes.</summary>
    private bool InsideVehicle(Vector3 feet, Transform3D frame, Rideable? vehicle)
    {
        if (vehicle == null) return false;
        var local = frame.AffineInverse() * feet;
        bool In(Transform3D pose, Vector3 centre, Vector3 size)
        {
            var p = pose.AffineInverse() * local - centre;
            return Mathf.Abs(p.X) < size.X * 0.5f + BodyRadius && Mathf.Abs(p.Z) < size.Z * 0.5f + BodyRadius
                && p.Y < size.Y * 0.5f && p.Y + StandHeight > -size.Y * 0.5f;
        }
        var (c, s) = vehicle.ParkedBox;
        if (In(Transform3D.Identity, c, s)) return true;
        foreach (var (pose, centre, size) in vehicle.ExtraBoxes())
            if (In(pose, centre, size)) return true;
        return false;
    }

    /// <summary>
    /// The vehicle is destroyed with the player in it: it goes up where it stands, and the player
    /// is thrown clear — the blast itself does the hurting (<see cref="OnBlast"/>).
    /// </summary>
    private void WreckVehicle()
    {
        var state = CaptureVehicle(wrecked: true);
        var velocity = Origin!.Frame.WorldOfGrid(state.Position, state.Velocity);   // this world's (#1503)
        var away = -velocity with { Y = 0 };
        away = away.LengthSquared() > 0.01f ? away.Normalized() : GlobalTransform.Basis.Z;

        Announced?.Invoke("WRECKED!", false);
        PlayerInput.Rumble(1f, 1f, 0.6f);
        ApplyRide(RideKind.OnFoot, velocity * 0.25f + away * 5f + Vector3.Up * 7f);
        GlobalPosition = Origin!.ToWorld(state.Position) + Vector3.Up * 1.5f + away * 1.5f;
        _stunTimer = 1.5f;
        _ejected = 2.0;
        // everyone aboard goes out with the driver
        if (OnlineSeats && (SeatIndex > 0 || Riders.Any())) PassengerService.Instance!.Wrecked(state.Velocity);
        SeatIndex = 0;
        Vehicles?.Park(state);
        if (Vehicles == null) Explosion.Spawn(GetParent(), Origin!.ToWorld(state.Position) + Vector3.Up);
    }

    // ------------------------------------------------------------------------------------
    // health
    // ------------------------------------------------------------------------------------

    public void TakeDamage(float amount) => TakeDamage(amount, 0, DamageCause.Other);

    /// <summary>
    /// Takes <paramref name="amount"/> of health. A weapon hit names its shooter
    /// (<paramref name="attacker"/>, a peer id) and is half soaked by <see cref="Armor"/> while it lasts.
    /// </summary>
    /// <summary>Who hurt this body last (an id, 0 for none) and when (simulation time): a bot turns towards it (#837).</summary>
    public long LastAttacker => _lastAttacker;
    public double LastAttackedAt => _lastAttackedAt;

    public void TakeDamage(float amount, long attacker, DamageCause cause)
    {
        if (amount <= 0 || _deadTimer > 0) return;
        // creative mode (#1002): nothing hurts; nor in a story cutscene (#2622)
        if (_creative || Spared) return;
        if (Downed)
        {
            HurtDowned(amount, attacker, cause);
            return;
        }
        if (cause == DamageCause.Weapon && Armor > 0)
        {
            float soaked = Mathf.Min(Armor, amount * 0.5f);
            Armor -= soaked;
            amount -= soaked;
        }
        // simulation time (#579): a hit and the kill it is credited for are both part of the
        // world, so the CreditSeconds window has to stretch with it
        double now = Core.GameClock.Now;
        if (attacker != 0)
        {
            _lastAttacker = attacker;
            _lastAttackedAt = now;
        }
        Health = Mathf.Max(0f, Health - amount);
        _sinceHurt = 0;
        Hurt?.Invoke(amount);
        if (!Npc) PlayerInput.Rumble(0.6f, Mathf.Clamp(amount / 40f, 0.2f, 1f), 0.25f);
        if (Health <= 0f)
        {
            long killer = now - _lastAttackedAt <= CreditSeconds ? _lastAttacker : 0;
            // a squad match: down, not out, while a team-mate stands (#475)
            if (TryGoDown(killer, cause)) return;
            Die();
            Died?.Invoke(killer, cause);
        }
    }

    /// <summary>Puts on a vest: armour back to full. False when it already is.</summary>
    public bool AddArmor(float amount)
    {
        if (amount <= 0 || _deadTimer > 0 || Downed || Armor >= MaxArmor - 0.01f) return false;
        Armor = Mathf.Min(MaxArmor, Armor + amount);
        return true;
    }

    /// <summary>
    /// Back in the game after <see cref="Eliminated"/> (a match ended): full health, no armour, at
    /// <paramref name="at"/>.
    /// </summary>
    public void Respawn(Vector3 at)
    {
        LeaveCoaster();
        Eliminated = false;
        _deadTimer = 0;
        _stunTimer = 0;
        Down = 0;
        BleedLeft = 0;
        Health = MaxHealth;
        Armor = 0;
        _lastAttacker = 0;
        GlobalPosition = at;
        Velocity = Vector3.Zero;
        RequestReplacement();
    }

    /// <summary>
    /// A round from a gun (<see cref="Combat.CombatManager"/>). A vehicle takes it for its
    /// occupant, and going to zero wrecks it with them inside; on foot or on equipment it is the
    /// player who is hit.
    /// </summary>
    public void ShotHit(float damage, long attacker = 0)
    {
        if (Spared) return;
        if (_ride is { IsVehicle: true })
        {
            VehicleHealth -= damage;
            if (VehicleHealth <= 0f) WreckVehicle();
            return;
        }
        TakeDamage(damage, attacker, DamageCause.Weapon);
    }

    /// <summary>
    /// A bird strike (<see cref="Birds.BirdLife"/>): damage like a round, and a big enough bird
    /// through the propeller or the rotor stops the engine — the plane then glides and the
    /// helicopter autorotates, exactly as if it had been switched off.
    /// </summary>
    public void BirdStrike(float damage, bool engineOut)
    {
        if (Spared) return;
        Shaken?.Invoke(Mathf.Clamp(damage / 40f, 0.15f, 1f));
        bool stop = engineOut && _ride is { HasEngine: true } && EngineOn;
        ShotHit(damage);
        if (stop && _ride is { HasEngine: true })
        {
            EngineOn = false;
            EngineToggled?.Invoke(false);
            Announced?.Invoke("BIRD STRIKE — ENGINE OUT", false);
        }
        // a tit on the windscreen is a thud, not an event worth a banner
        else if (damage >= 1f) Announced?.Invoke("BIRD STRIKE", false);
    }

    /// <summary>Down after losing all health, until revived a few seconds later.</summary>
    public bool KnockedOut => _deadTimer > 0;

    /// <summary>Restores health (food, water). Returns false when there was nothing to restore.</summary>
    public bool Heal(float amount)
    {
        if (amount <= 0 || _deadTimer > 0 || Downed || Health >= MaxHealth - 0.01f) return false;
        Health = Mathf.Min(MaxHealth, Health + amount);
        return true;
    }

    /// <summary>
    /// Knocked out: down for a few seconds, then back on your feet where you last stood safely.
    /// Not a reload — the world, the wrecks and whatever you left parked are all still there.
    /// </summary>
    private void Die()
    {
        if (_ride is { IsVehicle: true }) WreckVehicle();
        else if (_ride != null) ApplyRide(RideKind.OnFoot, Velocity);
        Down = 1;
        if (StayDown?.Invoke(this) == true)
        {
            // out of the match: never revived by the timer, only by Respawn
            Eliminated = true;
            Announced?.Invoke("ELIMINATED", false);
            _deadTimer = float.PositiveInfinity;
            _stunTimer = float.PositiveInfinity;
            return;
        }
        Announced?.Invoke("KNOCKED OUT", false);
        _deadTimer = 3.5f;
        _stunTimer = 3.5f;
    }

    private void Revive()
    {
        Down = 0;
        // knocked out while still tumbling from a crash (#214): up at the safe spot, not lying there
        if (Ragdolled) { EndRagdoll(); _stunTimer = 0.3f; }
        Health = MaxHealth;
        if (HasSafeHere) GlobalPosition = _lastSafe + Vector3.Up * 0.5f;
        Velocity = Vector3.Zero;
        RequestReplacement();
    }

    /// <summary>
    /// The origin moved (#185). The body has moved with it; these are the world positions it keeps
    /// besides: where to put it back down, and a mantle in progress. Directions turn with the frame.
    /// </summary>
    public void OnOriginShifted(Core.OriginShift shift)
    {
        _lastSafe = shift.Point(_lastSafe);
        _mantleFrom = shift.Point(_mantleFrom);
        _mantleRise = shift.Point(_mantleRise);
        _mantleTo = shift.Point(_mantleTo);
        _mantleForward = shift.Direction(_mantleForward);
        _camFwd = shift.Direction(_camFwd);
        Velocity = shift.Direction(Velocity);
        ShiftCameraState(shift);
        if (shift.Turns)
        {
            // an anchor frame's turn (#1430 H3): the headings kept as angles, and the flight state
            float yaw = shift.Yaw;
            _viewYaw += yaw;
            _flight.Velocity = shift.Direction(_flight.Velocity);
            _flight.Yaw += yaw;
            _flight.Attitude = shift.Transform.Basis * _flight.Attitude;
        }
        _ride?.OnOriginShifted(shift);
        ShiftDeck(shift);
        ShiftCrash(shift);
    }

    /// <summary>
    /// The cameras' eased world-space state (#1763), carried through the shift as the body is: the earth world's
    /// re-anchor lowers the world ~0.7 m at the camera (3 km out on the old tangent plane) and turns it 0.027°, under
    /// the snap distances these ease within, so a state left behind made the camera jump up and ease back down. The
    /// heights kept alone (the pivot's) are moved as the point above where the body was. <c>--reanchorcamcheck</c>.
    /// </summary>
    private void ShiftCameraState(Core.OriginShift shift)
    {
        // the body has moved already: where it was, in the old frame
        var was = shift.Inverse.Point(GlobalPosition);
        if (!float.IsNaN(_pivotY)) _pivotY = shift.Point(was with { Y = _pivotY }).Y;
        _leftFloorY = shift.Point(was with { Y = _leftFloorY }).Y;
        _auraCamPos = shift.Point(_auraCamPos);
        _fightCamPos = shift.Point(_fightCamPos);
        _fightCamRight = shift.Direction(_fightCamRight);
        _schwingCamPos = shift.Point(_schwingCamPos);
        _schwingCamRight = shift.Direction(_schwingCamRight);
        if (!float.IsNaN(_phoneSeen.Origin.X)) _phoneSeen = shift.Apply(_phoneSeen);
        _sitStand = shift.Point(_sitStand);
        if (_workLast is { } work) _workLast = shift.Point(work);
    }

    private void RememberSafe(Vector3 at)
    {
        // a lake bed is not a place to be put back on (#299)
        if (World.WaterField.IsUnderwater(at + Vector3.Up)) return;
        _lastSafe = at;
        _hasSafe = true;
        _safeSpace = InteriorKey;
    }

    /// <summary>
    /// A safe spot in the space the player is in now: one recorded inside a house is not a place
    /// to put someone who is outside (it is 3 km under the street), nor the reverse.
    /// </summary>
    private bool HasSafeHere => _hasSafe && _safeSpace == InteriorKey;

    /// <summary>Regeneration, the safe spot to wake up at, and the respawn countdown.</summary>
    private void TickHealth(float dt, bool onFloor)
    {
        if (_ejected > 0) _ejected -= dt;
        TickDowned(dt);
        _sinceHurt += dt;
        if (_sinceHurt > 6 && Health < MaxHealth && _deadTimer <= 0 && !Downed && Regenerates?.Invoke(this) != false)
            Health = Mathf.Min(MaxHealth, Health + 12f * dt);

        _safeTimer += dt;
        if (_safeTimer > 2 && _ride == null && onFloor && !_swimming && Health > 30f && _stunTimer <= 0
            && Velocity.LengthSquared() < 40f)
        {
            _safeTimer = 0;
            RememberSafe(GlobalPosition);
        }

        if (_deadTimer > 0)
        {
            _deadTimer -= dt;
            if (_deadTimer <= 0) Revive();
        }
    }

    /// <summary>Every explosion anywhere: this player decides what it cost them.</summary>
    private void OnBlast(Vector3 at)
    {
        if (Spared) return;   // an event: it reaches a body held still, too (#2622)
        float d = GlobalPosition.DistanceTo(at);
        if (d < Explosion.ShockRadius) Shaken?.Invoke(1f - d / Explosion.ShockRadius);
        if (d >= Explosion.DamageRadius) return;

        float t = 1f - d / Explosion.DamageRadius;
        if (_ride is { IsVehicle: true } && d > 2.5f)
        {
            // a vehicle takes the blast for its occupant, up to a point
            VehicleHealth -= 90f * t;
            if (VehicleHealth <= 0) WreckVehicle();
            return;
        }
        float damage = 75f * t;
        if (_ejected > 0) damage = Mathf.Min(damage, EjectBlastCap);
        TakeDamage(damage, 0, DamageCause.Blast);
        if (_ride == null)
        {
            var away = (GlobalPosition - at) with { Y = 0 };
            away = away.LengthSquared() > 0.01f ? away.Normalized() : Vector3.Forward;
            Velocity += (away * 7f + Vector3.Up * 5f) * t;
            _stunTimer = Mathf.Max(_stunTimer, 1.0f * t);
        }
    }

    /// <summary>
    /// Switches what the player is travelling as, with no checks — <see cref="SetRide"/> does
    /// those for the picker; a base jump and a canopy opening call this directly mid-air.
    /// </summary>
    /// <param name="tuning">Garage parts, for a car taken back from the world; 0 (stock) for a new one.</param>
    /// <param name="setup">A car's preset (<see cref="CarSetups"/>), likewise.</param>
    /// <summary>The local human rider, whose bike rides the hidden FTP test watches (#902): no NPC, bot or copy.</summary>
    private bool FtpRider => IsMultiplayerAuthority() && !Npc && !Bot && !Puppet && !NetProxy;

    private void ApplyRide(RideKind kind, Vector3 velocity, long tuning = 0, int setup = 0)
    {
        // off the bike: that ride is over, and the hidden FTP test reads it (#902)
        if (_ride is Bicycle && kind != RideKind.RoadBike && FtpRider) Trainer.FtpWatch.RideEnded();
        // back on foot: the vehicle it had got into is behind it (parked, wrecked, left), its name with it
        if (kind == RideKind.OnFoot) _rideName = "";
        // anything mounted ends a ragdoll (#214): the body is in the saddle now, not on the road
        if (kind != RideKind.OnFoot) EndRagdoll();
        // and the decks walked about on go at once, not at the next frame (#303): a steamer taken
        // from its own deck had its hull inside that deck's boxes for a physics step and was shot
        // into the sky by the solver
        if (kind != RideKind.OnFoot) LeaveDecksNow();
        LeaveWater();
        EndClimb();   // #1225: no climbing on any ride
        DropPhoneBackdrop();
        _ride = CarSetups.Ride(kind, CarSetups.Clamp(setup), tuning);
        // a truck or bus from the picker comes with the load chosen there
        if (_ride is Truck picked && !Mathf.IsEqualApprox(picked.Load, NextLoad)) _ride = new Truck(picked.Spec, 0, NextLoad);
        RideKindId = (int)kind;
        // the radio belongs to the vehicle: getting out leaves it tuned in the parked one
        CarRadio = 0;
        CarCd = "";
        // the parts and the doors belong to one car: changing car (the picker), getting out or a
        // wreck leaves them with that car
        // a board's stance (#922) rides in the same bits: the owner's setting, a remote copy's from its owner
        if (_ride is Snowboard board) board.Bits = IsMultiplayerAuthority() && !Npc && !Bot ? (Core.GameSettings.Current.Goofy ? 1 : 0) : tuning;
        TuningBits = _ride is Car car ? car.Tuning.Pack() : _ride is Snowboard stance ? stance.Bits : 0;
        CarSetupId = _ride is Car withSetup ? withSetup.Spec.SetupId : 0;
        DoorsOpen = 0;
        _shutDriverIn = 0f;
        ShowroomYaw = null;
        // a train's consist + 1 (#71) rides in the same field: it means a consist only while the kind is Train
        TrailerCode = _ride is Truck fresh ? fresh.TrailerCode : _ride is Train rail ? rail.Code : 0;
        if (_ride is not Train) TrackLegs = [];
        _truckPitch = _carPitch = _carRoll = 0f;
        // The pose travels with the kind, and each kind reads Anim its own way: left as it was, the
        // next update would hand a bike its rider's stride phase as a crank angle (seen: 0.93 rad).
        Anim = default;
        BodyPose = Transform3D.Identity;
        PoseKind = PoseStride;

        // Momentum carries across the change: freewheeling to a halt and stepping off should
        // leave you walking, not standing still, and the reverse is what makes a rolling start
        // off a slide feel continuous.
        float speed = MathX.FlatLength(velocity);
        _motion = new RideMotion { Speed = speed, Yaw = Rotation.Y, Lean = 0f };
        // Getting off, the view carries on looking where it was — the body's heading plus
        // whatever free look was held — rather than snapping to the bike's nose.
        if (kind == RideKind.OnFoot) _viewYaw = Rotation.Y + _lookYaw;
        if (_ride is Flyer flyer)
        {
            flyer.Begin(ref _flight, velocity, Rotation.Y);
            _camFwd = -GlobalTransform.Basis.Z;
            // the helicopter turns to the camera; start the camera where the nose already is.
            // The wingsuit keeps the look it was deployed with — it banks round to it — and the
            // view drops to the trim glide, so a level look does not flare the moment it opens.
            if (flyer is Wingsuit) _pitch = Mathf.Min(_pitch, -0.35f);
            else if (flyer.LookSteers) _viewYaw = Rotation.Y;
        }
        else _flight = default;
        if (_ride is Boat boat) BeginBoat(boat, velocity);
        // a craft skimming the ground must not be snapped onto it
        // a car stays on its wheels over a crest the way a suspension keeps it there; 0.5 m let every
        // Jura hump launch it for a second at 100 km/h, and a car in the air cannot steer
        // and a boat never: snapped, a hull in a metre of water sat on the bed
        FloorSnapLength = _ride switch { Flyer => 0.05f, Boat => 0f, Car or Motorbike or Truck => 1.2f, _ => 0.5f };

        // the body is the machine's size while in it — a helicopter is not a 0.3 m person
        if (_capsule != null && !_sliding)
        {
            float radius = _ride?.BodyRadius ?? BodyRadius;
            // A body that just grew starts partly inside a slope: lift it clear, and let it
            // settle before anything it touches counts as a crash (_settle). Without both, the
            // solver's shove out of the hillside read as a 20 m/s impact and wrecked a plane
            // the instant it was mounted.
            // (not a boat: its body's origin is its keel, afloat; a steamer taken from its deck rose 2.8 m and fell back in, #303)
            if (radius > _capsule.Radius + 0.05f && _ride is not Boat) GlobalPosition += Vector3.Up * (radius - _capsule.Radius);
            _capsule.Radius = radius;
            SetBodyHeight(_ride?.BodyHeight ?? StandHeight);
        }
        _settle = SettleTime;
        _shortfall = 0f;
        Velocity = velocity;
        _lookYaw = 0f;
        _turnLag = 0f;
        _airPitch = _airSpin = _rideAir = _bailTimer = 0f;
        _pivotY = float.NaN;

        RefreshVisual();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (UnitSport.Core.UiFocus.TextEntryActive) return;

        // the sword in the hand (#1371): the lock-on takes the middle button and R3 before the shoulder swap and the view switch
        if (SwordDrawn && IsMultiplayerAuthority() && !@event.IsEcho() && @event.IsActionPressed(PlayerInput.SwordLock))
        {
            SwordToggleLock();
            GetViewport().SetInputAsHandled();
            return;
        }

        // the other shoulder (#460): its own key, or R3 on a pad while a gun is shouldered
        if (_ride == null && !@event.IsEcho() && (@event.IsActionPressed(PlayerInput.SwapShoulder)
            || (GunAim && @event is InputEventJoypadButton && @event.IsActionPressed(PlayerInput.CameraToggle))))
        {
            SwapShoulder();
            GetViewport().SetInputAsHandled();
            return;
        }

        // the on-foot camera's zoom (#1149, #1369): the plain wheel, whatever else is held (Shift is sprint), = / -.
        // Not Alt + wheel (the hotbar's), not a wheel the held item owns (ItemController.WheelClaimed); a panel,
        // the quick wheel or the map hold UiFocus (above) or swallow the wheel themselves
        if (ZoomsView && (@event.IsActionPressed(PlayerInput.ViewZoomIn, true) || @event.IsActionPressed(PlayerInput.ViewZoomOut, true))
            && (@event is not InputEventMouseButton
                || (!PlayerInput.IsHotbarWheel(@event) && !UnitSport.Items.ItemController.WheelClaimed)))
        {
            ZoomView(@event.IsActionPressed(PlayerInput.ViewZoomIn, true) ? 1f : -1f);
            GetViewport().SetInputAsHandled();
            return;
        }
        // a pad's R3 on foot in third person: held, the right stick zooms (ApplyStickLook); let go
        // without zooming, it switches the view as it always did
        if (@event is InputEventJoypadButton && @event.IsAction(PlayerInput.CameraToggle) && !CraneWorking && (ZoomsView || _padZoomHeld))
        {
            if (@event.IsPressed()) { _padZoomHeld = true; _padZoomed = false; }
            else if (_padZoomHeld)
            {
                _padZoomHeld = false;
                if (!_padZoomed) ToggleView();
            }
            GetViewport().SetInputAsHandled();
            return;
        }

        // at a crane's controls the view switch is its hook camera (#618, WorkCrane); a prop keeps its lent view (#1268)
        if (@event.IsActionPressed(PlayerInput.CameraToggle) && !@event.IsEcho() && !CraneWorking && PropWalk?.Invoke(this) == null)
        {
            ToggleView();
            GetViewport().SetInputAsHandled();
            return;
        }

        // a passenger, or sat in one's own driverless vehicle: the driver's seat, if it is free (#158)
        if (@event.IsActionPressed(PlayerInput.TakeWheel) && !@event.IsEcho() && (RidingWith != 0 || SeatIndex > 0))
        {
            PassengerService.Instance?.AskWheel();
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed(PlayerInput.EngineToggle) && !@event.IsEcho() && SeatIndex == 0 && AirlinerEngines())
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        // in a train's cab the engine switch takes a timetabled trip, or ends it (#76 T3)
        if (@event.IsActionPressed(PlayerInput.EngineToggle) && !@event.IsEcho() && _ride is Train && SeatIndex == 0)
        {
            ServicePressed();
            GetViewport().SetInputAsHandled();
            return;
        }
        // on an e-bike the engine switch is the Bosch remote's mode button (#1167): Off, Eco, Tour, Sport, Turbo
        if (@event.IsActionPressed(PlayerInput.EngineToggle) && !@event.IsEcho() && _ride is Bicycle { Spec.Assist: not null } ebike && SeatIndex == 0)
        {
            ebike.CycleAssist();
            AssistChanged?.Invoke(ebike.Level);
            GetViewport().SetInputAsHandled();
            return;
        }
        // the saucer has no engine to switch: in Space Z is its cruise drive (#1851), as the shuttle's
        if (@event.IsActionPressed(PlayerInput.EngineToggle) && !@event.IsEcho() && _ride is Ufo { DriveAvailable: true } saucer && SeatIndex == 0)
        {
            Announced?.Invoke(saucer.DriveOn ? "Cruise drive off: a circular orbit" : "Cruise drive on: climb and descend set its speed", true);
            saucer.ToggleDrive();
            GetViewport().SetInputAsHandled();
            return;
        }
        if (@event.IsActionPressed(PlayerInput.EngineToggle) && !@event.IsEcho() && _ride is { HasEngine: true } && SeatIndex == 0)
        {
            EngineOn = !EngineOn;
            EngineToggled?.Invoke(EngineOn);
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_ride is Ufo && SeatIndex == 0 && HandleUfoInput(@event))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        // aboard a timetabled bus or tram (#2105 B2): the stop button, seated by the seat or standing at a pole, before any door
        if (@event.IsActionPressed(PlayerInput.RequestStop) && !@event.IsEcho() && TryRequestStop())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        // not consumed when there is no door: G held is also gathering
        if (@event.IsActionPressed(PlayerInput.CarDoor) && !@event.IsEcho() && TryToggleCarDoor())
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (HandleCruiseInput(@event))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_ride is Truck truck && HandleTruckInput(@event, truck))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_ride is Car car && HandleCarGearInput(@event, car))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_ride is Airliner airliner && HandleAirlinerInput(@event, airliner))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if (_ride is Steamer steamer && HandleSteamerInput(@event, steamer))
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        if ((@event.IsActionPressed(PlayerInput.RadioNext) || @event.IsActionPressed(PlayerInput.RadioPrev)) && !@event.IsEcho()
            && _ride != null && SeatIndex == 0 && HasCarRadio((RideKind)RideKindId))
        {
            CarCd = "";
            CarRadio = Audio.Live.Stations.Step(CarRadio, @event.IsActionPressed(PlayerInput.RadioNext) ? 1 : -1);
            CarRadioTuned?.Invoke(Audio.Live.Stations.Name(CarRadio));
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed(PlayerInput.LightsToggle) && !@event.IsEcho() && _ride is Car lit)
        {
            lit.Headlights = !lit.Headlights;
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event.IsActionPressed(PlayerInput.RoofToggle) && !@event.IsEcho() && _ride is Car { HasSoftTop: true } open)
        {
            open.RoofOpen = !open.RoofOpen;
            GetViewport().SetInputAsHandled();
            return;
        }

        // a mini dumper's skip (#614): the tipper's action, stopped
        if (@event.IsActionPressed(PlayerInput.Destination) && !@event.IsEcho() && _ride is MiniDumper dumper && SeatIndex == 0 && !Npc)
        {
            if (GroundSpeed >= 0.5f && !dumper.Tipped) Announced?.Invoke("Stop to tip the skip", false);
            else dumper.Tipped = !dumper.Tipped;
            GetViewport().SetInputAsHandled();
            return;
        }

        // the roof key also turns a telehandler's steering mode on: front, four-wheel, crab (#614)
        if (@event.IsActionPressed(PlayerInput.RoofToggle) && !@event.IsEcho() && _ride is Telehandler steered && SeatIndex == 0 && !Npc)
        {
            steered.NextMode();
            GetViewport().SetInputAsHandled();
            return;
        }

        // the same key pumps the hydraulics on a car that has them (#464)
        if (@event.IsActionPressed(PlayerInput.RoofToggle) && !@event.IsEcho() && _ride is Car { HasHydraulics: true } hopper)
        {
            hopper.Bouncing = !hopper.Bouncing;
            GetViewport().SetInputAsHandled();
            return;
        }

        if (@event is InputEventMouseMotion motion && !LookTaken && PlayerInput.IsLookMotion(motion))
        {
            // Mounted, the body's yaw belongs to the steering — a bicycle goes where it points,
            // and letting the mouse turn it would mean looking over your shoulder steered you
            // into the ditch. The mouse gets its own yaw, which recentres itself.
            float rate = 0.0022f * LookScale;
            _lookIdle = 0f;
            if (_ride != null && !LookSteersRide || RidingWith != 0)
                _lookYaw = Mathf.Clamp(_lookYaw - motion.Relative.X * rate, -2.4f, 2.4f);
            else
                _viewYaw -= motion.Relative.X * rate;

            _pitch = ClampPitch(_pitch - motion.Relative.Y * rate);
        }
    }

    /// <summary>
    /// Right-stick look. The same two outlets as the mouse — body yaw on foot, free-look yaw when
    /// mounted — but integrated as a rate per frame, because a stick is held, not flicked.
    /// </summary>
    private void ApplyStickLook(float dt)
    {
        // look behind (B, or a wheel button bound to it), mounted: held, the view turns round
        // (over the shoulder from a cockpit); let go, it is ahead again. Not in VR, where you
        // turn your head, nor under a canopy, whose free look banks it.
        bool behind = (_ride != null && !LookSteersRide || RidingWith != 0) && !XR.XrSession.Active
                      && _ride is not Flyer { LookBank: > 0f } && PlayerInput.Held(PlayerInput.LookBehind);
        if (behind)
        {
            _lookYaw = InCockpit ? 2.4f : Mathf.Pi;
            _lookIdle = 0f;
            _lookingBehind = true;
            return;
        }
        if (_lookingBehind)
        {
            _lookingBehind = false;
            _lookYaw = 0f;
        }

        // an excavator digging has the right stick for its boom and bucket (#611): the mouse still looks
        if (_ride is Excavator { Digging: true } or WheelLoader { Working: true } or Telehandler { Working: true }) return;
        // and a crane's operator hoists with it (#618)
        if (CraneWorking) return;
        var look = LookTaken ? Vector2.Zero : PlayerInput.LookRate;
        // R3 held (#1149): the stick's up and down are the zoom, its sides still turn the view
        if (_padZoomHeld)
        {
            if (Mathf.Abs(look.Y) > 0.1f)
            {
                ZoomView(-look.Y * dt * 1.6f);
                _padZoomed = true;
            }
            look.Y = 0f;
        }
        // on foot a steering wheel turns the view; mounted or seated it only steers
        if (_ride == null && RidingWith == 0) look.X += PlayerInput.WheelLookRate;
        look *= LookScale;
        if (look == Vector2.Zero) return;
        _lookIdle = 0f;

        if (_ride != null && !LookSteersRide || RidingWith != 0)
            _lookYaw = Mathf.Clamp(_lookYaw - look.X * dt, -2.4f, 2.4f);
        else
            _viewYaw -= look.X * dt;

        _pitch = ClampPitch(_pitch - look.Y * dt);
    }

    /// <summary>
    /// Straight up and down in first person; narrower in third, where looking steeply up puts
    /// the lens in the ground and steeply down puts it on top of your own head.
    /// </summary>
    private float ClampPitch(float pitch) => _ride is Flyer && !CreativeFlying
        ? Mathf.Clamp(pitch, -1.2f, 1.2f)
        // creative flight (#1002): no ground at the lens to keep it out of, straight up and down
        : CreativeFlying
        ? Mathf.Clamp(pitch, -Mathf.Pi / 2 + 0.01f, Mathf.Pi / 2 - 0.01f)
        : _ride is Flyer
        ? Mathf.Clamp(pitch, -1.2f, 1.2f)
        : InCockpit
        ? Mathf.Clamp(pitch, -0.9f, 0.7f)
        : _thirdPerson && _ride == null
        ? Mathf.Clamp(pitch, -1.25f, 0.9f)
        : Mathf.Clamp(pitch, -Mathf.Pi / 2 + 0.01f, Mathf.Pi / 2 - 0.01f);

    public override void _PhysicsProcess(double delta)
    {
        Bots.BodyProfiler.CountFrame();
        using var profile = Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Physics, Bot);
        using var water = World.WaterField.In(RegionTerrain);
        // the gravity of the body this one stands on (#2000: a server's Moon bots and their rovers, by its Earth's)
        using var gravity = Core.BodyGravity.For(Origin?.Body);
        if (_camera != null) KeepFinite();
        PhysicsStep(delta);
    }

    private void PhysicsStep(double delta)
    {
        if (Net.NetLink.Dropped(this)) return;   // freed with the link a frame later
        // held by the Battle Royale cargo plane (#207): it moves the body, nothing else does
        if (Carried())
        {
            // a ski lift (#912) carries a rider who is still on skis: the chase camera keeps following
            if (_lift != null && _ride != null) UpdateRideCamera((float)delta);
            return;
        }
        // drop onto the terrain surface once its height data is available
        if (!_placed && !Indoors)
        {
            // and its collision: the fly camera does not ask for one, so the tile this body
            // was dropped onto may have a mesh and no ground to stand on for a few frames
            // over water on the surface, never on a lake bed (#299)
            if (Terrain == null || !Terrain.TryGetSurface(GlobalPosition, out float g)
                || !Terrain.HasCollisionAt(GlobalPosition))
                return;
            // the lowest ground under the footprint: a body falling down a cliff, put down again when
            // the terrain changes, went back up on top of it from the wall's 1 m quad (#883)
            GlobalPosition = new Vector3(GlobalPosition.X, Mathf.Max(GlobalPosition.Y, LowestGroundUnder(g) + 1f), GlobalPosition.Z);
            _placed = true;
        }
        // a passenger is carried by the vehicle it sits in (#158)
        if (RidingWith != 0) { RideAlong(); return; }
        // seated on a stand (#885): the body stays put until it stands up
        if (SitPhysics()) return;
        // at a range's lane (#2407), the same
        if (RangePhysics((float)delta)) return;
        // aboard a walkable vehicle, or about to be (#162)
        using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Deck, Bot))
            if (_ride == null && DeckPhysics((float)delta)) return;
        // before any path runs, so none of them (mantle, a thrown-out NPC) can skip it
        using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Void, Bot))
            if (RescueFromVoid(delta)) return;

        float dt = (float)delta;
        // inside another player (a shared spawn): ease apart rather than be shoved out (#203)
        using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Separate, Bot)) SeparateFromPlayers(dt);
        // the sword in the hand (#1371, FootPlayer.Sword.cs): its machine, the dodge and lunge steps, a blow's push
        SwordStep(dt, IsOnFloor());
        var velocity = Velocity;
        bool onFloor = IsOnFloor();
        using (Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Health, Bot))
        {
            TickHealth(dt, onFloor);
            TickStamina(dt, onFloor);   // #1225, FootPlayer.Stamina.cs
            TickFarmFoot(dt);
            TickTogether(dt);   // #1266, FootPlayer.Together.cs: a held E at a friend or the rope
        }
        using var walkTime = Bots.BodyProfiler.Time(Bots.BodyProfiler.Slot.Walk, Bot);

        // limp after a crash (#214): the body goes where its hips are, so the replicated position follows the ragdoll
        if (_ragdoll != null)
        {
            Velocity = Vector3.Zero;
            GlobalPosition = _ragdoll.Pelvis;
            return;
        }

        // PlayerInput returns neutral while a text field has the keyboard, so typing in chat
        // does not walk the player around.
        if (_ride != null)
        {
            // tied down in a hold (#418, FootPlayer.Hold.cs): it goes where the carrier goes, nothing else
            if (HoldPhysics(dt)) return;
            if (_ride is Flyer flyer) FlyPhysics(dt, onFloor, flyer);
            else if (_ride is Boat boat) BoatPhysics(dt, boat);   // #302, FootPlayer.Boat.cs
            else if (_ride is Train train) TrainPhysics(dt, train);   // #71, FootPlayer.Train.cs: on the track, not the ground
            else RidePhysics(dt, onFloor);
            return;
        }

        // a vehicle into this body on foot (#751 playtest): knocked over, limp from the next step
        if (KnockedByVehicle(dt)) return;

        if (_mantling)
        {
            StepMantle(dt);
            return;
        }

        // floating aboard the shuttle in free fall (#1493, FootPlayer.ZeroG.cs)
        if (Aboard && ZeroGPhysics(dt)) return;

        // on a face (#1225, FootPlayer.Climb.cs)
        if (ClimbPhysics(dt, onFloor)) return;
        // in the water (#301, FootPlayer.Swim.cs)
        if (SwimPhysics(dt, onFloor)) return;
        // in a fist fight (#495, FootPlayer.Fight.cs)
        if (FightPhysics(dt, onFloor)) return;
        // in a Schwingen bout (#1269, FootPlayer.Schwing.cs)
        if (SchwingPhysics(dt, onFloor)) return;
        // in a UFO's tractor beam (#861, FootPlayer.Ufo.cs)
        if (BeamPhysics(dt, onFloor)) return;
        // in an aura battle (#907, FootPlayer.Aura.cs)
        if (AuraPhysics(dt, onFloor)) return;
        // flying in creative mode (#1002, FootPlayer.Creative.cs)
        if (CreativePhysics(dt, onFloor)) return;

        if (Npc && WalkControls == null)
        {
            // thrown out of its car: it only falls and stands until it gets back in
            Velocity = new Vector3(0, onFloor ? 0f : velocity.Y - Gravity * dt, 0);
            MoveAndSlide();
            return;
        }

        // an NPC or a bot reads no keys (#837): its walk comes from WalkControls, its jump and
        // crouch from FootActions
        bool keys = !Npc;
        var acts = keys ? default : FootActions?.Invoke() ?? default;
        var input = keys ? PlayerInput.Move : Vector2.Zero;
        // a steering wheel's pedals walk forward and back
        if (keys && input == Vector2.Zero) input.Y = PlayerInput.WheelWalk;
        if (_stunTimer > 0)
        {
            _stunTimer -= dt;
            input = Vector2.Zero;
        }

        bool sprintDown = keys && PlayerInput.Held(PlayerInput.Sprint);
        if (sprintDown && !_sprintHeld && PlayerInput.LastDevice == InputDevice.Gamepad) _sprintLatch = true;
        _sprintHeld = sprintDown;
        if (input.LengthSquared() < 0.09f) _sprintLatch = false;   // stick let go: back to a walk

        bool running = sprintDown || _sprintLatch;
        bool crouchHeld = keys ? PlayerInput.Held(PlayerInput.CrouchSlide) : acts.Crouch;
        // a sword in hand: the pad's B is the dodge (#1371), so the pad's crouch and slide wait until it is put away
        if (keys && SwordDrawn && PlayerInput.LastDevice == InputDevice.Gamepad) crouchHeld = false;
        // a prop (#1268): walks at its cap, never runs, jumps or slides (the Sprint key is its burst, PropWalk's answer)
        float? propWalk = PropWalk?.Invoke(this);
        if (propWalk != null) running = sprintDown = _sprintLatch = crouchHeld = false;

        // Wall jumps and slide entries need the *edge*, not the state: the ground jump below
        // polls, so holding Space bunny-hops, and a polled wall jump would rocket you up a
        // cliff one physics frame at a time.
        //
        // Ctrl is edge-triggered for a related reason found by measuring it: a spent slide
        // ends at ~2 m/s, the walk accelerates you back over the entry threshold in about a
        // second, and a held key starts the next one — so holding Ctrl became a permanent
        // 7 m/s crouch-run. A slide is one move; you re-press to take another.
        bool spaceDown = (keys ? PlayerInput.Held(PlayerInput.Jump) : acts.Jump) && propWalk == null;
        // the pad's A is the phone's while it is out (#1825): no jump (the keyboard's Space still jumps)
        if (keys && PhoneState is PhoneFoldedState or PhoneOpenState && PlayerInput.LastDevice == InputDevice.Gamepad) spaceDown = false;
        bool jumpPressed = spaceDown && !_jumpHeld;
        _jumpHeld = spaceDown;
        // downed (#475): a crawl, nothing more
        if (Downed) running = crouchHeld = spaceDown = jumpPressed = _sprintLatch = false;
        // the concert pogo's beat (#1150): the press is the QTE's, the dance does the jumping
        if (keys && JumpTaken) spaceDown = jumpPressed = false;

        bool crouchPressed = crouchHeld && !_crouchHeld;
        _crouchHeld = crouchHeld;

        // A stick asks for part of the speed: tilt it halfway and you amble. The direction stays
        // unit length for the climb and wall-jump maths that use it.
        float moveAmount = Mathf.Min(input.Length(), 1f);
        // relative to the view, which is the body in first person and the camera in third
        var view = new Basis(Vector3.Up, _viewYaw);
        var direction = (view * new Vector3(input.X, 0, input.Y)).Normalized();
        if (WalkControls?.Invoke() is { } walk)
        {
            moveAmount = Mathf.Min(walk.Wish.Length(), 1f);
            direction = moveAmount > 0.01f ? walk.Wish.Normalized() : Vector3.Zero;
            running = walk.Run;
        }
        // drunk (#1271): the intent lags and drifts, whatever made it
        if (Drunk is { } drunk)
        {
            var w = drunk.Walk(direction * moveAmount, dt);
            moveAmount = Mathf.Min(w.Length(), 1f);
            direction = moveAmount > 0.01f ? w.Normalized() : Vector3.Zero;
        }
        // holding hands or roped (#1266): the soft follow constraint, on the intent (a bot's too)
        if (Tethered?.Invoke((direction * moveAmount, running)) is { } tied)
        {
            moveAmount = Mathf.Min(tied.Wish.Length(), 1f);
            direction = moveAmount > 0.01f ? tied.Wish.Normalized() : Vector3.Zero;
            running = tied.Run;
        }
        if (_slideCooldown > 0) _slideCooldown -= dt;
        SprintIntent = running && moveAmount > 0.1f && onFloor;
        // sprinting in a fight costs stamina (#1225); out of one it is free. Empty or winded: a run is a walk
        if (running && moveAmount > 0.1f && onFloor && InCombat && !SpendStamina(StaminaKind.SprintCombat, dt)) running = false;

        // Remember the last usable wall, and the last jump press, for a moment each. Contact
        // and input almost never line up on the same physics frame otherwise.
        _jumpBuffer = jumpPressed ? JumpBufferTime : Mathf.Max(0f, _jumpBuffer - dt);
        _wallCoyote = Mathf.Max(0f, _wallCoyote - dt);
        if (IsOnWall())
        {
            var contact = GetWallNormal();
            var flatContact = new Vector3(contact.X, 0, contact.Z);
            if (Mathf.Abs(contact.Y) <= WallMaxNormalY && flatContact.LengthSquared() > 0.0001f)
            {
                _coyoteNormal = flatContact.Normalized();
                _wallCoyote = WallCoyoteTime;
            }
        }

        // --- mantle -----------------------------------------------------------------------
        // Pushing into a wall with a ledge in reach: in the air it pulls you up on its own (jump
        // at a wall and you climb it, which is what a player means by jumping at it); on the
        // ground it takes a jump press, or walking into every garden wall would vault it.
        _groundCoyote = onFloor ? GroundCoyoteTime : Mathf.Max(0f, _groundCoyote - dt);
        if (!_sliding && _wallCoyote > 0 && direction != Vector3.Zero
            && direction.Dot(-_coyoteNormal) > 0.5f && (!onFloor || jumpPressed)
            && TryBeginMantle(-_coyoteNormal, MathX.FlatLength(velocity)))
        {
            _jumpBuffer = 0;
            return;
        }

        // --- free climbing (#1225, FootPlayer.Climb.cs) ----------------------------------------
        // pushing into a climbable face grabs it (a low ledge still vaults, above); Space then climb-jumps
        if (TryBeginClimb(dt, direction, onFloor, acts.Climb)) { _jumpBuffer = 0; return; }

        // --- enter / leave the slide -------------------------------------------------
        float flatSpeed = MathX.FlatLength(velocity);

        if (!_sliding && crouchPressed && onFloor && _slideCooldown <= 0
            && flatSpeed >= SlideEntrySpeed)
        {
            BeginSlide(ref velocity, flatSpeed);
        }

        if (_sliding)
        {
            _slideTime += dt;

            // A slide is committed movement: you steer it, you do not drive it. Only the
            // downhill pull and friction change your speed, which is the whole point —
            // it is how a descent turns into distance.
            if (onFloor)
            {
                var n = GetFloorNormal();
                var downhill = new Vector3(n.X, 0, n.Z);   // horizontal part of the normal points downhill
                velocity.X += downhill.X * Gravity * dt;
                velocity.Z += downhill.Z * Gravity * dt;

                // lateral steering only, so you can carve round a rock without pumping speed
                var lateral = view.X * input.X;
                velocity.X += lateral.X * SlideSteer * dt;
                velocity.Z += lateral.Z * SlideSteer * dt;

                var flat = new Vector3(velocity.X, 0, velocity.Z);
                float sp = flat.Length();
                if (sp > 0.001f)
                {
                    sp = Mathf.Max(0f, sp - SlideFriction * dt);
                    flat = flat.Normalized() * sp;
                    velocity.X = flat.X;
                    velocity.Z = flat.Z;
                }
                flatSpeed = sp;
            }

            bool wantEnd = jumpPressed || !crouchHeld || !onFloor
                || flatSpeed < SlideMinSpeed || _slideTime > SlideMaxTime;

            // Ending needs headroom, so releasing Ctrl inside a culvert keeps you down
            // rather than shoving the capsule up through the roof. That also means you
            // cannot jump out of a slide you could not stand up in.
            if (wantEnd && EndSlide() && jumpPressed)
            {
                velocity.Y = JumpVelocity;   // horizontal momentum is kept: only Y changes
                Jumped?.Invoke();
            }
        }

        // too steep to stand on: no jumping up it, and it carries you down (below)
        var steepDown = Vector3.Zero;
        bool steep = onFloor && !_sliding && TooSteep(out steepDown);

        // --- gravity and the ordinary jump -------------------------------------------
        if (!onFloor)
        {
            velocity.Y -= Gravity * dt;
            _fallSpeed = Mathf.Max(_fallSpeed, -velocity.Y);

            // Base jump: Jump again while falling, with height under you, and the wingsuit opens.
            // Not against a wall (that is a wall jump) and not on the way up (that is a hop).
            if (jumpPressed && _wallCoyote <= 0 && velocity.Y < -3f && _groundCoyote <= 0
                && Terrain != null && Terrain.TryGetHeight(GlobalPosition, out float below)
                && GlobalPosition.Y - below > DeployClearance)
            {
                ApplyRide(RideKind.Wingsuit, velocity);
                Announced?.Invoke("WINGSUIT", true);
                return;
            }

            // just off an edge and not already rising from a jump: still a ground jump
            if (_groundCoyote > 0 && jumpPressed && velocity.Y <= 0.5f && !_sliding)
            {
                velocity.Y = JumpVelocity;
                _groundCoyote = 0;
                _jumpBuffer = 0;
                Jumped?.Invoke();
            }
            else if (_jumpBuffer > 0 && TryWallJump(ref velocity, direction)) _jumpBuffer = 0;
        }
        else
        {
            _wallJumps = 0;
            _lastWallNormal = Vector3.Zero;
            if (!_sliding && spaceDown && !steep)
            {
                // a friend's leg-up (#1266, Räuberleiter): a free climb-jump of 2.6 m, winded or not
                velocity.Y = jumpPressed && LegUp?.Invoke() == true ? Mathf.Sqrt(2f * Gravity * Adventure.Together.TogetherService.LegUpHeight) : JumpVelocity;
                _groundCoyote = 0;
                // a held Space re-jumps on every landing; each is a jump worth hearing
                Jumped?.Invoke();
                _jumpBuffer = 0;   // spent here, so it cannot also fire a wall jump on the way up
            }
        }

        // --- ordinary walking / running ----------------------------------------------
        if (!_sliding)
        {
            // an admin's /movespeed (#1485) is in RunSpeed and WalkSpeed already
            float speed = Downed ? CrawlSpeed * SpeedFactor * moveAmount
                : propWalk is float cap ? cap * SpeedFactor * moveAmount
                : (running ? RunSpeed : WalkSpeed) * moveAmount * WadePace(running);   // wading (#380)

            // climbing costs speed: scale by how much of the move is uphill
            if (onFloor && direction != Vector3.Zero)
            {
                var floorNormal = GetFloorNormal();
                float climb = -direction.Dot(new Vector3(floorNormal.X, 0, floorNormal.Z));
                if (climb > 0)
                    speed *= Mathf.Lerp(1f, MaxClimbSlowdown, Mathf.Clamp(climb * 1.6f, 0f, 1f));
            }

            var flat = new Vector3(velocity.X, 0, velocity.Z);
            float sp = flat.Length();

            if (steep)
            {
                // it carries you down; the input only steers across it, never up
                var across = new Vector3(-steepDown.Z, 0, steepDown.X).Normalized();
                float steer = direction.Dot(across) * moveAmount;
                flat += (steepDown * Gravity + across * steer * SlideSteer) * dt;
                if (flat.Length() > SteepSlideMax) flat = flat.Normalized() * SteepSlideMax;
                velocity.X = flat.X;
                velocity.Z = flat.Z;
            }
            else if (!onFloor && sp > RunSpeed * 1.05f)
            {
                // Airborne above running pace means a slide launch or a wall jump is in
                // flight. Steering it must not brake it, or every launch dies in the first
                // half second and the moves are pointless. Speed bleeds back to RunSpeed on
                // its own, so this adds distance, never a new top speed.
                if (direction != Vector3.Zero)
                    flat = (flat.Normalized() + direction * AirSteer * dt).Normalized() * sp;
                sp = Mathf.MoveToward(sp, RunSpeed, AirDrag * dt);
                flat = flat.Normalized() * sp;
                velocity.X = flat.X;
                velocity.Z = flat.Z;
            }
            else
            {
                // ease into the target velocity rather than snapping, so starts and stops read
                // a faster /movespeed (#1485) gets there as quickly as a normal start
                float accel = (onFloor ? 12f : 2.5f) * Mathf.Max(1f, SpeedFactor);
                velocity.X = Mathf.MoveToward(velocity.X, direction.X * speed, accel * dt);
                velocity.Z = Mathf.MoveToward(velocity.Z, direction.Z * speed, accel * dt);
            }
        }

        // roped (#1266): a fall is caught at the rope's length round a partner who stands
        if (!onFloor && RopeHold?.Invoke(velocity, dt) is { Held: true } rope)
        {
            velocity = rope.Velocity;
            _fallSpeed = 0f;
        }
        Velocity = velocity;
        // an open doorway: let through the building's shell to the sill, then carried across it
        var interiors = Interiors.InteriorManager.Instance;
        var before = GlobalPosition;
        interiors?.BeforeMove(this);
        MoveAndSlide();
        interiors?.AfterMove(this, before);

        // wedged in the air between steep faces (a crevice in the 1 m ground, #883): held where it
        // is, so no fall builds up, and none is owed as a landing on the way out
        if (!IsOnFloor() && Velocity.Y < -1f && GetSlideCollisionCount() > 1 && GlobalPosition.Y > before.Y - 0.005f)
        {
            Velocity = Velocity with { Y = 0f };
            _fallSpeed = 0f;
        }

        // a slide that ran into a wall has no speed left to give
        if (_sliding && MathX.FlatLength(Velocity) < SlideMinSpeed * 0.5f)
            EndSlide();

        if (_thirdPerson) FaceTravel(dt, direction);
        UpdateCameraFeel(dt, running, onFloor);
    }

    /// <summary>
    /// Whether the floor under the feet is too steep to stand on (#883), and which way is down it:
    /// the horizontal part of the facet's normal, the sine of its slope long. Both the facet and,
    /// on the terrain, the ground's slope over ±<see cref="SteepReachM"/> must be past
    /// <see cref="StandMaxDeg"/>: one steep facet in a hillside does not slide you, and neither does
    /// a cliff beside flat ground (the average alone carried a body off a cliff's top edge). Anywhere
    /// else (a roof, a rock, a prop: the feet well off the drawn ground) the facet alone.
    /// </summary>
    private bool TooSteep(out Vector3 downhill)
    {
        var n = GetFloorNormal();
        downhill = new Vector3(n.X, 0, n.Z);
        if (n.Y >= SteepNormalY) return false;
        // a deck's slopes are its stairs and ladders, built to be climbed (the shuttle's is 59°, #1493): only the floor's limit
        if (Aboard) return false;
        var p = GlobalPosition;
        float r = SteepReachM;
        if (Terrain != null && Terrain.TryGetHeight(p, out float g) && Mathf.Abs(p.Y - g) < 0.6f
            && Terrain.TryGetHeight(p + new Vector3(r, 0, 0), out float east)
            && Terrain.TryGetHeight(p - new Vector3(r, 0, 0), out float west)
            && Terrain.TryGetHeight(p + new Vector3(0, 0, r), out float south)
            && Terrain.TryGetHeight(p - new Vector3(0, 0, r), out float north))
            return new Vector3((west - east) / (2 * r), 1f, (north - south) / (2 * r)).Normalized().Y < SteepNormalY;
        return true;
    }

    private float _footDrop;
    /// <summary>How far the drawn figure is lowered under the body on a slope (<see cref="SlopeDrop"/>).</summary>
    public float FootDrop => _footDrop;
    private const float MaxFootDrop = 0.3f;

    /// <summary>
    /// How far a body standing on the terrain floats over it by its capsule's round bottom: r(1/cos - 1)
    /// for the drawn ground's slope across the feet (±0.5 m), so every peer finds the same from the
    /// replicated position. Nothing off the terrain (a roof, a deck: the body well off the drawn ground).
    /// </summary>
    private float SlopeDrop()
    {
        if (Terrain == null || Net.NetworkManager.DedicatedServer) return 0f;
        var p = GlobalPosition;
        const float d = 0.5f;
        if (!Terrain.TryGetHeight(p, out float g) || Mathf.Abs(p.Y - g) > 0.6f
            || !Terrain.TryGetHeight(p + new Vector3(d, 0, 0), out float east)
            || !Terrain.TryGetHeight(p - new Vector3(d, 0, 0), out float west)
            || !Terrain.TryGetHeight(p + new Vector3(0, 0, d), out float south)
            || !Terrain.TryGetHeight(p - new Vector3(0, 0, d), out float north)) return 0f;
        float ny = new Vector3((west - east) / (2 * d), 1f, (north - south) / (2 * d)).Normalized().Y;
        return Mathf.Min(BodyRadius * (1f / ny - 1f), MaxFootDrop);
    }

    private static readonly float SteepNormalY = Mathf.Cos(Mathf.DegToRad(StandMaxDeg));

    /// <summary>
    /// Looks for a ledge in front: open air above it at reach height, a walkable top between
    /// <see cref="MantleMin"/> and <see cref="MantleMax"/> above the feet, and room to stand on
    /// it. Starts the pull-up when all three hold.
    /// </summary>
    private bool TryBeginMantle(Vector3 forward, float speed, float beyond = 0.45f)
    {
        var space = Space;
        var exclude = new Godot.Collections.Array<Rid> { GetRid() };
        var feet = GlobalPosition;
        float reach = MantleMax + 0.25f;

        // nothing in the way at the height the hands reach over, or it is a wall, not a ledge
        var high = feet + Vector3.Up * reach;
        var over = high + forward * (BodyRadius + beyond);
        if (space.IntersectRay(PhysicsRayQueryParameters3D.Create(high, over, CollisionMask, exclude)).Count > 0)
            return false;

        // down onto the top
        var hit = space.IntersectRay(PhysicsRayQueryParameters3D.Create(
            over, over - Vector3.Up * (reach - MantleMin + 0.05f), CollisionMask, exclude));
        if (hit.Count == 0) return false;
        var top = hit["position"].AsVector3();
        if (hit["normal"].AsVector3().Y < 0.7f) return false;   // a slope, not something to stand on
        float height = top.Y - feet.Y;
        if (height < MantleMin || height > MantleMax) return false;

        // standing room once up there
        _standProbe ??= new CapsuleShape3D { Radius = BodyRadius - 0.03f, Height = StandHeight };
        var room = new PhysicsShapeQueryParameters3D
        {
            Shape = _standProbe,
            Transform = new Transform3D(Basis.Identity, top + Vector3.Up * (StandHeight * 0.5f + 0.06f)),
            CollisionMask = CollisionMask,
            Exclude = exclude,
        };
        if (space.IntersectShape(room, 1).Count > 0) return false;

        // and a clear way there: the pull-up moves the body directly, so nothing else stops it.
        // Under a low ceiling (a car in a garage, a wall up to a room's ceiling) the rays above
        // start on its far side and take its top for a ledge: this sweep meets its underside.
        var rise = new Vector3(feet.X, top.Y + 0.08f, feet.Z);
        var to = top + forward * 0.3f + Vector3.Up * 0.05f;
        if (!ClearSweep(space, feet + Vector3.Up * 0.3f, rise, exclude)
            || !ClearSweep(space, rise, to, exclude))
            return false;

        _mantling = true;
        _mantleT = 0;
        _mantleForward = forward;
        _mantleFrom = feet;
        _mantleRise = rise;
        _mantleTo = to;
        _mantleExitSpeed = Mathf.Max(speed, 2.5f);
        Velocity = Vector3.Zero;
        Mantled?.Invoke();
        return true;
    }

    /// <summary>
    /// Whether a standing body (radius shaved 3 cm, clear of the face it is pressed against)
    /// moves from feet at <paramref name="from"/> to feet at <paramref name="to"/> without
    /// touching anything. The start is tested on its own: a cast ignores what it starts inside.
    /// </summary>
    private bool ClearSweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to,
        Godot.Collections.Array<Rid> exclude)
    {
        _standProbe ??= new CapsuleShape3D { Radius = BodyRadius - 0.03f, Height = StandHeight };
        var sweep = new PhysicsShapeQueryParameters3D
        {
            Shape = _standProbe,
            Transform = new Transform3D(Basis.Identity, from + Vector3.Up * (StandHeight * 0.5f + 0.03f)),
            CollisionMask = CollisionMask,
            Exclude = exclude,
        };
        if (space.IntersectShape(sweep, 1).Count > 0) return false;
        sweep.Motion = to - from;
        return space.CastMotion(sweep)[0] >= 1f;
    }

    /// <summary>
    /// The pull-up itself: straight up the face, then over the lip. Moved directly rather than
    /// through the solver: the capsule is pressed against the very wall it is climbing, which is
    /// exactly the contact MoveAndSlide exists to stop it passing.
    /// </summary>
    private void StepMantle(float dt)
    {
        _mantleT += dt / MantleTime;
        float t = Mathf.Min(_mantleT, 1f);
        const float split = 0.6f;
        GlobalPosition = t < split
            ? _mantleFrom.Lerp(_mantleRise, Smooth(t / split))
            : _mantleRise.Lerp(_mantleTo, Smooth((t - split) / (1 - split)));
        Velocity = Vector3.Zero;

        if (_thirdPerson) FaceTravel(dt, _mantleForward);
        UpdateCameraFeel(dt, false, false);

        if (_mantleT >= 1f)
        {
            _mantling = false;
            // step off the top still moving, so a mantle mid-run keeps the run going
            Velocity = _mantleForward * _mantleExitSpeed;
        }

        static float Smooth(float x) => x * x * (3 - 2 * x);
    }

    /// <summary>
    /// Third person: the body turns to face where it is going. Toward the input while there is
    /// some, so a turn starts the moment the stick moves rather than once the velocity has
    /// caught up; toward the velocity otherwise (a slide, a wall-jump launch); and it holds its
    /// heading standing still rather than spinning back to the camera.
    /// </summary>
    private void FaceTravel(float dt, Vector3 moveDirection)
    {
        // winding up a throw: square up to where the view points, whatever the feet do
        // swinging the sword, or locked on to a target (#1371): face where the blow goes
        if (SwordFaceYaw is { } swordYaw)
        {
            Rotation = new Vector3(0, SwordFaceSnap ? swordYaw : Mathf.LerpAngle(Rotation.Y, swordYaw, MathX.Damp(26f, dt)), 0);
            return;
        }
        if (_throwBlend > 0.05f || SquareToView)
        {
            Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, _viewYaw, MathX.Damp(18f, dt)), 0);
            return;
        }
        var flat = new Vector3(Velocity.X, 0, Velocity.Z);
        Vector3 facing;
        if (!_sliding && moveDirection.LengthSquared() > 0.01f) facing = moveDirection;
        else if (flat.LengthSquared() > 0.25f) facing = flat.Normalized();
        else return;

        // -Z is forward for a node, so the yaw that points it along 'facing'
        float target = Mathf.Atan2(-facing.X, -facing.Z);
        // a little slower airborne: you can steer a jump, not pirouette in it
        float rate = IsOnFloor() ? BodyTurnRate : BodyTurnRate * 0.4f;
        Rotation = new Vector3(0, Mathf.LerpAngle(Rotation.Y, target, MathX.Damp(rate, dt)), 0);
    }

    /// <summary>
    /// Outdoors with no terrain height known here, below this nothing is ground: the lowest in
    /// Switzerland is 193 m, and interiors are at <see cref="Interiors.InteriorManager.InteriorBaseY"/>.
    /// </summary>
    private const float VoidY = -500f;
    /// <summary>This far under an interior's ground floor, the player has fallen through it.</summary>
    private const float InteriorFallDepth = 10f;

    /// <summary>
    /// Safety net for a player who glitched through the world, on foot, mounted or flying:
    /// <list type="bullet">
    /// <item>outdoors, more than 2 m under the terrain, not inside a tunnel bore and with no floor
    /// under them (a ramp the road blend cut into the ground): straight up onto it;</item>
    /// <item>outdoors, far below any ground and no height known here (the tile has not streamed, or
    /// there is no data): back to the last safe spot outside, or held here until the ground arrives;</item>
    /// <item>indoors, under the interior's floor: back where they last stood in it.</item>
    /// </list>
    /// Every rescue is a teleport (<see cref="RequestReplacement"/>): stopped, no fall charged, and
    /// put down on the ground by the placement pass. True when it moved the player.
    /// </summary>
    private string? _floorPlan;
    private WorldOrigin? _floorOrigin;
    private float _floorY = Interiors.InteriorManager.InteriorBaseY;
    private int _floorAge;

    /// <summary>
    /// The ground floor of the interior this body is in, as a world Y in its own frame (#2503). InteriorBaseY is a height
    /// over sea level, and a world Y is one only in the flat frame: a server region's ENU frame on the Earth (#1513) has
    /// its zero at its anchor's height, so a London bot stood 370 m "under" -3000 m and was rescued in place every frame.
    /// Worked out when the plan or the frame changes, and every 60 physics frames (a frame re-anchors in place);
    /// InteriorBaseY while the plan is not known here.
    /// </summary>
    private float InteriorFloorY()
    {
        var origin = Origin;
        if (InteriorKey == _floorPlan && ReferenceEquals(origin, _floorOrigin) && ++_floorAge < 60) return _floorY;
        (_floorPlan, _floorOrigin, _floorAge) = (InteriorKey, origin, 0);
        _floorY = Interiors.InteriorManager.Instance?.FloorYOf(this) ?? Interiors.InteriorManager.InteriorBaseY;
        return _floorY;
    }

    private bool RescueFromVoid(double delta)
    {
        _sinceSnapWarning += delta;
        // down a hidden crevasse (#1372): ten metres under the ground on purpose, the slot's own collision holds the body
        if (InCrevasse) return false;
        // creative flight through walls (#1002) goes into hills on purpose: back up once it lands
        if (CreativeFlying && GameSettings.Current.CreativeNoclip) return false;
        // a train (#71) runs through its tunnels under the ground: the track holds it
        if (_ride is Train) return false;
        Vector3 to;
        if (Indoors)
        {
            if (GlobalPosition.Y > InteriorFloorY() - InteriorFallDepth) return false;
            if (HasSafeHere) to = _lastSafe + Vector3.Up * 0.5f;
            else
            {
                // nowhere known in here: out to the street above, and down onto it
                Interiors.InteriorManager.Instance?.Leave(this);
                InteriorKey = null;
                to = GlobalPosition with { Y = 0f };
            }
        }
        else if (Terrain != null && Terrain.TryGetHeight(GlobalPosition, out float ground))
        {
            if (GlobalPosition.Y >= ground - 2f || GlobalPosition.Y >= LowestGroundUnder(ground) - 2f || Terrain.InTunnel(GlobalPosition)
                || Terrain.InPit(GlobalPosition)
                || Terrain.FloorBelow(this, GlobalPosition, GetRid())) return false;
            // back up on the ground, or on the water where there is some: never on a lake bed (#299)
            to = GlobalPosition with { Y = (Terrain.TryGetSurface(GlobalPosition, out float surface) ? surface : ground) + 1f };
        }
        else
        {
            // the void's depth is Switzerland's (#1850): another body's ground goes kilometres under its reference (Mars'
            // Hellas 7.6 km), and its own ground (IBodyGround) catches a fall through it in the branch above
            if (GlobalPosition.Y > VoidY || Origin is { Body: not BodyId.Earth }) return false;
            // nor in Space (#1982): no ground near, and world Y is only the anchor's there. In the deep-space frame the origin
            // stands half a threshold under the camera and is moved once a frame, so a craft driven down at thousands of
            // km/s starts a frame's second physics tick (30 fps) far under it, and was "rescued" to its last safe spot: the
            // Moon it took off from, 69,000 km away, on the way home
            if (Origin is { } frame && CelestialBody.Earth.SpaceRegime(true, frame.AltitudeOf(GlobalPosition))) return false;
            to = HasSafeHere ? _lastSafe + Vector3.Up * 0.5f : GlobalPosition with { Y = 0f };
        }

        if (_sinceSnapWarning > 2)
        {
            _sinceSnapWarning = 0;
            GD.Print($"[player] {Name} fell through the world at {GlobalPosition.Round()}{(Indoors ? " indoors" : "")}, back to {to.Round()}"
                + (Terrain != null && Terrain.TryGetHeight(GlobalPosition, out float gh) ? $" (ground {gh:F1}, in a tunnel: {Terrain.InTunnel(GlobalPosition)}, y {GlobalPosition.Y:F2})" : ""));
        }
        RequestReplacement();
        _flight.Velocity = Vector3.Zero;
        GlobalPosition = to;
        // indoors the placement pass stands down: this is where the player stays
        if (Indoors) _placed = true;
        return true;
    }

    /// <summary>
    /// The lowest drawn ground under the body's footprint (#883). At the foot of a cliff the capsule's
    /// side rests on the ground while its centre stands over the wall's 1 m quad, metres above the
    /// feet: read there alone, the ground called a body standing on it fallen through the world and
    /// put it on top of the cliff. (<see cref="ChunkManager.FloorBelow"/> misses it too: its ray
    /// starts inside the wall.)
    /// </summary>
    private float LowestGroundUnder(float atCentre)
    {
        const float r = BodyRadius + 0.2f;
        float low = atCentre;
        var p = GlobalPosition;
        ReadOnlySpan<Vector3> around = [new(r, 0, 0), new(-r, 0, 0), new(0, 0, r), new(0, 0, -r)];
        foreach (var d in around)
            if (Terrain!.TryGetHeight(p + d, out float g)) low = Mathf.Min(low, g);
        return low;
    }

    /// <summary>
    /// One physics step on a vehicle. Gravity, terrain following and collision stay here — they
    /// are properties of the body, not of the bicycle — while the vehicle decides only how fast
    /// it is going and which way it points.
    /// </summary>
    /// <summary>
    /// One physics step flying. The craft owns the velocity; the body only carries it through
    /// the world and reports what it hit. The capsule stays upright and turns with the heading —
    /// the attitude (pitch, bank, the prone wingsuit) is all in the visual.
    /// </summary>
    private void FlyPhysics(float dt, bool onFloor, Flyer flyer)
    {
        if (FlyerIntoWater(flyer)) return;
        // an NPC or a bot reads no keys (#837): it flies through FlyControls. A dedicated server has no
        // input actions at all, and every read logs an error with its backtrace (seen: 60-400 ms frames)
        bool keys = !Npc;
        bool typing = keys && UiFocus.TextEntryActive;
        // analog through the input map: any pad, and the VR triggers (#436); 0 while typing (Blocked)
        float tr = keys ? PlayerInput.Strength(PlayerInput.TriggerRight) : 0f;
        float tl = keys ? PlayerInput.Strength(PlayerInput.TriggerLeft) : 0f;
        bool jumpDown = keys && PlayerInput.Held(PlayerInput.Jump);
        bool action = jumpDown && !_jumpHeld;
        _jumpHeld = jumpDown;
        bool downHeld = keys && PlayerInput.Held(PlayerInput.CrouchSlide);

        // a wingsuit or canopy also leans toward where the free look points (#207)
        var stick = keys ? PlayerInput.Move : Vector2.Zero;
        if (flyer.LookBank > 0f && !typing && !onFloor)
            stick.X = Mathf.Clamp(stick.X - Mathf.Clamp(_lookYaw / 0.8f, -1f, 1f) * flyer.LookBank, -1f, 1f);

        var input = FlyControls?.Invoke() ?? new FlightInput(
            Stick: stick,
            Up: Mathf.Max(jumpDown ? 1f : 0f, tr),
            Down: Mathf.Max(downHeld ? 1f : 0f, tl),
            LeverUp: Mathf.Max(keys && PlayerInput.Held(PlayerInput.Sprint) ? 1f : 0f, tr),
            LeverDown: Mathf.Max(downHeld ? 1f : 0f, tl),
            Action: action,
            Effort: keys && PlayerInput.Held(PlayerInput.TuckBoost),
            ViewYaw: _viewYaw,
            Engine: EngineOn || !flyer.HasEngine,
            ViewPitch: _pitch,
            Brake: jumpDown ? 1f : 0f,
            Boost: keys && (PlayerInput.Held(PlayerInput.Sprint) || PlayerInput.Held(PlayerInput.Boost)),
            Hatch: TakeUfoPress(UfoPressHatch),
            Beam: TakeUfoPress(UfoPressBeam),
            Lights: TakeUfoPress(UfoPressLights));

        Clearance = Terrain != null && Terrain.TryGetHeight(GlobalPosition, out float ground)
            ? GlobalPosition.Y - ground : 999f;
        // no origin (the flat test world): its Y is the height, so a climb still thins the air and an autopilot sees it
        float altitude = Origin is { } here ? (float)here.ToGlobal(GlobalPosition).Alt : GlobalPosition.Y;

        if (flyer is Pigeon) PigeonStep(input, dt);
        if (flyer is Ufo saucer) UfoStep(saucer);
        if (flyer is ISpacecraft { Space: { } space }) SpaceStep(space);
        if (flyer is Airliner trimmed)
            trimmed.TrimHeld = typing || !keys ? 0f : PlayerInput.Strength(PlayerInput.TrimNoseUp) - PlayerInput.Strength(PlayerInput.TrimNoseDown);
        if (flyer is Airliner padded) AirlinerPadHold(dt, padded);
        // the air itself (#1225, World/AirLiftField): thermals, ridge lift, a campfire's updraft; the own flyer only
        var air = Vector3.Zero;
        if (!Npc && !flyer.IsVehicle && flyer is Canopy or Wingsuit or Pigeon)
        {
            World.AirLiftField.Use(Terrain, Origin);
            air = World.AirLiftField.AirAt(GlobalPosition);
        }
        AirNow = air;
        // a pigeon's wings are muscles: flapping spends stamina, empty it glides (#1225)
        if (flyer is Pigeon bird)
        {
            bool flapping = input.Up > 0.5f && Pigeon.ModeOf(_flight) == PigeonFlight.Mode.Air;
            bird.MayFlap = !flapping || SpendStamina(input.Effort ? StaminaKind.PigeonFlapBoost : StaminaKind.PigeonFlap, dt);
        }
        var ev = flyer.Fly(input, new FlightEnv(onFloor, Clearance, altitude, air), dt, ref _flight);
        // a game mode's fence (#485: a Battle Royale's zone, while gliding): no flying out of it
        if (ev == FlightEvent.None && FlightFence?.Invoke(this, _flight.Velocity) is { } fenced) _flight.Velocity = fenced;
        // an airliner's hard landing or belly scrape: the airframe pays for it (#414)
        if (flyer is Airliner hurt && hurt.TakeDamage() is > 0f and var damage)
        {
            VehicleHealth -= damage;
            Impacted?.Invoke(Mathf.Min(4f + damage * 0.2f, 14f));
            if (VehicleHealth <= 0f) ev = FlightEvent.Crashed;
        }
        Rotation = new Vector3(0, _flight.Yaw, 0);
        // a carrier (#418): the vehicles driven into its hold, or up its ramp, are not in its hull's way
        if (HasHolds(flyer)) IgnoreGuests();

        if (ev == FlightEvent.None)
        {
            Velocity = _flight.Velocity;
            MoveAndSlide();

            // What the world took off the craft. A landing takes the vertical part, a wall the
            // rest; past the craft's limit that is a crash, below it the craft slides on.
            var real = GetRealVelocity();
            var lost = _flight.Velocity - real;
            // touching down onto a floor is not an impact: only its horizontal part counts,
            // plus a hard vertical arrival
            float impact = IsOnFloor()
                ? Mathf.Max(MathX.FlatLength(lost), -_flight.Velocity.Y - 6f)
                : lost.Length();
            // an airliner judges its own touchdowns (AirlinerFlight.Touchdown); at 65 m/s the step that
            // meets the runway stops short and reads as a 6 m/s knock. On the floor only a wall counts.
            if (flyer is Airliner && IsOnFloor()) impact = IsOnWall() ? MathX.FlatLength(lost) : 0f;
            if (_settle > 0f)
            {
                _settle -= dt;
                // take the ground's word for the motion, but not the solver's shove
                if (real.Length() <= _flight.Velocity.Length() + 0.5f) _flight.Velocity = real;
                Velocity = _flight.Velocity;
            }
            else if (impact > flyer.CrashSpeed)
            {
                ev = FlightEvent.Crashed;
                // what a bot's craft met (#837: bots crashing in the air during a big drop)
                if (Bot)
                {
                    var hit = GetSlideCollisionCount() > 0 && GetSlideCollision(0).GetCollider() is Node n ? $"{n.Name} ({n.GetClass()}, under {n.GetParent()?.Name})" : "nothing";
                    GD.Print(FormattableString.Invariant($"[bots] {Name} crashed into {hit} at {impact:F1} m/s, {GlobalPosition.Y:F0} m, floor {IsOnFloor()}"));
                }
            }
            else
            {
                // knocks below a crash still dent a vehicle, and enough of them finish it
                if (flyer.IsVehicle && impact > 4f)
                {
                    VehicleHealth -= (impact - 4f) * 10f;
                    Impacted?.Invoke(impact);
                    if (VehicleHealth <= 0f) ev = FlightEvent.Crashed;
                }
                if (lost.LengthSquared() > 4f) _flight.Velocity = real;
            }
        }

        switch (ev)
        {
            case FlightEvent.OpenCanopy:
                ApplyRide(RideKind.Parachute, _flight.Velocity);
                Announced?.Invoke("CANOPY", true);
                return;
            case FlightEvent.CutAway:
                ApplyRide(RideKind.Wingsuit, _flight.Velocity);
                Announced?.Invoke("WINGSUIT", true);
                return;
            case FlightEvent.Landed:
                ApplyRide(RideKind.OnFoot, _flight.Velocity with { Y = 0 } * 0.3f);
                Landed?.Invoke(2f);
                return;
            case FlightEvent.Crashed:
                Crash(flyer);
                return;
        }

        if (_visual != null) flyer.Pose(_visual, _flight.Yaw, _flight);
        if (_visual is Avatar.AirlinerRig { Cockpit: { } deck })
        {
            // the pilot in the captain's seat (#421): no head of one's own in the lens, no body either if asked
            deck.PilotShown = SeatIndex == 0;
            deck.Velocity = _flight.Velocity;
            deck.View = !InCockpit ? Avatar.CockpitView.Outside
                : Core.GameSettings.Current.CockpitBody ? Avatar.CockpitView.Body : Avatar.CockpitView.Bare;
            if (deck.PaletteKey != (OutfitBits ^ FursuitKey.GetHashCode(), RiderIndex())) { deck.PaletteKey = (OutfitBits ^ FursuitKey.GetHashCode(), RiderIndex()); deck.Palette = FigurePalette(RiderIndex()); }
        }
        UpdateFlightCamera(dt, flyer);
    }

    /// <summary>
    /// A crash: the craft is gone and the pilot is on foot where it came down, dazed for a
    /// moment. Not a respawn — the world is the same one, and walking away from a wreck is a
    /// better story than a reload.
    /// </summary>
    private void Crash(Flyer flyer)
    {
        float speed = _flight.Velocity.Length();
        if (flyer.IsVehicle)
        {
            Impacted?.Invoke(Mathf.Max(speed, 8f));
            WreckVehicle();
            return;
        }
        // a pigeon goes up in feathers and the player walks out of them unhurt, dazed (#519)
        if (flyer is Pigeon) Birds.BirdLife.Instance?.PlayerSplat(GlobalPosition, _flight.Velocity);
        // a wingsuit into the ground is the pilot hitting it, not a machine
        else TakeDamage((speed - 8f) * 3.5f, 0, DamageCause.Crash);
        Impacted?.Invoke(Mathf.Max(speed, 8f));
        Announced?.Invoke(flyer is Wingsuit or Pigeon ? "SPLAT!" : "CRASH!", false);
        if (!Npc) PlayerInput.Rumble(1f, 1f, 0.5f);
        ApplyRide(RideKind.OnFoot, Vector3.Zero);
        _stunTimer = 1.5f;
    }

    /// <summary>
    /// Chase camera for a craft: behind the nose (or the heading, for level craft), eased so it
    /// swings after a turn rather than being welded to it, pulled in when terrain is in the way.
    /// </summary>
    private void UpdateFlightCamera(float dt, Flyer flyer)
    {
        if (_camera == null) return;
        if (flyer is Pigeon pigeon && PigeonEye(dt, pigeon)) return;
        // an airliner's flight deck (#421): the captain's eye, as a car's cockpit
        if (InCockpit && _visual is Avatar.AirlinerRig jet)
        {
            _lookIdle += dt;
            UpdateCockpitCamera(jet.EyeFrame, dt);
            return;
        }

        Vector3 fwd;
        if (flyer.LookSteers)
        {
            // the helicopter and wingsuit cameras are the look itself; the craft chases it (the
            // wingsuit's full pitch: its look pitch is its glide, so the view is down the path)
            float pitch = flyer is Wingsuit ? _pitch : _pitch * 0.8f;
            fwd = new Basis(Vector3.Up, _viewYaw) * new Basis(Vector3.Right, pitch) * Vector3.Forward;
        }
        else
        {
            _lookIdle += dt;
            // a look that banks the craft (canopies) comes straight back, or a flick would be a long turn
            if (flyer.LookBank > 0f || _lookIdle > ChaseRecentreDelay) _lookYaw = Mathf.MoveToward(_lookYaw, 0f, 1.2f * dt);
            var nose = flyer.CameraForward(_flight);
            _camFwd = _camFwd.Lerp(nose, MathX.Damp(3.5f, dt));
            if (_camFwd.LengthSquared() < 1e-4f) _camFwd = nose;
            _camFwd = _camFwd.Normalized();
            // free look orbits around the craft, and pitch looks up and down on top of it
            fwd = new Basis(Vector3.Up, _lookYaw) * _camFwd;
            var side = fwd.Cross(Vector3.Up);
            if (side.LengthSquared() > 1e-4f)
                fwd = new Basis(side.Normalized(), _pitch * 0.6f) * fwd;
        }
        fwd = fwd.Normalized();

        var pivot = GlobalPosition + Vector3.Up * flyer.CameraPivot;
        var wanted = pivot - fwd * flyer.CameraDistance + Vector3.Up * flyer.CameraHeight;

        float want = 1f;
        var hit = _camRay.Cast(Space, pivot, wanted, CameraMask, SelfExclude);
        if (hit.Count > 0)
        {
            float span = Mathf.Max(0.01f, (wanted - pivot).Length());
            want = Mathf.Clamp(((hit["position"].AsVector3() - pivot).Length() - 0.4f) / span, 0.1f, 1f);
        }
        _chaseBlend = want < _chaseBlend ? want : Mathf.Lerp(_chaseBlend, want, MathX.Damp(4f, dt));
        var eye = pivot.Lerp(wanted, _chaseBlend);

        var look = pivot + fwd * 8f - eye;
        _camera.GlobalTransform = new Transform3D(
            Flyer.Orient(look, Vector3.Up, new Basis(Vector3.Up, _flight.Yaw) * Vector3.Forward), eye);

        float t = Mathf.Clamp(_flight.Velocity.Length() / flyer.FovSpeed, 0f, 1f);
        _camera.Fov = Mathf.Lerp(_camera.Fov, Mathf.Lerp(flyer.BaseFov, flyer.MaxFov, t * t),
            MathX.Damp(3f, dt));
    }

    /// <summary>The slipstream this vehicle rode last step, 0..<see cref="RideGround.MaxDraft"/>.</summary>
    public float Draft { get; private set; }

    /// <summary>
    /// Every other player on something, where it is and how it moves (a remote's replicated
    /// velocity): this tick's <see cref="PlayerSnapshot"/> into one reused list (#221).
    /// </summary>
    private List<(Vector3, Vector3)> OtherVehicles()
    {
        _otherVehicles.Clear();
        foreach (var s in PlayerSnapshot.Of(GetTree()))
            if (s.Player != this && s.Ride != RideKind.OnFoot)
                _otherVehicles.Add((s.Pos, s.Vel));
        return _otherVehicles;
    }
    private readonly List<(Vector3, Vector3)> _otherVehicles = new();

    /// <summary>The controls of a ground ride this step: a script's (<see cref="RideControls"/>), else the pedals, stick and wheel.</summary>
    private RideInput RideInputNow()
    {
        // a script or a bot drives: no stick read (a dedicated server has no input actions, and a bot's
        // drive printed four InputMap errors with their stacks every physics frame, #1006)
        if (RideControls is { } scripted) return scripted();
        var stick = PlayerInput.Move;
        return new RideInput(
            Throttle: Mathf.Max(PlayerInput.Strength(PlayerInput.Throttle), Mathf.Max(0f, -stick.Y)),
            Brake: Mathf.Max(PlayerInput.Strength(PlayerInput.Brake), Mathf.Max(0f, stick.Y)),
            Steer: SteerInput(),
            Effort: PlayerInput.Held(PlayerInput.TuckBoost),
            // Space is a hop on a bike and the handbrake in a car, as is a wheel's lever
            Handbrake: _ride is { CanHop: false } && (PlayerInput.Held(PlayerInput.Jump) || PlayerInput.WheelHandbrake > 0.5f),
            WheelAngle: _ride is { WheelLock: > 0f } wheeled ? PlayerInput.WheelAngle(wheeled.WheelLock) : float.NaN);
    }

    private void RidePhysics(float dt, bool onFloor)
    {
        // a bus: people walking in it or up to its doors are not in its hull's way (#162)
        IgnoreGuests();
        // in water deeper than it wades, the water has it (#299): afloat, then going down
        if (WaterPhysics(dt)) return;
        // Triggers are analog, and the vehicles already take 0..1: half a trigger is half the
        // watts. Pushing the stick forward or back does the same, for anyone who expects it to.
        var stick = RideControls == null ? PlayerInput.Move : Vector2.Zero;
        var input = RideInputNow();

        // skiing with the body in VR (#186): lean, pole and tuck on top of the sticks
        // on a board (#922) the lean and the crouch; it has no poles to push with
        if (_ride is SnowRide && XR.XrSession.Active && RideControls == null)
            input = input with
            {
                Steer = Mathf.Clamp(input.Steer + XR.XrSession.SkiSteer, -1f, 1f),
                Throttle = _ride is Skis ? Mathf.Max(input.Throttle, XR.XrSession.SkiPole) : input.Throttle,
                Effort = input.Effort || XR.XrSession.SkiTuck,
            };
        // VR hands on the steering wheel (#243): the wheel's angle, as a real wheel's (#68)
        if (_ride is { WheelLock: > 0f } && XR.XrSession.Active && RideControls == null && !float.IsNaN(XR.XrSession.WheelAngle))
            input = input with { WheelAngle = XR.XrSession.WheelAngle };
        // drunk (#1271): the same lag and noise whatever made the input (keys, pad, wheel, VR hands)
        if (Drunk is { } drunk) input = drunk.Ride(input, dt);

        // nobody at the wheel (the driver jumped out, #158): no pedal, the wheel let go
        if (SeatIndex != 0) input = new RideInput(0f, 0f, 0f, false);

        // After a bail the rider is on the ground, not riding: no drive, no steering.
        if (_bailTimer > 0)
        {
            _bailTimer -= dt;
            input = new RideInput(0f, 1f, 0f, false);
        }
        // the speed regulator's pedals on top of the driver's
        input = CruiseStep(input, dt);

        // Tricks: hold the trick button in the air and the stick flips and spins instead of
        // steering. Let go and whatever rotation is left eases to the nearest whole turn, so a
        // trick released a touch early still lands; the landing grades whatever is left.
        if (!onFloor)
        {
            _rideAir += dt;
            if (_rideAir > 0.15f && !Npc && PlayerInput.Held(PlayerInput.Trick) && !ShouldersShift)
            {
                _airPitch += stick.Y * FlipRate * dt;     // stick forward: nose down, a front flip
                _airSpin -= stick.X * SpinRate * dt;      // stick right: clockwise from above
                input = input with { Steer = 0f };
            }
            else
            {
                _airPitch = Mathf.MoveToward(_airPitch, NearestTurn(_airPitch), SettleRate * dt);
                _airSpin = Mathf.MoveToward(_airSpin, NearestTurn(_airSpin), SettleRate * dt);
            }
        }

        // The gradient the vehicle feels is the one along its own path, not the steepness of
        // the ground: a road that contours a mountainside is level to ride even though the
        // hillside it crosses is at 60%. Using the terrain slope directly would charge a rider
        // for every traverse.
        var normal = onFloor ? GetFloorNormal() : Vector3.Up;
        var heading = -GlobalTransform.Basis.Z with { Y = 0 };
        heading = heading.LengthSquared() > 1e-6f ? heading.Normalized() : Vector3.Forward;

        float grade = onFloor
            ? -(heading.X * normal.X + heading.Z * normal.Z) / Mathf.Max(normal.Y, 0.15f)
            : 0f;

        // a motorbike's or a car's grip depends on what is under it (cached lookup: road, else cover).
        // Not for a stock race NPC car: its racing line is planned on tarmac grip and may put two
        // wheels on the verge. An NPC given a preset (#40) races on the ground it is built for.
        var surface = (_ride is Motorbike or Truck or SnowRide or Bicycle || _ride is Car && (!Npc || CarSetupId != 0)) && Terrain != null
            ? Audio.Surfaces.At(Terrain, GlobalPosition, Indoors, this) : Audio.Surface.Asphalt;
        // an occasion's snow (Christmas, 1 November to 31 December) is a look and a ski slope (#899), not
        // ice under every tyre: wheels grip the ground under it (#1590; a car could not climb a freighter's ramp)
        if (surface == Audio.Surface.Snow && _ride is not SnowRide && World.DayNight.OccasionSnow > 0.5f && Terrain != null)
            surface = Audio.Surfaces.Beneath(Terrain, GlobalPosition, this);
        // a tow behind another vehicle: less air to push (cars and motorbikes read it)
        Draft = onFloor && _ride is Car or Motorbike or Truck && _motion.Speed > 10f
            ? RideGround.DraftBehind(GlobalPosition, heading.Rotated(Vector3.Up, _motion.Slip), OtherVehicles())
            // a wheel to follow (#1124): close in, and from riding speed
            : onFloor && _ride is Bicycle && _motion.Speed > 4f ? RideGround.WheelDraftBehind(GlobalPosition, heading, OtherVehicles()) : 0f;
        if (_ride is Truck driving) PrepareTruck(driving);
        else if (_ride is Car shifting) PrepareCar(shifting);
        var ground = new RideGround(onFloor, grade, surface, Draft);
        // the air thins with height: the same watts go ~6% faster over the Grimsel than in Bern (#1124)
        if (_ride is Bicycle) ground = ground with { Altitude = Origin is { } sea ? (float)sea.ToGlobal(GlobalPosition).Alt : GlobalPosition.Y };
        if (_ride is SnowRide)
        {
            LookAtSnow(onFloor);
            // gravity down the fall line, along and across the skis (#899)
            var (along, across) = onFloor ? SkiDynamics.Slope(normal.X, normal.Y, normal.Z, heading.X, heading.Z) : (0f, 0f);
            ground = ground with { SnowFriction = _snowFriction, SnowGrip = _snowGrip, SlopeAlong = along, SlopeAcross = across };
        }
        else Slope = null;
        _ride!.Step(input, ground, dt, ref _motion);
        // the hidden FTP test (#902) listens to the local rider's pedals
        if (_ride is Bicycle pedalled && FtpRider) Trainer.FtpWatch.Sample(pedalled.LastWatts, pedalled.PowerMeasured, dt);
        // riding switch turns the rider round on every screen (#922)
        if (_ride is Snowboard ridden && TuningBits != ridden.Bits) TuningBits = ridden.Bits;
        // a wheelie taken over the top (#410): the bike goes on its back, the rider off it
        if (_ride is Motorbike { LoopedOut: true })
        {
            ThrowFromVehicle(_motion.Speed, loopOut: true);
            return;
        }
        if (_ride is Truck driven && AfterTruckStep(driven)) return;
        if (_ride is Car shifted) AfterCarStep(shifted);
        // airstairs let go by an aircraft's door line up with it and raise the platform (#417)
        if (_ride is Airstairs stairs) DockStairs(stairs, input, dt);
        // the forklift's mast runs while a paddle is held (#583)
        if (_ride is Forklift lifting) WorkMast(lifting);
        // the excavator's arm runs while its levers are held, in dig mode (#611)
        if (_ride is Excavator digging) WorkArm(digging, dt);
        // and the loader's arm and bucket, in work mode (#612)
        if (_ride is WheelLoader loading) WorkBucket(loading, dt);
        // and the roller's drums set vibrating or stopped (#614)
        if (_ride is CompactRoller rolling) WorkDrums(rolling);
        // and the telehandler's boom, in work mode (#614)
        if (_ride is Telehandler booming) WorkBoom(booming, dt);
        // a pallet in a tipping body slides out over its open end once it is up (#615)
        if (_ride is IBed { HasBed: true } tipping && SeatIndex == 0 && !Npc) Items.PalletService.Instance?.TendBed(this, tipping);
        if (_ride is Car)
        {
            // doors: once seated every door shuts, sooner if the car pulls away before then
            if (_shutDriverIn > 0f && ((_shutDriverIn -= dt) <= 0f || _motion.Speed > DoorsShutSpeed))
                _shutDriverIn = 0f;
            if (_shutDriverIn <= 0f) DoorsOpen = 0;
        }
        else if (_ride is Truck { CarDoors: true } pickup && _shutDriverIn > 0f && ((_shutDriverIn -= dt) <= 0f || _motion.Speed > DoorsShutSpeed))
        {
            _shutDriverIn = 0f;
            pickup.DoorsOpen = 0;
        }

        // Boost: the reward for air and tricks, spent as raw acceleration on top of the model.
        // Game profile only; in Sim the watts are the rider's, and nothing else may add to them.
        Boosting = Rideable.Arcade && _ride is not Truck && _bailTimer <= 0 && BoostMeter > 0.01f
            && !Npc && PlayerInput.Held(PlayerInput.Boost) && !ShouldersShift;
        if (Boosting)
        {
            _motion.Speed += BoostAccel * dt;
            BoostMeter = Mathf.Max(0f, BoostMeter - BoostDrain * dt);
        }

        // yaw changed, so the direction of travel has to be taken again
        Rotation = new Vector3(0, _motion.Yaw, 0);
        heading = -GlobalTransform.Basis.Z with { Y = 0 };
        heading = heading.LengthSquared() > 1e-6f ? heading.Normalized() : Vector3.Forward;

        // a drifting car, or skis in a skid (#899), travel at an angle to the nose; everything else has Slip = 0
        var travel = heading.Rotated(Vector3.Up, _motion.Slip);
        var velocity = Velocity;
        velocity.X = travel.X * _motion.Speed;
        velocity.Z = travel.Z * _motion.Speed;
        velocity.Y = onFloor ? Mathf.Min(velocity.Y, 0f) : velocity.Y - Gravity * dt;

        // Space hops: edge-triggered like the on-foot jump, so holding it does not bunny-hop
        // every frame, and only from the ground - there is nothing to push against in the air.
        // Speed and heading are untouched: a hop carries the bike's momentum, it does not add any.
        bool spaceDown = !Npc && PlayerInput.Held(PlayerInput.Jump);
        bool hop = (spaceDown && !_jumpHeld || _hopWanted) && onFloor && _ride.CanHop;
        _jumpHeld = spaceDown;
        _hopWanted = false;
        if (hop) { velocity.Y = RideJumpVelocity; Jumped?.Invoke(); }
        LastRideInput = input;

        Velocity = velocity;
        // a garage's or a barn's open doorway: let through the shell, then carried across the sill
        var interiors = Interiors.InteriorManager.Instance;
        var from = GlobalPosition;
        interiors?.BeforeMove(this);
        MoveAndSlide();
        interiors?.AfterMove(this, from);
        // a parked vehicle in the way takes its share of the blow (#756): judged on the speed before the move
        ShoveInto(dt, velocity with { Y = 0 });
        // the sections behind a truck's cab follow it, and report what they hit
        if (_ride is Truck train) StepSections(train, dt);
        else if (_ride is Car car) TiltCar(car, dt);
        // a farm machine works the ground under its bar (#494, FootPlayer.Farm.cs)
        if (_ride is Truck { Spec.Farm: true } farm) StepFarm(farm, dt);

        // Hitting something has to cost the speed, or the vehicle grinds along the wall at
        // 50 km/h and shoots off the moment the wall ends.
        //
        // GetRealVelocity, not Velocity: MoveAndSlide leaves Velocity projected along whatever
        // it hit, and against a slope too steep to climb that projection points up the face and
        // keeps most of its magnitude — so a skier jammed against a bank reported 22 km/h while
        // its position had not changed for twelve seconds.
        //
        // Smoothed and thresholded, though, because the instantaneous figure is not a clean
        // signal: the ground is a 2 m lattice, and climbing each bump costs a little forward
        // motion every single frame. Clamping to it directly compounds those dips — measured at
        // 107 m of riding down to 11 m on flat ground, a bike bled to walking pace by nothing
        // but the terrain's own roughness. Only a shortfall that persists is an impact.
        //
        // The SHORTFALL is what is smoothed, not the speed: a smoothed speed lags any hard
        // acceleration by a/ImpactResponse, and past the tolerance that lag read as a wall — it
        // capped every launch at 6 m/s² (a motorbike measured 0-100 in 5.2 s instead of 3.3).
        var real = GetRealVelocity();
        float achieved = MathX.FlatLength(real);
        _shortfall = Mathf.Lerp(_shortfall, Mathf.Max(0f, _motion.Speed - achieved), MathX.Damp(ImpactResponse, dt));
        _realSpeed = _motion.Speed - _shortfall;
        // The settle after mounting is time, not contact: counted only while touching something,
        // it swallowed the first second of the first real crash, and nobody was ever thrown (#214).
        if (_settle > 0f) _settle -= dt;
        if (_realSpeed < _motion.Speed - ImpactTolerance)
        {
            float before = _motion.Speed;
            _motion.Speed = Mathf.Max(_realSpeed, _motion.Speed - ImpactDecel * dt);
            // felt in the hands in proportion to the speed the wall took off you
            PlayerInput.Rumble(0.4f, Mathf.Clamp((before - _motion.Speed) * 0.6f, 0f, 1f), 0.12f);
            Impacted?.Invoke(before - _motion.Speed);

            // A wall taken at speed throws the rider over the bars, or through the windscreen
            // (#214, FootPlayer.Crash.cs); the machine stays where it hit. A shortfall that
            // persists (the smoothed one, so a bump is not a wall) and a big one right now: the
            // smoothed figure alone, with the decel cap above, only just reached 9 m/s in a
            // 56 km/h head-on hit, and whether it did came down to frame timing.
            float stopped = _motion.Speed - achieved;
            if (_settle <= 0f && _ride is { IsVehicle: true } && _shortfall > 3f && stopped > ThrowSpeed)
            {
                ThrowFromVehicle(before);
                return;
            }
        }

        // Landing mounted: the vertical speed the ground took, like the on-foot landing thump.
        bool nowOnFloor = IsOnFloor();
        if (!nowOnFloor)
        {
            _rideFall = Mathf.Max(_rideFall, -Velocity.Y);
            _rideAirVelocity = Velocity;
        }
        else if (!_rideWasOnFloor)
        {
            if (_rideFall > 1.5f)
            {
                Landed?.Invoke(_rideFall);
                PlayerInput.Rumble(0.3f, Mathf.Clamp((_rideFall - 1.5f) / 6f, 0.1f, 1f), 0.15f);
            }
            if (_rideAir > 0.3f) GradeLanding();
            if (_ride is SnowRide && _bailTimer <= 0f && _rideAir > 0.2f) LandSkis();
            _rideFall = 0f;
            _rideAir = 0f;
            _airPitch = _airSpin = 0f;
        }
        _rideWasOnFloor = nowOnFloor;

        UpdateRideCamera(dt);
    }

    /// <summary>
    /// Chase camera. Third person, because you asked for a bicycle and a bicycle you cannot see
    /// is a first-person walk with a different speed.
    /// </summary>
    private static float NearestTurn(float a) => Mathf.Round(a / Mathf.Tau) * Mathf.Tau;

    /// <summary>
    /// Grades a landing by how far from upright the rider came down. Clean pays out (a speed
    /// kick and boost, more for every full rotation); sloppy is ridden away from at a cost; a
    /// bail puts the rider on the ground for a second.
    /// </summary>
    private void GradeLanding()
    {
        float pitchErr = Mathf.Abs(MathX.WrapAngle(_airPitch));
        float spinErr = Mathf.Abs(MathX.WrapAngle(_airSpin));
        float err = Mathf.Max(pitchErr, spinErr);
        int flips = Mathf.RoundToInt(Mathf.Abs(_airPitch) / Mathf.Tau);
        int spins = Mathf.RoundToInt(Mathf.Abs(_airSpin) / Mathf.Tau);

        if (err < CleanAngle)
        {
            int tricks = flips + spins;
            if (tricks > 0)
            {
                _motion.Speed += 1.5f * tricks;
                BoostMeter = Mathf.Min(1f, BoostMeter + 0.2f * tricks + 0.05f * _rideAir);
                Announced?.Invoke(TrickName(flips, spins), true);
            }
            else if (_rideAir > 0.8f)
            {
                BoostMeter = Mathf.Min(1f, BoostMeter + 0.1f + 0.05f * _rideAir);
                Announced?.Invoke($"CLEAN  {_rideAir:0.0} s", true);
            }
        }
        else if (err < SloppyAngle)
        {
            float lost = _motion.Speed * 0.45f;
            _motion.Speed -= lost;
            Impacted?.Invoke(lost);
            Announced?.Invoke("SLOPPY", false);
        }
        else
        {
            float lost = _motion.Speed;
            _motion.Speed = 0f;
            _bailTimer = 1.2f;
            Impacted?.Invoke(Mathf.Max(lost, 6f));
            Announced?.Invoke("BAIL!", false);
        }
    }

    private string TrickName(int flips, int spins)
    {
        var parts = new List<string>();
        if (flips > 0)
        {
            string flip = _airPitch < 0 ? "FRONTFLIP" : "BACKFLIP";
            parts.Add(flips > 1 ? $"DOUBLE {flip}" : flip);
        }
        if (spins > 0) parts.Add($"{spins * 360}");
        return string.Join("  ", parts) + "!";
    }

    /// <summary>
    /// Lean, trick rotation and a bail, applied to the rider and machine together. Rotated about
    /// the middle of the rider rather than the contact patch, or a flip would swing the whole
    /// bike through the ground.
    /// </summary>
    private void PoseRideVisual()
    {
        if (_visual == null) return;
        if (_visual is Avatar.CarRig rig)
        {
            rig.DoorsOpen = DoorsOpen;
            rig.EngineRunning = EngineOn;
            var settings = Core.GameSettings.Current;
            rig.View = !InCockpit ? Avatar.CockpitView.Outside
                : settings.CockpitBody ? Avatar.CockpitView.Body : Avatar.CockpitView.Bare;
            rig.MirrorsOn = settings.CockpitMirrors;
            rig.DriverShown = SeatIndex == 0;
        }
        else if (_visual is Avatar.HeavyRig cab)
        {
            var settings = Core.GameSettings.Current;
            cab.DriverShown = SeatIndex == 0;
            cab.EngineRunning = EngineOn;
            cab.View = !InCockpit ? Avatar.CockpitView.Outside
                : settings.CockpitBody ? Avatar.CockpitView.Body : Avatar.CockpitView.Bare;
            cab.MirrorsOn = settings.CockpitMirrors;
        }
        // a bail lays the rider over on their side for as long as it lasts
        float roll = _bailTimer > 0 ? 1.35f : _motion.Lean;
        var basis = new Basis(Vector3.Up, _airSpin) * new Basis(Vector3.Right, _airPitch + _truckPitch)
            * new Basis(Vector3.Back, roll);
        // a truck pitches about its wheels on the ground, not about a rider's middle
        // and in a hold (#418) the whole body leans with the carrier's floor
        if (_ride is Truck)
        {
            _visual.Transform = new Transform3D(_holdTilt * basis, Vector3.Zero);
            return;
        }
        var pivot = Vector3.Up * (_bailTimer > 0 ? 0.3f : 0.9f);
        // a car stands on the ground under its wheels (TiltCar), tipped about its contact patch
        var ground = _ride is Car ? new Basis(Vector3.Right, _carPitch) * new Basis(Vector3.Back, _carRoll) : Basis.Identity;
        _visual.Transform = new Transform3D(_holdTilt * ground, Vector3.Zero) * new Transform3D(basis, pivot - basis * pivot);
    }

    private void UpdateRideCamera(float dt)
    {
        // (a boat's attitude is posed by BoatPhysics)
        if (_visual != null && _ride is not Boat and not Train)
            PoseRideVisual();

        if (_camera == null || _ride == null) return;
        // sat in it while it rolls on driverless: the view from that seat
        if (SeatIndex > 0) { UpdateSeatCamera(dt); return; }

        _lookIdle += dt;
        if (InCockpit && ((_visual as Avatar.CarRig)?.EyeFrame ?? (_visual as Avatar.HeavyRig)?.EyeFrame ?? TrainEye()) is { } eyeFrame)
        {
            UpdateCockpitCamera(eyeFrame, dt);
            ShakeRideCamera();
            return;
        }

        // the free look springs back to centre once the mouse or stick has left it alone a while,
        // so a look around is held but the road ahead comes back
        if (_lookIdle > ChaseRecentreDelay) _lookYaw = Mathf.MoveToward(_lookYaw, 0f, 1.2f * dt);

        if (!_thirdPerson && ShowroomYaw == null)
        {
            // From the rider's own eye, leaning with the machine: the eye point is in the
            // visual's frame, which rolls about Z by the lean, so it has to roll with it or the
            // view would hang level while the handlebars tip under it. The horizon itself takes
            // only part of that roll — all of it at 40° of lean is a recipe for seasickness.
            // the visual is rolled by Rotation.Z = Lean, i.e. about +Z
            var eyeAt = new Basis(Vector3.Back, _motion.Lean) * _ride.FirstPersonEye;
            // in VR the eye stays level and the head looks for itself: you lean with your body (#186)
            if (XR.XrSession.Active)
            {
                _camera.Position = eyeAt;
                _camera.Rotation = Vector3.Zero;
            }
            else
            {
                // a trick turns the head with the body (#933): the spin and the flip as PoseRideVisual
                // turns the figure, about the same point, so the view goes round with it
                var trick = new Basis(Vector3.Up, _airSpin) * new Basis(Vector3.Right, _airPitch);
                var pivot = Vector3.Up * 0.9f;
                _camera.Position = trick * (eyeAt - pivot) + pivot;
                _camera.Basis = trick * Basis.FromEuler(new Vector3(_pitch, _lookYaw, _motion.Lean * 0.5f));
            }
            ApplyRideFov(dt);
            ShakeRideCamera();
            return;
        }

        // proportional to the yaw rate, so a gentle bend barely moves it and a hairpin swings it
        // well out; eased, so the trail itself never snaps
        float lagTarget = Mathf.Clamp(-_motion.YawRate * 0.28f, -0.42f, 0.42f);
        _turnLag = Mathf.Lerp(_turnLag, lagTarget, MathX.Damp(3.5f, dt));
        // In a drift the camera swings part of the way toward where the car is going, so the
        // road stays in view while the nose points at the inside verge. Not when reversing.
        float slip = MathX.WrapAngle(_motion.Slip);
        _slipCam = Mathf.Lerp(_slipCam, Mathf.Abs(slip) < 1.4f ? slip * _ride.ChaseFollowsTravel : 0f, MathX.Damp(4f, dt));
        // the garage walks the camera all the way round the car instead
        float orbit = ShowroomYaw ?? _lookYaw + _turnLag + _slipCam + (_ride is Truck { } swing ? swing.ChaseSwing : 0f);

        // both are local to the body, which is yaw-only, so the camera stays level
        var eye = new Vector3(0, _ride.EyeHeight, 0);
        var (liftUp, liftBack) = LiftCamera;
        // further back the faster it goes (#933, the skis), eased so a bump in speed does not pump the lens
        _chaseStretch = Mathf.Lerp(_chaseStretch, _ride.ChaseStretch(_motion.Speed), MathX.Damp(1.5f, dt));
        var back = new Basis(Vector3.Up, orbit)
            * new Vector3(0, _ride.ChaseHeight + liftUp + 0.25f * _chaseStretch, _ride.ChaseDistance + liftBack + _chaseStretch);

        // Pull in when the camera would sit inside the hillside. Alpine terrain climbs behind
        // you constantly, so without this half of every ascent is spent looking at the inside
        // of a mountain.
        var basis = GlobalTransform.Basis;
        var from = GlobalPosition + basis * eye;
        var to = GlobalPosition + basis * back;

        // a truck's own trailer is not in the way; 0.85 of the way to what it hits keeps the lens off
        // the rock face it just found, never under 0.15 of the arm. Through an open doorway (a car in
        // a garage, looking out) the lens ends up out there, as the third-person arm does.
        float wanted = ArmReach(from, to, TrainRids(), 0f, 0.85f, 0.15f, out float through, out var across);

        // ease out, snap in: arriving late at a wall means a frame with the camera inside it
        _chaseBlend = wanted < _chaseBlend
            ? wanted
            : Mathf.Lerp(_chaseBlend, wanted, MathX.Damp(4f, dt));

        _camera.Position = eye.Lerp(back, _chaseBlend);

        // the camera banks a fraction of the machine's lean — enough to feel the turn, not
        // enough to tip the horizon over
        // Rotated by the same orbit angle as its position, so it still looks straight through the
        // rider's axis and they stay centred while the view swings.
        _camera.Rotation = new Vector3(_pitch + _ride.ChasePitch, orbit, _motion.Lean * 0.35f);
        if (_chaseBlend > through) _camera.GlobalTransform = across * _camera.GlobalTransform;

        ApplyRideFov(dt);
        ShakeRideCamera();
    }

    private float _chaseStretch;

    /// <summary>The ride camera's last tremble, rad (0 when still): what a check reads.</summary>
    public float RideShake { get; private set; }

    /// <summary>
    /// A machine that shakes its driver (a vibrating roller, #614): the view trembles by the ride's
    /// <see cref="Rideable.CameraShake"/>, scaled by the camera-shake setting, the on-foot camera's
    /// two incommensurate wobbles a side. Never in VR, where a shaken view is a sick stomach.
    /// </summary>
    private void ShakeRideCamera()
    {
        float shake = _camera == null || _ride == null || XR.XrSession.Active ? 0f : _ride.CameraShake * Core.GameSettings.Current.ScreenShake;
        RideShake = shake;
        if (shake <= 0f) return;
        float now = (float)Time.GetTicksMsec() / 1000f;
        _camera!.Basis = _camera.Basis * new Basis(Vector3.Right, shake * (Mathf.Sin(now * 61f) + 0.6f * Mathf.Sin(now * 97f)))
            * new Basis(Vector3.Up, shake * (Mathf.Sin(now * 53f + 1f) + 0.6f * Mathf.Sin(now * 89f)));
    }

    /// <summary>
    /// The driver's own eye (<see cref="Avatar.CarRig.EyeFrame"/>, <see cref="Avatar.HeavyRig.EyeFrame"/>),
    /// on the vehicle's body so the dash stays put in the lens when the nose dips, moved by the seat
    /// settings. The head sways with the accelerations on a soft spring, leans a little into a look
    /// over the shoulder, and keeps half the body roll off the horizon. The look springs back only
    /// once the mouse or stick has let go of it, so a glance to the side can be held.
    /// </summary>
    private void UpdateCockpitCamera(Transform3D eye, float dt)
    {
        if (_camera == null || _ride == null) return;
        var settings = Core.GameSettings.Current;
        if (_lookIdle > 0.6f)
        {
            float back = MathX.Damp(5f, dt);
            _lookYaw = Mathf.Lerp(_lookYaw, 0f, back);
            _pitch = Mathf.Lerp(_pitch, _ride is Train ? TrainCockpitPitch : _ride is Truck ? HeavyCockpitPitch : _ride is Airliner jet ? (jet.Spec.FlyByWire ? AirlinerCockpitPitch : YokeCockpitPitch) : CockpitPitch, back);
        }

        var sway = Vector3.Zero;
        var (ax, ay) = _ride switch { Car car => (car.AccelX, car.AccelY), Truck truck => (truck.AccelX, truck.AccelY), _ => (0f, 0f) };
        if (settings.CockpitHeadMotion)
            // thrown back by acceleration and forward by braking (+AccelX forward, the head to +Z),
            // out of a bend (+AccelY left, the head to +X)
            sway = new Vector3(Mathf.Clamp(ay * 0.006f, -0.06f, 0.06f), 0f, Mathf.Clamp(ax * 0.005f, -0.05f, 0.05f));
        _headSway = _headSway.Lerp(sway, MathX.Damp(6f, dt));
        // looking over a shoulder, the head goes a little that way and forward, past the pillar
        var lean = new Vector3(-Mathf.Sin(_lookYaw) * 0.07f, 0f, -Mathf.Abs(Mathf.Sin(_lookYaw)) * 0.05f);
        var seat = new Vector3(0f, settings.SeatHeight, -settings.SeatForward);

        var head = new Basis(Vector3.Up, _lookYaw) * new Basis(Vector3.Right, _pitch)
            * new Basis(Vector3.Back, -_motion.Lean * 0.5f - _headSway.X * 1.5f);
        // in VR the real head looks and sways; the eye is the seat, fixed to the car (#186)
        if (XR.XrSession.Active)
        {
            head = Basis.Identity;
            lean = Vector3.Zero;
        }
        _camera.Transform = _visual!.Transform * new Transform3D(eye.Basis * head,
            eye.Origin + seat + (XR.XrSession.Active ? Vector3.Zero : _headSway) + lean);

        float t = Mathf.Clamp(_motion.Speed / _ride.FovSpeed, 0f, 1f);
        _camera.Fov = Mathf.Lerp(_camera.Fov, settings.CockpitFov + 6f * t * t, MathX.Damp(3f, dt));
    }

    /// <summary>Resting look from the seat: a touch down, so the bonnet and the dials share the view with the road.</summary>
    private const float CockpitPitch = -0.1f;
    /// <summary>An airliner (#421): out over the glareshield with the top of the screens in view.</summary>
    private const float AirlinerCockpitPitch = -0.14f;
    /// <summary>A yoke aircraft (the freighter, the AN-124): lower, so the yoke and the hand on it are in the view.</summary>
    private const float YokeCockpitPitch = -0.26f;
    /// <summary>A truck or bus: sat high over a flat wheel, the look rests lower, so the wheel and dials are in the view with the road.</summary>
    private const float HeavyCockpitPitch = -0.24f;
    /// <summary>A train's cab (#2135): lower still, so the desk's dials sit above the cab HUD's two lines with the track ahead.</summary>
    private const float TrainCockpitPitch = -0.32f;

    /// <summary>FOV widens with speed — the cheapest, strongest sense of pace there is.</summary>
    private void ApplyRideFov(float dt)
    {
        if (_camera == null || _ride == null) return;
        // boost punches the FOV out, the cheapest way to make acceleration felt
        if (Boosting) _camera.Fov = Mathf.Lerp(_camera.Fov, _ride.MaxFov + 8f, MathX.Damp(4f, dt));
        float t = Mathf.Clamp(_motion.Speed / _ride.FovSpeed, 0f, 1f);
        _camera.Fov = Mathf.Lerp(_camera.Fov, Mathf.Lerp(_ride.BaseFov, _ride.MaxFov, t * t),
            MathX.Damp(3f, dt));
    }

    /// <summary>A/D or the left stick as -1..1. Zero while a text field has the keyboard.</summary>
    private static float SteerInput() => PlayerInput.Steer;

    /// <summary>
    /// Drops into a slide, launching at <see cref="SlideSpeed"/> unless you arrived faster —
    /// a slide must never cost you speed you already had, or chaining one off a wall jump
    /// would be a downgrade.
    /// </summary>
    private void BeginSlide(ref Vector3 velocity, float flatSpeed)
    {
        _sliding = true;
        _slideTime = 0;
        SlideStarted?.Invoke();

        var flat = new Vector3(velocity.X, 0, velocity.Z);
        var dir = flatSpeed > 0.01f ? flat / flatSpeed : -GlobalTransform.Basis.Z;
        float launch = Mathf.Max(flatSpeed, SlideSpeed);
        velocity.X = dir.X * launch;
        velocity.Z = dir.Z * launch;

        SetBodyHeight(SlideHeight);
    }

    /// <summary>
    /// Stands back up. Returns false — and stays sliding — when something is in the way,
    /// which is what stops the capsule being forced through a tunnel roof or a bridge soffit.
    /// </summary>
    private bool EndSlide()
    {
        if (!HasHeadroom()) return false;

        _sliding = false;
        _slideCooldown = SlideCooldown;
        SetBodyHeight(StandHeight);
        return true;
    }

    private void SetBodyHeight(float height)
    {
        _capsule.Height = height;
        _body.Position = new Vector3(0, height * 0.5f, 0);
    }

    /// <summary>
    /// Tests whether a standing capsule fits where the crouched one is. The radius is shaved
    /// slightly so resting against a wall mid-slide does not read as "blocked".
    /// </summary>
    private bool HasHeadroom()
    {
        if (_capsule.Height >= StandHeight - 0.01f) return true;

        _standProbe ??= new CapsuleShape3D { Radius = BodyRadius - 0.03f, Height = StandHeight };
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _standProbe,
            Transform = new Transform3D(Basis.Identity, GlobalPosition + Vector3.Up * (StandHeight * 0.5f)),
            CollisionMask = CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
        };
        return Space.IntersectShape(query, 1).Count == 0;
    }

    /// <summary>
    /// Kicks off a wall if one is being touched. Capped per airtime and refused on a wall too
    /// similar to the last one, so you cannot climb a single flat face like a ladder — but two
    /// opposing walls in a gully still chimney, which is the move worth having.
    /// </summary>
    private bool TryWallJump(ref Vector3 velocity, Vector3 lookDirection)
    {
        if (_wallJumps >= MaxWallJumps || _wallCoyote <= 0) return false;

        var away = _coyoteNormal;
        if (_lastWallNormal != Vector3.Zero && away.Dot(_lastWallNormal) > WallSimilarity) return false;

        // aim it slightly with the look/move direction, but never back into the wall
        var push = lookDirection != Vector3.Zero
            ? (away * 0.75f + lookDirection * 0.25f).Normalized()
            : away;
        if (push.Dot(away) < 0.35f) push = away;

        velocity.X = push.X * WallJumpPush;
        velocity.Z = push.Z * WallJumpPush;
        velocity.Y = WallJumpUp;

        _wallJumps++;
        WallJumped?.Invoke();
        _lastWallNormal = away;
        _wallCoyote = 0f;  // one jump per contact — the memory must not fire twice
        _fallSpeed = 0f;   // the wall arrested the fall; no landing thump is owed
        return true;
    }

    /// <summary>
    /// Head bob, landing impact and a running FOV kick. All of it is camera-only: the
    /// body never moves, so none of this can push the player through geometry.
    /// </summary>
    /// <summary>Where a body with no camera left the floor (#837): its landing's damage is capped by the drop from here.</summary>
    private float _leftFloorY;

    private void UpdateCameraFeel(float dt, bool running, bool onFloor)
    {
        if (_camera == null)
        {
            // a body with no camera (an NPC, a bot, #837) still lands hard: the fall's damage, not its feel.
            // Capped by the height it really fell: a bot caught on a fence's edge (no floor, no drop) gathers
            // fall speed while it hangs there, and landed from nowhere for 95 damage.
            if (Npc && !onFloor && _wasOnFloor) _leftFloorY = GlobalPosition.Y;
            if (Npc && onFloor && !_wasOnFloor)
            {
                float dropped = Mathf.Max(0f, _leftFloorY - GlobalPosition.Y);
                float speed = Mathf.Min(_fallSpeed, Mathf.Sqrt(2f * Gravity * dropped));
                if (speed > 1.5f) Landed?.Invoke(speed);
                if (speed > 11f && _ejected <= 0 && !SoftLanding) TakeDamage((speed - 11f) * 9f, 0, DamageCause.Fall);
                _fallSpeed = 0f;
                SoftLanding = false;
            }
            if (Npc) _wasOnFloor = onFloor;
            return;
        }

        float groundSpeed = MathX.FlatLength(Velocity);
        _speedSmoothed = Mathf.Lerp(_speedSmoothed, groundSpeed, MathX.Damp(8f, dt));

        // the eye drops faster than it rises: going down should feel like a commitment,
        // coming up like recovering your feet
        float blendRate = _sliding ? 16f : 9f;
        _slideBlend = Mathf.Lerp(_slideBlend, _sliding ? 1f : 0f, MathX.Damp(blendRate, dt));

        // step cadence scales with speed, so running steps land faster and harder
        if (onFloor && !_sliding && groundSpeed > 0.15f)
        {
            float cadence = Mathf.Lerp(1.5f, 2.6f, Mathf.Clamp(groundSpeed / RunSpeed, 0f, 1f));
            _bobPhase += groundSpeed * cadence * dt;
            _bobStrength = Mathf.Lerp(_bobStrength, Mathf.Clamp(groundSpeed / RunSpeed, 0f, 1f),
                MathX.Damp(6f, dt));
        }
        else
        {
            _bobStrength = Mathf.Lerp(_bobStrength, 0f, MathX.Damp(9f, dt));
        }

        // landing: convert the arrested fall into a downward dip that springs back
        if (onFloor && !_wasOnFloor)
        {
            _landingVelocity -= Mathf.Clamp(_fallSpeed * 0.055f, 0.02f, 0.42f);
            // a hop is barely felt, a drop off a wall is a thump
            if (_fallSpeed > 3f)
                PlayerInput.Rumble(0.2f, Mathf.Clamp((_fallSpeed - 3f) / 7f, 0.15f, 1f), 0.15f);
            if (_fallSpeed > 1.5f) Landed?.Invoke(_fallSpeed);
            // a 6 m drop is free, a 15 m one hurts a lot, a 25 m one is the end
            if (_fallSpeed > 11f && _ejected <= 0 && !SoftLanding) TakeDamage((_fallSpeed - 11f) * 9f, 0, DamageCause.Fall);
            _fallSpeed = 0f;
            SoftLanding = false;
        }
        _wasOnFloor = onFloor;

        // a damped spring back to rest, in steps of at most 1/60 s: one step of a whole frame went
        // unstable past 0.15 s (any frame at /speed 8), and the camera flew off to NaN (#1006)
        for (float left = Mathf.Min(dt, 1f); left > 0f; left -= DipStep)
        {
            float h = Mathf.Min(left, DipStep);
            _landingVelocity += -_landingDip * 90f * h - _landingVelocity * 13f * h;
            _landingDip += _landingVelocity * h;
        }

        // vertical bob is double-frequency (two footfalls per stride), lateral is single
        float bobUp = Mathf.Sin(_bobPhase * 2f) * 0.045f * _bobStrength;
        float bobSide = Mathf.Sin(_bobPhase) * 0.035f * _bobStrength;
        float roll = -Mathf.Sin(_bobPhase) * 0.010f * _bobStrength;

        // a slide banks the view into the turn — the only cue that you are steering rather
        // than being carried, since the input no longer changes your speed
        float lean = _slideBlend * -SteerInput() * 0.10f;
        float eye = Sitting ? _sitDrop + SitEyeOverHip : Mathf.Lerp(EyeHeight, SlideEyeHeight, _slideBlend);

        // third person places its own camera in _Process; the bob, dip and FOV here still run
        // for it, because the body squash and the FOV kick read them
        if (!_thirdPerson && XR.XrSession.Active)
        {
            // no bob, dip, roll or pitch in VR: the eye moves only when the body does (#186)
            _camera.Position = new Vector3(0, eye, 0);
            _camera.Rotation = Vector3.Zero;
        }
        else if (!_thirdPerson)
        {
            _camera.Position = new Vector3(bobSide, eye + bobUp + _landingDip, 0);
            _camera.Rotation = new Vector3(_pitch + _punch, 0, roll + lean);
        }

        // the open phone's and a trip's lens is set each frame from the saved field of view (#2400): no easing on top of it
        if (_flightLeg != 0 || !float.IsNaN(_phoneNear)) return;

        // slight FOV widening while running reads as effort without inducing sickness;
        // a slide pushes it further, because the speed is the whole reward
        float targetFov = running && groundSpeed > WalkSpeed * 1.2f ? RunFov : BaseFov;
        targetFov = Mathf.Lerp(targetFov, SlideFov, _slideBlend);
        // a held optic wins, and settles faster: a zoom that drifts in reads as lag
        if (FovOverride is { } zoom)
        {
            _camera.Fov = Mathf.Lerp(_camera.Fov, zoom, MathX.Damp(14f, dt));
            return;
        }
        // a finisher's or a full charge's hit punches the view in a few degrees and back (#1371, SwordFovKick)
        if (SwordFovKick > 0f) _camera.Fov = Mathf.Lerp(_camera.Fov, targetFov - SwordFovKick, MathX.Damp(30f, dt));
        else _camera.Fov = Mathf.Lerp(_camera.Fov, targetFov, MathX.Damp(5f, dt));
    }
}
