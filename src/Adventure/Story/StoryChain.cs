using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-runtime.md).

/// <summary>
/// A story chain (#2445, main story plan 3.1): authored missions in a fixed order, a quest source like the catalog. The
/// player's <see cref="Next"/> mission is the first one in order not done whose conditions hold; only its start is marked,
/// and walking into it starts it. Free roam in between: no meters, no gates. A chain may end early on an
/// <see cref="StoryEnding"/> (the prologue's walk-away) and go on when its resume flag is set.
/// </summary>
public sealed class StoryChain : IQuestSource
{
    /// <summary>The main story, "What the Ice Gives Back" (its missions come with the prologue's content, step 6 of #2393).</summary>
    public const string MainId = "main";

    private readonly QuestDef[] _missions;
    private readonly Dictionary<string, QuestDef> _byId;

    public string Id { get; }
    /// <summary>The chain's name for the Journal and the tracker ("What the Ice Gives Back").</summary>
    public string Title { get; }
    public IReadOnlyList<QuestDef> Missions => _missions;
    public StoryEnding[] Endings { get; init; } = [];
    /// <summary>The Journal's line once every mission is done ("The story continues in a later version."); empty: none.</summary>
    public string DoneLine { get; init; } = "";

    public StoryChain(string id, string title, params QuestDef[] missions)
    {
        Id = id;
        Title = title;
        foreach (var m in missions)
        {
            if (m.Story is not { } s || s.Chain != id) throw new ArgumentException($"{m.Id}: not a mission of the chain '{id}'");
            if (m.Start != QuestStart.Story) throw new ArgumentException($"{m.Id}: a story mission starts as QuestStart.Story");
            if (m.Repeatable) throw new ArgumentException($"{m.Id}: a story mission is never repeatable");
        }
        _missions = missions;
        _byId = missions.ToDictionary(m => m.Id);
    }

    public IEnumerable<QuestDef> For(QuestContext ctx) => _missions;
    public QuestDef? Resolve(string questId) => _byId.GetValueOrDefault(questId);

    /// <summary>The mission's place in the chain (0 first), or -1.</summary>
    public int IndexOf(string missionId) => Array.FindIndex(_missions, m => m.Id == missionId);

    /// <summary>
    /// The player's next mission: the first in order not done whose <see cref="StoryMission.When"/> holds (a running one is
    /// still its next). Null when every one is done or the chain stopped at an ending.
    /// </summary>
    public QuestDef? Next(QuestsProgress p)
    {
        foreach (var m in _missions)
        {
            if (p.Done.ContainsKey(m.Id)) continue;
            if (QuestEngine.Holds(p, null, m.Story!.When)) return m;
        }
        return null;
    }

    /// <summary>The ending the player is at: the chain has no next mission and the ending's condition holds. Null otherwise.</summary>
    public StoryEnding? Ended(QuestsProgress p)
    {
        if (Next(p) != null) return null;
        foreach (var e in Endings)
            if (e.When.Holds(p.Flags.GetValueOrDefault(e.When.Flag))) return e;
        return null;
    }

    /// <summary>Every mission is done, or the chain has no next (finished, or at an ending).</summary>
    public bool Finished(QuestsProgress p) => Next(p) == null;

    /// <summary>
    /// The Journal's line for this chain (#2662), the call that points on while the next mission waits (a missed one stays
    /// readable), and whether "Start the story anyway" stands beside it. Null: a chain with nothing written.
    /// </summary>
    public (string Line, string Call, bool Resumes)? Journal(QuestsProgress p)
    {
        if (_missions.Length == 0) return null;
        foreach (var m in _missions)
            if (p.Active.ContainsKey(m.Id)) return ($"{Title}: {m.Title}", "", false);
        if (Next(p) is { Story: { } s } next)
        {
            string call = s.Call is { } c && !p.Flags.ContainsKey(StoryEnding.AgainFlag(next.Id)) && _missions.Any(m => p.Done.ContainsKey(m.Id))
                ? $"{StoryRules.CastName(c.Cast, f => p.Flags.GetValueOrDefault(f))} called: \"{c.Line}\"" : "";
            return ("Next: " + s.NextLine(next.Title), call, false);
        }
        if (Ended(p) is { } e) return (e.Line.Length > 0 ? e.Line : e.Title, "", e.Resume != null);
        return DoneLine.Length > 0 ? (DoneLine, "", false) : null;
    }

    // ---- builders ----------------------------------------------------------------------------------

    /// <summary>A mission: <c>StoryChain.M("p1", "Ankunft", chain, "Bettmeralp", start, [steps], [rewards]) with { Story = ... }</c>.</summary>
    public static QuestDef M(string id, string title, string blurb, string chain, string place, TargetRef start, Step[] steps, Reward[] rewards,
        Func<StoryMission, StoryMission>? story = null)
    {
        var s = new StoryMission(chain, place, start);
        return new QuestDef(id, title, blurb, steps, rewards) { Start = QuestStart.Story, Story = story?.Invoke(s) ?? s, Source = "story:" + chain };
    }
}
