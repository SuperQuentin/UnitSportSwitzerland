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

    private readonly Dictionary<(int Line, long Trip), Taken> _taken = new();
    private readonly Func<IEnumerable<FootPlayer>> _players;

    /// <summary>Whether someone drives trip <paramref name="trip"/> of line <paramref name="line"/> (every peer).</summary>
    public static bool IsTaken(int line, long trip) => Instance?._taken.ContainsKey((line, trip)) == true;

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
    }

    private void FreePeer(long peer)
    {
        foreach (var key in _taken.Where(kv => kv.Value.Peer == peer).Select(kv => kv.Key).ToList()) Free(peer, key.Line, key.Trip);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestAll()
    {
        if (!Multiplayer.IsServer()) return;
        long peer = Multiplayer.GetRemoteSenderId();
        foreach (var (key, who) in _taken) RpcId(peer, MethodName.Record, key.Line, key.Trip, who.Peer, who.Driver);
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
        Changed?.Invoke(line, trip, false);
    }
}
