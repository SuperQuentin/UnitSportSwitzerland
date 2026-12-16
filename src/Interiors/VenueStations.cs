using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// Which live station a venue plays (#1244), by its kind and its place's language (#2403, #2433): pure, so tier 0 pins
/// Switzerland's table (<c>VenueStationsTests</c>). Station ids are <see cref="Audio.Live.Stations"/>'.
/// </summary>
public static class VenueStations
{
    /// <summary>
    /// A venue's station by its kind (0: none). In Switzerland a Beiz plays the first channel of its region's language (SRF 1,
    /// La 1ère, Rete Uno) and every other kind its own Swiss or international station. Where the street speaks English
    /// (Ontario), every kind takes one of Radio Paradise's English streams: the main mix, the Rock Mix for pubs and the
    /// arcade, the Mellow Mix for cafés and the cinema lobby.
    /// </summary>
    public static int For(VenueType type, string cuisine, StreetLanguage language)
    {
        if (language == StreetLanguage.English) return English(type);
        string c = cuisine.ToLowerInvariant();
        return type switch
        {
            VenueType.Bowling => 12,                                     // One FM: pop and dance
            VenueType.Arcade => 3,                                       // SRF Virus
            VenueType.Cinema => 8,                                       // Radio Swiss Pop, in the lobby
            VenueType.Restaurant when c.Contains("pizz") || c.Contains("italian") => 6,   // RSI Rete Uno
            VenueType.Restaurant => language switch
            {
                StreetLanguage.French => 4, StreetLanguage.Italian => 6, _ => 1,
            },
            VenueType.Cafe => 9,                                         // Radio Swiss Jazz
            VenueType.FastFood => 11,                                    // Energy Bern
            VenueType.Bar => 14,                                         // Radio Paradise
            VenueType.Pub or VenueType.Biergarten => 2,                  // SRF 3: rock and pop
            VenueType.Nightclub => 5,                                    // Couleur 3
            _ => 0,
        };
    }

    /// <summary>The English-speaking street's stations (#2433): the same moods as the Swiss table, in English.</summary>
    private static int English(VenueType type) => type switch
    {
        VenueType.Pub or VenueType.Biergarten or VenueType.Arcade => 15,     // Radio Paradise Rock Mix
        VenueType.Cafe or VenueType.Cinema => 16,                            // Radio Paradise Mellow Mix
        VenueType.Bowling or VenueType.Restaurant or VenueType.FastFood
            or VenueType.Bar or VenueType.Nightclub => 14,                   // Radio Paradise
        _ => 0,
    };
}
