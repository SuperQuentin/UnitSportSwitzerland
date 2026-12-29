using System.Globalization;
using System.Text;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>What colour a text of a board has.</summary>
public enum InfoTone : byte { Plain, Head, Dim, Good, Warn, Bad }

public readonly record struct InfoCell(string Text, InfoTone Tone = InfoTone.Plain);

/// <summary>A column: its share of the board's width, and whether it is read from the right.</summary>
public readonly record struct InfoColumn(float Share, bool Right = false)
{
    /// <summary>The longest texts it can have, where they are known (#3403): it is as wide as they need, and the columns without (free text) give way. Null: free text.</summary>
    public IReadOnlyList<string>? Holds { get; init; }
}

/// <summary>
/// All a board shows, as text in rows: what is drawn, compared to know whether to draw again, and logged by the check that
/// every peer has the same.
/// </summary>
public sealed class InfoSheet
{
    public required InfoColumn[] Columns { get; init; }
    public List<InfoCell[]> Rows { get; } = [];
    /// <summary>The rows there is room for: a board does not change its letters' size with the traffic.</summary>
    public required int Lines { get; set; }

    /// <summary>The same for two sheets that look the same.</summary>
    public string Key()
    {
        var s = new StringBuilder();
        foreach (var r in Rows) { foreach (var c in r) s.Append(c.Text).Append('\t').Append((char)('0' + (int)c.Tone)); s.Append('\n'); }
        return s.ToString();
    }
}

/// <summary>
/// What a terminal has of an airport's desks, belts and gates. The schedule counts desks and belts for the whole airport, by
/// rule where nothing is known: beyond what stands here they are counted round again, on every board and in every
/// announcement alike. A gate goes by its aircraft's stand, so a board and the door under it always have the same name.
/// </summary>
public sealed record InfoPlace(int Desks, int Belts, IReadOnlyDictionary<string, string> GateOfStand)
{
    /// <summary>The second country with a sector here (#3027), and what of the desks and belts is its: the last of them. A departure has the desks of its country's part, an arrival the belts of the part its gate is in.</summary>
    public SecondCountry? Second { get; init; }
    public int SectorDesks { get; init; }
    public int SectorBelts { get; init; }
    private IReadOnlySet<string> SectorGates { get; init; } = new HashSet<string>();

    private IReadOnlySet<string> SectorRefs { get; init; } = new HashSet<string>();

    /// <summary>The sector a departure is checked in in: the second country's for one inside that country, else null.</summary>
    public SecondCountry? SectorOf(Flight f) => Second?.Takes(f.Other.Country) == true ? Second : null;
    /// <summary>The sector its gate is in: where who lands comes out, follows the signs and finds the bags, wherever they come from.</summary>
    public SecondCountry? GateSector(Flight f) => InSector(f.Stand, f.Gate) ? Second : null;
    /// <summary>The same for a stand, or a gate's name where the stand is not of this building.</summary>
    public bool InSector(string? stand, string? gate) => Second != null && (stand != null && GateOfStand.ContainsKey(stand) ? SectorGates.Contains(stand) : gate != null && SectorRefs.Contains(gate));
    public bool IsSectorDesk(int number) => SectorDesks > 0 && number > Desks - SectorDesks;
    public bool IsSectorBelt(int number) => SectorBelts > 0 && number > Belts - SectorBelts;

    /// <summary>A number of the schedule counted round among those a flight has: of <paramref name="all"/>, the last <paramref name="sector"/> are the second country's.</summary>
    private static int Round(int number, int all, int sector, bool second)
    {
        var (first, n) = sector <= 0 ? (0, all) : second ? (all - sector, sector) : (0, all - sector);
        return first + (number - 1) % Math.Max(1, n) + 1;
    }

    /// <summary>The cabins to the airport's other buildings, and whether one goes with them to the street.</summary>
    public IReadOnlyList<TerminalPassage> Ways { get; init; } = [];
    public bool Dock { get; init; }

    public static InfoPlace Of(TerminalPlan plan)
    {
        int Last(string what, bool home = false) => plan.Anchors.Where(a => a.Kind == AnchorKind.Board && !(home && plan.Zones[a.Zone].Land != null) && a.Ref?.StartsWith(what, StringComparison.Ordinal) == true)
            .Select(a => int.TryParse(a.Ref!.Split(' ', '-')[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0).DefaultIfEmpty(0).Max();
        return new InfoPlace(Last("desks"), Last("belt"), plan.Gates.GroupBy(g => g.Stand, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Ref, StringComparer.Ordinal))
            { Second = plan.Second, SectorDesks = plan.Second == null ? 0 : Last("desks") - Last("desks", true), SectorBelts = plan.Second == null ? 0 : Last("belt") - Last("belt", true),
                SectorGates = plan.Gates.Where(g => plan.Zones[g.Zone].Land != null).Select(g => g.Stand).ToHashSet(StringComparer.Ordinal),
                SectorRefs = plan.Gates.Where(g => plan.Zones[g.Zone].Land != null).Select(g => g.Ref).ToHashSet(StringComparer.Ordinal),
                Ways = [.. plan.Stations.Select(s => s.Way)], Dock = plan.Role == TerminalRole.Satellite };
    }

    public string? Gate(Flight f) => f.Stand is { } s && GateOfStand.TryGetValue(s, out string? gate) ? gate : f.Gate;

    public int Belt(Flight f) => f.Belt <= 0 || Belts <= 0 ? f.Belt : Belt(f.Belt, GateSector(f) != null);
    /// <summary>A belt of the schedule as it is here, for one who lands at a gate of the second country's part or not.</summary>
    public int Belt(int number, bool second) => Belts <= 0 ? 0 : Round(Math.Max(1, number), Belts, SectorBelts, second);

    /// <summary>Whether a flight is taken at one of a row of desks.</summary>
    public bool Takes(Flight f, int first, int last)
    {
        bool second = SectorOf(f) != null;
        for (int k = 0; k < f.Desks && f.FirstDesk > 0; k++)
            if (Round(f.FirstDesk + k, Math.Max(1, Desks), SectorDesks, second) is var d && d >= first && d <= last) return true;
        return false;
    }
}

/// <summary>What a board of the plan is for, from its anchor's name: <c>departures</c>, <c>desks 1-5</c>, <c>gate 12</c>…</summary>
public readonly record struct InfoBoard(string Kind, int First, int Last, string Gate)
{
    public static InfoBoard Of(string? name)
    {
        static int Number(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
        string[] r = (name ?? "").Split(' ', 2);
        if (r.Length < 2) return new(r[0], 0, 0, "");
        string[] of = r[1].Split('-');
        return r[0] == "gate" ? new(r[0], 0, 0, r[1]) : new(r[0], Number(of[0]), Number(of[^1]), "");
    }

    /// <summary>The second country whose part of the building it hangs in (#3027): in its language, and the tables with its flights alone.</summary>
    public SecondCountry? Sector { get; init; }
    private StreetLanguage[] Lang(StreetLanguage[] place) => InfoWords.Languages(place, Sector);

    public static InfoBoard Of(TerminalPlan plan, TerminalAnchor board) => Of(board.Ref) with { Sector = plan.Zones[board.Zone].Land != null ? plan.Second : null };

    /// <summary>The flights a table is of, null for the board of one desk, belt or gate.</summary>
    public FlightDirection? Table => Kind switch { "desks" or "belt" or "gate" or "cabin" => null, "arrivals" => FlightDirection.Arrival, _ => FlightDirection.Departure };

    public InfoSheet Sheet(FlightPlanBook book, InfoPlace site, DateTime now, FlightClockMode mode, StreetLanguage[] lang) => Kind switch
    {
        "desks" => InfoBoards.Desks(book, site, First, Last, now, Lang(lang)),
        "belt" => InfoBoards.Belt(book, site, First, now, Lang(lang)),
        "cabin" => InfoBoards.Cabin(site, First, lang),
        "gate" => InfoBoards.Gate(book, site, Gate, now, mode, Lang(lang)),
        _ => InfoBoards.Table(book, site, Table!.Value, now, mode, Lang(lang), Sector != null),
    };
}

/// <summary>The boards of an airport (#2608) as a function of its flights and the moment: the same on every peer.</summary>
public static class InfoBoards
{
    /// <summary>Flights on a page, the most pages, and how long one stands.</summary>
    public const int Flights = 10, Pages = 5, PageSeconds = 12;
    private static readonly string[] Clock = ["00:00"], Little = [];
    /// <summary>A flight is on the boards this long before, hours.</summary>
    private const double Ahead = 3.5;

    /// <summary>Departures or arrivals: a title, the columns' names, the next flights, a page after the other when they are many. In the second country's sector: its flights alone.</summary>
    public static InfoSheet Table(FlightPlanBook book, InfoPlace site, FlightDirection way, DateTime now, FlightClockMode mode, StreetLanguage[] lang, bool sector = false)
    {
        bool arrive = way == FlightDirection.Arrival;
        var sheet = new InfoSheet { Lines = Flights + 2, Columns = [new(0.075f) { Holds = Clock }, new(0.2f), new(0.2f), new(0.095f) { Holds = book.LongestNumbers }, new(0.07f) { Holds = Little }, new(0.36f)] };
        var flights = sector ? book.Board(way, now, 8 * Flights * Pages).Where(f => (arrive ? site.GateSector(f) : site.SectorOf(f)) != null).Take(Flights * Pages).ToList() : book.Board(way, now, Flights * Pages);
        int near = flights.Count(f => f.Scheduled <= now.AddHours(Ahead));
        int pages = Math.Clamp((near + Flights - 1) / Flights, 1, Pages), page = (int)(now.Ticks / (TimeSpan.TicksPerSecond * PageSeconds) % pages);
        string title = InfoWords.Of(arrive ? InfoWord.Arrivals : InfoWord.Departures, lang);
        if (sector) title += $"  {InfoWords.Sector(site.Second!.Country, lang[0])}";
        sheet.Rows.Add([new(pages > 1 ? $"{title}  {Number(page + 1)}/{Number(pages)}" : title, InfoTone.Head)]);
        InfoCell Head(InfoWord w) => new(InfoWords.Of(w, lang[0]), InfoTone.Dim);
        sheet.Rows.Add([Head(InfoWord.Time), Head(arrive ? InfoWord.From : InfoWord.To), Head(InfoWord.Airline), Head(InfoWord.Flight), Head(arrive ? InfoWord.Belt : InfoWord.Gate), Head(InfoWord.Remarks)]);
        foreach (var f in flights.Skip(page * Flights).Take(Flights))
        {
            string place = arrive ? site.Belt(f) is > 0 and var b ? Number(b) : "" : now >= f.At(FlightEventKind.GateShown) ? site.Gate(f) ?? "" : "";
            sheet.Rows.Add([Time(f), new(f.Other.City), new(f.Airline.Name), new(f.Number), new(place), Remark(f, now, mode, lang)]);
        }
        if (sheet.Rows.Count == 2) sheet.Rows.Add([new(""), new(InfoWords.Of(InfoWord.NoFlights, lang), InfoTone.Dim)]);
        // a small airport's few flights in larger letters
        if (pages == 1) sheet.Lines = Math.Clamp(sheet.Rows.Count, 8, Flights + 2);
        return sheet;
    }

    /// <summary>Over five check-in desks: the flights taken there now.</summary>
    public static InfoSheet Desks(FlightPlanBook book, InfoPlace site, int first, int last, DateTime now, StreetLanguage[] lang)
    {
        var sheet = new InfoSheet { Lines = 4, Columns = [new(0.4f), new(0.16f) { Holds = book.LongestNumbers }, new(0.32f), new(0.12f, true) { Holds = Clock }] };
        sheet.Rows.Add([new($"{InfoWords.Of(InfoWord.CheckIn, lang)}  {Number(first)}–{Number(last)}{(site.IsSectorDesk(first) ? $"  {InfoWords.Country(site.Second!.Country, lang[0])}" : "")}", InfoTone.Head)]);
        foreach (var f in Open(book, FlightEventKind.CheckInOpens, FlightEventKind.CheckInCloses, now))
            if (site.Takes(f, first, last) && sheet.Rows.Count < sheet.Lines)
                sheet.Rows.Add([new(f.Airline.Name), new(f.Number), new(f.Other.City), Time(f)]);
        // any desk serves a player for any flight until its gate closes (#2935): closed is said only when there is none
        if (sheet.Rows.Count == 1)
            sheet.Rows.Add([Open(book, FlightEventKind.CheckInOpens, FlightEventKind.GateClosed, now).Any(f => !f.Cancelled && (site.SectorOf(f) != null) == site.IsSectorDesk(first))
                ? new(InfoWords.Of(InfoWord.AllFlights, lang)) : new(InfoWords.Of(InfoWord.Closed, lang), InfoTone.Dim)]);
        return sheet;
    }

    /// <summary>At a gate: the flight that leaves next from it, once the gate is given out.</summary>
    public static InfoSheet Gate(FlightPlanBook book, InfoPlace site, string gate, DateTime now, FlightClockMode mode, StreetLanguage[] lang)
    {
        var sheet = new InfoSheet { Lines = 4, Columns = [new(0.7f), new(0.3f, true) { Holds = book.LongestNumbers }] };
        Flight? next = null;
        foreach (var f in Open(book, FlightEventKind.GateShown, FlightEventKind.OffBlocks, now))
            if (site.Gate(f) == gate && (next == null || f.Blocks < next.Blocks)) next = f;
        sheet.Rows.Add([new($"{InfoWords.Of(InfoWord.Gate, lang[0])} {gate}", InfoTone.Head), next == null ? new("") : Time(next)]);
        if (next == null) return sheet;
        sheet.Rows.Add([new(next.Other.City)]);
        sheet.Rows.Add([new(next.Airline.Name), new(next.Number)]);
        sheet.Rows.Add([Remark(next, now, mode, lang)]);
        return sheet;
    }

    /// <summary>Over the doors of a cabin to another building (#2977): what it is called, and what one goes there for.</summary>
    public static InfoSheet Cabin(InfoPlace site, int number, StreetLanguage[] lang)
    {
        var sheet = new InfoSheet { Lines = 2, Columns = [new(1)] };
        if (number < 1 || number > site.Ways.Count) return sheet;
        var way = site.Ways[number - 1];
        string gates = way.Gates.Length == 0 ? "" : $"{InfoWords.Of(way.Gates.Contains(',') || way.Gates.Contains('–') || TerminalNames.Split(way.Gates).Number < 0 ? InfoWord.Gates : InfoWord.Gate, lang[0])} {way.Gates}";
        string why = site.Dock ? $"{InfoWords.Of(InfoWord.Exit, lang[0])} · {InfoWords.Of(InfoWord.Reclaim, lang[0])}" : gates;
        string name = way.Name.Length > 0 ? way.Name : InfoWords.Of(InfoWord.Terminal, lang[0]);
        // (what a dock is called says less than its gates)
        sheet.Rows.Add([new(why.Length > 0 ? why : name, InfoTone.Head)]);
        if (why.Length > 0) sheet.Rows.Add([new(name)]);
        return sheet;
    }

    /// <summary>Over a reclaim belt: whose bags come there.</summary>
    public static InfoSheet Belt(FlightPlanBook book, InfoPlace site, int belt, DateTime now, StreetLanguage[] lang)
    {
        var sheet = new InfoSheet { Lines = 4, Columns = [new(0.36f) { Holds = book.LongestNumbers }, new(0.64f)] };
        sheet.Rows.Add([new($"{InfoWords.Of(InfoWord.Belt, lang)} {Number(belt)}{(site.IsSectorBelt(belt) ? $"  {InfoWords.Country(site.Second!.Country, lang[0])}" : "")}", InfoTone.Head)]);
        foreach (var f in book.Between(now.AddHours(-4), now.AddHours(1)))
            if (f.Arrives && site.Belt(f) == belt && f.At(FlightEventKind.OnBlocks) <= now && now < f.At(FlightEventKind.LastBag)?.AddMinutes(8) && sheet.Rows.Count < sheet.Lines)
                sheet.Rows.Add([new(f.Number, now >= f.At(FlightEventKind.FirstBag) ? InfoTone.Good : InfoTone.Plain), new(f.Other.City)]);
        return sheet;
    }

    private static IEnumerable<Flight> Open(FlightPlanBook book, FlightEventKind from, FlightEventKind to, DateTime now) =>
        book.Between(now.AddHours(-3), now.AddHours(5)).Where(f => !f.Arrives && f.At(from) <= now && now < f.At(to));

    private static InfoCell Time(Flight f) => new(f.LocalScheduled.ToString("HH:mm", CultureInfo.InvariantCulture));

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>What is said of a flight: its state, or its new time while that matters more.</summary>
    public static InfoCell Remark(Flight f, DateTime now, FlightClockMode mode, StreetLanguage[] lang)
    {
        var status = f.StatusAt(now);
        var known = f.EstimatedAt(now);
        double off = (known - f.Scheduled).TotalMinutes;
        bool ahead = status is FlightStatus.Scheduled or FlightStatus.CheckIn or FlightStatus.GoToGate or FlightStatus.Expected;
        var (word, tone) = status switch
        {
            _ when ahead && off >= Flight.Shown => (InfoWord.Delayed, InfoTone.Warn),
            _ when ahead && off <= -Flight.Shown => (f.Arrives ? InfoWord.Expected : InfoWord.Early, InfoTone.Plain),
            FlightStatus.CheckIn => (InfoWord.CheckInOpen, InfoTone.Plain),
            FlightStatus.GoToGate => (InfoWord.GoToGate, InfoTone.Plain),
            FlightStatus.Boarding => (InfoWord.Boarding, InfoTone.Good),
            FlightStatus.FinalCall => (InfoWord.FinalCall, InfoTone.Warn),
            FlightStatus.GateClosed => (InfoWord.GateClosed, InfoTone.Dim),
            FlightStatus.Departed or FlightStatus.Airborne => (InfoWord.Departed, InfoTone.Dim),
            FlightStatus.Landed => (InfoWord.Landed, InfoTone.Good),
            FlightStatus.Arrived => (InfoWord.Arrived, InfoTone.Good),
            FlightStatus.Baggage => (InfoWord.Baggage, InfoTone.Good),
            FlightStatus.Cancelled => (InfoWord.Cancelled, InfoTone.Bad),
            _ => (InfoWord.OnTime, InfoTone.Plain),
        };
        string s = InfoWords.Of(word, lang);
        bool coming = ahead || status is FlightStatus.Boarding or FlightStatus.FinalCall;
        // under the game's clock the sky runs faster than the flights: only the minutes left mean something
        if (mode == FlightClockMode.Game && coming) s += $" {Number(Math.Max(0, (int)Math.Ceiling((known - now).TotalMinutes)))} min";
        else if (ahead && Math.Abs(off) >= Flight.Shown) s += " " + f.LocalScheduled.Add(known - f.Scheduled).ToString("HH:mm", CultureInfo.InvariantCulture);
        return new InfoCell(s, tone);
    }
}
