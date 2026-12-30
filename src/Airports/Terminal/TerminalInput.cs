using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>What a building is to its airport: with a street side, or reached only from airside.</summary>
public enum TerminalRole { Main, Satellite }

/// <summary>Which side of a terminal has its ground a storey higher than the other (#2653).</summary>
public enum UphillSide { None, Apron, Street }

/// <summary>The ground outside a point of the wall, over the ground floor.</summary>
public readonly record struct TerminalRim(Vector2 At, float Y);

/// <summary>What crossing a border means inside the terminal.</summary>
public enum BorderRule
{
    /// <summary>No border control: a domestic airport.</summary>
    None,
    /// <summary>Schengen: a passenger from abroad shows a passport and is then in the common lounge, bags claimed further on; or, where who lands has a floor of their own (#3177), before the belts.</summary>
    ControlThenLounge,
    /// <summary>Canada, the US: passport, bags and customs at the first airport; a connection starts again at security.</summary>
    ClaimFirst,
}

/// <summary>The country's part of the plan: one row per profile, never per airport.</summary>
public sealed record TerminalCountry(BorderRule Border, float InternationalShare, float EGateShare)
{
    public static readonly TerminalCountry Schengen = new(BorderRule.ControlThenLounge, 0.35f, 0.5f);
    public static readonly TerminalCountry NorthAmerica = new(BorderRule.ClaimFirst, 0.25f, 0.4f);
}

/// <summary>
/// A stand this terminal serves. <paramref name="Door"/> is the point its door is wanted near (a jet bridge's root, or
/// the aircraft's front door), in the input's frame; <paramref name="Second"/>: it is the second country's (<see cref="SecondCountry"/>);
/// <paramref name="Walked"/>: no bridge is known there, so one goes out onto the apron.
/// </summary>
public sealed record TerminalStand(string Ref, Vector2 Door, int Seats, bool Contact, string? Gate = null, bool? International = null, bool Second = false, bool Walked = false);

/// <summary>
/// The way from this terminal to another building of its airport, past security in both (#2977): a cabin that runs between them
/// (<see cref="AnchorKind.Shuttle"/>). A dock has one, to the terminal its passengers check in at; that one has one for each of its docks.
/// </summary>
/// <param name="To">The other building's id, <paramref name="Name"/> what it is called.</param>
/// <param name="Metres">From wall to wall.</param>
/// <param name="Gates">The gates there as a sign says them ("E", "A50–A59"), "" for a building without.</param>
/// <param name="Stands">The stands flown from there.</param>
/// <param name="Offset">Seconds its cabin leaves after the others': the same at both ends.</param>
/// <param name="Abroad">It runs beyond the border: the dock is that of the flights abroad, and the passports are checked in the terminal.</param>
public sealed record TerminalPassage(string To, string Name, float Metres, string Gates, IReadOnlyList<string> Stands, int Offset = 0, bool Abroad = false)
{
    /// <summary>
    /// In a hall of shops, a building with a cabin and no stand of its own (#3007): the stands of all who may come over for a while,
    /// its terminal's and those of that one's other docks. Empty for every other way.
    /// </summary>
    public IReadOnlyList<string> Passing { get; init; } = [];
}

/// <summary>A point of interest mapped indoors, used where it falls in a zone it can stand in.</summary>
public sealed record TerminalPoi(ZoneKind Kind, Vector2 At, string? Name = null, float? Level = null);

/// <summary>The foot of a control tower's lift in the wall round it (#2965), and the way out of it.</summary>
public readonly record struct TowerLift(Vector2 At, Vector2 Out);

/// <summary>A place at the wall a bus stops before (#3082), and the way out of the wall there.</summary>
public readonly record struct TerminalBusWall(Vector2 At, Vector2 Out);

/// <summary>
/// Everything the planner reads: plain numbers, x to the right and z (as <c>Y</c>) down the map, metres, any origin.
/// The adapter from the airport's network fills it.
/// </summary>
public sealed record TerminalInput
{
    /// <summary>The seed: the airport's code and the terminal's own reference.</summary>
    public required string Key { get; init; }
    public TerminalRole Role { get; init; }
    public required IReadOnlyList<Vector2> Outline { get; init; }
    public IReadOnlyList<IReadOnlyList<Vector2>> Holes { get; init; } = [];
    /// <summary>What <see cref="Outline"/> and <see cref="Holes"/> leave out for a control tower: no window and no door looks at it, but its lift's.</summary>
    public IReadOnlyList<Region> Towers { get; init; } = [];
    public IReadOnlyList<TowerLift> Lifts { get; init; } = [];
    /// <summary>The ground floor and the roof, metres above sea.</summary>
    public float BaseY { get; init; }
    public float RoofY { get; init; } = 9;
    /// <summary>Floors over the ground floor's, when mapped: how many levels passengers use. Null: decided from the size.</summary>
    public int? Levels { get; init; }
    /// <summary>The building's storeys as mapped, for its walls; null: from its height.</summary>
    public int? Storeys { get; init; }
    /// <summary>The side whose ground the upper floor is on, and that floor's height; None: both sides are the ground floor's.</summary>
    public UphillSide Uphill { get; init; }
    public float Storey { get; init; }
    /// <summary>The ground round the outline, in its order; empty: level with the ground floor.</summary>
    public IReadOnlyList<TerminalRim> Rim { get; init; } = [];
    /// <summary>The airport's other terminals right beside this one: no ground between them.</summary>
    public IReadOnlyList<Region> Beside { get; init; } = [];
    public IReadOnlyList<TerminalStand> Stands { get; init; } = [];
    /// <summary>Where buses get to: the doors to them are there before anywhere else. Empty: not known, or nowhere.</summary>
    public IReadOnlyList<TerminalBusWall> BusWalls { get; init; } = [];
    /// <summary>Passengers an hour who check in and claim their bags here but fly from another building: a dock without a street.</summary>
    public float Through { get; init; }
    /// <summary>The other buildings one gets to from this one's airside.</summary>
    public IReadOnlyList<TerminalPassage> Ways { get; init; } = [];
    /// <summary>The way from the building to its street, a direction; null: away from the stands.</summary>
    public Vector2? Landside { get; init; }
    /// <summary>The middle of the drop-off kerb, and the station's way in, when known.</summary>
    public Vector2? Kerb { get; init; }
    public Vector2? Station { get; init; }
    /// <summary>The drop-off street on a deck before the building, along it, and how high it is over the ground floor; empty: none is built.</summary>
    public IReadOnlyList<TerminalRim> Upper { get; init; } = [];
    /// <summary>What is built at that height: only where it comes up to the wall is there a door to it.</summary>
    public IReadOnlyList<Region> UpperDecks { get; init; } = [];
    /// <summary>How high it is right before the wall, where it comes up to it: it may slope from there to the street. Empty: as high as the street.</summary>
    public IReadOnlyList<TerminalRim> UpperWall { get; init; } = [];
    public TerminalCountry Country { get; init; } = TerminalCountry.Schengen;
    /// <summary>The other country whose sector is in this building, at the end its stands (<see cref="TerminalStand.Second"/>) are at.</summary>
    public SecondCountry? Second { get; init; }
    /// <summary>Whether the contact gates are a storey over the apron, when that was decided for the whole building this is a part of (#3177).</summary>
    internal bool? Raised { get; init; }
    /// <summary>Everything is given in the plan's frame already: a part of a building that was turned as a whole.</summary>
    internal bool Turned { get; init; }
    public IReadOnlyList<TerminalPoi> Pois { get; init; } = [];
}
