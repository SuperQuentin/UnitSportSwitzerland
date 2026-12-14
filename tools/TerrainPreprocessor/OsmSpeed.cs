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
}
