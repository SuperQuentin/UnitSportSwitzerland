using Godot;
using UnitSport.Terrain;

namespace UnitSport.Vehicles;

/// <summary>
/// Owns every vehicle standing in the world, at <c>World/Vehicles</c> on the server and on every
/// client alike — the path has to match, because RPCs and the spawner route by node path.
///
/// <para>
/// Offline it simply adds and frees <see cref="VehicleBody"/> nodes. Online the server decides:
/// a client asks to <see cref="Park"/> a vehicle (it got out, or crashed) and the server spawns it
/// for everyone through <c>World/VehicleSpawner</c>; a client asks to <see cref="Claim"/> one (it
/// wants to get in) and the server removes it for everyone and hands its state back, so two
/// players can never drive off in the same helicopter. The client that parked a vehicle simulates
/// it — client authority, as for the players themselves.
/// </para>
/// </summary>
public partial class VehicleManager : Node3D, Core.IOriginContainer
{
    /// <summary>Recorded for the movie studio (#775).</summary>
    public override void _EnterTree() => Movie.ReplayWatch.Container(this);

    public const string NodeName = "Vehicles";

    public IWorldGround? Terrain { get; set; }

    /// <summary>This peer's origin: vehicle states carry LV95 (#185), its bodies stand in world space.</summary>
    public Core.WorldOrigin Origin { get; private set; } = null!;

    /// <summary>Where the players are, for despawning what nobody is near.</summary>
    public Func<IEnumerable<Vector3>>? PlayerPositions { get; set; }

    private MultiplayerSpawner? _spawner;
    private int _counter;
    private Action<VehicleState>? _pendingClaim;
    private readonly HashSet<string> _claimed = new();
    /// <summary>Server: vehicles each peer took out of the world and has not put back yet.</summary>
    private readonly VehicleLedger _driving = new();

    /// <summary>
    /// Server: may this peer put a vehicle into the world that it did not take out of it, i.e. one
    /// it conjured from the travel menu? Null allows everything. Wired to "admin, or the race gave
    /// you that car" by <c>ServerWorld</c>; see <see cref="Core.Permissions"/> for why.
    /// </summary>
    public Func<long, VehicleState, bool>? MayPark { get; set; }

    /// <summary>Client: the server refused to park a vehicle this player spawned.</summary>
    public static event Action<string>? Refused;
    /// <summary>Drops the subscribers a world left behind when it was freed (<see cref="Core.WorldStatics"/>).</summary>
    internal static void ResetEvents() => Refused = null;
    private double _housekeeping;

    // ---- object containers (#689) ----------------------------------------------------------

    /// <summary>
    /// Server: true for a vehicle the object containers keep (put to sleep far from everyone,
    /// never cleared as lonely). Null: every vehicle is cleared as lonely, as before.
    /// </summary>
    public Func<VehicleBody, bool>? Keeps { get; set; }

    /// <summary>Server: a vehicle by this name is asleep in a container; nothing may be placed under it meanwhile.</summary>
    public Func<string, bool>? Filed { get; set; }

    /// <summary>Server: a vehicle is about to leave the world for good (claimed): the containers write that down first.</summary>
    public Action<VehicleBody>? Removing { get; set; }

    /// <summary>Spawns <paramref name="state"/> for everyone, a new oid given unless it keeps its own (a woken one, #689).</summary>
    private VehicleBody? Spawn(VehicleState state, bool keepOid = false)
    {
        if (!keepOid || state.Oid == 0) state = state with { Oid = VehicleState.NewOid() };
        return _spawner!.Spawn(state.ToDict()) as VehicleBody;
    }

    /// <summary>
    /// The server: a train its driver (<paramref name="driverKey"/>, the body's name) just parked as <paramref name="body"/>
    /// (#2135): its riders and their seats are the parked train's from this tick on (<see cref="World.TransitService.Moved"/>).
    /// </summary>
    private static void TrainParked(string? driverKey, VehicleBody? body)
    {
        if (driverKey != null && body is { Ride: Player.Train }) World.TransitService.Instance?.Moved(driverKey, "v:" + body.Name);
    }

    /// <summary>The server: a parked train got back into by <paramref name="driverKey"/> (#2135): its riders and seats go to the driven train.</summary>
    private static void TrainTaken(VehicleBody vehicle, string? driverKey)
    {
        if (driverKey != null && vehicle.Ride is Player.Train) World.TransitService.Instance?.Moved("v:" + vehicle.Name, driverKey);
    }

    /// <summary>A claim is in flight for this vehicle: it must not be put to sleep under the claimant.</summary>
    public bool IsClaimed(string name) => _claimed.Contains(name);

    /// <summary>
    /// Server: brings a vehicle back from a container (#689), or hands a leaving player's vehicle
    /// to the server: exactly where it stood, asleep, the server its authority, its oid kept. Under
    /// its own name unless something holds that name now; the body it stood as until this moment does not. Returns the name it got.
    /// </summary>
    public string? Restore(VehicleState state)
    {
        if (!Multiplayer.IsServer() || _spawner == null) return null;
        string name = state.Name;
        // (freed, it would keep its name to the end of the frame, and a rented car is known by nothing else, #3226)
        if (!string.IsNullOrEmpty(name) && GetNodeOrNull(name) is { } old && old.IsQueuedForDeletion()) RemoveChild(old);
        if (string.IsNullOrEmpty(name) || HasNode(name)) name = $"veh_r_{++_counter}";
        Spawn(state with { Owner = 0, Name = name }, keepOid: true);
        return name;
    }

    /// <summary>
    /// A vehicle this far from every player, for this long, is cleared. Nearer and sooner where a standalone headset
    /// decides (#1112, offline): an airport's parked aircraft 4 km off kept its physics step at three times its cost.
    /// </summary>
    public static readonly float LonelyDistance = Core.Platform.IsStandaloneVr ? 1500f : 3000f;
    private static readonly double LonelyTime = Core.Platform.IsStandaloneVr ? 60 : 300;

    /// <summary>The manager of this process's world, if there is one.</summary>
    public static VehicleManager? Instance { get; private set; }

    public static VehicleManager Create(Node world, IWorldGround? terrain, Core.WorldOrigin origin)
    {
        var manager = new VehicleManager { Name = NodeName, Terrain = terrain, Origin = origin };
        world.AddChild(manager);
        manager._spawner = new MultiplayerSpawner
        {
            Name = "VehicleSpawner",
            SpawnPath = new NodePath("../" + NodeName),
            SpawnFunction = Callable.From((Variant data) =>
                (Node)VehicleBody.Create(VehicleState.FromDict(data.AsGodotDictionary()), manager.Terrain, manager.Origin)),
        };
        world.AddChild(manager._spawner);
        Instance = manager;
        return manager;
    }

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
    }

    private bool Online => Multiplayer.MultiplayerPeer is { } peer and not OfflineMultiplayerPeer
        && peer.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    /// <summary>Puts a vehicle into the world. <paramref name="driver"/>: who got out of it, where this process runs them (#2135: a train's riders go with it).</summary>
    public void Park(VehicleState state, Node? driver = null)
    {
        if (!Online)
        {
            var body = VehicleBody.Create(state with { SpawnedAt = VehicleState.Now }, Terrain, Origin);
            AddChild(body);
            TrainParked(driver?.Name, body);
            return;
        }
        // the server parking for a body it runs (a bot, #837): straight into the world, itself the authority.
        // An RPC to itself never arrives, and the car a bot left, wrecked or was thrown from vanished.
        if (Multiplayer.IsServer())
        {
            if (_spawner == null) return;
            TrainParked(driver?.Name, Spawn(state with { Owner = 0, Name = Kept(state.Name) ?? $"veh_srv_{++_counter}", SpawnedAt = VehicleState.Now }));
            return;
        }
        RpcId(1, MethodName.RequestPark, state.ToDict());
    }

    /// <summary>
    /// The name a parked vehicle keeps: a Battle Royale match's (<c>br_v…</c>, #837), so the match still clears
    /// it at the end and the containers never keep it for good. Renamed <c>veh_…</c>, a match car a player
    /// had driven outlived the match as a permanent world car. A Moon colony's rover too (<c>moonrover_…</c>, #1976):
    /// its depot knows it by that name, and a colonist parks it again after a drive. And a rented car (#2935), and an airport
    /// stand's aircraft (#3281): the stand stays empty while it is about; should there be another by then, one that the containers do not keep either. Null for any other, or one
    /// already taken.
    /// </summary>
    private string? Kept(string name) => World.AirportStands.IsStands(name) && GetNodeOrNull(name) != null ? $"{World.AirportStands.Prefix}left{++_counter}" :
        (name.StartsWith(BattleRoyale.BrLoot.VehiclePrefix) || name.StartsWith(World.Moon.MoonRoverDepot.Prefix) || World.AirportStands.IsStands(name) || Airports.Rental.RentalDesks.Instance?.Rented(name) == true) && GetNodeOrNull(name) == null ? name : null;

    /// <summary>
    /// Server: a vehicle for a body the server runs (a bot, #837), with the claim's checks and none of its
    /// RPC: still there, not burnt out, nobody else getting in. Its state for the bot's
    /// <c>FootPlayer.TakeVehicle</c>, or null.
    /// </summary>
    public VehicleState? ServerClaim(VehicleBody vehicle)
    {
        if (!Multiplayer.IsServer() || !Enterable(vehicle) || Airports.Rental.RentalDesks.Instance?.Rented(vehicle.Name) == true || !_claimed.Add(vehicle.Name)) return null;
        var state = vehicle.Capture();
        Removing?.Invoke(vehicle);
        vehicle.QueueFree();   // the spawner removes it on every client
        _claimed.Remove(vehicle.Name);
        return state;
    }

    /// <summary>
    /// Puts a vehicle nobody parked into the world (a placed one, like the Africa Twin at Riddes):
    /// the server spawns it for everyone with itself as the authority, offline it is simply added.
    /// A client online does nothing — the server places those. Returns the node's name, or null.
    /// </summary>
    /// <param name="settled">Already standing where it is put (a dormant slot woken, #560): placed
    /// exactly there and asleep, as a dedicated server places everything, not dropped onto the ground.</param>
    public string? Place(VehicleState state, string name, bool settled = false)
    {
        state = state with { Owner = 0, Name = name, SpawnedAt = VehicleState.Now };
        if (!Online)
        {
            var body = VehicleBody.Create(state, Terrain, Origin);
            body.PlacedSettled = settled;
            AddChild(body);
            return name;
        }
        if (!Multiplayer.IsServer() || _spawner == null) return null;
        // asleep in a container (#689): it comes back from there when someone is near, not twice
        if (Filed?.Invoke(name) == true) return null;
        Spawn(state);
        return name;
    }

    /// <summary>A claim is on its way to the server: another E would ask twice.</summary>
    public bool Claiming => _pendingClaim != null;

    /// <summary>Asks for a vehicle to get into. <paramref name="granted"/> runs if it is still free.</summary>
    public void Claim(VehicleBody vehicle, Action<VehicleState> granted)
    {
        if (vehicle.Wrecked) return;
        if (!Online)
        {
            var state = vehicle.Capture();
            // offline the local player is the one getting in (#2135: a parked train's riders go with it)
            TrainTaken(vehicle, World.TransitService.Instance?.KeyOfPeer(Multiplayer.GetUniqueId()));
            vehicle.Retire();
            vehicle.QueueFree();
            granted(state);
            return;
        }
        _pendingClaim = granted;
        RpcId(1, MethodName.RequestClaim, vehicle.Name);
    }

    /// <summary>
    /// Opens or shuts one door of a parked car. Its authority (whoever parked it) does it at once;
    /// anyone else asks the server, which checks they are standing at the car and passes it on.
    /// </summary>
    public void ToggleDoor(VehicleBody vehicle, byte bit)
    {
        // a vehicle the server runs on a line (#2105): a button only reopens its doors during a dwell
        if (vehicle.IsMultiplayerAuthority() && World.TransitService.Instance?.Of(vehicle) is { } transit) { World.TransitService.Instance.Button(transit); return; }
        if (vehicle.IsMultiplayerAuthority()) { vehicle.ToggleDoor(bit); return; }
        if (Online) RpcId(1, MethodName.RequestDoor, vehicle.Name, bit);
    }

    /// <summary>How far from a car's side a player may be to work its doors, m.</summary>
    public const float DoorReach = 3f;

    /// <summary>A vehicle someone could get into now: not burnt out, not a lone trailer, not a boat strapped to its trailer, not being claimed.</summary>
    public bool Enterable(VehicleBody v) =>
        IsInstanceValid(v) && v.GetParent() == this && !v.Wrecked && v.Trailer == null && !OnTrailer(v) && !_claimed.Contains(v.Name)
        // a transit vehicle on a line (#2105) is walked into and ridden, never driven or claimed; a player's parked train
        // (#2135, on no line) is got back into at its cab as before
        // (nor an airport's aircraft, #2606: air traffic has it)
        && !v.OnRails && World.TransitService.Instance?.OnLine(v) != true;

    /// <summary>
    /// A boat strapped to its trailer (#463): carried, launched only from the towing vehicle (or
    /// winched aboard), never got into on the bunks.
    /// </summary>
    public static bool OnTrailer(VehicleBody v) => v.InHold && v.Ride is Player.Boat;

    /// <summary>The nearest drivable vehicle within reach of a point, or null.</summary>
    public VehicleBody? Nearest(Vector3 point, float reach)
    {
        VehicleBody? best = null;
        float bestDist = reach;
        foreach (var node in GetChildren())
            if (node is VehicleBody { Wrecked: false, Trailer: null, OnRails: false } v && !OnTrailer(v) && !_claimed.Contains(v.Name) && World.TransitService.Instance?.OnLine(v) != true)
            {
                // measured to the door where there is one (a truck's cab, a bus's front door, metres
                // from the middle), else to the box, roughly: a plane's cockpit is metres from its origin
                var entry = v.Ride.EntryPoint;
                float d = entry != Vector3.Zero
                    ? v.ToGlobal(entry).DistanceTo(point)
                    : v.GlobalPosition.DistanceTo(point) - v.Ride.ParkedBox.Size.X * 0.25f;
                if (d < bestDist) { bestDist = d; best = v; }
            }
        return best;
    }

    /// <summary>
    /// The nearest free vehicle of one kind within <paramref name="reach"/> of a point, measured from
    /// its origin: a boat floating behind its trailer, to winch aboard (#463).
    /// </summary>
    public VehicleBody? NearestOfKind(Vector3 point, float reach, Player.RideKind kind)
    {
        VehicleBody? best = null;
        float bestDist = reach;
        foreach (var node in GetChildren())
            if (node is VehicleBody { Wrecked: false } v && v.Ride.Kind == kind && Enterable(v))
            {
                float d = v.GlobalPosition.DistanceTo(point);
                if (d < bestDist) { bestDist = d; best = v; }
            }
        return best;
    }

    /// <summary>
    /// The lone trailer whose pivot (kingpin, drawbar eye) is nearest a point, within
    /// <paramref name="reach"/> horizontally, and that <paramref name="fits"/> — for a truck backing
    /// its hitch under it.
    /// </summary>
    public VehicleBody? NearestTrailer(Vector3 point, float reach, Func<VehicleBody, bool> fits)
    {
        VehicleBody? best = null;
        float bestDist = reach;
        foreach (var node in GetChildren())
            if (node is VehicleBody { Wrecked: false, Trailer: { } t } v && !_claimed.Contains(v.Name) && fits(v))
            {
                var pivot = v.ToGlobal(t.PivotNode);
                float d = new Vector2(pivot.X - point.X, pivot.Z - point.Z).Length();
                if (d < bestDist && Mathf.Abs(pivot.Y - point.Y) < 2.5f) { bestDist = d; best = v; }
            }
        return best;
    }

    /// <summary>
    /// Whether a lone trailer stands within <paramref name="reach"/> of a point, measured flat to
    /// the body (not its kingpin, which is the far end walking up from behind): the trailer's
    /// intro card (#517).
    /// </summary>
    public bool LoneTrailerNear(Vector3 point, float reach)
    {
        foreach (var node in GetChildren())
            if (node is VehicleBody { Wrecked: false, Trailer: not null } v && Core.MathX.FlatDistance(v.GlobalPosition, point) < reach)
                return true;
        return false;
    }

    // ---- server side --------------------------------------------------------------------

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestPark(Godot.Collections.Dictionary data)
    {
        if (!Multiplayer.IsServer() || _spawner == null) return;
        long sender = Multiplayer.GetRemoteSenderId();
        var parked = VehicleState.FromDict(data);

        if (!GiveUp(sender, parked)) return;

        var state = parked with
        {
            Owner = sender,
            Name = Kept(parked.Name) ?? $"veh_{sender}_{++_counter}",
            SpawnedAt = VehicleState.Now,
        };
        TrainParked(World.TransitService.Instance?.KeyOfPeer(sender), Spawn(state));
    }

    /// <summary>
    /// Server: <paramref name="peer"/> gives up the vehicle it says it drives, to be parked or handed to a passenger.
    /// One it got out of is one it got into, and those are on the book by kind (<see cref="VehicleLedger"/>); anything
    /// else was spawned from the menu, which the client only offers an admin. A client that offers it anyway is refused
    /// here, where the answer cannot be edited: false, logged, and the peer told.
    /// </summary>
    public bool GiveUp(long peer, VehicleState state)
    {
        string held = _driving.Describe(peer);
        if (_driving.Remove(peer, state.Kind, state.Train) || MayPark == null || MayPark(peer, state)) return true;
        GD.Print($"[vehicles] peer {peer} may not spawn a {state.Kind}{(state.Train != 0 ? $" (train {state.Train})" : "")}; not parked (it took {held})");
        // it may have left the game: its vehicle was going to its passengers
        if (Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.ParkRefused, state.Kind.ToString());
        return false;
    }

    /// <summary>
    /// Server: puts a vehicle into the world for <paramref name="owner"/>, who simulates it, as if it
    /// had asked to park it: a host whose passengers had all gone by the time it got out (#158).
    /// The caller has asked <see cref="GiveUp"/>.
    /// </summary>
    public void ParkFor(long owner, VehicleState parked)
    {
        if (!Multiplayer.IsServer() || _spawner == null) return;
        Spawn(parked with { Owner = owner, Name = Kept(parked.Name) ?? $"veh_{owner}_{++_counter}", SpawnedAt = VehicleState.Now });
    }

    /// <summary>
    /// Server: a vehicle being driven moved to another player (a passenger who goes on with it, #158),
    /// its last one having given it up (<see cref="GiveUp"/>): the right to put it back into the world goes with it.
    /// </summary>
    public void HandDriving(long to, VehicleState state) => _driving.Add(to, state.Kind, state.Train, state.Name);

    /// <summary>Server: whether the peer is at the wheel of the vehicle that had this name in the world. Its copy of the driver does not know the name.</summary>
    public bool Drives(long peer, string name) => _driving.Drives(peer, name);

    /// <summary>
    /// Server: the vehicle a player who has just gone was driving, as its copy last had it (<see cref="Player.FootPlayer.VehicleStateOfCopy"/>), under
    /// the name it had in the world.
    /// </summary>
    public VehicleState Named(long peer, VehicleState state) => state with { Name = _driving.NameOf(peer, state.Kind) };

    /// <summary>
    /// Server: whether a vehicle whose driver has dropped out alone stands on where it was (#3226): one taken out of the world, so it goes back
    /// into it. Not one in the air, that would hang there; nor a train, whose place on the track only its driver knew.
    /// </summary>
    public bool StaysBehind(long peer, VehicleState state)
    {
        if (state.Kind == Player.RideKind.Train || !_driving.Holds(peer, state.Kind, state.Train)) return false;
        if (Player.Rideable.Create(state.Kind) is not Player.Flyer) return true;
        var at = Origin.ToWorld(state.Position);
        return Terrain != null && Terrain.TryGetHeight(at, out float ground) && at.Y - ground < OnTheGround;
    }

    /// <summary>An aircraft whose origin is no higher over the ground than this stands on it, m.</summary>
    private const float OnTheGround = 3;

    /// <summary>How near a parked vehicle's hull a driver may be to take another one behind theirs (a trailer, a boat): a train's length, m.</summary>
    private const float TrainReach = 30f;

    /// <summary>Server: whether the peer is at this vehicle, or why not, for the log.</summary>
    private bool MayClaim(long peer, VehicleBody vehicle, out string why)
    {
        why = "";
        if (GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>()
            .FirstOrDefault(p => p.Name == peer.ToString()) is not { } asker) { why = "it has no body"; return false; }
        // a sphere round everything it is made of: the door, the cab at the far end or the tank may be any of it
        float hull = 0f;
        foreach (var (pose, centre, size) in vehicle.Ride.ExtraBoxes().Prepend((Transform3D.Identity, vehicle.Ride.ParkedBox.Centre, vehicle.Ride.ParkedBox.Size)))
            hull = Mathf.Max(hull, (pose * centre).Length() + size.Length() * 0.5f);
        float reach = hull + (asker.Ride == Player.RideKind.OnFoot ? Player.FootPlayer.EnterReach : TrainReach);
        float speed = asker.CarriedSpeed + vehicle.Velocity.Length();
        if (Net.ServerReach.Within(asker.Global, vehicle.Global, reach, speed)) return true;
        why = System.FormattableString.Invariant($"{asker.Global.DistanceTo(vehicle.Global):F0} m away, {Net.ServerReach.Limit(reach, speed):F0} m allowed");
        return false;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestClaim(string name)
    {
        if (!Multiplayer.IsServer()) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (GetNodeOrNull<VehicleBody>(name) is not { Wrecked: false } vehicle || !_claimed.Add(name))
        {
            RpcId(sender, MethodName.ClaimRefused);
            return;
        }
        if (!MayClaim(sender, vehicle, out string why))
        {
            _claimed.Remove(name);
            GD.Print($"[vehicles] peer {sender} may not take {name} ({vehicle.Ride.Kind}): {why}");
            RpcId(sender, MethodName.ClaimRefused);
            return;
        }
        // a car somebody else has rented (#2935): they are told
        if (Airports.Rental.RentalDesks.Instance?.MayDrive(sender, name) == false)
        {
            _claimed.Remove(name);
            RpcId(sender, MethodName.ClaimRefused);
            return;
        }
        var state = vehicle.Capture();
        // off the containers' book before anyone has it (#689): a crash now must not bring it back
        Removing?.Invoke(vehicle);
        TrainTaken(vehicle, World.TransitService.Instance?.KeyOfPeer(sender));
        vehicle.QueueFree();   // the spawner removes it on every client
        _claimed.Remove(name);
        _driving.Add(sender, state.Kind, state.Train, state.Name);
        RpcId(sender, MethodName.ClaimGranted, state.ToDict());
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClaimGranted(Godot.Collections.Dictionary data)
    {
        var claim = _pendingClaim;
        _pendingClaim = null;
        var state = VehicleState.FromDict(data);
        // the server's despawn of it may come after this: out of the way of its new driver until then
        if (claim != null) GetNodeOrNull<VehicleBody>(state.Name)?.Retire();
        claim?.Invoke(state);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ClaimRefused() => _pendingClaim = null;

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestDoor(string name, byte bit)
    {
        if (!Multiplayer.IsServer()) return;
        long sender = Multiplayer.GetRemoteSenderId();
        if (GetNodeOrNull<VehicleBody>(name) is not { Wrecked: false, Ride: Player.Car or Player.Truck { IsBus: true } or Player.Truck { CarDoors: true } or Player.Steamer or Player.Airliner } vehicle) return;
        // the server's copy of the asker: only someone standing at the car works its doors
        var asker = GetTree().GetNodesInGroup(Player.FootPlayer.Group).OfType<Player.FootPlayer>()
            .FirstOrDefault(p => p.Name == sender.ToString());
        if (asker == null) return;
        // measured from the middle of its parked box: an AN-124's is 5 m ahead of its origin, and its
        // visor's buttons 23 m ahead were out of reach from the origin (#419)
        var (centre, box) = vehicle.Ride.ParkedBox;
        // the asker through its Earth position: on the server its body may be in another region's frame (#1456)
        var gap = (Origin.ToWorld(asker.Global) - vehicle.GlobalTransform * centre) with { Y = 0 };
        // a car's doors from its side; a bus's buttons are along its whole length (#162)
        // (and a ship's gangways, #384; an airliner's doors and a freighter's ramp, #416/#420)
        float half = vehicle.Ride is Player.Truck or Player.Steamer or Player.Airliner ? Mathf.Max(box.X, box.Z) * 0.5f : box.X * 0.5f;
        if (gap.Length() - half > DoorReach) return;
        if (World.TransitService.Instance?.Of(vehicle) is { } transit) { World.TransitService.Instance.Button(transit); return; }
        int authority = vehicle.GetMultiplayerAuthority();
        if (authority == 1) vehicle.ToggleDoor(bit);
        else RpcId(authority, MethodName.DoorToggled, name, bit);
    }

    /// <summary>
    /// Server (or offline): puts a pallet into a parked tipper's body or mini dumper's skip (#615),
    /// on the vehicle's authority, whose synchronizer hands it to everyone, as a door is worked.
    /// <c>PalletService</c> has checked who asks.
    /// </summary>
    public void LoadBed(VehicleBody vehicle, int bedLoad)
    {
        int authority = vehicle.GetMultiplayerAuthority();
        if (authority == 1 || !Multiplayer.HasMultiplayerPeer() || Multiplayer.MultiplayerPeer is OfflineMultiplayerPeer) vehicle.BedLoad = bedLoad;
        else RpcId(authority, MethodName.BedLoadedOn, vehicle.Name, bedLoad);
    }

    /// <summary>On the vehicle's authority: the server let someone set a pallet in its body.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void BedLoadedOn(string name, int bedLoad)
    {
        if (GetNodeOrNull<VehicleBody>(name) is { } vehicle && vehicle.IsMultiplayerAuthority()) vehicle.BedLoad = bedLoad;
    }

    /// <summary>On the car's authority: the server let someone else work one of its doors.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void DoorToggled(string name, byte bit)
    {
        if (GetNodeOrNull<VehicleBody>(name) is { } vehicle && vehicle.IsMultiplayerAuthority()) vehicle.ToggleDoor(bit);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ParkRefused(string kind) =>
        Refused?.Invoke($"Only an admin can spawn vehicles on this server; your {kind} was not left in the world.");

    /// <summary>
    /// Server: a player left, and nobody is simulating their vehicles any more. Where the object
    /// containers keep them (#689) each stays where it stands, the server's now, and an airport's spare vehicle that was
    /// driven away too (#3163: the clean-up takes it, once nobody is near), as an airport stand's aircraft (#3281); else it goes.
    /// </summary>
    public void ForgetOwner(long peer)
    {
        _driving.Forget(peer);
        var handOver = new List<VehicleState>();
        foreach (var node in GetChildren())
            if (node is VehicleBody v && v.Owner == peer)
            {
                if (!v.Wrecked && (Keeps?.Invoke(v) == true || Airports.Ramp.AirRamp.LeftSpare(v.Kind, v.Name) || World.AirportStands.IsStands(v.Name))) handOver.Add(v.Capture());
                v.QueueFree();
            }
        foreach (var state in handOver) Restore(state with { Velocity = Vector3.Zero, EngineOn = false });
    }

    /// <summary>
    /// Server or offline (<c>/despawn</c>, #1200): every vehicle within <paramref name="radius"/> of
    /// <paramref name="at"/> (null: everywhere) leaves the world for good, as a claimed one does: off the
    /// containers' book, then freed, the spawner removing it on every client. Not one being claimed.
    /// How many went.
    /// </summary>
    public int Despawn(Vector3? at, float radius)
    {
        if (Online && !Multiplayer.IsServer()) return 0;
        int count = 0;
        foreach (var node in GetChildren())
            if (node is VehicleBody v && !v.IsQueuedForDeletion() && !_claimed.Contains(v.Name)
                && (at is not { } p || v.GlobalPosition.DistanceTo(p) <= radius))
            {
                Removing?.Invoke(v);
                v.Retire();
                v.QueueFree();
                count++;
            }
        return count;
    }

    /// <summary>
    /// Clears burnt-out wrecks and vehicles nobody has been near for a long time. Done by whoever
    /// owns the list: the server online, the client offline.
    /// </summary>
    public override void _Process(double delta)
    {
        if (Online && !Multiplayer.IsServer()) return;
        _housekeeping += delta;
        if (_housekeeping < 5) return;
        double step = _housekeeping;
        _housekeeping = 0;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();

        // a car parked in a garage is 3 km under it: measured from up in the world
        float? Ground(Vector3 at) => Terrain != null && Terrain.TryGetHeight(at, out float g) ? g : null;
        var players = (PlayerPositions?.Invoke() ?? []).Select(p => Interiors.InteriorManager.SurfacePoint(p, Ground)).ToList();
        foreach (var node in GetChildren())
        {
            if (node is not VehicleBody v) continue;
            if (v.Wrecked && v.WreckAge > v.WreckStays) { v.QueueFree(); continue; }
            // the object containers put it to sleep instead (#689)
            if (Keeps?.Invoke(v) == true) { v.LonelyFor = 0; continue; }
            // off the Earth (#2000): the players stand in their bodies' regions, not this frame; a Moon colony's depot rovers
            // read as alone and were cleared after LonelyTime (body-aware distances later, net/online-bodies)
            if (v.Global.Body != Core.BodyId.Earth) { v.LonelyFor = 0; continue; }
            var at = Interiors.InteriorManager.SurfacePoint(v.GlobalPosition, Ground);
            bool near = players.Any(p => p.DistanceTo(at) < LonelyDistance);
            v.LonelyFor = near ? 0 : v.LonelyFor + step;
            if (v.LonelyFor > LonelyTime) v.QueueFree();
        }
        Net.ServerStats.Ran("vehicle housekeeping", t0);
    }
}
