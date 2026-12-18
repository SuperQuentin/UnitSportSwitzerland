namespace UnitSport.Terrain.Format;

/// <summary>The language a place's street writing is in: shop fronts first (#2367).</summary>
public enum StreetLanguage : byte { German, French, Italian, English }

/// <summary>
/// How a rules profile picks its street language (#2367): one language for the whole profile (Ontario's English; a Quebec
/// profile would say French), or Switzerland's language regions by position.
/// </summary>
/// <param name="Only">The one language; null reads the Swiss language regions (<see cref="Regions"/>).</param>
public sealed record SpeechRule(StreetLanguage? Only)
{
    /// <summary>Switzerland: French, Italian or German by region.</summary>
    public static readonly SpeechRule SwissRegions = new((StreetLanguage?)null);

    /// <summary>One language everywhere the profile holds.</summary>
    public static SpeechRule Everywhere(StreetLanguage language) => new(language);

    /// <summary>The language at an LV95 point (the notation every caller already has; a non-Swiss profile ignores it).</summary>
    public StreetLanguage At(double e, double n) => Only ?? Regions(e, n);

    /// <summary>
    /// Switzerland's language regions, the rule the venues' radio uses (<c>VenueMusic.RegionOf</c>): Romandie west of about
    /// E 2'570'000, Ticino and the Italian valleys south of N 1'170'000 east of E 2'680'000, German elsewhere.
    /// </summary>
    public static StreetLanguage Regions(double e, double n) =>
        e < 2_570_000 ? StreetLanguage.French : n < 1_170_000 && e > 2_680_000 ? StreetLanguage.Italian : StreetLanguage.German;
}
