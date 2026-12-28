using System;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>What a board says of a flight. In the order it happens.</summary>
public enum FlightStatus : byte
{
    Scheduled, CheckIn, GoToGate, Boarding, FinalCall, GateClosed, Departed, Airborne,
    /// <summary>An arrival that is known to be late or early.</summary>
    Expected,
    Landed, Arrived, Baggage, Cancelled,
}

/// <summary>What happens to a flight, for boards, announcements, crowds and ground crews.</summary>
public enum FlightEventKind : byte
{
    CheckInOpens, GateShown, CheckInCloses, Boarding, FinalCall, GateClosed, OffBlocks, TakeOff,
    Landing, OnBlocks, DoorsOpen, FirstBag, LastBag,
}

public readonly record struct FlightEvent(FlightEventKind Kind, DateTime At, Flight Flight);

/// <summary>
/// One flight at one airport. Every instant is on the flights' timeline (<see cref="FlightPlanBook"/>): UTC under the real
/// clock. It never changes: what is known of it by a moment is asked with that moment.
/// </summary>
public sealed record Flight
{
    /// <summary>The same on every peer: airport, day (or slot), way, callsign, time.</summary>
    public required string Id { get; init; }
    public required FlightDirection Direction { get; init; }
    /// <summary>What air traffic control says.</summary>
    public required string Callsign { get; init; }
    /// <summary>The airline that sells it: its name on the board, its colours on the aircraft.</summary>
    public required AirlineInfo Airline { get; init; }
    /// <summary>"LX 1013".</summary>
    public required string Number { get; init; }
    /// <summary>The number is made up from the callsign (<see cref="FlightRules.Number"/>).</summary>
    public required bool NumberInferred { get; init; }
    /// <summary>Where it comes from or goes to.</summary>
    public required AirportInfo Other { get; init; }
    public required AircraftKind Aircraft { get; init; }
    public required bool Cargo { get; init; }
    public required BorderSide Border { get; init; }
    public required FlightSource Source { get; init; }

    /// <summary>On or off blocks by the timetable.</summary>
    public required DateTime Scheduled { get; init; }
    /// <summary>The timetable's time on the airport's wall: what a board prints. Under the game's clock only this follows the sky.</summary>
    public required TimeOnly LocalScheduled { get; init; }
    /// <summary>On or off blocks as it happens: what an aircraft in the game follows.</summary>
    public required DateTime Blocks { get; init; }
    /// <summary>Taxi time to or from the runway, minutes.</summary>
    public required int Taxi { get; init; }
    public required bool Cancelled { get; init; }

    /// <summary>Null: no free stand fits, it waits.</summary>
    public string? Stand { get; init; }
    /// <summary>As its door says, for people to read: two gates of an airport may have one name.</summary>
    public string? Gate { get; init; }
    public int FirstDesk { get; init; }
    public int Desks { get; init; }
    /// <summary>The reclaim belt, from 1; 0: none.</summary>
    public int Belt { get; init; }
    /// <summary>The same aircraft's other flight here: a departure's inbound, an arrival's next departure.</summary>
    public string? Turn { get; init; }

    public bool Arrives => Direction == FlightDirection.Arrival;
    /// <summary>Minutes late as it happens; negative is early.</summary>
    public int Delay => (int)Math.Round((Blocks - Scheduled).TotalMinutes);
    /// <summary>Touchdown or lift-off.</summary>
    public DateTime Runway => Blocks.AddMinutes(Arrives ? -Taxi : Taxi);

    /// <summary>When the airport learns the delay: at once from live data, else some time before, as if from the aircraft's progress.</summary>
    public DateTime KnownFrom => Source == FlightSource.Live ? DateTime.MinValue
        : (Scheduled < Blocks ? Scheduled : Blocks).AddMinutes(-(25 + FlightRules.Hash(Callsign) % 65));

    /// <summary>
    /// The time on the board at <paramref name="now"/>: the timetable's until a change of <see cref="Shown"/> minutes or more is
    /// known, the true one once it has happened.
    /// </summary>
    public DateTime EstimatedAt(DateTime now) =>
        now >= Blocks || now >= KnownFrom && Math.Abs(Delay) >= Shown ? Blocks : Scheduled;

    /// <summary>A smaller change is not announced, minutes.</summary>
    public const int Shown = 5;

    /// <summary>When something happens to it; null when it does not (an arrival has no boarding, a cancelled flight nothing).</summary>
    public DateTime? At(FlightEventKind kind)
    {
        if (Cancelled) return null;
        bool people = !Cargo;
        double m;
        if (Arrives)
        {
            if (kind == FlightEventKind.Landing) return Runway;
            if (kind == FlightEventKind.OnBlocks) return Blocks;
            if (!people) return null;
            m = kind switch
            {
                FlightEventKind.DoorsOpen => 3,
                FlightEventKind.FirstBag => FirstBagAfter,
                FlightEventKind.LastBag => FirstBagAfter + 4 + Aircraft.Seats / 14.0,
                _ => double.NaN,
            };
            return double.IsNaN(m) ? null : Blocks.AddMinutes(m);
        }
        if (kind == FlightEventKind.TakeOff) return Runway;
        if (kind == FlightEventKind.OffBlocks) return Blocks;
        if (!people) return null;
        switch (kind)
        {
            // the desks keep to the timetable, the gate to the aircraft
            case FlightEventKind.CheckInOpens: return Scheduled.AddMinutes(Aircraft.Size > StandSize.D ? -210 : Border == BorderSide.Controlled ? -180 : -120);
            case FlightEventKind.CheckInCloses: return Scheduled.AddMinutes(Border == BorderSide.Controlled ? -60 : -40);
            case FlightEventKind.GateShown: return Scheduled.AddMinutes(-75);
            case FlightEventKind.Boarding: return Blocks.AddMinutes(-(20 + Math.Min(35, Aircraft.Seats / 10)));
            case FlightEventKind.FinalCall: return Blocks.AddMinutes(-15);
            case FlightEventKind.GateClosed: return Blocks.AddMinutes(-8);
            default: return null;
        }
    }

    private double FirstBagAfter => (Aircraft.Size > StandSize.D ? 16 : Aircraft.Seats < 90 ? 7 : 11) + FlightRules.Hash(Callsign) % 5;

    public FlightStatus StatusAt(DateTime now)
    {
        if (Cancelled) return FlightStatus.Cancelled;
        // nobody is called to a gate that is not given out: such a flight waits for its stand
        bool Past(FlightEventKind k) => (Gate != null || Arrives || k is not (FlightEventKind.GateShown or FlightEventKind.Boarding or FlightEventKind.FinalCall or FlightEventKind.GateClosed))
            && At(k) is { } t && now >= t;
        if (Arrives)
            return Past(FlightEventKind.FirstBag) ? FlightStatus.Baggage : Past(FlightEventKind.OnBlocks) ? FlightStatus.Arrived
                : Past(FlightEventKind.Landing) ? FlightStatus.Landed : EstimatedAt(now) != Scheduled ? FlightStatus.Expected : FlightStatus.Scheduled;
        return Past(FlightEventKind.TakeOff) ? FlightStatus.Airborne : Past(FlightEventKind.OffBlocks) ? FlightStatus.Departed
            : Past(FlightEventKind.GateClosed) ? FlightStatus.GateClosed : Past(FlightEventKind.FinalCall) ? FlightStatus.FinalCall
            : Past(FlightEventKind.Boarding) ? FlightStatus.Boarding : Past(FlightEventKind.GateShown) ? FlightStatus.GoToGate
            : Past(FlightEventKind.CheckInOpens) && !Past(FlightEventKind.CheckInCloses) ? FlightStatus.CheckIn : FlightStatus.Scheduled;
    }
}
