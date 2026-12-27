using System.Reflection;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

// Plain C#, no Godot: linked into the unit tests and tools/AirportVoice (docs/notes/world/airport-voice.md).

/// <summary>What has to be recorded for the airports whose week of flights the game carries (#3026).</summary>
public static class VoiceList
{
    /// <summary>The languages of a recorded airport: the game asks the place (<c>PlaceRules</c>), the list has no map.</summary>
    public static StreetLanguage[] Languages(AirportInfo a) =>
        InfoWords.Languages(a.Country != "CH" ? StreetLanguage.English : a.Lon < 7.2 ? StreetLanguage.French : StreetLanguage.German);

    /// <summary>Airlines and towns of everything a board of that airport shows in its week.</summary>
    public static (HashSet<string> Airlines, HashSet<string> Cities) Names(FlightLibrary library, AirportInfo airport)
    {
        var week = new DateTime(2027, 7, 12, 0, 0, 0, DateTimeKind.Utc);
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, week, new DateOnly(2027, 7, 12), []))!;
        var (airlines, cities) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        foreach (var f in book.Between(week.AddDays(-1), week.AddDays(8)))
            if (!f.Cargo) { airlines.Add(f.Airline.Name); cities.Add(f.Other.City); }
        return (airlines, cities);
    }

    public static List<SpokenClip> OfRecordedWeeks(Assembly flights)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(flights));
        var by = new SortedDictionary<StreetLanguage, (HashSet<string> Airlines, HashSet<string> Cities)>();
        foreach (var a in library.Airports)
        {
            var (airlines, cities) = Names(library, a);
            foreach (var l in Languages(a))
            {
                if (!by.TryGetValue(l, out var all)) by[l] = all = (new(StringComparer.Ordinal), new(StringComparer.Ordinal));
                all.Airlines.UnionWith(airlines);
                all.Cities.UnionWith(cities.Select(c => SpokenWords.City(c, l)));
            }
        }
        return SpokenCut.All(by.Select(p => (p.Key, (IReadOnlyCollection<string>)p.Value.Airlines, (IReadOnlyCollection<string>)p.Value.Cities)));
    }
}
