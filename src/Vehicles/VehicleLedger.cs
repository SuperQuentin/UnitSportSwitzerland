using UnitSport.Player;

namespace UnitSport.Vehicles;

/// <summary>
/// The server's book of the vehicles each peer took out of the world and has not put back yet (#2677), by kind:
/// what a peer may park, or hand to a passenger, without the admin gate (<see cref="VehicleManager.MayPark"/>).
/// Pure, so tier 0 checks it.
/// </summary>
public sealed class VehicleLedger
{
    private readonly Dictionary<long, List<RideKind>> _held = new();

    /// <summary>
    /// The vehicles a state is: a truck with a trailer is two, each claimed and parked by itself. A train's code
    /// is its consist (#2135), and a boat on its trailer is a state of its own (#463).
    /// </summary>
    public static IEnumerable<RideKind> Pieces(RideKind kind, int train)
    {
        yield return kind;
        if (kind is not (RideKind.Trailer or RideKind.Train) && train != 0) yield return RideKind.Trailer;
    }

    /// <summary>The peer has this vehicle now: claimed, or handed to it.</summary>
    public void Add(long peer, RideKind kind, int train)
    {
        if (!_held.TryGetValue(peer, out var held)) _held[peer] = held = new();
        held.AddRange(Pieces(kind, train));
    }

    /// <summary>
    /// The peer gives this vehicle up. True when it held every piece of it. The pieces it did hold are struck off
    /// either way: a claimed truck wrecked with a conjured trailer leaves no truck behind to park again.
    /// </summary>
    public bool Remove(long peer, RideKind kind, int train)
    {
        bool all = true;
        var held = _held.GetValueOrDefault(peer);
        foreach (var piece in Pieces(kind, train)) all &= held?.Remove(piece) == true;
        if (held is { Count: 0 }) _held.Remove(peer);
        return all;
    }

    /// <summary>Whether the peer holds every piece of this vehicle.</summary>
    public bool Holds(long peer, RideKind kind, int train) =>
        _held.TryGetValue(peer, out var held) && Pieces(kind, train).All(held.Contains);

    /// <summary>What the peer holds, for the log.</summary>
    public string Describe(long peer) => _held.TryGetValue(peer, out var held) ? string.Join(", ", held) : "nothing";

    /// <summary>The peer left the game.</summary>
    public void Forget(long peer) => _held.Remove(peer);
}
