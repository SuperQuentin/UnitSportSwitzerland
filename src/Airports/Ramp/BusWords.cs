using System;
using System.Collections.Generic;
using System.Linq;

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
    /// <summary>A bus this near a door stands before it, metres.</summary>
    public const float Outside = 20;

    /// <summary>Where a bus stops: how far that is from its flight's door, and the door it is nearest to, "" when none is near.</summary>
    public static (float Off, string By) StopOf(BusTrip trip, IEnumerable<BusDoor> doors)
    {
        var bus = trip.Visit.Arrives ? trip.To : trip.From;
        var size = RampKit.Of(RampVehicle.Bus);
        var at = bus.Move((size.Front - size.Rear) / 2).At;
        float Far(BusDoor d) => ServiceRoads.Pose(d.At, 0).At.DistanceTo(at);
        var (own, near) = (doors.FirstOrDefault(d => d.Stands.Contains(trip.Visit.Stand)), doors.MinBy(Far));
        return (own == null ? 0 : Far(own), near != null && Far(near) < Outside ? near.Name : "");
    }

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
    /// <param name="off">From the gate's door to where the bus stops, metres: the walls round some doors leave no room for one.</param>
    /// <param name="by">The door it stops at then, "" at none.</param>
    public static string Say(BusNews news, string gate, string stand, string seat, double wait = 0, float far = 0, float off = 0, string by = "")
    {
        string yours = seat.Length > 0 ? $" Your seat is {seat}." : "", at = gate.Length > 0 ? $"gate {gate}" : "the gate";
        string stop = off < Outside ? $"outside {at}" : $"{(by.Length > 0 && by != gate ? $"outside gate {by}, " : "")}{Math.Round(off / 5) * 5:0} m from {at}{(news == BusNews.Stands ? "," : "")}";
        return news switch
        {
            BusNews.Comes => wait < 50 ? $"The bus to your aircraft is about to stop {stop}." : $"The next bus to your aircraft stops {stop} in {Math.Max(1, (int)Math.Round(wait / 60))} min.",
            BusNews.Stands => $"Your bus stands {stop} with its doors open: walk in.{yours}",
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
