using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>What boards, signs and speakers say, apart from names and numbers.</summary>
public enum InfoWord
{
    Departures, Arrivals, Gate, Gates, AllGates, CheckIn, Reclaim, Exit, Belt, Desk, Security, PassportControl, Customs, Toilets, Closed, NoFlights,
    Time, To, From, Flight, Airline, Remarks,
    // the remarks
    OnTime, CheckInOpen, GoToGate, Boarding, FinalCall, GateClosed, Departed, Delayed, Early, Expected, Landed, Arrived, Baggage, Cancelled,
    Shop, Food, Lounge, Prayer, Kids, Observation, Tickets, CarRental, Staff,
    // outside, on the way there (#2633)
    Terminal, Airport, Station,
    // desks with no flight of their own (#2935)
    AllFlights,
    // before the name of the second country of a terminal of two (#3027)
    Sector,
    // at a door that lets nobody through from this side (#3327)
    NoEntry,
}

/// <summary>What is said over the speakers, with {0} the airline, {1} the number, {2} the city (in French with its "de", <see cref="SpokenWords.Placed"/>), {3} the gate or the belt, {4} a time.</summary>
public enum InfoCall { Boarding, FinalCall, GateChange, Delay, DelayMinutes, Belt, Cancelled }

/// <summary>
/// The phrases of an airport's information (#2608) in the street's languages: the place's own first, then English. All of
/// them are written here; nothing is made up while the game runs.
/// </summary>
public static class InfoWords
{
    /// <summary>What a place is signed in: its own language, and English after it.</summary>
    public static StreetLanguage[] Languages(StreetLanguage place) => place == StreetLanguage.English ? [StreetLanguage.English] : [place, StreetLanguage.English];

    // German, French, Italian, English
    private static readonly Dictionary<InfoWord, string[]> Words = new()
    {
        [InfoWord.Departures] = ["Abflug", "Départs", "Partenze", "Departures"],
        [InfoWord.Arrivals] = ["Ankunft", "Arrivées", "Arrivi", "Arrivals"],
        [InfoWord.Gate] = ["Gate", "Porte", "Uscita", "Gate"],
        [InfoWord.Gates] = ["Gates", "Portes", "Uscite", "Gates"],
        [InfoWord.AllGates] = ["Alle Gates", "Toutes les portes", "Tutte le uscite", "All gates"],
        [InfoWord.CheckIn] = ["Check-in", "Enregistrement", "Check-in", "Check-in"],
        [InfoWord.Reclaim] = ["Gepäckausgabe", "Bagages", "Ritiro bagagli", "Baggage reclaim"],
        [InfoWord.Exit] = ["Ausgang", "Sortie", "Uscita", "Exit"],
        [InfoWord.Belt] = ["Band", "Tapis", "Nastro", "Belt"],
        [InfoWord.Desk] = ["Schalter", "Guichets", "Banchi", "Desks"],
        [InfoWord.Security] = ["Sicherheitskontrolle", "Contrôle de sûreté", "Controllo di sicurezza", "Security"],
        [InfoWord.PassportControl] = ["Passkontrolle", "Contrôle des passeports", "Controllo passaporti", "Passport control"],
        [InfoWord.Customs] = ["Zoll", "Douane", "Dogana", "Customs"],
        [InfoWord.Toilets] = ["WC", "Toilettes", "Toilette", "Toilets"],
        [InfoWord.Closed] = ["Geschlossen", "Fermé", "Chiuso", "Closed"],
        [InfoWord.AllFlights] = ["Alle Flüge", "Tous les vols", "Tutti i voli", "All flights"],
        [InfoWord.Sector] = ["Sektor", "Secteur", "Settore", "sector"],
        [InfoWord.NoEntry] = ["Kein Zutritt", "Accès interdit", "Vietato l’accesso", "No entry"],
        [InfoWord.NoFlights] = ["Keine Flüge", "Aucun vol", "Nessun volo", "No flights"],
        [InfoWord.Time] = ["Zeit", "Heure", "Ora", "Time"],
        [InfoWord.To] = ["Nach", "Destination", "Destinazione", "To"],
        [InfoWord.From] = ["Von", "Provenance", "Provenienza", "From"],
        [InfoWord.Flight] = ["Flug", "Vol", "Volo", "Flight"],
        [InfoWord.Airline] = ["Airline", "Compagnie", "Compagnia", "Airline"],
        [InfoWord.Remarks] = ["Hinweis", "Remarque", "Note", "Remarks"],
        [InfoWord.OnTime] = ["Pünktlich", "À l’heure", "In orario", "On time"],
        [InfoWord.CheckInOpen] = ["Check-in offen", "Enregistrement", "Check-in aperto", "Check-in open"],
        [InfoWord.GoToGate] = ["Zum Gate", "Allez en porte", "Andare all’uscita", "Go to gate"],
        [InfoWord.Boarding] = ["Einsteigen", "Embarquement", "Imbarco", "Boarding"],
        [InfoWord.FinalCall] = ["Letzter Aufruf", "Dernier appel", "Ultima chiamata", "Final call"],
        [InfoWord.GateClosed] = ["Geschlossen", "Porte fermée", "Chiuso", "Gate closed"],
        [InfoWord.Departed] = ["Gestartet", "Parti", "Partito", "Departed"],
        [InfoWord.Delayed] = ["Verspätet", "Retardé", "In ritardo", "Delayed"],
        [InfoWord.Early] = ["Früher", "En avance", "In anticipo", "Early"],
        [InfoWord.Expected] = ["Erwartet", "Attendu", "Previsto", "Expected"],
        [InfoWord.Landed] = ["Gelandet", "Atterri", "Atterrato", "Landed"],
        [InfoWord.Arrived] = ["Angekommen", "Arrivé", "Arrivato", "Arrived"],
        [InfoWord.Baggage] = ["Gepäck", "Bagages", "Bagagli", "Baggage"],
        [InfoWord.Cancelled] = ["Annulliert", "Annulé", "Cancellato", "Cancelled"],
        [InfoWord.Shop] = ["Shop", "Boutique", "Negozio", "Shop"],
        [InfoWord.Food] = ["Restaurant", "Restaurant", "Ristorante", "Restaurant"],
        [InfoWord.Lounge] = ["Lounge", "Salon", "Lounge", "Lounge"],
        [InfoWord.Prayer] = ["Andachtsraum", "Lieu de recueillement", "Sala di preghiera", "Prayer room"],
        [InfoWord.Kids] = ["Kinderecke", "Espace enfants", "Area bimbi", "Play area"],
        [InfoWord.Observation] = ["Aussichtsterrasse", "Terrasse panoramique", "Terrazza panoramica", "Observation deck"],
        [InfoWord.Tickets] = ["Tickets", "Billets", "Biglietti", "Tickets"],
        [InfoWord.CarRental] = ["Mietwagen", "Location de voitures", "Autonoleggio", "Car rental"],
        [InfoWord.Staff] = ["Personal", "Personnel", "Personale", "Staff only"],
        [InfoWord.Terminal] = ["Terminal", "Terminal", "Terminal", "Terminal"],
        [InfoWord.Airport] = ["Flughafen", "Aéroport", "Aeroporto", "Airport"],
        [InfoWord.Station] = ["Bahnhof", "Gare", "Stazione", "Station"],
    };

    // of the countries there is a sector of, and those beside them
    private static readonly Dictionary<string, string[]> Countries = new(StringComparer.Ordinal)
    {
        ["CH"] = ["Schweiz", "Suisse", "Svizzera", "Switzerland"],
        ["FR"] = ["Frankreich", "France", "Francia", "France"],
    };

    public static string Country(string code, StreetLanguage language) => Countries.TryGetValue(code, out var names) ? names[Column(language)] : code;

    /// <summary>What a country's part of a terminal is called: "Secteur France", "French sector".</summary>
    public static string Sector(string code, StreetLanguage language) => language is StreetLanguage.German or StreetLanguage.French or StreetLanguage.Italian
        ? $"{Of(InfoWord.Sector, language)} {Country(code, language)}" : $"{(code switch { "CH" => "Swiss", "FR" => "French", _ => code })} {Of(InfoWord.Sector, language)}";

    /// <summary>What a second country's sector is signed in: its own language first, then English.</summary>
    public static StreetLanguage[] Languages(StreetLanguage[] place, SecondCountry? sector) => sector == null ? place : Languages(sector.Language);

    private static readonly Dictionary<InfoCall, string[]> Calls = new()
    {
        [InfoCall.Boarding] = ["{0} Flug {1} nach {2} ist zum Einsteigen bereit, Gate {3}.", "{0}, vol {1} à destination {2} : embarquement porte {3}.",
            "{0}, volo {1} per {2}: imbarco all’uscita {3}.", "{0} flight {1} to {2} is now boarding at gate {3}."],
        [InfoCall.FinalCall] = ["Letzter Aufruf für {0} Flug {1} nach {2}, Gate {3}.", "Dernier appel pour le vol {0} {1} à destination {2}, porte {3}.",
            "Ultima chiamata per il volo {0} {1} per {2}, uscita {3}.", "This is the final call for {0} flight {1} to {2}, gate {3}."],
        [InfoCall.GateChange] = ["Neues Gate: {0} Flug {1} nach {2} startet ab Gate {3}.", "Changement de porte : le vol {0} {1} à destination {2} partira de la porte {3}.",
            "Cambio di uscita: il volo {0} {1} per {2} parte dall’uscita {3}.", "Gate change: {0} flight {1} to {2} now leaves from gate {3}."],
        [InfoCall.Delay] = ["{0} Flug {1} nach {2} ist verspätet. Neue Abflugzeit: {4}.", "Le vol {0} {1} à destination {2} est retardé. Nouvelle heure de départ : {4}.",
            "Il volo {0} {1} per {2} è in ritardo. Nuovo orario di partenza: {4}.", "{0} flight {1} to {2} is delayed. The new departure time is {4}."],
        // (under the game's clock an hour says nothing)
        [InfoCall.DelayMinutes] = ["{0} Flug {1} nach {2} hat {4} Minuten Verspätung.", "Le vol {0} {1} à destination {2} a {4} minutes de retard.",
            "Il volo {0} {1} per {2} ha {4} minuti di ritardo.", "{0} flight {1} to {2} is delayed by {4} minutes."],
        [InfoCall.Belt] = ["Das Gepäck von {0} Flug {1} aus {2} kommt auf Band {3}.", "Les bagages du vol {0} {1} en provenance {2} arrivent sur le tapis {3}.",
            "I bagagli del volo {0} {1} da {2} arrivano sul nastro {3}.", "Bags from {0} flight {1} from {2} are arriving on belt {3}."],
        [InfoCall.Cancelled] = ["{0} Flug {1} nach {2} ist annulliert.", "Le vol {0} {1} à destination {2} est annulé.",
            "Il volo {0} {1} per {2} è cancellato.", "{0} flight {1} to {2} is cancelled."],
    };

    private static int Column(StreetLanguage l) => l switch { StreetLanguage.German => 0, StreetLanguage.French => 1, StreetLanguage.Italian => 2, _ => 3 };

    public static string Of(InfoWord word, StreetLanguage language) => Words[word][Column(language)];

    /// <summary>A word in all of a place's languages, once where two say it alike.</summary>
    public static string Of(InfoWord word, StreetLanguage[] languages, string between = " · ")
    {
        string first = Of(word, languages[0]);
        return languages.Length < 2 || Of(word, languages[1]) is var second && second == first ? first : first + between + Of(word, languages[1]);
    }

    /// <summary>A call before its names and numbers are put in.</summary>
    public static string Template(InfoCall call, StreetLanguage language) => Calls[call][Column(language)];

    public static string Call(InfoCall call, StreetLanguage language, string airline, string number, string city, string place, string time) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, Template(call, language), airline, number, SpokenWords.Placed(city, language), place, time);
}
