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
        public byte Doors { get => body.DoorsOpen; set => body.DoorsOpen = value; }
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

    /// <summary>A registered vehicle on the server: its line, its dwell, its riders and seats.</summary>
    public sealed class Vehicle
    {
        public required ITransitVehicle Car { get; init; }
        public required ServiceLine Line { get; init; }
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

        /// <summary>Its dwell is over, its doors shut, nobody on a step: it may move on.</summary>
        public bool MayLeave => Dwell.MayLeave;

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

    /// <summary>The server: a vehicle runs <paramref name="line"/> from now on; its doors and seats are this service's.</summary>
    public Vehicle Register(ITransitVehicle car, ServiceLine line)
    {
        var v = new Vehicle { Car = car, Line = line };
        _vehicles[car.DeckKey] = v;
        car.Doors = 0;
        GD.Print($"[transit] {line.Kind} {car.DeckKey} registered on line {line.Name} ({line.Stops.Length} stops)");
        return v;
    }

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

    /// <summary>The deck key a deck's host goes by (what <c>DeckOn</c> says aboard it).</summary>
    public static string KeyOf(Node3D host) => host is VehicleBody b ? "v:" + b.Name : host.Name;

    public override void _PhysicsProcess(double delta)
    {
        if (!Multiplayer.IsServer()) return;
        double now = Net.ClockSync.SimNow;
        foreach (var key in _vehicles.Keys.ToList())
        {
            var v = _vehicles[key];
            if (!v.Car.Valid) { Unregister(key); continue; }
            Riders(v);
            v.Dwell.Step(now, OnAnyStep(v));
            byte doors = v.Dwell.DoorsOpen ? DoorMask(v.Car.Ride) : (byte)0;
            if (v.Car.Doors != doors) v.Car.Doors = doors;
            Publish(v);
        }
    }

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
            if (IsInstanceValid(p) && p.DeckOn == v.Key) v.Riders.Add(p.GetInstanceId());
        if (v.Riders.Count != was) GD.Print($"[transit] {v.Key}: {v.Riders.Count} aboard");
        foreach (var (seat, who) in v.Seated.ToList())
            if (!v.Riders.Contains(who)) v.Seated.Remove(seat);
    }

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
        if (v.Dwell.Button(Net.ClockSync.SimNow)) GD.Print($"[transit] {v.Key}: a door button opened the doors again");
    }

    /// <summary>The rider: a door button of the transit vehicle named <paramref name="deckKey"/> (it only reopens the doors during a dwell).</summary>
    public void PressButton(string deckKey)
    {
        if (Multiplayer.IsServer()) { if (OfKey(deckKey) is { } v) Button(v); return; }
        RpcId(1, MethodName.RequestButton, deckKey);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestButton(string deckKey)
    {
        // a button only reopens doors during a dwell: harmless from anyone, so no reach check
        if (Multiplayer.IsServer() && OfKey(deckKey) is { } v) Button(v);
    }

    // ---- seats ----

    /// <summary>The rider: asks for seat <paramref name="seat"/> of the transit vehicle it is aboard; <paramref name="answered"/> gets the seat granted, or -1.</summary>
    public void AskSeat(string deckKey, int seat, Action<int> answered)
    {
        _asked[deckKey] = answered;
        if (Multiplayer.IsServer()) { Answer(Multiplayer.GetUniqueId(), deckKey, seat); return; }
        RpcId(1, MethodName.RequestSeat, deckKey, seat);
    }

    /// <summary>The rider: it stood up (its seat is free).</summary>
    public void LeftSeat(string deckKey)
    {
        if (Multiplayer.IsServer()) { Free(Multiplayer.GetUniqueId(), deckKey); return; }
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

    private void Answer(long peer, string deckKey, int seat)
    {
        int granted = -1;
        if (_vehicles.TryGetValue(deckKey, out var v) && PlayerOf(peer) is { } asker)
        {
            Riders(v);
            ulong who = asker.GetInstanceId();
            // aboard (its DeckOn may come a moment after its ask: then standing within the vehicle's box), a seat that is
            // one (0 is the wheel: the crew's), not someone else's
            if ((v.Riders.Contains(who) || Within(asker, v)) && seat > 0 && seat < v.Car.Ride.Seats.Length && !v.Seated.ContainsKey(seat))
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

    /// <summary>A body standing within a vehicle's parked box (and a metre round it): aboard, whatever its DeckOn says yet.</summary>
    private static bool Within(FootPlayer p, Vehicle v)
    {
        var size = v.Car.Ride.ParkedBox.Size;
        return p.Global.DistanceTo(v.Car.Global) < Mathf.Max(size.X, Mathf.Max(size.Y, size.Z)) * 0.5f + 1f;
    }

    private void Free(long peer, string deckKey)
    {
        if (!_vehicles.TryGetValue(deckKey, out var v) || PlayerOf(peer) is not { } asker) return;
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
