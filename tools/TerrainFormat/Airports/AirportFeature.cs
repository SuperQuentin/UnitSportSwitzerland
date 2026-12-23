namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// One mapped element of an airport, as OpenStreetMap has it: its tags and its shape on the site's plane. The preprocessor
/// makes them from a PBF, the fixture airport from its own drawing, and <see cref="AirportSiteBuilder"/> reads both alike.
/// </summary>
public sealed class AirportFeature
{
    /// <summary>"way/123", "node/5", "relation/7".</summary>
    public string Source { get; init; } = "";
    public required Dictionary<string, string> Tags { get; init; }
    /// <summary>A node's point, a way's line, or an area's outer ring (first point not repeated).</summary>
    public required List<SitePoint> Points { get; init; }
    public List<List<SitePoint>> Holes { get; init; } = new();
    /// <summary>Whether the points are a ring.</summary>
    public bool Closed { get; init; }

    public string Tag(string key) => Tags.GetValueOrDefault(key) ?? "";
    public bool Is(string key, string value) => Tags.TryGetValue(key, out var v) && v == value;
    public bool IsNode => Points.Count == 1;
    public bool IsLine => Points.Count >= 2 && !Closed;
    public bool IsArea => Closed && Points.Count >= 3;

    public static AirportFeature Node(string source, SitePoint at, params (string Key, string Value)[] tags) =>
        new() { Source = source, Points = [at], Tags = tags.ToDictionary(t => t.Key, t => t.Value) };

    public static AirportFeature Line(string source, IEnumerable<SitePoint> points, params (string Key, string Value)[] tags) =>
        new() { Source = source, Points = points.ToList(), Tags = tags.ToDictionary(t => t.Key, t => t.Value) };

    public static AirportFeature Area(string source, IEnumerable<SitePoint> ring, params (string Key, string Value)[] tags) =>
        new() { Source = source, Points = ring.ToList(), Closed = true, Tags = tags.ToDictionary(t => t.Key, t => t.Value) };
}
