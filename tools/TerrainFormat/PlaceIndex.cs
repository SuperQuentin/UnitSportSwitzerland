using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnitSport.Terrain.Format;

public enum PlaceKind
{
    Town = 0,
    Summit = 1,
    Pass = 2,
}

/// <summary>A place you can teleport to, with terrain confirmed present.</summary>
public sealed class Place
{
    public required string Name { get; set; }
    public required string Canton { get; set; }

    /// <summary>LV95 coordinates of the built-up core, not the municipal centroid.</summary>
    public double E { get; set; }
    public double N { get; set; }

    /// <summary>The LV95 coordinates as one value, for callers that deconstruct them (the flat-LV95 ratchet counts the member reads).</summary>
    [JsonIgnore]
    public (double E, double N) Lv95 => (E, N);

    /// <summary>Building count, used to rank search results by size.</summary>
    public int Buildings { get; set; }

    public PlaceKind Kind { get; set; } = PlaceKind.Town;

    /// <summary>Metres above sea level. Zero for towns, whose height comes from the terrain.</summary>
    public int Elevation { get; set; }

    /// <summary>The place on the Earth, on its ground (#1507: a cube region's copy; null in the LV95 build's file).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GeoPoint? Geo { get; set; }

    /// <summary>
    /// What search ranks by, so a peak is ordered among peaks by height and a town among towns
    /// by size. Without this every summit would sort below the smallest hamlet, since a mountain
    /// has no buildings.
    /// </summary>
    [JsonIgnore]
    public int Rank => Kind == PlaceKind.Town ? Buildings : Elevation;

    [JsonIgnore]
    public TileId Tile => TileId.FromLv95(E, N);
}

/// <summary>
/// Searchable list of places covered by the imported tiles, written next to the chunks.
/// </summary>
public sealed class PlaceIndex
{
    public List<Place> Places { get; set; } = new();

    public const string FileName = "places.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        TypeInfoResolver = TerrainJsonContext.Default,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    public string ToJson() => JsonSerializer.Serialize(this, TerrainJson.Info<PlaceIndex>(Options));

    /// <summary>
    /// Adds another index's places this one lacks (#2229, #2236: a region's own <c>places.json</c>, London's, over the chunk
    /// folder's Swiss towns). A place with the same name within 50 m is the same one (a Swiss cube region repeats the LV95
    /// build's towns). Returns how many were added.
    /// </summary>
    public int Merge(PlaceIndex other)
    {
        var have = Places.Select(p => (p.Name, (long)Math.Round(p.E / 50), (long)Math.Round(p.N / 50))).ToHashSet();
        int added = 0;
        foreach (var p in other.Places)
            if (have.Add((p.Name, (long)Math.Round(p.E / 50), (long)Math.Round(p.N / 50)))) { Places.Add(p); added++; }
        return added;
    }

    /// <summary>
    /// The places of a copy's data (#2236): the chunk folder's file, then each leaf region's (<see cref="RegionFolders"/>),
    /// merged; a region folder that is the chunk folder is read once. Null when no folder holds one. <paramref name="added"/>:
    /// how many came from the regions, beyond the chunk folder's (0: the chunk folder's file is the whole index).
    /// </summary>
    public static PlaceIndex? Gather(string chunkDir, IEnumerable<string> regionDirs, out int added, Action<string, Exception>? onError = null)
    {
        added = 0;
        PlaceIndex? index = Read(chunkDir, onError);
        string chunkFull = Full(chunkDir);
        foreach (var dir in regionDirs)
        {
            if (Full(dir) == chunkFull || Read(dir, onError) is not { } region) continue;
            if (index is null) { index = region; added += region.Places.Count; }
            else added += index.Merge(region);
        }
        return index;

        static string Full(string d) => string.IsNullOrEmpty(d) ? "" : Path.GetFullPath(d).TrimEnd('/', '\\');
    }

    private static PlaceIndex? Read(string dir, Action<string, Exception>? onError)
    {
        if (string.IsNullOrEmpty(dir)) return null;
        string path = Path.Combine(dir, FileName);
        if (!File.Exists(path)) return null;
        try { return FromJson(File.ReadAllText(path)); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { onError?.Invoke(path, e); return null; }
    }

    public static PlaceIndex FromJson(string json) =>
        JsonSerializer.Deserialize(json, TerrainJson.Info<PlaceIndex>(Options)) ?? new PlaceIndex();

    /// <summary>
    /// Ranks matches: names starting with the query first, then by size. Typing "sion"
    /// should offer Sion before Sionne, and a city before a hamlet.
    /// </summary>
    public List<Place> Search(string query, int limit = 12)
    {
        if (string.IsNullOrWhiteSpace(query))
            return Places.OrderByDescending(p => p.Rank).Take(limit).ToList();

        string q = Normalize(query);
        return Places
            .Select(p => (Place: p, Key: Normalize(p.Name)))
            .Where(x => x.Key.Contains(q, StringComparison.Ordinal))
            .OrderBy(x => x.Key.StartsWith(q, StringComparison.Ordinal) ? 0 : 1)
            .ThenByDescending(x => x.Place.Rank)
            .Take(limit)
            .Select(x => x.Place)
            .ToList();
    }

    /// <summary>Lowercase and strip accents, so "Genève" matches a typed "geneve".</summary>
    public static string Normalize(string s)
    {
        var decomposed = s.Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)
                != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }
}
