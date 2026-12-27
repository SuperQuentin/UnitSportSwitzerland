using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>OSM <c>maxspeed</c> values for the overlay (#711). Pure: linked into the unit tests.</summary>
public static class OsmSpeed
{
    /// <summary>
    /// A <c>maxspeed</c> as km/h text: a number, <c>N mph</c>, or Switzerland's implicit limits (<c>CH:urban</c> 50,
    /// <c>CH:rural</c> 80, <c>CH:trunk</c> 100, <c>CH:motorway</c> 120, <c>walk</c> 10); empty for anything else
    /// (<c>none</c>, <c>signals</c>, unknown) and for values outside 1..199.
    /// <para>
    /// Ontario's (#2217), from the Highway Traffic Act s. 128(1): 50 km/h in a local municipality or a built-up area
    /// (<c>CA:ON:urban</c>, and OSM's national <c>CA:urban</c>), 80 km/h elsewhere (<c>CA:ON:rural</c>, <c>CA:rural</c>).
    /// A 400-series highway's 100 is posted (HTA s. 128(2), Reg. 619), so OSM tags it as a number; a motorway with no
    /// value is given its profile's by <see cref="Default"/>.
    /// </para>
    /// </summary>
    public static string Kmh(string? v)
    {
        v = v?.Trim();
        if (string.IsNullOrEmpty(v)) return "";
        int? kmh = v switch
        {
            "walk" or "CH:walk" => 10,
            // Canada's national values (no profile of their own): the HTA's, as Ontario's
            "CA:urban" => 50, "CA:rural" => 80,
            // a profile's implicit values, from its row (CH:urban 50, CH:motorway 120, CA:ON:rural 80, ...)
            _ when RulesProfile.ImplicitSpeed(v) is { } implicitKmh => implicitKmh,
            _ when v.EndsWith(" mph", StringComparison.Ordinal) && double.TryParse(v[..^4], NumberStyles.Float, CultureInfo.InvariantCulture, out double mph)
                => (int)Math.Round(mph * 1.609344),
            _ when double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) => (int)Math.Round(n),
            _ => null,
        };
        return kmh is > 0 and < 200 ? kmh.Value.ToString(CultureInfo.InvariantCulture) : "";
    }

    /// <summary>
    /// The limit of a way OSM gives no number for (#2217), as text like <see cref="Kmh"/>: its <c>maxspeed:type</c>
    /// (<c>CA:ON:urban</c>; <c>sign</c> says nothing), else on a motorway the profile's (<see cref="DefaultSpeeds.Motorway"/>:
    /// Ontario's 400-series 100), else empty: the network stage's class default holds (50 in town, 80 outside).
    /// </summary>
    public static string Default(RulesProfile rules, string? type, string? highway) =>
        Kmh(type) is { Length: > 0 } t ? t : highway == "motorway" ? rules.Speeds.Motorway.ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>The tags <see cref="Zone"/> reads, beside <c>highway</c>.</summary>
    public static readonly string[] ZoneKeys = ["zone:maxspeed", "zone:traffic", "source:maxspeed", "maxspeed:type"];

    /// <summary>
    /// The signed zone of a way (#2523), as the overlay's <c>zone</c> column: <c>20</c> a Begegnungszone (Swiss OSM maps every one
    /// as <c>highway=living_street</c>, or tags <c>zone:maxspeed=CH:20</c>), <c>ped</c> a Fussgängerzone (<c>highway=pedestrian</c>),
    /// <c>30</c> a Tempo-30-Zone (<c>zone:maxspeed=CH:30</c>, the older <c>source:maxspeed</c>/<c>maxspeed:type=CH:zone30</c>),
    /// <c>50</c> the built-up area's general limit (<c>CH:urban</c> in any of those keys or in <c>zone:traffic</c>), empty for none.
    /// A plain <c>maxspeed=30</c> on a residential or unclassified street is taken as a Zone 30: Swiss mappers seldom tag the
    /// zone (403 zone-tagged rows against 13 854 plain 30s on the D: region), and a town street's 30 is a zone unless signed
    /// alone (SSV art. 2a: a 30 limit off the main roads is a zone's; <c>source:maxspeed</c>/<c>maxspeed:type=sign</c> marks
    /// a posted one, which gets no zone sign). On a main road (tertiary and up) a 30 is a posted limit.
    /// </summary>
    public static string Zone(Dictionary<string, string> t)
    {
        string? highway = t.GetValueOrDefault("highway");
        if (highway == "living_street") return "20";
        if (highway == "pedestrian") return "ped";
        string Key(string k) => t.GetValueOrDefault(k)?.Trim().ToLowerInvariant() ?? "";
        foreach (var v in new[] { Key("zone:maxspeed"), Key("source:maxspeed"), Key("maxspeed:type") })
            switch (v)
            {
                case "ch:20" or "ch:zone20" or "ch:living_street": return "20";
                case "ch:30" or "ch:zone30": return "30";
                case "ch:urban" or "ch:50": return "50";
            }
        if (Key("zone:traffic") == "ch:urban") return "50";
        bool posted = Key("source:maxspeed") == "sign" || Key("maxspeed:type") == "sign";
        return !posted && highway is "residential" or "unclassified" && Key("maxspeed") == "30" ? "30" : "";
    }
}
