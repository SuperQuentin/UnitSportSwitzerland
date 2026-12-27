using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The other country a terminal has a sector of (#3027): its ISO code, the language it is signed in there, and the airport's own country. A sector is that country's
/// own small terminal at one end of the building: entrance, check-in, security, gates, belt, for the flights inside that country.
/// </summary>
public sealed record SecondCountry(string Country, StreetLanguage Language, string Home)
{
    /// <summary>Whether a flight to or from a country is one inside the sector's.</summary>
    public bool Takes(string country) => country == Country;

    /// <summary>
    /// The airports of two countries. Only this is a fact about them: where the sector lies and what is in it goes by rule.
    /// Geneva: "France Sector", for the flights inside France (gva.ch, passengers, general information). Basel-Mulhouse: on French ground, its
    /// entry and exit area divided into a French and a Swiss part (Wikipedia, "EuroAirport Basel Mulhouse Freiburg"); the Swiss city beside it speaks German.
    /// </summary>
    private static readonly Dictionary<string, SecondCountry> Airports = new(StringComparer.Ordinal)
    {
        ["LSGG"] = new("FR", StreetLanguage.French, "CH"),
        ["LFSB"] = new("CH", StreetLanguage.German, "FR"),
    };

    public static SecondCountry? At(string icao) => Airports.GetValueOrDefault(icao);
}
