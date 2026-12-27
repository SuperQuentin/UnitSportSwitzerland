using System;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What a passenger hears of the buses (#3010), a thing at a time.</summary>
public enum BusNews : byte
{
    None,
    /// <summary>The next one is on its way to the gate; stands there; the last has left.</summary>
    Comes, Stands, Gone,
    /// <summary>In their own bus, in another flight's, and out of it at the aircraft.</summary>
    Rides, Wrong, There,
    /// <summary>After a landing: a bus waits for them, they are in it, it has arrived.</summary>
    HomeWaits, HomeRides, HomeThere,
}

/// <summary>The words about the apron buses: told, never enforced. Who misses the last one walks.</summary>
public static class BusWords
{
    /// <param name="its">The buses of the flight they are to leave with; null: it has none, or they are not planned yet.</param>
    /// <param name="inside">The bus they are in, and the time that bus keeps.</param>
    /// <param name="near">They are at the aircraft already.</param>
    public static BusNews Leaving(FlightBuses? its, double now, (BusTrip Trip, double Clock)? inside, bool near)
    {
        if (inside is var (trip, clock)) return its?.Trips.Contains(trip) != true ? BusNews.Wrong : clock >= trip.Out.From ? BusNews.There : BusNews.Rides;
        if (near || its == null) return BusNews.None;
        return its.Now(now).Word switch { BusWord.Comes => BusNews.Comes, BusWord.Stands => BusNews.Stands, BusWord.Gone => BusNews.Gone, _ => BusNews.None };
    }

    /// <param name="waits">A bus for a landed flight's people stands near them.</param>
    public static BusNews Landed((BusTrip Trip, double Clock)? inside, bool waits) =>
        inside is var (trip, clock) ? !trip.Visit.Arrives ? BusNews.Wrong : clock >= trip.Out.From ? BusNews.HomeThere : BusNews.HomeRides : waits ? BusNews.HomeWaits : BusNews.None;

    /// <param name="wait">Until the next one opens its doors, seconds.</param>
    /// <param name="far">To the aircraft as the crow flies, metres; 0: not known.</param>
    public static string Say(BusNews news, string gate, string stand, string seat, double wait = 0, float far = 0)
    {
        string yours = seat.Length > 0 ? $" Your seat is {seat}." : "", at = gate.Length > 0 ? $"gate {gate}" : "the gate";
        return news switch
        {
            BusNews.Comes => wait < 50 ? $"The bus to your aircraft is about to stop outside {at}." : $"The next bus to your aircraft stops outside {at} in {Math.Max(1, (int)Math.Round(wait / 60))} min.",
            BusNews.Stands => $"Your bus stands outside {at} with its doors open: walk in.{yours}",
            BusNews.Gone => $"The last bus has left. You may still walk: out by {at} to stand {stand}{(far > 0 ? $", {Math.Round(far / 10) * 10:0} m from here" : "")}.",
            BusNews.Rides => $"This bus goes to your aircraft on stand {stand}.{yours}",
            BusNews.Wrong => "This bus goes to another aircraft. Get out before its doors shut.",
            BusNews.There => $"Get out here and go up the stairs.{yours}",
            BusNews.HomeWaits => "The bus to the terminal waits by the aircraft with its doors open.",
            BusNews.HomeRides => "This bus goes to the terminal.",
            BusNews.HomeThere => "Get out here and go in by the door.",
            _ => "",
        };
    }
}
