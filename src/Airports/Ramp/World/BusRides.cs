using System;
using System.Collections.Generic;
using Godot;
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

    public BusRides(string airport, ServiceView view, IReadOnlyList<BusTrip> trips)
    {
        (_airport, _view) = (airport, view);
        foreach (var t in trips) _trips[t.Run] = t;
        foreach (var g in System.Linq.Enumerable.GroupBy(trips, t => t.Visit.Flight)) _flights[g.Key] = new FlightBuses(g);
    }

    /// <summary>A flight's buses; null: none goes for it.</summary>
    public FlightBuses? Of(string flight) => _flights.GetValueOrDefault(flight);
    public ApronBusHost? Bus(int i) => i < _buses.Count ? _buses[i].Host : null;
    /// <summary>Where a flight's bus is on this peer, and its own clock.</summary>
    public (ApronBusHost Host, double Clock)? Find(BusTrip trip)
    {
        foreach (var b in _buses) if (b.On == trip) return (b.Host, _view.Of(b.No).Clock);
        return null;
    }

    /// <summary>A leaf's way in so many seconds, where doors open without the plan.</summary>
    private const float LeafSeconds = (float)BusTrip.Leaf;

    /// <param name="riders">Whom somebody is aboard of, by the deck's key.</param>
    public void Show(HashSet<string> riders, float delta)
    {
        for (; _seen < _view.Count; _seen++)
        {
            var host = new ApronBusHost { Name = "Deck" };
            var rig = _view.Of(_seen).Rig;
            rig.AddChild(host);
            _buses.Add(new One { No = _seen, Rig = rig, Host = host });
        }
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
            b.Host.Near = seen && whole;
            if (!b.Host.Near) { if (b.Host.DeckDoors != 0) b.Host.DeckDoors = 0; continue; }
            // in its place with somebody in it still, it lets them out
            bool parked = t < run.Begins || t > run.Ends, let = parked && ridden;
            float Side(int side, float was) => let ? Mathf.MoveToward(was, 1, delta / LeafSeconds) : parked ? Mathf.MoveToward(was, 0, delta / LeafSeconds) : on.Aside(side, t);
            (b.Right, b.Left) = (Side(1, b.Right), Side(-1, b.Left));
            b.Host.DeckDoors = (byte)((b.Right > 0.6f ? 1 : 0) | (b.Left > 0.6f ? 2 : 0));
            if (rig.Cabin is not { } cabin) continue;
            cabin.Doors(b.Right, b.Left);
            cabin.People(parked ? 0 : on.Aboard(t), run.Number * 31 + on.People);
        }
    }
}
