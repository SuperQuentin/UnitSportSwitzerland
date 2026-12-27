using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.World;

/// <summary>
/// A vehicle the server runs on a line, as the boarding contract sees it (#2105): what riders' <c>DeckOn</c> calls it, where it
/// is, what it is (seats, decks), its doors (set on its authority: the server's) and its speed. Two kinds today:
/// <see cref="TransitService.Parked"/> (a server-owned <see cref="VehicleBody"/>, moved by a pilot through
/// <see cref="VehicleBody.PilotMove"/>) and <see cref="TransitService.Hosted"/> (a ride inside a body: a server bot at the wheel,
/// the steamer's captain of #379).
/// </summary>
public interface ITransitVehicle
{
    /// <summary>What a rider's <c>DeckOn</c> says aboard it: <c>v:</c> + a parked vehicle's name, or its host body's name.</summary>
    string DeckKey { get; }
    GlobalPos Global { get; }
    Rideable Ride { get; }
    byte Doors { get; set; }
    float Speed { get; }
    bool Valid { get; }
}

/// <summary>
/// Boarding the vehicles the server runs (#2105, B1 of <c>docs/plans/transit-boarding.md</c>): one contract for every mode
/// (the CGN steamers first, #379; the timetabled buses and trams after #2062's P6; trains later). At <c>World/Transit</c> on
/// the server and every client (offline the game is its own server).
/// <list type="bullet">
/// <item><b>Registered by its pilot</b> (the server's): <see cref="Register"/> an <see cref="ITransitVehicle"/> with its
/// <see cref="ServiceLine"/>; the pilot calls <see cref="Vehicle.Arrived"/> standing at a stop and waits for
/// <see cref="Vehicle.MayLeave"/> before it moves on (<see cref="Vehicle.Departing"/>). While <see cref="Vehicle.Boarded"/>
/// it never snaps, culls or re-places the vehicle.</item>
/// <item><b>The doors are the service's</b>: opened on arrival and shut before leaving by <see cref="TransitDwell"/>, held while
/// anyone stands on a door step; a door button reopens them only during a dwell (<see cref="PressButton"/>, and
/// <see cref="VehicleManager"/> for a parked one).</item>
/// <item><b>Riders</b> are read from the players' own replicated place aboard (<c>DeckOn</c>, <c>DeckSection</c>, <c>DeckPos</c>:
/// #162; every other peer draws them on its copy of the vehicle already).</item>
/// <item><b>Seats</b> are sat on the deck, never claimed and never a passenger's of a host: a rider asks (<see cref="AskSeat"/>),
/// the server grants a free one and the rider sits there (<see cref="FootPlayer.TrySitAboard"/>).</item>
/// <item><b>Every peer</b> gets each vehicle's <see cref="TransitRecord"/> on change (reliable), and all of them on join.</item>
/// </list>
/// Nothing here drives: the pilot does.
/// </summary>
public partial class TransitService : Node
{
    public const string NodeName = "Transit";
    public static TransitService? Instance { get; private set; }

    // ---- the two kinds of transit vehicle ----

    /// <summary>A server-owned parked <see cref="VehicleBody"/> on a line (its pilot moves it with <see cref="VehicleBody.PilotMove"/>).</summary>
    public static ITransitVehicle Parked(VehicleBody body) => new ParkedVehicle(body);

    /// <summary>A ride inside a body on a line: a server bot at its wheel (the steamer's captain, #379).</summary>
    public static ITransitVehicle Hosted(FootPlayer host) => new HostedVehicle(host);

    private sealed class ParkedVehicle(VehicleBody body) : ITransitVehicle
    {
        public VehicleBody Body => body;
        public string DeckKey { get; } = "v:" + body.Name;
        public GlobalPos Global => body.Global;
        public Rideable Ride => body.Ride;
        // a parked train's doors are its flags' (#2135), left as its driver left them
        public byte Doors
        {
            get => body.Ride is Train train ? (byte)(train.DoorsWanted ? 1 : 0) : body.DoorsOpen;
            set { if (body.Ride is not Train) body.DoorsOpen = value; }
        }
        public float Speed => body.Velocity.Length();
        public bool Valid => GodotObject.IsInstanceValid(body) && body.IsInsideTree();
    }

    private sealed class HostedVehicle(FootPlayer host) : ITransitVehicle
    {
        public string DeckKey { get; } = host.Name;
        public GlobalPos Global => host.Global;
        public Rideable Ride => FootPlayer.RideOfHost(host)!;
        public byte Doors { get => host.RideDoors; set => host.RideDoors = value; }
        public float Speed => host.WorldVelocity.Length();
        public bool Valid => GodotObject.IsInstanceValid(host) && host.IsInsideTree() && FootPlayer.RideOfHost(host) != null;
    }

    /// <summary>
    /// A registered vehicle on the server: its line, its dwell, its riders and seats. With no <see cref="Line"/> (#2135: a train
    /// a player drives, or parked) the service only reads its riders and hands out its seats: no dwell, its doors its driver's.
    /// </summary>
    public sealed class Vehicle
    {
        public required ITransitVehicle Car { get; init; }
        /// <summary>The line it serves; null for a vehicle on none (a player's train): no dwell, doors never written, no buttons.</summary>
        public ServiceLine? Line { get; init; }
        public TransitDwell Dwell { get; } = new();
        public int NextStop { get; internal set; }
        public short DelaySeconds { get; private set; }
        public bool StopRequested { get; internal set; }
        /// <summary>The players aboard now (their nodes' instance ids), from their <c>DeckOn</c>.</summary>
        public readonly HashSet<ulong> Riders = new();
        /// <summary>Seat index -> the player sitting there (instance id).</summary>
        public readonly Dictionary<int, ulong> Seated = new();
        internal TransitRecord? Sent;

        public string Key => Car.DeckKey;

        /// <summary>Anyone aboard: the pilot must never snap, cull, despawn or re-place it.</summary>
        public bool Boarded => Riders.Count > 0;

        /// <summary>Its dwell is over, its doors shut, nobody on a step: it may move on. Always, on no line: its driver decides.</summary>
        public bool MayLeave => Line == null || Dwell.MayLeave;

        /// <summary>The pilot: standing at stop <paramref name="stop"/>, to leave at <paramref name="departAt"/> on the simulation clock (<c>ClockSync.SimNow</c>, the timetables' clock: it rides <c>/speed</c>).</summary>
        public void Arrived(int stop, double departAt)
        {
            Dwell.Arrive(stop, Net.ClockSync.SimNow, departAt);
            NextStop = stop;
            StopRequested = false;
        }

        /// <summary>The pilot: leaving for <paramref name="nextStop"/> (call once <see cref="MayLeave"/>).</summary>
        public void Departing(int nextStop)
        {
            Dwell.Depart();
            NextStop = nextStop;
        }

        /// <summary>The pilot: how far behind its timetable it runs (s; negative ahead).</summary>
        public void SetDelay(double seconds) => DelaySeconds = (short)Mathf.Clamp(Mathf.RoundToInt(seconds), short.MinValue, short.MaxValue);

        public TransitRecord Record()
        {
            var seats = TransitRecord.SeatBits(Car.Ride.Seats.Length);
            foreach (int s in Seated.Keys)
                if (s >= 0 && s / 8 < seats.Length) seats[s / 8] |= (byte)(1 << (s % 8));
            // on no line (#2135): a train, its doors as its driver has them, nothing else
            if (Line == null)
                return new TransitRecord(TransitKind.Train, "", 0, Car.Doors != 0 ? TransitDwell.Phase.Open : TransitDwell.Phase.Driving,
                    false, 0, 0, seats);
            return new TransitRecord(Line.Kind, Line.Name, (byte)Mathf.Clamp(NextStop, 0, 255), Dwell.State, StopRequested, DelaySeconds,
                Dwell.DepartAt, seats);
        }
    }

    private readonly Dictionary<string, Vehicle> _vehicles = new();
    private readonly Dictionary<string, TransitRecord> _records = new();
    private readonly Func<IEnumerable<FootPlayer>> _players;
    private readonly Dictionary<string, Action<int>> _asked = new();

    /// <summary>Every peer: a vehicle's record changed (its deck key).</summary>
    public event Action<string>? RecordChanged;

    public static TransitService Create(Node world, Func<IEnumerable<FootPlayer>> players)
    {
        var s = new TransitService(players) { Name = NodeName };
        world.AddChild(s);
        return s;
    }

    private TransitService(Func<IEnumerable<FootPlayer>> players) => _players = players;

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    /// <summary>A client asks for every record once its world is here (the server's own world has them).</summary>
    public override void _Ready()
    {
        if (Online && !Multiplayer.IsServer()) RpcId(1, MethodName.RequestAll);
    }

    private bool Online => Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer && Multiplayer.MultiplayerPeer?.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAll()
    {
        if (!Multiplayer.IsServer()) return;
        long peer = Multiplayer.GetRemoteSenderId();
        foreach (var v in _vehicles.Values) RpcId(peer, MethodName.Record, v.Key, v.Record().Pack());
    }

    /// <summary>The player a peer plays (not a bot: a bot's authority is the server's).</summary>
    private FootPlayer? PlayerOf(long peer)
    {
        foreach (var p in _players())
            if (IsInstanceValid(p) && !p.Npc && p.GetMultiplayerAuthority() == peer) return p;
        return null;
    }

    // ---- the server: registration and the pilot's side ----

    /// <summary>
    /// The server: a vehicle runs <paramref name="line"/> from now on; its doors and seats are this service's. With no line
    /// (#2135: a player's train, driven or parked) only its seats and riders are: its doors stay its driver's.
    /// </summary>
    public Vehicle Register(ITransitVehicle car, ServiceLine? line)
    {
        var v = new Vehicle { Car = car, Line = line };
        _vehicles[car.DeckKey] = v;
        if (line != null)
        {
            car.Doors = 0;
            GD.Print($"[transit] {line.Kind} {car.DeckKey} registered on line {line.Name} ({line.Stops.Length} stops)");
        }
        else GD.Print($"[transit] {car.DeckKey} registered on no line");
        TakeOver(v);
        return v;
    }

    /// <summary>Every peer: whether the vehicle a deck key names serves a line (a player's train serves none: it is driven, entered, parked as before).</summary>
    public bool OnLine(string deckKey) =>
        _vehicles.TryGetValue(deckKey, out var v) ? v.Line != null : _records.TryGetValue(deckKey, out var r) && r.Line != "";

    public bool OnLine(VehicleBody body) => OnLine("v:" + body.Name);

    // ---- a player's train changing form (#2135): driven <-> parked, its riders' DeckOn moved to the new key ----

    /// <summary>The server: a key that became another (its riders and seats go with it) until when, and its seats then.</summary>
    private readonly Dictionary<string, (string To, double Until, Dictionary<int, ulong> Seated, int FromCode)> _moves = new();
    /// <summary>Every peer: what each moved key is now, until when (for the riders here, <see cref="MovedTo"/>).</summary>
    private readonly Dictionary<string, (string To, double Until)> _movedTo = new();

    /// <summary>How long a moved key still names its vehicle's new form (s): a round trip and more.</summary>
    public const double MoveHold = 5.0;

    /// <summary>
    /// The server: the vehicle under <paramref name="from"/> is now <paramref name="to"/> (a train parked by its driver, or a
    /// parked train got back into). Unregistered at once; its riders count as <paramref name="to"/>'s from this tick on, and
    /// their seats go with them as soon as <paramref name="to"/> is registered (turned round with the train if it is driven from
    /// its other end); every peer is told, so its riders move their <c>DeckOn</c> there in the same tick.
    /// </summary>
    public void Moved(string from, string to)
    {
        if (!Multiplayer.IsServer() || from == to || from == "") return;
        var seated = new Dictionary<int, ulong>();
        int code = 0;
        if (_vehicles.TryGetValue(from, out var old))
        {
            foreach (var (s, p) in old.Seated) seated[s] = p;
            code = (old.Car.Ride as Train)?.Code ?? 0;
        }
        Unregister(from);
        // a move back before the last one ran out (parked and got back into at once): that one is over
        _moves.Remove(to);
        _movedTo.Remove(to);
        _moves[from] = (to, GameClock.Now + MoveHold, seated, code);
        GD.Print($"[transit] {from} is now {to} ({seated.Count} seated)");
        if (_vehicles.TryGetValue(to, out var now)) TakeOver(now);
        Note(from, to);
        if (Online) Rpc(MethodName.MovedRpc, from, to);
    }

    /// <summary>The server: the deck key of the player a peer plays (its body's name), or null.</summary>
    public string? KeyOfPeer(long peer) => PlayerOf(peer)?.Name;

    /// <summary>Every peer: what a moved deck key names now, while it still might be in a rider's <c>DeckOn</c>; null if none.</summary>
    public string? MovedTo(string deckKey) =>
        _movedTo.Count > 0 && _movedTo.TryGetValue(deckKey, out var m) && GameClock.Now < m.Until ? m.To : null;

    private void Note(string from, string to)
    {
        // a move back (parked and got back into within the hold) ends the last one: a rider must not bounce between the two
        _movedTo.Remove(to);
        double now = GameClock.Now;
        foreach (var key in _movedTo.Where(m => now >= m.Value.Until).Select(m => m.Key).ToList()) _movedTo.Remove(key);
        _movedTo[from] = (to, now + MoveHold);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void MovedRpc(string from, string to) => Note(from, to);

    /// <summary>The seats a moved key's riders had, taken over by its new form (turned with the train when it is driven from its other end).</summary>
    private void TakeOver(Vehicle v)
    {
        foreach (var (from, m) in _moves)
        {
            if (m.To != v.Key || m.Seated.Count == 0) continue;
            ConsistSpec? was = m.FromCode != 0 ? Spec(m.FromCode) : null;
            ConsistSpec? now = (v.Car.Ride as Train)?.Spec;
            foreach (var (seat, who) in m.Seated)
            {
                int to = was != null && now != null && !ReferenceEquals(was, now) ? TrainInterior.Turned(seat, was, now) : seat;
                if (to > 0 && to < v.Car.Ride.Seats.Length && !v.Seated.ContainsKey(to)) v.Seated[to] = who;
            }
            m.Seated.Clear();
            GD.Print($"[transit] {v.Key} took over {from}'s seats ({v.Seated.Count})");
        }

        static ConsistSpec Spec(int code)
        {
            var (consist, reversed) = TrainParking.FromCode(code);
            return RollingStock.Spec(consist, reversed);
        }
    }

    /// <summary>
    /// The server: a player's trains on no line, registered as they come (#2135): every train a player drives (<c>Hosted</c>,
    /// its body's name) and every parked one (<c>Parked</c>, <c>v:</c> + its name). Twice a second; a key just moved away is
    /// left alone while it still is a train here (its driver's ride arrives a moment after the parked train).
    /// </summary>
    private void SyncTrains()
    {
        double now = GameClock.Now;
        foreach (var key in _moves.Keys.ToList())
            if (now >= _moves[key].Until) _moves.Remove(key);
        foreach (var key in _movedTo.Keys.ToList())
            if (now >= _movedTo[key].Until) _movedTo.Remove(key);
        foreach (var p in _players())
            if (IsInstanceValid(p) && p.Ride == RideKind.Train && !p.RidingAlong && !_vehicles.ContainsKey(p.Name) && !_moves.ContainsKey(p.Name)
                && FootPlayer.RideOfHost(p) is Train)
                Register(Hosted(p), null);
        if (VehicleManager.Instance is { } vehicles)
            foreach (var node in vehicles.GetChildren())
                if (node is VehicleBody { Ride: Train, Wrecked: false } body && body.IsInsideTree() && !body.IsQueuedForDeletion()
                    && !_vehicles.ContainsKey("v:" + body.Name) && !_moves.ContainsKey("v:" + body.Name) && !vehicles.IsClaimed(body.Name))
                    Register(Parked(body), null);
    }

    private double _syncAt;

    /// <summary>The server: the vehicle runs no line any more (out of service: only once nobody is aboard).</summary>
    public void Unregister(string deckKey)
    {
        if (_vehicles.Remove(deckKey) && Online) Rpc(MethodName.Gone, deckKey);
        _records.Remove(deckKey);
    }

    /// <summary>The server's registration under a deck key, or null.</summary>
    public Vehicle? OfKey(string deckKey) => _vehicles.GetValueOrDefault(deckKey);

    /// <summary>The server's registration of a parked vehicle, or null.</summary>
    public Vehicle? Of(VehicleBody body) => OfKey("v:" + body.Name);

    /// <summary>Every peer: whether the vehicle a deck key names is a transit vehicle (from its record on a client).</summary>
    public bool IsTransit(string deckKey) => deckKey != "" && (_vehicles.ContainsKey(deckKey) || _records.ContainsKey(deckKey));

    public bool IsTransit(VehicleBody body) => IsTransit("v:" + body.Name);

    /// <summary>Every peer: a vehicle's last record, or null.</summary>
    public TransitRecord? RecordOf(string deckKey) => _records.TryGetValue(deckKey, out var r) ? r : null;

    /// <summary>
    /// How late line <paramref name="line"/> runs (#2105 B3, the stops' boards): the least delay among its vehicles on the contract,
    /// never below 0 (a board never shows a bus sooner than its time), 0 when none is. Every peer, from the records.
    /// </summary>
    public double LineDelay(string line)
    {
        double least = double.MaxValue;
        foreach (var r in _records.Values)
            if (r.Line == line && r.DelaySeconds < least) least = r.DelaySeconds;
        return least == double.MaxValue ? 0 : System.Math.Max(0, least);
    }

    /// <summary>The deck key a deck's host goes by (what <c>DeckOn</c> says aboard it).</summary>
    public static string KeyOf(Node3D host) => host switch
    {
        VehicleBody b => "v:" + b.Name,
        IDeckHost h => h.DeckKey,
        _ => host.Name,
    };

    public override void _PhysicsProcess(double delta)
    {
        if (!Multiplayer.IsServer()) return;
        double now = Net.ClockSync.SimNow;
        if ((_syncAt -= delta) <= 0) { _syncAt = 0.5; SyncTrains(); }
        foreach (var key in _vehicles.Keys.ToList())
        {
            var v = _vehicles[key];
            if (!v.Car.Valid) { Unregister(key); continue; }
            Riders(v);
            // on no line (#2135): no dwell, and the doors are its driver's alone
            if (v.Line != null)
            {
                v.Dwell.Step(now, OnAnyStep(v));
                byte doors = v.Dwell.DoorsOpen ? DoorMask(v.Car.Ride) : (byte)0;
                if (v.Car.Doors != doors) v.Car.Doors = doors;
            }
            Publish(v);
        }
        if (_held.Count > 0) AnswerHeld();
    }

    /// <summary>Whether a player's <c>DeckOn</c> puts it aboard <paramref name="v"/>: its key, or a key that just became it (#2135).</summary>
    private bool AboardOf(FootPlayer p, Vehicle v) =>
        p.DeckOn == v.Key || _moves.Count > 0 && _moves.TryGetValue(p.DeckOn, out var m) && m.To == v.Key;

    /// <summary>The doors a vehicle has as bits (a ship's two gangways, a bus's doors).</summary>
    private static byte DoorMask(Rideable ride)
    {
        int max = -1;
        foreach (var deck in ride.Decks)
            foreach (var box in deck.Boxes)
                if (box.Door > max) max = box.Door;
        return (byte)((1 << Mathf.Clamp(max + 1, 0, 4)) - 1);
    }

    /// <summary>Who is aboard, from the players' <c>DeckOn</c>; a seat whose sitter left is free again.</summary>
    private void Riders(Vehicle v)
    {
        int was = v.Riders.Count;
        v.Riders.Clear();
        foreach (var p in _players())
            if (IsInstanceValid(p) && AboardOf(p, v)) v.Riders.Add(p.GetInstanceId());
        if (v.Riders.Count != was) GD.Print($"[transit] {v.Key}: {v.Riders.Count} aboard");
        foreach (var (seat, who) in v.Seated.ToList())
            if (!v.Riders.Contains(who)) v.Seated.Remove(seat);
    }

    /// <summary>Whether someone on a door step holds its doors now (checks' logs).</summary>
    public bool HeldOnStep(Vehicle v) => OnAnyStep(v);

    /// <summary>Anyone aboard standing on one of its door steps (their published place in its section).</summary>
    private bool OnAnyStep(Vehicle v)
    {
        foreach (var p in _players())
        {
            if (!IsInstanceValid(p) || p.DeckOn != v.Key) continue;
            foreach (var deck in v.Car.Ride.Decks)
            {
                if (deck.Section != p.DeckSection) continue;
                foreach (var box in deck.Boxes)
                    if (box.Part == Avatar.DeckPart.DoorStep && InBox(box, p.DeckPos, 0.3f)) return true;
            }
        }
        return false;
    }

    /// <summary>A point of a section's frame inside a deck box, grown by <paramref name="grow"/> each way.</summary>
    private static bool InBox(Avatar.DeckBox box, Vector3 local, float grow)
    {
        var p = box.Basis.Inverse() * (local - box.Centre);
        var half = box.Size * 0.5f + new Vector3(grow, grow, grow);
        return Mathf.Abs(p.X) <= half.X && Mathf.Abs(p.Y) <= half.Y && Mathf.Abs(p.Z) <= half.Z;
    }

    private void Publish(Vehicle v)
    {
        var r = v.Record();
        if (v.Sent is { } sent && sent.SameAs(r)) return;
        v.Sent = r;
        _records[v.Key] = r;
        RecordChanged?.Invoke(v.Key);
        if (Online) Rpc(MethodName.Record, v.Key, r.Pack());
    }

    /// <summary>The server: a door button of a transit vehicle was pressed by someone at it.</summary>
    public void Button(Vehicle v)
    {
        // on no line (#2135): its doors are its driver's, a button does nothing
        if (v.Line == null) return;
        if (v.Dwell.Button(Net.ClockSync.SimNow)) GD.Print($"[transit] {v.Key}: a door button opened the doors again");
    }

    /// <summary>The rider: a door button of the transit vehicle named <paramref name="deckKey"/> (it only reopens the doors during a dwell).</summary>
    public void PressButton(string deckKey)
    {
        if (Multiplayer.IsServer()) { if (OfKey(deckKey) is { } v) Button(v); return; }
        if (!OnLine(deckKey)) return;   // a player's train (#2135): nothing to ask
        RpcId(1, MethodName.RequestButton, deckKey);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestButton(string deckKey)
    {
        // a button only reopens doors during a dwell: harmless from anyone, so no reach check
        if (Multiplayer.IsServer() && OfKey(deckKey) is { } v) Button(v);
    }

    // ---- stop requests (#2105 B2) ----

    /// <summary>The server: every body that may ride or wait (players and bots), for the stops' waiting riders.</summary>
    public IEnumerable<FootPlayer> Players => _players();

    /// <summary>
    /// The rider: asks for the next stop of the transit vehicle it is aboard (the stop button: by its seat, on a pole). The lamp
    /// and the ding come back with the vehicle's record. <paramref name="asker"/>: the body asking, on the server (a bot, a check's
    /// second body), else this peer's player.
    /// </summary>
    public void RequestStop(string deckKey, FootPlayer? asker = null)
    {
        if (Multiplayer.IsServer())
        {
            if (OfKey(deckKey) is { } v && (asker ?? PlayerOf(Multiplayer.GetUniqueId())) is { } who) ServerRequestStop(v, who);
            return;
        }
        if (!OnLine(deckKey)) return;
        RpcId(1, MethodName.AskStop, deckKey);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskStop(string deckKey)
    {
        if (Multiplayer.IsServer() && OfKey(deckKey) is { } v && PlayerOf(Multiplayer.GetRemoteSenderId()) is { } who) ServerRequestStop(v, who);
    }

    /// <summary>
    /// The server (and a bot's intent, #837): <paramref name="who"/>, aboard <paramref name="v"/>, asks for its next stop. Only while
    /// it drives (at a stop the doors are open: get off there); true when the lamp is lit now or was already.
    /// </summary>
    public bool ServerRequestStop(Vehicle v, FootPlayer who)
    {
        if (v.Line == null || !IsInstanceValid(who) || !AboardOf(who, v)) return false;
        if (v.Dwell.State != TransitDwell.Phase.Driving) return false;
        if (v.StopRequested) return true;
        v.StopRequested = true;
        GD.Print($"[transit] {v.Key}: stop {v.NextStop} requested by {who.Name}");
        Publish(v);
        return true;
    }

    // ---- seats ----

    /// <summary>
    /// The rider: asks for seat <paramref name="seat"/> of the transit vehicle it is aboard; <paramref name="answered"/> gets the
    /// seat granted, or -1. <paramref name="asker"/>: the body asking, on the server (a bot, a check's second body), else this
    /// peer's player.
    /// </summary>
    public void AskSeat(string deckKey, int seat, Action<int> answered, FootPlayer? asker = null)
    {
        _asked[deckKey] = answered;
        if (Multiplayer.IsServer()) { Answer(Multiplayer.GetUniqueId(), deckKey, seat, asker); return; }
        RpcId(1, MethodName.RequestSeat, deckKey, seat);
    }

    /// <summary>The rider: it stood up (its seat is free).</summary>
    public void LeftSeat(string deckKey, FootPlayer? asker = null)
    {
        if (Multiplayer.IsServer()) { Free(Multiplayer.GetUniqueId(), deckKey, asker); return; }
        RpcId(1, MethodName.RequestStand, deckKey);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestSeat(string deckKey, int seat)
    {
        if (Multiplayer.IsServer()) Answer(Multiplayer.GetRemoteSenderId(), deckKey, seat);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStand(string deckKey)
    {
        if (Multiplayer.IsServer()) Free(Multiplayer.GetRemoteSenderId(), deckKey);
    }

    /// <summary>
    /// Seats asked by a body the server does not see aboard yet (#2184): the ask comes reliably, the asker's place and
    /// <c>DeckOn</c> by the state sync, a round trip or more behind it under lag, so the ask is held (and asked again each
    /// tick) until the asker is aboard here, for <see cref="AskHold"/> at most.
    /// </summary>
    private readonly List<(long Peer, string Key, int Seat, FootPlayer? Body, double Until)> _held = new();
    private const double AskHold = 4.0;

    /// <summary>The server: seats somebody else may not have, whoever sits there now (an airline passenger's, #2935).</summary>
    public Func<string, int, FootPlayer, bool>? Reserved { get; set; }

    private void Answer(long peer, string deckKey, int seat, FootPlayer? body = null, double heldUntil = 0)
    {
        int granted = -1;
        // a player's train just met (#2135): registered now, not at the next sync
        if (!_vehicles.ContainsKey(deckKey)) SyncTrains();
        if (_vehicles.TryGetValue(deckKey, out var v) && (body ?? PlayerOf(peer)) is { } asker && IsInstanceValid(asker))
        {
            Riders(v);
            ulong who = asker.GetInstanceId();
            // aboard (its DeckOn may come a moment after its ask: then standing within the vehicle's box), a seat that is
            // one (0 is the wheel: the crew's), not someone else's
            bool aboard = v.Riders.Contains(who) || Within(asker, v);
            bool free = seat > 0 && seat < v.Car.Ride.Seats.Length && (!v.Seated.TryGetValue(seat, out var sitter) || sitter == who)
                && Reserved?.Invoke(deckKey, seat, asker) != true;
            if (free && !aboard && (heldUntil == 0 || GameClock.Now < heldUntil))
            {
                if (heldUntil == 0) GD.Print($"[transit] seat {seat} of {deckKey} held: its asker is not aboard here yet");
                _held.Add((peer, deckKey, seat, body, heldUntil == 0 ? GameClock.Now + AskHold : heldUntil));
                return;
            }
            if (free && aboard)
            {
                foreach (var (s, p) in v.Seated.ToList()) if (p == who) v.Seated.Remove(s);
                v.Seated[seat] = who;
                granted = seat;
                Publish(v);
            }
        }
        if (peer == Multiplayer.GetUniqueId()) Answered(deckKey, granted);
        else RpcId(peer, MethodName.SeatAnswer, deckKey, granted);
    }

    /// <summary>The server, each tick: the held asks asked again (answered, held on, or refused once their time is up).</summary>
    private void AnswerHeld()
    {
        int n = _held.Count;
        for (int i = 0; i < n; i++)
        {
            var h = _held[i];
            Answer(h.Peer, h.Key, h.Seat, h.Body, h.Until);
        }
        _held.RemoveRange(0, n);
    }

    /// <summary>A body standing within a vehicle's parked box (and a metre round it): aboard, whatever its DeckOn says yet.</summary>
    private static bool Within(FootPlayer p, Vehicle v)
    {
        var size = v.Car.Ride.ParkedBox.Size;
        return p.Global.DistanceTo(v.Car.Global) < Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) * 0.5f + 1f;
    }

    private void Free(long peer, string deckKey, FootPlayer? body = null)
    {
        // an ask still held (#2184) is over: it stood up, or got off, before it was answered
        _held.RemoveAll(h => h.Peer == peer && h.Key == deckKey && h.Body == body);
        if (!_vehicles.TryGetValue(deckKey, out var v) || (body ?? PlayerOf(peer)) is not { } asker) return;
        ulong who = asker.GetInstanceId();
        foreach (var (s, p) in v.Seated.ToList()) if (p == who) v.Seated.Remove(s);
        Publish(v);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SeatAnswer(string deckKey, int seat) => Answered(deckKey, seat);

    private void Answered(string deckKey, int seat)
    {
        if (_asked.Remove(deckKey, out var then)) then(seat);
    }

    // ---- every peer: the records ----

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Record(string deckKey, byte[] packed)
    {
        if (TransitRecord.Unpack(packed) is not { } r) return;
        _records[deckKey] = r;
        RecordChanged?.Invoke(deckKey);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Gone(string deckKey)
    {
        _records.Remove(deckKey);
        RecordChanged?.Invoke(deckKey);
    }
}
