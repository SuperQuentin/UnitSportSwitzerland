namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Which cantons' official cadastral survey may be read (#3565): an allowlist, after the "publication_data"
/// status of the AV topic in geodienste.ch/info/services.json on 2027-01-01 (docs/notes/tools/cadastre-cover.md).
/// A canton not listed is refused.
/// </summary>
public static class CantonPolicy
{
    // "Frei erhältlich"; VS publishes some communes only
    private static readonly HashSet<string> Free = new(StringComparer.Ordinal)
        { "AG", "AI", "AR", "BE", "BL", "BS", "FR", "GE", "GL", "GR", "SG", "SH", "SO", "SZ", "TG", "TI", "UR", "VS", "ZG", "ZH" };

    // "Freigabe erforderlich"
    private static readonly Dictionary<string, string> Refused = new(StringComparer.Ordinal)
    {
        ["JU"] = "canton JU requires its approval: ask the canton's survey office for the data and its permission",
        ["LU"] = "canton LU requires its approval: ask the canton's survey office for a contract",
        ["NE"] = "canton NE requires its approval and a paid contract: ask the canton's geodata service (SITN)",
        ["NW"] = "canton NW requires its approval: ask the canton's survey office for a contract",
        ["OW"] = "canton OW requires its approval: ask the canton's survey office for permission",
        ["VD"] = "canton VD requires its approval: order the data at viageo.ch and follow the canton's terms of use",
    };

    public const string RedistributionReminder =
        "Built tiles sent to players may be a redistribution of the canton's data: read the canton's terms first.";

    /// <summary>
    /// Whether <paramref name="canton"/> (two letters, any case) may be read. Then <paramref name="text"/> is the
    /// attribution line for the region's manifest sources (a generic one, not a canton's own wording), else why not.
    /// </summary>
    public static bool TryAllow(string? canton, out string text)
    {
        string code = (canton ?? "").Trim().ToUpperInvariant();
        if (Free.Contains(code))
        {
            text = $"source: official cadastral survey, canton {code}";
            return true;
        }
        text = Refused.TryGetValue(code, out var why) ? why
            : "unknown canton code: give the two-letter code of the canton the file comes from, such as GE or VS";
        return false;
    }
}
