using System;

namespace UnitSport.Styles;

/// <summary>
/// How much of the sky trees hide from an eye, and how far that eye opens (#2731, docs/notes/styles/realistic.md): under a
/// canopy a camera exposes for the shade, so the path can be read, and what the sun reaches is blown out.
/// </summary>
public static class CanopyModel
{
    /// <summary>Trees farther than this hide next to nothing that nearer ones do not.</summary>
    public const float ReachM = 30f;

    /// <summary>The most the exposure rises, in stops.</summary>
    public const float MostStops = 0.9f;

    /// <summary>
    /// What one tree adds to the sum <see cref="Hidden"/> takes: its share of the sky's light on level ground, as a
    /// wall as wide as its crown from the horizon up to its top.
    /// </summary>
    /// <param name="away">Metres from the eye to the trunk, on the level.</param>
    /// <param name="above">Metres from the eye up to the tree's top; none at or below it.</param>
    /// <param name="crown">The crown's radius, metres.</param>
    public static float Share(float away, float above, float crown)
    {
        if (above <= 0f || away >= ReachM) return 0f;
        // under the crown all of the sky above; its tips are thin, so the full width is only met at half the radius
        float near = MathF.Max(away, 0.5f * crown);
        float turn = MathF.Atan2(crown, near) / MathF.PI;
        float up2 = above * above / (above * above + near * near);
        return turn * up2;
    }

    /// <summary>The share of the sky hidden, 0..1, for the sum of the trees' shares: crowns behind each other hide the same sky.</summary>
    public static float Hidden(float sum) => 1f - MathF.Exp(-MathF.Max(sum, 0f));

    /// <summary>What the exposure is multiplied by: nothing beside a row of trees, all of it well inside a forest; none of it at night.</summary>
    public static float Gain(float hidden, float night)
    {
        float t = Math.Clamp((hidden - 0.45f) / (0.85f - 0.45f), 0f, 1f);
        return MathF.Pow(2f, MostStops * t * t * (3f - 2f * t) * (1f - Math.Clamp(night, 0f, 1f)));
    }

    /// <summary>The next value of a gain that follows <paramref name="to"/> as an eye does, over about a second.</summary>
    public static float Follow(float from, float to, float seconds) => to + (from - to) * MathF.Exp(-MathF.Max(seconds, 0f) / 1.1f);
}
