using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Core;

namespace UnitSport.Adventure;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/quests.md).

/// <summary>The <c>quests</c> section: the quests a player runs and has done, the tracked one, titles.</summary>
public sealed class QuestsProgress
{
    public static readonly SectionKey<QuestsProgress> Section = new("quests", Version: 1);

    /// <summary>Quest id -> its state.</summary>
    public Dictionary<string, QuestState> Active { get; set; } = new();
    /// <summary>Quest id -> when it was last done (Unix seconds).</summary>
    public Dictionary<string, long> Done { get; set; } = new();
    public string? Tracked { get; set; }
    public List<string> Titles { get; set; } = new();
    /// <summary>The title worn.</summary>
    public string? Title { get; set; }
    /// <summary>
    /// Story flags and choices (#2445): flag -> value (a choice's option, or <c>"1"</c>), set when a mission that set them is
    /// counted for this player. Read with <see cref="QuestEngine.Flag"/>; conditions are <see cref="Story.FlagCond"/>.
    /// </summary>
    public Dictionary<string, string> Flags { get; set; } = new();
    /// <summary>
    /// The story mission this player helps another one with now (#2445, co-op): the server's mirror for the owner's tracker,
    /// never a quest of this player's own. Cleared when the player loads.
    /// </summary>
    public Story.StoryJoin? Joined { get; set; }
    /// <summary>The own attempt put aside to go on with a friend's (#2949).</summary>
    public Story.StoryAside? Aside { get; set; }
}

/// <summary>Where a running quest stands: its step, the count on it, the distinct ids counted, a generator's seed.</summary>
public sealed class QuestState
{
    public int Step { get; set; }
    public int Count { get; set; }
    public long Started { get; set; }
    public List<string> Seen { get; set; } = new();
    public int Seed { get; set; }
    /// <summary>The step a failure restarts at: the last <see cref="Step.Checkpoint"/> reached (0 at the start).</summary>
    public int Checkpoint { get; set; }
    /// <summary>When the current step began (Unix seconds): a step's <see cref="Step.LimitSeconds"/> counts from it.</summary>
    public long StepAt { get; set; }
    /// <summary>The flags this attempt set (a choice): read over the player's own, written to them when the quest completes.</summary>
    public Dictionary<string, string>? Set { get; set; }
    /// <summary>A story mission's player is outside its area: the attempt ends soon unless they come back (the tracker says so).</summary>
    public bool Outside { get; set; }
    /// <summary>
    /// A story mission's restarts so far (#2445): every <see cref="QuestEngine.Restart"/> counts one, so a client plays a talk or a
    /// cutscene at a checkpoint again (it cues a step once per mission, step and try).
    /// </summary>
    public int Tries { get; set; }
}

public enum QuestChangeKind { Started = 0, Progressed = 1, StepDone = 2, Completed = 3, Abandoned = 4, Failed = 5, Helped = 6 }

/// <summary>What changed for the owner's toasts: <see cref="Step"/> the step now current (or the last one), <see cref="Count"/> on it.</summary>
public readonly record struct QuestChange(string QuestId, QuestChangeKind What, int Step, int Count);

/// <summary>
/// The quest rules (#1223), pure: given a <c>quests</c> section and an event (or a position), the
/// changed state and what to tell. The service applies rewards, touches the section and raises
/// <see cref="QuestCompleted"/>. At most <see cref="MaxActive"/> quests run at once, one is tracked.
/// </summary>
public sealed class QuestEngine
{
    public const int MaxActive = 8;

    private readonly List<IQuestSource> _sources = new();

    /// <summary>The plans whose systems run here (<c>places</c>, <c>rewards</c>, <c>navigation</c>, <c>stamina</c>): a quest with a step of a missing one is not offered.</summary>
    public HashSet<string> Plans { get; } = new(StringComparer.Ordinal);

    /// <summary>A POI's position and radius (places plan); null until the catalogue exists.</summary>
    public Func<string, (double E, double N, float RadiusM)?>? ResolvePoi { get; set; }

    /// <summary>
    /// A POI is reached only by being found (<see cref="PoiDiscovered"/>), never by the position check: set by
    /// the places service (#1224), so the travel rule (on foot or a light aircraft) holds for quests too.
    /// <see cref="ResolvePoi"/> still locates it for the tracked target.
    /// </summary>
    public bool PoisByDiscoveryOnly { get; set; }

    public QuestEngine(params IQuestSource[] sources) => _sources.AddRange(sources);

    public void AddSource(IQuestSource source)
    {
        if (!_sources.Any(s => s.Id == source.Id)) _sources.Add(source);
    }

    public IReadOnlyList<IQuestSource> Sources => _sources;

    public QuestDef? Resolve(string id)
    {
        foreach (var s in _sources)
            if (s.Resolve(id) is { } def) return def;
        return null;
    }

    /// <summary>Every step's system runs here (and, for a story mission, the story: <c>--story off</c> withdraws it).</summary>
    public bool Playable(QuestDef def) => (def.Story == null || Plans.Contains(Story.StoryMission.Plan))
        && def.Steps.All(s => s.Plan == null || Plans.Contains(s.Plan));

    /// <summary>The story chains among the sources, in the order they were added (the main story first).</summary>
    public IEnumerable<Story.StoryChain> Chains
    {
        get
        {
            foreach (var s in _sources)
                if (s is Story.StoryChain chain) yield return chain;
        }
    }

    /// <summary>The chain a story mission belongs to, or null.</summary>
    public Story.StoryChain? ChainOf(QuestDef def)
    {
        if (def.Story == null) return null;
        foreach (var chain in Chains)
            if (chain.Id == def.Story.Chain) return chain;
        return null;
    }

    /// <summary>The story mission the player runs now (one at a time, every chain together), or null.</summary>
    public string? RunningStory(QuestsProgress p)
    {
        foreach (var (id, _) in p.Active)
            if (Resolve(id) is { Story: not null }) return id;
        return null;
    }

    /// <summary>
    /// Whether the mission a call points at runs already, this player's own or the one they help on. Asked of that mission alone:
    /// the call can arrive before the finished mission has left the player's copy of the progress.
    /// </summary>
    public bool CallOver(QuestsProgress p, Story.StoryCall call) =>
        (RunningStory(p) ?? p.Joined?.Mission) is { } id && Resolve(id)?.Story?.Call == call;

    /// <summary>A flag's value for a player (and a running attempt's own choices over it), or null when not set.</summary>
    public static string? Flag(QuestsProgress p, QuestState? state, string flag) =>
        state?.Set != null && state.Set.TryGetValue(flag, out var v) ? v : p.Flags.GetValueOrDefault(flag);

    /// <summary>Whether every condition holds for a player (an attempt's choices first).</summary>
    public static bool Holds(QuestsProgress p, QuestState? state, IEnumerable<Story.FlagCond> conditions)
    {
        foreach (var c in conditions)
            if (!c.Holds(Flag(p, state, c.Flag))) return false;
        return true;
    }

    /// <summary>Why <paramref name="def"/> cannot start now, or null when it can.</summary>
    /// <param name="given">The giver's own path (<c>ErrandService.Accept</c>) starts a <see cref="QuestStart.Given"/> quest; nothing else may (#1267).</param>
    public string? CanStart(QuestsProgress p, QuestDef def, bool given = false)
    {
        if (def.Start == QuestStart.Given && !given) return "Ask the giver.";
        if (def.Start == QuestStart.Story && !given) return "Walk to its start.";
        if (p.Active.ContainsKey(def.Id)) return "Already running.";
        if (p.Done.ContainsKey(def.Id) && !def.Repeatable) return "Already done.";
        if (def.Requires.FirstOrDefault(r => !p.Done.ContainsKey(r)) is { } missing)
            return $"First: {Resolve(missing)?.Title ?? missing}.";
        if (!Playable(def)) return "Not in this world yet.";
        if (def.Story != null)
        {
            // one story mission at a time, and only the chain's next (#2445): its order and branches are the chain's
            if (RunningStory(p) is { } running) return $"First finish {Resolve(running)?.Title ?? running}.";
            if (ChainOf(def) is not { } chain || chain.Next(p)?.Id != def.Id) return "Not the story's next mission.";
            return null;
        }
        if (p.Active.Count >= MaxActive) return $"{MaxActive} quests at once at most.";
        return null;
    }

    /// <summary>Starts a quest; null when started, else why not. The first one started is tracked.</summary>
    public string? Start(QuestsProgress p, string id, long now, int seed = 0, bool given = false)
    {
        if (Resolve(id) is not { } def) return "No such quest.";
        if (CanStart(p, def, given) is { } why) return why;
        var state = p.Active[id] = new QuestState { Started = now, Seed = seed, StepAt = now };
        SkipUnheld(p, def, state, now);
        if (!p.Active.ContainsKey(id)) return null;   // every step's condition failed: done at once (the caller sees it in Done)
        // a story mission is tracked as it starts: it is what the player came for
        if (def.Story != null)
        {
            p.Tracked = id;
            if (p.Aside?.Mission == id) p.Aside = null;   // begun anew: what was put aside of it is over
        }
        else p.Tracked ??= id;
        return null;
    }

    /// <summary>
    /// A story mission failed (#2445): it restarts at its last checkpoint (the count, the distinct ids and the outside flag
    /// cleared; the attempt's choices kept; <see cref="QuestState.Tries"/> one more). False when it does not run. When no step
    /// from the checkpoint on holds any more it completes there (the caller sees it leave <c>Active</c> for <c>Done</c>).
    /// </summary>
    public bool Restart(QuestsProgress p, string id, long now)
    {
        if (!p.Active.TryGetValue(id, out var state) || Resolve(id) is not { } def) return false;
        state.Step = Math.Clamp(state.Checkpoint, 0, Math.Max(0, def.Steps.Length - 1));
        state.Count = 0;
        state.Seen.Clear();
        state.StepAt = now;
        state.Outside = false;
        state.Tries++;
        SkipUnheld(p, def, state, now);
        return true;
    }

    /// <summary>Puts a running story mission aside (#2949, to go on with a friend's attempt at it). False when it does not run.</summary>
    public bool PutAside(QuestsProgress p, string id)
    {
        if (!p.Active.TryGetValue(id, out var state) || !Abandon(p, id)) return false;
        p.Aside = new Story.StoryAside { Mission = id, State = state };
        return true;
    }

    /// <summary>
    /// The attempt put aside runs again, from its last checkpoint, as after a disconnect. False when there is none, it was done meanwhile
    /// (then it is dropped), or another story mission runs. As with <see cref="Restart"/>, it may complete there.
    /// </summary>
    public bool TakeUp(QuestsProgress p, long now)
    {
        if (p.Aside is not { } aside || Resolve(aside.Mission) is not { } def) return false;
        if (p.Done.ContainsKey(aside.Mission) && !def.Repeatable || p.Active.ContainsKey(aside.Mission))
        {
            p.Aside = null;
            return false;
        }
        if (RunningStory(p) != null) return false;
        p.Aside = null;
        p.Active[aside.Mission] = aside.State;
        p.Tracked = aside.Mission;
        return Restart(p, aside.Mission, now);
    }

    /// <summary>
    /// A story mission saved as running while the story is off here (<c>--story off</c>, #2445): kept as it is, but nothing moves
    /// it on, pays it or shows it until the story is on again.
    /// </summary>
    public bool Paused(QuestDef def) => def.Story != null && !Playable(def);

    /// <summary>
    /// Counts a quest as done for a player who did it with another (#2445, co-op credit): done now, the flags the attempt set
    /// written to the player's own, a running copy of it dropped. False when it was done already.
    /// </summary>
    public static bool Count(QuestsProgress p, QuestDef def, IReadOnlyDictionary<string, string>? set, long now)
    {
        if (p.Done.ContainsKey(def.Id) && !def.Repeatable) return false;
        p.Active.Remove(def.Id);
        if (p.Aside?.Mission == def.Id) p.Aside = null;
        p.Done[def.Id] = now;
        if (set != null)
            foreach (var (flag, value) in set) p.Flags[flag] = value;
        if (p.Tracked == def.Id) p.Tracked = NextTracked(p);
        return true;
    }

    public bool Abandon(QuestsProgress p, string id)
    {
        if (!p.Active.Remove(id)) return false;
        if (p.Tracked == id) p.Tracked = NextTracked(p);
        return true;
    }

    /// <summary>Tracks a running quest; null untracks.</summary>
    public bool Track(QuestsProgress p, string? id)
    {
        if (id != null && !p.Active.ContainsKey(id)) return false;
        if (p.Tracked == id) return false;
        p.Tracked = id;
        return true;
    }

    /// <summary>The quests the log offers: picked from the log, not running, not done (or repeatable), their requirements done.</summary>
    public IEnumerable<QuestDef> Available(QuestsProgress p, QuestContext? ctx = null)
    {
        ctx ??= new QuestContext(p);
        foreach (var s in _sources)
            foreach (var def in s.For(ctx))
                if (def.Start == QuestStart.FromLog && CanStart(p, def) == null) yield return def;
    }

    /// <summary>The current step of a running quest, or null.</summary>
    public Step? Current(string id, QuestState state) =>
        Resolve(id) is { } def && state.Step < def.Steps.Length ? def.Steps[state.Step] : null;

    /// <summary>An event: quests that start on it, then every running quest's current step.</summary>
    /// <param name="only">Only this running quest, and nothing starts (a co-op helper's event for its host's mission, #2445).</param>
    public List<QuestChange> OnEvent(QuestsProgress p, AdventureEvent e, long now, string? only = null)
    {
        var changes = new List<QuestChange>();
        if (only != null)
        {
            if (p.Active.TryGetValue(only, out var one) && Resolve(only) is { } d && one.Step < d.Steps.Length && !Paused(d))
                Feed(p, d, one, e, now, changes);
            return changes;
        }
        var ctx = new QuestContext(p);
        foreach (var s in _sources)
            foreach (var def in s.For(ctx))
                if (def.Start == QuestStart.OnEvent && def.Steps.Length > 0 && def.Steps[0].Amount(e) > 0 && CanStart(p, def) == null)
                {
                    p.Active[def.Id] = new QuestState { Started = now };
                    p.Tracked ??= def.Id;
                    changes.Add(new QuestChange(def.Id, QuestChangeKind.Started, 0, 0));
                }
        foreach (string id in p.Active.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
        {
            if (!p.Active.TryGetValue(id, out var state) || Resolve(id) is not { } def || state.Step >= def.Steps.Length || Paused(def)) continue;
            Feed(p, def, state, e, now, changes);
        }
        return changes;
    }

    private static void Feed(QuestsProgress p, QuestDef def, QuestState state, AdventureEvent e, long now, List<QuestChange> changes)
    {
        var step = def.Steps[state.Step];
        int amount = step.Amount(e);
        if (amount <= 0) return;
        if (step.Distinct(e) is { } distinct)
        {
            if (state.Seen.Contains(distinct)) return;
            state.Seen.Add(distinct);
            amount = 1;
        }
        Advance(p, def, state, amount, now, changes);
    }

    /// <summary><see cref="OnPosition(QuestsProgress, double, double, long)"/> for a player at a <see cref="GlobalPos"/>.</summary>
    public List<QuestChange> OnPosition(QuestsProgress p, GlobalPos at, long now) => OnPosition(p, at.Lv95.E, at.Lv95.N, now);

    /// <summary>The player is at LV95 (<paramref name="e"/>, <paramref name="n"/>): running quests whose current step is to reach a place there move on.</summary>
    /// <param name="only">Only this running quest, and nothing starts (a co-op helper standing in for its host, #2445).</param>
    public List<QuestChange> OnPosition(QuestsProgress p, double e, double n, long now, string? only = null)
    {
        var changes = new List<QuestChange>();
        if (only != null)
        {
            if (p.Active.TryGetValue(only, out var one) && Resolve(only) is { } d && one.Step < d.Steps.Length && !Paused(d)
                && d.Steps[one.Step] is ReachStep r && Inside(r.At, e, n))
                Advance(p, d, one, r.Count - one.Count, now, changes);
            return changes;
        }
        // a quest that starts on its first step starts on getting there
        var ctx = new QuestContext(p, e, n);
        foreach (var s in _sources)
            foreach (var def in s.For(ctx))
                if (def.Start == QuestStart.OnEvent && def.Steps.Length > 0 && def.Steps[0] is ReachStep first
                    && Inside(first.At, e, n) && CanStart(p, def) == null)
                {
                    p.Active[def.Id] = new QuestState { Started = now };
                    p.Tracked ??= def.Id;
                    changes.Add(new QuestChange(def.Id, QuestChangeKind.Started, 0, 0));
                }
        foreach (string id in p.Active.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
        {
            if (!p.Active.TryGetValue(id, out var state) || Resolve(id) is not { } def || state.Step >= def.Steps.Length || Paused(def)) continue;
            if (def.Steps[state.Step] is not ReachStep reach || !Inside(reach.At, e, n)) continue;
            Advance(p, def, state, reach.Count - state.Count, now, changes);
        }
        return changes;
    }

    /// <summary>Whether LV95 (<paramref name="e"/>, <paramref name="n"/>) is within a target's radius (a story start, a mission area).</summary>
    public bool Inside(TargetRef target, double e, double n)
    {
        if (PoisByDiscoveryOnly && target is PoiTarget) return false;
        if (Locate(target) is not { } at) return false;
        return GlobalPos.HorizontalDistanceSquared(e, n, at.E, at.N) <= (double)at.RadiusM * at.RadiusM;
    }

    /// <summary>Whether any running quest waits on a position, or a quest may start on one (the service's 2 Hz check skips the others).</summary>
    public bool WaitsOnPosition(QuestsProgress p)
    {
        foreach (var (id, state) in p.Active)
            if (Current(id, state) is ReachStep) return true;
        foreach (var s in _sources)
            foreach (var def in s.For(new QuestContext(p)))
                if (def.Start == QuestStart.OnEvent && def.Steps.Length > 0 && def.Steps[0] is ReachStep && CanStart(p, def) == null) return true;
        return false;
    }

    /// <summary>A target's position and radius: an area's own, a POI's from the places catalogue.</summary>
    public (double E, double N, float RadiusM)? Locate(TargetRef target) => target switch
    {
        AreaTarget a => (a.E, a.N, a.RadiusM),
        PoiTarget poi => ResolvePoi?.Invoke(poi.PoiId),
        _ => null,
    };

    /// <summary>
    /// Moves a running quest on by <paramref name="amount"/> on its current step (a story step completed by its own server
    /// path: a talk, a cutscene, a choice). The changes, empty when it does not run.
    /// </summary>
    public List<QuestChange> Progress(QuestsProgress p, string id, int amount, long now)
    {
        var changes = new List<QuestChange>();
        if (p.Active.TryGetValue(id, out var state) && Resolve(id) is { } def && state.Step < def.Steps.Length && !Paused(def))
            Advance(p, def, state, amount, now, changes);
        return changes;
    }

    /// <summary>
    /// Skips the steps whose <see cref="Step.When"/> fails, from the current one on; the checkpoint follows. Past the last step
    /// the quest completes, as <see cref="Advance"/> does.
    /// </summary>
    private static void SkipUnheld(QuestsProgress p, QuestDef def, QuestState state, long now)
    {
        while (state.Step < def.Steps.Length && def.Steps[state.Step].When is { } when && !when.Holds(Flag(p, state, when.Flag)))
            state.Step++;
        if (state.Step < def.Steps.Length)
        {
            if (def.Steps[state.Step].Checkpoint) state.Checkpoint = state.Step;
            return;
        }
        if (p.Active.ContainsKey(def.Id)) Finish(p, def, state, now);
    }

    /// <summary>A quest past its last step: done now, the attempt's flags written, the next running one tracked.</summary>
    private static void Finish(QuestsProgress p, QuestDef def, QuestState state, long now)
    {
        p.Active.Remove(def.Id);
        p.Done[def.Id] = now;
        if (state.Set != null)
            foreach (var (flag, value) in state.Set) p.Flags[flag] = value;
        if (p.Tracked == def.Id) p.Tracked = NextTracked(p);
    }

    private static void Advance(QuestsProgress p, QuestDef def, QuestState state, int amount, long now, List<QuestChange> changes)
    {
        var step = def.Steps[state.Step];
        state.Count = Math.Min(step.Count, state.Count + amount);
        if (state.Count < step.Count)
        {
            changes.Add(new QuestChange(def.Id, QuestChangeKind.Progressed, state.Step, state.Count));
            return;
        }
        state.Step++;
        state.Count = 0;
        state.Seen.Clear();
        state.StepAt = now;
        SkipUnheld(p, def, state, now);
        if (state.Step < def.Steps.Length)
        {
            changes.Add(new QuestChange(def.Id, QuestChangeKind.StepDone, state.Step, 0));
            return;
        }
        changes.Add(new QuestChange(def.Id, QuestChangeKind.Completed, def.Steps.Length - 1, step.Count));
    }

    private static string? NextTracked(QuestsProgress p) => p.Active.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
}
