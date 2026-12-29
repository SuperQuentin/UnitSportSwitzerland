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

    /// <summary>The decks built round this body, and how it is carried on one.</summary>
    public PlayerDecks Decks => _decksOf ??= new PlayerDecks(this);
    private PlayerDecks? _decksOf;

    /// <summary>Seated on its seat's own section: the body's spot in that section's frame.</summary>
    internal Vector3? SeatOnDeck => _sitAboard != null && DeckSection == _sitSection ? _sitBodyLocal : null;

    /// <summary>The on-foot collision mask, decks included (set in _Ready).</summary>
    internal uint WalkMask { get; private set; }

    /// <summary>The capsule's width: a person's aboard, a little more outside.</summary>
    internal void SetBodyRadius(float radius) => _capsule.Radius = radius;

    /// <summary>For checks: the three seats nearest, with their distances, in the vehicle this player walks about in.</summary>
    public string SeatsNearHere()
    {
        if (HostNamed(DeckOn) is not { } host || RideOfHost(host) is not { } ride) return "-";
        return string.Join(" ", ride.Seats.Select((s, i) => (i, AisleSpot(host, ride, i) is { } spot ? spot.DistanceTo(GlobalPosition) : 99f))
            .OrderBy(x => x.Item2).Take(3).Select(x => $"{x.i}:{x.Item2:F2}"));
    }

    // ---- falling and getting up in a vehicle that moves (#2935) ---------------------------------

    /// <summary>The deck and the height on it the feet left the floor at; "" off a deck.</summary>
    private (string Deck, float Y) _leftDeck = ("", 0f);
    /// <summary>The last safe spot in the frame of the deck it was on; "" where it was on the ground.</summary>
    private (string Deck, int Section, Vector3 Pos) _safeDeck = ("", 0, Vector3.Zero);

    private void LeftDeckFloor() => _leftDeck = (Aboard ? DeckOn : "", DeckPos.Y);

    /// <summary>
    /// A landing on the deck one left the floor of is no harder than the drop in the vehicle itself. A cabin that pitches lets go of the
    /// feet again and again without a fall, and the speed that gathers meanwhile knocked a standing passenger out in the climb.
    /// </summary>
    private void CapDeckFall()
    {
        if (Aboard && DeckOn == _leftDeck.Deck) _fallSpeed = Mathf.Min(_fallSpeed, Mathf.Sqrt(2f * Gravity * Mathf.Max(0f, _leftDeck.Y - DeckPos.Y)));
    }

    private void RememberSafeAboard() => _safeDeck = Aboard ? (DeckOn, DeckSection, DeckPos) : ("", 0, Vector3.Zero);

    /// <summary>Back on one's feet aboard: at the last safe spot on this deck, else where one lies. False off a deck.</summary>
    private bool ReviveAboard()
    {
        if (!Aboard) return false;
        if (_safeDeck.Deck == DeckOn && _safeDeck.Section == DeckSection && HostNamed(DeckOn) is { } host && SectionFrame(host, DeckSection) is { } frame)
            GlobalPosition = frame.GlobalTransform.Orthonormalized() * _safeDeck.Pos + Vector3.Up * 0.1f;
        Velocity = Vector3.Zero;
        _fallSpeed = 0f;
        return true;
    }

    /// <summary>For checks: whether the body has been put on the ground it stands on (never below it).</summary>
    public bool Placed => _placed;

    /// <summary>For checks: the states that take the walk over.</summary>
    public string WalkState => $"wait {Decks.Waiting:F2} mantle {Walk.Mantling} stun {_stunTimer:F2} slide {Walk.Sliding} placed {_placed} walk {(WalkControls != null)}";

    /// <summary>Knocked down (a hard hit, a vehicle's hard brake): lying, no control, for a moment.</summary>
    public bool Stunned => _stunTimer > 0f;

    // ---- hosts ---------------------------------------------------------------------------------

    internal static string KeyOf(Node3D host) => host switch
    {
        FootPlayer p => p.Name.ToString(),
        // a server traffic bus (#2105 B1b): its own key
        IDeckHost h => h.DeckKey,
        _ => "v:" + host.Name,
    };

    internal Node3D? HostNamed(string key) => key.StartsWith("v:")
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

    internal static byte DoorsOfHost(Node3D host) => host switch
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
    internal static AnimatableBody3D[]? TrainCarsOf(Node3D host) =>
        ((host is FootPlayer p ? p._visual : (host as VehicleBody)?.Visual) as TrainVisual)?.Cars;

    /// <summary>
    /// A train's doors as a deck reads them (#2135): every door of every car together, open from half open (the driver's
    /// <c>Train.Doors</c>, a copy's <c>Anim.Y</c>, a parked train's flags). Null for anything else.
    /// </summary>
    internal static byte? TrainDoorsOf(Node3D host) => host switch
    {
        // a copy's from its pose: its own ride object is idle there (its Doors stay 0)
        FootPlayer { Ride: RideKind.Train } copy when !copy.IsMultiplayerAuthority() => copy.Anim.Y > 0.5f ? (byte)0xFF : (byte)0,
        FootPlayer { _ride: Train own } => own.Doors > 0.5f ? (byte)0xFF : (byte)0,
        VehicleBody { Ride: Train parked } => parked.DoorsWanted ? (byte)0xFF : (byte)0,
        _ => null,
    };

    /// <summary>A frame's yaw, as a node's <c>Rotation.Y</c> (its back, +Z, on the level).</summary>
    internal static float YawOf(Transform3D frame) => Mathf.Atan2(frame.Basis.Z.X, frame.Basis.Z.Z);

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
    /// Whoever says it is aboard (<see cref="DeckOn"/>) is one wherever it is drawn: a copy is put on its vehicle once a frame,
    /// and in a long frame the vehicle steps up to eight times without it. An A320 at 110 m/s was 14 m ahead of the car in its
    /// hold by then, took it for one that had driven out, and flew into it (#2817).
    /// </summary>
    public static void WatchGuests(Node node, Rideable? ride, HashSet<FootPlayer> guests, IReadOnlyList<PhysicsBody3D> bodies,
        Func<int, Node3D?> frameOf)
    {
        // every walkable vehicle asks each physics step (#2645): nothing is allocated, and nobody far off is looked at twice
        if (ride == null && guests.Count == 0) return;
        var here = ((Node3D)node).GlobalPosition;
        foreach (var p in InTree)
        {
            if (ride != null && !bodies.Contains(p)
                && (p.GlobalPosition.DistanceSquaredTo(here) < GuestReach * GuestReach && AboutDecks(p, ride, frameOf)
                    || p.DeckOn != "" && p.DeckOn == KeyOf((Node3D)node)))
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
            if (RideOfHost(host) is not { Walkable: true } ride || host.GlobalPosition.DistanceTo(GlobalPosition) > PlayerDecks.ReachOf(ride)) continue;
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

    /// <summary>A pilot's place in an airline's aircraft (#3344): nobody else's, whether it is on its way or stands about.</summary>
    private static bool CrewsSeat(Rideable ride, int seat) => seat < Airports.Passenger.SeatPlan.First && Airliner.IsAirports(ride.Kind);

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
        if (CrewsSeat(ride, seat)) { PassengerService.Say("That is the crew's place."); return true; }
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
        if (Decks.Mine is not { } set || SectionFrame(set.Host, DeckSection) is not { } node) return false;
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

    /// <summary>Out of the vehicle one walks or sits in, as if it had never been there: before being put somewhere else.</summary>
    public void LeaveDeck()
    {
        StandUpFromSeat();
        Decks.LeaveNow();
        Velocity = Vector3.Zero;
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
            if (seat < 0 || CrewsSeat(ride, seat)) return null;
            if (seat > 0) return Airports.Passenger.AirPassengers.SeatHint(this, seat) ?? "Sit down";
            if (World.TransitService.Instance?.IsTransit(DeckOn) == true) return null;   // the crew's (#2105)
            return host is FootPlayer { SeatIndex: 0 } ? null : "Take the wheel";
        }
    }

    /// <summary>
    /// On one's feet at <paramref name="spot"/> (world) inside a walkable vehicle, aboard as soon as its deck is here: for checks and
    /// bots that board without walking up the door (#2105). A player walks in through a door.
    /// </summary>
    public void StepAboardAt(Vector3 spot) => Decks.StandIn(spot, Vector3.Zero);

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
        Decks.StandIn(spot, velocity);
        return true;
    }

}
