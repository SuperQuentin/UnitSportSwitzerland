// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "The events page").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>The events an admin starts and ends by hand (#2342, playtest of 22 Dec 2026, note 3): the three the ballroom holds and the fireworks over the hotel.</summary>
public enum StageEvent { Contest = 0, Show = 1, Party = 2, Fireworks = 3 }

/// <summary>What the events page and <c>/event</c> ask the server for. Sent as a number: append only.</summary>
public enum EventAct
{
    Start = 0, End = 1, Next = 2, Normal = 3,
    ContestGo = 4, ContestTurn = 5,
    SongSkip = 6, SongStop = 7, SongPlay = 8, SongQueue = 9,
    OccasionStart = 10, OccasionStop = 11, OccasionAuto = 12,
}

/// <summary>How an event stands on the events page.</summary>
public enum EventPhase { Off = 0, Upcoming = 1, Running = 2, Over = 3, Ended = 4 }

/// <summary>The names and the programme rows of the <see cref="StageEvent"/>s.</summary>
public static class StageEvents
{
    public const int Count = 4;

    /// <summary>The words <c>/event start</c> takes, by <see cref="StageEvent"/>.</summary>
    public static readonly string[] Words = ["contest", "show", "party", "fireworks"];

    public static string Title(StageEvent e) => e switch
    {
        StageEvent.Contest => "Fursuit dance contest",
        StageEvent.Show => "Puppet show",
        StageEvent.Party => "Dance party",
        _ => "Fireworks",
    };

    public static bool Valid(int e) => e is >= 0 and < Count;

    /// <summary>The event a programme row is, or null (a meal, a walk: they keep to the programme).</summary>
    public static StageEvent? Of(ProgrammeItem item) => item.Activity switch
    {
        FurconActivity.DanceContest => StageEvent.Contest,
        FurconActivity.PuppetShow => StageEvent.Show,
        FurconActivity.Party or FurconActivity.EndParty => StageEvent.Party,
        _ => null,
    };

    /// <summary>The row an event started by hand runs as: the day's own in this edition, else the first of the programme. Null for the fireworks, which are no row.</summary>
    public static ProgrammeItem? RowOf(StageEvent e, int day, bool halloween)
    {
        ProgrammeItem? any = null;
        foreach (var item in FurconProgramme.Items)
        {
            if (Of(item) != e || !FurconProgramme.InEdition(item, halloween)) continue;
            if (item.Day == day) return item;
            any ??= item;
        }
        return any;
    }

    /// <summary>
    /// The ballroom's next event after <paramref name="current"/> in the programme's order, the first again after the last; with nothing on in the ballroom, the
    /// next one to begin after <paramref name="hour"/> of <paramref name="day"/>.
    /// </summary>
    public static ProgrammeItem NextOf(ProgrammeItem? current, int day, double hour, bool halloween)
    {
        var rows = new List<ProgrammeItem>();
        for (int d = 1; d <= FurconProgramme.Days; d++)
            foreach (var item in FurconProgramme.Day(d, halloween))
                if (Of(item) != null) rows.Add(item);
        int at = current == null ? -1 : rows.IndexOf(current);
        if (at >= 0) return rows[(at + 1) % rows.Count];
        foreach (var item in rows)
            if (item.Day > day || item.Day == day && item.From > hour) return item;
        return rows[0];
    }
}

/// <summary>
/// What an admin changed by hand (#2342): one event started out of its time, and the running items ended before theirs. Kept beside the programme, never in it:
/// <see cref="Apply"/> lays it over what the clock says is on, <see cref="Clear"/> takes it away, and nothing is saved, so a server that restarts keeps to the
/// programme. The ballroom holds one event at a time: while one is on by hand, the programme's own there waits, and comes back when that one ends. The sky clock is
/// never touched. Pure, on the clock the caller passes.
/// </summary>
public sealed class FurconOverrides
{
    /// <summary>An event started by hand ends by itself after this long, s: one that is forgotten does not keep the programme out of the ballroom.</summary>
    public const double ForcedSeconds = 1800;

    private readonly HashSet<int> _ended = [];

    /// <summary>The programme row running by hand (index into <see cref="FurconProgramme.Items"/>), or -1.</summary>
    public int Forced { get; private set; } = -1;

    /// <summary>When <see cref="Forced"/> ends by itself (the caller's clock).</summary>
    public double Until { get; private set; }

    public bool Any => Forced >= 0 || _ended.Count > 0;

    public ProgrammeItem? ForcedItem => Forced >= 0 ? FurconProgramme.Items[Forced] : null;

    public bool IsForced(StageEvent e) => ForcedItem is { } i && StageEvents.Of(i) == e;

    /// <summary>Whether an admin ended this row's present occurrence.</summary>
    public bool Ended(int item) => _ended.Contains(item);

    /// <summary>Runs a row from now, in place of the one started by hand before.</summary>
    public void Start(ProgrammeItem item, double now)
    {
        Forced = Array.IndexOf(FurconProgramme.Items, item);
        Until = now + ForcedSeconds;
    }

    /// <summary>Ends an event: the one started by hand, and the programme's own of the same kind until its hours are over (the next day it runs again).</summary>
    public void End(StageEvent e, IEnumerable<int> scheduled)
    {
        if (IsForced(e)) Forced = -1;
        foreach (int i in scheduled)
            if (StageEvents.Of(FurconProgramme.Items[i]) == e) _ended.Add(i);
    }

    /// <summary>Ends what has run its time and forgets the ended items whose hours are over; true when something changed.</summary>
    public bool Step(IReadOnlyCollection<int> scheduled, double now)
    {
        bool changed = _ended.RemoveWhere(i => !scheduled.Contains(i)) > 0;
        if (Forced < 0) return changed;
        // the row's own hours have come: the programme takes over, prizes and all (not when an admin ended those hours and started it again)
        if (now < Until && !(scheduled.Contains(Forced) && !_ended.Contains(Forced))) return changed;
        Forced = -1;
        return true;
    }

    /// <summary>What is on: the programme's items less the ended ones, or with the one started by hand first and the ballroom's others left out.</summary>
    public int[] Apply(int[] scheduled)
    {
        if (!Any) return scheduled;
        var on = new List<int>(scheduled.Length + 1);
        if (Forced >= 0) on.Add(Forced);
        foreach (int i in scheduled)
            if (!_ended.Contains(i) && i != Forced && (Forced < 0 || StageEvents.Of(FurconProgramme.Items[i]) == null)) on.Add(i);
        return on.ToArray();
    }

    public void Clear()
    {
        _ended.Clear();
        Forced = -1;
        Until = 0;
    }

    /// <summary>How a row of the day stands at a sky hour: over, to come, on, or ended by an admin within its hours.</summary>
    public static EventPhase PhaseOf(ProgrammeItem item, int day, double hour, bool on, bool ended) =>
        on ? EventPhase.Running : ended ? EventPhase.Ended
        : item.Day < day || item.Day == day && hour >= item.To ? EventPhase.Over
        : item.Day > day || hour < item.From ? EventPhase.Upcoming
        : EventPhase.Off;   // its hours, but the ballroom holds another event
}

/// <summary>When an admin's request needs a second yes.</summary>
public static class EventRules
{
    /// <summary>Visitors in the room, the admin aside, from which ending what they are at is asked about first.</summary>
    public const int Crowd = 3;

    /// <summary>
    /// The question to ask before what is on in the ballroom is stopped, or null when nobody loses anything: a contest round with entrants and no results yet, or a crowd.
    /// </summary>
    public static string? Question(ContestRun? round, int visitors, string what)
    {
        if (round is { Phase: ContestPhase.SignUp or ContestPhase.Turn })
        {
            int entered = 0;
            double cheers = 0;
            foreach (var c in round.Contestants)
            {
                if (!c.Gone) entered++;
                cheers += c.Cheers;
            }
            if (entered > 0 || cheers > 0)
                return $"The dance contest has {entered} {(entered == 1 ? "entrant" : "entrants")} and {ContestRules.Cheers(cheers)} cheers. {what} throws the round away: no places, no prizes.";
        }
        return visitors >= Crowd ? $"{visitors} visitors are in the ballroom. {what} stops what they are at." : null;
    }
}
