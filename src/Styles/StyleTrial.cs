using System.Text.Json.Serialization;

namespace UnitSport.Styles;

/// <summary>How far a trial of Realistic+ has come. Saved with the settings, so the next start knows how the last one ended.</summary>
public enum TrialStage
{
    /// <summary>Picked in the settings, not yet restarted: it still draws as Realistic−.</summary>
    Picked,
    /// <summary>The restart was asked for; the new game has not said a word yet.</summary>
    Restarting,
    /// <summary>The new game runs and "Keep Realistic+?" has no answer yet.</summary>
    Asking,
    /// <summary>Kept, but only the title has been seen: the first world is where the heavy shaders are.</summary>
    Kept,
    /// <summary>Kept, and its first world is loading or has just come up.</summary>
    FirstWorld,
    /// <summary>Nobody answered: the game went back by itself, and the next start says so.</summary>
    GoneBack,
}

/// <summary>What a start does about a trial.</summary>
public enum TrialStep
{
    Nothing,
    /// <summary>Start again on Forward+; the new game asks.</summary>
    Restart,
    /// <summary>This is the new game: ask "Keep Realistic+?".</summary>
    Ask,
    /// <summary>The trial never got an answer (a crash, a hang, a kill): the former style, and say so.</summary>
    Revert,
    /// <summary>The countdown ran out last time: only say so.</summary>
    TellGoneBack,
    /// <summary>This computer has no Forward+: Realistic− instead, and say so.</summary>
    NoForwardPlus,
}

/// <summary>
/// The trial of Realistic+ (#2940): it can draw nothing on some machines, so picking it is only for good once the player has
/// said so in a game that runs on Forward+. <paramref name="From"/> is the style to go back to. Pure, and tested as such
/// (<c>StyleTrialTests</c>); <see cref="TrialRun"/> saves it, asks and restarts. docs/notes/styles/realistic-plus.md.
/// </summary>
public sealed record StyleTrial(
    [property: JsonConverter(typeof(JsonStringEnumConverter))] VisualStyle From,
    [property: JsonConverter(typeof(JsonStringEnumConverter))] TrialStage Stage)
{
    /// <summary>The trial after the settings went from one style to another; <paramref name="here"/>: it needs no restart, so there is nothing to try.</summary>
    public static StyleTrial? AfterChoice(StyleTrial? trial, VisualStyle was, VisualStyle now, bool here)
    {
        if (now != VisualStyle.RealisticHigh) return null;
        if (was == VisualStyle.RealisticHigh) return trial;
        return here ? null : new StyleTrial(was, TrialStage.Picked);
    }

    /// <summary>
    /// What a start does. <paramref name="restarted"/>: it was started by the game for Forward+
    /// (<see cref="RendererRelaunch.Flag"/>); <paramref name="forwardPlus"/>: it runs on it.
    /// </summary>
    public static TrialStep AtStart(StyleTrial? trial, VisualStyle saved, bool restarted, bool forwardPlus)
    {
        if (trial?.Stage == TrialStage.GoneBack) return TrialStep.TellGoneBack;
        if (saved != VisualStyle.RealisticHigh) return TrialStep.Nothing;
        if (restarted && !forwardPlus) return TrialStep.NoForwardPlus;
        return trial?.Stage switch
        {
            TrialStage.Picked => forwardPlus ? TrialStep.Ask : TrialStep.Restart,
            TrialStage.Restarting => restarted ? TrialStep.Ask : TrialStep.Revert,
            TrialStage.Asking or TrialStage.FirstWorld => TrialStep.Revert,
            _ => TrialStep.Nothing,
        };
    }
}
