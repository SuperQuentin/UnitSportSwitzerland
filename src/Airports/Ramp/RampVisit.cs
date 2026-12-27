using System;
using System.Collections.Generic;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// An aircraft's stay on its stand as its ramp plans it (#2818): made of the flights and of when it came to stand, both of which every peer has, so all
/// plan the same turnaround.
/// </summary>
/// <param name="Zero">What the turn's seconds count from: on blocks, a lone departure's off blocks. Seconds of the flights' clock.</param>
public readonly record struct RampVisit(RampStay Stay, double Zero)
{
    /// <summary>On blocks so much later than the flights say, or so much earlier, and the turnaround is planned from when it really stood, s.</summary>
    private const double Late = 20, Early = 120;

    public static double Seconds(DateTime t) => (t - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>The flight that brought an aircraft and the one it leaves as, by the callsign it is known by.</summary>
    public static (Flight? In, Flight? Out) Of(IReadOnlyList<Flight> flights, string callsign, double near)
    {
        Flight? best = null;
        double least = double.PositiveInfinity;
        foreach (var f in flights)
        {
            if (f.Callsign != callsign || f.Cancelled) continue;
            double far = Math.Abs(Seconds(f.Blocks) - near);
            if (far < least) (best, least) = (f, far);
        }
        if (best == null) return default;
        Flight? other = null;
        if (best.Turn is { } id) foreach (var f in flights) if (f.Id == id && !f.Cancelled) other = f;
        return best.Arrives ? (best, other) : (other, best);
    }

    /// <summary>A stay that begins, or began, at <paramref name="on"/>; null while it has not and is not known to (no flight).</summary>
    /// <param name="on">Since when it stands; null: it is still to come.</param>
    public static RampVisit? Of(Flight? arrives, Flight? leaves, AircraftType type, double? on)
    {
        bool cargo = (arrives ?? leaves)?.Cargo ?? false;
        double? off = leaves is { } l ? Seconds(l.Blocks) : null;
        if (arrives == null)
        {
            // it stood there already: all that is known is when it goes
            return off is { } o && on != null ? new RampVisit(RampStay.Of(type, 0, arrives: false, cargo), o) : null;
        }
        double planned = Seconds(arrives.Blocks), zero = on ?? planned;
        double from = zero - planned is > Late or < -Early ? zero : planned;
        // never sooner than the traffic lets it go
        double least = Math.Min(15, arrives.Aircraft.Turnaround * 0.5) * 60;
        double? minutes = off is { } at ? Math.Max(at - from, least) / 60 : null;
        return new RampVisit(RampStay.Of(type, minutes, arrives: true, cargo), zero);
    }
}
