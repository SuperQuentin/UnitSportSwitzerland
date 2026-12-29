using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Fleet;

// Plain C# (linked into the unit tests).

/// <summary>Where the engines are: jets under the wing or at the tail, propellers on a low or a high wing.</summary>
public enum EngineMount : byte { UnderWing, Tail, PropLowWing, PropHighWing }

/// <summary>What ends the wing.</summary>
public enum WingTip : byte { Plain, Winglet }

/// <summary>A door: how far its middle is behind the nose's tip, m, and its side (+1 left, −1 right).</summary>
public readonly record struct TypeDoor(float FromNose, int Side);

/// <summary>An engine or a pair of them: how far out from the middle of the aircraft, m.</summary>
/// <param name="Clearance">From the ground to the nacelle's underside (a propeller's: to its axis), m.</param>
/// <param name="Inlet">The inlet (a propeller's disc) behind the nose's tip, m.</param>
/// <param name="Diameter">The nacelle's, m.</param>
/// <param name="Length">The nacelle's, inlet to nozzle, m.</param>
public readonly record struct TypeEngine(float Out, float Clearance, float Inlet, float Diameter, float Length)
{
    /// <summary>How much of the mouth's lower half height is cut off flat, a share (the 737's); drawn by the realistic styles only.</summary>
    public float Flat { get; init; }
}

/// <summary>
/// An aircraft type as the game draws it (#2637): numbers only, over one builder (<c>FleetMeshBuilder</c>), so that the next type is a
/// row here. True metres, from the makers' airport planning documents (<c>docs/notes/world/airport-fleet.md</c> says which).
/// Everything is measured from the nose's tip, the ground and the middle of the aircraft.
/// </summary>
public sealed record AircraftType
{
    /// <summary>ICAO designator.</summary>
    public required string Code { get; init; }
    public required string Name { get; init; }
    /// <summary>The largest stand letter it needs: what is drawn never outgrows the stand its flight has.</summary>
    public required StandSize Size { get; init; }

    public required float Length { get; init; }
    /// <summary>Over the wing tips, winglets included; to the top of the fin.</summary>
    public required float Span { get; init; }
    public required float Height { get; init; }
    /// <summary>The fuselage's outside width and height.</summary>
    public required float Width { get; init; }
    public required float Depth { get; init; }

    /// <summary>The nose wheel behind the nose's tip, the main wheels behind the nose wheel, and between the main legs.</summary>
    public required float NoseGear { get; init; }
    public required float Wheelbase { get; init; }
    public required float Track { get; init; }
    /// <summary>Wheels a main leg, their radius; the wheels of each leg under the belly besides (0: none).</summary>
    public int Wheels { get; init; } = 2;
    public float WheelRadius { get; init; } = 0.57f;
    public int BellyWheels { get; init; }

    /// <summary>The cabin floor above the ground at the first door and at the last: a door's sill, what stairs and a bridge dock to. A long
    /// aircraft stands nose down; 0: level.</summary>
    public required float Sill { get; init; }
    public float SillAft { get; init; }
    /// <summary>How far the floor is under the fuselage's middle, as a share of its height.</summary>
    public float FloorDrop { get; init; } = 0.185f;
    /// <summary>A second row of windows this far above the floor, m (0: none).</summary>
    public float UpperDeck { get; init; }
    public required TypeDoor[] Doors { get; init; }
    /// <summary>Doors nobody boards by, shut for good, behind the nose's tip on both sides, m: an A321's two pairs by the wing. Drawn, never opened.</summary>
    public float[] Exits { get; init; } = [];
    public float DoorWidth { get; init; } = 0.81f;
    public float DoorHeight { get; init; } = 1.85f;
    /// <summary>The window band behind the nose, m, and the windows' pitch and size.</summary>
    public (float From, float To) Windows { get => _windows ?? (Doors[0].FromNose + 0.95f, Doors.Max(d => d.FromNose) - 0.9f); init => _windows = value; }
    private readonly (float, float)? _windows;
    public float WindowPitch { get; init; } = 0.533f;
    public (float Width, float Height) Window { get; init; } = (0.24f, 0.35f);

    public required EngineMount Mount { get; init; }
    /// <summary>One entry a pair, inboard first.</summary>
    public required TypeEngine[] Engines { get; init; }
    /// <summary>A propeller's diameter and blades.</summary>
    public float Propeller { get; init; }
    public int Blades { get; init; }

    /// <summary>The wing's leading edge at the fuselage's side behind the nose; its chord there and at the tip; its sweep there, degrees.</summary>
    public required float WingAt { get; init; }
    public required float RootChord { get; init; }
    public required float TipChord { get; init; }
    public required float Sweep { get; init; }
    public float Dihedral { get; init; } = 5f;
    /// <summary>How much higher than an A320's its wing's root sits in the fuselage, m.</summary>
    public float WingUp { get; init; }
    public WingTip Tip { get; init; } = WingTip.Plain;
    public float TipHeight { get; init; }

    /// <summary>The tailplane's span; on top of the fin (true) or at the fuselage.</summary>
    public required float TailSpan { get; init; }
    public bool TTail { get; init; }
    /// <summary>How far the tail surfaces stand out behind the fuselage's end.</summary>
    public float TailOverhang { get; init; }

    /// <summary>Its first door folds down as its own stairs: too low for the airport's (which reach 2.4 to 5.6 m).</summary>
    public bool OwnStairs => Sill < 2.35f;

    /// <summary>Has a cabin one can walk into; the others keep their doors shut.</summary>
    public bool Walkable { get; init; }
    /// <summary>The cabin's seats left and right of the aisle.</summary>
    public (int Left, int Right) Abreast { get; init; } = (3, 3);

    /// <summary>The nose's tip ahead of the main wheels, the tail behind them: the model's origin is between the main wheels.</summary>
    public float Nose => NoseGear + Wheelbase;
    public float Tail => Length - Nose;

    public int EngineCount => Engines.Length * 2;
    public bool Propellers => Mount is EngineMount.PropLowWing or EngineMount.PropHighWing;
}

/// <summary>Which model an aircraft of a flight is drawn with.</summary>
public static class AircraftTypes
{
    public static IReadOnlyList<AircraftType> All => FleetTable.All;

    private static readonly Dictionary<string, AircraftType> ByCode = FleetTable.All.ToDictionary(t => t.Code, StringComparer.Ordinal);

    /// <summary>
    /// The flown types that have no model of their own, by the nearest that has one: as many engines in the same place, then the
    /// nearest size. None is drawn larger than the stand letter it is planned for (the unit tests check it).
    /// </summary>
    private static readonly Dictionary<string, string> Nearest = Make(
        "SF34: B190 SW4 JS41 SB20 E120 D328 C208",
        "DH8D: AT43 AT45 AT46 AT72 AT75 AT76 DH8A DH8B DH8C",
        "CRJ2: CRJ1 CRJ7 E135 E145 E45X",
        "CRJ9: CRJX F70 F100 MD82 MD83 MD88 MD90",
        "E75S: E170 E75L",
        "E195: E190 RJ85 RJ1H B462 B463",
        "E295: E290",
        "BCS3: BCS1",
        "A319: A318 A19N",
        "A320: A20N",
        "A321: A21N",
        "B738: B733 B734 B735 B736 B737 B739 B37M B38M B39M",
        "B763: B752 B753 A306 A30B A310 B762 B764",
        "A333: A332 A338 A339",
        "A343: A342 A345 A346 B744 B748",
        "A359: A35K B788 B789 B78X",
        "B77W: B772 B77L B773");

    private static Dictionary<string, string> Make(params string[] rows)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string r in rows)
            foreach (string c in r[(r.IndexOf(':') + 2)..].Split(' ')) d.Add(c, r[..r.IndexOf(':')]);
        return d;
    }

    /// <summary>The model for a flown type; one nobody has heard of by the size its stand is planned for.</summary>
    public static AircraftType For(AircraftKind kind) => For(kind.Code)
        ?? ByCode[kind.Size switch { <= StandSize.B => "SF34", StandSize.C => "A320", StandSize.D => "B763", _ => "A333" }];

    /// <summary>The model for an ICAO designator; null when it is not known.</summary>
    public static AircraftType? For(string code) =>
        ByCode.TryGetValue(code, out var own) ? own : Nearest.TryGetValue(code, out string? near) ? ByCode[near] : null;
}
