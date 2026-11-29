using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.World;

/// <summary>
/// Boarding the vehicles the server runs (#2105, B1 of <c>docs/plans/transit-boarding.md</c>): one contract for every mode
/// (the CGN steamers first, #379; the timetabled buses and trams after #2062's P6; trains later). At <c>World/Transit</c> on
/// the server and every client (offline the game is its own server).
/// <list type="bullet">
/// <item><b>Registered by its pilot</b> (the server's): <see cref="Register"/> a <see cref="VehicleBody"/> the server owns with its
/// <see cref="ServiceLine"/>; the pilot calls <see cref="Vehicle.Arrived"/> standing at a stop and waits for
/// <see cref="Vehicle.MayLeave"/> before it moves on (<see cref="Vehicle.Departing"/>). While <see cref="Vehicle.Boarded"/>
/// it never snaps, culls or re-places the vehicle.</item>
/// <item><b>The doors are the service's</b>: opened on arrival and shut before leaving by <see cref="TransitDwell"/>, held while
/// anyone stands on a door step; a door button reopens them only during a dwell (<see cref="VehicleManager"/> routes it here).</item>
/// <item><b>Riders</b> are read from the players' own replicated place aboard (<c>DeckOn</c> = <c>v:</c> + the vehicle's name,
/// <c>DeckSection</c>, <c>DeckPos</c>: #162; every other peer draws them on its copy of the vehicle already).</item>
/// <item><b>Seats</b> are sat on the deck, never claimed (no player hosts a transit vehicle): a rider asks
/// (<see cref="AskSeat"/>), the server grants a free one and the rider sits there (<see cref="FootPlayer.TrySitAboard"/>).</item>
/// <item><b>Every peer</b> gets each vehicle's <see cref="TransitRecord"/> on change (reliable), and all of them on join.</item>
/// </list>
/// Nothing here drives: the pilot does (<see cref="VehicleBody.PilotMove"/> holds the vehicle's own physics while it steps it).
/// </summary>
public partial class TransitService : Node
{
    public const string NodeName = "Transit";
    public static TransitService? Instance { get; private set; }

    /// <summary>A registered vehicle on the server: its line, its dwell, its riders and seats.</summary>
    public sealed class Vehicle
    {
        public required VehicleBody Body { get; init; }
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

        public string Name => Body.Name;
        public string DeckKey => "v:" + Body.Name;

        /// <summary>Anyone aboard: the pilot must never snap, cull, despawn or re-place it.</summary>
        public bool Boarded => Riders.Count > 0;

        /// <summary>Its dwell is over, its doors shut, nobody on a step: it may move on.</summary>
        public bool MayLeave => Dwell.MayLeave;

        /// <summary>The pilot: standing at stop <paramref name="stop"/>, to leave at server time <paramref name="departAt"/>.</summary>
        public void Arrived(int stop, double departAt)
        {
            Dwell.Arrive(stop, Net.ClockSync.ServerNow, departAt);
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
            var seats = TransitRecord.SeatBits(Body.Ride.Seats.Length);
            foreach (int s in Seated.Keys)
                if (s >= 0 && s / 8 < seats.Length) seats[s / 8] |= (byte)(1 << (s % 8));
            return new TransitRecord(Line.Kind, Line.Name, (byte)Mathf.Clamp(NextStop, 0, 255), Dwell.State, StopRequested, DelaySeconds,
                Dwell.DepartAt, seats);
        }
    }

    private readonly Dictionary<string, Vehicle> _vehicles = new();
    private readonly Dictionary<string, TransitRecord> _records = new();
    private readonly Func<IEnumerable<FootPlayer>> _players;

    /// <summary>Every peer: a vehicle's record changed (its name).</summary>
    public event Action<string>? RecordChanged;

    /// <summary>The rider's peer: the server granted (seat) or refused (-1) a seat in vehicle (name).</summary>
    public event Action<string, int>? SeatAnswered;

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

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAll()
    {
        if (!Multiplayer.IsServer()) return;
        long peer = Multiplayer.GetRemoteSenderId();
        foreach (var v in _vehicles.Values) RpcId(peer, MethodName.Record, v.Name, v.Record().Pack());
    }

    /// <summary>The player a peer plays (not a bot: a bot's authority is the server's).</summary>
    private FootPlayer? PlayerOf(long peer)
    {
        foreach (var p in _players())
            if (IsInstanceValid(p) && !p.Npc && p.GetMultiplayerAuthority() == peer) return p;
        return null;
    }

    // ---- the server: registration and the pilot's side ----

    /// <summary>The server: a vehicle it owns runs <paramref name="line"/> from now on; its doors and seats are this service's.</summary>
    public Vehicle Register(VehicleBody body, ServiceLine line)
    {
        var v = new Vehicle { Body = body, Line = line };
        _vehicles[body.Name] = v;
        body.DoorsOpen = 0;
        GD.Print($"[transit] {line.Kind} {body.Name} registered on line {line.Name} ({line.Stops.Length} stops)");
        return v;
    }

    /// <summary>The server: the vehicle runs no line any more (taken out of service: only once nobody is aboard).</summary>
    public void Unregister(VehicleBody body)
    {
        if (_vehicles.Remove(body.Name) && Online) Rpc(MethodName.Gone, body.Name);
        _records.Remove(body.Name);
    }

    /// <summary>The server's registration of a vehicle, or null: it is no transit vehicle.</summary>
    public Vehicle? Of(VehicleBody body) => _vehicles.GetValueOrDefault(body.Name);

    /// <summary>Every peer: whether a vehicle is a transit vehicle (from its record on a client).</summary>
    public bool IsTransit(VehicleBody body) => _vehicles.ContainsKey(body.Name) || _records.ContainsKey(body.Name);

    /// <summary>Every peer: a vehicle's last record, or null.</summary>
    public TransitRecord? RecordOf(string name) => _records.TryGetValue(name, out var r) ? r : null;

    private bool Online => Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer && Multiplayer.MultiplayerPeer?.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;

    public override void _PhysicsProcess(double delta)
    {
        if (!Multiplayer.IsServer()) return;
        double now = Net.ClockSync.ServerNow;
        foreach (var name in _vehicles.Keys.ToList())
        {
            var v = _vehicles[name];
            if (!IsInstanceValid(v.Body) || !v.Body.IsInsideTree()) { _vehicles.Remove(name); continue; }
            Riders(v);
            bool onStep = OnAnyStep(v);
            v.Dwell.Step(now, onStep);
            byte doors = v.Dwell.DoorsOpen ? DoorMask(v.Body) : (byte)0;
            if (v.Body.DoorsOpen != doors) v.Body.DoorsOpen = doors;
            Publish(v);
        }
    }

    /// <summary>The doors a vehicle has as bits (a ship's two gangways, a bus's doors).</summary>
    private static byte DoorMask(VehicleBody body)
    {
        int max = -1;
        foreach (var deck in body.Ride.Decks)
            foreach (var box in deck.Boxes)
                if (box.Door > max) max = box.Door;
        return (byte)((1 << Mathf.Clamp(max + 1, 0, 4)) - 1);
    }

    /// <summary>Who is aboard, from the players' <c>DeckOn</c>; a seat whose sitter left is free again.</summary>
    private void Riders(Vehicle v)
    {
        v.Riders.Clear();
        foreach (var p in _players())
            if (IsInstanceValid(p) && p.DeckOn == v.DeckKey) v.Riders.Add(p.GetInstanceId());
        foreach (var (seat, who) in v.Seated.ToList())
            if (!v.Riders.Contains(who)) v.Seated.Remove(seat);
    }

    /// <summary>Anyone aboard standing on one of its door steps (their published place in its section).</summary>
    private bool OnAnyStep(Vehicle v)
    {
        foreach (var p in _players())
        {
            if (!IsInstanceValid(p) || p.DeckOn != v.DeckKey) continue;
            foreach (var deck in v.Body.Ride.Decks)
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
        _records[v.Name] = r;
        RecordChanged?.Invoke(v.Name);
        if (Online) Rpc(MethodName.Record, v.Name, r.Pack());
    }

    /// <summary>The server (from <see cref="VehicleManager"/>): a door button of a transit vehicle was pressed by someone at it.</summary>
    public void Button(Vehicle v)
    {
        if (v.Dwell.Button(Net.ClockSync.ServerNow)) GD.Print($"[transit] {v.Name}: a door button opened the doors again");
    }

    // ---- seats ----

    private readonly Dictionary<string, Action<int>> _asked = new();

    /// <summary>The rider: asks for seat <paramref name="seat"/> of the transit vehicle it is aboard; <paramref name="answered"/> gets the seat granted, or -1.</summary>
    public void AskSeat(VehicleBody body, int seat, Action<int> answered)
    {
        _asked[body.Name] = answered;
        if (Multiplayer.IsServer()) { Answer(Multiplayer.GetUniqueId(), body.Name, seat); return; }
        RpcId(1, MethodName.RequestSeat, body.Name, seat);
    }

    private void Answered(string name, int seat)
    {
        SeatAnswered?.Invoke(name, seat);
        if (_asked.Remove(name, out var then)) then(seat);
    }

    /// <summary>The rider: it stood up (its seat is free).</summary>
    public void LeftSeat(VehicleBody body)
    {
        if (Multiplayer.IsServer()) { Free(Multiplayer.GetUniqueId(), body.Name); return; }
        RpcId(1, MethodName.RequestStand, body.Name);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestSeat(string name, int seat)
    {
        if (!Multiplayer.IsServer()) return;
        Answer(Multiplayer.GetRemoteSenderId(), name, seat);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestStand(string name)
    {
        if (!Multiplayer.IsServer()) return;
        Free(Multiplayer.GetRemoteSenderId(), name);
    }

    private void Answer(long peer, string name, int seat)
    {
        int granted = -1;
        if (_vehicles.TryGetValue(name, out var v) && PlayerOf(peer) is { } asker)
        {
            Riders(v);
            ulong who = asker.GetInstanceId();
            // aboard, a seat that is one (0 is the wheel: never a rider's), not someone else's
            if (v.Riders.Contains(who) && seat > 0 && seat < v.Body.Ride.Seats.Length && !v.Seated.ContainsKey(seat))
            {
                foreach (var (s, p) in v.Seated.ToList()) if (p == who) v.Seated.Remove(s);
                v.Seated[seat] = who;
                granted = seat;
                Publish(v);
            }
        }
        if (peer == Multiplayer.GetUniqueId()) Answered(name, granted);
        else RpcId(peer, MethodName.SeatAnswer, name, granted);
    }

    private void Free(long peer, string name)
    {
        if (!_vehicles.TryGetValue(name, out var v) || PlayerOf(peer) is not { } asker) return;
        ulong who = asker.GetInstanceId();
        foreach (var (s, p) in v.Seated.ToList()) if (p == who) v.Seated.Remove(s);
        Publish(v);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SeatAnswer(string name, int seat) => Answered(name, seat);

    // ---- every peer: the records ----

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Record(string name, byte[] packed)
    {
        if (TransitRecord.Unpack(packed) is not { } r) return;
        _records[name] = r;
        RecordChanged?.Invoke(name);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Gone(string name)
    {
        _records.Remove(name);
        RecordChanged?.Invoke(name);
    }
}
