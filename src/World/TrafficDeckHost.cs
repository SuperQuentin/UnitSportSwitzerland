using System.Collections.Generic;
using Godot;
using UnitSport.Avatar.Transit;
using UnitSport.Player;

namespace UnitSport.World;

/// <summary>
/// A server traffic bus as a deck host on a client (#2105 B1b, <c>docs/plans/transit-boarding.md</c>): walked as the catalog
/// bus it is built from (<see cref="TransitBuses.Walked"/>: its decks, seats and door buttons), each section's deck frame a node
/// in that section of the drawn model (<see cref="TransitBuses.DeckOffset"/>), so the deck goes where <see cref="TrafficView"/>
/// draws the bus, dead reckoned at the simulation clock's now. A child of its head unit; its key is <c>t:</c> + the traffic id,
/// as the server registers it with <see cref="TransitService"/>.
/// </summary>
public partial class TrafficDeckHost : Node3D, IDeckHost
{
    private static readonly Dictionary<TransitVehicleKind, Rideable?> _rides = new();

    /// <summary>The walked bus of a kind, shared (only its seats, decks and box are read).</summary>
    public static Rideable? RideOf(TransitVehicleKind kind)
    {
        if (_rides.TryGetValue(kind, out var known)) return known;
        return _rides[kind] = Rideable.Create(TransitBuses.Walked(kind).Kind);
    }

    public static string KeyOf(uint id) => DeckHosts.Prefix + id;

    private readonly Node3D[] _frames;
    private readonly Node3D[] _units;
    private readonly System.Func<bool> _doors;

    public string DeckKey { get; }
    public Rideable? DeckRide { get; }

    public TrafficDeckHost(uint id, TransitVehicleKind kind, TransitVehicle model, Node3D[] units, System.Func<bool> doors)
    {
        DeckKey = KeyOf(id);
        Name = "DeckHost";
        DeckRide = RideOf(kind);
        _units = units;
        _doors = doors;
        _frames = new Node3D[model.Sections.Length];
        for (int k = 0; k < _frames.Length; k++)
        {
            _frames[k] = new Node3D { Name = "DeckFrame", Position = TransitBuses.DeckOffset(kind, k) };
            model.Sections[k].AddChild(_frames[k]);
        }
    }

    public override void _EnterTree() => DeckHosts.Add(this);
    public override void _ExitTree() => DeckHosts.Remove(this);

    public Node3D? DeckFrame(int section) =>
        section >= 0 && section < _frames.Length && IsInstanceValid(_frames[section]) && _frames[section].IsInsideTree() ? _frames[section] : null;

    // every door together, as the bus's doors open (a deck's door index is a bit)
    public byte DeckDoors => _doors() ? (byte)0xFF : (byte)0;

    public bool DeckReady => _units.Length > 0 && IsInstanceValid(_units[0]) && _units[0].Visible;

    public IEnumerable<CollisionObject3D> DeckHulls
    {
        get
        {
            foreach (var u in _units)
                if (u is CollisionObject3D c && IsInstanceValid(c)) yield return c;
        }
    }
}
