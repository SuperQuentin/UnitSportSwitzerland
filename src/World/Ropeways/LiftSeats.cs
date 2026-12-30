using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// Who sits where on the lifts (#3383), kept by the server: two riders are never given one seat. A seat is held until its
/// chair has been up, or its rider gives it back. Pure.
/// </summary>
public sealed class LiftSeats
{
    private readonly record struct Held(int Line, int Carrier, int Place, double Until);

    private readonly Dictionary<string, Held> _held = new();
    private readonly List<string> _over = new();

    public int Count => _held.Count;

    /// <summary>
    /// Gives <paramref name="rider"/> the free place of a carrier nearest to the one it stands at, or -1 when the carrier is
    /// full. A rider holds one place at a time: asking again for the same carrier keeps it, for another gives the first back.
    /// </summary>
    /// <param name="now">The lift's own time.</param>
    /// <param name="until">The lift's time by which the ride is over.</param>
    /// <param name="crowd">The places the lift's own people have on it, a bit each (<see cref="LiftPeopleCrowd.TakenOn"/>): never given.</param>
    public int Claim(string rider, int line, int carrier, int wanted, int places, double now, double until, int crowd = 0)
    {
        if (_held.TryGetValue(rider, out var mine) && mine.Line == line && mine.Carrier == carrier && mine.Until > now) return mine.Place;
        _held.Remove(rider);
        int taken = crowd;
        _over.Clear();
        foreach (var (who, h) in _held)
        {
            if (h.Line != line) continue;
            if (h.Until <= now) _over.Add(who);
            else if (h.Carrier == carrier) taken |= 1 << h.Place;
        }
        foreach (string who in _over) _held.Remove(who);
        int place = LiftBoarding.NearestFree(wanted, places, taken);
        if (place >= 0) _held[rider] = new Held(line, carrier, place, until);
        return place;
    }

    public void Leave(string rider) => _held.Remove(rider);
}
