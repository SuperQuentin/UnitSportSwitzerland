using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// An airport's whole network from open data (#2580, <c>docs/plans/airports.md</c> phase 1): runways, the taxi graph with its
/// holding points, every stand, gates, jet bridges, aprons, terminals, the landside, tower, fire station and hangars. One
/// file per airport, <c>airport_site_&lt;code&gt;.json</c> (<see cref="FileNameFor"/>) in its region's folder, written by the
/// preprocessor's <c>--airport-sites</c> pass; a fixture course makes its own. Every record knows its <see cref="Provenance"/>.
///
/// <para>
/// <b>Positions</b> are metres east and north (true) of <see cref="Origin"/>, so the plan is the same whatever grid the ground was
/// built in: <see cref="ToGeo"/> and <see cref="FromGeo"/> go to the Earth and back. <b>Headings</b> are degrees clockwise from true
/// north. <b>Heights</b> are ellipsoidal metres above <see cref="Origin"/>'s own.
/// </para>
/// <para>
/// The parked aircraft of #422 keep their own small file (<see cref="AirportIndex"/>). Derived from OpenStreetMap: ODbL, see
/// <see cref="Attribution"/>. Not the same as <c>AirportStand</c>: that is a chosen parked aircraft, <see cref="SiteStand"/> a place for one.
/// </para>
/// </summary>
public sealed class AirportSite
{
    /// <summary>Raised when a reader of the last version would misread the file; a field added with a default does not raise it.</summary>
    public const int CurrentVersion = 1;

    public const string FilePrefix = "airport_site_";

    public int Version { get; set; } = CurrentVersion;
    /// <summary>ICAO code ("CYXU"), else IATA, else a slug of the name.</summary>
    public string Code { get; set; } = "";
    /// <summary>IATA code ("YXU"), empty when unknown.</summary>
    public string Iata { get; set; } = "";
    public string Name { get; set; } = "";
    public string Attribution { get; set; } = "";
    public GeoPoint Origin { get; set; }

    /// <summary>The aerodrome's boundary; empty when not mapped.</summary>
    public SiteArea Boundary { get; set; } = new();
    public List<SiteRunway> Runways { get; set; } = new();
    public TaxiGraph Taxi { get; set; } = new();
    public List<SiteStand> Stands { get; set; } = new();
    public List<SiteGate> Gates { get; set; } = new();
    public List<SiteJetBridge> JetBridges { get; set; } = new();
    public List<SiteApron> Aprons { get; set; } = new();
    public List<SiteTerminal> Terminals { get; set; } = new();
    /// <summary>Tower, fire station, hangars, cargo sheds.</summary>
    public List<SiteBuilding> Buildings { get; set; } = new();
    public SiteLandside Landside { get; set; } = new();

    // ---- the Earth ------------------------------------------------------------------------------

    /// <summary>A plan point on the Earth, <paramref name="height"/> metres above the origin's height.</summary>
    public GeoPoint ToGeo(SitePoint p, double height = 0)
    {
        var g = Ellipsoid.Wgs84.ToGeodetic(Frame().ToEcef(p.X, 0, -p.Y));
        return new(g.LatDeg, g.LonDeg, Origin.H + height);
    }

    /// <summary>A place on the Earth in the plan (its height does not matter).</summary>
    public SitePoint FromGeo(double latDeg, double lonDeg)
    {
        var (x, _, z) = Frame().ToLocal(Ellipsoid.Wgs84.ToEcef(new Geodetic(latDeg, lonDeg, Origin.H)));
        return new(x, -z);
    }

    /// <summary>The plane's frame at the origin; for many points keep it.</summary>
    public EnuFrame Frame() => new(new Geodetic(Origin.Lat, Origin.Lon, Origin.H));

    // ---- the file -------------------------------------------------------------------------------

    /// <summary>The site's file in a region folder.</summary>
    public static string FileNameFor(string code) => $"{FilePrefix}{code}.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = TerrainJsonContext.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public string ToJson() => JsonSerializer.Serialize(this, TerrainJson.Info<AirportSite>(Options));

    /// <summary>Reads a site; a file of a later version is refused (<see cref="InvalidDataException"/>), never half read.</summary>
    public static AirportSite FromJson(string json)
    {
        var site = JsonSerializer.Deserialize(json, TerrainJson.Info<AirportSite>(Options))
            ?? throw new InvalidDataException("an empty airport site");
        if (site.Version is < 1 or > CurrentVersion)
            throw new InvalidDataException($"airport site {site.Code}: version {site.Version}, this build reads 1 to {CurrentVersion}");
        return site;
    }

    public void Save(string folder) => File.WriteAllText(Path.Combine(folder, FileNameFor(Code)), ToJson());

    /// <summary>The site files of a region folder, in name order (ordinal).</summary>
    public static IReadOnlyList<string> FilesIn(string folder)
    {
        if (!Directory.Exists(folder)) return [];
        var files = Directory.GetFiles(folder, FilePrefix + "*.json");
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }
}
