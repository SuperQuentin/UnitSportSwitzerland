using System;
using System.Collections.Generic;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.People;

// Plain C# (linked into the unit tests).

/// <summary>
/// The two sliding doors of the landing behind a jet bridge that has stairs down to the arrivals (#3327): to the gate's lounge and to the
/// stairs. Never both open. Every peer works them out from the flights of the stand, so nothing of it is sent.
/// </summary>
/// <param name="Gate">The gate's stands open: its flight is let on board.</param>
/// <param name="Stairs">The stairs' stands open: passengers get off.</param>
public readonly record struct LandingDoors(bool Gate, bool Stairs)
{
    /// <summary>After the last who gets off is at the bridge's door: over the landing and through the other one. Shorter than boarding waits for them.</summary>
    public const int Over = 45_000;
    /// <summary>After the gate has closed: from its reader through the door.</summary>
    public const int Through = 15_000;

    /// <summary>
    /// Whether a door lets somebody through from the landing. The stairs' always does, whatever the hour: nobody is ever shut in between the two,
    /// whoever lands late or did not board included.
    /// </summary>
    public bool FromLanding(bool stairs) => stairs || Gate;

    /// <summary>
    /// Whether a door lets somebody onto the landing. The stairs' never does, even while it stands open for those who come: from the arrivals no
    /// way leads back to a gate or an aircraft.
    /// </summary>
    public bool ToLanding(bool stairs) => !stairs && Gate;

    /// <param name="ofStand">The stand's flights around now, in any order.</param>
    /// <param name="find">The flight an aircraft came as (<see cref="Flight.Turn"/>).</param>
    public static LandingDoors At(IEnumerable<Flight> ofStand, Func<string, Flight?> find, DateTime now)
    {
        bool on = false;
        foreach (var f in ofStand)
        {
            if ((f.Arrives ? Off(f) : On(f, f.Turn is { } turn ? find(turn) : null)) is not { } s || now < s.From || now >= s.To) continue;
            // who gets off goes first: a turn too short for both keeps the gate shut a little longer
            if (f.Arrives) return new LandingDoors(false, true);
            on = true;
        }
        return new LandingDoors(on, false);
    }

    /// <summary>While its passengers get off, as the terminal's crowd has them at the gate; null for a flight without any.</summary>
    public static (DateTime From, DateTime To)? Off(Flight f)
    {
        if (!f.Arrives || f.Cargo || f.At(FlightEventKind.DoorsOpen) is not { } open) return null;
        return (open, open.AddMilliseconds(CabinTimes.Leave(f.Id, CrowdFlight.PeopleOf(f.Aircraft.Seats))[^1] + Over));
    }

    /// <summary>While its passengers are let on board; null for a flight without any.</summary>
    public static (DateTime From, DateTime To)? On(Flight f, Flight? came)
    {
        if (f.Arrives || f.Cargo || f.At(FlightEventKind.Boarding) is not { } boards || f.At(FlightEventKind.GateClosed) is not { } closed) return null;
        // a turn too short even for that opens it late rather than onto who gets off
        var from = CabinTimes.Called(boards, closed, came, 0);
        if (came != null && Off(came) is { } off && off.To > from) from = off.To;
        return (from, (from > closed ? from : closed).AddMilliseconds(Through));
    }
}
