using UnitSport.Player;

namespace UnitSport.Vehicles;

/// <summary>
/// The server's book of the vehicles each peer took out of the world and has not put back yet (#2677), by kind:
/// what a peer may park, or hand to a passenger, without the admin gate (<see cref="VehicleManager.MayPark"/>). And by the name it had
/// in the world: only the driver's own game knows that otherwise, and a rented car is known by it (#3226).
/// Pure, so tier 0 checks it.
/// </summary>
public sealed class VehicleLedger
{
    private readonly Dictionary<long, List<(RideKind Kind, string Name)>> _held = new();

    /// <summary>
    /// The vehicles a state is: a truck with a trailer is two, each claimed and parked by itself. A train's code
    /// is its consist (#2135), and a boat on its trailer is a state of its own (#463).
    /// </summary>
    public static IEnumerable<RideKind> Pieces(RideKind kind, int train)
    {
        yield return kind;
        if (kind is not (RideKind.Trailer or RideKind.Train) && train != 0) yield return RideKind.Trailer;
    }

    /// <summary>The peer has this vehicle now: claimed, or handed to it. The name is the vehicle's, not its trailer's.</summary>
    public void Add(long peer, RideKind kind, int train, string name = "")
    {
        if (!_held.TryGetValue(peer, out var held)) _held[peer] = held = new();
        held.AddRange(Pieces(kind, train).Select((piece, i) => (piece, i == 0 ? name : "")));
    }

    /// <summary>
    /// The peer gives this vehicle up. True when it held every piece of it. The pieces it did hold are struck off
    /// either way: a claimed truck wrecked with a conjured trailer leaves no truck behind to park again.
    /// </summary>
    public bool Remove(long peer, RideKind kind, int train)
    {
        bool all = true;
        var held = _held.GetValueOrDefault(peer);
        foreach (var piece in Pieces(kind, train))
        {
            int at = held?.FindLastIndex(h => h.Kind == piece) ?? -1;
            if (at < 0) all = false; else held!.RemoveAt(at);
        }
        if (held is { Count: 0 }) _held.Remove(peer);
        return all;
    }

    /// <summary>Whether the peer holds every piece of this vehicle.</summary>
    public bool Holds(long peer, RideKind kind, int train) =>
        _held.TryGetValue(peer, out var held) && Pieces(kind, train).All(piece => held.Exists(h => h.Kind == piece));

    /// <summary>The name in the world of the vehicle of this kind the peer drives; empty when it has none, or came without one.</summary>
    public string NameOf(long peer, RideKind kind) => _held.TryGetValue(peer, out var held) ? held.FindLast(h => h.Kind == kind).Name ?? "" : "";

    /// <summary>Whether the peer has the vehicle of this name out of the world.</summary>
    public bool Drives(long peer, string name) => name.Length > 0 && _held.TryGetValue(peer, out var held) && held.Exists(h => h.Name == name);

    /// <summary>What the peer holds, for the log.</summary>
    public string Describe(long peer) => _held.TryGetValue(peer, out var held) ? string.Join(", ", held.Select(h => h.Kind)) : "nothing";

    /// <summary>The peer left the game.</summary>
    public void Forget(long peer) => _held.Remove(peer);
}
