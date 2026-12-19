namespace UnitSport.Tools.RoadGen.Design;

using UnitSport.Terrain.Format;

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
    /// <summary>
    /// The schema this build reads and writes; a design of a newer one is refused, an older one is upgraded on read. 2 (#2113): explicit
    /// cross sections (<see cref="DesignRoad.Profile"/>, <see cref="DesignStretch.Profile"/>); a schema 1 design reads unchanged.
    /// </summary>
    public const int CurrentSchema = 2;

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
    /// <summary>
    /// Stop signs (#2228, for the junction control of #2231): an OSM <c>highway=stop</c> on a junction node, on every road meeting there
    /// (<c>stop=all</c>, an all-way stop) or on the roads listed. Null (not written) = none, as every design before it.
    /// </summary>
    public List<DesignStop>? Stops { get; set; }
    /// <summary>#2228: turn restrictions at junction nodes (OSM <c>type=restriction</c>), e.g. <c>no_right_turn_on_red</c>.</summary>
    public List<DesignRestriction>? Restrictions { get; set; }
    public List<DesignTramStop> TramStops { get; set; } = [];
    /// <summary>#2514: bus stops, each a line's stop as the timetable gives it (<c>transit_lines.json</c>). Null (not written) = none.</summary>
    public List<DesignBusStop>? BusStops { get; set; }
    public List<DesignBuilding> Buildings { get; set; } = [];
    /// <summary>Canton zones by km tile (signal heads, plates and pole colours differ per canton); every other tile is the default zone.</summary>
    public List<DesignZone> Zones { get; set; } = [];
    /// <summary>
    /// Hills (#2515): ground raised along a ridge, for tunnels to run under. Every at-grade road and track through one lies in its
    /// cutting. Null (not written) = none: the area's ground is flat but for its roads' embankments.
    /// </summary>
    public List<DesignHill>? Hills { get; set; }
    /// <summary>
    /// Named places beside the signals (#2515: a tunnel's mouth), written into <c>places.json</c> so the game's Tab finds them. Null (not
    /// written) = only the signals.
    /// </summary>
    public List<DesignPlace>? Places { get; set; }
    /// <summary>
    /// Where the design came from when it was imported (#2090: an OpenStreetMap area), with the attribution its licence asks for: a
    /// page showing the design shows <see cref="DesignSource.Attribution"/> linked to <see cref="DesignSource.Url"/>. Null = drawn.
    /// </summary>
    public DesignSource? Source { get; set; }

    /// <summary>
    /// The rules profile the design is built and simulated under (#2216, <see cref="RulesProfile.Name"/>: <c>switzerland</c>,
    /// <c>ontario</c>); null (not written) is Switzerland's, as every design before it. Its tiles carry it
    /// (<see cref="RoadTile.Profile"/>), and the export hands it to the web sim (<c>rules</c>).
    /// </summary>
    public string? Rules { get; set; }

    /// <summary>The profile <see cref="Rules"/> names; Switzerland when none or unknown.</summary>
    [JsonIgnore]
    public RulesProfileId RulesId => Rules is { } r && RulesProfile.TryParse(r, out var id) ? id : RulesProfileId.Switzerland;
}

/// <summary>
/// The data a design was imported from (#2090) and how its points map back to the place: <see cref="Kind"/> <c>osm</c> (ODbL 1.0:
/// "© OpenStreetMap contributors" with the copyright link, docs/notes/tools/osm-odbl-licence.md). <see cref="Projection"/> says
/// how latitude and longitude became metres: <c>lv95</c> (inside Switzerland: a design point plus <see cref="Lv95Offset"/> is the
/// real LV95 point, the km tiles the real ones) or <c>enu</c> (a local tangent plane at <see cref="Centre"/>, which lies at the
/// design point <see cref="Anchor"/>, x east and y north).
/// </summary>
public sealed class DesignSource
{
    public string Kind { get; set; } = "osm";
    public string Attribution { get; set; } = "© OpenStreetMap contributors";
    public string Url { get; set; } = "https://www.openstreetmap.org/copyright";
    public string Licence { get; set; } = "ODbL-1.0";
    /// <summary>The box imported, WGS84 degrees: south, west, north, east.</summary>
    public List<double>? Bbox { get; set; }
    /// <summary>The box's centre, WGS84 degrees: latitude, longitude.</summary>
    public List<double>? Centre { get; set; }
    /// <summary><c>lv95</c> or <c>enu</c>.</summary>
    public string? Projection { get; set; }
    /// <summary>The design point at <see cref="Centre"/>.</summary>
    public DesignPoint? Anchor { get; set; }
    /// <summary>lv95 only: added to a design point gives its real LV95 point (metres).</summary>
    public DesignPoint? Lv95Offset { get; set; }
    /// <summary>The data's date (Overpass's <c>timestamp_osm_base</c>, a .osm file's), as given.</summary>
    public string? Timestamp { get; set; }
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
    /// <summary>
    /// The cells the editor's builds plan on (m, #2123): an edit's rebuild keeps or replaces cells, so a dense km² rebuilds its
    /// neighbourhood, not the km. A divisor of 1000 from 125; null = the km tiles (the game's; <c>--design</c>'s files always are).
    /// </summary>
    public double? CellM { get; set; }
    /// <summary>Km tiles of the area left out (#2324: no ground, nothing built there), by their offset from the origin's tile.</summary>
    public List<DesignTileRef>? Omit { get; set; }
}

/// <summary>A km tile of the area by its offset from the origin's tile (0, 0 = the south-west one).</summary>
public sealed class DesignTileRef
{
    public int TileE { get; set; }
    public int TileN { get; set; }
}

/// <summary>What a polyline is: a road (TLM <c>tlm_strassen</c>), a tram track or a railway (<c>tlm_oev_eisenbahn</c>).</summary>
[JsonConverter(typeof(DesignRoadKindConverter))]
public enum DesignRoadKind { Road, Tram, Rail }

/// <summary>
/// A road, tram track or railway as one TLM line: drawn in one direction (forward = from its first point), cut by the build where
/// it crosses tile edges. Two roads meet where an end of one lies on a point of the other (the editor snaps them). The cross
/// section is a profile: the TLM class sizes it, the OSM tags (whole road here, per stretch in <see cref="Stretches"/>) say what
/// lanes, sidewalks and bike lanes it has; Swiss rules lay the strips out. Or it is explicit (#2113, <see cref="Profile"/>): its strips
/// and their widths, which RoadGen builds as given.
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
    /// TLM <c>kunstbaute</c> (#2324): <c>Bruecke</c> (a bridge: its deck keeps its height, nothing under it) or <c>Tunnel</c>; null = at
    /// grade. A bridge's height is its <see cref="Rise"/>.
    /// </summary>
    public string? Structure { get; set; }
    /// <summary>
    /// Metres above the area's ground at each point (#2324), as many as <see cref="Points"/>, interpolated along the road; null = on the
    /// ground. An at-grade road raised stands on an embankment the build puts in the ground (its top level out to 2 m past the
    /// road's edge, a 2:3 fill slope down), as swissALTI3D holds a real one: a bridge's approach climbs to its deck.
    /// </summary>
    public List<double>? Rise { get; set; }
    /// <summary>
    /// The OSM rows along the road, by metres from its first point: in order, not overlapping (a gap is not mapped). Null or empty = one stretch over the
    /// whole road with nothing but the road's own tags.
    /// </summary>
    public List<DesignStretch>? Stretches { get; set; }
    /// <summary>
    /// An explicit cross section (#2113) over the whole road, where a stretch has none of its own: its strips from the left edge to the
    /// right edge (left and right of the drawing direction), each with its width. Null = the rules lay the profile out.
    /// </summary>
    public List<DesignStrip>? Profile { get; set; }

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
    /// <summary>OSM <c>sidewalk:left</c> / <c>:right</c> (<c>yes</c>, <c>no</c>, <c>separate</c>; left and right of the drawing direction): one side, over <see cref="Sidewalk"/> (#2090).</summary>
    public string? SidewalkLeft { get; set; }
    public string? SidewalkRight { get; set; }
    /// <summary>Overrides the road's <see cref="DesignRoad.Cycleway"/> here; null = the road's.</summary>
    public string? Cycleway { get; set; }
    /// <summary>OSM <c>cycleway:left</c> / <c>:right</c> (the <see cref="Cycleway"/> values; left and right of the drawing direction): one side, over <see cref="Cycleway"/> (#2090).</summary>
    public string? CyclewayLeft { get; set; }
    public string? CyclewayRight { get; set; }
    /// <summary>OSM <c>width</c>: the carriageway's metres (#2090). The planners take it within 0.6 to 1.6 times the class's width.</summary>
    public double? Width { get; set; }
    /// <summary>OSM <c>destination:forward</c>: the places this way leads.</summary>
    public List<string>? DestinationForward { get; set; }
    public List<string>? DestinationBackward { get; set; }
    /// <summary>OSM <c>destination:lanes:forward</c>: per lane, left to right, its places.</summary>
    public List<List<string>>? DestinationLanesForward { get; set; }
    public List<List<string>>? DestinationLanesBackward { get; set; }
    /// <summary>
    /// A bus lane on the road's left / right edge here (#1107, the overlay v5 columns <c>bus_left</c>/<c>bus_right</c>): <c>+</c> its
    /// buses run with the drawing, <c>-</c> against it; null none. OSM's lane counts (<see cref="Lanes"/>, <see cref="LanesForward"/>)
    /// include it (<c>bus-lanes</c>); a one-way's contraflow lane is its kerb's, against the flow.
    /// </summary>
    public string? BusLeft { get; set; }
    public string? BusRight { get; set; }
    /// <summary>An explicit cross section here (#2113), over the road's <see cref="DesignRoad.Profile"/>; null = the road's (or the rules').</summary>
    public List<DesignStrip>? Profile { get; set; }
}

/// <summary>
/// One strip of an explicit cross section (#2113): what it is (<see cref="Kind"/>), its width in metres, and for a lane which way its
/// traffic goes and its arrows. A profile's strips run from the road's left edge to its right edge, looking along its drawing: on
/// each side the bands outside the kerb (<c>sidewalk</c>, <c>verge</c>, <c>bikePath</c>, <c>buffer</c>), between the kerbs the
/// carriageway (<c>parking</c>, <c>bikeLane</c>, <c>lane</c>, <c>tram</c>, <c>median</c>, <c>island</c>). The drawn line is the
/// carriageway's middle. Rules: docs/notes/tools/roadgen-design-model.md.
/// </summary>
public sealed class DesignStrip
{
    /// <summary>
    /// <c>sidewalk</c>; <c>verge</c> (grass beside the kerb or a path); <c>bikePath</c> (a separated path); <c>buffer</c> (grass between
    /// a path and the sidewalk); <c>parking</c> (a parking lane along the kerb); <c>bikeLane</c> (painted, Radstreifen); <c>lane</c> (a
    /// car lane); <c>tram</c> (a tram's own strip, its line drawn along it); <c>median</c> (striped, Sperrfläche); <c>island</c> (raised).
    /// </summary>
    public string Kind { get; set; } = "lane";
    /// <summary>Metres across.</summary>
    public double Width { get; set; }
    /// <summary>
    /// A lane's traffic: <c>forward</c> (the drawing direction) or <c>backward</c>. A bike lane's too, where it is not the side's (keep
    /// right: the right side's riders go forward); null on a bike lane = the side's.
    /// </summary>
    public string? Travel { get; set; }
    /// <summary>A lane's arrows (OSM <c>turn:lanes</c> values: <c>left</c>, <c>through</c>, <c>right</c>, ...); null = none.</summary>
    public List<string>? Turn { get; set; }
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

/// <summary>
/// A stop sign at a junction node (#2228): <see cref="All"/> an all-way stop (<c>stop=all</c>) on every road meeting there; else a stop
/// for the roads in <see cref="Roads"/> (by id) arriving at the node, the others the through road (a two-way stop).
/// </summary>
public sealed class DesignStop
{
    public string Id { get; set; } = "";
    public DesignPoint At { get; set; }
    public bool All { get; set; }
    public List<string>? Roads { get; set; }
}

/// <summary>
/// A turn restriction at a junction node (#2228): OSM <c>restriction=<see cref="Kind"/></c> from road <see cref="From"/> into road
/// <see cref="To"/>, both ending at <see cref="At"/>; e.g. <c>no_right_turn_on_red</c> (#2231 reads it as the from-arm's
/// <c>NoTurnOnRedSign</c>), <c>no_left_turn</c>.
/// </summary>
public sealed class DesignRestriction
{
    public string Id { get; set; } = "";
    public DesignPoint At { get; set; }
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Kind { get; set; } = "";
    /// <summary>
    /// When it holds, as OSM's <c>restriction:conditional</c> condition (#2265: <c>Mo-Fr 07:00-09:00</c>, opening-hours syntax, one
    /// rule: no <c>;</c>); null = always.
    /// </summary>
    public string? Conditional { get; set; }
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

/// <summary>
/// A hill (#2515): the ground raised along a ridge line (one point: a round hill). Its top lies <see cref="Height"/> metres over the
/// area's ground out to <see cref="Crest"/> metres from the ridge, then falls on a cosine to the foot <see cref="Flank"/> metres
/// further out. Hills overlapping keep the higher ground.
/// </summary>
public sealed class DesignHill
{
    public string Id { get; set; } = "";
    public List<DesignPoint> Ridge { get; set; } = [];
    /// <summary>Metres over the area's ground along the crest.</summary>
    public double Height { get; set; }
    /// <summary>Metres either side of the ridge the top stays level.</summary>
    public double Crest { get; set; }
    /// <summary>Metres from the crest's edge to the foot.</summary>
    public double Flank { get; set; }

    /// <summary>Metres over the area's ground <paramref name="distance"/> metres from the ridge.</summary>
    public double HeightAt(double distance)
    {
        if (distance <= Crest) return Height;
        double u = (distance - Crest) / Flank;
        return u >= 1 ? 0 : Height * 0.5 * (1 + Math.Cos(Math.PI * u));
    }

    /// <summary>How far from the ridge the ground stands <paramref name="height"/> metres over the area's ground (the flank's inverse).</summary>
    public double DistanceAt(double height) =>
        height >= Height ? Crest : height <= 0 ? Crest + Flank : Crest + Flank * Math.Acos(2 * height / Height - 1) / Math.PI;

    /// <summary>How far the hill reaches from its ridge: its crest and its flank.</summary>
    [JsonIgnore]
    public double Reach => Crest + Flank;
}

/// <summary>A named place (#2515): Tab finds it in the game, as it finds the signals.</summary>
public sealed class DesignPlace
{
    public string Id { get; set; } = "";
    public DesignPoint At { get; set; }
    /// <summary>What is there, for a reader of the design.</summary>
    public string? Note { get; set; }
}

/// <summary>A tram stop (one point per stop, as swissTLM3D gives it); its signs stand by the tracks it serves.</summary>
public sealed class DesignTramStop
{
    public string Id { get; set; } = "";
    /// <summary>The stop's name on its sign; null = its id.</summary>
    public string? Name { get; set; }
    public DesignPoint At { get; set; }
}

/// <summary>
/// A bus stop (#2514): where the buses' fronts stop on their route, <see cref="Toward"/> the way they drive on, its platform on
/// their right (<see cref="Side"/> 1) or left (-1). RoadGen stands its totem, shelter or bench on that kerb and keeps the kerb
/// clear of parking round it, as for a timetabled line's stop.
/// </summary>
public sealed class DesignBusStop
{
    public string Id { get; set; } = "";
    /// <summary>The stop's name; null = its id.</summary>
    public string? Name { get; set; }
    public DesignPoint At { get; set; }
    /// <summary>A point the buses drive toward from <see cref="At"/>.</summary>
    public DesignPoint Toward { get; set; }
    public int Side { get; set; } = 1;
}

/// <summary>A box building: an axis-aligned footprint (south-west and north-east corners) and a height; streets stop at its walls.</summary>
public sealed class DesignBuilding
{
    public string Id { get; set; } = "";
    public DesignPoint Min { get; set; }
    public DesignPoint Max { get; set; }
    public double Height { get; set; } = 9;
    /// <summary>
    /// What it is used for (#2374): <c>commercial</c> (shops, offices, restaurants), <c>civic</c> (a school, a hospital) or
    /// <c>house</c>; null = flats. A bike corral wants a commercial or civic building near its bay.
    /// </summary>
    public string? Use { get; set; }
}

/// <summary>
/// A km tile of the area (east and north from its south-west tile, 0-based) in a canton's zone (<c>GE</c>, <c>VD</c>, <c>BL</c>,
/// <c>BE</c>), or under another rules profile than the design's (#2482, <see cref="Rules"/>: the test region's Ontario zone).
/// </summary>
public sealed class DesignZone
{
    public int TileE { get; set; }
    public int TileN { get; set; }
    /// <summary>The canton's two letters; empty in a zone that only sets <see cref="Rules"/>.</summary>
    public string Canton { get; set; } = "";
    /// <summary>The rules profile the tile is built under (#2482, <see cref="RulesProfile.Name"/>); null = the design's <see cref="RoadDesign.Rules"/>.</summary>
    public string? Rules { get; set; }
}

/// <summary>A point, metres (east, north); JSON <c>[e, n]</c>.</summary>
[JsonConverter(typeof(DesignPointConverter))]
public readonly record struct DesignPoint(double E, double N)
{
    public static implicit operator DesignPoint((double E, double N) p) => new(p.E, p.N);
    public (double E, double N) Tuple => (E, N);
}
