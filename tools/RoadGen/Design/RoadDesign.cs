namespace UnitSport.Tools.RoadGen.Design;

using System.Text.Json.Serialization;

/// <summary>
/// A drawn road network (#2069, phase 2 of #2066): what an editor writes and RoadGen builds, with no files. Roads are
/// polylines with a cross-section profile in OSM's terms (the TLM class and importance, lane counts, turn and bike lanes,
/// sidewalks, one-way) and stretches along them; signalised junctions, crossings, tram stops, box buildings and canton zones
/// sit on them. Everything lies in a fake LV95 area outside Switzerland on flat ground (<see cref="DesignArea"/>), so no real
/// tile ever shares an id. Points are metres east and north of the area's origin. Every element has a stable <c>id</c>: an
/// edit keeps it, and the errors (<see cref="DesignValidator"/>) and the partial rebuild (<see cref="DesignBuild"/>) name it.
/// JSON: <see cref="DesignJson"/>; the format and its rules: docs/notes/tools/roadgen-design-model.md.
/// </summary>
public sealed class RoadDesign
{
    /// <summary>The schema this build reads and writes; a design of a newer one is refused, an older one is upgraded on read.</summary>
    public const int CurrentSchema = 1;

    public int Schema { get; set; } = CurrentSchema;

    /// <summary>A short name, written into the generated sources' headers (<c>pbf=NAME tlm=NAME</c>).</summary>
    public string Name { get; set; } = "design";

    /// <summary>A short label the sources' headers end with (<c>synthetic (LABEL)</c>).</summary>
    public string Label { get; set; } = "#2069";

    public DesignIds Ids { get; set; } = new();
    public DesignArea Area { get; set; } = new();
    public List<DesignRoad> Roads { get; set; } = [];
    /// <summary>Signalised junctions: a <c>highway=traffic_signals</c> node on each of their nodes.</summary>
    public List<DesignSignal> Signals { get; set; } = [];
    public List<DesignCrossing> Crossings { get; set; } = [];
    public List<DesignTramStop> TramStops { get; set; } = [];
    public List<DesignBuilding> Buildings { get; set; } = [];
    /// <summary>Canton zones by km tile (signal heads, plates and pole colours differ per canton); every other tile is the default zone.</summary>
    public List<DesignZone> Zones { get; set; } = [];
}

/// <summary>
/// How the sources name what the design draws: a road's TLM uuid is <c>{PREFIX-ID}</c> (the planners hash it, e.g. a street's
/// bike path layout, so a road keeps its look while its id stays), OSM ids count up from <see cref="OsmIdBase"/>.
/// </summary>
public sealed class DesignIds
{
    public string UuidPrefix { get; set; } = "design";
    public long OsmIdBase { get; set; } = 900000;
}

/// <summary>
/// The fake LV95 area: <see cref="TilesE"/> x <see cref="TilesN"/> km tiles from <see cref="Origin"/> (an LV95 km corner, south-west),
/// all flat at <see cref="Ground"/> metres. It must lie outside Switzerland's tiles.
/// </summary>
public sealed class DesignArea
{
    /// <summary>The area's south-west corner, LV95 metres, on a km corner. Every other point of the design is relative to it.</summary>
    public DesignPoint Origin { get; set; } = new(2910000, 1320000);
    public int TilesE { get; set; } = 1;
    public int TilesN { get; set; } = 1;
    public double Ground { get; set; } = 500;
    /// <summary>Where the game puts a player first (the manifest's suggested origin); null = the area's middle.</summary>
    public DesignPoint? Spawn { get; set; }
}

/// <summary>What a polyline is: a road (TLM <c>tlm_strassen</c>), a tram track or a railway (<c>tlm_oev_eisenbahn</c>).</summary>
[JsonConverter(typeof(DesignRoadKindConverter))]
public enum DesignRoadKind { Road, Tram, Rail }

/// <summary>
/// A road, tram track or railway as one TLM line: drawn in one direction (forward = from its first point), cut by the build where
/// it crosses tile edges. Two roads meet where an end of one lies on a point of the other (the editor snaps them). The cross
/// section is a profile: the TLM class sizes it, the OSM tags (whole road here, per stretch in <see cref="Stretches"/>) say what
/// lanes, sidewalks and bike lanes it has; Swiss rules lay the strips out (explicit widths are out of the model, #2066 phase 6).
/// </summary>
public sealed class DesignRoad
{
    public string Id { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public DesignRoadKind Kind { get; set; } = DesignRoadKind.Road;
    /// <summary>Metres east and north of the area's origin, at least two, no two in a row the same.</summary>
    public List<DesignPoint> Points { get; set; } = [];

    // ---- a road (Kind = Road)
    /// <summary>TLM <c>objektart</c>: <c>10m Strasse</c>, <c>8m Strasse</c>, <c>6m Strasse</c>, <c>4m Strasse</c>, <c>3m Strasse</c>, <c>2m Weg</c>, <c>Autobahn</c>, <c>Einfahrt</c>, <c>Ausfahrt</c>, <c>Verbindung</c>, ...</summary>
    public string? Class { get; set; }
    /// <summary>TLM <c>verkehrsbedeutung</c>: <c>Hochleistungsstrasse</c>, <c>Durchgangsstrasse</c>, <c>Verbindungsstrasse</c>, <c>k_W</c> (local).</summary>
    public string? Importance { get; set; }
    /// <summary>TLM <c>eigentuemer</c>: <c>Bund</c>, <c>Kanton</c>, <c>Gemeinde</c>, ...</summary>
    public string? Owner { get; set; }
    /// <summary>OSM <c>highway</c>: <c>motorway</c>, <c>motorway_link</c>, <c>primary</c>, <c>secondary</c>, <c>tertiary</c>, <c>unclassified</c>, <c>service</c>, <c>track</c>, ...</summary>
    public string? Highway { get; set; }
    /// <summary>OSM <c>oneway</c> (<c>yes</c>, <c>1</c>, <c>-1</c>, <c>no</c>); null = not mapped (the rules decide).</summary>
    public string? OneWay { get; set; }
    /// <summary>OSM <c>sidewalk</c> on both sides (<c>yes</c>, <c>both</c>, <c>no</c>, <c>separate</c>); null = not mapped. A stretch may override it.</summary>
    public string? Sidewalk { get; set; }
    /// <summary>OSM <c>cycleway</c> on both sides (<c>lane</c>, <c>track</c>, <c>shared_lane</c>, <c>no</c>, ...); null = not mapped. A stretch may override it.</summary>
    public string? Cycleway { get; set; }
    /// <summary>TLM <c>richtungsgetrennt</c>: one carriageway of a road whose directions run apart (drawn in its traffic's direction).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Divided { get; set; }
    /// <summary>TLM <c>kreisel</c>: a piece of a roundabout's ring (drawn counter-clockwise, between its arms' nodes).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Ring { get; set; }
    /// <summary>
    /// The OSM rows along the road, by metres from its first point: in order, not overlapping (a gap is not mapped). Null or empty = one stretch over the
    /// whole road with nothing but the road's own tags.
    /// </summary>
    public List<DesignStretch>? Stretches { get; set; }

    // ---- a track (Kind = Tram or Rail)
    /// <summary>Tracks on the line: 1 (null) or 2 (TLM <c>anzahl_spuren</c>).</summary>
    public int? Tracks { get; set; }
    /// <summary>Metre gauge (TLM <c>Schmalspur</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool NarrowGauge { get; set; }
    /// <summary>Laid in a road (TLM <c>auf_strasse</c>): the road drawn along it carries it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OnStreet { get; set; }
}

/// <summary>
/// An OSM row over part of a road, metres from its first point: its lane counts, turn lanes and bike lanes per direction
/// (forward = the road's drawing direction), tram and destinations. Unset = not mapped: the rules decide.
/// </summary>
public sealed class DesignStretch
{
    public double From { get; set; }
    public double To { get; set; }
    /// <summary>OSM <c>lanes</c>: car lanes both ways.</summary>
    public int? Lanes { get; set; }
    public int? LanesForward { get; set; }
    public int? LanesBackward { get; set; }
    /// <summary>OSM <c>turn:lanes:forward</c>, a list per lane left to right, each the arrows it carries (<c>left</c>, <c>through</c>, <c>right</c>, <c>slight_left</c>, ...; empty = none).</summary>
    public List<List<string>>? TurnForward { get; set; }
    public List<List<string>>? TurnBackward { get; set; }
    /// <summary>OSM <c>bicycle:lanes:forward</c>, a value per lane left to right (<c>no</c>, <c>designated</c>, ...).</summary>
    public List<string>? BikeForward { get; set; }
    public List<string>? BikeBackward { get; set; }
    /// <summary>A tram runs in the road here (OSM <c>railway=tram</c> mapped on the street).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Tram { get; set; }
    /// <summary>Overrides the road's <see cref="DesignRoad.Sidewalk"/> here; null = the road's.</summary>
    public string? Sidewalk { get; set; }
    /// <summary>Overrides the road's <see cref="DesignRoad.Cycleway"/> here; null = the road's.</summary>
    public string? Cycleway { get; set; }
    /// <summary>OSM <c>destination:forward</c>: the places this way leads.</summary>
    public List<string>? DestinationForward { get; set; }
    public List<string>? DestinationBackward { get; set; }
    /// <summary>OSM <c>destination:lanes:forward</c>: per lane, left to right, its places.</summary>
    public List<List<string>>? DestinationLanesForward { get; set; }
    public List<List<string>>? DestinationLanesBackward { get; set; }
}

/// <summary>
/// A signalised junction: a <c>highway=traffic_signals</c> node at <see cref="At"/>, or at each of <see cref="Nodes"/> (a junction of
/// several nodes: a divided road's two carriageways). Each node must be an end of a road. <see cref="Expect"/> (optional) is what
/// the design means each approach to get, by compass arm (<c>W</c>, <c>E</c>, <c>S</c>, <c>N</c>), car lanes left to right
/// (<c>L|T|R</c>), null = not designed: a check, not an input.
/// </summary>
public sealed class DesignSignal
{
    public string Id { get; set; } = "";
    public DesignPoint At { get; set; }
    public List<DesignPoint>? Nodes { get; set; }
    public string? Note { get; set; }
    public Dictionary<string, string?>? Expect { get; set; }
}

/// <summary>An OSM crossing node on a road, metres from its first point: <c>crossing=KIND</c> (<c>zebra</c>, <c>marked</c>, <c>unmarked</c>, <c>traffic_signals</c>, <c>uncontrolled</c>).</summary>
public sealed class DesignCrossing
{
    public string Id { get; set; } = "";
    public string Road { get; set; } = "";
    public double Along { get; set; }
    public string Kind { get; set; } = "zebra";
    /// <summary>The node's OSM tags in order; null = <c>highway=crossing</c>, <c>crossing=KIND</c>.</summary>
    public Dictionary<string, string>? Tags { get; set; }
}

/// <summary>A tram stop (one point per stop, as swissTLM3D gives it); its signs stand by the tracks it serves.</summary>
public sealed class DesignTramStop
{
    public string Id { get; set; } = "";
    /// <summary>The stop's name on its sign; null = its id.</summary>
    public string? Name { get; set; }
    public DesignPoint At { get; set; }
}

/// <summary>A box building: an axis-aligned footprint (south-west and north-east corners) and a height; streets stop at its walls.</summary>
public sealed class DesignBuilding
{
    public string Id { get; set; } = "";
    public DesignPoint Min { get; set; }
    public DesignPoint Max { get; set; }
    public double Height { get; set; } = 9;
}

/// <summary>A km tile of the area (east and north from its south-west tile, 0-based) in a canton's zone (<c>GE</c>, <c>VD</c>, <c>BL</c>, <c>BE</c>).</summary>
public sealed class DesignZone
{
    public int TileE { get; set; }
    public int TileN { get; set; }
    public string Canton { get; set; } = "";
}

/// <summary>A point, metres (east, north); JSON <c>[e, n]</c>.</summary>
[JsonConverter(typeof(DesignPointConverter))]
public readonly record struct DesignPoint(double E, double N)
{
    public static implicit operator DesignPoint((double E, double N) p) => new(p.E, p.N);
    public (double E, double N) Tuple => (E, N);
}
