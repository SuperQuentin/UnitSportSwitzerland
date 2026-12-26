using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Radio;

/// <summary>
/// The airports' radio (#2642), at <c>World/AirRadio</c> on the server and every client. Whoever decides the air traffic puts what its
/// controllers decide on their frequencies (<see cref="RadioDesk"/>) and sends each exchange, a few bytes, to everybody near that airport
/// just before it begins; each peer writes and voices it itself (<see cref="RadioWords"/>, <see cref="RadioSounds"/>), so all hear the same at
/// the same moment of the shared clock. Listening: <c>AirRadio.Listen.cs</c>. A player who flies may ask (<see cref="Ask"/>).
/// See <c>docs/notes/world/airport-radio.md</c>.
/// </summary>
public partial class AirRadio : Node
{
    public const string NodeName = "AirRadio";

    public static AirRadio? Instance { get; private set; }

    private readonly AirTraffic _air;
    private readonly Func<FootPlayer?> _local;
    private readonly bool _server;

    /// <summary>An exchange has come to this peer: the airport's code, and it.</summary>
    public event Action<string, RadioCall>? Came;

    public static AirRadio Create(Node world, AirTraffic air, Func<FootPlayer?> local, bool server)
    {
        var r = new AirRadio(air, local, server) { Name = NodeName };
        world.AddChild(r);
        return r;
    }

    private AirRadio(AirTraffic air, Func<FootPlayer?> local, bool server) => (_air, _local, _server) = (air, local, server);

    private bool Decides => _server || Multiplayer.MultiplayerPeer is null or OfflineMultiplayerPeer;
    private bool Online => NetLink.Online(this);

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        _air.Said -= OnSaid;
        if (_air.Pilots == Flying) _air.Pilots = null;
    }

    public override void _Ready()
    {
        if (Decides)
        {
            _air.Said += OnSaid;
            _air.Pilots = Flying;
        }
        if (!_server) ReadyToListen();
    }

    // ---- the airports' stations ------------------------------------------------------------------------

    private readonly Dictionary<string, RadioStation> _stations = new(StringComparer.Ordinal);

    /// <summary>The same on every peer: from what all are told of the airport.</summary>
    public RadioStation Station(AirTraffic.Field f)
    {
        if (!_stations.TryGetValue(f.Code, out var s)) _stations[f.Code] = s = new RadioStation(f.Code, f.Wire.Info.City is { Length: > 0 } city ? city : f.Wire.Info.Name, f.Wire.Facilities.Stands.Length);
        return s;
    }

    private AirTraffic.Field? Field(string code)
    {
        foreach (var f in _air.Fields) if (f.Code == code) return f;
        return null;
    }

    // ---- the deciding peer: the controllers at their microphones ---------------------------------------

    private sealed class Desk
    {
        public required RadioDesk Radio { get; init; }
        public required byte Epoch;
    }

    private readonly Dictionary<string, Desk> _desks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _airlines = new(StringComparer.Ordinal);
    private double _look;

    private void OnSaid(string code, TrafficEvent e)
    {
        if (Field(code) is not { Host: { } h } f) return;
        if (!_desks.TryGetValue(code, out var desk)) _desks[code] = desk = new Desk { Radio = new RadioDesk(Station(f)), Epoch = f.Epoch };
        if (desk.Epoch != f.Epoch) { desk.Epoch = f.Epoch; desk.Radio.Clear(); }
        if (e.Flight.Length > 0 && !_airlines.ContainsKey(Icao(e.Callsign)) && AirportFlights.Book(code)?.Find(e.Flight, e.At) is { } flight) _airlines[flight.Airline.Icao] = flight.Airline.Name;
        // a place has no name of its own: the taxiway it is on
        if (e.Kind is TrafficEventKind.WayClosed or TrafficEventKind.WayFree) e = e with { Via = h.Site.Map.TaxiwayAt(e.X, e.Y) };
        desk.Radio.Hear(e, h.Wind, Called);
    }

    private static string Icao(string callsign) => callsign.Length > 3 ? callsign[..3] : callsign;
    private string Called(string callsign) => RadioWords.Callsign(callsign, _airlines.GetValueOrDefault(Icao(callsign)) ?? "");

    public override void _PhysicsProcess(double delta)
    {
        if (!Decides || (_look -= delta) > 0) return;
        _look = 0.1;
        foreach (var (code, desk) in _desks)
        {
            if (desk.Radio.Waiting == 0) continue;
            if (Field(code) is not { Host: { Awake: true } h } f) { desk.Radio.Clear(); continue; }
            var now = AirTraffic.At(AirTraffic.Clock);
            while (desk.Radio.Next(now, SimClock.Scale) is { } call)
            {
                var data = call.Write();
                if (Online) foreach (long peer in h.Peers) { RpcId(peer, MethodName.Call, (int)f.Index, data); BytesOut += data.Length; }
                Hear(f, call);
            }
        }
    }

    /// <summary>What was sent, bytes without the RPC's own.</summary>
    public long BytesOut { get; private set; }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Call(int airport, byte[] data)
    {
        if (airport < 0 || airport >= _air.Fields.Count || RadioCall.Read(data) is not { } call) return;
        Hear(_air.Fields[airport], call);
    }

    private void Hear(AirTraffic.Field f, RadioCall call)
    {
        if (!_server) Keep(f, call);
        Came?.Invoke(f.Code, call);
    }

    // ---- a player who flies ----------------------------------------------------------------------------

    private sealed class Pilot
    {
        public required string Code;
        public double At;
    }

    private readonly Dictionary<long, Pilot> _pilots = [];
    private readonly List<Visitor> _flying = [];

    /// <summary>The aircraft with a radio: nobody calls the tower from a wingsuit.</summary>
    public static bool HasRadio(RideKind k) => k is RideKind.Helicopter or RideKind.Plane || Airliner.IsAirliner(k);

    /// <summary>At the controls of an aircraft of their own.</summary>
    public static bool Flies(FootPlayer p) => p.RidingWith == 0 && p.SeatIndex == 0 && HasRadio(p.Ride);

    /// <summary>A pilot's number at every airport, and what they are called there: the same on every peer. <paramref name="who"/>: the body's authority, a bot's name.</summary>
    public static ushort NumberOf(string who) => (ushort)(AirportTraffic.FirstVisitor + FlightRules.Hash(who + ".pilot") % 5000);

    private static string Who(FootPlayer p) => p.Name;

    /// <summary>
    /// The deciding peer: somebody at the controls near an airport asks its controller for something. False when they may not. A bot's
    /// call too (<c>bots/bot-capability-map</c>).
    /// </summary>
    public bool Serve(FootPlayer p, string code, VisitorAsk what)
    {
        if (!Decides || !Flies(p) || Field(code) is not { Host: { Awake: true } } f || p.Global.HorizontalDistanceTo(f.At) > AirTraffic.Wake) return false;
        long id = (long)p.GetInstanceId();
        double now = RealClock.Now;
        if (_pilots.TryGetValue(id, out var known) && now - known.At < 1.5) return false;
        if (_air.See(f, p, NumberOf(Who(p)), RadioWords.Registration(code, Who(p))) is not { } seen) return false;
        _pilots[id] = new Pilot { Code = code, At = now };
        _air.Ask(f, seen, what);
        return true;
    }

    private IReadOnlyList<Visitor> Flying(AirTraffic.Field f)
    {
        if (_pilots.Count == 0) return [];
        _flying.Clear();
        foreach (var (id, pilot) in _pilots)
        {
            if (InstanceFromId((ulong)id) is not FootPlayer p || !IsInstanceValid(p) || !p.IsInsideTree()) { _pilots.Remove(id); break; }
            if (pilot.Code == f.Code && Flies(p) && _air.See(f, p, NumberOf(Who(p)), RadioWords.Registration(f.Code, Who(p))) is { } seen) _flying.Add(seen);
        }
        return _flying.ToArray();
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Asked(int airport, int what)
    {
        if (!_server || airport < 0 || airport >= _air.Fields.Count || what is < 0 or > (int)VisitorAsk.Land) return;
        long sender = Multiplayer.GetRemoteSenderId();
        foreach (var node in GetTree().GetNodesInGroup(FootPlayer.Group))
            if (node is FootPlayer { Npc: false } p && p.GetMultiplayerAuthority() == sender) { Serve(p, _air.Fields[airport].Code, (VisitorAsk)what); return; }
    }

    /// <summary>The local player asks; the controller's answer is on the radio.</summary>
    public bool Ask(VisitorAsk what)
    {
        if (_local() is not { } me || !Flies(me) || _field is not { } f) return false;
        if (Decides) return Serve(me, f.Code, what);
        RpcId(1, MethodName.Asked, (int)f.Index, (int)what);
        return true;
    }
}
