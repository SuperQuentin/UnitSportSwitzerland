using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Vehicles;

namespace UnitSport.Player;

/// <summary>
/// The vehicles' decks a body walks about on (#162, <c>docs/notes/player/walk-aboard.md</c>). On this player's own peer every
/// walkable vehicle nearby gets its deck as collision (<see cref="FootPlayer.DeckLayer"/>), put every frame where the vehicle is
/// drawn, and a body aboard is carried along in that same frame, its velocity kept relative to the vehicle; it sways, stumbles
/// and is knocked down by what the vehicle does (<see cref="Physics"/>). Every other peer draws it from the vehicle's copy and
/// the published spot (<see cref="PlaceShown"/>). What is replicated (<see cref="FootPlayer.DeckOn"/>, its section, spot and
/// heading) and what a host is stay on <see cref="FootPlayer"/>.
/// </summary>
public sealed class PlayerDecks(FootPlayer player)
{
    private readonly FootPlayer _body = player;

    /// <summary>For checks: how many walkable vehicles' decks are built round this player now.</summary>
    public int SetsBuilt => _decks.Count;

    /// <summary>For checks: this player has built <paramref name="host"/>'s deck (its collision is here to stand on).</summary>
    public bool HasDeckOf(Node3D host) => _decks.TryGetValue(FootPlayer.KeyOf(host), out var set) && set.Host == host;

    /// <summary>Decks are built for walkable vehicles whose middle is this near, m (a bus's).</summary>
    private const float DeckReach = 30f;

    /// <summary>
    /// How near a walkable vehicle's middle must be for its decks to be built: <see cref="DeckReach"/>,
    /// or its decks' farthest reach from the middle plus 10 m when that is more (#303: a walker at the
    /// bow of a 76 m steamer is 38 m from its middle, and had no deck under them at 30).
    /// </summary>
    internal static float ReachOf(Rideable ride)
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
    internal sealed class DeckSet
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

    /// <summary>The section frame this player was last carried from.</summary>
    private Transform3D _carriedFrom;
    private bool _deckCarried;
    /// <summary>Aboard: the section frame this player is carried in, where its deck's body stands (a check aims in it, #542).</summary>
    public Transform3D? Frame => _body.Aboard && _deckCarried ? _carriedFrom : null;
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

    /// <summary>
    /// How a vehicle moves over the ground, level, as measured from where it is drawn: what a player
    /// stepping on or off takes away or keeps (its rise and fall come with the carrying). Not its
    /// published velocity: a bus standing still published 33 m/s (a body's velocity is not its
    /// motion), and a passenger boarding it shot up through its roof.
    /// </summary>
    internal Vector3 VelocityOfHost(Node3D host) =>
        host is Vehicles.VehicleBody { OnRails: true } railed ? railed.Velocity with { Y = 0 } :
        host is IDeckHost { DeckVelocity: { } own } ? own with { Y = 0 } :
        _decks.TryGetValue(FootPlayer.KeyOf(host), out var set) && set.Measured ? set.Velocity : Vector3.Zero;

    // ---- this player's own peer: the decks as collision, carried with them ----------------------

    /// <summary>
    /// Every frame, after the vehicles' copies have moved (<c>ProcessPriority</c>): each deck nearby
    /// is put where its vehicle is drawn now, and a player aboard goes with its section, turning
    /// with it. Collision and player move together, so nothing between them moves at all.
    /// </summary>
    internal void Carry(float dt)
    {
        // a car, a truck or a bike driven into a hold (#418, FootPlayer.Hold.cs): carried by the carrier
        if (_body.InHoldRide)
        {
            _body.CarryInHold(dt);
            return;
        }
        if (_body.Vehicle != null || _body.RidingWith != 0)
        {
            if (_body.Aboard) Leave(keepVelocity: false);
            Clear();
            return;
        }
        // a player's train changing form (#2135, FootPlayer.TrainAboard.cs): DeckOn moved to its new key, held until it is here
        bool holding = _body.FollowMovedDeck();
        // The vehicle under this player stopped being one here (its driver got out: it is a parked
        // vehicle now, or somebody else's, arriving a round trip later). Its deck would follow the
        // driver's walking body: carried on at its last speed until the vehicle is back, then aboard.
        if (!holding && _body.Aboard && (_body.HostNamed(_body.DeckOn) is not { } under || FootPlayer.RideOfHost(under) is not { Walkable: true }))
        {
            var speed = _decks.TryGetValue(_body.DeckOn, out var gone) ? gone.Velocity : Vector3.Zero;
            var world = _body.Velocity + speed;
            _handoverSpot = (_body.DeckPos, _body.DeckYaw, _body.DeckSection);
            Leave(keepVelocity: false);
            _body.Velocity = world;
            _deckWait = 2.5f;
            _deckWaitVelocity = world with { Y = 0 };
            _standInExit = null;
            _deckScan = 0;
        }
        // waiting for the deck to stand on: looked for every frame, not twice a second, so it and the
        // exception from the vehicle's hull come the frame the vehicle does — in between, the parked
        // bus closed round a player not excepted from it, and shoved them out onto its roof
        if (_deckWait > 0f && !_body.Aboard) _deckScan = 0;
        // airstairs whose platform moved (#417): their deck follows it, a walker on it with it
        foreach (var set in _decks.Values)
            if (set.Ride is Airstairs stairs && set.Sections.Count > 0 && !ReferenceEquals(set.Sections[0].Deck, stairs.Decks[0])
                && !RaiseStairs(set, stairs)) _deckScan = 0;
        KeepUp(dt);

        if (holding || !_body.Aboard || !_decks.TryGetValue(_body.DeckOn, out var mine) || FootPlayer.SectionFrame(mine.Host, _body.DeckSection) is not { } section) return;
        var now = section.GlobalTransform.Orthonormalized();

        // seated on its seat's section (#2235): put back on the seat, not carried by the frame's motion since the last frame,
        // whose float rounding stayed in the place it publishes and walked it off the seat on every other peer
        if (_body.Sitting && _body.SeatOnDeck is { } seatSpot)
        {
            // what the feet feel begins anew as one stands up (#2935): the speed from before one sat down, at the gate, against the one
            // in the air was a crash, and knocked over whoever got up
            _deckFrameValid = _deckSpotValid = false;
            _stumble = Vector3.Zero;
            if (_deckCarried)
            {
                float seatTurn = MathX.WrapAngle(FootPlayer.YawOf(now) - FootPlayer.YawOf(_carriedFrom));
                _body.Rotation = new Vector3(0, _body.Rotation.Y + seatTurn, 0);
                _body.LookYaw += seatTurn;
            }
            (_body.GlobalPosition, _body.DeckPos) = DeckCarry.Place(null, now, _body.GlobalPosition, seatSpot);
            _body.Velocity = Vector3.Zero;
            _carriedFrom = now;
            _deckCarried = true;
            _body.DeckYaw = MathX.WrapAngle(_body.Rotation.Y - FootPlayer.YawOf(now));
            return;
        }

        if (_deckCarried)
        {
            // the section's whole motion since the last frame: along, round, and (a ship's deck,
            // #303) pitching and rolling, so the walker rises and falls with the spot they stand on
            var delta = now * _carriedFrom.AffineInverse();
            float turn = MathX.WrapAngle(FootPlayer.YawOf(now) - FootPlayer.YawOf(_carriedFrom));
            var carried = delta * _body.GlobalPosition;
            if (dt > 0f)
            {
                // how the deck under the walker moves (a rolling deck swings a walker high on it)
                var spot = ((carried - _body.GlobalPosition) / dt) with { Y = 0 };
                if (spot.Length() < MotionCaps(mine.Ride).Jump) _deckSpotVel = _deckSpotValid ? _deckSpotVel.Lerp(spot, 1f - Mathf.Exp(-10f * dt)) : spot;
                _deckSpotValid = true;
            }
            _body.GlobalPosition = carried;
            _body.Rotation = new Vector3(0, _body.Rotation.Y + turn, 0);
            _body.LookYaw += turn;
            // the velocity is the vehicle's frame's: it turns with it (all of its turn for a body floating in it, #1493)
            _body.Velocity = _body.Floating ? delta.Basis.Orthonormalized() * _body.Velocity : new Basis(Vector3.Up, turn) * _body.Velocity;
        }
        _carriedFrom = now;
        _deckCarried = true;
        _body.DeckPos = now.AffineInverse() * _body.GlobalPosition;
        _body.DeckYaw = MathX.WrapAngle(_body.Rotation.Y - FootPlayer.YawOf(now));
    }

    /// <summary>Every deck built here put where its vehicle is drawn now, its door parts switched by the doors; each vehicle's level velocity measured.</summary>
    internal void Place(float dt)
    {
        foreach (var set in _decks.Values)
        {
            if (dt > 0f && FootPlayer.SectionFrame(set.Host, 0) is { } first && GodotObject.IsInstanceValid(first) && first.IsInsideTree())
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
            byte doors = FootPlayer.TrainDoorsOf(set.Host) ?? FootPlayer.DoorsOfHost(set.Host);
            foreach (var (deck, body, doorParts) in set.Sections)
            {
                var frame = FootPlayer.SectionFrame(set.Host, deck.Section);
                bool here = frame != null && GodotObject.IsInstanceValid(frame) && frame.IsInsideTree();
                body.CollisionLayer = here ? FootPlayer.DeckLayer : 0;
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
        if (_body.DeckOn == set.Key && !float.IsNaN(set.StairsHeight) && FootPlayer.SectionFrame(set.Host, 0) is { } frame)
        {
            // authored station = −node z; the floor under the walker there, before and after
            float z = -(frame.GlobalTransform.AffineInverse() * _body.GlobalPosition).Z;
            float rise = AirstairsLayout.FloorAt(stairs.DeckHeight, z) - AirstairsLayout.FloorAt(set.StairsHeight, z);
            if (rise > 0f) _body.GlobalPosition += Vector3.Up * rise;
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
    internal void Shift(Core.OriginShift shift)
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
    private void Scan(bool holdsOnly = false)
    {
        var near = new List<Node3D>();
        foreach (var p in _body.GetTree().GetNodesInGroup(FootPlayer.Group).OfType<FootPlayer>())
            if (p != _body && FootPlayer.RideOfHost(p) is { Walkable: true } walked && (!holdsOnly || FootPlayer.HasHolds(walked))
                && p.GlobalPosition.DistanceTo(_body.GlobalPosition) < ReachOf(walked)) near.Add(p);
        foreach (var v in VehicleManager.Instance?.GetChildren().OfType<VehicleBody>() ?? Enumerable.Empty<VehicleBody>())
            // only once its frame stands on the ground (VehicleBody.Posed): a frame later it jumps there
            if (FootPlayer.RideOfHost(v) is { Walkable: true } parked && (!holdsOnly || FootPlayer.HasHolds(parked)) && v.Posed
                && v.GlobalPosition.DistanceTo(_body.GlobalPosition) < ReachOf(parked)) near.Add(v);
        // the server's traffic buses (#2105 B1b), once drawn where they are
        foreach (var h in DeckHosts.All)
            if (h is IDeckHost { DeckReady: true } && FootPlayer.RideOfHost(h) is { Walkable: true } bus && (!holdsOnly || FootPlayer.HasHolds(bus))
                && h.GlobalPosition.DistanceTo(_body.GlobalPosition) < ReachOf(bus)) near.Add(h);

        var keys = near.Select(FootPlayer.KeyOf).ToHashSet();
        foreach (var gone in _decks.Keys.Where(k => !keys.Contains(k) || !GodotObject.IsInstanceValid(_decks[k].Host)).ToList())
        {
            if (gone == _body.DeckOn) continue;   // never pull the floor from under a player standing on it
            Free(_decks[gone]);
            _decks.Remove(gone);
        }
        foreach (var host in near)
        {
            string key = FootPlayer.KeyOf(host);
            if (_decks.TryGetValue(key, out var known) && known.Host == host
                && (known.Ride is not Airstairs || ReferenceEquals(known.Sections[0].Deck, known.Ride.Decks[0]))
                && (known.Decks == null || ReferenceEquals(known.Decks, FootPlayer.RideOfHost(host)!.Decks) && ReferenceEquals(known.Cars, FootPlayer.TrainCarsOf(host)))) continue;
            if (known != null) Free(known);
            _decks[key] = Build(host, key, FootPlayer.RideOfHost(host)!);
        }
        if (_body.ProcessPriority != _body.DeckPriority) _body.ProcessPriority = _body.DeckPriority;
    }

    private DeckSet Build(Node3D host, string key, Rideable ride)
    {
        // its velocity starts as the vehicle publishes it (level, sane), until its motion is measured
        var start = host switch { VehicleBody v => v.Velocity, FootPlayer p => p.WorldVelocity, _ => Vector3.Zero } with { Y = 0 };
        var set = new DeckSet { Host = host, Key = key, Ride = ride, Velocity = start.LimitLength(MotionCaps(ride).Start) };
        if (ride is Airstairs built) set.StairsHeight = built.DeckHeight;
        if (ride is Train) { set.Decks = ride.Decks; set.Cars = FootPlayer.TrainCarsOf(host); }
        foreach (var deck in ride.Decks)
        {
            var body = new StaticBody3D { Name = $"Deck_{key.Replace(':', '_')}_{deck.Section}", TopLevel = true, CollisionLayer = 0, CollisionMask = 0 };
            body.AddToGroup(FootPlayer.DeckGroup);
            // created where it stands: put there after entering the world, Jolt sweeps a body from the
            // origin to its place in the next step, and a deck's roof swept up through the player
            // standing in the aisle, who came out on top of it (#162)
            if (FootPlayer.SectionFrame(host, deck.Section) is { } at && at.IsInsideTree()) body.Transform = at.GlobalTransform.Orthonormalized();
            var doorParts = new List<(CollisionShape3D, DeckBox)>();
            foreach (var box in deck.Boxes)
            {
                var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = box.Size }, Transform = new Transform3D(box.Basis, box.Centre) };
                body.AddChild(shape);
                if (box.Part != DeckPart.Solid) doorParts.Add((shape, box));
            }
            _body.AddChild(body);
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
        if (FootPlayer.TrainCarsOf(host) is { } cars)
            foreach (var deck in ride.Decks)
                if (deck.Section < cars.Length) set.Excepted.Add(cars[deck.Section]);
        foreach (var other in set.Excepted) _body.AddCollisionExceptionWith(other);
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
            bool near = set.Ride is not Boat || set.Key == _body.DeckOn || _deckWait > 0f || NearDeck(set);
            if (near == set.HullExcepted) continue;
            set.HullExcepted = near;
            foreach (var other in set.Excepted)
            {
                if (!GodotObject.IsInstanceValid(other)) continue;
                if (near) _body.AddCollisionExceptionWith(other);
                else _body.RemoveCollisionExceptionWith(other);
            }
        }
    }

    private bool NearDeck(DeckSet set)
    {
        foreach (var (deck, _, _) in set.Sections)
            if (FootPlayer.SectionFrame(set.Host, deck.Section) is { } frame && GodotObject.IsInstanceValid(frame) && frame.IsInsideTree()
                && deck.Contains(frame.GlobalTransform.Orthonormalized().AffineInverse() * _body.GlobalPosition, 1f))
                return true;
        return false;
    }

    private void Free(DeckSet set)
    {
        // out of the physics now: freed at the end of the frame, a step could still stand on it
        foreach (var (_, body, _) in set.Sections) if (GodotObject.IsInstanceValid(body)) { body.CollisionLayer = 0; body.QueueFree(); }
        foreach (var other in set.Excepted) if (GodotObject.IsInstanceValid(other)) _body.RemoveCollisionExceptionWith(other);
    }

    /// <summary>Off any deck and every deck body out of the physics now (getting into a vehicle).</summary>
    internal void LeaveNow()
    {
        if (_body.Aboard) Leave(keepVelocity: false);
        _deckWait = 0f;
        _standInExit = null;
        _handoverSpot = null;
        foreach (var set in _decks.Values)
            foreach (var (_, body, _) in set.Sections)
                if (GodotObject.IsInstanceValid(body)) { body.CollisionLayer = 0; body.ProcessMode = Node.ProcessModeEnum.Disabled; }
        Clear();
    }

    internal void Clear()
    {
        _plankFits.Clear();
        if (_decks.Count == 0) return;
        foreach (var set in _decks.Values) Free(set);
        _decks.Clear();
    }

    /// <summary>
    /// Every physics step before the walk: whether this player stands in a deck's aboard volume (it
    /// boards or steps off as it walks in or out), and the push of the vehicle's accelerations.
    /// True while it is held in the air waiting for a deck that is not here yet: the walk is skipped.
    /// </summary>
    internal bool Physics(float dt)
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
            foreach (var set in _decks.Values.OrderBy(s => s.Key == _body.DeckOn ? 0 : 1))
                foreach (var (deck, body, _) in set.Sections)
                {
                    // a train's old form while its riders move to its new one (#2135): not stood in again
                    if (_body.WasOnTrainAs(set.Key)) continue;
                    // a vehicle freed since the last deck refresh (a playtest scenario clearing its bus, #751) is skipped until then
                    if (!GodotObject.IsInstanceValid(set.Host) || FootPlayer.SectionFrame(set.Host, deck.Section) is not { } node || !GodotObject.IsInstanceValid(node)) continue;
                    var frame = GodotObject.IsInstanceValid(body) && body.CollisionLayer != 0 ? body.GlobalTransform : node.GlobalTransform.Orthonormalized();
                    var local = frame.AffineInverse() * _body.GlobalPosition;
                    bool current = set.Key == _body.DeckOn && deck.Section == _body.DeckSection;
                    if (deck.Contains(local, current ? 0.15f : 0f)) return (set, deck, frame);
                }
            return null;
        }

        if (Inside() is { } at)
        {
            if (!_body.Aboard)
            {
                var handover = _handoverSpot;
                Board(at.Set, at.Deck.Section, at.Frame);
                // a train driven from its other end numbers its cars from there (#2135): its spot is that car's only if it is here
                if (handover is { } h && h.Section == at.Deck.Section && at.Deck.Contains(h.Spot, 0f)
                    && (at.Set.Ride is not Train || (at.Frame * h.Spot).DistanceTo(_body.GlobalPosition) < 1.5f))
                {
                    _body.GlobalPosition = at.Frame * h.Spot;
                    _body.Rotation = new Vector3(0, FootPlayer.YawOf(at.Frame) + h.Yaw, 0);
                }
            }
            else if (at.Set.Key != _body.DeckOn || at.Deck.Section != _body.DeckSection)
            {
                // into the other half of an articulated bus, or another vehicle: relative to it now
                if (at.Set.Key != _body.DeckOn && _body.HostNamed(_body.DeckOn) is { } old) _body.Velocity += VelocityOfHost(old) - VelocityOfHost(at.Set.Host);
                _body.DeckOn = at.Set.Key;
                _body.DeckSection = at.Deck.Section;
                _carriedFrom = at.Frame;
                _deckCarried = true;
                // the place in the new section's frame with it, this step (#2135): written a frame apart, the two went out
                // in different sends and every other peer drew the walker a car's length away for one
                _body.DeckPos = at.Frame.AffineInverse() * _body.GlobalPosition;
                _body.DeckYaw = MathX.WrapAngle(_body.Rotation.Y - FootPlayer.YawOf(at.Frame));
            }
            Sway(at.Set, at.Deck, at.Frame, dt);
            return false;
        }

        // a train changing form (#2135): held where it stands, aboard, until the new form's deck is here
        if (_body.Aboard && _body.DeckMoving)
        {
            _body.Velocity = Vector3.Zero;
            return true;
        }
        if (_body.Aboard) Leave(keepVelocity: true);
        if (_deckWait > 0f)
        {
            // stood up from a seat, or off the wheel, before this peer has the deck it stands on
            _deckWait -= dt;
            if (_deckWait <= 0f) _handoverSpot = null;
            _body.GlobalPosition += _deckWaitVelocity * dt;
            _body.Velocity = _deckWaitVelocity;
            if (_deckWait <= 0f && _standInExit is { } exit)
            {
                // the parked vehicle never came: out by its door, where it will stand, not in it
                var moved = _body.GlobalPosition - exit.From;
                var frame = exit.Frame with { Origin = exit.Frame.Origin + moved };
                _standInExit = null;
                _body.GlobalPosition = _body.FindExit(exit.Door + moved, exit.Right, exit.Side, frame, exit.Vehicle, grounded: true);
            }
            return true;
        }
        return false;
    }

    /// <summary>Steps aboard: from now on carried, its velocity the vehicle's frame's, only the deck solid.</summary>
    private void Board(DeckSet set, int section, Transform3D frame)
    {
        _stumble = Vector3.Zero;
        _body.DeckOn = set.Key;
        _body.DeckSection = section;
        _carriedFrom = frame;
        _deckCarried = true;
        _deckSpotValid = false;
        _deckWait = 0f;
        _standInExit = null;
        _handoverSpot = null;
        _deckFrameValid = false;
        _body.Velocity -= VelocityOfHost(set.Host);
        // a spacecraft's deck (#1493): at rest in it. Its motion is past what a deck measures (7.7 km/s in orbit, the drive's
        // thousands), and what was left over flung the walker through the cabin
        if (set.Ride is Airliner { Spec.Spacecraft: true }) _body.Velocity = Vector3.Zero;
        _body.CollisionMask = FootPlayer.DeckLayer;
        _body.SetBodyRadius(AboardRadius);
    }

    /// <summary>Off the deck (out of a door, or into a seat): the world's again, at the vehicle's speed plus its own if it steps off.</summary>
    internal void Leave(bool keepVelocity)
    {
        if (keepVelocity && _body.HostNamed(_body.DeckOn) is { } host) _body.Velocity += VelocityOfHost(host);
        _body.DeckOn = "";
        _deckCarried = false;
        _deckFrameValid = false;
        if (_body.Floating) _body.StopFloating();
        _body.CollisionMask = _body.WalkMask;
        _body.SetBodyRadius(FootPlayer.BodyRadius);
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
        // air traffic's (#2935) says itself how fast it goes: measured from a frame to the next, 230 m/s read as anything from 0 to 460,
        // and a passenger on their feet in the cruise was knocked down again and again
        bool railed = set.Host is Vehicles.VehicleBody { OnRails: true };
        if (tilting && !railed && _deckSpotValid) velocity = _deckSpotVel;
        if (!_deckFrameValid) { _deckFrameVel = velocity; _deckAccel = Vector3.Zero; _hardFor = 0f; }
        var smooth = _deckFrameVel.Lerp(velocity, MathX.Damp(8f, dt));
        var accel = (smooth - _deckFrameVel) / dt;
        _deckFrameVel = smooth;
        _deckFrameValid = true;
        _deckAccel = _deckAccel.Lerp(accel with { Y = 0 }, MathX.Damp(5f, dt));
        if (mode == PassengerService.DeckInertia.Steady) return;

        var local = frame.AffineInverse() * _body.GlobalPosition;
        // holding on: standing by a pole (the rails overhead would be everywhere, so they do not count)
        bool holding = deck.Holds.Any(h => new Vector2(local.X, local.Z).DistanceTo(h) < 0.35f);
        bool full = mode == PassengerService.DeckInertia.Full;
        MaxAccel = Mathf.Max(MaxAccel, _deckAccel.Length());
        // A stumble of its own, not added to the walk: the walk eases its velocity to what the
        // stick asks at 12 m/s², more than any bus brakes, and ate every push whole. The feet's grip
        // takes the stumble back, the vehicle's acceleration feeds it; holding a pole takes most of it.
        float share = (full ? 1f : 0.45f) * (holding ? 0.25f : 1f);
        // (a floor pitched for the climb is stood on; only more than that makes one stagger)
        float grip = railed ? 4f : full ? 2f : 1.5f;
        float cap = full ? 3f : 1f;
        _stumble -= _deckAccel * share * dt;
        var felt = _deckAccel;
        if (tilting)
        {
            // a deck heeled or trimmed is a slope: gravity along it pushes downhill, the feet take it back
            var up = frame.Basis.Y.Normalized();
            var downhill = new Vector3(up.X, 0f, up.Z) * Rideable.Gravity;
            _stumble += downhill * share * dt;
            // banked into its turn, an aircraft pushes its passengers into the floor, not over
            if (railed) felt -= downhill;
            MaxTilt = Mathf.Max(MaxTilt, Mathf.Acos(Mathf.Clamp(up.Y, -1f, 1f)));
        }
        _stumble = _stumble.MoveToward(Vector3.Zero, grip * dt).LimitLength(cap);
        if (_body.IsOnFloor() && _stumble.LengthSquared() > 1e-4f) _body.MoveAndCollide(_stumble * dt);
        // knocked down by a hard brake, a sharp swerve, a crash: one that lasts, not a jolt
        float a = felt.Length();
        float knock = (full ? 4.5f : 7f) * (holding ? 2f : 1f);
        _hardFor = a > knock ? _hardFor + dt : 0f;
        if (_hardFor > (full ? 0.25f : 0.35f) && _body.StunTimer <= 0f && _body.IsOnFloor())
        {
            _body.StunTimer = 1.2f;
            _hardFor = 0f;
            _stumble -= felt.Normalized() * Mathf.Min(a * 0.2f, cap);
        }
    }

    /// <summary>The stumble the vehicle's accelerations give a standing player, m/s, in the world's axes.</summary>
    private Vector3 _stumble;

    /// <summary>For checks: the stumble now, m/s (world axes).</summary>
    public Vector3 Stumble => _stumble;

    /// <summary>For checks: the steepest a deck stood under this player since the last reset, rad (a ship's heel and trim).</summary>
    public float MaxTilt { get; set; }

    /// <summary>The deck's own velocity under the walker (a ship's, #303), level, smoothed: from how the carry moved them.</summary>
    private Vector3 _deckSpotVel;
    private bool _deckSpotValid;

    /// <summary>For checks: the hardest acceleration of the vehicle felt aboard since the last reset, m/s².</summary>
    public float MaxAccel { get; set; }

    /// <summary>
    /// On one's feet at <paramref name="spot"/> in a walkable vehicle going at <paramref name="velocity"/>,
    /// aboard as soon as its deck is here. <paramref name="exit"/>: up from the wheel of a vehicle
    /// being parked, the way out by its door should its deck not come.
    /// </summary>
    internal void StandIn(Vector3 spot, Vector3 velocity, (Vector3 Door, Vector3 Right, float Side, Transform3D Frame, Rideable Vehicle)? exit = null)
    {
        _body.GlobalPosition = spot;
        _body.Velocity = velocity;
        _deckWait = exit != null ? StandInWait : 2f;
        _deckWaitVelocity = velocity;
        _deckScan = 0;
        _standInExit = exit is { } e ? (e.Door, e.Right, e.Side, e.Frame, e.Vehicle, spot) : null;
    }

    // ---- every other peer: drawn from the vehicle's copy ----------------------------------------

    /// <summary>A remote copy aboard: where its vehicle is drawn, plus the published spot on it, eased. False when its vehicle is not here.</summary>
    internal bool PlaceShown(float dt)
    {
        if (_body.HostNamed(_body.DeckOn) is not { } host) { _deckShownValid = false; return false; }
        // DeckSection comes on change (reliable), DeckPos with every send: across a train's joint (#2135) one can land a send
        // before the other, a place read in the wrong car's frame, a car's length away. Until they agree (the section new but
        // the place not, or the place a jump in the same section), the last spot is held, a moment at most
        int section = _body.DeckSection;
        var pos = _body.DeckPos;
        // just boarded, and only that is known so far (#2606): drawn where it was, not at the vehicle's origin
        if (!_deckShownValid && pos == _deckPosOff && _deckHeld < BoardHoldMax) { _deckHeld += dt; return false; }
        bool newSection = _deckShownValid && section != _deckShownSection && pos == _deckPosSeen;
        bool jumped = _deckShownValid && section == _deckShownSection && _deckShown.DistanceTo(pos) >= 1f;
        bool hold = (newSection || jumped) && _deckHeld < DeckHoldMax;
        _deckHeld = hold ? _deckHeld + dt : 0f;
        _deckPosSeen = pos;
        if (hold) (section, pos) = (_deckShownSection, _deckShown);
        if (FootPlayer.SectionFrame(host, section) is not { } node) { _deckShownValid = false; return false; }
        // eased between sends, but a jump (just boarded, just stood up, into the next car of a train: another frame) is taken at once
        bool same = _deckShownValid && _deckShownSection == section && _deckShown.DistanceTo(pos) < 1f;
        _deckShown = same ? _deckShown.Lerp(pos, MathX.Damp(14f, dt)) : pos;
        _deckShownValid = true;
        _deckShownSection = section;
        var frame = node.GlobalTransform.Orthonormalized();
        _body.GlobalPosition = frame * _deckShown;
        _body.Rotation = new Vector3(0, FootPlayer.YawOf(frame) + _body.DeckYaw, 0);
        return true;
    }

    // ---- for the body's other parts (a hold, a train changing form, a seat, free fall) ------------

    /// <summary>The decks built here now.</summary>
    internal Dictionary<string, DeckSet>.ValueCollection Sets => _decks.Values;

    /// <summary>The decks of the vehicle this body is aboard, when they are built here.</summary>
    internal DeckSet? Mine => _decks.GetValueOrDefault(_body.DeckOn);

    /// <summary>The section frame this body was last carried from, or null when it has not been carried yet.</summary>
    internal Transform3D? CarriedFrom => _deckCarried ? _carriedFrom : null;

    /// <summary>Carried on from this frame of the section it is on.</summary>
    internal void CarryFrom(Transform3D frame)
    {
        _carriedFrom = frame;
        _deckCarried = true;
    }

    /// <summary>On another section, or none: the next carry starts afresh there.</summary>
    internal void Uncarry() => _deckCarried = false;

    /// <summary>The vehicles near are looked for again at the next frame.</summary>
    internal void ScanSoon() => _deckScan = 0;

    /// <summary>No longer waiting for a deck to stand on.</summary>
    internal void StopWaiting() => _deckWait = 0f;

    /// <summary>The spot kept from a vehicle whose driver got out is not taken again.</summary>
    internal void ForgetHandover() => _handoverSpot = null;

    /// <summary>The feet are steady: no stumble left.</summary>
    internal void Steady() => _stumble = Vector3.Zero;

    /// <summary>Seconds left waiting for a deck to stand on.</summary>
    internal float Waiting => _deckWait;

    /// <summary>The vehicles near looked for twice a second, and their decks put where they are drawn.</summary>
    internal void KeepUp(float dt, bool holdsOnly = false)
    {
        _deckScan -= dt;
        if (_deckScan <= 0) { _deckScan = 0.5; Scan(holdsOnly); }
        Place(dt);
    }

    /// <summary>On other peers, off a deck: the spot last drawn on one is forgotten, the next is taken as it comes.</summary>
    internal void ForgetShown() => (_deckShownValid, _deckHeld, _deckPosOff) = (false, 0f, _body.DeckPos);
}
