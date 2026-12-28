using System.Text.Json;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Airports.Passenger;

/// <summary>What a passenger asks the airport. Added at the end only: on the wire.</summary>
public enum PassengerAsk : byte
{
    Buy, CheckIn, AnotherSeat, ReadPass, GiveUp,
    /// <summary>The asker was knocked out: what is held comes back.</summary>
    Down,
    /// <summary>Aboard a flight that is under way: to its destination now.</summary>
    ToDestination,
    /// <summary>One's own bag, off the belt.</summary>
    TakeBag,
    /// <summary>Sent to a place this game has no ground at: back to the airport one left from.</summary>
    NoGround,
    /// <summary>Sent to a place without an airport of this world: standing there now (#3231).</summary>
    Landed,
}

/// <summary>
/// Players as airline passengers (#2935), at <c>World/AirPassengers</c> on the server and on every client: the server keeps
/// what each holds (<see cref="PassengerRecord"/>, by the player's id) and decides by its own plans and book; offline this copy
/// is its own server by the same methods. The rules are <see cref="PassengerRules"/>. See <c>docs/notes/world/airport-passenger.md</c>.
/// </summary>
public partial class AirPassengers : Node
{
    public const string NodeName = "AirPassengers";
    public static AirPassengers? Instance { get; private set; }

    private bool _server, _alone;
    private Inventory? _pack;
    private Func<IEnumerable<FootPlayer>> _players = () => [];
    private Func<FootPlayer?> _me = () => null;

    /// <summary>Whether this copy decides: the server, or a game played alone.</summary>
    private bool Authority => _server || _alone;
    private const long Self = 1;

    public static AirPassengers Create(Node world, bool server, bool alone, Func<IEnumerable<FootPlayer>> players, Inventory? pack = null, Func<FootPlayer?>? me = null)
    {
        var node = new AirPassengers { Name = NodeName, _server = server, _alone = alone, _pack = pack, _players = players, _me = me ?? (() => null) };
        world.AddChild(node);
        return node;
    }

    public override void _EnterTree()
    {
        Instance = this;
        Teleporter.Arrived += Landed;
    }

    public override void _ExitTree()
    {
        Teleporter.Arrived -= Landed;
        if (_ids != null) _ids.Identified -= Identified;
        _ids = null;
        if (_transit is { } t && IsInstanceValid(t)) t.Reserved = null;
        if (Instance == this) Instance = null;
    }

    public override void _Ready()
    {
        if (Authority) ReadyServer();
        if (!_server) ReadyClient();
    }

    public override void _Process(double delta)
    {
        if (Authority) StepServer(delta);
        if (!_server) StepClient(delta);
    }

    // ---- the wire --------------------------------------------------------------------------------------------------------------

    private const int MaxStacks = 80, MaxText = 32_768;

    private static string Pack(List<HeldStack> stacks) => JsonSerializer.Serialize(stacks);

    /// <summary>Null for anything that is no list of items somebody can carry.</summary>
    private static List<HeldStack>? Unpack(string text)
    {
        if (text.Length > MaxText) return null;
        try
        {
            return JsonSerializer.Deserialize<List<HeldStack>>(text) is { Count: <= MaxStacks } l
                && l.TrueForAll(s => s is { Item: not null, Count: > 0 and <= 9999 } && Enum.TryParse<ItemId>(s.Item, out var id) && Enum.IsDefined(id) && id != ItemId.None) ? l : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>To the authority: over the wire, or this copy's own. False while there is no connection.</summary>
    private bool ToServer(StringName method, Action here, params Variant[] args)
    {
        if (Authority) { here(); return true; }
        if (!NetLink.Online(this)) return false;
        RpcId(1, method, args);
        return true;
    }

    private void ToOwner(long peer, StringName method, Action here, params Variant[] args)
    {
        if (!_server) { if (peer == Self) here(); }
        else if (peer > 1 && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, method, args);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Ask(byte what, string airport, string flight)
    {
        if (_server) Serve(Multiplayer.GetRemoteSenderId(), (PassengerAsk)what, airport, flight);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Hand(string token, byte kind, string airport, string stacks)
    {
        if (_server) ServeHand(Multiplayer.GetRemoteSenderId(), token, (HeldKind)kind, airport, stacks);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Got(string token, string missing)
    {
        if (_server) ServeGot(Multiplayer.GetRemoteSenderId(), token, missing);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Mine(string record)
    {
        if (PassengerRecord.FromJson(record) is { } r) TakeRecord(r);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Said(byte what, byte answer) => TakeAnswer((PassengerAsk)what, (PassengerAnswer)answer);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Kept(string token, bool kept) => TakeKept(token, kept);

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void Back(string token, byte kind, string stacks)
    {
        if (Unpack(stacks) is { } l) TakeBack(token, (HeldKind)kind, l);
    }

    /// <summary>Everybody: the passengers' bags on the reclaim belts, all of them, when they change.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void OnBelts(string bags) => TakeBelts(JsonSerializer.Deserialize<List<BeltBag>>(bags) ?? []);

    /// <summary>Everybody: an arch or a gate's reader was heard. Lost ones are no loss.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable)]
    private void Heard(byte sound, string terminal, int anchor) => PlayHeard(sound, terminal, anchor);
}
