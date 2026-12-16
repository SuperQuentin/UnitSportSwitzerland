using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;
using UnitSport.Player;

namespace UnitSport.World;

/// <summary>
/// Who drives which timetabled train trip (#76 T3, plan <c>docs/plans/timetabled-trains.md</c> §3). The server owns it: a
/// driver asks (<see cref="Ask"/>; a bot's way on the server is <see cref="Take"/>), the server grants the trip to one driver
/// only and sends every peer the record, and every peer's traffic drops its AI copy of a taken trip and never spawns it
/// (<see cref="IsTaken"/>). A trip is freed when its driver ends it (<see cref="Release"/>), leaves the cab or the game. The
/// driver's peer runs the trip and rates it; the sheet goes to the server, kept in the driver's records
/// (<c>user://trains/service.json</c>, by <see cref="Net.PlayerIds"/> id). At <c>World/TrainService</c> on the server and
/// every client (offline the game is its own server). A line is its index into <see cref="Traffic.TrainLines"/> (the same file
/// on every peer), a trip its run's key.
/// </summary>
public partial class TrainService : Node
{
    public const string NodeName = "TrainService";
    public static TrainService? Instance { get; private set; }

    /// <summary>A taken trip: its driver's peer and name, the line's number for the logs.</summary>
    public readonly record struct Taken(long Peer, string Driver);

    /// <summary>
    /// A trip a relief card holds for its holder (#2394): the holder's peer and name, the card, the stops it is taken at and
    /// handed back at, until when it waits (simulation s), and whether the holder took the service.
    /// </summary>
    public readonly record struct Reservation(long Peer, string Holder, string Card, int From, int Until, double HeldUntil, bool Taken);

    private readonly Dictionary<(int Line, long Trip), Taken> _taken = new();
    private readonly Dictionary<(int Line, long Trip), Reservation> _reserved = new();
    private readonly Func<IEnumerable<FootPlayer>> _players;

    /// <summary>
    /// Whether someone drives trip <paramref name="trip"/> of line <paramref name="line"/>, or a relief card holds it (every
    /// peer): either way no AI train runs it and no other driver is offered it.
    /// </summary>
    public static bool IsTaken(int line, long trip) => Instance is { } s && (s._taken.ContainsKey((line, trip)) || s._reserved.ContainsKey((line, trip)));

    /// <summary>The relief card's hold on a trip (#2394, every peer), or null.</summary>
    public static Reservation? ReservationOf(int line, long trip) =>
        Instance is { } s && s._reserved.TryGetValue((line, trip), out var r) ? r : null;

    /// <summary>Every trip a relief card holds, as this peer knows them.</summary>
    public static IEnumerable<((int Line, long Trip) Key, Reservation Hold)> Reservations =>
        Instance?._reserved.Select(kv => (kv.Key, kv.Value)) ?? [];

    /// <summary>Whether this peer holds the trip by a relief card and has not taken it yet (the cab offers it to it alone).</summary>
    public static bool ReservedHere(int line, long trip) =>
        Instance is { } s && s._reserved.TryGetValue((line, trip), out var r) && !r.Taken && r.Peer == s.Multiplayer.GetUniqueId();

    /// <summary>
    /// The server: a driven trip's sheet arrived (#2394): the driver's peer, the line, the trip, the sheet. The errands pay
    /// a relief card from it. Static, so a listener made before this node hears it.
    /// </summary>
    public static event Action<long, int, long, ServiceSheet>? Driven;

    /// <summary>Every taken trip as this peer knows them.</summary>
    public static IEnumerable<((int Line, long Trip) Key, Taken Who)> All =>
        Instance?._taken.Select(kv => (kv.Key, kv.Value)) ?? [];

    /// <summary>The server's answer to this peer's ask: the line, the trip, granted or not.</summary>
    public event Action<int, long, bool>? Answered;

    /// <summary>A record came or went (every peer): the line, the trip, taken now or freed.</summary>
    public event Action<int, long, bool>? Changed;

    /// <summary>Sheets the server kept this session (the checks read them).</summary>
    public readonly List<ServiceSheet> Kept = new();

    public static TrainService Create(Node world, Func<IEnumerable<FootPlayer>> players)
    {
        var s = new TrainService(players) { Name = NodeName };
        world.AddChild(s);
        return s;
    }

    private TrainService(Func<IEnumerable<FootPlayer>> players) => _players = players;

    public override void _EnterTree() => Instance = this;
    public override void _ExitTree() { if (Instance == this) Instance = null; }

    public override void _Ready()
    {
        if (Online && !Multiplayer.IsServer()) RpcId(1, MethodName.RequestAll);
        if (IsServer) Multiplayer.PeerDisconnected += FreePeer;
    }

    private bool Online => Multiplayer.MultiplayerPeer is not OfflineMultiplayerPeer && Multiplayer.MultiplayerPeer?.GetConnectionStatus() == MultiplayerPeer.ConnectionStatus.Connected;
    private bool IsServer => !Online || Multiplayer.IsServer();

    // ---- a driver's peer ----

    /// <summary>Asks the server for a trip; <see cref="Answered"/> says whether it was granted.</summary>
    public void Ask(int line, long trip)
    {
        if (IsServer) Answered?.Invoke(line, trip, Take(Multiplayer.GetUniqueId(), PlayerOf(Multiplayer.GetUniqueId())?.Name ?? "Driver", line, trip));
        else RpcId(1, MethodName.Request, line, trip);
    }

    /// <summary>Ends this peer's trip (the terminus, ended early, out of the cab).</summary>
    public void Release(int line, long trip)
    {
        if (IsServer) Free(Multiplayer.GetUniqueId(), line, trip);
        else RpcId(1, MethodName.Leave, line, trip);
    }

    /// <summary>Sends a finished trip's sheet to the server, kept in this driver's records.</summary>
    public void Submit(ServiceSheet sheet)
    {
        string json = JsonSerializer.Serialize(sheet, Json);
        if (IsServer) Keep(Multiplayer.GetUniqueId(), json);
        else RpcId(1, MethodName.Sheet, json);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Request(int line, long trip)
    {
        if (!Multiplayer.IsServer()) return;
        long peer = Multiplayer.GetRemoteSenderId();
        bool ok = Take(peer, PlayerOf(peer)?.Name ?? $"Player {peer}", line, trip);
        RpcId(peer, MethodName.Answer, line, trip, ok);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Leave(int line, long trip)
    {
        if (Multiplayer.IsServer()) Free(Multiplayer.GetRemoteSenderId(), line, trip);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Sheet(string json)
    {
        if (Multiplayer.IsServer()) Keep(Multiplayer.GetRemoteSenderId(), json);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Answer(int line, long trip, bool ok) => Answered?.Invoke(line, trip, ok);

    // ---- the server ----

    /// <summary>
    /// The server: <paramref name="peer"/> (a bot's: the server's own, 1) drives the trip from now on, unless another driver
    /// has it (a driver asking again keeps it). Every peer gets the record. A peer drives one trip at a time: its other is freed.
    /// </summary>
    public bool Take(long peer, string driver, int line, long trip)
    {
        if (!IsServer) return false;
        if (_taken.TryGetValue((line, trip), out var had)) return had.Peer == peer && had.Driver == driver;
        // its own hold lapsed while the take was on its way: the substitute drives it, not an unpaid holder (#2394)
        if (_lapses.Bars(line, trip, peer, Traffic.BusClock()))
        {
            GD.Print($"[trainservice] {driver} is refused line {line} trip {trip}: the hold lapsed");
            return false;
        }
        // a trip a relief card holds is its holder's alone (#2394); taken, it waits no longer
        if (_reserved.TryGetValue((line, trip), out var hold))
        {
            if (hold.Peer != peer) return false;
            SetReservation(line, trip, hold with { Taken = true });
        }
        foreach (var key in _taken.Where(kv => kv.Value.Peer == peer && kv.Value.Driver == driver).Select(kv => kv.Key).ToList())
            Free(peer, key.Line, key.Trip);
        _taken[(line, trip)] = new Taken(peer, driver);
        GD.Print($"[trainservice] {driver} takes line {line} trip {trip}");
        if (Online) Rpc(MethodName.Record, line, trip, peer, driver);
        Changed?.Invoke(line, trip, true);
        return true;
    }

    /// <summary>The server: the trip is free again (only its driver's peer frees it).</summary>
    public void Free(long peer, int line, long trip)
    {
        if (!IsServer || !_taken.TryGetValue((line, trip), out var had) || had.Peer != peer) return;
        _taken.Remove((line, trip));
        GD.Print($"[trainservice] {had.Driver} ends line {line} trip {trip}");
        if (Online) Rpc(MethodName.Gone, line, trip);
        Changed?.Invoke(line, trip, false);
        // a relief card's trip left without a sheet (out of the cab, ended before a stop was rated): its hold ends too (#2394)
        if (_reserved.TryGetValue((line, trip), out var hold) && hold.Taken && hold.Peer == peer) Unreserve(line, trip, "the driver left it");
    }

    private void FreePeer(long peer)
    {
        foreach (var key in _taken.Where(kv => kv.Value.Peer == peer).Select(kv => kv.Key).ToList()) Free(peer, key.Line, key.Trip);
        foreach (var key in _reserved.Where(kv => kv.Value.Peer == peer).Select(kv => kv.Key).ToList()) Unreserve(key.Line, key.Trip, "its holder left");
    }

    // ---- the server: relief cards' holds (#2394) ----

    /// <summary>
    /// The server: a relief card holds the trip for <paramref name="peer"/> until <paramref name="heldUntil"/> (simulation s),
    /// unless it is driven or held already. Every peer gets the record: their traffic drops the AI copy at once.
    /// </summary>
    public bool Reserve(long peer, string holder, string card, int line, long trip, int from, int until, double heldUntil)
    {
        if (!IsServer || _taken.ContainsKey((line, trip)) || _reserved.ContainsKey((line, trip))) return false;
        SetReservation(line, trip, new Reservation(peer, holder, card, from, until, heldUntil, false));
        GD.Print($"[trainservice] {holder} holds line {line} trip {trip} for {card} until {heldUntil:F0}");
        return true;
    }

    /// <summary>The server: the hold ends (the card done, given up or lapsed); a trip not driven runs as the AI's again.</summary>
    public void Unreserve(int line, long trip, string why)
    {
        if (!IsServer || !_reserved.Remove((line, trip), out var had)) return;
        GD.Print($"[trainservice] {had.Holder}'s hold on line {line} trip {trip} ends: {why}");
        if (Online) Rpc(MethodName.Unreserved, line, trip);
        Changed?.Invoke(line, trip, IsTaken(line, trip));
    }

    private void SetReservation(int line, long trip, Reservation r)
    {
        _reserved[(line, trip)] = r;
        if (Online) Rpc(MethodName.Reserved, line, trip, r.Peer, r.Holder, r.Card, r.From, r.Until, r.HeldUntil, r.Taken);
        Changed?.Invoke(line, trip, true);
    }

    private double _holdsCheckedAt;
    private readonly List<(int, long)> _lapsed = new();
    private readonly Adventure.Errands.ReliefLapses _lapses = new();

    /// <summary>The server, twice a second: a hold not taken by its departure plus the grace lapses: a substitute drives.</summary>
    public override void _Process(double delta)
    {
        if (!IsServer || _reserved.Count == 0) return;
        double now = Traffic.BusClock();
        if (Math.Abs(now - _holdsCheckedAt) < 0.5) return;
        _holdsCheckedAt = now;
        _lapsed.Clear();
        foreach (var (key, r) in _reserved)
            if (!r.Taken && now > r.HeldUntil) _lapsed.Add(key);
        foreach (var (line, trip) in _lapsed)
        {
            if (_reserved.TryGetValue((line, trip), out var r)) _lapses.Lapsed(line, trip, r.Peer, now);
            Unreserve(line, trip, "the departure passed, a substitute drives");
        }
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAll()
    {
        if (!Multiplayer.IsServer()) return;
        long peer = Multiplayer.GetRemoteSenderId();
        foreach (var (key, who) in _taken) RpcId(peer, MethodName.Record, key.Line, key.Trip, who.Peer, who.Driver);
        foreach (var (key, r) in _reserved) RpcId(peer, MethodName.Reserved, key.Line, key.Trip, r.Peer, r.Holder, r.Card, r.From, r.Until, r.HeldUntil, r.Taken);
    }

    private FootPlayer? PlayerOf(long peer)
    {
        foreach (var p in _players())
            if (IsInstanceValid(p) && !p.Npc && p.GetMultiplayerAuthority() == peer) return p;
        return null;
    }

    // ---- the driver's records ----

    private const string RecordsFile = "user://trains/service.json";
    /// <summary>The trips kept per driver: the last ones only.</summary>
    private const int KeptPerDriver = 50;

    private static readonly JsonSerializerOptions Json = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, WriteIndented = false,
    };

    private void Keep(long peer, string json)
    {
        ServiceSheet? sheet;
        try { sheet = JsonSerializer.Deserialize<ServiceSheet>(json, Json); }
        catch (JsonException ex) { GD.PushWarning($"[trainservice] a sheet from {peer}: {ex.Message}"); return; }
        if (sheet is null) return;
        Kept.Add(sheet);
        Driven?.Invoke(peer, sheet.LineIndex, sheet.Trip, sheet);
        // a relief card's trip driven to its end, or given up: the hold is over either way (the errands settled the card above)
        if (_reserved.TryGetValue((sheet.LineIndex, sheet.Trip), out var hold) && hold.Peer == peer) Unreserve(sheet.LineIndex, sheet.Trip, "driven");
        string id = Net.PlayerIds.Server?.IdOf(peer) ?? $"name:{sheet.Driver}";
        GD.Print($"[trainservice] sheet {sheet.Line} {sheet.Destination} by {sheet.Driver}: {sheet.Score} / 100, {sheet.Stops.Count} stops{(sheet.Completed ? "" : ", ended early")}");
        var records = Load();
        if (!records.TryGetValue(id, out var list)) records[id] = list = new List<ServiceSheet>();
        list.Add(sheet);
        if (list.Count > KeptPerDriver) list.RemoveRange(0, list.Count - KeptPerDriver);
        Core.JsonStore.SaveAsync(RecordsFile, records, Json, ex => GD.PushWarning($"[trainservice] {RecordsFile}: {ex.Message}"));
    }

    private Dictionary<string, List<ServiceSheet>>? _records;

    private Dictionary<string, List<ServiceSheet>> Load()
    {
        if (_records is not null) return _records;
        try
        {
            if (Godot.FileAccess.FileExists(RecordsFile))
            {
                using var f = Godot.FileAccess.Open(RecordsFile, Godot.FileAccess.ModeFlags.Read);
                _records = JsonSerializer.Deserialize<Dictionary<string, List<ServiceSheet>>>(f.GetAsText(), Json);
            }
        }
        catch (Exception ex) { GD.PushWarning($"[trainservice] {RecordsFile}: {ex.Message}"); }
        return _records ??= new();
    }

    // ---- every peer: the records ----

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Record(int line, long trip, long peer, string driver)
    {
        _taken[(line, trip)] = new Taken(peer, driver);
        Changed?.Invoke(line, trip, true);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Gone(int line, long trip)
    {
        _taken.Remove((line, trip));
        Changed?.Invoke(line, trip, IsTaken(line, trip));
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Reserved(int line, long trip, long peer, string holder, string card, int from, int until, double heldUntil, bool taken)
    {
        _reserved[(line, trip)] = new Reservation(peer, holder, card, from, until, heldUntil, taken);
        Changed?.Invoke(line, trip, true);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Unreserved(int line, long trip)
    {
        _reserved.Remove((line, trip));
        Changed?.Invoke(line, trip, IsTaken(line, trip));
    }
}
