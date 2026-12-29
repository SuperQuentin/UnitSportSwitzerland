namespace UnitSport.Airports.Terminal;

/// <summary>
/// The numbers a terminal is sized by: published design practice (IATA's Airport Development Reference Manual service
/// level "optimum", ICAO Annex 9's 45 min for an international arrival, FAA AC 150/5360-13A), rounded. Rules' numbers, never one airport's.
/// </summary>
public static class TerminalNorms
{
    /// <summary>Of an aircraft's seats, how many are taken.</summary>
    public const float LoadFactor = 0.85f;
    /// <summary>Of a flight's passengers, how many start here (the rest connect).</summary>
    public const float Originating = 0.85f;

    // ---- area per peak-hour passenger, m² (waiting time x space, plus the way through) ----
    public const float CheckInArea = 1.5f, ArrivalsArea = 1.1f, SecurityArea = 0.9f, ReclaimArea = 1.2f, BaggageArea = 0.8f, StaffArea = 0.5f;
    /// <summary>A gate's lounge: 1.5 m² a seat for the passengers of its flight.</summary>
    public const float LoungeArea = 1.5f;
    public const float RetailArea = 1.1f;

    // ---- processing, passengers an hour ----
    public const float PerDesk = 40, PerKiosk = 45, PerLane = 160, PerBooth = 60, PerEGate = 120;
    /// <summary>Of the passengers, how many use a desk or a bag drop, and a kiosk.</summary>
    public const float DeskShare = 0.45f, KioskShare = 0.4f;

    // ---- sizes, metres ----
    public const float DeskPitch = 1.9f, DeskDepth = 3.2f, DeskHeight = 1.1f;
    public const float LanePitch = 4.6f, LaneLength = 12f, LaneShort = 8f;
    public const float BoothPitch = 2.4f, EGatePitch = 1.6f;
    /// <summary>The block of a cabin to another building, square.</summary>
    public const float Station = 6;
    /// <summary>People walk past a cabin: so much floor round it has nothing on it, metres.</summary>
    public const float StationRound = 1.5f;
    /// <summary>And so much before its doors, where people wait and others come out: no other cabin opens into it.</summary>
    public const float StationFront = 8;
    /// <summary>A building further than this from another is far: its cabin rides longer, and it need not belong to the nearest.</summary>
    public const float FarDock = 150;
    /// <summary>A far dock with this many stands at its walls is the one for flights abroad, where nothing says so.</summary>
    public const int BorderDock = 8;
    public const float BeltWidth = 5.4f, BeltPitch = 15f;
    public const float SeatPitch = 0.6f, SeatRowPitch = 3.2f;
    public const float EntranceWidth = 4.2f;
    /// <summary>An escalator climbs at 30° with a flat step at both ends; its machine's width.</summary>
    public const float EscalatorSlope = 1.732f, EscalatorFlat = 0.8f, EscalatorWidth = 1.6f, StairsWidth = 2.4f;
    /// <summary>Stairs of two flights with a turn (#3327): both together, the platform they turn on, the floor before the first step, and how far they go for each metre up.</summary>
    public const float TurnedWidth = 2.8f, TurnedPlatform = 1.4f, TurnedFlat = 0.3f, TurnedSlope = 1.65f;
    public static float TurnedRun(float rise) => TurnedFlat + rise / 2 * TurnedSlope + TurnedPlatform;
    /// <summary>A travelator, and the piers long enough for one: from this length on, in stretches so nobody is carried past a gate far.</summary>
    public const float TravelatorWidth = 1.8f, TravelatorPier = 90, TravelatorLong = 50, TravelatorShort = 25;
    /// <summary>Slab between two floors, metres.</summary>
    public const float Slab = 0.6f;

    /// <summary>Turnarounds an hour of a stand by its aircraft's seats: a narrowbody an hour, a long-haul one two and a half.</summary>
    public static float TurnsPerHour(int seats) => seats switch { < 60 => 1.4f, < 240 => 1f, < 330 => 0.6f, _ => 0.4f };

    /// <summary>Passengers an hour from a stand for aircraft of so many seats.</summary>
    public static float Passengers(int seats) => seats * LoadFactor * TurnsPerHour(seats);

    public static float EscalatorRun(float rise) => rise * EscalatorSlope + 2 * EscalatorFlat;
}
