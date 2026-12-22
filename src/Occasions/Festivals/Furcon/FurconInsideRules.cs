// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Insides (phase 2)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// What a fursuit wearer is doing, as the server reads it once a second (#2342): the inputs of <see cref="SuitHeatRules.Step"/>.
/// </summary>
public readonly record struct SuitContext(bool Suit, bool OnSite, bool Outdoors, bool Daytime, bool Dancing, bool SeatedInLounge, bool FanNear);

/// <summary>
/// The suit's heat (#2342, <c>docs/plans/furcon-hasliberg.md</c> "Two fursuit lounges"): one number 0 (cool) to 1 (hot) per suit wearer, held by
/// the server. It rises slowly outdoors in the daytime and while dancing, and falls on its own a little, faster seated in a lounge and fastest
/// seated in a lounge near a fan. It is not a punishment: a cool suit (under <see cref="Cool"/>) only gives a small cosmetic sparkle and, with a
/// rest in a lounge during a lounge window, the lounge stamp. Pure, a second at a time; the wire carries it only when a tenth changes.
/// </summary>
public static class SuitHeatRules
{
    /// <summary>A suit under this is cool: the sparkle, and the lounge stamp counts.</summary>
    public const float Cool = 0.3f;

    /// <summary>Per second: 12 minutes outdoors in the sun from cool to hot, 5 minutes dancing, 40 minutes just walking indoors.</summary>
    public const float RiseSun = 1f / 720f, RiseDance = 1f / 300f, RiseIndoors = 1f / 2400f;

    /// <summary>Per second, falling: 40 s seated by a fan, 150 s seated in a lounge, 15 minutes standing in the shade or at night.</summary>
    public const float FallFan = 1f / 40f, FallLounge = 1f / 150f, FallIdle = 1f / 900f;

    /// <summary>Daylight for the sun's rise: the sky hour from morning to evening.</summary>
    public static bool IsDaytime(double hour) => hour >= 8 && hour < 19;

    /// <summary>
    /// The heat after <paramref name="dt"/> seconds in <paramref name="c"/>. Dancing and the sun add; a rest in a lounge takes away, more by a fan.
    /// Dancing wins over a seat (a body cannot be both). Off site, or without a suit, it only cools. Clamped to 0..1.
    /// </summary>
    public static float Step(float heat, SuitContext c, float dt)
    {
        float rate;
        if (!c.Suit || !c.OnSite) rate = -FallFan;
        else if (c.Dancing) rate = RiseDance;
        else if (c.SeatedInLounge) rate = c.FanNear ? -FallFan : -FallLounge;
        else if (c.Outdoors && c.Daytime) rate = RiseSun;
        else if (!c.Outdoors && !c.SeatedInLounge && heat < 0.6f) rate = RiseIndoors;
        else rate = -FallIdle;
        return Math.Clamp(heat + rate * dt, 0f, 1f);
    }

    /// <summary>The wire's value: tenths 0..10.</summary>
    public static int Tenths(float heat) => (int)Math.Clamp(Math.Round(heat * 10f, MidpointRounding.AwayFromZero), 0, 10);

    /// <summary>Whether a suit is cool (the sparkle and the lounge stamp), from the wire's tenths.</summary>
    public static bool IsCool(int tenths) => tenths <= 2;

    /// <summary>How the HUD names it: "cool", "warm" or "hot".</summary>
    public static string Word(int tenths) => tenths <= 2 ? "cool" : tenths <= 6 ? "warm" : "hot";
}

/// <summary>One of the bar's free drinks (#2342): its name, size and strength (the alcohol model reads these).</summary>
public sealed record FurconDrink(string Id, string Name, double Ml, double Abv, string Blurb)
{
    public bool Alcoholic => Abv > 0;
}

/// <summary>
/// The hotel bar's drinks and who may order them (#2342): three alcohol-free ones first, then three cocktails. Free (no Batzen), one per
/// player per 20 minutes, while a bar item of the programme runs. A bot may order only an alcohol-free one. Pure.
/// </summary>
public static class DrinkRules
{
    /// <summary>The list in the bar's order: the alcohol-free ones first (the owner's choice).</summary>
    public static readonly FurconDrink[] Menu =
    [
        new("alpine-spritz", "Alpine spritz", 200, 0, "elderflower, mint and soda"),
        new("berry-fizz", "Berry fizz", 200, 0, "red berries and ginger"),
        new("cucumber-cooler", "Cucumber cooler", 200, 0, "cucumber, lime and tonic"),
        new("rose-spritz", "Rose spritz", 200, 0.08, "rose wine, soda and a petal"),
        new("mountain-mule", "Mountain mule", 200, 0.10, "vodka, ginger beer and lime"),
        new("kirsch-punch", "Kirsch punch", 200, 0.12, "kirsch, cherry and cinnamon"),
    ];

    /// <summary>How many of the menu's first entries are alcohol-free.</summary>
    public const int FreeCount = 3;

    /// <summary>One drink per player in this many seconds.</summary>
    public const double CooldownSeconds = 20 * 60;

    /// <summary>How near the counter a player must stand, m.</summary>
    public const float Reach = 2.2f;

    /// <summary>Why a drink is refused, or null when it may be served.</summary>
    public static string? Refusal(int kind, bool bot, bool barOpen, bool atBar, double now, double lastServed)
    {
        if (kind < 0 || kind >= Menu.Length) return "There is no such drink.";
        if (!barOpen) return "The bar is closed: it opens in the evening.";
        if (!atBar) return "Come to the bar first.";
        if (bot && Menu[kind].Alcoholic) return "A bot takes only an alcohol-free drink.";
        if (now - lastServed < CooldownSeconds) return $"One drink every 20 minutes: wait {Math.Ceiling((CooldownSeconds - (now - lastServed)) / 60):0} more.";
        return null;
    }

    /// <summary>The barman's word as he puts a drink down.</summary>
    public static string Served(int kind) => $"One {Menu[kind].Name.ToLowerInvariant()}. Cheers!";

    /// <summary>The barman's word when someone comes to talk: the bar shut, their next drink still to come, or what will it be.</summary>
    public static string Greeting(bool open, double wait, bool suit) =>
        !open ? "Hello! I pour in the evening, come back then."
        : wait > 0 ? $"You again, welcome back! Your next one is in {Minutes(wait)}."
        : suit ? "Hello, lovely fur! What may I pour you?" : "Hello! What may I pour you?";

    /// <summary>The menu's last line: free, and when the next one is.</summary>
    public static string WaitLine(double wait) => wait > 0 ? $"Next drink in {Minutes(wait)}" : "Free, one drink every 20 minutes";

    /// <summary>A drink's detail in the menu: its strength in whole per cent, or that it has none.</summary>
    public static string Strength(in FurconDrink d) => d.Alcoholic ? $"{(int)Math.Round(d.Abv * 100)}% alcohol" : "alcohol-free";

    private static string Minutes(double seconds) => $"{(int)Math.Ceiling(seconds / 60)} min";
}

/// <summary>What a meal at a table of the dining room or the hostel's canteen gives (#2342), and when: the meal windows of the programme.</summary>
public static class MealRules
{
    /// <summary>The seconds the stamina buff <c>Fed</c> lasts after a meal.</summary>
    public const float FedSeconds = 240f;

    /// <summary>The Batzen of a meal's stamp.</summary>
    public const int Batzen = 6;

    /// <summary>Whether an activity is a meal at the dining room.</summary>
    public static bool IsMeal(string activity) =>
        activity is FurconActivity.Breakfast or FurconActivity.Lunch or FurconActivity.Dinner or FurconActivity.Fondue or FurconActivity.Raclette;

    /// <summary>The meal window running now, or null: the first running item that is a meal (served in the dining room and in the hostel's canteen).</summary>
    public static ProgrammeItem? Window(IEnumerable<ProgrammeItem> now)
    {
        foreach (var i in now)
            if (IsMeal(i.Activity) && i.Place == FurconPlace.Dining) return i;
        return null;
    }

    /// <summary>Pumpkin soup is served at dinner while Halloween runs (its programme row says so).</summary>
    public static bool Soup(ProgrammeItem item, bool halloween) =>
        halloween && item.Activity == FurconActivity.Dinner;

    /// <summary>What a meal is called on the stamp line.</summary>
    public static string Dish(ProgrammeItem item, bool halloween) => item.Activity switch
    {
        FurconActivity.Breakfast => "breakfast",
        FurconActivity.Lunch => "lunch",
        FurconActivity.Fondue => "cheese fondue",
        FurconActivity.Raclette => "raclette",
        _ => Soup(item, halloween) ? "dinner with pumpkin soup" : "dinner",
    };

    /// <summary>The fondue and the raclette are the evenings' pot: the dining tables take one only then (<c>FurconService.PotTableAt</c>).</summary>
    public static bool IsPotEvening(ProgrammeItem item) => item.Activity is FurconActivity.Fondue or FurconActivity.Raclette;
}
