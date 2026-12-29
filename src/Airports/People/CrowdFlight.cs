using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;

namespace UnitSport.Airports.People;

/// <summary>How a gate's passengers get to the aircraft and from it.</summary>
public enum ApronWay : byte
{
    /// <summary>Through its bridge; or not at all where a gate without one is shut.</summary>
    Bridge,
    /// <summary>Over the apron and up the stairs.</summary>
    Foot,
    Bus,
}

/// <summary>A gate's way with the time it takes.</summary>
/// <param name="Walk">From the seat to the gate's door on foot, ms.</param>
public readonly record struct GateWay(ApronWay Way, int Walk)
{
    /// <summary>
    /// How much later than through a bridge an arrival's passengers are at the gate, ms: on foot from the stairs, and by bus, which waits until it is
    /// full and drives. By rule, for the hall's day is planned before the buses' is; without it the hall had them inside while they still stood in the bus.
    /// </summary>
    public int Later => Way switch { ApronWay.Foot => Math.Max(0, Walk - CabinTimes.Walk / 2), ApronWay.Bus => 11 * CrowdFlight.Minute / 2, _ => 0 };
    public static readonly GateWay Bridged = new(ApronWay.Bridge, CabinTimes.Walk);
}

/// <summary>One flight as the crowd needs it: its gate in this terminal and its times, milliseconds from the day's start (<see cref="CrowdPlan.When"/>).</summary>
public sealed record CrowdFlight(string Id, bool Arrives, int Gate, int Seats, bool Border)
{
    /// <summary>What a crowd shows of a flight's passengers: two in five, few enough to draw and enough to fill a gate.</summary>
    public const int SharePercent = 40, Fewest = 4, Most = 90;

    public int People => PeopleOf(Seats);
    /// <summary>How many of an aircraft's passengers are shown, in the terminal and in its cabin alike.</summary>
    public static int PeopleOf(int seats) => Math.Clamp(seats * 85 / 100 * SharePercent / 100, Fewest, Most);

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
    /// <summary>Its passengers use the second country's part of the terminal (#3027): a departure inside that country, an arrival at a gate there.</summary>
    public bool Second { get; init; }
    /// <summary>It flies from another building (#2977): the cabin there, of the plan's <see cref="TerminalPlan.Stations"/>; -1 for a flight of this one's own gates (else <see cref="Gate"/> is -1).</summary>
    public int Cabin { get; init; } = -1;
    /// <summary>What the way over there takes a passenger, from the cabin's door here to the gate there.</summary>
    public const int Across = 15 * Minute;

    /// <summary>Its passengers only look in here, in a hall of shops (<see cref="TerminalPassage.Passing"/>), and go back: so many of a hundred parties, 0 for a flight one leaves by here.</summary>
    public int StrollPercent { get; init; }
    public bool Strolls => StrollPercent > 0;
    /// <summary>Two parties in five look into a large hall; into a small one as many fewer as it has less floor (#3337): one of a hundred for each so many square metres.</summary>
    private const int StrollsMost = 40, StrollFloor = 350;
    /// <summary>When the last of them goes back: time for the ride, the passports and the way to another dock.</summary>
    public int BackBy => Boarding - Across - (Border ? 12 : 4) * Minute;

    /// <summary>From when to when anybody of it may be in the building.</summary>
    public int From => Arrives ? DoorsOpen : Meant - 150 * Minute;
    public int To => Arrives ? DoorsOpen + 100 * Minute : OffBlocks;
    public const int Minute = 60000;

    /// <summary>
    /// The flight in a terminal, by the same rule the boards use: the gate whose stand is the flight's; for one of a dock its passengers
    /// check in for here, the cabin there; else the gate of its name. Null when it is another terminal's, carries no passengers or is cancelled.
    /// </summary>
    /// <param name="later">How much later than its doors open an arrival's first passenger can be at a gate (<see cref="GateWay.Later"/>), by the plan's gate; null: at once.</param>
    /// <param name="came">The flight a departure's aircraft comes as, if its passengers use the same way (<see cref="CabinTimes.Called"/>).</param>
    public static CrowdFlight? Of(Flight f, TerminalPlan plan, DateTime start, Func<int, int>? later = null, Flight? came = null)
    {
        if (f.Cargo || f.Cancelled) return null;
        if (plan is { Role: TerminalRole.Satellite, Gates.Count: 0, Stations: [{ Way: var over }, ..] })
        {
            // a hall of shops: who has time before their flight looks in and goes back
            if (f.Arrives || f.Stand == null || !over.Passing.Contains(f.Stand)) return null;
            return new CrowdFlight(f.Id, false, -1, f.Aircraft.Seats, f.Border == BorderSide.Controlled)
                { Meant = Ms(f.Scheduled < f.Blocks ? f.Scheduled : f.Blocks), Boarding = At(FlightEventKind.Boarding), OffBlocks = At(FlightEventKind.OffBlocks), Cabin = 0,
                  StrollPercent = Math.Clamp((int)(plan.Outline.Area / StrollFloor + 0.5f), 1, StrollsMost) };
        }
        int gate = f.Stand == null ? -1 : plan.Gates.FindIndex(g => g.Stand == f.Stand);
        int cabin = gate >= 0 || f.Stand == null || plan.Role == TerminalRole.Satellite ? -1 : plan.Stations.FindIndex(s => s.Way.Stands.Contains(f.Stand));
        if (gate < 0 && cabin < 0 && f.Gate != null) gate = plan.Gates.FindIndex(g => g.Ref == f.Gate);
        if (gate < 0 && cabin < 0) return null;
        return new CrowdFlight(f.Id, f.Arrives, gate, f.Aircraft.Seats, f.Border == BorderSide.Controlled)
        {
            Meant = Ms(f.Scheduled < f.Blocks ? f.Scheduled : f.Blocks),
            CheckInOpens = At(FlightEventKind.CheckInOpens), CheckInCloses = At(FlightEventKind.CheckInCloses), GateShown = At(FlightEventKind.GateShown),
            Boarding = !f.Arrives && gate >= 0 && f.At(FlightEventKind.Boarding) is { } boards && f.At(FlightEventKind.GateClosed) is { } closed
                ? Ms(CabinTimes.Called(boards, closed, came, later?.Invoke(gate) ?? 0)) : At(FlightEventKind.Boarding),
            GateClosed = At(FlightEventKind.GateClosed), OffBlocks = At(FlightEventKind.OffBlocks),
            FirstDesk = f.FirstDesk, Desks = f.Desks, Cabin = cabin,
            DoorsOpen = At(FlightEventKind.DoorsOpen) + (f.Arrives && gate >= 0 ? later?.Invoke(gate) ?? 0 : 0), FirstBag = At(FlightEventKind.FirstBag), LastBag = At(FlightEventKind.LastBag), Belt = f.Belt,
            Second = f.Arrives ? gate >= 0 && plan.Zones[plan.Gates[gate].Zone].Land != null : plan.Second?.Takes(f.Other.Country) == true,
        };
        int Ms(DateTime at) => (int)Math.Clamp((at - start).TotalMilliseconds, -1e9, 1e9);
        int At(FlightEventKind k) => f.At(k) is { } t ? Ms(t) : 0;
    }
}
