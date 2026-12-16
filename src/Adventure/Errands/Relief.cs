using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnitSport.Adventure.Errands;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/relief-driver.md).

/// <summary>
/// One timetabled train trip a relief card can name (#2394): the line (its index into the train lines, the same file on every
/// peer), the run's key, what the card shows, the stop it is taken at (<see cref="From"/>) and the one it is handed back at
/// (<see cref="Until"/>), their times on the simulation clock and the platform's place. No wall-clock time: the
/// timetable's clock runs at the real pace while the sky's day is compressed, so a departure is only ever "in N min".
/// </summary>
public sealed record ReliefTrip(int Line, long Trip, string Number, string Destination, int From, string FromName, string Track,
    int Until, string UntilName, double DepartAt, double ArriveAt, UnitSport.Core.GlobalPos At);

/// <summary>A relief card's hold as the pay reads it (#2394): whose it is, for which card, whether its holder took the service.</summary>
public readonly record struct ReliefHold(long Peer, string Card, bool Taken);

/// <summary>
/// The trips whose hold lapsed for a peer (#2394): that peer may not take the trip as an ordinary service afterwards (a take
/// in flight when the hold lapsed would drive the card's trip unpaid while the card is given up). Plain C#, kept by the
/// trains' server.
/// </summary>
public sealed class ReliefLapses
{
    /// <summary>A lapse is remembered this long (simulation s): past it the trip is over or any driver's again.</summary>
    public const double KeepS = Relief.MaxDriveS + Relief.GraceS;

    private readonly Dictionary<(int Line, long Trip), (long Peer, double At)> _lapsed = new();
    private readonly List<(int, long)> _old = new();

    public int Count => _lapsed.Count;

    /// <summary>The hold of <paramref name="peer"/> on the trip lapsed at <paramref name="now"/>.</summary>
    public void Lapsed(int line, long trip, long peer, double now)
    {
        _lapsed[(line, trip)] = (peer, now);
        Prune(now);
    }

    /// <summary>Whether <paramref name="peer"/> is barred from taking the trip at <paramref name="now"/>: its own hold on it lapsed lately.</summary>
    public bool Bars(int line, long trip, long peer, double now) =>
        _lapsed.TryGetValue((line, trip), out var l) && l.Peer == peer && now - l.At <= KeepS;

    private void Prune(double now)
    {
        _old.Clear();
        foreach (var (key, l) in _lapsed)
            if (now - l.At > KeepS) _old.Add(key);
        foreach (var key in _old) _lapsed.Remove(key);
    }
}

/// <summary>The train lines as a relief card reads them (the game's is <c>World.ReliefTimetable</c>; the tests' a fixture).</summary>
public interface IReliefTimetable
{
    /// <summary>
    /// The trips leaving a stop within <paramref name="reachM"/> of <paramref name="at"/> between <paramref name="from"/> and
    /// <paramref name="to"/> (simulation s), in service and neither driven nor reserved.
    /// </summary>
    void Leaving(UnitSport.Core.GlobalPos at, double reachM, double from, double to, List<ReliefTrip> into);

    /// <summary>The trip a card names, whatever the time; null where the lines do not hold it.</summary>
    ReliefTrip? Trip(int line, long trip, int from, int until);
}

/// <summary>A driven timetabled trip ended (#2394): its line and run, the sheet's score (0-100), whether it reached its last stop. Raised by the errands' server.</summary>
public sealed record TrainTripDriven(long Peer, string Key, int Line, long Trip, int Score, bool Completed) : AdventureEvent(Peer, Key);

/// <summary>
/// Drive one reserved trip to its card's last stop (#2394). Advances on <see cref="TrainTripDriven"/> for that run when it
/// reached the end; the tracker points to the platform it leaves from.
/// </summary>
public sealed record ReliefDriveStep(int LineIndex, long Trip, AreaTarget Platform, string Service, string UntilName) : Step
{
    public override TargetRef? Target => Platform;
    public override string? Plan => "errands";
    public override bool Matches(AdventureEvent e) => e is TrainTripDriven { Completed: true } d && d.Line == LineIndex && d.Trip == Trip;
    public override string Describe() => $"Drive the {Service} from {Platform.Name} to {UntilName}";
}

/// <summary>
/// The relief driver card (Aushilfe, #2394, plan <c>docs/plans/main-story.md</c> 4.7), trains first: a station master's driver
/// is ill, and the card names one real timetabled trip leaving that station soon. Taking it reserves the trip (no other driver,
/// human, bot or the AI, runs it); the player must take the service in a train's cab at the platform before the departure plus
/// <see cref="GraceS"/>, else a substitute drives and the card lapses unpaid. The pay is the card's base times the trip's
/// punctuality score. A card's id names everything (<c>pk:20261216:R.3.8193.2.5:giver:station:ab12</c>): the day, the line,
/// the run, the stops it is taken and handed back at, the giver.
/// </summary>
public static class Relief
{
    /// <summary>The departure is at least this far ahead when the card is offered (s): time to reach the platform and a train.</summary>
    public const double LeadMinS = 240;
    /// <summary>And at most this far (s): the cab lists the trips of the next 15 minutes.</summary>
    public const double LeadMaxS = 900;
    /// <summary>The server still takes a card whose departure is this close (s): the dialogue may have stood open a while.</summary>
    public const double AcceptMinS = 60;
    /// <summary>The train waits this long past its departure for the card's holder (s); the late start counts in the rating.</summary>
    public const double GraceS = 90;
    /// <summary>The card's trip ends at the last stop reached within this long of the departure (s): an errand, not a shift.</summary>
    public const double MaxDriveS = 1800;
    /// <summary>A station master's trips leave a platform within this distance of where they stand (m).</summary>
    public const double ReachM = 500;

    public const string Tag = "R.";

    /// <summary>A relief card's id.</summary>
    public static string IdOf(int day, ReliefTrip t, string giverId) =>
        string.Create(CultureInfo.InvariantCulture, $"{Postkarte.Prefix}{day}:{Tag}{t.Line}.{t.Trip}.{t.From}.{t.Until}:{giverId}");

    /// <summary>Whether an id is a relief card's.</summary>
    public static bool IsRelief(string id) => TryParse(id, out _, out _, out _, out _, out _, out _);

    /// <summary>Parses a relief card's id; false for anything else.</summary>
    public static bool TryParse(string id, out int day, out int line, out long trip, out int from, out int until, out string giverId)
    {
        day = line = from = until = 0;
        trip = 0;
        giverId = "";
        if (!Postkarte.IsCard(id)) return false;
        var parts = id.Split(':', 4);
        if (parts.Length != 4 || !parts[2].StartsWith(Tag, StringComparison.Ordinal) || parts[3].Length == 0) return false;
        if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out day) || day <= 20000101) return false;
        var run = parts[2][Tag.Length..].Split('.');
        // the run may be negative (a repeat before the timetable's origin), never signed "+": one spelling per card
        if (run.Length != 4
            || !int.TryParse(run[0], NumberStyles.None, CultureInfo.InvariantCulture, out line)
            || !long.TryParse(run[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out trip)
            || !int.TryParse(run[2], NumberStyles.None, CultureInfo.InvariantCulture, out from)
            || !int.TryParse(run[3], NumberStyles.None, CultureInfo.InvariantCulture, out until)
            || until <= from || run[1].StartsWith('+')) return false;
        giverId = parts[3];
        return true;
    }

    /// <summary>
    /// The card a station master gives now (<paramref name="now"/>, simulation s): the soonest trip leaving a platform near
    /// them between <see cref="LeadMinS"/> and <see cref="LeadMaxS"/> from now; null for any other giver or with none.
    /// </summary>
    public static Offer? CardOf(Giver giver, int day, double now, IReliefTimetable lines, List<ReliefTrip> scratch)
    {
        if (giver.Kind != GiverKind.StationMaster) return null;
        scratch.Clear();
        lines.Leaving(giver.Pos, ReachM, now + LeadMinS, now + LeadMaxS, scratch);
        ReliefTrip? best = null;
        foreach (var t in scratch)
            if (t.Until > t.From && (best == null || t.DepartAt < best.DepartAt || t.DepartAt == best.DepartAt && t.Line < best.Line)) best = t;
        return best == null ? null : Make(day, best, giver);
    }

    /// <summary>
    /// The server's check of a card a peer asks for (#2394): the id must be the one its own trip gives (no second spelling), and
    /// the trip one this giver offers now: in service, not held, leaving a platform within <see cref="ReachM"/> of the giver
    /// between <see cref="AcceptMinS"/> (the dialogue stood open a while) and <see cref="LeadMaxS"/> from <paramref name="now"/>,
    /// handed back at the card's own stop. A made-up id (a trip hours ahead, a far stop for more pay) is refused.
    /// </summary>
    public static bool Offered(string id, Giver giver, double now, IReliefTimetable lines, List<ReliefTrip> scratch)
    {
        if (giver.Kind != GiverKind.StationMaster
            || !TryParse(id, out int day, out int line, out long trip, out int from, out int until, out string giverId) || giverId != giver.Id)
            return false;
        scratch.Clear();
        lines.Leaving(giver.Pos, ReachM, now + AcceptMinS, now + LeadMaxS, scratch);
        foreach (var t in scratch)
            if (t.Line == line && t.Trip == trip && t.From == from && t.Until == until) return IdOf(day, t, giverId) == id;
        return false;
    }

    /// <summary>
    /// What a driven trip's sheet pays its relief card (#2394, the server): nothing unless the peer's own hold on the trip,
    /// for this card, was taken (a sheet without a driven service is a forgery), the trip reached the card's stop
    /// (<paramref name="endStop"/>, the stop the service ended at; -1 ended early) and the sheet came no sooner than the
    /// trip could be there (<paramref name="now"/> against the timetable's arrival, less <see cref="EarlyS"/>). Else the
    /// base times the score. <paramref name="why"/> says what was refused.
    /// </summary>
    public static int Settle(ReliefTrip t, int baseChf, string cardId, long peer, ReliefHold? hold, int endStop, int score, double now, out string? why)
    {
        why = hold is not { } h || h.Peer != peer || h.Card != cardId ? "not this card's hold"
            : !h.Taken ? "the service was never taken"
            : endStop != t.Until ? "the trip ended before the card's stop"
            : now < t.ArriveAt - EarlyS ? "the sheet came before the train could be there"
            : null;
        return why == null ? Pay(baseChf, score, true) : 0;
    }

    /// <summary>A sheet may come this much before the timetable's arrival at the card's stop (s): a train running early.</summary>
    public const double EarlyS = 300;

    /// <summary>"leaves in 6 min", "leaves now": a departure as the dialogue shows it (relative only, like the cab's countdown).</summary>
    public static string LeavesIn(double seconds)
    {
        int min = (int)Math.Floor(seconds / 60);
        return min >= 1 ? string.Create(CultureInfo.InvariantCulture, $"leaves in {min} min") : "leaves now";
    }

    /// <summary>The card an id names, rebuilt from the lines and the givers; null when either no longer holds it.</summary>
    public static Offer? Resolve(string id, IReliefTimetable? lines, GiverCatalogue givers)
    {
        if (lines == null || !TryParse(id, out int day, out int line, out long trip, out int from, out int until, out string giverId)) return null;
        if (givers.Resolve(giverId) is not { Kind: GiverKind.StationMaster } giver) return null;
        return lines.Trip(line, trip, from, until) is { } t ? Make(day, t, giver) : null;
    }

    /// <summary>"R3 to Vevey": how the card and the tracker name the trip (no clock: <see cref="ReliefTrip"/>).</summary>
    public static string Service(ReliefTrip t) => $"{t.Number} to {t.Destination}";

    /// <summary>The platform as the tracker names it: "Lausanne, track 3".</summary>
    public static string Platform(ReliefTrip t) => t.Track.Length > 0 ? $"{t.FromName}, track {t.Track}" : t.FromName;

    private static Offer Make(int day, ReliefTrip t, Giver giver)
    {
        string id = IdOf(day, t, giver.Id);
        double minutes = Math.Max(0, (t.ArriveAt - t.DepartAt) / 60);
        int chf = Base(minutes);
        string service = Service(t);
        var platform = new AreaTarget(Platform(t), t.At.Lv95.E, t.At.Lv95.N, 40f);
        var steps = new Step[] { new ReliefDriveStep(t.Line, t.Trip, platform, service, t.UntilName) };
        // the cash follows the rating (ErrandService pays it when the trip ends): only the reputation is a fixed reward
        var rewards = new Reward[] { new Unlock("rep", $"{giver.Canton}:+{Postkarte.RepHome}") };
        string title = $"Relief driver: the {service}";
        string blurb = $"The driver of the {service} is ill, and it leaves {Platform(t)} within the quarter hour. Can you take it? "
            + $"Be in a train's cab at the platform before it leaves, and drive it to {t.UntilName} ({Math.Max(1, (int)Math.Round(minutes))} min). "
            + "The pay follows your punctuality.";
        var quest = new QuestDef(id, title, blurb, steps, rewards)
        {
            Canton = giver.Canton, Start = QuestStart.Given, Source = "postkarte", Repeatable = false,
        };
        var (ce, cn) = giver.Cell;
        return new Offer(id, day, ce, cn, -1, CardTemplate.ReliefDriver, giver, quest, null, 0, chf, (int)(ErrandHash.Of(id) & 0x7FFFFFFF), giver.Canton)
        {
            Trip = t,
        };
    }

    /// <summary>The card's base pay (CHF): 30 plus 3 a minute driven, rounded up to 5, clamped to [40, 180].</summary>
    public static int Base(double minutes) => Math.Clamp((int)Math.Ceiling((30 + 3 * minutes) / 5) * 5, 40, ErrandRewards.Max);

    /// <summary>What a driven trip pays: the base times the score (0-100), rounded to 5; nothing for a trip ended early.</summary>
    public static int Pay(int baseChf, int score, bool completed) =>
        completed ? (int)Math.Round(baseChf * Math.Clamp(score, 0, 100) / 100.0 / 5, MidpointRounding.AwayFromZero) * 5 : 0;

    /// <summary>Whether a card can still be taken at <paramref name="now"/>: its departure at least <see cref="AcceptMinS"/> ahead.</summary>
    public static bool StillTakeable(ReliefTrip t, double now) => t.DepartAt - now >= AcceptMinS;

    /// <summary>Until when a reserved trip waits for its holder (simulation s).</summary>
    public static double HeldUntil(ReliefTrip t) => t.DepartAt + GraceS;

    /// <summary>The stop the card's trip ends at: the last whose arrival is within <see cref="MaxDriveS"/> of the departure, the next one at least.</summary>
    public static int UntilOf(int from, double depart, IReadOnlyList<double> arrive)
    {
        int until = Math.Min(from + 1, arrive.Count - 1);
        for (int s = from + 1; s < arrive.Count; s++)
            if (arrive[s] - depart <= MaxDriveS) until = s;
            else break;
        return until;
    }
}
