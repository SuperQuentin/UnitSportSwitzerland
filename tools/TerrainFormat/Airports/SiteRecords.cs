using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>Where a record of an <see cref="AirportSite"/> comes from (#2580): the debug view colours it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Provenance>))]
public enum Provenance
{
    /// <summary>In the open data (OpenStreetMap, swissTLM3D). Single fields the rules filled in are in <see cref="SiteRecord.InferredFields"/>.</summary>
    Mapped,
    /// <summary>Made by a rule, from what is mapped round it.</summary>
    Inferred,
}

/// <summary>
/// A point of an airport's plan: metres east (X) and north (Y, true north) of <see cref="AirportSite.Origin"/>, on the plane
/// touching the Earth there (over an airport's few kilometres a plane distance is a ground distance to a millimetre).
/// Written as <c>[x,y]</c>, to the centimetre.
/// </summary>
[JsonConverter(typeof(SitePointConverter))]
public readonly record struct SitePoint(double X, double Y)
{
    public static SitePoint operator +(SitePoint a, SitePoint b) => new(a.X + b.X, a.Y + b.Y);
    public static SitePoint operator -(SitePoint a, SitePoint b) => new(a.X - b.X, a.Y - b.Y);
    public static SitePoint operator *(SitePoint a, double k) => new(a.X * k, a.Y * k);

    [JsonIgnore] public double Length => Math.Sqrt(X * X + Y * Y);

    public double DistanceTo(SitePoint o) => (this - o).Length;

    /// <summary>The unit vector of a heading (degrees clockwise from true north).</summary>
    public static SitePoint Dir(double headingDeg)
    {
        double r = headingDeg * Math.PI / 180;
        return new(Math.Sin(r), Math.Cos(r));
    }

    /// <summary>The heading from here to a point, degrees clockwise from true north, 0..360.</summary>
    public double HeadingTo(SitePoint o)
    {
        double h = Math.Atan2(o.X - X, o.Y - Y) * 180 / Math.PI;
        return h < 0 ? h + 360 : h;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X:F2}, {Y:F2})");
}

internal sealed class SitePointConverter : JsonConverter<SitePoint>
{
    public override SitePoint Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("a site point is [x,y]");
        reader.Read();
        double x = reader.GetDouble();
        reader.Read();
        double y = reader.GetDouble();
        reader.Read();
        if (reader.TokenType != JsonTokenType.EndArray) throw new JsonException("a site point is [x,y]");
        return new(x, y);
    }

    public override void Write(Utf8JsonWriter writer, SitePoint p, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(Math.Round(p.X, 2) + 0.0);   // + 0.0: never "-0"
        writer.WriteNumberValue(Math.Round(p.Y, 2) + 0.0);
        writer.WriteEndArray();
    }
}

/// <summary>A closed area with its holes. Rings are open (the first point is not repeated); the outer one runs anticlockwise, holes clockwise.</summary>
public sealed class SiteArea
{
    public List<SitePoint> Outer { get; set; } = new();
    public List<List<SitePoint>> Holes { get; set; } = new();
}

/// <summary>What every record of a site has.</summary>
public abstract class SiteRecord
{
    /// <summary>Unique in its list and stable: from the ref, else from the source element or the place in a deterministic order.</summary>
    public string Id { get; set; } = "";
    /// <summary>The name people read ("A4", "09/27", "7"); empty when it has none.</summary>
    public string Ref { get; set; } = "";
    public Provenance Provenance { get; set; }
    /// <summary>Fields of a mapped record the rules filled in, by property name (<c>nameof</c>): a runway drawn without its width.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? InferredFields { get; set; }
    /// <summary>The source element ("way/123", "node/5"), empty when inferred.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Source { get; set; }

    /// <summary>Whether a field came from a rule: the record's own provenance, or the field's.</summary>
    public bool IsInferred(string field) => Provenance == Provenance.Inferred || InferredFields?.Contains(field) == true;

    /// <summary>Notes that a rule filled a field in.</summary>
    public void MarkInferred(string field)
    {
        InferredFields ??= new();
        if (!InferredFields.Contains(field)) InferredFields.Add(field);
    }
}

// ---- runways ------------------------------------------------------------------------------------

[JsonConverter(typeof(JsonStringEnumConverter<SiteSurface>))]
public enum SiteSurface { Paved, Grass, Gravel }

/// <summary>What a runway's markings and lights are for (ICAO Annex 14).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RunwayApproach>))]
public enum RunwayApproach { Visual, NonPrecision, Precision }

/// <summary>One end of a runway.</summary>
public sealed class RunwayEnd
{
    /// <summary>The designator painted at this end ("09", "15L"): the one read when landing over it.</summary>
    public string Designator { get; set; } = "";
    /// <summary>The end of the runway's pavement on the centreline.</summary>
    public SitePoint At { get; set; }
    /// <summary>Where landing begins: <see cref="At"/>, or further in when the threshold is displaced.</summary>
    public SitePoint Threshold { get; set; }
    /// <summary>The direction of a landing or take-off from this end, degrees from true north.</summary>
    public double Heading { get; set; }
    /// <summary>The ground there, m above <see cref="AirportSite.Origin"/>'s height; NaN unknown.</summary>
    public double Ground { get; set; } = double.NaN;
}

public sealed class SiteRunway : SiteRecord
{
    public RunwayEnd A { get; set; } = new();
    public RunwayEnd B { get; set; } = new();
    public double Width { get; set; }
    public SiteSurface Surface { get; set; }
    /// <summary>ICAO code number, 1..4, from the length.</summary>
    public int CodeNumber { get; set; }
    public RunwayApproach Approach { get; set; }

    [JsonIgnore] public double Length => A.At.DistanceTo(B.At);
}

// ---- the taxi graph -----------------------------------------------------------------------------

[JsonConverter(typeof(JsonStringEnumConverter<TaxiNodeKind>))]
public enum TaxiNodeKind
{
    /// <summary>A junction, or an end of a taxiway.</summary>
    Point,
    /// <summary>A holding position before a runway: <see cref="TaxiNode.Runway"/>.</summary>
    Hold,
    /// <summary>A holding position further back, for low-visibility (ILS) operations: <see cref="TaxiNode.Runway"/>.</summary>
    HoldIls,
    /// <summary>A holding position between taxiways, away from any runway.</summary>
    HoldTaxi,
    /// <summary>On a runway's centreline, where a taxiway meets it: <see cref="TaxiNode.Runway"/>.</summary>
    Runway,
    /// <summary>The nose stop of a stand: <see cref="TaxiNode.Stand"/>.</summary>
    Stand,
}

/// <summary>A node of the taxi graph; its index in <see cref="TaxiGraph.Nodes"/> is what edges and records name.</summary>
public sealed class TaxiNode
{
    public SitePoint At { get; set; }
    public TaxiNodeKind Kind { get; set; }
    public Provenance Provenance { get; set; }
    /// <summary>The runway's id (<see cref="TaxiNodeKind.Hold"/>, <see cref="TaxiNodeKind.Runway"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Runway { get; set; }
    /// <summary>The stand's id (<see cref="TaxiNodeKind.Stand"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Stand { get; set; }
    /// <summary>A holding position's own ref, when mapped.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Ref { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<TaxiEdgeKind>))]
public enum TaxiEdgeKind
{
    Taxiway,
    /// <summary>Between the stands of an apron.</summary>
    Taxilane,
    /// <summary>From a taxiway or taxilane to a stand's nose stop.</summary>
    LeadIn,
    /// <summary>Along a runway's centreline (backtrack, roll-out).</summary>
    Runway,
}

/// <summary>A stretch between two nodes, usable both ways unless <see cref="OneWay"/> (A to B).</summary>
public sealed class TaxiEdge
{
    public int A { get; set; }
    public int B { get; set; }
    /// <summary>The points between the two nodes, from A to B; empty for a straight stretch.</summary>
    public List<SitePoint> Via { get; set; } = new();
    public TaxiEdgeKind Kind { get; set; }
    public string Ref { get; set; } = "";
    /// <summary>The largest aircraft it takes, by ICAO code letter.</summary>
    public AircraftCode Code { get; set; }
    /// <summary>The pavement's width, m.</summary>
    public double Width { get; set; }
    public bool OneWay { get; set; }
    public Provenance Provenance { get; set; }
    /// <summary>Whether <see cref="Width"/> and <see cref="Code"/> are a rule's though the line is mapped.</summary>
    public bool WidthInferred { get; set; }
}

/// <summary>ICAO aerodrome reference code letter: wingspan under 15, 24, 36, 52, 65, 80 m.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AircraftCode>))]
public enum AircraftCode { A, B, C, D, E, F }

/// <summary>Everything an aircraft may roll on: taxiways, taxilanes, stands' lead-ins, runways, joined at nodes.</summary>
public sealed class TaxiGraph
{
    public List<TaxiNode> Nodes { get; set; } = new();
    public List<TaxiEdge> Edges { get; set; } = new();
}

// ---- stands, gates, bridges, aprons -------------------------------------------------------------

[JsonConverter(typeof(JsonStringEnumConverter<StandKind>))]
public enum StandKind
{
    /// <summary>At a terminal's wall: boarded from a gate, by a bridge or on foot.</summary>
    Contact,
    /// <summary>Away from it: boarded by bus or on foot over the apron.</summary>
    Remote,
}

[JsonConverter(typeof(JsonStringEnumConverter<ApronUse>))]
public enum ApronUse { Passenger, Cargo, General, Maintenance }

public sealed class SiteStand : SiteRecord
{
    /// <summary>Where the nose wheel stops.</summary>
    public SitePoint At { get; set; }
    /// <summary>The nose's heading, degrees from true north.</summary>
    public double Heading { get; set; }
    /// <summary>The largest aircraft it takes.</summary>
    public AircraftCode Size { get; set; }
    public StandKind Kind { get; set; }
    public ApronUse Use { get; set; }
    /// <summary>The apron's id, null when it lies on none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Apron { get; set; }
    /// <summary>The terminal's id a contact stand stands at.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Terminal { get; set; }
    /// <summary>The ids of the stands that cannot be used while an aircraft of this one's size stands here (overlapping positions).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<string>? Excludes { get; set; }
    /// <summary>Its node in the taxi graph.</summary>
    public int Node { get; set; } = -1;
    /// <summary>The ground there, m above the origin's height; NaN unknown.</summary>
    public double Ground { get; set; } = double.NaN;
}

public sealed class SiteGate : SiteRecord
{
    /// <summary>On the terminal's wall (a gate mapped inside is moved to the wall nearest its stand).</summary>
    public SitePoint At { get; set; }
    /// <summary>Out of the wall, toward the apron, degrees from true north.</summary>
    public double Facing { get; set; }
    /// <summary>The terminal's id.</summary>
    public string Terminal { get; set; } = "";
    /// <summary>The stand's id it boards on foot or by bridge; null for a bus gate.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Stand { get; set; }
    /// <summary>The floor it is on, as OSM's <c>level</c> (0 the ground floor).</summary>
    public double Level { get; set; }
}

public sealed class SiteJetBridge : SiteRecord
{
    /// <summary>Where it leaves the building.</summary>
    public SitePoint Root { get; set; }
    /// <summary>The line it is mapped along, from the root to its cab; empty when inferred.</summary>
    public List<SitePoint> Line { get; set; } = new();
    /// <summary>The stand's id it serves.</summary>
    public string Stand { get; set; } = "";
    /// <summary>The gate's id it leaves from, null when none is known.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Gate { get; set; }
}

public sealed class SiteApron : SiteRecord
{
    public SiteArea Area { get; set; } = new();
    public ApronUse Use { get; set; }
}

// ---- buildings and landside ---------------------------------------------------------------------

public sealed class SiteTerminal : SiteRecord
{
    public string Name { get; set; } = "";
    public SiteArea Outline { get; set; } = new();
    /// <summary>The ground it stands on, m above the origin's height (its lowest point round the outline); NaN unknown.</summary>
    public double Base { get; set; } = double.NaN;
    /// <summary>The roof above <see cref="Base"/>, m.</summary>
    public double Height { get; set; }
    /// <summary>
    /// The ground round the outline, m above the origin's height, at each of <see cref="SiteLevels.Points"/>; empty unknown.
    /// </summary>
    public List<double> Round { get; set; } = new();
    /// <summary>Floors above ground.</summary>
    public int Levels { get; set; } = 1;
    /// <summary>Floors below ground.</summary>
    public int LevelsBelow { get; set; }
    public List<SitePoi> Pois { get; set; } = new();
}

/// <summary>Something mapped inside a terminal (check-in, security, a shop, an escalator).</summary>
public sealed class SitePoi : SiteRecord
{
    public SitePoint At { get; set; }
    /// <summary>The OSM tag that says what it is, "key=value" ("shop=duty_free", "aeroway=check-in").</summary>
    public string Tag { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The floors it is on, as OSM's <c>level</c>; empty when not said.</summary>
    public List<double> Levels { get; set; } = new();
}

[JsonConverter(typeof(JsonStringEnumConverter<BuildingRole>))]
public enum BuildingRole { Tower, FireStation, Hangar, Cargo, Other }

/// <summary>Another building of the airport.</summary>
public sealed class SiteBuilding : SiteRecord
{
    public BuildingRole Role { get; set; }
    public string Name { get; set; } = "";
    public SiteArea Outline { get; set; } = new();
    public double Base { get; set; } = double.NaN;
    public double Height { get; set; }
}

/// <summary>The road along a terminal's landside, where passengers are set down.</summary>
public sealed class SiteKerb : SiteRecord
{
    /// <summary>The stretch along the terminal, in the direction of traffic.</summary>
    public List<SitePoint> Line { get; set; } = new();
    public string Terminal { get; set; } = "";
    /// <summary>0 on the ground, 1 on a departures ramp above it.</summary>
    public int Layer { get; set; }
    /// <summary>The ground under it (its middle height), m above the origin's; NaN unknown.</summary>
    public double Ground { get; set; } = double.NaN;
    /// <summary>The street itself where it is an upper one, m above the origin's, found as the region is read; NaN where no street lies there on a deck.</summary>
    public double Up { get; set; } = double.NaN;
}

public sealed class SiteCarPark : SiteRecord
{
    public string Name { get; set; } = "";
    public SiteArea Area { get; set; } = new();
    /// <summary>Places; 0 unknown.</summary>
    public int Capacity { get; set; }
    /// <summary>Floors: 1 for an open surface.</summary>
    public int Levels { get; set; } = 1;
    public bool Underground { get; set; }
    /// <summary>1 and more: on a deck or a roof, over what is below.</summary>
    public int Layer { get; set; }
    /// <summary>For staff or permit holders, not passengers.</summary>
    public bool Private { get; set; }
    /// <summary>The open house one drives into where it has several floors, found as the region is read (#3398); null where none is built.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public SiteParkHouse? House { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<LandsideStopKind>))]
public enum LandsideStopKind { Bus, Tram, Station, StationEntrance, TaxiRank }

public sealed class SiteStop : SiteRecord
{
    public LandsideStopKind Kind { get; set; }
    public string Name { get; set; } = "";
    public SitePoint At { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<SiteCoverKind>))]
public enum SiteCoverKind
{
    /// <summary>A deck that carries streets.</summary>
    Deck,
    /// <summary>A roof on posts, nothing under it but what is mapped there.</summary>
    Roof,
    /// <summary>A real building that stands in a deck or a roof.</summary>
    House,
}

/// <summary>What is mapped over or in the streets before a terminal (#3192): a survey has it all as one closed building. <see cref="Forecourts"/> reads it.</summary>
public sealed class SiteCover : SiteRecord
{
    public SiteCoverKind Kind { get; set; }
    public SiteArea Area { get; set; } = new();
    public int Layer { get; set; }
    /// <summary>Its top over the ground as mapped, m; NaN unknown.</summary>
    public double Top { get; set; } = double.NaN;
}

public sealed class SiteLandside
{
    public List<SiteKerb> Kerbs { get; set; } = new();
    public List<SiteCarPark> CarParks { get; set; } = new();
    public List<SiteStop> Stops { get; set; } = new();
    /// <summary>Decks, canopies and the houses in them (#3192); empty in a file from before.</summary>
    public List<SiteCover> Covers { get; set; } = new();
    /// <summary>Streets to the kerb laid lower than the roads have them, found as the region is read (<see cref="StreetGrades"/>).</summary>
    public List<SiteLane> Lanes { get; set; } = new();
    /// <summary>Streets carried over those (<see cref="LaneDecks"/>).</summary>
    public List<SiteDeck> Decks { get; set; } = new();
    /// <summary>Two streets on top of each other before a terminal, found as the region is read (<see cref="Forecourts"/>).</summary>
    public List<SiteForecourt> Forecourts { get; set; } = new();
    /// <summary>The bays of the open car parks nothing else marks, found as the region is read (<see cref="OpenParks"/>, #3266).</summary>
    public List<SiteParkLot> Lots { get; set; } = new();
}
