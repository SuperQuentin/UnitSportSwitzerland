using System;
using System.Collections.Generic;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Fleet;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>An aircraft as a peer has it: what the jet bridge at its door was told last (#424), null while it has none.</summary>
public interface ICarded
{
    BridgeOrder? Bridge { get; set; }
}

/// <summary>
/// The cards of an airport's aircraft. The deciding peer says one when the aircraft is new, and again when its bridge is told something
/// while it stands there; every peer takes them in through <see cref="Take"/>, the deciding one as well: its own bridges, its bots and an
/// offline game go by what it has there, not by the controller.
/// </summary>
public sealed class CraftCards
{
    private readonly Dictionary<ushort, BridgeOrder?> _told = [];

    /// <summary>The aircraft's card into <paramref name="cards"/>, unless it was said as it is now. An earlier one of the same step goes.</summary>
    public AircraftCard? Say(TrafficAircraft a, List<AircraftCard> cards)
    {
        ushort n = (ushort)a.Number;
        if (_told.TryGetValue(n, out var told) && told == a.Bridge) return null;
        _told[n] = a.Bridge;
        for (int i = cards.Count - 1; i >= 0; i--) if (cards[i].Number == n) cards.RemoveAt(i);
        var card = new AircraftCard(n, a.Kind.Code, a.Flight is { } its ? AirlineSchemes.CodeOf(its) : "", a.Flight?.Callsign ?? "", a.Bridge, a.Body);
        cards.Add(card);
        return card;
    }

    public void Forget(ushort number) => _told.Remove(number);
    public void Clear() => _told.Clear();

    /// <summary>
    /// A step's cards on a peer: the ones <paramref name="made"/> ready beforehand take their places, one it does not have yet is made
    /// <paramref name="of"/> its card, and each has the order its card says, also one that has stood there for long.
    /// </summary>
    public static void Take<T>(Dictionary<ushort, T> crafts, IEnumerable<AircraftCard> cards, Func<AircraftCard, T> of, Dictionary<ushort, T>? made = null) where T : class, ICarded
    {
        if (made != null) foreach (var (n, c) in made) crafts[n] = c;
        foreach (var card in cards)
        {
            if (!crafts.TryGetValue(card.Number, out var c)) crafts[card.Number] = c = of(card);
            c.Bridge = card.Bridge;
        }
    }
}
