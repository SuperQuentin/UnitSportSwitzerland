using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format;

/// <summary>
/// One OSM aerialway (#915): its two ends in LV95 and what OSM says of it. The game matches it to a
/// swissTLM3D ropeway line by those ends; TLM has the cable's real heights, OSM the rest.
/// </summary>
/// <param name="Type">OSM <c>aerialway</c>: cable_car, gondola, mixed_lift, chair_lift, drag_lift, t-bar, j-bar, platter, rope_tow, magic_carpet.</param>
/// <param name="Minutes"><c>aerialway:duration</c>, the ride end to end; 0 when not mapped.</param>
/// <param name="Seats"><c>aerialway:occupancy</c>; 0 when not mapped.</param>
/// <param name="Detachable"><c>aerialway:detachable</c>: null when not mapped (a chairlift is taken as detachable).</param>
public sealed record RopewayInfo(double E0, double N0, double E1, double N1, string Type, float Minutes, int Seats,
    bool? Detachable, string Name)
{
    /// <summary>The two ends on the Earth, on the ground (#1507: a cube region's copy; null in LV95).</summary>
    public GeoPoint? Geo0 { get; init; }
    public GeoPoint? Geo1 { get; init; }

    // ---- what the stations and the carriers are built from (#3383); every one null when not known, as in an older file

    /// <summary><c>aerialway:capacity</c>, people an hour.</summary>
    public int? Capacity { get; init; }
    /// <summary><c>aerialway:bubble</c>, <c>aerialway:heating</c>.</summary>
    public bool? Bubble { get; init; }
    public bool? Heating { get; init; }
    /// <summary>Null for everybody's; <c>private</c> (a power plant's, a farm's) or <c>disused</c>.</summary>
    public string? Access { get; init; }
    /// <summary>Its mid-stations and its pylons, metres along the line from end 0.</summary>
    public float[]? Stations { get; init; }
    public float[]? Pylons { get; init; }
    /// <summary>The ground each end's platform stands on, m above sea level: the highest bare ground under it.</summary>
    public float? Ground0 { get; init; }
    public float? Ground1 { get; init; }
    /// <summary>
    /// The cable's height, m above sea level, on a mast <see cref="RopewayCable.MastAt"/> m from each end: only where the cable brought
    /// down to the platform would otherwise take a carrier too near the ground.
    /// </summary>
    public float? Mast0 { get; init; }
    public float? Mast1 { get; init; }
    /// <summary>A cable car whose size nobody noted (<see cref="Seats"/> 0) that only fits its closed stations' buildings as a small one, for 15 people or fewer.</summary>
    public bool? Small { get; init; }
    /// <summary>Whether the station at each end is a closed hall: null (not known) counts as open.</summary>
    public bool? Closed0 { get; init; }
    public bool? Closed1 { get; init; }
    /// <summary>Whether the map has an open building over that end (a roof on columns), whatever its size: the station built there replaces it.</summary>
    public bool? Roof0 { get; init; }
    public bool? Roof1 { get; init; }
    /// <summary>
    /// A cable car with no room for people outside its tracks (a railway, another lift): one platform between its cabins at both ends.
    /// And how far past each end people may stand there, m, where a railway or another lift is near; null: far enough.
    /// </summary>
    public bool? Island { get; init; }
    public float? Room0 { get; init; }
    public float? Room1 { get; init; }
    /// <summary>
    /// Where there is no room between the tracks either: the one track people reach, from its outer side (0 on the right looking from
    /// end 0 to end 1, 1 on the left). Null: both.
    /// </summary>
    public int? Only { get; init; }
    /// <summary>
    /// Where the ground or a neighbour's walls leave the usual place of an end's queue no room: which of the other two it has
    /// (<c>LiftStationPlan</c>), and how long it is, or at the top of a chairlift its exit, m. Null: as usual.
    /// </summary>
    public int? Turn0 { get; init; }
    public int? Turn1 { get; init; }
    /// <summary>Which of its places the control cabin stands at (<c>LiftStationPlan.BoothPlaces</c>), null: the usual one.</summary>
    public int? Booth0 { get; init; }
    public int? Booth1 { get; init; }
    /// <summary>How far before the map's end a drag lift turns, m, where that end is at or in a building that stays. The ends above are the map's own. Null: at its end.</summary>
    public float? Back0 { get; init; }
    public float? Back1 { get; init; }
    /// <summary>Sheds of the lift's own in its carriers' way at an end, which the game takes down: a point in each, east and north in turn. Null: none.</summary>
    public double[]? Down0 { get; init; }
    public double[]? Down1 { get; init; }
    public float? Long0 { get; init; }
    public float? Long1 { get; init; }
    /// <summary>The one side of a gondola's station people get on and off at, where a neighbour stands on the other (as <see cref="Only"/>, but each end its own).</summary>
    public int? Side0 { get; init; }
    public int? Side1 { get; init; }
    /// <summary>
    /// A closed end's hall (#3383, R6), the size of the real building: its outer faces from the end, m, as (left, down the line, right, up the
    /// line) looking up the line, left and down negative. Null at a closed end: the map's own building stays, and nobody gets in.
    /// </summary>
    public float[]? Hall0 { get; init; }
    public float[]? Hall1 { get; init; }
    /// <summary>Its doors as (wall, metres along it, metres of passage through the rest of a large building) in turn: wall 0 on the right, 1 behind the end, 2 on the left, 3 beside the carriers' way out (<c>LiftWall</c>). Null: the usual ones, no passage.</summary>
    public float[]? Doors0 { get; init; }
    public float[]? Doors1 { get; init; }
    /// <summary>How far on from a hall the rest of a large building stands before the carriers' way out, m: they get a way through it. Null: it is free.</summary>
    public float? Ahead0 { get; init; }
    public float? Ahead1 { get; init; }
    /// <summary>
    /// For a lift with a hall that is not one straight line: the map's points next to its ends (E, N of the one after the bottom, of the one
    /// before the top), and the gap between its two cables where the map draws both, m. So a hall's place is known without the tiles.
    /// </summary>
    public double[]? Next { get; init; }
    public float? Gap { get; init; }
    /// <summary>Which of <c>LiftLanding.Places</c> a traveller lands at, the first that no building, hall or road takes; null: the first.</summary>
    public int? Land0 { get; init; }
    public int? Land1 { get; init; }

    /// <summary>Which of <c>LiftLanding.Signs</c> the travel sign stands at, the first that nothing takes; null: the first.</summary>
    public int? Sign0 { get; init; }
    public int? Sign1 { get; init; }
}

/// <summary>
/// <c>ropeways.json</c>, the region's OSM aerialways (#915; the whole of Switzerland's, with their stations, is embedded in the game, #3383): written with the ski slopes
/// (<c>TerrainPreprocessor --pistes</c>, ODbL like them), read by every peer, streamed to clients like
/// the landings. Absent: every lift keeps what swissTLM3D gives it.
/// </summary>
public sealed class RopewayInfoIndex
{
    public const string FileName = "ropeways.json";

    public List<RopewayInfo> Ropeways { get; set; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = TerrainJsonContext.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, TerrainJson.Info<RopewayInfoIndex>(Options));

    public static RopewayInfoIndex FromJson(string json) => JsonSerializer.Deserialize(json, TerrainJson.Info<RopewayInfoIndex>(Options)) ?? new();

    /// <summary>The aerialway whose ends match the line's (either way round), both within <paramref name="reach"/> m; the nearest such.</summary>
    public RopewayInfo? Match(double e0, double n0, double e1, double n1, double reach = 60)
    {
        RopewayInfo? best = null;
        double bestD = double.MaxValue;
        foreach (var r in Ropeways)
        {
            double same = Math.Max(D(r.E0, r.N0, e0, n0), D(r.E1, r.N1, e1, n1));
            double swapped = Math.Max(D(r.E0, r.N0, e1, n1), D(r.E1, r.N1, e0, n0));
            double d = Math.Min(same, swapped);
            if (d <= reach && d < bestD) { bestD = d; best = r; }
        }
        return best;
    }

    private static double D(double ea, double na, double eb, double nb) => Math.Sqrt((ea - eb) * (ea - eb) + (na - nb) * (na - nb));
}
