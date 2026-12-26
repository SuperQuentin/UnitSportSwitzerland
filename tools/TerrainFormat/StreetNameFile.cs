namespace UnitSport.Terrain.Format;

/// <summary>
/// <c>street_names.tsv</c> (#2771), beside the OSM overlay: the official street name of each swissTLM3D line by its uuid. Written by
/// the preprocessor's <c>--cube-sources</c>, read by the road network stage.
/// </summary>
public static class StreetNameFile
{
    public const string FileName = "street_names.tsv";

    /// <summary>The names by uuid, or null when the file is not there (a region whose names were never looked up).</summary>
    public static Dictionary<string, string>? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadLines(path)) : null;

    public static Dictionary<string, string> Parse(IEnumerable<string> lines)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            if (line.StartsWith('#') || line.StartsWith("uuid\t", StringComparison.Ordinal)) continue;
            int tab = line.IndexOf('\t');
            if (tab > 0 && tab + 1 < line.Length) names[line[..tab]] = line[(tab + 1)..];
        }
        return names;
    }
}
