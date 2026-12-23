namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// What a way is paved with, for the overlay's <c>surface</c> column (#2282): OSM's <c>surface</c> tag folded into the three
/// grounds a street is drawn with. Pure: linked into the unit tests.
/// </summary>
public static class OsmSurface
{
    /// <summary>The tags read: the surface, and the older <c>surface:middle</c> some ways carry instead.</summary>
    public static readonly string[] Keys = ["surface", "surface:middle"];

    /// <summary>
    /// The overlay's <c>surface</c> value: <c>sett</c> for setts and cobbles (<c>sett</c>, <c>cobblestone</c>,
    /// <c>unhewn_cobblestone</c>, <c>cobblestone:flattened</c>), <c>paving</c> for slabs and blocks (<c>paving_stones</c> and
    /// its subtypes, <c>concrete:plates</c>, <c>bricks</c>, <c>stone</c>), <c>asphalt</c> for asphalt (and <c>chipseal</c>),
    /// empty for anything else: concrete, gravel, grass and the unknown keep what the tile's own rules decide.
    /// </summary>
    public static string Of(Dictionary<string, string> t)
    {
        string v = t.GetValueOrDefault("surface") ?? t.GetValueOrDefault("surface:middle") ?? "";
        // "a;b" lists the main surface first
        int semi = v.IndexOf(';');
        if (semi >= 0) v = v[..semi];
        v = v.Trim().ToLowerInvariant();
        return v switch
        {
            "sett" or "cobblestone" or "unhewn_cobblestone" or "cobblestone:flattened" or "pebblestone" => "sett",
            "paving_stones" or "concrete:plates" or "bricks" or "brick" or "stone" or "tiles" => "paving",
            _ when v.StartsWith("paving_stones:", StringComparison.Ordinal) => "paving",
            "asphalt" or "chipseal" => "asphalt",
            _ => "",
        };
    }
}
