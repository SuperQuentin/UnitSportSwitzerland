using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

// Plain C#, no Godot: linked into the unit tests and tools/AirportVoice (docs/notes/world/airport-voice.md).

/// <summary>Letters, numbers and hours as a voice has to read them (#3026), in the languages that have spoken clips.</summary>
public static class SpokenWords
{
    private static readonly string[] German = ["null", "eins", "zwei", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn", "elf", "zwölf", "dreizehn", "vierzehn",
        "fünfzehn", "sechzehn", "siebzehn", "achtzehn", "neunzehn"];
    private static readonly string[] GermanTens = ["", "", "zwanzig", "dreissig", "vierzig", "fünfzig", "sechzig", "siebzig", "achtzig", "neunzig"];
    // (as Geneva counts: septante, quatre-vingts, nonante)
    private static readonly string[] French = ["zéro", "un", "deux", "trois", "quatre", "cinq", "six", "sept", "huit", "neuf", "dix", "onze", "douze", "treize", "quatorze",
        "quinze", "seize", "dix-sept", "dix-huit", "dix-neuf"];
    private static readonly string[] FrenchTens = ["", "", "vingt", "trente", "quarante", "cinquante", "soixante", "septante", "quatre-vingt", "nonante"];
    private static readonly string[] English = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen",
        "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];
    private static readonly string[] EnglishTens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    // a lone "a" is read as a word: letters are written as they sound
    private static readonly string[] GermanLetters = "Ah Beh Zeh Deh Eh Eff Geh Hah Ih Jott Kah Ell Emm Enn Oh Peh Kuh Err Ess Teh Uh Vau Weh Ix Ypsilon Zett".Split(' ');
    private static readonly string[] FrenchLetters = "ah|bé|cé|dé|euh|effe|gé|ache|ih|ji|ka|elle|emme|enne|oh|pé|ku|erre|esse|té|uh|vé|double vé|ixe|i grec|zède".Split('|');
    private static readonly string[] EnglishLetters = "ay bee see dee ee eff jee aitch eye jay kay ell em en oh pee cue ar ess tee you vee double-you ex why zed".Split(' ');

    /// <summary>Whether a language has clips at all; the others keep the babble.</summary>
    public static bool Speaks(StreetLanguage l) => l is StreetLanguage.German or StreetLanguage.French or StreetLanguage.English;

    public static string Code(StreetLanguage l) => l switch { StreetLanguage.German => "de", StreetLanguage.French => "fr", StreetLanguage.Italian => "it", _ => "en" };

    /// <summary>0 to 99 in words.</summary>
    /// <param name="feminine">Of hours and minutes, in French: "vingt et une".</param>
    public static string Number(StreetLanguage l, int n, bool feminine = false)
    {
        if (n is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(n));
        int ten = n / 10, one = n % 10;
        switch (l)
        {
            case StreetLanguage.German:
                return n < 20 ? German[n] : one == 0 ? GermanTens[ten] : (one == 1 ? "ein" : German[one]) + "und" + GermanTens[ten];
            case StreetLanguage.French:
                string unit = one == 1 && feminine ? "une" : French[one];
                return n == 1 ? unit : n < 20 ? French[n] : n == 80 ? "quatre-vingts" : n == 81 ? "quatre-vingt-" + unit : one == 0 ? FrenchTens[ten] : FrenchTens[ten] + (one == 1 ? " et " : "-") + unit;
            default:
                return n < 20 ? English[n] : one == 0 ? EnglishTens[ten] : EnglishTens[ten] + "-" + English[one];
        }
    }

    /// <summary>A capital letter by its name.</summary>
    public static string Letter(StreetLanguage l, char c) =>
        (l switch { StreetLanguage.German => GermanLetters, StreetLanguage.French => FrenchLetters, _ => EnglishLetters })[c - 'A'];

    /// <summary>The hour of a time, and its minutes; no minutes on the full hour.</summary>
    public static (string Hour, string? Minutes) Time(StreetLanguage l, int hour, int minute) => l switch
    {
        StreetLanguage.German => ((hour == 1 ? "ein" : Number(l, hour)) + " Uhr", minute == 0 ? null : Number(l, minute)),
        StreetLanguage.French => (Number(l, hour, feminine: true) + (hour < 2 ? " heure" : " heures"), minute == 0 ? null : Number(l, minute, feminine: true)),
        _ => (Number(l, hour) + (minute == 0 ? " hundred" : ""), minute == 0 ? null : minute < 10 ? "oh " + Number(l, minute) : Number(l, minute)),
    };

    /// <summary>A town as an announcement calls it: the tables' second names and "Island" left out, then the language's own name for it.</summary>
    public static string City(string city, StreetLanguage l)
    {
        int cut = city.IndexOfAny(['/', '(', ',']);
        if (cut > 0) city = city[..cut];
        city = city.Trim();
        if (city.EndsWith(" Island", StringComparison.Ordinal)) city = city[..^7];
        return Cities.TryGetValue(city, out var own) && (l == StreetLanguage.German ? own.German : l == StreetLanguage.French ? own.French : "") is { Length: > 0 } name ? name : city;
    }

    /// <summary>
    /// A town as it stands in a sentence. French sentences all have it after "de", which its name changes: "de Londres",
    /// "d'Athènes", "du Caire" (#3046). The other languages' words before a town never change.
    /// </summary>
    public static string Placed(string city, StreetLanguage l)
    {
        if (l != StreetLanguage.French || city.Length == 0) return city;
        if (city.StartsWith("Le ", StringComparison.Ordinal)) return "du " + city[3..];
        if (city.StartsWith("Les ", StringComparison.Ordinal)) return "des " + city[4..];
        // (an accent is a sign of its own here: "Édimbourg" begins with an E)
        string plain = city.Normalize(System.Text.NormalizationForm.FormD);
        bool open = "AEIOU".Contains(char.ToUpperInvariant(plain[0])) || MuteH.Any(h => city.StartsWith(h, StringComparison.Ordinal));
        return (open ? "d’" : "de ") + city;
    }

    // no spelling tells a mute h: these towns have it, all others ("de Hambourg", "de Hong Kong") do not
    private static readonly string[] MuteH = ["Halifax", "Helsinki", "Heraklion", "Héraklion", "Ho Chi Minh", "Honolulu", "Hurghada", "Hyderabad", "Hyères"];

    // as the flight tables write it | German | French; empty: the same
    private static readonly Dictionary<string, (string German, string French)> Cities = """
        Algiers|Algier|Alger
        Athens|Athen|Athènes
        Barcelona||Barcelone
        Beijing|Peking|Pékin
        Beirut||Beyrouth
        Belgrad||Belgrade
        Bern||Berne
        Bogota||Bogotá
        Bologna||Bologne
        Brussels|Brüssel|Bruxelles
        Bucharest|Bukarest|Bucarest
        Cairo|Kairo|Le Caire
        Cape Town|Kapstadt|Le Cap
        Cartagena||Carthagène
        Catania||Catane
        Cologne|Köln|
        Copenhagen|Kopenhagen|Copenhague
        Dresden||Dresde
        Dubai||Dubaï
        Edinburgh||Édimbourg
        Firenze|Florenz|Florence
        Frankfurt-am-Main|Frankfurt|Francfort
        Geneva|Genf|Genève
        Gothenburg|Göteborg|Göteborg
        Gran Canaria||Grande Canarie
        Hamburg||Hambourg
        Hannover||Hanovre
        Hong Kong|Hongkong|
        Jeddah|Dschidda|Djeddah
        Kraków|Krakau|Cracovie
        Kuwait City|Kuwait|Koweït
        Lisbon|Lissabon|Lisbonne
        Liège|Lüttich|
        London||Londres
        Luxembourg|Luxemburg|
        Milan|Mailand|
        Montréal|Montreal|
        Mumbai||Bombay
        Munich|München|
        Muscat|Maskat|Mascate
        Málaga||Malaga
        Napoli|Neapel|Naples
        New Delhi|Neu-Delhi|
        Nice|Nizza|
        Nürnberg||Nuremberg
        Palermo||Palerme
        Palma De Mallorca|Palma de Mallorca|Palma de Majorque
        Philadelphia||Philadelphie
        Prague|Prag|
        Riyadh|Riad|Riyad
        Roma|Rom|Rome
        Rome|Rom|
        Seoul||Séoul
        Sevilla||Séville
        Singapore|Singapur|Singapour
        Tashkent|Taschkent|Tachkent
        Tbilisi|Tiflis|Tbilissi
        Tel Aviv||Tel-Aviv
        Tenerife|Teneriffa|Ténérife
        Tokyo|Tokio|
        Torino|Turin|Turin
        Valencia||Valence
        Venezia|Venedig|Venise
        Vienna|Wien|Vienne
        Warsaw|Warschau|Varsovie
        Zürich||Zurich
        """.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(r => r.Split('|')).ToDictionary(r => r[0], r => (r[1], r[2]), StringComparer.Ordinal);
}
