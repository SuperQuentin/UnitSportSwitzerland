using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Airports.People;
using UnitSport.Player;

namespace UnitSport.Airports.Ramp;

/// <summary>One of an airport's buses as a vehicle that is walked into (#3010). A child of its rig: the deck is where the bus is drawn on this peer.</summary>
public partial class ApronBusHost : Node3D, IDeckHost
{
    /// <summary>How every apron bus's key begins; then the airport, the flight and which of its buses.</summary>
    public const string KeyPrefix = DeckHosts.Prefix + "bus_";
    public static string KeyOf(string airport, BusTrip trip) => FormattableString.Invariant($"{KeyPrefix}{airport}_{trip.Visit.Flight}_{trip.Run.Begins:0}");
    public static bool Aboard(string deck) => deck.StartsWith(KeyPrefix, StringComparison.Ordinal);

    public string DeckKey { get; private set; } = "";
    public BusTrip? Trip { get; private set; }
    /// <summary>The time it keeps: later than the airport's where somebody held it up.</summary>
    public double Clock { get; internal set; }
    public Rideable? DeckRide => ApronBusRide.One;
    public Node3D? DeckFrame(int section) => section == 0 && IsInsideTree() ? this : null;
    /// <summary>1: its right side's doors, 2: its left's.</summary>
    public byte DeckDoors { get; internal set; }
    /// <summary>Drawn near by, and solid: the deck takes that body's place for who walks at it.</summary>
    public bool DeckReady => Near && Hull != null && GodotObject.IsInstanceValid(Hull);
    internal bool Near;
    internal AnimatableBody3D? Hull;

    public IEnumerable<CollisionObject3D> DeckHulls { get { if (Hull != null && IsInstanceValid(Hull)) yield return Hull; } }

    internal void Serve(string key, BusTrip trip)
    {
        DeckHosts.Remove(this);
        (DeckKey, Trip) = (key, trip);
        if (IsInsideTree()) DeckHosts.Add(this);
    }

    public override void _EnterTree() { if (DeckKey.Length > 0) DeckHosts.Add(this); }
    public override void _ExitTree() => DeckHosts.Remove(this);
}

/// <summary>
/// An airport's buses with their doors and people (#3010), over the <see cref="ServiceView"/> that drives them. By each bus's own clock: one that is held up
/// opens its doors where it stands, on every peer.
/// </summary>
internal sealed class BusRides
{
    private sealed class One
    {
        public required int No;
        public required RampRig Rig;
        public required ApronBusHost Host;
        public BusTrip? On;
        public string Key = "";
        public float Left, Right;
    }

    private readonly string _airport;
    private readonly ServiceView _view;
    private readonly Dictionary<ServiceRun, BusTrip> _trips = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, FlightBuses> _flights = new(StringComparer.Ordinal);
    private readonly List<One> _buses = [];
    private int _seen;
    /// <summary>The players in the airport's plane, and those at the bus that is looked at in its own.</summary>
    private readonly List<Vector2> _who = [], _in = [];

    private readonly Dictionary<string, BusDoor> _doorOf = new(StringComparer.Ordinal);
    /// <summary>The people between bus and building, bus and aircraft; null on a server.</summary>
    private readonly BusCrowd? _crowd;
    /// <summary>The stairs at a stand's aircraft, asked again after a while.</summary>
    private readonly Func<string, StairsWay?> _stairs;
    private readonly Dictionary<string, (StairsWay? Up, double Asked)> _feet = new(StringComparer.Ordinal);
    /// <summary>The gates with people going through to or from a bus now.</summary>
    private readonly HashSet<string> _through = new(StringComparer.Ordinal);

    /// <summary>Whether a flight's people go through a gate's door now, on this peer.</summary>
    public bool Through(string gate) => _through.Contains(gate);

    public BusRides(string airport, ServiceView view, IReadOnlyList<BusTrip> trips, IReadOnlyList<BusDoor> doors, BusCrowd? crowd, Func<string, StairsWay?> stairs)
    {
        (_crowd, _stairs) = (crowd, stairs);
        foreach (var d in doors) foreach (string s in d.Stands) _doorOf[s] = d;
        (_airport, _view) = (airport, view);
        foreach (var t in trips) _trips[t.Run] = t;
        foreach (var g in System.Linq.Enumerable.GroupBy(trips, t => t.Visit.Flight)) _flights[g.Key] = new FlightBuses(g);
    }

    /// <summary>For the checks: how many are on the stairs of the aircraft now, and what the drawing of all took last, ms.</summary>
    public (int On, double Ms) Climbing => (_crowd?.OnStairs ?? 0, _ms);
    private double _ms;

    /// <summary>A flight's buses; null: none goes for it.</summary>
    public FlightBuses? Of(string flight) => _flights.GetValueOrDefault(flight);
    public ApronBusHost? Bus(int i) => i < _buses.Count ? _buses[i].Host : null;
    /// <summary>Where a flight's bus is on this peer, and its own clock.</summary>
    public (ApronBusHost Host, double Clock)? Find(BusTrip trip)
    {
        foreach (var b in _buses) if (b.On == trip) return (b.Host, _view.Of(b.No).Clock);
        return null;
    }

    /// <summary>Whether a bus for a landed flight's people stands open so near to a place of the plane.</summary>
    public bool WaitsNear(double now, Vector2 at, float within)
    {
        foreach (var t in _trips.Values) if (t.Visit.Arrives && now >= t.In.From && now < t.In.To && t.From.At.DistanceTo(at) < within) return true;
        return false;
    }

    /// <summary>A leaf's way in so many seconds, where doors open without the plan.</summary>
    private const float LeafSeconds = (float)BusTrip.Leaf;

    /// <param name="riders">Whom somebody is aboard of, by the deck's key.</param>
    /// <param name="players">All there are near the airport: the drawn passengers make room for them.</param>
    public void Show(HashSet<string> riders, List<Player.FootPlayer> players, float delta)
    {
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        _who.Clear();
        if (_crowd != null)
            foreach (var f in players)
                if (GodotObject.IsInstanceValid(f) && f.IsInsideTree() && _view.ToLocal(f.GlobalPosition) is var q) _who.Add(new Vector2(q.X, -q.Z));
        for (; _seen < _view.Count; _seen++)
        {
            var host = new ApronBusHost { Name = "Deck" };
            var rig = _view.Of(_seen).Rig;
            rig.AddChild(host);
            _buses.Add(new One { No = _seen, Rig = rig, Host = host });
        }
        var eye = _crowd != null && _view.IsInsideTree() && _view.GetViewport()?.GetCamera3D() is { } camera && _view.ToLocal(camera.GlobalPosition) is var its ? new Vector2(its.X, -its.Z) : new Vector2(1e9f, 0);
        _crowd?.Begin();
        _through.Clear();
        foreach (var b in _buses)
        {
            var (rig, run, t, seen, whole) = _view.Of(b.No);
            bool ridden = b.Key.Length > 0 && riders.Contains(b.Key);
            if (_trips.TryGetValue(run, out var trip) && trip != b.On)
            {
                b.On = trip;
                // (with somebody in it, it keeps its name: they are aboard of that)
                if (!ridden) b.Host.Serve(b.Key = ApronBusHost.KeyOf(_airport, trip), trip);
            }
            if (b.On is not { } on) continue;
            (b.Host.Near, b.Host.Clock) = (seen && whole, t);
            if (_crowd != null && t >= run.Begins && t <= run.Ends) AtStairs(on, t, run.Number * 5, eye);
            if (!b.Host.Near) { if (b.Host.DeckDoors != 0) b.Host.DeckDoors = 0; continue; }
            // in its place with somebody in it still, it lets them out
            bool parked = t < run.Begins || t > run.Ends, let = parked && ridden;
            float Side(int side, float was) => let ? Mathf.MoveToward(was, 1, delta / LeafSeconds) : parked ? Mathf.MoveToward(was, 0, delta / LeafSeconds) : on.Aside(side, t);
            (b.Right, b.Left) = (Side(1, b.Right), Side(-1, b.Left));
            b.Host.DeckDoors = (byte)((b.Right > 0.6f ? 1 : 0) | (b.Left > 0.6f ? 2 : 0));
            if (rig.Cabin is not { } cabin) continue;
            cabin.Doors(b.Right, b.Left);
            cabin.People(parked ? 0 : on.Aboard(t), run.Number * 31 + on.People);
            _in.Clear();
            var back = rig.Transform.AffineInverse();
            foreach (var w in _who)
                if (back * new Vector3(w.X, rig.Position.Y, -w.Y) is var q && MathF.Abs(q.X) < 3 && MathF.Abs(q.Z) < 14) _in.Add(new Vector2(q.X, q.Z));
            cabin.Give(_in);
            if (!parked) Walk(on, t, run.Number * 5);
        }
        _crowd?.End();
        _ms = System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
    }

    /// <summary>The flight's people at the stop it stands at.</summary>
    private void Walk(BusTrip on, double t, int who)
    {
        if (_crowd == null || on.Open(t) is not (not 0 and var side)) return;
        bool first = t < on.With.From;
        if (first == on.Visit.Arrives || !_doorOf.TryGetValue(on.Visit.Stand, out var door)) return;
        var wall = ServiceRoads.Pose(door.At, door.Facing);
        // (round the building's corner nobody is seen walking)
        if (wall.At.DistanceTo((first ? on.From : on.To).At) > 40) return;
        _through.Add(door.Name);
        _crowd.Walk(first ? on.From : on.To, side, wall.Move(0.2f).At, first, on.People, first ? on.In : Leaving(on), t, who, _who);
    }

    /// <summary>When those in it go out at its second stop.</summary>
    private static (double From, double To) Leaving(BusTrip on) => (on.Out.From, on.Out.From + (on.Out.To - on.Out.From) * 0.7);

    /// <summary>So near somebody sees who is on the stairs, m; and the longest a way between bus and seat takes, s.</summary>
    private const float SeenM = 140;
    private const double WayMost = 60;

    /// <summary>Those between a bus's place at the aircraft and the cabin (#3102): also before it stands there and after it has left, for they are on the stairs then.</summary>
    private void AtStairs(BusTrip on, double t, int who, Vector2 eye)
    {
        bool into = on.Visit.Arrives;
        var passing = into ? on.In : Leaving(on);
        if (t < passing.From - (into ? WayMost : 0) || t > passing.To + (into ? 0 : WayMost)) return;
        var stop = into ? on.From : on.To;
        if (stop.At.DistanceTo(eye) > SeenM) return;
        if (!_feet.TryGetValue(on.Visit.Stand, out var had) || Math.Abs(t - had.Asked) > 2) _feet[on.Visit.Stand] = had = (_stairs(on.Visit.Stand), t);
        if (had.Up is not { } up) return;
        _crowd!.Walk(stop, into ? on.First : on.Second, new Vector2(up.Foot.X, -up.Foot.Z), into, on.People, passing, t, who, _who, up);
    }
}
