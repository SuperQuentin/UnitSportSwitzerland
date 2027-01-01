using Godot;

namespace UnitSport.Player;

/// <summary>
/// A walkable vehicle that is neither a player's ride nor a parked <c>VehicleBody</c> (#2105 B1b): the server's timetabled
/// buses as a client draws them (<c>World.TrafficView</c>), boarded by the contract of <c>World.TransitService</c>. The deck
/// walk (<see cref="PlayerDecks"/>) builds, carries and draws riders on it as on the other two kinds of host; it is found by
/// its key (<see cref="DeckKey"/>, what a rider's <c>DeckOn</c> says) in <see cref="DeckHosts"/>.
/// </summary>
public interface IDeckHost
{
    /// <summary>What a rider's <c>DeckOn</c> says aboard it: <c>t:</c> + the server traffic's id.</summary>
    string DeckKey { get; }
    /// <summary>What it is (its seats, decks, buttons); null while it cannot be walked.</summary>
    Rideable? DeckRide { get; }
    /// <summary>The node whose transform is section <paramref name="section"/>'s deck frame as drawn now, or null.</summary>
    Node3D? DeckFrame(int section);
    /// <summary>Its doors as bits (a deck's door parts switch on them).</summary>
    byte DeckDoors { get; }
    /// <summary>Drawn where it is (a first motion came): its decks are built only then.</summary>
    bool DeckReady { get; }
    /// <summary>
    /// How it moves now, m/s in the world's axes, where it knows exactly (a lift's cabin, by the clock); null: measured from
    /// where it is drawn. Measured, a slow frame of something placed by the server's clock reads as a jolt that shoves whoever stands in it.
    /// </summary>
    Vector3? DeckVelocity => null;
    /// <summary>Its solid hull, which its deck replaces for a walker at it.</summary>
    System.Collections.Generic.IEnumerable<CollisionObject3D> DeckHulls { get; }
}

/// <summary>The deck hosts drawn on this peer, by key (<see cref="IDeckHost.DeckKey"/>).</summary>
public static class DeckHosts
{
    private static readonly System.Collections.Generic.Dictionary<string, Node3D> _hosts = new();

    /// <summary>The key prefix of a deck host here (a server traffic vehicle).</summary>
    public const string Prefix = "t:";

    public static void Add(Node3D host)
    {
        if (host is IDeckHost h) _hosts[h.DeckKey] = host;
    }

    public static void Remove(Node3D host)
    {
        if (host is IDeckHost h && _hosts.TryGetValue(h.DeckKey, out var known) && known == host) _hosts.Remove(h.DeckKey);
    }

    public static Node3D? Of(string key) =>
        _hosts.TryGetValue(key, out var host) && GodotObject.IsInstanceValid(host) && host.IsInsideTree() ? host : null;

    public static System.Collections.Generic.IEnumerable<Node3D> All
    {
        get
        {
            foreach (var host in _hosts.Values)
                if (GodotObject.IsInstanceValid(host) && host.IsInsideTree()) yield return host;
        }
    }
}
