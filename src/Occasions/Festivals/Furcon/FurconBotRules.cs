// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Bots (phase 6)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>What a convention bot is up to for a while (#2342, phase 6).</summary>
public enum BotErrandKind
{
    /// <summary>Stand about at a place, now and then a wave (a photo group at the station square, a chat in the village).</summary>
    Stroll,
    /// <summary>Sit in a fursuit lounge until cool.</summary>
    Lounge,
    /// <summary>Sit at the dining hall's table and have the meal of the window.</summary>
    Meal,
    /// <summary>Order an alcohol-free drink at the bar.</summary>
    Drink,
    /// <summary>Dance on the ballroom floor at a party.</summary>
    Dance,
    /// <summary>Enter the dance contest and dance on the stage when it is the bot's turn.</summary>
    Contest,
    /// <summary>Stand in the ballroom and watch (the show, the contest's turns), cheering a dancer now and then.</summary>
    Audience,
    /// <summary>Browse a stall of the dealers' den (no buying).</summary>
    Browse,
    /// <summary>Join a visitor's open meet and go to its place.</summary>
    Meet,
    /// <summary>Sit round the campfire.</summary>
    Campfire,
    /// <summary>Join the group walk and follow the lead.</summary>
    Walk,
    /// <summary>Rest in the hotel lobby or the hostel's common room (the quiet hours).</summary>
    Rest,
    /// <summary>Ask the ballroom's DJ for a song at a party (rarely, and never before a visitor).</summary>
    Song,
}

/// <summary>One errand: what, where, an index (a stall, a drink, a meet's id), how long, and a key for "done once per programme item".</summary>
public readonly record struct BotErrand(BotErrandKind Kind, string Place, int Index, double Seconds, string Key)
{
    public static readonly BotErrand None = new(BotErrandKind.Stroll, "", 0, 0, "");
}

/// <summary>What a bot knows when it picks its next errand (#2342).</summary>
public readonly record struct ErrandContext(IReadOnlyList<ProgrammeItem> Now, bool Halloween, double Hour, int Number, int Round, bool Suit, float Heat,
    IReadOnlySet<string> Done, IReadOnlyList<int> OpenMeets, int ContestEntries, bool MusicOff = false);

/// <summary>
/// The convention bots' rules (#2342, phase 6): how many are on site, where they go next, and the limits that keep them the crowd and never the winners. Pure.
/// <list type="bullet">
/// <item>They exist only while a visitor is on site (<see cref="PresenceReach"/>) and are freed only out of sight (<see cref="HideDistance"/>); they arrive
/// at a spawn spot at least <see cref="SpawnDistance"/> from every visitor.</item>
/// <item>A bot is never paid Batzen (<c>FestivalService.Award</c> refuses a negative id), never placed or given a rosette (<see cref="ContestRun"/>),
/// weighs <see cref="ContestRules.BotWeight"/> in a vote, never opens a meet or claims a table, and leaves the last <see cref="ContestRules.BotReserve"/> places of a contest
/// and <see cref="MeetRules.BotReserve"/> of a meet to visitors.</item>
/// <item>Nobody enters the pool: a bot cannot climb out of the tub (<see cref="ErrandFor"/> sends the pool's hours to the terrace instead).</item>
/// </list>
/// </summary>
public static class FurconBotRules
{
    /// <summary>Suited and plain bots on site at the busiest hours (the plan's default).</summary>
    public const int Peak = 30;

    /// <summary>
    /// The cap a server starts with: the most bodies that keep its p99 frame under 16 ms (measured: 16 bots 6.9 / 15.7 ms p50 / p99, 20 bots 8.2 / 17.2, 30 bots
    /// 11.8 / 24.2; ordinary bots cost the same). <c>--furconbotcount 30</c> brings the whole <see cref="Peak"/>.
    /// </summary>
    public const int DefaultCap = 16;

    /// <summary>Bots in the quiet hours: a few guests in the hotel and the hostel.</summary>
    public const int Night = 6;

    /// <summary>A visitor within the site's radius plus this brings the bots (metres).</summary>
    public const double PresenceReach = 120;

    /// <summary>A bot is freed only when every visitor is farther than this (out of sight, metres).</summary>
    public const double HideDistance = 90;

    /// <summary>A bot arrives at a spawn spot at least this far from every visitor (metres).</summary>
    public const double SpawnDistance = 70;

    /// <summary>How many bots appear or go in one second's step: a crowd arrives a few at a time, never in a burst.</summary>
    public const int PerStep = 2;

    /// <summary>One bot in this many wears no suit (a fan in plain clothes).</summary>
    public const int PlainOneIn = 5;

    /// <summary>Whether bot number <paramref name="n"/> wears a suit.</summary>
    public static bool Suited(int n) => n % PlainOneIn != 0;

    /// <summary>How many bots the programme wants now: the peak for the contest, the show and the parties, fewer for the rest, a few at night; capped by <paramref name="budget"/>.</summary>
    public static int Population(IEnumerable<ProgrammeItem> now, int budget)
    {
        int want = Night;
        foreach (var i in now)
        {
            int n = i.Activity switch
            {
                FurconActivity.DanceContest or FurconActivity.PuppetShow or FurconActivity.Party or FurconActivity.EndParty => Peak,
                FurconActivity.Dealers => 26,
                FurconActivity.Walk or FurconActivity.NightWalk or FurconActivity.Campfire or FurconActivity.Bar => 22,
                FurconActivity.Fondue or FurconActivity.Raclette or FurconActivity.Dinner or FurconActivity.Lunch or FurconActivity.Breakfast => 20,
                FurconActivity.LoungeHotel or FurconActivity.LoungeHostel or FurconActivity.Hike or FurconActivity.Pool or FurconActivity.Meet => 14,
                _ => Night,
            };
            want = Math.Max(want, n);
        }
        return Math.Clamp(Math.Min(want, budget), 0, Peak);
    }

    /// <summary>Whether a distance to the nearest visitor lets a bot be freed (it cannot be seen).</summary>
    public static bool CanVanish(double nearestVisitor) => nearestVisitor > HideDistance;

    /// <summary>Whether a spawn spot is far enough from the nearest visitor.</summary>
    public static bool CanAppear(double nearestVisitor) => nearestVisitor >= SpawnDistance;

    /// <summary>The emotes a bot dances at a party (the dances of the wheel: Floss, Macarena, YMCA, chicken dance, cabbage patch, robot, running man, sprinkler, shuffle).</summary>
    public static readonly int[] DanceEmotes = [10, 11, 12, 13, 14, 16, 22, 24, 34];

    /// <summary>How far inside the dance floor's edge a dancer's spot is, and how near to it a bot must come (less, so it always stands on the floor), metres.</summary>
    public const float DanceMargin = 0.7f, DanceArrive = 0.6f;

    /// <summary>Dancer <paramref name="n"/>'s own turn off facing the stage, rad: up to a quarter radian (14 degrees) either way, so a crowd faces the stage without standing in ranks.</summary>
    public static float DanceTurn(int n) => ((int)((long)(n & int.MaxValue) * 7919 % 11) - 5) * 0.05f;

    /// <summary>The distance between two dancers' spots (metres).</summary>
    public const float DanceSpacing = 1.2f;

    /// <summary>
    /// Where dancer <paramref name="n"/> stands on a dance floor of <paramref name="w"/> by <paramref name="d"/> metres whose centre is (<paramref name="cx"/>, <paramref name="cz"/>),
    /// turned by quarter <paramref name="turns"/> as the plan's furniture is: a grid spot of its own, consecutive dancers far apart, a second layer between the first when the floor is full.
    /// </summary>
    public static (float X, float Z) DanceSpot(int n, float cx, float cz, float w, float d, int turns)
    {
        float uw = Math.Max(0, w - 2 * DanceMargin), ud = Math.Max(0, d - 2 * DanceMargin);
        int cols = 1 + (int)(uw / DanceSpacing), rows = 1 + (int)(ud / DanceSpacing), cells = cols * rows;
        n &= int.MaxValue;
        int step = Math.Max(1, (int)(cells * 0.382f));
        while (Gcd(step, cells) != 1) step++;
        int k = (int)((long)n * step % cells);
        float sx = cols > 1 ? uw / (cols - 1) : 0, sz = rows > 1 ? ud / (rows - 1) : 0, half = n / cells % 2 * 0.5f;
        float x = Math.Min(uw / 2, -uw / 2 + (k % cols + half) * sx), z = Math.Min(ud / 2, -ud / 2 + (k / cols + half) * sz);
        float a = turns * MathF.PI / 2, c = MathF.Cos(a), s = MathF.Sin(a);
        return (cx + x * c + z * s, cz - x * s + z * c);
    }

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

    /// <summary>The emotes for a photo pose and a cheer: wave, cheer, fist pump, clap.</summary>
    public static readonly int[] PoseEmotes = [0, 1, 6, 4];

    /// <summary>Whether bot <paramref name="n"/> goes into the dance contest at all (about one in five).</summary>
    public static bool Entrant(int n) => n % 5 == 2;

    /// <summary>Whether bot <paramref name="n"/> cheers the dancer of turn <paramref name="turn"/> (a seeded liking, two in three).</summary>
    public static bool Likes(int n, int turn) => (uint)(n * 2654435761u + (uint)turn * 40503u) % 3 != 0;

    /// <summary>Where bot <paramref name="n"/> eats: one in three stays at the hostel and eats in its canteen.</summary>
    public static string MealAt(int n) => n % 3 == 0 ? FurconPlace.HostelCanteen : FurconPlace.Dining;

    /// <summary>The stall a bot browses (the five with goods).</summary>
    public static int StallOf(int n, int round) => (n + round) % 5;

    /// <summary>
    /// The next errand: every running item of the programme offers one with a weight, the places that are always there add strolls, and a hot suit
    /// wants a lounge. The pick is seeded by the bot and its round, so a replay of the same programme moment gives the same crowd.
    /// </summary>
    public static BotErrand ErrandFor(ErrandContext c)
    {
        var opts = new List<(double W, BotErrand Errand)>(16);
        void Add(double w, BotErrandKind kind, string place, int index = 0, double seconds = 60, string key = "")
        {
            if (key.Length > 0 && c.Done.Contains(key)) return;
            opts.Add((w, new BotErrand(kind, place, index, seconds, key)));
        }
        bool hot = c.Suit && c.Heat >= 0.6f;
        foreach (var i in c.Now)
        {
            string key = i.Key;
            switch (i.Activity)
            {
                case FurconActivity.Breakfast or FurconActivity.Lunch or FurconActivity.Dinner or FurconActivity.Fondue or FurconActivity.Raclette:
                    Add(6, BotErrandKind.Meal, MealAt(c.Number), 0, 50, "meal|" + key);
                    break;
                case FurconActivity.DanceContest:
                    if (Entrant(c.Number) && c.ContestEntries < ContestRules.MaxBotContestants) Add(8, BotErrandKind.Contest, FurconPlace.Stage, 0, 240, "contest|" + key);
                    Add(5, BotErrandKind.Audience, FurconPlace.Stage, 0, 90);
                    break;
                case FurconActivity.PuppetShow:
                    Add(7, BotErrandKind.Audience, FurconPlace.Stage, 0, 100);
                    break;
                case FurconActivity.Party or FurconActivity.EndParty:
                    Add(8, BotErrandKind.Dance, FurconPlace.Ballroom, 0, 45 + c.Number % 4 * 15);
                    if (!c.MusicOff) Add(0.4, BotErrandKind.Song, FurconPlace.Ballroom, 0, 40, "song|" + key);   // one errand in thirty or so; the DJ takes one bot in a quarter of an hour
                    break;
                case FurconActivity.Bar:
                    Add(3.5, BotErrandKind.Drink, FurconPlace.Bar, c.Number % DrinkRules.FreeCount, 30, "drink|" + key);
                    break;
                case FurconActivity.Dealers:
                    Add(4, BotErrandKind.Browse, FurconPlace.Stall(StallOf(c.Number, c.Round)), StallOf(c.Number, c.Round), 35);
                    break;
                case FurconActivity.Campfire:
                    Add(4.5, BotErrandKind.Campfire, FurconPlace.Campfire, 0, 80);
                    break;
                case FurconActivity.Walk or FurconActivity.NightWalk:
                    Add(8, BotErrandKind.Walk, FurconPlace.StationSquare, 0, 400, "walk|" + key);
                    break;
                case FurconActivity.LoungeHotel:
                    if (c.Suit) Add(1.5 + (hot ? 9 : 0), BotErrandKind.Lounge, FurconPlace.LoungeHotel, 0, 90);
                    break;
                case FurconActivity.LoungeHostel:
                    if (c.Suit && c.Number % 3 == 0) Add(1.5 + (hot ? 9 : 0), BotErrandKind.Lounge, FurconPlace.HostelCommon, 0, 90);
                    break;
                case FurconActivity.Pool:
                    // never the pool (a bot cannot climb out of the tub): the terrace beside it
                    Add(2.5, BotErrandKind.Stroll, FurconPlace.Terrace, 0, 45);
                    break;
                case FurconActivity.Hike:
                    Add(2, BotErrandKind.Stroll, FurconPlace.Village, 0, 45);
                    break;
                case FurconActivity.Meet:
                    Add(2.5, BotErrandKind.Stroll, i.Place, 0, 40);
                    break;
            }
        }
        // a visitor's meet on the board
        if (c.OpenMeets.Count > 0) Add(3.5, BotErrandKind.Meet, "", c.OpenMeets[(c.Number + c.Round) % c.OpenMeets.Count], 70);
        // a hot suit cools down in the lounge whatever the hour
        if (hot) Add(12, BotErrandKind.Lounge, FurconPlace.LoungeHotel, 0, 90);
        // the places that are always there
        Add(1.6, BotErrandKind.Stroll, FurconPlace.StationSquare, c.Number % 2, 40);   // index 1: a photo group, posing
        Add(1.0, BotErrandKind.Stroll, FurconPlace.Village, 0, 40);
        Add(1.0, BotErrandKind.Stroll, FurconPlace.Terrace, 0, 40);
        Add(1.4, BotErrandKind.Rest, FurconPlace.HotelLobby, 0, 50);
        Add(0.9, BotErrandKind.Rest, FurconPlace.HostelCommon, 0, 50);
        Add(0.9, BotErrandKind.Rest, c.Number % 3 == 0 ? FurconPlace.HostelConference : FurconPlace.Conference, 0, 70);   // sat at the table
        if (c.Now.Count == 0) Add(4, BotErrandKind.Rest, c.Number % 2 == 0 ? FurconPlace.HotelLobby : FurconPlace.HostelCommon, 0, 90);

        double total = 0;
        foreach (var (w, _) in opts) total += w;
        var rng = new Random(unchecked(c.Number * 7919 + c.Round * 104729 + (int)(c.Hour * 60)));
        double r = rng.NextDouble() * total;
        foreach (var (w, e) in opts)
        {
            r -= w;
            if (r <= 0) return e;
        }
        return opts[^1].Errand;
    }
}
