using System;
using System.Collections.Generic;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-runtime.md).

/// <summary>What a co-op helper gets when the host finishes a story mission (main story plan 3.4).</summary>
public enum CoopCredit
{
    /// <summary>On the same mission (it is the helper's next): full credit, the same as the host.</summary>
    Full,
    /// <summary>
    /// Already past it, or it can no longer come in the helper's story (a branch it did not take, an ending it is at): "helped",
    /// cash and reputation, nothing changes in the helper's story.
    /// </summary>
    Helped,
    /// <summary>Still ahead in the helper's story: cash and reputation, and the question "Count this mission for you too?" (default no).</summary>
    NotYet,
}

/// <summary>What the story's watch decides about an attempt's player and its area.</summary>
public enum AreaVerdict { Inside, Warned, Ended }

/// <summary>
/// The story runtime's rules (#2445), pure: co-op credit, who joins a host's attempt and who stays, the mission area's
/// grace, the ride kinds, the server switch. The service (<c>StoryService</c>) applies them.
/// </summary>
public static class StoryRules
{
    /// <summary>A party member this close to a host on a story mission joins it (the together rule's radius, #1266).</summary>
    public const float JoinM = 60f;
    /// <summary>A helper on a mission without an area stays joined within this of the host.</summary>
    public const float StayM = 1000f;
    /// <summary>Seconds outside the mission area before the attempt ends (the tracker warns meanwhile).</summary>
    public const double AreaGraceSeconds = 10;
    /// <summary>Slack on a start point's and a talk's radius: a published position lags the body.</summary>
    public const float SlackM = 5f;
    /// <summary>How long a "Count this mission for you too?" stays open (it lapses to no).</summary>
    public const double CountAskSeconds = 120;
    /// <summary>How long "Go on with ... ?" stays open (it lapses to no).</summary>
    public const double TogetherAskSeconds = 60;
    /// <summary>A helper's pay when it is past the mission or not there yet.</summary>
    public const int HelpedChf = 60, HelpedRep = 5;

    /// <summary>The co-op credit table (plan 3.4) for a helper whose progress is <paramref name="helper"/>, <paramref name="set"/> the choices it would take over.</summary>
    public static CoopCredit Credit(QuestsProgress helper, QuestDef mission, StoryChain chain, IReadOnlyDictionary<string, string>? set = null)
    {
        // the host walked away: never a helper's ending, nor a question to count it; the mission stays their next
        if (WalksAway(chain, set)) return CoopCredit.Helped;
        if (helper.Done.ContainsKey(mission.Id)) return CoopCredit.Helped;
        var next = chain.Next(helper);
        if (next?.Id == mission.Id) return CoopCredit.Full;
        return Reachable(helper, mission, chain, next) ? CoopCredit.NotYet : CoopCredit.Helped;
    }

    /// <summary>
    /// Whether a mission can still come in a player's story: it lies after the player's next (none: the chain is finished or
    /// at an ending, nothing more comes), and no condition of it fails on a flag the player has set already (a branch not
    /// taken). A flag not set yet is undecided: the mission may still come.
    /// </summary>
    public static bool Reachable(QuestsProgress p, QuestDef mission, StoryChain chain, QuestDef? next)
    {
        if (next == null || p.Done.ContainsKey(mission.Id) || mission.Story is not { } story) return false;
        if (chain.IndexOf(mission.Id) <= chain.IndexOf(next.Id)) return false;
        foreach (var c in story.When)
            if (p.Flags.TryGetValue(c.Flag, out var value) && !c.Holds(value)) return false;
        return true;
    }

    /// <summary>A helper's pay for a mission (its own <see cref="StoryMission.Helped"/>, else cash and reputation in its canton).</summary>
    public static Reward[] HelpedRewards(QuestDef mission) => mission.Story?.Helped
        ?? (mission.Canton is { Length: 2 } canton
            ? [new Cash(HelpedChf), new Unlock("rep", $"{canton}:+{HelpedRep}")]
            : [new Cash(HelpedChf)]);

    /// <summary>
    /// What a helper who counted a mission it was not on yet gets beside its helper's pay: the mission's rewards without
    /// their cash (story items, titles, unlocks), so it is never paid twice.
    /// </summary>
    public static Reward[] CountedRewards(QuestDef mission) => Array.FindAll(mission.Rewards, r => r is not Cash);

    /// <summary>What completing a quest pays its own player: a story mission opened again (#2662) has paid already.</summary>
    public static Reward[] RewardsOf(QuestDef quest, QuestsProgress p) =>
        quest.Story != null && p.Flags.ContainsKey(StoryEnding.AgainFlag(quest.Id)) ? [] : quest.Rewards;

    /// <summary>
    /// "Start the story anyway" (#2662): the ending's flag, and its mission open again. False when the ending has no way on.
    /// </summary>
    public static bool Resume(QuestsProgress p, StoryEnding ending)
    {
        if (ending.Resume is not { } resume) return false;
        p.Flags[resume.Flag] = resume.Value;
        if (ending.Reopens is { } again)
        {
            p.Done.Remove(again);
            p.Flags[StoryEnding.AgainFlag(again)] = "1";
        }
        return true;
    }

    /// <summary>Whether a party member may join a host's attempt now.</summary>
    public static bool Joins(bool inParty, bool adventuring, bool runsOwnStory, bool helpsAnother, double distanceM) =>
        inParty && adventuring && !runsOwnStory && !helpsAnother && distanceM <= JoinM;

    /// <summary>
    /// Whether somebody on a mission's start leaves it be, because they join a party member's attempt at the next look instead: two
    /// who arrive together play one mission, not one each (#2659). The test is <see cref="Joins"/> itself, so nobody waits for a join that
    /// never comes. <paramref name="leftBehind"/>: they helped on this very mission and the host got too far (up in the cable car without them):
    /// on its start still, one of their own would keep them from ever helping again, so it stays the friend's until they catch up.
    /// </summary>
    public static bool JoinsInstead(bool memberHosts, bool adventuring, bool helpsAnother, double distanceM, bool leftBehind = false) =>
        memberHosts && Joins(true, adventuring, false, helpsAnother, leftBehind ? 0 : distanceM);

    /// <summary>Whether two of a party who each run an attempt are offered to go on together (#2949): the same mission, both in the adventure, near each other.</summary>
    public static bool OffersTogether(bool sameMission, bool adventuring, double distanceM) => sameMission && adventuring && distanceM <= JoinM;

    /// <summary>
    /// Who of the two gives theirs up: the one who is no further, by step, then by what is counted on it; as far as each other, the one
    /// who began later (then the higher peer id), so exactly one of them is asked.
    /// </summary>
    public static bool GivesUp(QuestState own, QuestState theirs, long me, long other)
    {
        if (own.Step != theirs.Step) return own.Step < theirs.Step;
        if (own.Count != theirs.Count) return own.Count < theirs.Count;
        if (own.Started != theirs.Started) return own.Started > theirs.Started;
        return me > other;
    }

    /// <summary>
    /// Whether what an attempt has chosen (<see cref="HandedOn"/>) stops the story at an ending (the walk-away): nobody is led there by a
    /// choice they did not make (#2949), so the attempt is offered to nobody, and counts as helped for every helper (<see cref="Credit"/>).
    /// </summary>
    public static bool WalksAway(StoryChain chain, IReadOnlyDictionary<string, string>? set) =>
        set != null && chain.Endings.Any(e => set.TryGetValue(e.When.Flag, out var said) && e.When.Holds(said));

    /// <summary>
    /// Whether an attempt put aside waits still: its player is only left behind by the friend, or stands outside the mission's area, where
    /// it would end again after the grace.
    /// </summary>
    public static bool AsideWaits(bool leftBehind, bool? insideArea) => leftBehind || insideArea == false;

    /// <summary>Whether a helper stays in the attempt: still in the party and adventuring, and in the area (or near the host when it has none).</summary>
    public static bool Stays(bool inParty, bool adventuring, bool? insideArea, double distanceToHostM) =>
        inParty && adventuring && (insideArea ?? distanceToHostM <= StayM);

    /// <summary>
    /// The mission area's watch: inside, warned (outside since <paramref name="outsideSince"/>, still within the grace), or
    /// ended. <paramref name="outsideSince"/> is updated: NaN while inside.
    /// </summary>
    public static AreaVerdict Watch(bool inside, ref double outsideSince, double now)
    {
        if (inside)
        {
            outsideSince = double.NaN;
            return AreaVerdict.Inside;
        }
        if (double.IsNaN(outsideSince)) outsideSince = now;
        return now - outsideSince >= AreaGraceSeconds ? AreaVerdict.Ended : AreaVerdict.Warned;
    }

    /// <summary>Whether a step's time limit ran out (none: never).</summary>
    public static bool TimedOut(Step step, long stepAt, long now) => step.LimitSeconds > 0 && now - stepAt >= step.LimitSeconds;

    /// <summary>The actors a mission shows on a step; <see cref="StoryActor.WaitingAtStart"/> before it starts.</summary>
    public static IEnumerable<StoryActor> ActorsAt(QuestDef mission, int step)
    {
        if (mission.Story is not { } s) yield break;
        foreach (var a in s.Actors)
            if (a.On(step)) yield return a;
    }

    /// <summary>A mission starts for a player at most this far over or under the ground, m: a platform or a terrace, not a flight.</summary>
    public const float StartOverM = 6;

    /// <summary>
    /// The steps the Journal lists of a quest the player runs or has done: not the ones of a branch they did not take, nor a film,
    /// which nobody does.
    /// </summary>
    public static bool Listed(Step step, QuestsProgress p, QuestState? state) =>
        step is not CutsceneStep && (step.When is not { } when || when.Holds(QuestEngine.Flag(p, state, when.Flag)));

    /// <summary>What a rider is told on a mission's start: it begins on foot.</summary>
    public static string GetOffLine(string title) => $"Get off to start {title}.";

    /// <summary>The run is a check or probe of something else than the story (<c>--navcheck</c>, <c>--driveprobe</c>).</summary>
    public static bool ChecksElse(string[] args)
    {
        foreach (string a in args)
            if (a.StartsWith("--", StringComparison.Ordinal) && a is not ("--storycheck" or "--prologuecheck" or "--rephotocheck")
                && (a.EndsWith("check", StringComparison.Ordinal) || a.EndsWith("probe", StringComparison.Ordinal))) return true;
        return false;
    }

    // ---- the server's switch ---------------------------------------------------------------------------

    /// <summary><c>--story on|off</c>: on by default everywhere, public servers included (owner's decision, Dec 15 2026).</summary>
    public static bool ParseOn(string? arg) => arg is null || !(arg.Equals("off", StringComparison.OrdinalIgnoreCase)
        || arg.Equals("false", StringComparison.OrdinalIgnoreCase) || arg == "0");

    // ---- rides -------------------------------------------------------------------------------------------

    /// <summary>
    /// The category of a ride by its <c>RideKind</c> name (<c>Train</c> -> <c>train</c>), or null when its catalog decides
    /// (cars, trucks, motorbikes, bicycles, boats: the server's resolver names those).
    /// </summary>
    public static string? Category(string rideName) => rideName switch
    {
        "Train" => "train",
        "Helicopter" => "heli",
        "Plane" or "A320" or "Freighter" or "An124" => "plane",
        "Jetski" or "Speedboat" or "Steamer" => "boat",
        "RoadBike" or "EBike" or "EBikeOpen" => "bike",
        "Skis" or "Snowboard" => "ski",
        "Wingsuit" or "Parachute" or "Paraglider" => "air",
        "Forklift" or "Excavator" or "WheelLoader" or "MiniExcavator" or "CompactRoller" or "Telehandler" or "WheelLoaderForks" or "MiniDumper" => "machine",
        "Shuttle" => "shuttle",
        "Ufo" => "ufo",
        "Pigeon" => "pigeon",
        "Airstairs" => "machine",
        _ => null,
    };

    /// <summary>
    /// Whether a ride (<paramref name="ridden"/>: <c>category/Name</c>, as the server's resolver gives it: <c>train/Train</c>,
    /// <c>cablecar/Line 12</c>, <c>car/Golf</c>) is of the kind a step wants (a category or a name, any case).
    /// </summary>
    public static bool RideMatches(string wanted, string? ridden)
    {
        if (string.IsNullOrEmpty(ridden)) return false;
        int slash = ridden.IndexOf('/');
        var category = slash < 0 ? ridden.AsSpan() : ridden.AsSpan(0, slash);
        var name = slash < 0 ? ReadOnlySpan<char>.Empty : ridden.AsSpan(slash + 1);
        return category.Equals(wanted, StringComparison.OrdinalIgnoreCase) || name.Equals(wanted, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A ride kind as a sentence says it ("the cable car").</summary>
    public static string RideName(string kind) => kind.ToLowerInvariant() switch
    {
        "cablecar" => "cable car",
        "heli" => "helicopter",
        "machine" => "machine",
        "air" => "wings",
        _ => kind,
    };

    // ---- the cast (step 2 of #2393 brings their looks; the names are the plan's) -----------------------------

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["anna"] = "Anna", ["edith"] = "Edith", ["sepp"] = "Sepp", ["corinne"] = "Corinne", ["mirjam"] = "Mirjam",
        ["gisler"] = "Gisler", ["remo"] = "Remo", ["lina"] = "Lina", ["filmlab"] = "Bruno",
    };

    /// <summary>
    /// A cast member's name for a line ("sepp" -> "Sepp"); the id capitalised when not in the plan's cast. Someone whose name is
    /// not told yet (<see cref="CastMember.Unknown"/>) is "the old woman", until <paramref name="flag"/> knows the flag that tells it.
    /// </summary>
    public static string CastName(string cast, Func<string, string?>? flag = null) => StoryCast.Get(cast) is { } c && !c.Known(flag) ? c.Unknown
        : Names.TryGetValue(cast, out var n) ? n
        : cast.Length > 0 ? char.ToUpperInvariant(cast[0]) + cast[1..] : cast;

    /// <summary>
    /// What the story lends (#2662), used by nothing else: it cannot be dropped, thrown or sold, and goes back by itself. An errand's
    /// cargo is never lent, or the player's own would be taken with it.
    /// </summary>
    public static readonly Items.ItemId[] LentItems = [Items.ItemId.StakeBundle];
    public static bool IsLent(Items.ItemId item) => Array.IndexOf(LentItems, item) >= 0;

    /// <summary>How many of an item a mission lends its host on a step (#2662).</summary>
    public static int Lent(StoryLoad[] loads, Items.ItemId item, int step)
    {
        int n = 0;
        foreach (var l in loads)
            if (l.Item == item && l.On(step)) n += l.Count;
        return n;
    }

    /// <summary>
    /// The flags a helper who gets the mission takes with it (#2662): what this attempt set, and the host's own answer to a choice it
    /// was not asked again (a mission opened again skips it). Null: none.
    /// </summary>
    public static Dictionary<string, string>? HandedOn(QuestDef def, QuestsProgress host, IReadOnlyDictionary<string, string>? set)
    {
        Dictionary<string, string>? all = set == null ? null : new(set);
        foreach (var s in def.Steps)
            if (s is ChoiceStep c && all?.ContainsKey(c.Flag) != true && host.Flags.TryGetValue(c.Flag, out var said)) (all ??= new())[c.Flag] = said;
        return all;
    }

    /// <summary>The entity id a story NPC goes by in the shared events (<see cref="Errands.Escorted"/>).</summary>
    public static string CastEntity(string cast) => "cast:" + cast;
}
