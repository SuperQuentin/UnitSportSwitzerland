using System;

namespace UnitSport.Adventure.Rewards;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/rephotography.md).

/// <summary>
/// The then/now moment's timing (#2639): the old picture alone for a breath, today coming in over it from the right, today
/// alone, then the line back to the middle with both to look at. The server lets the story go on when it is over.
/// </summary>
public static class PairReveal
{
    public const float Hold = 2.2f, Wipe = 3.4f, Rest = 1.3f, Back = 1.1f;
    public const float Seconds = Hold + Wipe + Rest + Back;

    /// <summary>The share of the picture still showing the old one, <paramref name="t"/> seconds in.</summary>
    public static float SplitAt(float t)
    {
        if (t <= Hold) return 1;
        if (t < Hold + Wipe) return 1 - Smooth((t - Hold) / Wipe);
        if (t <= Hold + Wipe + Rest) return 0;
        return t >= Seconds ? 0.5f : 0.5f * Smooth((t - Hold - Wipe - Rest) / Back);
    }

    private static float Smooth(float x) => x * x * (3 - 2 * x);
}
