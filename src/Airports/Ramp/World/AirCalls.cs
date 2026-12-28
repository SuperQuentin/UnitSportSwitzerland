using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Vehicles;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// What calls the airports' fire engines and their guard out (#3006), at <c>World/AirCalls</c> on the server and every client. Whoever decides the air
/// traffic says that something has happened, once as it begins and once as it is over: a taxiway closed by a player, a vehicle wrecked on the airfield, an
/// arrival with something wrong; and the way of an arrival that is to be led or saluted. Each peer plans the drives from it by itself
/// (<c>AirRamp.Services.cs</c>). See <c>docs/notes/world/airport-services.md</c>.
/// </summary>
public partial class AirCalls : Node
{
    public const string NodeName = "AirCalls";
    /// <summary>Whoever was asked at a place is left alone there so long, s; and so near is the same place, m.</summary>
    private const double Quiet = 300, SamePlace = 80;

    public static AirCalls? Instance { get; private set; }

    /// <summary>What goes on at an airport, on this peer.</summary>
    public sealed class Desk
    {
        public readonly List<AirCall> Calls = [];
        public readonly List<TaxiCall> Ways = [];
        public readonly List<RunwayWork> Works = [];
        /// <summary>Counts what has come.</summary>
        public int Version;
    }

    private readonly AirTraffic _air;
    private readonly bool _server;
    private readonly Dictionary<string, Desk> _desks = new(StringComparer.Ordinal);
    private readonly HashSet<long> _told = [];

    public static AirCalls Create(Node world, AirTraffic air, bool server)
    {
        var c = new AirCalls(air, server) { Name = NodeName };
        world.AddChild(c);
        return c;
    }

    private AirCalls(AirTraffic air, bool server) => (_air, _server) = (air, server);

    private bool Decides => _server || Multiplayer.MultiplayerPeer is null or OfflineMultiplayerPeer;

    public override void _EnterTree() => Instance = this;

    public override void _ExitTree()
    {
        if (Instance == this) Instance = null;
        _air.Said -= OnSaid;
        _air.Leads -= OnLeads;
        _air.Lends -= OnLends;
        if (_server && Multiplayer != null) Multiplayer.PeerDisconnected -= OnPeerGone;
    }

    private void OnPeerGone(long peer) => _told.Remove(peer);

    public override void _Ready()
    {
        SetProcess(false);
        SetPhysicsProcess(Decides);
        if (_server) Multiplayer.PeerDisconnected += OnPeerGone;
        if (!Decides) return;
        _air.Said += OnSaid;
        _air.Leads += OnLeads;
        _air.Lends += OnLends;
        if (AirfieldSky.Often) FireService.Often();
    }

    public Desk Of(string code)
    {
        if (!_desks.TryGetValue(code, out var d)) _desks[code] = d = new Desk();
        return d;
    }

    // ---- the deciding peer ----------------------------------------------------------------------------

    private int _ids;
    private double _look;
    private readonly HashSet<ulong> _wrecks = [];
    /// <summary>The wrecks and the aircraft with something wrong that have a call open.</summary>
    private readonly Dictionary<int, (string Code, VehicleBody? Wreck, int Craft)> _open = [];

    private void OnSaid(string code, TrafficEvent e)
    {
        switch (e.Kind)
        {
            case TrafficEventKind.WayClosed:
                var at = new Vector2((float)e.X, (float)e.Y);
                // (a wreck is the fire engines')
                if (!Of(code).Calls.Exists(c => c.Kind == AirCallKind.Crash && c.Open && c.At.DistanceTo(at) < 40 || c.Kind == AirCallKind.Blocked && c.At.DistanceTo(at) < SamePlace && (c.Open || AirTraffic.Clock - c.Over < Quiet))) Raise(code, AirCallKind.Blocked, at);
                break;
            case TrafficEventKind.WayFree:
                foreach (var c in Of(code).Calls.ToArray()) if (c.Open && c.Kind == AirCallKind.Blocked && c.At.DistanceTo(new Vector2((float)e.X, (float)e.Y)) < SamePlace) End(code, c.Id);
                break;
            case TrafficEventKind.Inbound when FireService.Troubled(e.Flight):
                Trouble(code, e.Aircraft, e.Runway);
                break;
            // it is off the runway, or not coming
            case TrafficEventKind.TaxiIn or TrafficEventKind.Diverts or TrafficEventKind.TakenOver or TrafficEventKind.OnBlocks:
                foreach (var (id, o) in _open) if (o.Wreck == null && o.Craft == e.Aircraft && o.Code == code) { End(code, id); break; }
                break;
        }
    }

    private void Trouble(string code, int craft, string runway)
    {
        if (Field(code)?.Host is not { } h) return;
        foreach (var r in h.Site.Map.Site.Runways)
            foreach (var end in new[] { r.A, r.B })
                if (end.Designator == runway) { _open[Raise(code, AirCallKind.Trouble, new Vector2((float)end.At.X, (float)end.At.Y))] = (code, null, craft); return; }
    }

    /// <summary>The deciding peer: something has happened at a place of an airport's plane. Its number.</summary>
    public int Raise(string code, AirCallKind kind, Vector2 at)
    {
        var c = new AirCall(++_ids, kind, at, Math.Round(AirTraffic.Clock, 1));
        GD.Print(FormattableString.Invariant($"[aircalls] {code} {c.Id}: {kind} at {at.X:0},{at.Y:0}"));
        Tell(code, c);
        return c.Id;
    }

    public void End(string code, int id)
    {
        _open.Remove(id);
        foreach (var c in Of(code).Calls)
            if (c.Id == id && c.Open)
            {
                GD.Print(FormattableString.Invariant($"[aircalls] {code} {id}: over after {AirTraffic.Clock - c.Begins:0} s"));
                Tell(code, c with { Over = Math.Round(AirTraffic.Clock, 1) });
                return;
            }
    }

    /// <summary>For the checks: a taxiway to stand on, not far from the fire engines.</summary>
    internal Vector2? Taxiway(string code)
    {
        if (Field(code)?.Host is not { } h) return null;
        var site = h.Site.Map.Site;
        if (AirfieldPlan.Of(site).FireStations.FirstOrDefault() is not { } station) return null;
        var place = site.Taxi.Edges.Where(e => e.Kind == TaxiEdgeKind.Taxiway).SelectMany(e => new[] { e.A, e.B }).Select(n => site.Taxi.Nodes[n].At)
            .Where(q => q.DistanceTo(station.At) > 150).OrderBy(q => q.DistanceTo(station.At)).ThenBy(q => q.X).Take(1).ToList();
        return place.Count == 0 ? null : new Vector2((float)place[0].X, (float)place[0].Y);
    }

    /// <summary>A place of an airport's plane on the ground of the world.</summary>
    internal Vector3? Place(string code, Vector2 at) => Field(code) is { } f ? _air.OnField(f, at.X, at.Y) : null;

    /// <summary>For the checks, on the deciding peer: a car that burns at a place, as if a player had crashed it there.</summary>
    internal bool Wreck(string code, Vector2 at)
    {
        if (VehicleManager.Instance is not { Origin: { } origin } vehicles || Place(code, at) is not { } place) return false;
        var kind = CarCatalog.All[0].Kind;
        string? name = vehicles.Place(new VehicleState(kind, origin.ToGlobal(place + Vector3.Up * 0.3f), 0.4f, Vector3.Zero, Rideable.Create(kind)!.MaxHealth, EngineOn: false, Wrecked: false, Throttle: 0f, SpawnedAt: VehicleState.Now), "aircalls_wreck");
        if (name == null || vehicles.GetNodeOrNull<VehicleBody>(name) is not { } body) return false;
        body.Explode();
        return true;
    }

    private void Tell(string code, AirCall c)
    {
        Take(code, c);
        if (_server && NetLink.Online(this)) foreach (long peer in _told) RpcId(peer, MethodName.Called, code, c.Id, (int)c.Kind, c.At, c.Begins, c.Over);
    }

    private void OnLeads(string code, TaxiCall way)
    {
        // the same again: nothing to say
        if (Of(code).Ways.Exists(w => w.Craft == way.Craft && w.SameWay(way))) return;
        Take(code, way);
        if (!_server || !NetLink.Online(this)) return;
        // (everybody, as a call is: who only comes near later would never hear of it, #3226)
        var data = way.Write();
        foreach (long peer in _told) RpcId(peer, MethodName.Led, code, data);
    }

    private void OnLends(string code, RunwayWork w)
    {
        GD.Print(FormattableString.Invariant($"[aircalls] {code}: runway {w.Runway} lent for {w.Task} {w.Turn}, {AirTraffic.At(w.From):HH:mm:ss} to {AirTraffic.At(w.Until):HH:mm:ss}"));
        Take(code, w);
        if (_server && NetLink.Online(this)) foreach (long peer in _told) RpcId(peer, MethodName.Lent, code, w.Id, (int)w.Task, w.Runway, w.Turn, w.Said, w.From, w.Until);
    }

    private AirTraffic.Field? Field(string code)
    {
        foreach (var f in _air.Fields) if (f.Code == code) return f;
        return null;
    }

    public override void _PhysicsProcess(double delta)
    {
        if ((_look -= delta) > 0) return;
        _look = 1;
        // a car, a boat's trailer, an aircraft of a player's own: whatever burns on the airfield
        if (VehicleManager.Instance is { } manager)
            foreach (var n in manager.GetChildren())
                if (n is VehicleBody { Wrecked: true, OnRails: false } v && _wrecks.Add(v.GetInstanceId()) && v.Global.Body == BodyId.Earth)
                    foreach (var f in _air.Fields)
                    {
                        if (f.Host is not { Awake: true } h || v.Global.HorizontalDistanceTo(f.At) > 5000) continue;
                        var (x, _, z) = f.Frame.ToLocal(v.Global.Ecef);
                        if (AirCall.OnField(h.Site.Map.Site, new SitePoint(x, -z))) _open[Raise(f.Code, AirCallKind.Crash, new Vector2((float)x, (float)-z))] = (f.Code, v, 0);
                    }
        foreach (var (id, o) in _open.ToArray())
            if (Field(o.Code)?.Host is not { Awake: true } || o.Wreck != null && (!IsInstanceValid(o.Wreck) || o.Wreck.IsQueuedForDeletion())) End(o.Code, id);
        if (_wrecks.Count > 200) _wrecks.Clear();
    }

    // ---- everybody -------------------------------------------------------------------------------------

    /// <summary>What goes on now, to one who has just come.</summary>
    public void SendTo(long peer)
    {
        _told.Add(peer);
        double now = AirTraffic.Clock;
        foreach (var (code, d) in _desks)
        {
            foreach (var c in d.Calls) if (c.Open || now - c.Over < 600) RpcId(peer, MethodName.Called, code, c.Id, (int)c.Kind, c.At, c.Begins, c.Over);
            foreach (var w in d.Ways) if (now < w.From + w.Takes) RpcId(peer, MethodName.Led, code, w.Write());
            foreach (var w in d.Works) if (now < w.Until) RpcId(peer, MethodName.Lent, code, w.Id, (int)w.Task, w.Runway, w.Turn, w.Said, w.From, w.Until);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Called(string code, int id, int kind, Vector2 at, double begins, double over)
    {
        if (code.Length <= 8 && kind is >= 0 and <= (int)AirCallKind.Trouble && at.IsFinite() && double.IsFinite(begins)) Take(code, new AirCall(id, (AirCallKind)kind, at, begins, over));
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Led(string code, byte[] data)
    {
        if (code.Length <= 8 && TaxiCall.Read(data) is { } way) Take(code, way);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable, TransferChannel = 6)]
    private void Lent(string code, int id, int task, int runway, int turn, double said, double from, double until)
    {
        if (code.Length <= 8 && task is >= 0 and <= (int)RunwayTask.Birds && runway is >= 0 and < 64 && turn >= 0 && double.IsFinite(said) && double.IsFinite(from) && double.IsFinite(until))
            Take(code, new RunwayWork(id, (RunwayTask)task, runway, turn, said, from, until));
    }

    private void Take(string code, RunwayWork w)
    {
        var d = Of(code);
        d.Works.RemoveAll(o => AirTraffic.Clock > o.Until + 900 || o == w);
        d.Works.Add(w);
        d.Version++;
    }

    private void Take(string code, AirCall c)
    {
        var d = Of(code);
        double now = AirTraffic.Clock;
        d.Calls.RemoveAll(o => o.Id == c.Id || now - o.Begins > AirCall.Kept && !o.Open);
        d.Calls.Add(c);
        if (c.Kind == AirCallKind.Crash && c.Open) Stays(code, c);
        d.Version++;
    }

    /// <summary>The wreck burns and lies there until the engines have been: they need two to four minutes.</summary>
    private const double Lies = 270;

    private void Stays(string code, AirCall c)
    {
        if (Place(code, c.At) is not { } at || VehicleManager.Instance is not { } vehicles) return;
        foreach (var n in vehicles.GetChildren())
            if (n is VehicleBody { OnRails: false } v && v.IsInsideTree() && new Vector2(v.GlobalPosition.X - at.X, v.GlobalPosition.Z - at.Z).Length() < 20 && (v.Wrecked || v.Health <= 0)) v.WreckStays = Lies;
    }

    private void Take(string code, TaxiCall way)
    {
        var d = Of(code);
        double now = AirTraffic.Clock;
        d.Ways.RemoveAll(o => o.Craft == way.Craft || now > o.From + o.Takes + 900);
        d.Ways.Add(way);
        d.Version++;
    }
}
