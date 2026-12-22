using System;
using System.Collections.Generic;

namespace UnitSport.Core;

// Plain C#, no Godot: linked into the unit tests (ActivityFlowTests). Docs: docs/notes/ui/activity-flow.md.

/// <summary>What holds the input and lets go of it when an activity takes the player over.</summary>
public interface IYieldsToActivity
{
    /// <summary>Close, without acting on anything half done. <paramref name="instantly"/>: no animation, nothing pending left to run.</summary>
    void Yield(bool instantly);
}

/// <summary>What a player may not open while an activity runs. The pause menu, the chat and the Activities screen always work.</summary>
[Flags]
public enum ActivityDoor { None = 0, Phone = 1, Map = 2 }

/// <summary>One row of the table: the activity's key (the <c>Rounds.Mode</c> name where it has one), its name, and what it blocks.</summary>
public sealed record ActivityRule(string Key, string Name, ActivityDoor Blocks = ActivityDoor.None);

/// <summary>
/// The client's one way into an activity (#2562): <see cref="Starting"/> when the server says it starts, <see cref="Takeover"/>
/// right before anything moves or takes over the body, <see cref="End"/> when it is over. All idempotent.
/// </summary>
public static class ActivityFlow
{
    public const string BattleRoyale = "br", Versteckis = "versteckis", Paint = "paint", Race = "race", Fight = "fight",
        Aura = "aura", Schwing = "schwing", TeleportAccept = "tp";

    /// <summary>The one table. A new activity adds its row here.</summary>
    public static readonly IReadOnlyList<ActivityRule> Rules = new ActivityRule[]
    {
        new(BattleRoyale, "Battle Royale"),
        new(Versteckis, "Versteckis"),
        new(Paint, "Paint arena", ActivityDoor.Phone | ActivityDoor.Map),
        new(Race, "Race"),
        new(Fight, "Fist fight"),
        new(Aura, "Aura battle"),
        new(Schwing, "Schwingen"),
        new(TeleportAccept, "Teleport"),
    };

    public static ActivityRule? Find(string key)
    {
        for (int i = 0; i < Rules.Count; i++)
            if (Rules[i].Key == key) return Rules[i];
        return null;
    }

    /// <summary>The activity that has the player now, or null.</summary>
    public static ActivityRule? Current { get; private set; }

    /// <summary>Raised after a takeover: the game takes the mouse back.</summary>
    public static event Action? Resumed;

    /// <summary>Holds that no <see cref="IYieldsToActivity"/> stands behind (a focused text field).</summary>
    public static Action<object>? YieldOther { get; set; }

    // what closes without holding UiFocus at that moment (the phone in its camera app, a page stack)
    private static readonly List<IYieldsToActivity> Always = new();

    public static void Register(IYieldsToActivity one) { if (!Always.Contains(one)) Always.Add(one); }
    public static void Unregister(IYieldsToActivity one) => Always.Remove(one);

    /// <summary>The server says the activity starts: everything open closes. False for a key with no row.</summary>
    public static bool Starting(string key)
    {
        if (Find(key) == null) return false;
        YieldAll(instantly: false);
        return true;
    }

    /// <summary>The body is about to be moved or taken: everything closes at once, and the activity's doors shut.</summary>
    public static bool Takeover(string key)
    {
        if (Find(key) is not { } rule) return false;
        Current = rule;
        YieldAll(instantly: true);
        Resumed?.Invoke();
        return true;
    }

    /// <summary>The activity is over (result, refusal, leave, kick, lost link): its doors open again. Nothing reopens.</summary>
    public static void End(string key)
    {
        if (Current?.Key == key) Current = null;
    }

    /// <summary>Leaving a world.</summary>
    public static void Reset() => Current = null;

    public static bool Allows(ActivityDoor door) => Current == null || (Current.Blocks & door) == 0;

    private static void YieldAll(bool instantly)
    {
        foreach (var one in Always.ToArray()) one.Yield(instantly);
        foreach (var owner in UiFocus.Holders())
        {
            if (owner is IYieldsToActivity yields) yields.Yield(instantly);
            else YieldOther?.Invoke(owner);
        }
    }
}
