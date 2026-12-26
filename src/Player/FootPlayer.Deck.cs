using Godot;
using UnitSport.Core;
using UnitSport.Avatar;
using UnitSport.Vehicles;

namespace UnitSport.Player;

/// <summary>
/// Walking about inside a vehicle as it moves (#162): a bus's saloon now, a train's coach, a boat's
/// deck or a plane's cabin later (any <see cref="Rideable.Decks"/>). See <c>docs/notes/player/walk-aboard.md</c>.
///
/// <para>
/// The walk is the ordinary on-foot movement, against the vehicle's deck: on this player's own peer
/// every walkable vehicle nearby gets its deck as collision (<see cref="DeckLayer"/>), moved with
/// the vehicle as it is drawn, every frame. Aboard, the player is carried by the vehicle's motion in
/// the same frame (position and heading), its velocity kept relative to the vehicle, and only the
/// deck is solid to it. Every other peer draws it from the vehicle's copy and the position in the
/// vehicle's frame it publishes (<see cref="DeckPos"/>), never from its own interpolated position.
/// </para>
/// </summary>
public partial class FootPlayer
{
    /// <summary>The physics layer of the decks a walking player collides with (layer 11).</summary>
    public const uint DeckLayer = 1u << 10;

    /// <summary>
    /// The vehicle this player walks about in: a player's peer id (it is being driven, or rolls on
    /// with somebody seated), or <c>v:</c> and a parked vehicle's name; empty when not aboard.
    /// Replicated with <see cref="DeckSection"/>, <see cref="DeckPos"/> and <see cref="DeckYaw"/>.
    /// </summary>
    [Export] public string DeckOn { get; set; } = "";
    /// <summary>The section of it whose frame <see cref="DeckPos"/> is in (a bus's front or rear half).</summary>
    [Export] public int DeckSection { get; set; }
    /// <summary>Where this player stands in that section's frame.</summary>
    [Export] public Vector3 DeckPos { get; set; }
    /// <summary>Its heading relative to that section's.</summary>
    [Export] public float DeckYaw { get; set; }

    public bool Aboard => DeckOn != "";

    /// <summary>For checks: how many walkable vehicles' decks are built round this player now.</summary>
    public int DeckSetsBuilt => _decks.Count;

    /// <summary>For checks: this player has built <paramref name="host"/>'s deck (its collision is here to stand on).</summary>
    public bool HasDeckOf(Node3D host) => _decks.TryGetValue(KeyOf(host), out var set) && set.Host == host;

    /// <summary>For checks: the three seats nearest, with their distances, in the vehicle this player walks about in.</summary>
    public string SeatsNearHere()
    {
        if (HostNamed(DeckOn) is not { } host || RideOfHost(host) is not { } ride) return "-";
        return string.Join(" ", ride.Seats.Select((s, i) => (i, AisleSpot(host, ride, i) is { } spot ? spot.DistanceTo(GlobalPosition) : 99f))
            .OrderBy(x => x.Item2).Take(3).Select(x => $"{x.i}:{x.Item2:F2}"));
    }

    /// <summary>For checks: whether the body has been put on the ground it stands on (never below it).</summary>
    public bool Placed => _placed;

    /// <summary>For checks: the states that take the walk over.</summary>
    public string WalkState => $"wait {_deckWait:F2} mantle {Walk.Mantling} stun {_stunTimer:F2} slide {Walk.Sliding} placed {_placed} walk {(WalkControls != null)}";


    /// <summary>Knocked down (a hard hit, a vehicle's hard brake): lying, no control, for a moment.</summary>
    public bool Stunned => _stunTimer > 0f;

    /// <summary>Decks are built for walkable vehicles whose middle is this near, m (a bus's).</summary>
    private const float DeckReach = 30f;

    /// <summary>
    /// How near a walkable vehicle's middle must be for its decks to be built: <see cref="DeckReach"/>,
    /// or its decks' farthest reach from the middle plus 10 m when that is more (#303: a walker at the
    /// bow of a 76 m steamer is 38 m from its middle, and had no deck under them at 30).
    /// </summary>
    private static float DeckReachOf(Rideable ride)
    {
        float far = 0f;
        // a train's decks are each in their own car's frame (#2135): that car's place behind the first counts too
        var places = (ride as Train)?.Places;
        foreach (var deck in ride.Decks)
        {
            var a = deck.Aboard;
            float behind = places != null && deck.Section < places.Length ? places[deck.Section].Mid - places[0].Mid : 0f;
            far = Mathf.Max(far, new Vector2(Mathf.Max(Mathf.Abs(a.Position.X), Mathf.Abs(a.End.X)),
                behind + Mathf.Max(Mathf.Abs(a.Position.Z), Mathf.Abs(a.End.Z))).Length());
        }
        return Mathf.Max(DeckReach, far + 10f);
    }
    /// <summary>Aboard, the body is a person's width: a bus's aisle is 57 cm between its seats.</summary>
    private const float AboardRadius = 0.2f;

    /// <summary>
    /// The fastest a walkable vehicle's drawn frame moves that is motion, not a jump (a copy appearing, a teleport),
    /// and the most of its published velocity a new deck starts from. A ground vehicle's: 120 and 60 m/s. A flyer's
    /// (#1741): an A320 flies at 120-230 m/s, and a deck measured at 60 m/s under a walker in one at 122 slammed them
    /// into the cockpit wall every physics step until the frame's carry put them back; they never got out of it.
    /// </summary>
    private static (float Jump, float Start) MotionCaps(Rideable ride) => ride is Flyer ? (400f, 400f) : (120f, 60f);

    /// <summary>One vehicle's decks as collision here: a body per section, its door parts, and what was excepted.</summary>
    private sealed class DeckSet
    {
        public required Node3D Host;
        public required string Key;
        public required Rideable Ride;
        public readonly List<(VehicleDeck Deck, StaticBody3D Body, List<(CollisionShape3D Shape, DeckBox Box)> DoorParts)> Sections = new();
        public readonly List<CollisionObject3D> Excepted = new();
        /// <summary>Those are excepted now: this player is at the deck (#378).</summary>
        public bool HullExcepted;
        /// <summary>The vehicle's level velocity, measured from how its first section is drawn moving, smoothed.</summary>
        public Vector3 Velocity;
        public Vector3 LastPos;
        public bool Measured;
        /// <summary>Airstairs (#417): the platform height its deck was built at.</summary>
        public float StairsHeight = float.NaN;
        /// <summary>
        /// A train's decks and cars as built (#2135): a copy's consist arrives after its first frames (its visual built again
        /// for it), and a set kept from before had the old consist's decks and excepted cars that were gone.
        /// </summary>
        public VehicleDeck[]? Decks;
        public AnimatableBody3D[]? Cars;
    }

    private readonly Dictionary<string, DeckSet> _decks = new();
    private double _deckScan;
    /// <summary>The on-foot collision mask, decks included (set in _Ready).</summary>
    private uint _walkMask;
    /// <summary>The section frame this player was last carried from.</summary>
    private Transform3D _carriedFrom;
    private bool _deckCarried;
    /// <summary>Aboard: the section frame this player is carried in, where its deck's body stands (a check aims in it, #542).</summary>
    public Transform3D? DeckFrame => Aboard && _deckCarried ? _carriedFrom : null;
    /// <summary>Just stood up or left the wheel: carried at this velocity until the vehicle's deck is here to stand on.</summary>
    private float _deckWait;
    private Vector3 _deckWaitVelocity;
    /// <summary>
    /// Where this player stood in a vehicle whose driver just got out, in its section's frame: put back
    /// there on its parked copy's deck. Carried on in between with no deck to collide with, they came
    /// down on it a metre aft, between two rows of seats, jammed in them for good (#1006).
    /// </summary>
    private (Vector3 Spot, float Yaw, int Section)? _handoverSpot;

    /// <summary>
    /// How long a driver who got up from the wheel waits for the parked vehicle's deck: the server
    /// spawns it a round trip later, more under load. Past it, they step out by the door instead.
    /// </summary>
    private const float StandInWait = 5f;

    /// <summary>Got up from the wheel (#162): the way out by the door if the deck never comes, and where they stood up.</summary>
    private (Vector3 Door, Vector3 Right, float Side, Transform3D Frame, Rideable Vehicle, Vector3 From)? _standInExit;
    /// <summary>The vehicle's velocity smoothed, its acceleration, and how long that has been hard: the push a standing passenger feels.</summary>
    private Vector3 _deckFrameVel, _deckAccel;
    private bool _deckFrameValid;
    private float _hardFor;
    /// <summary>A remote copy's position in the deck's frame, eased toward the published one.</summary>
    private Vector3 _deckShown;
    private bool _deckShownValid;
    private int _deckShownSection;
    /// <summary>The last published place seen, and how long the shown one has been held for its section to agree (#2135).</summary>
    private Vector3 _deckPosSeen;
    /// <summary>On other peers: the place as it was before it boarded; still that, its place on this deck has not come yet.</summary>
    private Vector3 _deckPosOff;
    private float _deckHeld;
    private const float DeckHoldMax = 0.3f;
    private const float BoardHoldMax = 1f;

    // ---- hosts ---------------------------------------------------------------------------------

    internal static string KeyOf(Node3D host) => host switch
    {
        FootPlayer p => p.Name.ToString(),
        // a server traffic bus (#2105 B1b): its own key
        IDeckHost h => h.DeckKey,
        _ => "v:" + host.Name,
    };

    private Node3D? HostNamed(string key) => key.StartsWith("v:")
        ? VehicleManager.Instance?.GetNodeOrNull<VehicleBody>(key[2..])
        : key.StartsWith(DeckHosts.Prefix) ? DeckHosts.Of(key)
        : GetParent()?.GetNodeOrNull<FootPlayer>(key) ?? BodyNamed(key);

    // a host that is not this player's sibling: offline the player is the lone `Player` node, outside the bots' `Players`
    // container, so a ride a bot hosts (#2105: the steamer's bot captain, #379) was never found and the walker was put off
    // its deck every step. Looked for once by name in the players' group, then kept while it is that body.
    private FootPlayer? _bodyNamed;

    private FootPlayer? BodyNamed(string key)
    {
        if (_bodyNamed is { } kept && IsInstanceValid(kept) && kept.Name == key) return kept;
        _bodyNamed = null;
        foreach (var node in GetTree().GetNodesInGroup(Group))
            if (node is FootPlayer p && p != this && p.Name == key) return _bodyNamed = p;
        return null;
    }

    internal static Rideable? RideOfHost(Node3D host) => host switch
    {
        FootPlayer p when p.Ride != RideKind.OnFoot && !p.RidingAlong => VehicleOf(p),
        VehicleBody { Wrecked: false } v => v.Ride,
        IDeckHost h => h.DeckRide,
        _ => null,
    };

    /// <summary>The node whose transform is section <paramref name="k"/>'s frame, as drawn now.</summary>
    internal static Node3D? SectionFrame(Node3D host, int k) => host switch
    {
        // a train's cars (#2135): each car's rig, top level and posed on the track, driven or parked
        FootPlayer { _visual: TrainVisual train } => k >= 0 && k < train.Rigs.Length ? train.Rigs[k] : null,
        VehicleBody { Visual: TrainVisual parked } => k >= 0 && k < parked.Rigs.Length ? parked.Rigs[k] : null,
        FootPlayer p => k == 0 ? p._visual : p.GetNodeOrNull<Node3D>($"Section{k}")?.GetNodeOrNull<Node3D>("Visual"),
        // a parked vehicle has no model on a headless peer (a check): its own node is its frame then
        VehicleBody v => k == 0 ? v.Visual ?? v : v.Visual?.GetNodeOrNull<Node3D>($"Section{k}"),
        IDeckHost h => h.DeckFrame(k),
        _ => null,
    };

    private static byte DoorsOfHost(Node3D host) => host switch
    {
        // a freighter's open ramp: down on the ground, level in the air (#420)
        FootPlayer { Ride: RideKind.Freighter } f => Avatar.FreighterLayout.DeckDoors(f.BusDoors,
            f.Vehicle is Airliner own ? !own.State.OnGround : Airliner.LookOf(f.Anim).Airborne),
        // the AN-124's ramps have a slope for standing and one for kneeling (#419)
        FootPlayer p => Airliner.DeckDoors(p.Ride, p.BusDoors),
        VehicleBody { Kind: RideKind.Freighter } parked => Avatar.FreighterLayout.DeckDoors(parked.BusDoors, parked.Ride is Airliner { State.OnGround: false }
            || parked.Velocity.LengthSquared() > Airliner.FlyingSpeed * Airliner.FlyingSpeed),
        VehicleBody v => Airliner.DeckDoors(v.Kind, v.BusDoors),
        IDeckHost h => h.DeckDoors,
        _ => 0,
    };

    /// <summary>A train's cars as drawn now (#2135), driven or parked; null for anything else.</summary>
    private static AnimatableBody3D[]? TrainCarsOf(Node3D host) =>
        ((host is FootPlayer p ? p._visual : (host as VehicleBody)?.Visual) as TrainVisual)?.Cars;

    /// <summary>
    /// A train's doors as a deck reads them (#2135): every door of every car together, open from half open (the driver's
    /// <c>Train.Doors</c>, a copy's <c>Anim.Y</c>, a parked train's flags). Null for anything else.
    /// </summary>
    private static byte? TrainDoorsOf(Node3D host) => host switch
    {
        // a copy's from its pose: its own ride object is idle there (its Doors stay 0)
        FootPlayer { Ride: RideKind.Train } copy when !copy.IsMultiplayerAuthority() => copy.Anim.Y > 0.5f ? (byte)0xFF : (byte)0,
        FootPlayer { _ride: Train own } => own.Doors > 0.5f ? (byte)0xFF : (byte)0,
        VehicleBody { Ride: Train parked } => parked.DoorsWanted ? (byte)0xFF : (byte)0,
        _ => null,
    };

    /// <summary>
    /// How a vehicle moves over the ground, level, as measured from where it is drawn: what a player
    /// stepping on or off takes away or keeps (its rise and fall come with the carrying). Not its
    /// published velocity: a bus standing still published 33 m/s (a body's velocity is not its
    /// motion), and a passenger boarding it shot up through its roof.
    /// </summary>
    private Vector3 VelocityOfHost(Node3D host) =>
        _decks.TryGetValue(KeyOf(host), out var set) && set.Measured ? set.Velocity : Vector3.Zero;

    /// <summary>A frame's yaw, as a node's <c>Rotation.Y</c> (its back, +Z, on the level).</summary>
    private static float YawOf(Transform3D frame) => Mathf.Atan2(frame.Basis.Z.X, frame.Basis.Z.Z);

    // ---- this player's own peer: the decks as collision, carried with them ----------------------

    /// <summary>
    /// Every frame, after the vehicles' copies have moved (<c>ProcessPriority</c>): each deck nearby
    /// is put where its vehicle is drawn now, and a player aboard goes with its section, turning
    /// with it. Collision and player move together, so nothing between them moves at all.
    /// </summary>
    private void CarryOnDeck(float dt)
    {
        // a car, a truck or a bike driven into a hold (#418, FootPlayer.Hold.cs): carried by the carrier
        if (InHoldRide)
        {
            CarryInHold(dt);
            return;
        }
        if (_ride != null || RidingWith != 0)
        {
            if (Aboard) LeaveDeck(keepVelocity: false);
            ClearDecks();
            return;
        }
        // a player's train changing form (#2135, FootPlayer.TrainAboard.cs): DeckOn moved to its new key, held until it is here
        bool holding = FollowMovedDeck();
        // The vehicle under this player stopped being one here (its driver got out: it is a parked
        // vehicle now, or somebody else's, arriving a round trip later). Its deck would follow the
        // driver's walking body: carried on at its last speed until the vehicle is back, then aboard.
        if (!holding && Aboard && (HostNamed(DeckOn) is not { } under || RideOfHost(under) is not { Walkable: true }))
        {
            var speed = _decks.TryGetValue(DeckOn, out var gone) ? gone.Velocity : Vector3.Zero;
            var world = Velocity + speed;
            _handoverSpot = (DeckPos, DeckYaw, DeckSection);
            LeaveDeck(keepVelocity: false);
            Velocity = world;
            _deckWait = 2.5f;
            _deckWaitVelocity = world with { Y = 0 };
            _standInExit = null;
            _deckScan = 0;
        }
        // waiting for the deck to stand on: looked for every frame, not twice a second, so it and the
        // exception from the vehicle's hull come the frame the vehicle does — in between, the parked
        // bus closed round a player not excepted from it, and shoved them out onto its roof
        if (_deckWait > 0f && !Aboard) _deckScan = 0;
        // airstairs whose platform moved (#417): their deck follows it, a walker on it with it
        foreach (var set in _decks.Values)
            if (set.Ride is Airstairs stairs && set.Sections.Count > 0 && !ReferenceEquals(set.Sections[0].Deck, stairs.Decks[0])
                && !RaiseStairs(set, stairs)) _deckScan = 0;
        _deckScan -= dt;
        if (_deckScan <= 0) { _deckScan = 0.5; ScanDecks(); }
        PlaceDecks(dt);

        if (holding || !Aboard || !_decks.TryGetValue(DeckOn, out var mine) || SectionFrame(mine.Host, DeckSection) is not { } section) return;
        var now = section.GlobalTransform.Orthonormalized();

        // seated on its seat's section (#2235): put back on the seat, not carried by the frame's motion since the last frame,
        // whose float rounding stayed in the place it publishes and walked it off the seat on every other peer
        if (Sitting && _sitAboard != null && DeckSection == _sitSection)
        {
            if (_deckCarried)
            {
                float seatTurn = MathX.WrapAngle(YawOf(now) - YawOf(_carriedFrom));
                Rotation = new Vector3(0, Rotation.Y + seatTurn, 0);
                _viewYaw += seatTurn;
            }
            (GlobalPosition, DeckPos) = DeckCarry.Place(null, now, GlobalPosition, _sitBodyLocal);
            Velocity = Vector3.Zero;
            _carriedFrom = now;
            _deckCarried = true;
            DeckYaw = MathX.WrapAngle(Rotation.Y - YawOf(now));
            return;
        }

        if (_deckCarried)
        {
            // the section's whole motion since the last frame: along, round, and (a ship's deck,
            // #303) pitching and rolling, so the walker rises and falls with the spot they stand on
            var delta = now * _carriedFrom.AffineInverse();
            float turn = MathX.WrapAngle(YawOf(now) - YawOf(_carriedFrom));
            var carried = delta * GlobalPosition;
            if (dt > 0f)
            {
                // how the deck under the walker moves (a rolling deck swings a walker high on it)
                var spot = ((carried - GlobalPosition) / dt) with { Y = 0 };
                if (spot.Length() < MotionCaps(mine.Ride).Jump) _deckSpotVel = _deckSpotValid ? _deckSpotVel.Lerp(spot, 1f - Mathf.Exp(-10f * dt)) : spot;
                _deckSpotValid = true;
            }
            GlobalPosition = carried;
            Rotation = new Vector3(0, Rotation.Y + turn, 0);
            _viewYaw += turn;
            // the velocity is the vehicle's frame's: it turns with it (all of its turn for a body floating in it, #1493)
            Velocity = Floating ? delta.Basis.Orthonormalized() * Velocity : new Basis(Vector3.Up, turn) * Velocity;
        }
        _carriedFrom = now;
        _deckCarried = true;
        DeckPos = now.AffineInverse() * GlobalPosition;
        DeckYaw = MathX.WrapAngle(Rotation.Y - YawOf(now));
    }

    /// <summary>Every deck built here put where its vehicle is drawn now, its door parts switched by the doors; each vehicle's level velocity measured.</summary>
    private void PlaceDecks(float dt)
    {
        foreach (var set in _decks.Values)
        {
            if (dt > 0f && SectionFrame(set.Host, 0) is { } first && IsInstanceValid(first) && first.IsInsideTree())
            {
                var pos = first.GlobalPosition;
                if (set.Measured)
                {
                    var raw = ((pos - set.LastPos) / dt) with { Y = 0 };
                    // a jump of the drawn frame (a copy appearing, a teleport) is not motion
                    if (raw.Length() < MotionCaps(set.Ride).Jump) set.Velocity = set.Velocity.Lerp(raw, MathX.Damp(10f, dt));
                }
                set.LastPos = pos;
                set.Measured = true;
            }
            byte doors = TrainDoorsOf(set.Host) ?? DoorsOfHost(set.Host);
            foreach (var (deck, body, doorParts) in set.Sections)
            {
                var frame = SectionFrame(set.Host, deck.Section);
                bool here = frame != null && IsInstanceValid(frame) && frame.IsInsideTree();
                body.CollisionLayer = here ? DeckLayer : 0;
                if (!here) continue;
                body.GlobalTransform = frame!.GlobalTransform.Orthonormalized();
                foreach (var (shape, box) in doorParts)
                {
                    bool open = (doors >> box.Door & 1) != 0;
                    shape.Disabled = box.Part == DeckPart.DoorShut ? open : !open;
                    // a steamer's open plank tilts to the pier's head alongside (#383), as it is drawn
                    if (open && box.Part == DeckPart.DoorStep && set.Ride is Steamer) FitPlank(shape, box.Door, frame.GlobalTransform);
                }
            }
        }
    }

    /// <summary>
    /// Airstairs rising or sinking (#417): their deck's boxes moved in place to the new height (the
    /// same boxes, so no body is made again under a walker), and a walker standing on them lifted with
    /// the floor under their feet. False when the deck changed shape (the gate): built again then.
    /// </summary>
    private bool RaiseStairs(DeckSet set, Airstairs stairs)
    {
        var (old, body, doorParts) = set.Sections[0];
        var deck = stairs.Decks[0];
        if (old.Boxes.Length != deck.Boxes.Length || body.GetChildCount() != deck.Boxes.Length) return false;
        for (int i = 0; i < deck.Boxes.Length; i++)
            if (body.GetChild(i) is CollisionShape3D { Shape: BoxShape3D shape } node)
            {
                var b = deck.Boxes[i];
                if (shape.Size != b.Size) shape.Size = b.Size;
                node.Transform = new Transform3D(b.Basis, b.Centre);
            }
        if (DeckOn == set.Key && !float.IsNaN(set.StairsHeight) && SectionFrame(set.Host, 0) is { } frame)
        {
            // authored station = −node z; the floor under the walker there, before and after
            float z = -(frame.GlobalTransform.AffineInverse() * GlobalPosition).Z;
            float rise = AirstairsLayout.FloorAt(stairs.DeckHeight, z) - AirstairsLayout.FloorAt(set.StairsHeight, z);
            if (rise > 0f) GlobalPosition += Vector3.Up * rise;
        }
        set.StairsHeight = stairs.DeckHeight;
        set.Sections[0] = (deck, body, doorParts);
        return true;
    }

    /// <summary>The plank's box laid as <see cref="World.GangwayFit"/> says, moved only when it changes (a centimetre).</summary>
    private void FitPlank(CollisionShape3D shape, int door, Transform3D frame)
    {
        var (run, drop) = World.GangwayFit.Of(frame, door);
        var key = (Mathf.RoundToInt(run * 100f), Mathf.RoundToInt(drop * 100f));
        ulong id = shape.GetInstanceId();
        if (_plankFits.TryGetValue(id, out var was) && was == key) return;
        _plankFits[id] = key;
        if (shape.Shape is not BoxShape3D b) return;
        var box = SteamerMeshBuilder.PlankBox(door, key.Item1 / 100f, key.Item2 / 100f);
        b.Size = box.Size;
        shape.Transform = new Transform3D(box.Basis, box.Centre);
    }

    /// <summary>Each plank shape's fit as last laid (centimetres of run and drop), so it is moved only on a change.</summary>
    private readonly Dictionary<ulong, (int, int)> _plankFits = new();

    /// <summary>
    /// The origin moved (#185, offline): the deck state kept in world space moves with it. The frame
    /// it was carried from, above all: stale, the next carry jumps the player by the whole shift.
    /// </summary>
    private void ShiftDeck(Core.OriginShift shift)
    {
        _carriedFrom = shift.Apply(_carriedFrom);
        _deckWaitVelocity = shift.Direction(_deckWaitVelocity);
        _deckFrameVel = shift.Direction(_deckFrameVel);
        _deckSpotVel = shift.Direction(_deckSpotVel);
        _deckAccel = shift.Direction(_deckAccel);
        _stumble = shift.Direction(_stumble);
        foreach (var set in _decks.Values)
        {
            set.LastPos = shift.Point(set.LastPos);
            set.Velocity = shift.Direction(set.Velocity);
        }
        if (_standInExit is { } e)
            _standInExit = (shift.Point(e.Door), shift.Direction(e.Right), e.Side, shift.Apply(e.Frame), e.Vehicle, shift.Point(e.From));
    }

    /// <summary>Builds the decks of walkable vehicles that came near and frees those that left.</summary>
    /// <param name="holdsOnly">Driving (#418): only the vehicles with a hold to drive into.</param>
    private void ScanDecks(bool holdsOnly = false)
    {
        var near = new List<Node3D>();
        foreach (var p in GetTree().GetNodesInGroup(Group).OfType<FootPlayer>())
            if (p != this && RideOfHost(p) is { Walkable: true } walked && (!holdsOnly || HasHolds(walked))
                && p.GlobalPosition.DistanceTo(GlobalPosition) < DeckReachOf(walked)) near.Add(p);
        foreach (var v in VehicleManager.Instance?.GetChildren().OfType<VehicleBody>() ?? Enumerable.Empty<VehicleBody>())
            // only once its frame stands on the ground (VehicleBody.Posed): a frame later it jumps there
            if (RideOfHost(v) is { Walkable: true } parked && (!holdsOnly || HasHolds(parked)) && v.Posed
                && v.GlobalPosition.DistanceTo(GlobalPosition) < DeckReachOf(parked)) near.Add(v);
        // the server's traffic buses (#2105 B1b), once drawn where they are
        foreach (var h in DeckHosts.All)
            if (h is IDeckHost { DeckReady: true } && RideOfHost(h) is { Walkable: true } bus && (!holdsOnly || HasHolds(bus))
                && h.GlobalPosition.DistanceTo(GlobalPosition) < DeckReachOf(bus)) near.Add(h);

        var keys = near.Select(KeyOf).ToHashSet();
        foreach (var gone in _decks.Keys.Where(k => !keys.Contains(k) || !IsInstanceValid(_decks[k].Host)).ToList())
        {
            if (gone == DeckOn) continue;   // never pull the floor from under a player standing on it
            FreeDeck(_decks[gone]);
            _decks.Remove(gone);
        }
        foreach (var host in near)
        {
            string key = KeyOf(host);
            if (_decks.TryGetValue(key, out var known) && known.Host == host
                && (known.Ride is not Airstairs || ReferenceEquals(known.Sections[0].Deck, known.Ride.Decks[0]))
                && (known.Decks == null || ReferenceEquals(known.Decks, RideOfHost(host)!.Decks) && ReferenceEquals(known.Cars, TrainCarsOf(host)))) continue;
            if (known != null) FreeDeck(known);
            _decks[key] = BuildDeck(host, key, RideOfHost(host)!);
        }
        if (ProcessPriority != DeckPriority) ProcessPriority = DeckPriority;
    }

    private DeckSet BuildDeck(Node3D host, string key, Rideable ride)
    {
        // its velocity starts as the vehicle publishes it (level, sane), until its motion is measured
        var start = host switch { VehicleBody v => v.Velocity, FootPlayer p => p.WorldVelocity, _ => Vector3.Zero } with { Y = 0 };
        var set = new DeckSet { Host = host, Key = key, Ride = ride, Velocity = start.LimitLength(MotionCaps(ride).Start) };
        if (ride is Airstairs built) set.StairsHeight = built.DeckHeight;
        if (ride is Train) { set.Decks = ride.Decks; set.Cars = TrainCarsOf(host); }
        foreach (var deck in ride.Decks)
        {
            var body = new StaticBody3D { Name = $"Deck_{key.Replace(':', '_')}_{deck.Section}", TopLevel = true, CollisionLayer = 0, CollisionMask = 0 };
            body.AddToGroup(DeckGroup);
            // created where it stands: put there after entering the world, Jolt sweeps a body from the
            // origin to its place in the next step, and a deck's roof swept up through the player
            // standing in the aisle, who came out on top of it (#162)
            if (SectionFrame(host, deck.Section) is { } at && at.IsInsideTree()) body.Transform = at.GlobalTransform.Orthonormalized();
            var doorParts = new List<(CollisionShape3D, DeckBox)>();
            foreach (var box in deck.Boxes)
            {
                var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Transform = new Transform3D(box.Basis, box.Centre) };
                body.AddChild(shape);
                if (box.Part != DeckPart.Solid) doorParts.Add((shape, box));
            }
            AddChild(body);
            // never in the way of the vehicle it is the deck of: simulated on this peer too (a bot's shuttle offline,
            // #1498), its hull met the deck put inside it every frame and was shoved out at 147 m/s, a crash
            if (host is PhysicsBody3D carrier) body.AddCollisionExceptionWith(carrier);
            foreach (var part in host.GetChildren().OfType<PhysicsBody3D>()) body.AddCollisionExceptionWith(part);
            set.Sections.Add((deck, body, doorParts));
        }
        // the vehicle's own hull is not in the way of a player walking up to it or inside it: its deck is
        if (host is CollisionObject3D hull) set.Excepted.Add(hull);
        // a traffic bus's sections (#2105 B1b): their solid boxes, which its deck replaces for a walker at it
        if (host is IDeckHost own)
            foreach (var part in own.DeckHulls)
            {
                set.Excepted.Add(part);
                foreach (var (_, body, _) in set.Sections) if (part is PhysicsBody3D pb) body.AddCollisionExceptionWith(pb);
            }
        set.Excepted.AddRange(host.GetChildren().OfType<CharacterBody3D>().Where(c => c.Name.ToString().StartsWith("Section")));
        // a train's cars (#2135): each car with a deck, whose deck is what stops a walker there (a loco's box stays solid)
        if ((host is FootPlayer driver ? driver._visual : (host as VehicleBody)?.Visual) is TrainVisual train)
            foreach (var deck in ride.Decks)
                if (deck.Section < train.Cars.Length) set.Excepted.Add(train.Cars[deck.Section]);
        foreach (var other in set.Excepted) AddCollisionExceptionWith(other);
        set.HullExcepted = true;
        return set;
    }

    /// <summary>
    /// The vehicle's own hull is out of the way only of a player at its deck (#378): aboard, waiting
    /// for it, or within a metre of it, the vehicle's own rule for its guests (<see cref="WatchGuests"/>).
    /// Excepted from the hull as long as the deck was built (30 m and more), a swimmer swam through a
    /// parked steamer's hull, under its deck. Each physics step before the walk; built excepted, so
    /// a deck arriving round a player still lets them be. Boats only: the walk onto
    /// any other deck (airstairs, a bus) starts outside that metre (#417's stairs were blocked).
    /// </summary>
    private void ExceptHulls()
    {
        foreach (var set in _decks.Values)
        {
            bool near = set.Ride is not Boat || set.Key == DeckOn || _deckWait > 0f || NearDeck(set);
            if (near == set.HullExcepted) continue;
            set.HullExcepted = near;
            foreach (var other in set.Excepted)
            {
                if (!IsInstanceValid(other)) continue;
                if (near) AddCollisionExceptionWith(other);
                else RemoveCollisionExceptionWith(other);
            }
        }
    }

    private bool NearDeck(DeckSet set)
    {
        foreach (var (deck, _, _) in set.Sections)
            if (SectionFrame(set.Host, deck.Section) is { } frame && IsInstanceValid(frame) && frame.IsInsideTree()
                && deck.Contains(frame.GlobalTransform.Orthonormalized().AffineInverse() * GlobalPosition, 1f))
                return true;
        return false;
    }

    private void FreeDeck(DeckSet set)
    {
        // out of the physics now: freed at the end of the frame, a step could still stand on it
        foreach (var (_, body, _) in set.Sections) if (IsInstanceValid(body)) { body.CollisionLayer = 0; body.QueueFree(); }
        foreach (var other in set.Excepted) if (IsInstanceValid(other)) RemoveCollisionExceptionWith(other);
    }

    /// <summary>Off any deck and every deck body out of the physics now (getting into a vehicle).</summary>
    private void LeaveDecksNow()
    {
        if (Aboard) LeaveDeck(keepVelocity: false);
        _deckWait = 0f;
        _standInExit = null;
        _handoverSpot = null;
        foreach (var set in _decks.Values)
            foreach (var (_, body, _) in set.Sections)
                if (IsInstanceValid(body)) { body.CollisionLayer = 0; body.ProcessMode = ProcessModeEnum.Disabled; }
        ClearDecks();
    }

    private void ClearDecks()
    {
        _plankFits.Clear();
        if (_decks.Count == 0) return;
        foreach (var set in _decks.Values) FreeDeck(set);
        _decks.Clear();
    }

    /// <summary>
    /// Every physics step before the walk: whether this player stands in a deck's aboard volume (it
    /// boards or steps off as it walks in or out), and the push of the vehicle's accelerations.
    /// True while it is held in the air waiting for a deck that is not here yet: the walk is skipped.
    /// </summary>
    private bool DeckPhysics(float dt)
    {
        ExceptHulls();
        // which deck it stands in, if any: the one it is on first, a little stickier than the others
        // (a bus's two halves overlap only in the bellows). Measured where the deck's body stands
        // (put there in the last _Process: the frame the walker collides with and is carried from),
        // not where the vehicle is drawn now: stepped in the physics, a vehicle leads its deck by its
        // motion since that frame, 1.1 m a step at 68 m/s, several steps in a long frame, and a walker
        // on the aft end of a flying freighter's ramp read as out of it and fell (#542).
        (DeckSet Set, VehicleDeck Deck, Transform3D Frame)? Inside()
        {
            foreach (var set in _decks.Values.OrderBy(s => s.Key == DeckOn ? 0 : 1))
                foreach (var (deck, body, _) in set.Sections)
                {
                    // a train's old form while its riders move to its new one (#2135): not stood in again
                    if (_deckMoveUntil > 0 && set.Key == _deckMoveFrom) continue;
                    // a vehicle freed since the last deck refresh (a playtest scenario clearing its bus, #751) is skipped until then
                    if (!IsInstanceValid(set.Host) || SectionFrame(set.Host, deck.Section) is not { } node || !IsInstanceValid(node)) continue;
                    var frame = IsInstanceValid(body) && body.CollisionLayer != 0 ? body.GlobalTransform : node.GlobalTransform.Orthonormalized();
                    var local = frame.AffineInverse() * GlobalPosition;
                    bool current = set.Key == DeckOn && deck.Section == DeckSection;
                    if (deck.Contains(local, current ? 0.15f : 0f)) return (set, deck, frame);
                }
            return null;
        }

        if (Inside() is { } at)
        {
            if (!Aboard)
            {
                var handover = _handoverSpot;
                BoardDeck(at.Set, at.Deck.Section, at.Frame);
                // a train driven from its other end numbers its cars from there (#2135): its spot is that car's only if it is here
                if (handover is { } h && h.Section == at.Deck.Section && at.Deck.Contains(h.Spot, 0f)
                    && (at.Set.Ride is not Train || (at.Frame * h.Spot).DistanceTo(GlobalPosition) < 1.5f))
                {
                    GlobalPosition = at.Frame * h.Spot;
                    Rotation = new Vector3(0, YawOf(at.Frame) + h.Yaw, 0);
                }
            }
            else if (at.Set.Key != DeckOn || at.Deck.Section != DeckSection)
            {
                // into the other half of an articulated bus, or another vehicle: relative to it now
                if (at.Set.Key != DeckOn && HostNamed(DeckOn) is { } old) Velocity += VelocityOfHost(old) - VelocityOfHost(at.Set.Host);
                DeckOn = at.Set.Key;
                DeckSection = at.Deck.Section;
                _carriedFrom = at.Frame;
                _deckCarried = true;
                // the place in the new section's frame with it, this step (#2135): written a frame apart, the two went out
                // in different sends and every other peer drew the walker a car's length away for one
                DeckPos = at.Frame.AffineInverse() * GlobalPosition;
                DeckYaw = MathX.WrapAngle(Rotation.Y - YawOf(at.Frame));
            }
            Sway(at.Set, at.Deck, at.Frame, dt);
            return false;
        }

        // a train changing form (#2135): held where it stands, aboard, until the new form's deck is here
        if (Aboard && _deckMoveUntil > 0)
        {
            Velocity = Vector3.Zero;
            return true;
        }
        if (Aboard) LeaveDeck(keepVelocity: true);
        if (_deckWait > 0f)
        {
            // stood up from a seat, or off the wheel, before this peer has the deck it stands on
            _deckWait -= dt;
            if (_deckWait <= 0f) _handoverSpot = null;
            GlobalPosition += _deckWaitVelocity * dt;
            Velocity = _deckWaitVelocity;
            if (_deckWait <= 0f && _standInExit is { } exit)
            {
                // the parked vehicle never came: out by its door, where it will stand, not in it
                var moved = GlobalPosition - exit.From;
                var frame = exit.Frame with { Origin = exit.Frame.Origin + moved };
                _standInExit = null;
                GlobalPosition = FindExit(exit.Door + moved, exit.Right, exit.Side, frame, exit.Vehicle, grounded: true);
            }
            return true;
        }
        return false;
    }

    /// <summary>Steps aboard: from now on carried, its velocity the vehicle's frame's, only the deck solid.</summary>
    private void BoardDeck(DeckSet set, int section, Transform3D frame)
    {
        _stumble = Vector3.Zero;
        DeckOn = set.Key;
        DeckSection = section;
        _carriedFrom = frame;
        _deckCarried = true;
        _deckSpotValid = false;
        _deckWait = 0f;
        _standInExit = null;
        _handoverSpot = null;
        _deckFrameValid = false;
        Velocity -= VelocityOfHost(set.Host);
        // a spacecraft's deck (#1493): at rest in it. Its motion is past what a deck measures (7.7 km/s in orbit, the drive's
        // thousands), and what was left over flung the walker through the cabin
        if (set.Ride is Airliner { Spec.Spacecraft: true }) Velocity = Vector3.Zero;
        CollisionMask = DeckLayer;
        _capsule.Radius = AboardRadius;
    }

    /// <summary>Off the deck (out of a door, or into a seat): the world's again, at the vehicle's speed plus its own if it steps off.</summary>
    private void LeaveDeck(bool keepVelocity)
    {
        if (keepVelocity && HostNamed(DeckOn) is { } host) Velocity += VelocityOfHost(host);
        DeckOn = "";
        _deckCarried = false;
        _deckFrameValid = false;
        if (Floating) StopFloating();
        CollisionMask = _walkMask;
        _capsule.Radius = BodyRadius;
    }

    /// <summary>
    /// The vehicle's accelerations, felt standing (<see cref="PassengerService.Inertia"/>): none
    /// (steady), a little and a hard hit knocks you down (sway), all of it (full). Holding a pole or a
    /// rail takes most of it.
    /// </summary>
    private void Sway(DeckSet set, VehicleDeck deck, Transform3D frame, float dt)
    {
        var mode = PassengerService.Inertia;
        if (dt <= 0f) return;
        // The vehicle's acceleration from its velocity, smoothed before and after: a copy's drawn
        // position is interpolated and its velocity arrives 30 times a second, and differentiating
        // either raw read every step as a lurch (a standing passenger was knocked over at 3 km/h).
        // A turn shows as the velocity turning: the push out of a bend comes with it.
        var velocity = VelocityOfHost(set.Host);
        // a ship's deck (#303): the spot the walker stands on, which its roll and pitch swing about too
        // and an airliner's cabin pitches and banks with it (#416)
        bool tilting = set.Ride is Boat or Airliner;
        if (tilting && _deckSpotValid) velocity = _deckSpotVel;
        if (!_deckFrameValid) { _deckFrameVel = velocity; _deckAccel = Vector3.Zero; _hardFor = 0f; }
        var smooth = _deckFrameVel.Lerp(velocity, MathX.Damp(8f, dt));
        var accel = (smooth - _deckFrameVel) / dt;
        _deckFrameVel = smooth;
        _deckFrameValid = true;
        _deckAccel = _deckAccel.Lerp(accel with { Y = 0 }, MathX.Damp(5f, dt));
        if (mode == PassengerService.DeckInertia.Steady) return;

        var local = frame.AffineInverse() * GlobalPosition;
        // holding on: standing by a pole (the rails overhead would be everywhere, so they do not count)
        bool holding = deck.Holds.Any(h => new Vector2(local.X, local.Z).DistanceTo(h) < 0.35f);
        bool full = mode == PassengerService.DeckInertia.Full;
        MaxDeckAccel = Mathf.Max(MaxDeckAccel, _deckAccel.Length());
        // A stumble of its own, not added to the walk: the walk eases its velocity to what the
        // stick asks at 12 m/s², more than any bus brakes, and ate every push whole. The feet's grip
        // takes the stumble back, the vehicle's acceleration feeds it; holding a pole takes most of it.
        float share = (full ? 1f : 0.45f) * (holding ? 0.25f : 1f);
        float grip = full ? 2f : 1.5f;
        float cap = full ? 3f : 1f;
        _stumble -= _deckAccel * share * dt;
        if (tilting)
        {
            // a deck heeled or trimmed is a slope: gravity along it pushes downhill, the feet take it back
            var up = frame.Basis.Y.Normalized();
            var downhill = new Vector3(up.X, 0f, up.Z) * Rideable.Gravity;
            _stumble += downhill * share * dt;
            MaxDeckTilt = Mathf.Max(MaxDeckTilt, Mathf.Acos(Mathf.Clamp(up.Y, -1f, 1f)));
        }
        _stumble = _stumble.MoveToward(Vector3.Zero, grip * dt).LimitLength(cap);
        if (IsOnFloor() && _stumble.LengthSquared() > 1e-4f) MoveAndCollide(_stumble * dt);
        // knocked down by a hard brake, a sharp swerve, a crash: one that lasts, not a jolt
        float a = _deckAccel.Length();
        float knock = (full ? 4.5f : 7f) * (holding ? 2f : 1f);
        _hardFor = a > knock ? _hardFor + dt : 0f;
        if (_hardFor > (full ? 0.25f : 0.35f) && _stunTimer <= 0f && IsOnFloor())
        {
            _stunTimer = 1.2f;
            _hardFor = 0f;
            _stumble -= _deckAccel.Normalized() * Mathf.Min(a * 0.2f, cap);
        }
    }

    /// <summary>The stumble the vehicle's accelerations give a standing player, m/s, in the world's axes.</summary>
    private Vector3 _stumble;

    /// <summary>For checks: the stumble now, m/s (world axes).</summary>
    public Vector3 Stumble => _stumble;

    /// <summary>For checks: the steepest a deck stood under this player since the last reset, rad (a ship's heel and trim).</summary>
    public float MaxDeckTilt { get; set; }

    /// <summary>The deck's own velocity under the walker (a ship's, #303), level, smoothed: from how the carry moved them.</summary>
    private Vector3 _deckSpotVel;
    private bool _deckSpotValid;

    /// <summary>For checks: the hardest acceleration of the vehicle felt aboard since the last reset, m/s².</summary>
    public float MaxDeckAccel { get; set; }

    // ---- the vehicle's side: players walking in it are not in the way of its hull ----------------

    private readonly HashSet<FootPlayer> _guests = new();
    private readonly List<PhysicsBody3D> _guestBodies = new();
    private Func<int, Node3D?>? _frameOfSection;

    /// <summary>
    /// The local host of a walkable vehicle, every physics step: the players walking up to its doors
    /// or about in it are excepted from its hull and its sections'. Without it, on the driver's peer
    /// a passenger's copy stepping into the doorway overlapped the hull and the bus was shoved aside
    /// and up by it: the doorway backed away from the passenger, who stalled on the step and popped
    /// onto the roof.
    /// </summary>
    private void IgnoreGuests()
    {
        // one list and one delegate, not a new pair every physics step
        _guestBodies.Clear();
        _guestBodies.Add(this);
        _guestBodies.AddRange(_sections);
        WatchGuests(this, _ride is { Walkable: true } ride && _visual != null ? ride : null, _guests, _guestBodies, _frameOfSection ??= k => SectionFrame(this, k));
    }

    /// <summary>
    /// Excepts from <paramref name="bodies"/> every player standing within a metre of <paramref name="ride"/>'s
    /// decks (or none, with no ride), and lets go of those who walked off. Shared with parked vehicles.
    /// </summary>
    public static void WatchGuests(Node node, Rideable? ride, HashSet<FootPlayer> guests, IReadOnlyList<PhysicsBody3D> bodies,
        Func<int, Node3D?> frameOf)
    {
        // every walkable vehicle asks each physics step (#2645): nothing is allocated, and nobody far off is looked at twice
        if (ride == null && guests.Count == 0) return;
        var here = ((Node3D)node).GlobalPosition;
        foreach (var p in InTree)
        {
            if (ride != null && p.GlobalPosition.DistanceSquaredTo(here) < GuestReach * GuestReach && !bodies.Contains(p) && AboutDecks(p, ride, frameOf))
            {
                if (guests.Add(p))
                    foreach (var body in bodies) body.AddCollisionExceptionWith(p);
            }
            else if (guests.Count > 0 && guests.Remove(p)) LetGo(p);
        }
        if (guests.Count == 0 || guests.IsSubsetOf(InTree)) return;
        foreach (var p in guests.Where(g => !InTree.Contains(g)).ToList())
        {
            guests.Remove(p);
            if (IsInstanceValid(p)) LetGo(p);
        }

        void LetGo(FootPlayer p)
        {
            foreach (var body in bodies) if (IsInstanceValid(body)) body.RemoveCollisionExceptionWith(p);
        }
    }

    /// <summary>Longer than any walkable vehicle from its origin to its end, m.</summary>
    private const float GuestReach = 150f;

    /// <summary>Within a metre of a deck, a car driven into its hold (#418), or up the ramp to it.</summary>
    private static bool AboutDecks(FootPlayer p, Rideable ride, Func<int, Node3D?> frameOf)
    {
        foreach (var deck in ride.Decks)
            if (frameOf(deck.Section) is { } frame && frame.GlobalTransform.AffineInverse() * p.GlobalPosition is var at
                && (deck.Contains(at, 1f) || InAnyBay(deck, at, 1.5f))) return true;
        return false;
    }

    // ---- door buttons, inside and out -----------------------------------------------------------

    /// <summary>
    /// The door button within a hand's reach of this player's chest, of any walkable vehicle near
    /// (driven, or parked), and whether that door is open; null when none.
    /// </summary>
    public (Node3D Host, int Door, bool Open)? ButtonInReach()
    {
        var chest = GlobalPosition + Vector3.Up * 1.1f;
        (Node3D, int, bool)? best = null;
        float bestDist = PassengerService.ButtonReach;
        var hosts = GetTree().GetNodesInGroup(Group).OfType<FootPlayer>().Where(p => p != this).Cast<Node3D>()
            .Concat(VehicleManager.Instance?.GetChildren().OfType<VehicleBody>() ?? Enumerable.Empty<VehicleBody>())
            .Concat(DeckHosts.All);
        foreach (var host in hosts)
        {
            if (RideOfHost(host) is not { Walkable: true } ride || host.GlobalPosition.DistanceTo(GlobalPosition) > DeckReachOf(ride)) continue;
            byte doors = DoorsOfHost(host);
            foreach (var deck in ride.Decks)
            {
                if (SectionFrame(host, deck.Section) is not { } frame) continue;
                foreach (var button in deck.Buttons)
                {
                    var at = frame.GlobalTransform * button.At;
                    float d = at.DistanceTo(chest);
                    // a ship's gangway buttons outside are pressed from the pier its plank reaches
                    // (1.3 m off the hull, #383): reached from that far, a bell-pull rather than a bus's push
                    if (ride is Steamer && (frame.GlobalTransform.Basis * button.Normal).Dot(chest - at) > 0f)
                        d -= ShipButtonReach - PassengerService.ButtonReach;
                    if (d < bestDist) { bestDist = d; best = (host, button.Door, (doors >> button.Door & 1) != 0); }
                }
            }
        }
        return best;
    }

    /// <summary>How far a ship's gangway button outside is reached from, m (a pier's face is 1.3 m off the hull).</summary>
    private const float ShipButtonReach = 1.9f;

    /// <summary>E or G at a door's button: the door opens or shuts, whoever presses it. True when there was one.</summary>
    private bool TryDoorButton()
    {
        if (_ride != null || RidingWith != 0 || ButtonInReach() is not { } button) return false;
        // a vehicle the server runs on a line (#2105): its buttons only reopen its doors during a dwell
        if (World.TransitService.Instance is { } transit && transit.IsTransit(World.TransitService.KeyOf(button.Host)))
        {
            transit.PressButton(World.TransitService.KeyOf(button.Host));
            return true;
        }
        switch (button.Host)
        {
            case VehicleBody parked: Vehicles?.ToggleDoor(parked, (byte)(1 << button.Door)); break;
            case FootPlayer host: PassengerService.Instance?.PressDoor(host, button.Door); break;
        }
        return true;
    }

    /// <summary>The host of a bus: somebody pressed one of its doors' buttons (the server checked they stand at it).</summary>
    public void DoorPressed(int door)
    {
        if (_ride is Truck { IsBus: true } bus) bus.ToggleDoor(door);
        else if (_ride is Steamer steamer && door is >= 0 and < Steamer.GangwayCount) steamer.DoorsOpen ^= (byte)(1 << door);
        else if (_ride is Airliner jet) jet.ToggleDoor(door);
    }

    // ---- seats and the wheel from the aisle ------------------------------------------------------

    /// <summary>
    /// The seat (or the wheel, 0) whose place to stand at is nearest a point, within reach; −1 when
    /// none. Measured to where you stand to take it (<see cref="AisleSpot"/>), not to the seat: the
    /// driver's seat is up on its platform, and a passenger seat beside it came out nearer.
    /// </summary>
    private static int SeatNear(Node3D host, Rideable ride, Vector3 point, float reach)
    {
        int best = -1;
        float bestDist = reach;
        for (int i = 0; i < ride.Seats.Length; i++)
        {
            if (AisleSpot(host, ride, i) is not { } spot) continue;
            float d = spot.DistanceTo(point);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        return best;
    }

    /// <summary>
    /// E walking aboard: sit in the seat in reach, or take the wheel. A parked vehicle is taken over
    /// (claimed), driverless from that seat or driven; in one somebody hosts, the server hands it out.
    /// </summary>
    private bool TryDeckSeat()
    {
        if (HostNamed(DeckOn) is not { } host || RideOfHost(host) is not { } ride) return false;
        int seat = SeatNear(host, ride, GlobalPosition, 1.3f);
        if (seat < 0) { PassengerService.Say("No seat within reach."); return true; }
        // an airport's aircraft (#2935): the seat of one's boarding pass
        if (Airports.Passenger.AirPassengers.SeatAt(this, ref seat)) return true;
        // a vehicle the server runs on a line (#2105), parked or hosted by its crew: its seats are the service's to hand
        // out, its wheel the crew's; never a claim, never a passenger's seat of a host
        if (World.TransitService.Instance is { } service && service.IsTransit(DeckOn))
        {
            if (seat == 0) { PassengerService.Say("That is the crew's place."); return true; }
            string key = DeckOn;
            service.AskSeat(key, seat, granted =>
            {
                if (granted < 0) PassengerService.Say("That seat is taken.");
                else if (IsInstanceValid(host)) TrySitAboard(host, granted);
            }, this);
            return true;
        }
        if (host is VehicleBody parked)
        {
            Vehicles?.Claim(parked, state => TakeVehicle(state, seat));
            return true;
        }
        if (host is not FootPlayer owner) return false;
        if (seat == 0)
        {
            if (owner.SeatIndex == 0) PassengerService.Say("Somebody is driving.");
            else PassengerService.Instance?.AskWheelOf(owner);
        }
        else PassengerService.Instance?.AskSeatAt(owner, seat);
        return true;
    }

    // ---- the stop button aboard a timetabled bus or tram (#2105 B2) -------------------------------

    /// <summary>How near a pole's stop button a standing rider must be (m, flat, in its section's frame).</summary>
    private const float StopButtonReach = 0.6f;

    /// <summary>
    /// Whether this rider may ask for the next stop now: aboard (standing at a pole's button, or seated by its own) a vehicle on a
    /// line that drives between stops, the stop not asked yet. False otherwise (the button then does what it did before).
    /// </summary>
    public bool StopButtonLive
    {
        get
        {
            if (!Aboard || World.TransitService.Instance is not { } transit || !transit.OnLine(DeckOn)) return false;
            if (transit.RecordOf(DeckOn) is not { Doors: World.TransitDwell.Phase.Driving, StopRequested: false }) return false;
            return Sitting || StopButtonInReach();
        }
    }

    /// <summary>A pole (its stop button at hand height) within <see cref="StopButtonReach"/> of where this rider stands.</summary>
    private bool StopButtonInReach()
    {
        if (!_decks.TryGetValue(DeckOn, out var set) || SectionFrame(set.Host, DeckSection) is not { } node) return false;
        var local = node.GlobalTransform.Orthonormalized().AffineInverse() * GlobalPosition;
        foreach (var (deck, _, _) in set.Sections)
            if (deck.Section == DeckSection && deck.Holds.Any(h => new Vector2(local.X, local.Z).DistanceTo(h) < StopButtonReach)) return true;
        return false;
    }

    /// <summary>
    /// The stop button: E or G at a pole standing, <c>request_stop</c> (G / X) seated, a VR hand gripping the button by the seat or
    /// on the pole (#2105 B2). The server lights the lamp for every peer. True when it was pressed.
    /// </summary>
    public bool TryRequestStop()
    {
        if (!StopButtonLive || World.TransitService.Instance is not { } transit) return false;
        transit.RequestStop(DeckOn, this);
        PassengerService.Say("Stop requested.");
        return true;
    }

    /// <summary>What E does walking about aboard, for the on-screen hints: sit down, take the wheel, or nothing in reach (null).</summary>
    public string? DeckHint
    {
        get
        {
            if (!Aboard || HostNamed(DeckOn) is not { } host || RideOfHost(host) is not { } ride) return null;
            if (HatchHint is { } hatch) return hatch;
            if (!Sitting && StopButtonLive) return "Request the stop";
            int seat = SeatNear(host, ride, GlobalPosition, 1.3f);
            if (seat < 0) return null;
            if (seat > 0) return Airports.Passenger.AirPassengers.SeatHint(this, seat) ?? "Sit down";
            if (World.TransitService.Instance?.IsTransit(DeckOn) == true) return null;   // the crew's (#2105)
            return host is FootPlayer { SeatIndex: 0 } ? null : "Take the wheel";
        }
    }

    /// <summary>
    /// On one's feet at <paramref name="spot"/> (world) inside a walkable vehicle, aboard as soon as its deck is here: for checks and
    /// bots that board without walking up the door (#2105). A player walks in through a door.
    /// </summary>
    public void StepAboardAt(Vector3 spot) => StandIn(spot, Vector3.Zero);

    /// <summary>Where standing up from <paramref name="seat"/> puts you: beside it, toward the aisle, on its floor (world).</summary>
    private static Vector3? AisleSpot(Node3D host, Rideable ride, int seat)
    {
        if (seat < 0 || seat >= ride.Seats.Length || SectionFrame(host, ride.Seats[seat].Section) is not { } frame) return null;
        var s = ride.Seats[seat];
        if (ride.StandSpot(seat) is { } own) return frame.GlobalTransform * own;
        // the driver's corner is a block to the walk: out past it, by the front door
        float step = seat == 0 ? 0.8f : 0.55f;
        var local = new Vector3(s.Hip.X - Mathf.Sign(s.Hip.X) * step, s.Floor + 0.05f, s.Hip.Z);
        return frame.GlobalTransform * local;
    }

    /// <summary>
    /// On one's feet at <paramref name="spot"/> in a walkable vehicle going at <paramref name="velocity"/>,
    /// aboard as soon as its deck is here. <paramref name="exit"/>: up from the wheel of a vehicle
    /// being parked, the way out by its door should its deck not come.
    /// </summary>
    private void StandIn(Vector3 spot, Vector3 velocity, (Vector3 Door, Vector3 Right, float Side, Transform3D Frame, Rideable Vehicle)? exit = null)
    {
        GlobalPosition = spot;
        Velocity = velocity;
        _deckWait = exit != null ? StandInWait : 2f;
        _deckWaitVelocity = velocity;
        _deckScan = 0;
        _standInExit = exit is { } e ? (e.Door, e.Right, e.Side, e.Frame, e.Vehicle, spot) : null;
    }

    /// <summary>A passenger in a walkable vehicle stands up into the aisle, at any speed.</summary>
    private bool StandUp()
    {
        var host = Host;
        if (host == null || VehicleOf(host) is not { Walkable: true } vehicle || AisleSpot(host, vehicle, SeatIndex) is not { } spot)
            return false;
        PassengerService.Instance?.LeaveSeat();
        var velocity = host.WorldVelocity;
        float yaw = host.GlobalRotation.Y + _lookYaw;
        if (_seated != null && IsInstanceValid(_seated)) _seated.QueueFree();
        _seated = null;
        RidingWith = 0;
        SeatIndex = 0;
        _host = null;
        _body.Disabled = false;
        _lookYaw = 0f;
        _viewYaw = yaw;
        Rotation = new Vector3(0, yaw, 0);
        RefreshVisual(force: true);
        _walkerHidden = false;
        StandIn(spot, velocity);
        return true;
    }

    // ---- every other peer: drawn from the vehicle's copy ----------------------------------------

    /// <summary>A remote copy aboard: where its vehicle is drawn, plus the published spot on it, eased. False when its vehicle is not here.</summary>
    private bool PlaceOnDeck(float dt)
    {
        if (HostNamed(DeckOn) is not { } host) { _deckShownValid = false; return false; }
        // DeckSection comes on change (reliable), DeckPos with every send: across a train's joint (#2135) one can land a send
        // before the other, a place read in the wrong car's frame, a car's length away. Until they agree (the section new but
        // the place not, or the place a jump in the same section), the last spot is held, a moment at most
        int section = DeckSection;
        var pos = DeckPos;
        // just boarded, and only that is known so far (#2606): drawn where it was, not at the vehicle's origin
        if (!_deckShownValid && pos == _deckPosOff && _deckHeld < BoardHoldMax) { _deckHeld += dt; return false; }
        bool newSection = _deckShownValid && section != _deckShownSection && pos == _deckPosSeen;
        bool jumped = _deckShownValid && section == _deckShownSection && _deckShown.DistanceTo(pos) >= 1f;
        bool hold = (newSection || jumped) && _deckHeld < DeckHoldMax;
        _deckHeld = hold ? _deckHeld + dt : 0f;
        _deckPosSeen = pos;
        if (hold) (section, pos) = (_deckShownSection, _deckShown);
        if (SectionFrame(host, section) is not { } node) { _deckShownValid = false; return false; }
        // eased between sends, but a jump (just boarded, just stood up, into the next car of a train: another frame) is taken at once
        bool same = _deckShownValid && _deckShownSection == section && _deckShown.DistanceTo(pos) < 1f;
        _deckShown = same ? _deckShown.Lerp(pos, MathX.Damp(14f, dt)) : pos;
        _deckShownValid = true;
        _deckShownSection = section;
        var frame = node.GlobalTransform.Orthonormalized();
        GlobalPosition = frame * _deckShown;
        Rotation = new Vector3(0, YawOf(frame) + DeckYaw, 0);
        return true;
    }
}
