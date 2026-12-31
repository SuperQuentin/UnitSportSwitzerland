using Godot;

namespace UnitSport.Player;

/// <summary>
/// The numbers of one heavy aircraft (#414): what <see cref="AirlinerFlight"/> flies. Pure data with
/// Godot's managed maths only, so tier 0 tests it (tests/…/AirlinerTests). Masses in kg, forces in N,
/// speeds in m/s, angles in radians, lengths in metres.
/// </summary>
/// <remarks>
/// The aerodynamics are a polar per flap setting (lift at zero angle of attack, the stall's lift, the
/// drag the flaps add), a lift slope and an induced-drag factor. The values are round numbers chosen
/// so the published speeds come out (stall, rotation, approach, take-off roll), not wind-tunnel data.
/// </remarks>
public sealed class AirlinerSpec
{
    public required string Name { get; init; }
    public required int Engines { get; init; }
    public required float EmptyMass { get; init; }
    public required float MaxTakeoffMass { get; init; }
    /// <summary>What it weighs when it is spawned: crew, some passengers or freight, and fuel.</summary>
    public required float OperatingMass { get; init; }
    public required float FuelCapacity { get; init; }
    public required float WingArea { get; init; }
    public required float Span { get; init; }
    public required float Length { get; init; }

    /// <summary>Sea-level static thrust of one engine, N.</summary>
    public required float StaticThrust { get; init; }
    /// <summary>Share of thrust lost per m/s of airspeed (a turbofan ~0.0026, a propeller far more).</summary>
    public required float ThrustLapse { get; init; }
    /// <summary>Share of the forward thrust the reversers give (propellers reverse their pitch: more).</summary>
    public float ReverseShare { get; init; } = 0.35f;
    /// <summary>Spool at flight idle (N1 share); a fan turning at this gives a few percent of its thrust.</summary>
    public float IdleSpool { get; init; } = 0.22f;
    /// <summary>Seconds from idle to full spool.</summary>
    public required float SpoolTime { get; init; }

    /// <summary>Seconds one engine takes to light and reach idle from the APU's air (#415).</summary>
    public float EngineStartTime { get; init; } = 35f;
    /// <summary>Fuel flow per engine at idle, kg/s, and per newton of its thrust (#415).</summary>
    public float IdleFuelFlow { get; init; } = 0.09f;
    public float FuelPerNewton { get; init; } = 0.0000095f;

    public required float Cd0 { get; init; }
    public required float InducedK { get; init; }
    /// <summary>Lift coefficient per radian of angle of attack.</summary>
    public float LiftSlope { get; init; } = 5.2f;

    /// <summary>Flap settings, retracted first: the name on the lever, then per setting the polar.</summary>
    public required string[] FlapNames { get; init; }
    public required float[] FlapCl0 { get; init; }
    public required float[] FlapClMax { get; init; }
    public required float[] FlapCd { get; init; }
    /// <summary>Highest speed each setting may be out at (VFE), m/s; the first entry is VMO.</summary>
    public required float[] FlapLimit { get; init; }
    /// <summary>How far the flaps are down at each setting, rad (drawn only: a setting with slats alone is 0).</summary>
    public required float[] FlapAngles { get; init; }
    /// <summary>Flap settings a second the flaps travel.</summary>
    public float FlapRate { get; init; } = 0.22f;

    public float GearCd { get; init; } = 0.02f;
    /// <summary>Highest speed with the gear down or moving (VLO/VLE), m/s.</summary>
    public required float GearLimit { get; init; }
    public float GearTransit { get; init; } = 9f;

    public float SpoilerCd { get; init; } = 0.06f;
    public float SpoilerCl { get; init; } = 0.45f;

    /// <summary>Most the stick asks of the pitch and the roll, rad/s.</summary>
    public required float MaxPitchRate { get; init; }
    public required float MaxRollRate { get; init; }
    /// <summary>Pitch on the ground at which the tail touches the runway.</summary>
    public required float TailStrike { get; init; }
    /// <summary>Nose gear ahead of the main gear, m.</summary>
    public required float Wheelbase { get; init; }
    /// <summary>The tiller's lock at walking pace; the rudder pedals give the nose wheel 6° at speed.</summary>
    public float MaxTiller { get; init; } = 1.31f;
    /// <summary>Flown by wire (A320 normal law): it trims itself and keeps its protections in Sim too.</summary>
    public required bool FlyByWire { get; init; }

    /// <summary>Wheel brakes' friction with anti-skid, dry runway.</summary>
    public float BrakeMu { get; init; } = 0.38f;
    /// <summary>Sink at touchdown, m/s: a hard landing above the first, the gear gives way above the second, a crash above the third.</summary>
    public float HardLanding { get; init; } = 3.0f;
    public float GearCollapse { get; init; } = 4.6f;
    public float CrashSink { get; init; } = 7.0f;

    /// <summary>
    /// Rockets, not jets (#1492): the thrust does not lapse with the speed or thin with the air, and the
    /// propellant never runs out. In Sim the start lights each engine in <see cref="EngineStartTime"/>.
    /// </summary>
    public bool Rocket { get; init; }
    /// <summary>
    /// A spacecraft (#1492): in thin air its reaction jets turn it (the stick's rates at full authority,
    /// hands-off it holds its attitude), above the Space handover it flies an orbit, and it has the cruise drive.
    /// </summary>
    public bool Spacecraft { get; init; }
    /// <summary>The highest pitch the protections allow, rad (+30° for an airliner; a rocket climbs steeper).</summary>
    public float PitchLimit { get; init; } = 0.52f;

    public int FlapSettings => FlapNames.Length;
    public float Vmo => FlapLimit[0];

    /// <summary>1-g stall speed at sea level for a mass and a flap setting, m/s.</summary>
    public float StallSpeed(float mass, int flaps) =>
        Mathf.Sqrt(2f * mass * AirlinerFlight.G / (AirlinerFlight.SeaLevelDensity * WingArea * FlapClMax[flaps]));
}

/// <summary>Every heavy aircraft, append-only like the other catalogs.</summary>
public static class AirlinerCatalog
{
    private const float Kt = 0.514444f, Deg = Mathf.Pi / 180f;

    /// <summary>
    /// Airbus A320ceo with CFM56-5B (#416): 78 t MTOW, 122.6 m², 2 × 120 kN, 37.6 m long, 35.8 m
    /// over the sharklets. Flap lever 0 / 1 / 1+F / 2 / 3 / FULL, VFE 230/215/200/185/177 kt, VMO
    /// 350 kt, VLO 250 kt. Tail strike 11.5°, wheelbase 12.6 m. Measured (AirlinerTests): stall
    /// clean ~146 kt and FULL ~103 kt at 64 t, rotation ~135 kt, take-off roll ~1.1 km at TOGA.
    /// </summary>
    public static readonly AirlinerSpec A320 = new()
    {
        Name = "Airbus A320",
        Engines = 2,
        EmptyMass = 42600f,
        MaxTakeoffMass = 78000f,
        OperatingMass = 64000f,
        FuelCapacity = 19000f,
        WingArea = 122.6f,
        Span = 35.8f,
        Length = 37.57f,
        StaticThrust = 120000f,
        ThrustLapse = 0.0026f,
        SpoolTime = 6f,
        Cd0 = 0.021f,
        InducedK = 0.038f,
        LiftSlope = 5.2f,
        FlapNames = new[] { "0", "1", "1+F", "2", "3", "FULL" },
        FlapCl0 = new[] { 0.20f, 0.32f, 0.62f, 0.85f, 1.05f, 1.40f },
        FlapClMax = new[] { 1.45f, 1.75f, 2.05f, 2.30f, 2.50f, 2.85f },
        FlapCd = new[] { 0f, 0.004f, 0.016f, 0.030f, 0.045f, 0.075f },
        FlapLimit = new[] { 350 * Kt, 230 * Kt, 215 * Kt, 200 * Kt, 185 * Kt, 177 * Kt },
        FlapAngles = new[] { 0f, 0f, 10 * Deg, 15 * Deg, 20 * Deg, 40 * Deg },
        GearLimit = 250 * Kt,
        MaxPitchRate = 0.105f,
        MaxRollRate = 0.26f,
        TailStrike = 0.20f,
        Wheelbase = 12.64f,
        FlyByWire = true,
    };

    /// <summary>An airport's Embraer 175 (#2637): 38.8 t MTOW, 72.7 m², 2 × 63 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec E175 = new()
    {
        Name = "Embraer 175",
        Engines = 2,
        EmptyMass = 21900f,
        MaxTakeoffMass = 38800f,
        OperatingMass = 33000f,
        FuelCapacity = 9300f,
        WingArea = 72.7f,
        Span = 28.65f,
        Length = 31.68f,
        StaticThrust = 63000f,
        ThrustLapse = 0.0026f,
        SpoolTime = 6f,
        Cd0 = 0.022f,
        InducedK = 0.040f,
        FlapNames = A320.FlapNames,
        FlapCl0 = A320.FlapCl0,
        FlapClMax = A320.FlapClMax,
        FlapCd = A320.FlapCd,
        FlapLimit = A320.FlapLimit,
        FlapAngles = A320.FlapAngles,
        GearLimit = 250 * Kt,
        MaxPitchRate = 0.105f,
        MaxRollRate = 0.26f,
        TailStrike = 0.18f,
        Wheelbase = 11.4f,
        FlyByWire = true,
    };

    /// <summary>An airport's Boeing 737-800 (#2637): 79 t MTOW, 124.6 m², 2 × 121 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec B737 = new()
    {
        Name = "Boeing 737-800",
        Engines = 2,
        EmptyMass = 41400f,
        MaxTakeoffMass = 79000f,
        OperatingMass = 65000f,
        FuelCapacity = 20900f,
        WingArea = 124.6f,
        Span = 35.79f,
        Length = 39.47f,
        StaticThrust = 121000f,
        ThrustLapse = 0.0026f,
        SpoolTime = 6f,
        Cd0 = 0.022f,
        InducedK = 0.040f,
        FlapNames = A320.FlapNames,
        FlapCl0 = A320.FlapCl0,
        FlapClMax = A320.FlapClMax,
        FlapCd = A320.FlapCd,
        FlapLimit = A320.FlapLimit,
        FlapAngles = A320.FlapAngles,
        GearLimit = 250 * Kt,
        MaxPitchRate = 0.105f,
        MaxRollRate = 0.26f,
        TailStrike = 0.18f,
        Wheelbase = 15.6f,
        FlyByWire = true,
    };

    /// <summary>An airport's Airbus A319 (#3275): 75.5 t MTOW, 122.6 m², 2 × 111 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec A319 = Boarded("Airbus A319", 40800f, 75500f, 60000f, 19000f, 122.6f, 35.8f, 33.84f, 111000f, 11.04f, 0.22f);

    /// <summary>An airport's Airbus A321 (#3275): 93.5 t MTOW, 122.6 m², 2 × 147 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec A321 = Boarded("Airbus A321", 48500f, 93500f, 77000f, 19000f, 122.6f, 35.8f, 44.51f, 147000f, 16.9f, 0.16f);

    /// <summary>An airport's Airbus A220-300 (#3275): 67.6 t MTOW, 112.3 m², 2 × 104 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec A220 = Boarded("Airbus A220-300", 37100f, 67600f, 56000f, 17300f, 112.3f, 35.0f, 38.69f, 104000f, 15.23f, 0.18f);

    /// <summary>An airport's Embraer 195 (#3275): 50.8 t MTOW, 92.5 m², 2 × 82 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec E195 = Boarded("Embraer 195", 29000f, 50800f, 45000f, 13000f, 92.5f, 28.72f, 38.67f, 82000f, 14.64f, 0.16f);

    /// <summary>An airport's Embraer 195-E2 (#3275): 61.5 t MTOW, 103 m², 2 × 102 kN. One is aboard as a passenger; its flaps are the A320's.</summary>
    public static readonly AirlinerSpec E195E2 = Boarded("Embraer 195-E2", 35800f, 61500f, 53000f, 13700f, 103f, 35.12f, 41.6f, 102000f, 15.71f, 0.16f);

    private static AirlinerSpec Boarded(string name, float empty, float most, float usual, float fuel, float wing, float span, float length, float thrust, float wheelbase, float strike) => new()
    {
        Name = name,
        Engines = 2,
        EmptyMass = empty,
        MaxTakeoffMass = most,
        OperatingMass = usual,
        FuelCapacity = fuel,
        WingArea = wing,
        Span = span,
        Length = length,
        StaticThrust = thrust,
        ThrustLapse = 0.0026f,
        SpoolTime = 6f,
        Cd0 = 0.022f,
        InducedK = 0.040f,
        FlapNames = A320.FlapNames,
        FlapCl0 = A320.FlapCl0,
        FlapClMax = A320.FlapClMax,
        FlapCd = A320.FlapCd,
        FlapLimit = A320.FlapLimit,
        FlapAngles = A320.FlapAngles,
        GearLimit = 250 * Kt,
        MaxPitchRate = 0.105f,
        MaxRollRate = 0.26f,
        TailStrike = strike,
        Wheelbase = wheelbase,
        FlyByWire = true,
    };

    /// <summary>
    /// Antonov AN-124-100 Ruslan (#419): 405 t MTOW, 628 m², 4 × 229.5 kN D-18T, 69.1 m, 73.3 m span.
    /// Flown conventionally here (steam gauges, trim by hand in Sim).
    /// </summary>
    public static readonly AirlinerSpec An124 = new()
    {
        Name = "Antonov AN-124",
        Engines = 4,
        EmptyMass = 175000f,
        MaxTakeoffMass = 405000f,
        OperatingMass = 300000f,
        FuelCapacity = 212000f,
        WingArea = 628f,
        Span = 73.3f,
        Length = 69.1f,
        StaticThrust = 229500f,
        ThrustLapse = 0.0024f,
        SpoolTime = 8f,
        Cd0 = 0.024f,
        InducedK = 0.042f,
        LiftSlope = 5.0f,
        FlapNames = new[] { "0", "15", "25", "30", "40" },
        FlapCl0 = new[] { 0.25f, 0.60f, 0.90f, 1.15f, 1.45f },
        FlapClMax = new[] { 1.50f, 2.10f, 2.45f, 2.70f, 2.95f },
        FlapCd = new[] { 0f, 0.012f, 0.030f, 0.050f, 0.080f },
        FlapLimit = new[] { 310 * Kt, 220 * Kt, 200 * Kt, 185 * Kt, 170 * Kt },
        FlapAngles = new[] { 0f, 15 * Deg, 25 * Deg, 30 * Deg, 40 * Deg },
        FlapRate = 0.15f,
        GearCd = 0.025f,
        GearLimit = 250 * Kt,
        GearTransit = 12f,
        MaxPitchRate = 0.07f,
        MaxRollRate = 0.17f,
        TailStrike = 0.21f,
        Wheelbase = 22f,
        MaxTiller = 1.22f,
        FlyByWire = false,
    };

    /// <summary>
    /// The military cargo plane (#420, the Battle Royale model): a C-130J-sized four-turboprop
    /// lifter, 70 t, 162 m², 40.4 m span; propellers lose thrust with speed fast and reverse hard.
    /// </summary>
    public static readonly AirlinerSpec Freighter = new()
    {
        Name = "Military cargo plane",
        Engines = 4,
        EmptyMass = 34000f,
        MaxTakeoffMass = 70300f,
        OperatingMass = 55000f,
        FuelCapacity = 20000f,
        WingArea = 162.1f,
        Span = 40.4f,
        Length = 29.8f,
        StaticThrust = 60000f,
        ThrustLapse = 0.0045f,
        ReverseShare = 0.6f,
        IdleSpool = 0.3f,
        SpoolTime = 3f,
        Cd0 = 0.030f,
        InducedK = 0.040f,
        LiftSlope = 5.0f,
        FlapNames = new[] { "UP", "50%", "100%" },
        FlapCl0 = new[] { 0.25f, 0.85f, 1.35f },
        FlapClMax = new[] { 1.55f, 2.30f, 2.80f },
        FlapCd = new[] { 0f, 0.030f, 0.070f },
        FlapLimit = new[] { 290 * Kt, 180 * Kt, 145 * Kt },
        FlapAngles = new[] { 0f, 20 * Deg, 40 * Deg },
        FlapRate = 0.12f,
        GearCd = 0.025f,
        GearLimit = 168 * Kt,
        GearTransit = 15f,
        MaxPitchRate = 0.09f,
        MaxRollRate = 0.21f,
        TailStrike = 0.17f,
        Wheelbase = 9.8f,
        FlyByWire = false,
    };

    /// <summary>
    /// The space shuttle orbiter (#1492, #1430 C2), as a plane that takes off on its own: no tank, no
    /// boosters. 37.2 m long, 23.8 m span, 250 m² of double delta, 100 t with its crew and payload. Three
    /// main engines of 700 kN that do not lapse (2.1 g), unlimited propellant. The glide is the real
    /// orbiter's brick: L/D ~5.4 clean, stall ~150 kt at 100 t, touchdown ~190 kt, tail strike 15.5°.
    /// One flap setting (it has none: the body flap trims). No reversers: the brakes and the speedbrake.
    /// </summary>
    public static readonly AirlinerSpec Shuttle = new()
    {
        Name = "Space shuttle",
        Engines = 3,
        EmptyMass = 78000f,
        MaxTakeoffMass = 110000f,
        OperatingMass = 100000f,
        FuelCapacity = 0f,
        WingArea = 249.9f,
        Span = 23.79f,
        Length = 37.24f,
        StaticThrust = 700000f,
        ThrustLapse = 0f,
        ReverseShare = 0f,
        // a rocket has no idle: the levers back, it is out
        IdleSpool = 0f,
        SpoolTime = 2.5f,
        EngineStartTime = 3f,
        IdleFuelFlow = 0f,
        FuelPerNewton = 0f,
        Cd0 = 0.05f,
        InducedK = 0.17f,
        LiftSlope = 2.6f,
        FlapNames = new[] { "0" },
        FlapCl0 = new[] { 0.10f },
        FlapClMax = new[] { 1.05f },
        FlapCd = new[] { 0f },
        FlapLimit = new[] { 520f },
        FlapAngles = new[] { 0f },
        GearCd = 0.03f,
        GearLimit = 310 * Kt,
        GearTransit = 6f,
        // the elevons round a 19° glide out in a few seconds: quicker than an airliner's 6°/s
        MaxPitchRate = 0.17f,
        MaxRollRate = 0.35f,
        TailStrike = 0.27f,
        Wheelbase = 22.4f,
        FlyByWire = true,
        HardLanding = 3.0f,
        GearCollapse = 5.0f,
        CrashSink = 8.0f,
        Rocket = true,
        Spacecraft = true,
        PitchLimit = 1.2f,
    };
}
