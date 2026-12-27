using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.People;

/// <summary>One flight as the crowd needs it: its gate in this terminal and its times, milliseconds from the day's start (<see cref="CrowdPlan.When"/>).</summary>
public sealed record CrowdFlight(string Id, bool Arrives, int Gate, int Seats, bool Border)
{
    /// <summary>What a crowd shows of a flight's passengers: two in five, few enough to draw and enough to fill a gate.</summary>
    public const int SharePercent = 40, Fewest = 4, Most = 90;

    public int People => Math.Clamp(Seats * 85 / 100 * SharePercent / 100, Fewest, Most);

    // departures
    /// <summary>The earlier of the timetable and the truth: what passengers come for.</summary>
    public int Meant { get; init; }
    public int CheckInOpens { get; init; }
    public int CheckInCloses { get; init; }
    public int GateShown { get; init; }
    public int Boarding { get; init; }
    public int GateClosed { get; init; }
    public int OffBlocks { get; init; }
    public int FirstDesk { get; init; }
    public int Desks { get; init; }
    // arrivals
    public int DoorsOpen { get; init; }
    public int FirstBag { get; init; }
    public int LastBag { get; init; }
    public int Belt { get; init; }
    /// <summary>It flies from another building (#2977): the cabin there, of the plan's <see cref="TerminalPlan.Stations"/>; -1 for a flight of this one's own gates (else <see cref="Gate"/> is -1).</summary>
    public int Cabin { get; init; } = -1;
    /// <summary>What the way over there takes a passenger, from the cabin's door here to the gate there.</summary>
    public const int Across = 15 * Minute;

    /// <summary>From when to when anybody of it may be in the building.</summary>
    public int From => Arrives ? DoorsOpen : Meant - 150 * Minute;
    public int To => Arrives ? DoorsOpen + 100 * Minute : OffBlocks;
    public const int Minute = 60000;

    /// <summary>
    /// The flight in a terminal, by the same rule the boards use: the gate whose stand is the flight's; for one of a dock its passengers
    /// check in for here, the cabin there; else the gate of its name. Null when it is another terminal's, carries no passengers or is cancelled.
    /// </summary>
    public static CrowdFlight? Of(Flight f, TerminalPlan plan, DateTime start)
    {
        if (f.Cargo || f.Cancelled) return null;
        int gate = f.Stand == null ? -1 : plan.Gates.FindIndex(g => g.Stand == f.Stand);
        int cabin = gate >= 0 || f.Stand == null || plan.Role == TerminalRole.Satellite ? -1 : plan.Stations.FindIndex(s => s.Way.Stands.Contains(f.Stand));
        if (gate < 0 && cabin < 0 && f.Gate != null) gate = plan.Gates.FindIndex(g => g.Ref == f.Gate);
        if (gate < 0 && cabin < 0) return null;
        int Ms(DateTime at) => (int)Math.Clamp((at - start).TotalMilliseconds, -1e9, 1e9);
        int At(FlightEventKind k) => f.At(k) is { } t ? Ms(t) : 0;
        return new CrowdFlight(f.Id, f.Arrives, gate, f.Aircraft.Seats, f.Border == BorderSide.Controlled)
        {
            Meant = Ms(f.Scheduled < f.Blocks ? f.Scheduled : f.Blocks),
            CheckInOpens = At(FlightEventKind.CheckInOpens), CheckInCloses = At(FlightEventKind.CheckInCloses), GateShown = At(FlightEventKind.GateShown),
            Boarding = At(FlightEventKind.Boarding), GateClosed = At(FlightEventKind.GateClosed), OffBlocks = At(FlightEventKind.OffBlocks),
            FirstDesk = f.FirstDesk, Desks = f.Desks, Cabin = cabin,
            DoorsOpen = At(FlightEventKind.DoorsOpen), FirstBag = At(FlightEventKind.FirstBag), LastBag = At(FlightEventKind.LastBag), Belt = f.Belt,
        };
    }
}
