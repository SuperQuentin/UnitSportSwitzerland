using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>What the tag rules and the text prompt know about one area (#2346). <see cref="Figures"/> holds one figure per key, the finest published.</summary>
public sealed record NpcAreaFacts(NpcAreaKind Kind, string Name, string Municipality, double? Population,
    int ResidentialBuildings, int Farms, int Hotels, int Churches, int Schools, bool HasLake, bool HasStation,
    IReadOnlyDictionary<string, NpcFigure> Figures, IReadOnlyDictionary<string, double> Country, IReadOnlyList<string> Places);

/// <summary>
/// The pure rules of <c>--npc-areas</c> (#2346): tags from named thresholds, the prompt in words, and the checker that refuses a model's text.
/// Thresholds for the resident and job shares are set from the published municipality distribution, about the top tenth of the municipalities over 1000 residents (a share is 0..1); each is a <c>&gt;=</c> or <c>&lt;=</c> against its constant, so a test pins the edge.
/// </summary>
public static class NpcAreaRules
{
    public const int CityPopulation = 10000;                  // the BFS city line, applied to the locality's own residents (a Quarter is always a city)
    public const double HamletResidents = 300;                // fewer residents in a locality outside a city
    public const double QuietDensity = 25, QuietJobsPerResident = 0.5;
    public const double LivelyDensity = 80, LivelyYoung = 0.17, LivelyHospitality = 0.08;
    public const double OldTownBefore1919 = 0.45, OldTownDensity = 60;
    public const int MinResidentialBuildings = 10;            // below it the GWR shares say nothing
    public const double OldHouses = 0.35, NewHomes = 0.30;
    public const double HousesSingleFamily = 0.60, ApartmentsSingleFamily = 0.25;
    public const double FarmingJobs = 0.20, FarmBuildingShare = 0.15;
    public const int FarmBuildings = 5, TourismHotels = 3;
    public const double TourismHotelShare = 0.01;             // hotels against residential buildings: three hotels make no city quarter a resort
    public const double TourismHospitality = 0.12, IndustrialJobs = 0.45, OfficesJobsPerResident = 1.5;
    public const int OfficesJobs = 300;
    public const double StudentYoung = 0.17, FamiliesUnder20 = 0.24, ElderlyOver65 = 0.26, SingleHouseholdShare = 0.45;
    public const double SettledLongStay = 0.66, NewcomersNewStay = 0.10;
    public const double HomesScarceVacancy = 0.5;             // percent
    public const double RentsRisingGrowth = 0.10;             // rent_median over rent_median_before, both of the area itself
    public const double CostlyIncomeRatio = 1.25, CostlyRent = 2000;
    public const double SafeRatio = 0.8, SafetyTopicRatio = 1.25;   // offences per 1000 against the country's
    public const double SafetyMaxJobsPerResident = 2;          // offences are counted where they happen but divided by residents: a centre of visitors looks extreme, so above this neither tag

    private static readonly string[] OldTownNames = { "altstadt", "vieille ville", "vieille-ville", "centro storico", "città vecchia", "old town", "stadtkern" };

    public static string[] Tags(NpcAreaFacts f)
    {
        var tags = new List<string>();
        void Add(bool on, string tag) { if (on) tags.Add(tag); }
        double? V(string key) => f.Figures.TryGetValue(key, out var x) ? x.Value : null;
        bool AtLeast(string key, double min) => V(key) is { } v && v >= min;
        bool AtMost(string key, double max) => V(key) is { } v && v <= max;
        bool gwr = f.ResidentialBuildings >= MinResidentialBuildings;

        bool city = f.Kind == NpcAreaKind.Quarter || f.Population >= CityPopulation;
        bool hamlet = !city && f.Population is { } pop && pop < HamletResidents;
        Add(city, NpcAreaTags.City);
        Add(hamlet, NpcAreaTags.Hamlet);
        Add(!city && !hamlet && f.Population != null, NpcAreaTags.Village);

        bool lively = V("density_per_ha") is { } d && d >= LivelyDensity && (AtLeast("share_20_29", LivelyYoung) || AtLeast("share_jobs_hospitality", LivelyHospitality));
        Add(lively, NpcAreaTags.Lively);
        Add(!lively && AtMost("density_per_ha", QuietDensity) && (V("jobs_per_resident") is not { } jpr || jpr <= QuietJobsPerResident), NpcAreaTags.Quiet);
        string lower = f.Name.ToLowerInvariant();
        Add(OldTownNames.Any(lower.Contains) || gwr && AtLeast("share_before_1919", OldTownBefore1919) && AtLeast("density_per_ha", OldTownDensity), NpcAreaTags.OldTown);
        Add(gwr && AtLeast("share_before_1919", OldHouses), NpcAreaTags.OldHouses);
        Add(gwr && AtLeast("share_since_2000", NewHomes), NpcAreaTags.NewHomes);
        Add(gwr && AtLeast("share_single_family", HousesSingleFamily), NpcAreaTags.Houses);
        Add(gwr && AtMost("share_single_family", ApartmentsSingleFamily), NpcAreaTags.Apartments);

        bool farms = f.Farms >= FarmBuildings && f.ResidentialBuildings > 0 && f.Farms >= FarmBuildingShare * (f.ResidentialBuildings + f.Farms);
        Add(AtLeast("share_jobs_farming", FarmingJobs) || farms, NpcAreaTags.Farming);
        Add(AtLeast("share_jobs_hospitality", TourismHospitality) || f.Hotels >= TourismHotels && f.Hotels >= TourismHotelShare * f.ResidentialBuildings, NpcAreaTags.Tourism);
        bool industrial = AtLeast("share_jobs_industry", IndustrialJobs);
        Add(industrial, NpcAreaTags.Industrial);
        Add(!industrial && AtLeast("jobs_per_resident", OfficesJobsPerResident) && AtLeast("jobs", OfficesJobs), NpcAreaTags.Offices);

        Add(AtLeast("share_20_29", StudentYoung), NpcAreaTags.Student);
        Add(AtLeast("share_under_20", FamiliesUnder20), NpcAreaTags.Families);
        Add(AtLeast("share_65_plus", ElderlyOver65), NpcAreaTags.Elderly);
        Add(AtLeast("share_single_households", SingleHouseholdShare), NpcAreaTags.SingleHouseholds);
        Add(AtLeast("share_long_stay", SettledLongStay), NpcAreaTags.Settled);
        Add(AtLeast("share_new_stay", NewcomersNewStay), NpcAreaTags.Newcomers);
        Add(AtMost("vacancy_rate", HomesScarceVacancy), NpcAreaTags.HomesScarce);

        // rents only from the area's own figures: a municipal or cantonal rent says nothing about this quarter
        bool OwnFigure(string key, out double v)
        {
            v = 0;
            if (!f.Figures.TryGetValue(key, out var x) || x.Level != NpcFigureLevel.Area) return false;
            v = x.Value;
            return true;
        }
        bool rent = OwnFigure("rent_median", out double now), before = OwnFigure("rent_median_before", out double then);
        Add(rent && before && then > 0 && now / then - 1 >= RentsRisingGrowth, NpcAreaTags.RentsRising);
        bool income = f.Country.TryGetValue("net_income_mean", out double nation) && nation > 0 && AtLeast("net_income_mean", CostlyIncomeRatio * nation);
        Add(income || rent && now >= CostlyRent, NpcAreaTags.Costly);

        // crime only from a district's or municipality's own number against the country's
        if (f.Figures.TryGetValue("offences_per_1000", out var off) && off.Level is NpcFigureLevel.District or NpcFigureLevel.Municipality
            && f.Country.TryGetValue("offences_per_1000", out double all) && all > 0 && !(V("jobs_per_resident") > SafetyMaxJobsPerResident))
        {
            Add(off.Value <= SafeRatio * all, NpcAreaTags.Safe);
            Add(off.Value >= SafetyTopicRatio * all, NpcAreaTags.SafetyTopic);
        }
        Add(f.HasLake, NpcAreaTags.Lakeside);
        Add(f.HasStation, NpcAreaTags.Station);
        tags.Sort(StringComparer.Ordinal);
        return tags.ToArray();
    }

    /// <summary>The finest figure per key: lower level wins; at equal level the first one given stays. Never averaged.</summary>
    public static Dictionary<string, NpcFigure> Finest(IEnumerable<NpcFigure> figures)
    {
        var best = new Dictionary<string, NpcFigure>(StringComparer.Ordinal);
        foreach (var f in figures)
            if (!best.TryGetValue(f.Key, out var have) || f.Level < have.Level) best[f.Key] = f;
        return best;
    }

    // ---- the text ---------------------------------------------------------------------------------------------

    // in words, and only what a person living there would say: no income, crime or education tag goes to the model
    private static readonly (string Tag, string Words)[] TagWords =
    {
        (NpcAreaTags.Village, "it is a village"), (NpcAreaTags.Hamlet, "it is a small hamlet"),
        (NpcAreaTags.Quiet, "it is quiet"), (NpcAreaTags.Lively, "it is lively"), (NpcAreaTags.OldTown, "it has an old town"),
        (NpcAreaTags.OldHouses, "many houses are old"), (NpcAreaTags.NewHomes, "many homes are new"),
        (NpcAreaTags.Houses, "mostly houses with gardens"), (NpcAreaTags.Apartments, "mostly blocks of flats"),
        (NpcAreaTags.Farming, "farming is part of daily life"), (NpcAreaTags.Tourism, "visitors come here"),
        (NpcAreaTags.Industrial, "there is industry"), (NpcAreaTags.Offices, "many people work in offices"),
        (NpcAreaTags.Student, "many young adults live here"), (NpcAreaTags.Families, "many families with children live here"),
        (NpcAreaTags.Elderly, "many older people live here"), (NpcAreaTags.SingleHouseholds, "many people live alone"),
        (NpcAreaTags.Settled, "many people have lived here for a long time"), (NpcAreaTags.Newcomers, "many newcomers have moved in"),
        (NpcAreaTags.HomesScarce, "finding a flat is hard"), (NpcAreaTags.RentsRising, "rents have been going up"),
        (NpcAreaTags.Lakeside, "it lies by a lake"), (NpcAreaTags.Station, "it has a railway station"),
    };

    /// <summary>Where the facts of a prompt end.</summary>
    private const string Instructions = "Use only these facts and add none.";

    public static string Prompt(NpcAreaFacts f, IReadOnlyCollection<string> tags)
    {
        var facts = TagWords.Where(t => tags.Contains(t.Tag)).Select(t => t.Words).ToList();
        if (f.Kind == NpcAreaKind.Locality && tags.Contains(NpcAreaTags.City)) facts.Insert(0, "it is a town");
        // a church or a school says something about a village; in a town there is always one
        if (!tags.Contains(NpcAreaTags.City))
        {
            if (f.Churches > 0) facts.Add("there is a church");
            if (f.Schools > 0) facts.Add("there is a school");
        }
        string at = f.Name == f.Municipality ? f.Name : $"{f.Name} in {f.Municipality}";
        string text = $"Write one or two short sentences in English about the neighbourhood {at}, Switzerland. Say it plainly, without speaking as anyone.\n" +
            $"Facts: {(facts.Count == 0 ? "none" : string.Join("; ", facts))}.\n";
        if (f.Places.Count > 0) text += $"Places there: {string.Join(", ", f.Places)}.\n";
        return text + Instructions + " Do not use digits or number words. Say nothing about money, crime or schooling, and do not judge the people. Use no names except those given.";
    }

    private static readonly HashSet<string> NumberWords = new(StringComparer.Ordinal)
    {
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen",
        "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety",
        "hundred", "hundreds", "thousand", "thousands", "million", "millions", "dozen", "dozens",
    };

    private static readonly HashSet<string> Judging = new(StringComparer.Ordinal)
    {
        "poor", "poorer", "poorest", "rich", "richer", "richest", "wealthy", "affluent", "deprived", "criminal", "criminals", "crime", "dangerous",
        "unsafe", "violent", "thugs", "gangs", "immigrant", "immigrants", "foreigner", "foreigners", "refugees", "uneducated", "illiterate", "lazy",
        "ghetto", "slum", "slums", "dirty",
    };

    /// <summary>What a model likes to add by itself: each word only passes when the prompt says it (or its <c>Needs</c>).</summary>
    private static readonly (string Word, string Needs)[] Claims =
    {
        ("quiet", "quiet"), ("peaceful", "quiet"), ("calm", "quiet"), ("tranquil", "quiet"), ("lively", "lively"), ("busy", "lively"), ("bustling", "lively"),
        ("vibrant", "lively"), ("lake", "lake"), ("river", "river"), ("mountain", "mountain"), ("mountains", "mountain"), ("hill", "hill"), ("hills", "hill"),
        ("forest", "forest"), ("industry", "industry"), ("factory", "industry"), ("factories", "industry"), ("farm", "farm"), ("farms", "farm"), ("farming", "farm"),
        ("hospital", "hospital"), ("hotel", "hotel"), ("hotels", "hotel"), ("shop", "shop"), ("shops", "shop"), ("restaurant", "restaurant"),
        ("restaurants", "restaurant"), ("park", "park"), ("parks", "park"), ("roof", "roof"), ("roofs", "roof"), ("tram", "tram"), ("bus", "bus"),
        ("student", "student"), ("students", "student"), ("university", "university"), ("station", "station"), ("church", "church"), ("school", "school"),
        ("rent", "rent"), ("rents", "rent"), ("gardens", "garden"), ("families", "families"), ("children", "children"),
    };

    private static readonly Regex Word = new(@"\p{L}+", RegexOptions.Compiled);

    /// <summary>Why a text must not be used, or null: a digit or number word, a capitalised name that is not in the prompt, a word judging residents, a claim nothing backs, over 300 characters, over three sentences.</summary>
    public static string? Refusal(string text, string prompt)
    {
        if (string.IsNullOrWhiteSpace(text)) return "empty";
        if (text.Length > 300) return "too long";
        if (text.Any(char.IsDigit)) return "digit";
        int rules = prompt.IndexOf(Instructions, StringComparison.Ordinal);
        string said = (rules < 0 ? prompt : prompt[..rules]).ToLowerInvariant();
        var known = new HashSet<string>(Word.Matches(prompt).Select(m => m.Value), StringComparer.Ordinal);
        foreach (Match m in Word.Matches(text))
        {
            string lower = m.Value.ToLowerInvariant();
            if (NumberWords.Contains(lower)) return $"number word {lower}";
            if (Judging.Contains(lower)) return $"judging word {lower}";
            foreach (var (claim, needs) in Claims)
                if (lower == claim && !said.Contains(needs)) return $"nothing says {lower}";
            if (char.IsUpper(m.Value[0]) && !SentenceStart(text, m.Index) && !known.Contains(m.Value)) return $"unknown name {m.Value}";
        }
        int sentences = Regex.Split(text.Trim(), @"[.!?]+(?:\s+|$)").Count(s => s.Any(char.IsLetter));
        return sentences > 3 ? "more than three sentences" : null;
    }

    private static bool SentenceStart(string text, int at)
    {
        int j = at - 1;
        while (j >= 0 && (char.IsWhiteSpace(text[j]) || text[j] is '"' or '\'' or '“' or '‘')) j--;
        return j < 0 || text[j] is '.' or '!' or '?';
    }
}
