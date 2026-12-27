using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Passenger;

namespace UnitSport.Airports.People;

// Plain C# (linked into the unit tests).

/// <summary>An aircraft as every peer has it: its card and its track.</summary>
/// <param name="Type">ICAO designator.</param>
/// <param name="Moves">It flies, or its engines run: nobody gets in or out.</param>
/// <param name="Open">A door one boards by is open.</param>
/// <param name="Opened">When its doors opened after it came, by its bridge's order or as this peer saw it; null while they have not, or nobody knows.</param>
/// <param name="Came">The flight it was seen to come as, callsign and type; null when this peer has not seen it move.</param>
public readonly record struct CabinCraft(string Callsign, string Type, bool Moves, bool Open, DateTime? Opened = null, (string Callsign, string Type)? Came = null);

/// <summary>
/// Who is in the cabin at a moment (#3049): on the way everybody; at the stand those who have not got off yet, then nobody, then those who
/// have boarded. A function of the flights, the clock and what every peer knows of the aircraft.
/// </summary>
public static class CabinStay
{
    /// <summary>An arrival whose doors nobody saw open has been left by then, minutes after its book says they do.</summary>
    private const double Left = 15;
    /// <summary>The crew is there so long before boarding, minutes.</summary>
    private const double CrewBefore = 15;

    /// <summary>The flight a card's callsign is, the nearest in time (one that came may leave the next morning).</summary>
    public static Flight? Of(FlightPlanBook? book, string callsign, DateTime now) => callsign.Length == 0 ? null
        : book?.Between(now.AddHours(-12), now.AddHours(24)).Where(f => f.Callsign == callsign).MinBy(f => Math.Abs((f.Blocks - now).TotalMinutes));

    /// <summary>The passengers of a flight, by the book where it has it, else by the aircraft's card.</summary>
    public static CabinList List(Flight? its, string callsign, string type, SeatPlan plan) =>
        CabinList.Of(callsign, (its?.Aircraft ?? AircraftKind.Of(type)).Seats, plan);

    /// <param name="into">Emptied, then those who sit.</param>
    /// <returns>Whether the crew is aboard.</returns>
    public static bool Who(in CabinCraft c, FlightPlanBook? book, DateTime now, SeatPlan plan, List<CabinPassenger> into)
    {
        into.Clear();
        var its = Of(book, c.Callsign, now);
        if (c.Moves)
        {
            if (c.Callsign.Length == 0 || its is { Cargo: true }) return false;
            into.AddRange(List(its, c.Callsign, c.Type, plan).All);
            return true;
        }
        // (on its stand it has the name of the flight it leaves as, if there is one)
        var arrival = its is { Arrives: true } ? its : its?.Turn is { } t ? book!.Find(t, now) : null;
        var leaves = its is { Arrives: false } ? its : its?.Turn is { } u ? book!.Find(u, now) : null;
        if (arrival is { Arrives: false }) arrival = null;
        if (leaves is { Arrives: true }) leaves = null;
        GetOff(c, arrival, now, plan, into);
        if (into.Count > 0) return true;
        if (leaves is not { Cargo: false, Cancelled: false } || leaves.At(FlightEventKind.Boarding) is not { } boards || leaves.At(FlightEventKind.GateClosed) is not { } closed) return c.Open;
        double since = (now - boards).TotalMilliseconds;
        if (since < 0) return c.Open || since > -CrewBefore * 60_000;
        var all = List(leaves, leaves.Callsign, c.Type, plan).All;
        int[] seated = CabinTimes.Seated(leaves.Id, all.Length, (int)(closed - boards).TotalMilliseconds);
        for (int i = 0; i < all.Length; i++) if (seated[i] <= since) into.Add(all[i]);
        return true;
    }

    private static void GetOff(in CabinCraft c, Flight? arrival, DateTime now, SeatPlan plan, List<CabinPassenger> into)
    {
        var book = arrival?.At(FlightEventKind.DoorsOpen);
        if (c.Came is null && book is null) return;
        // (nobody saw them open: they still will, or somebody came long after)
        bool wait = c.Opened == null && !c.Open;
        if (wait && book is { } due && now > due.AddMinutes(Left)) return;
        // who it was seen to come with gets off, whatever the book calls that flight
        var (callsign, type) = c.Came ?? (arrival!.Callsign, arrival.Aircraft.Code);
        var list = List(arrival?.Callsign == callsign ? arrival : null, callsign, type, plan);
        if (wait) { into.AddRange(list.All); return; }
        // at the gate's door when the hall has them there, so up from the seat a while before, but not before the door is open
        double booked = (now - (book ?? (c.Opened ?? now).AddMilliseconds(CabinTimes.Walk))).TotalMilliseconds, open = c.Opened is { } at ? (now - at).TotalMilliseconds : double.MaxValue;
        int[] leave = CabinTimes.Leave(arrival?.Id ?? callsign, list.All.Length);
        for (int i = 0; i < list.All.Length; i++)
            if (booked < leave[list.Out[i]] - CabinTimes.Walk || open < 500 * (list.Out[i] + 1)) into.Add(list.All[i]);
    }
}
