using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-runtime.md).

/// <summary>
/// A story mission's part of its <see cref="QuestDef"/> (#2445, main story plan 3): the chain it belongs to, where it starts
/// (the one next point the map, the compass and the tracker show while it is the player's next), an hour window on the start,
/// the area the attempt must stay in, the flag conditions that make it the next one (branches, the secret ending), the story
/// actors it shows (phasing, step 2), the phone call that points at it, and what a co-op helper earns. Data, never code.
/// </summary>
public sealed record StoryMission(string Chain, string Place, TargetRef StartAt)
{
    /// <summary>The plan a story mission needs: <see cref="QuestEngine.Playable"/> refuses every one while the server's <c>--story off</c>.</summary>
    public const string Plan = "story";

    /// <summary>The start waits for these local hours (Swiss time; the shared clock, never changed by the story). Null: any hour.</summary>
    public HourWindow? Window { get; init; }
    /// <summary>The area the attempt stays in: leaving it ends the attempt, and the start marker comes back. Null: no limit.</summary>
    public AreaTarget? Area { get; init; }
    /// <summary>The mission is the chain's next only when these hold (a branch taken by an earlier choice).</summary>
    public FlagCond[] When { get; init; } = [];
    /// <summary>The story actors it shows, and when (phasing draws them for the attempt's players only; step 2 of #2393).</summary>
    public StoryActor[] Actors { get; init; } = [];
    /// <summary>The phone rings once with this line when the mission before it ends (the plan's 3.3); null: no call.</summary>
    public StoryCall? Call { get; init; }
    /// <summary>
    /// What a co-op helper earns who is past this mission or not there yet (plan 3.4): cash and reputation. Null: the default
    /// (<see cref="StoryRules.HelpedRewards"/>: CHF 60 and 5 reputation in the mission's canton).
    /// </summary>
    public Reward[]? Helped { get; init; }

    /// <summary>The tracker's line for the next point: "Das Hüttenbuch · Ernen", with its window when it has one.</summary>
    public string NextLine(string title) => Window is { } w ? $"{title} · {Place} · {w.Describe()}" : $"{title} · {Place}";
}

/// <summary>
/// A condition on a story flag (#2445): <see cref="Is"/> a value, or <see cref="Not"/> a value (an unset flag is "not" any
/// value), or, with neither, merely set. <c>new FlagCond("p3.tin", Not: "forget")</c>.
/// </summary>
public sealed record FlagCond(string Flag, string? Is = null, string? Not = null)
{
    public bool Holds(string? value) => Is != null ? value == Is : Not != null ? value != Not : value != null;

    public override string ToString() => Is != null ? $"{Flag} = {Is}" : Not != null ? $"{Flag} != {Not}" : $"{Flag} set";
}

/// <summary>
/// Local hours a story start waits for (#2445): from <see cref="From"/> to <see cref="To"/> (hours 0-24, wrapping past
/// midnight when <see cref="To"/> is not after <see cref="From"/>). The story never changes the shared clock: it waits.
/// </summary>
public sealed record HourWindow(double From, double To = 24)
{
    public bool Open(double hour)
    {
        hour = ((hour % 24) + 24) % 24;
        return From < To ? hour >= From && hour < To : hour >= From || hour < To;
    }

    /// <summary>"from 21:00", or "21:00-03:00" when it closes before midnight or wraps.</summary>
    public string Describe() => To >= 24 && From < To ? "from " + Clock(From) : $"{Clock(From)}–{Clock(To)}";

    public static string Clock(double hour)
    {
        int minutes = (int)Math.Round(((hour % 24) + 24) % 24 * 60) % (24 * 60);
        return (minutes / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// A story actor a mission shows (#2445, the phasing seam for step 2 of #2393): a cast member (<see cref="Cast"/>, the story
/// cast's id) at a place, while the attempt is on steps <see cref="FromStep"/>..<see cref="ToStep"/>; <see cref="FromStep"/>
/// <see cref="WaitingAtStart"/> (-1) shows it at the next point before the mission starts ("talk to the character waiting
/// there"). Only the attempt's players (the host and the helpers who joined) see it; strangers never do.
/// </summary>
public sealed record StoryActor(string Id, string Cast, TargetRef At, int FromStep = 0, int ToStep = int.MaxValue)
{
    public const int WaitingAtStart = -1;

    /// <summary>Which way it faces at its place, degrees from true north clockwise (a person turns to a player within a few metres anyway).</summary>
    public float Heading { get; init; }
    /// <summary>Its idle here (null: the cast entry's own, <see cref="CastMember.Idle"/>): Anna standing for once, a prop circling.</summary>
    public CastIdle? Idle { get; init; }

    public bool On(int step) => step >= FromStep && step <= ToStep;
}

/// <summary>The once-ringing phone call that points at the next mission (plan 3.3): who calls and the one line. It starts nothing.</summary>
public sealed record StoryCall(string Cast, string Line);

/// <summary>
/// An ending of a chain (#2445): it holds when its condition does and the chain has no next mission (the prologue's "Hand it
/// in and forget it"). <see cref="Resume"/> is the flag a "Start the story anyway" sets to go on.
/// </summary>
public sealed record StoryEnding(string Id, string Title, FlagCond When, (string Flag, string Value)? Resume = null);

/// <summary>
/// The story mission a player helps a host with (#2445, co-op), as the server mirrors it into the helper's <c>quests</c>
/// section for its tracker: the host's mission, its step and count, the host's name. Not the helper's own progress.
/// </summary>
public sealed class StoryJoin
{
    public string Mission { get; set; } = "";
    public long Host { get; set; }
    public string HostName { get; set; } = "";
    public int Step { get; set; }
    public int Count { get; set; }
    /// <summary>The attempt's id (the host's start time and peer): a client cues a cutscene once per attempt and step.</summary>
    public long Attempt { get; set; }
    /// <summary>The host's restarts so far (<see cref="QuestState.Tries"/>): a cutscene at a checkpoint plays again for the helper too.</summary>
    public int Tries { get; set; }
}
