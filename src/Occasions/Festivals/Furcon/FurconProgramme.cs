// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md).

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// What a programme item is (#2342): the ids the later phases key their content on (a lounge's props, the walk's route, the
/// contest's stage, a bot's errand). Strings, so a saved or sent id reads the same in every build; never shown to a player
/// (the item's <see cref="ProgrammeItem.Title"/> is).
/// </summary>
public static class FurconActivity
{
    public const string LoungeHotel = "lounge-hotel", LoungeHostel = "lounge-hostel";
    public const string Walk = "walk", NightWalk = "night-walk", Hike = "hike";
    public const string DanceContest = "dance-contest", Party = "party", EndParty = "end-party";
    public const string Bar = "bar", PuppetShow = "puppet-show", Dealers = "dealers";
    public const string Breakfast = "meal-breakfast", Lunch = "meal-lunch", Dinner = "meal-dinner";
    public const string Fondue = "fondue", Raclette = "raclette";
    public const string Pool = "pool", Campfire = "campfire", Meet = "meet";

    public static readonly string[] All =
    [
        LoungeHotel, LoungeHostel, Walk, NightWalk, DanceContest, Party, EndParty, Bar, PuppetShow, Dealers,
        Breakfast, Lunch, Dinner, Fondue, Raclette, Pool, Campfire, Hike, Meet,
    ];
}

/// <summary>
/// Where a programme item is held (#2342). The outdoor places have a position from the start (<see cref="FurconPlaces"/>); the
/// rooms inside the hotel and the hostel are placed by the interiors (phase 2) through <c>FurconService.RegisterPlace</c>, and until
/// then stand at their building's point.
/// </summary>
public static class FurconPlace
{
    // inside the hotel
    public const string HotelLobby = "hotel-lobby", Dining = "dining", Ballroom = "ballroom", LoungeHotel = "lounge-hotel";
    public const string DealersHall = "dealers-hall", Bar = "bar", Conference = "conference";
    /// <summary>The ballroom's raised main stage: its front, where the contest and the show are watched from (phase 2 registers it, phase 4 fills it).</summary>
    public const string Stage = "stage";
    /// <summary>The dealers' hall's spots: a stall for each NPC dealer (<see cref="DenGoods.Stalls"/>) and the tables players rent; a small hall has fewer tables.</summary>
    public const string StallPrefix = "stall-", TablePrefix = "table-";
    public const int Stalls = 5, Tables = 8;

    /// <summary>The id of the dealers' hall's NPC stall <paramref name="i"/> (0..4).</summary>
    public static string Stall(int i) => StallPrefix + (i + 1);

    /// <summary>The id of the dealers' hall's rentable table <paramref name="i"/> (0..7).</summary>
    public static string Table(int i) => TablePrefix + (i + 1);
    // inside the hostel
    public const string HostelCommon = "hostel-common", HostelConference = "hostel-conference";
    /// <summary>The hostel's own tables and hatch: every meal of the programme is served here as in the hotel's <see cref="Dining"/>.</summary>
    public const string HostelCanteen = "hostel-canteen";
    // outside
    public const string Terrace = "terrace", Pool = "pool", Campfire = "campfire", StationSquare = "station-square", Village = "village";

    /// <summary>The dealers' hall's stall ids and table ids.</summary>
    public static readonly string[] StallIds = Enumerable.Range(0, Stalls).Select(Stall).ToArray();
    public static readonly string[] TableIds = Enumerable.Range(0, Tables).Select(Table).ToArray();

    public static readonly string[] All =
    [
        HotelLobby, Dining, Ballroom, LoungeHotel, DealersHall, Bar, Conference, Stage, .. StallIds, .. TableIds, HostelCommon, HostelCanteen, HostelConference, Terrace, Pool, Campfire, StationSquare, Village,
    ];

    /// <summary>The rooms and spots of the hotel (the interiors place them; until then the hotel's point).</summary>
    public static readonly string[] InHotel = [HotelLobby, Dining, Ballroom, LoungeHotel, DealersHall, Bar, Conference, Stage, .. StallIds, .. TableIds];

    /// <summary>The rooms of the hostel.</summary>
    public static readonly string[] InHostel = [HostelCommon, HostelCanteen, HostelConference];

    public static bool Indoor(string place) => Array.IndexOf(InHotel, place) >= 0 || Array.IndexOf(InHostel, place) >= 0;

    /// <summary>How a place reads on the programme.</summary>
    public static string Title(string place) => place switch
    {
        HotelLobby => "hotel lobby",
        Dining => "dining room",
        Ballroom => "ballroom",
        LoungeHotel => "hotel lounge",
        DealersHall => "dealers' hall",
        Bar => "hotel bar",
        Stage => "main stage",
        Conference => "hotel conference room",
        HostelCommon => "hostel common room",
        HostelCanteen => "hostel canteen",
        HostelConference => "hostel conference room",
        Terrace => "hostel terrace",
        Pool => "heated pool",
        Campfire => "campfire",
        StationSquare => "station square",
        Village => "the village",
        _ when place.StartsWith(StallPrefix, StringComparison.Ordinal) => "dealers' stall " + place[StallPrefix.Length..],
        _ when place.StartsWith(TablePrefix, StringComparison.Ordinal) => "dealers' table " + place[TablePrefix.Length..],
        _ => place,
    };
}

/// <summary>
/// One item of the convention's programme: on day <see cref="Day"/> (1 = the Wednesday) from <see cref="From"/> to
/// <see cref="To"/> (game hours on the sky clock; past 24 runs on after midnight, into the next morning).
/// </summary>
/// <param name="Edition">Null for the plain programme; <c>"halloween"</c> for a row that runs only while the Halloween occasion is on,
/// in place of the plain row of the same day and activity (if there is one), else in addition.</param>
public sealed record ProgrammeItem(int Day, double From, double To, string Activity, string Place, string Title, string? Edition = null)
{
    /// <summary>A stable key for the item (what the server sends a change of).</summary>
    public string Key => FormattableString.Invariant($"{Day}:{Activity}:{From:0.##}{(Edition == null ? "" : "/" + Edition)}");

    /// <summary>"14:30".</summary>
    public static string Clock(double hour)
    {
        double h = ((hour % 24) + 24) % 24;
        int minutes = (int)Math.Round(h * 60);
        return FormattableString.Invariant($"{minutes / 60 % 24:00}:{minutes % 60:00}");
    }

    /// <summary>Where it is held, as the programme reads it: a meal is served in both houses.</summary>
    public string Where => MealRules.IsMeal(Activity) && Place == FurconPlace.Dining
        ? $"{FurconPlace.Title(FurconPlace.Dining)} and {FurconPlace.Title(FurconPlace.HostelCanteen)}" : FurconPlace.Title(Place);

    /// <summary>"14:30-17:00".</summary>
    public string Hours => $"{Clock(From)}-{Clock(To)}";
}

/// <summary>
/// The convention's programme (#2342): a plain table, Wednesday arrival to Sunday farewell, and the pure reading of it the
/// server, the Journal, the HUD and the bots share: what runs <see cref="Now"/> and what comes <see cref="Next"/> on a festival day
/// at a sky hour. Our own programme and wording (the plan's R1): nothing is copied from a real convention. The Halloween
/// editions (<see cref="HalloweenEdition"/>) swap in only while the Halloween occasion runs, which the caller says.
/// </summary>
public static class FurconProgramme
{
    public const string HalloweenEdition = "halloween";

    /// <summary>Days of the convention: Wednesday to Sunday.</summary>
    public const int Days = 5;

    private static ProgrammeItem I(int day, double from, double to, string activity, string place, string title, string? edition = null) =>
        new(day, from, to, activity, place, title, edition);

    /// <summary>The whole programme, plain rows and Halloween editions, in day and start order.</summary>
    public static readonly ProgrammeItem[] Items =
    [
        // ---- day 1, Wednesday: arrival ----
        I(1, 12, 18, FurconActivity.Meet, FurconPlace.HotelLobby, "Arrival and badges at the con desk"),
        I(1, 12, 14, FurconActivity.Lunch, FurconPlace.Dining, "Lunch"),
        I(1, 14, 22, FurconActivity.LoungeHotel, FurconPlace.LoungeHotel, "Fursuit lounge"),
        I(1, 18.5, 20.5, FurconActivity.Dinner, FurconPlace.Dining, "Welcome dinner"),
        I(1, 18.5, 20.5, FurconActivity.Dinner, FurconPlace.Dining, "Welcome dinner with pumpkin soup", HalloweenEdition),
        I(1, 20.5, 23.5, FurconActivity.Bar, FurconPlace.Bar, "Opening night at the bar"),
        I(1, 21, 24, FurconActivity.Campfire, FurconPlace.Campfire, "Campfire on the terrace"),

        // ---- day 2, Thursday: lounges, the walk, the dealers ----
        I(2, 7.5, 10, FurconActivity.Breakfast, FurconPlace.Dining, "Breakfast"),
        I(2, 10, 22, FurconActivity.LoungeHotel, FurconPlace.LoungeHotel, "Fursuit lounge"),
        I(2, 10, 22, FurconActivity.LoungeHostel, FurconPlace.HostelCommon, "Fursuit lounge (hostel)"),
        I(2, 10.5, 12, FurconActivity.Walk, FurconPlace.StationSquare, "Group fursuit walk to the village"),
        I(2, 12, 13.5, FurconActivity.Lunch, FurconPlace.Dining, "Lunch"),
        I(2, 14, 18, FurconActivity.Dealers, FurconPlace.DealersHall, "Dealers' den"),
        I(2, 15, 17, FurconActivity.Pool, FurconPlace.Pool, "Heated pool"),
        I(2, 18.5, 20.5, FurconActivity.Fondue, FurconPlace.Dining, "Cheese fondue night"),
        I(2, 21, 26, FurconActivity.Party, FurconPlace.Ballroom, "Dance party"),

        // ---- day 3, Friday: a hike, the puppet show, the night walk ----
        I(3, 7.5, 10, FurconActivity.Breakfast, FurconPlace.Dining, "Breakfast"),
        I(3, 10, 22, FurconActivity.LoungeHotel, FurconPlace.LoungeHotel, "Fursuit lounge"),
        I(3, 10, 22, FurconActivity.LoungeHostel, FurconPlace.HostelCommon, "Fursuit lounge (hostel)"),
        I(3, 10, 15, FurconActivity.Hike, FurconPlace.Village, "Hike of the day"),
        I(3, 12, 13.5, FurconActivity.Lunch, FurconPlace.Dining, "Lunch"),
        I(3, 15, 17, FurconActivity.Pool, FurconPlace.Pool, "Heated pool"),
        I(3, 18.5, 20, FurconActivity.Dinner, FurconPlace.Dining, "Dinner"),
        I(3, 18.5, 20, FurconActivity.Dinner, FurconPlace.Dining, "Dinner with pumpkin soup", HalloweenEdition),
        I(3, 20, 21.5, FurconActivity.PuppetShow, FurconPlace.Ballroom, "The marmot's puppet show"),
        I(3, 21.75, 23.25, FurconActivity.NightWalk, FurconPlace.StationSquare, "Night walk with torches"),
        I(3, 21.75, 23.25, FurconActivity.NightWalk, FurconPlace.StationSquare, "Spooky lantern walk", HalloweenEdition),
        I(3, 21, 24, FurconActivity.Campfire, FurconPlace.Campfire, "Campfire on the terrace"),
        I(3, 22, 26, FurconActivity.Bar, FurconPlace.Bar, "Bar night"),

        // ---- day 4, Saturday: the dealers, the dance contest, the end party ----
        I(4, 7.5, 10, FurconActivity.Breakfast, FurconPlace.Dining, "Breakfast"),
        I(4, 10, 22, FurconActivity.LoungeHotel, FurconPlace.LoungeHotel, "Fursuit lounge"),
        I(4, 10, 22, FurconActivity.LoungeHostel, FurconPlace.HostelCommon, "Fursuit lounge (hostel)"),
        I(4, 12, 13.5, FurconActivity.Lunch, FurconPlace.Dining, "Lunch"),
        I(4, 13, 18, FurconActivity.Dealers, FurconPlace.DealersHall, "Dealers' den"),
        I(4, 15, 17.5, FurconActivity.DanceContest, FurconPlace.Ballroom, "Fursuit dance contest"),
        I(4, 15, 17.5, FurconActivity.DanceContest, FurconPlace.Ballroom, "Fursuit dance contest: spookiest suit", HalloweenEdition),
        I(4, 18.5, 20.5, FurconActivity.Raclette, FurconPlace.Dining, "Raclette evening"),
        I(4, 21, 27, FurconActivity.EndParty, FurconPlace.Ballroom, "End party"),
        I(4, 21, 27, FurconActivity.EndParty, FurconPlace.Ballroom, "Costume ball and end party", HalloweenEdition),

        // ---- day 5, Sunday: farewell ----
        I(5, 7.5, 11, FurconActivity.Breakfast, FurconPlace.Dining, "Farewell breakfast"),
        I(5, 10, 14, FurconActivity.LoungeHotel, FurconPlace.LoungeHotel, "Fursuit lounge"),
        I(5, 11, 12, FurconActivity.Meet, FurconPlace.StationSquare, "Farewell at the station square"),
    ];

    /// <summary>Whether a row runs in this edition: a plain row unless a Halloween row of its day and activity replaces it.</summary>
    public static bool InEdition(ProgrammeItem item, bool halloween)
    {
        if (item.Edition != null) return halloween && item.Edition == HalloweenEdition;
        if (!halloween) return true;
        foreach (var other in Items)
            if (other.Edition == HalloweenEdition && other.Day == item.Day && other.Activity == item.Activity) return false;
        return true;
    }

    /// <summary>The day's items in this edition, in start order (a day outside 1..<see cref="Days"/> has none).</summary>
    public static List<ProgrammeItem> Day(int day, bool halloween)
    {
        var list = new List<ProgrammeItem>();
        foreach (var item in Items)
            if (item.Day == day && InEdition(item, halloween)) list.Add(item);
        list.Sort(ByStart);
        return list;
    }

    private static int ByStart(ProgrammeItem a, ProgrammeItem b) =>
        a.From != b.From ? a.From.CompareTo(b.From) : Array.IndexOf(Items, a).CompareTo(Array.IndexOf(Items, b));

    /// <summary>
    /// What runs on festival day <paramref name="day"/> at sky hour <paramref name="hour"/> (0-24): the day's items that have begun and
    /// not ended, and the previous day's that run on past midnight. The latest begun first (the headline: a walk over the
    /// all-day lounge), ties in table order.
    /// </summary>
    public static List<ProgrammeItem> Now(int day, double hour, bool halloween)
    {
        var now = new List<ProgrammeItem>();
        foreach (var item in Items)
        {
            if (!InEdition(item, halloween)) continue;
            if (item.Day == day && item.From <= hour && hour < item.To) now.Add(item);
            else if (item.Day == day - 1 && item.To > 24 && hour + 24 < item.To) now.Add(item);   // last night's party, after midnight
        }
        now.Sort((a, b) =>
        {
            double sa = a.Day == day ? a.From : a.From - 24, sb = b.Day == day ? b.From : b.From - 24;
            return sa != sb ? sb.CompareTo(sa) : Array.IndexOf(Items, a).CompareTo(Array.IndexOf(Items, b));
        });
        return now;
    }

    /// <summary>
    /// The next item to begin after <paramref name="hour"/> of day <paramref name="day"/>: later that day, else the first item of the
    /// next day; null after the last day's last item.
    /// </summary>
    public static ProgrammeItem? Next(int day, double hour, bool halloween)
    {
        for (int d = Math.Max(day, 1); d <= Days; d++)
            foreach (var item in Day(d, halloween))
                if (d > day || item.From > hour) return item;
        return null;
    }

    /// <summary>The item with this key, or null.</summary>
    public static ProgrammeItem? ByKey(string key) => Array.Find(Items, i => i.Key == key);

    /// <summary>What is wrong with the table, for the tests; empty when it is sound.</summary>
    public static List<string> Problems()
    {
        var p = new List<string>();
        var keys = new HashSet<string>();
        foreach (var i in Items)
        {
            if (!keys.Add(i.Key)) p.Add($"key {i.Key} twice");
            if (i.Day < 1 || i.Day > Days) p.Add($"{i.Key}: day out of range");
            if (i.From < 0 || i.From >= 24 || i.To <= i.From || i.To > 30) p.Add($"{i.Key}: hours {i.From}-{i.To}");
            if (Array.IndexOf(FurconActivity.All, i.Activity) < 0) p.Add($"{i.Key}: unknown activity");
            if (Array.IndexOf(FurconPlace.All, i.Place) < 0) p.Add($"{i.Key}: unknown place");
            if (i.Title.Length == 0) p.Add($"{i.Key}: no title");
            if (i.Edition is { } e && e != HalloweenEdition) p.Add($"{i.Key}: unknown edition {e}");
        }
        return p;
    }
}
