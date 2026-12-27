using System;

namespace UnitSport.Styles;

/// <summary>
/// How much of the sky trees hide from an eye, and how far that eye opens (#2731, docs/notes/styles/realistic.md): under a
/// canopy a camera exposes for the shade, so the path can be read, and what the sun reaches is blown out. It goes by the trees
/// all round the eye, never by the picture: turning the head changes nothing, and beside a wood, where half the sky is
/// free, neither does the wood.
/// </summary>
public static class CanopyModel
{
    /// <summary>Trees farther than this count for nothing; they fade out toward it.</summary>
    public const float ReachM = 30f;

    /// <summary>The most the exposure rises, in stops.</summary>
    public const float MostStops = 0.9f;

    /// <summary>The directions the sky is parted into: crowns behind each other hide the same part, those opposite do not.</summary>
    public const int Parts = 8;

    private const float Part = 2f * MathF.PI / Parts;

    /// <summary>
    /// Adds one tree to the parts of the sky it stands in: a wall as wide as its crown from the horizon up to its top, by the
    /// light that part of the sky would give level ground.
    /// </summary>
    /// <param name="x">Metres from the eye to the trunk, one way on the level.</param>
    /// <param name="z">And the other way.</param>
    /// <param name="above">Metres from the eye up to the tree's top; none at or below it.</param>
    /// <param name="crown">The crown's radius, metres.</param>
    public static void Add(Span<float> parts, float x, float z, float above, float crown)
    {
        float away2 = x * x + z * z;
        if (above <= 0f || away2 >= ReachM * ReachM) return;
        float away = MathF.Sqrt(away2);
        float near = MathF.Max(away, 0.5f * crown);
        float r = away / ReachM;
        float up2 = above * above / (above * above + near * near) * (1f - r * r * r * r);
        float mid = MathF.Atan2(z, x), half = MathF.Atan2(crown, away);
        for (int k = 0; k < Parts; k++)
        {
            float d = MathF.IEEERemainder(mid - (k + 0.5f) * Part, 2f * MathF.PI);
            parts[k] += MathF.Max(0f, MathF.Min(d + half, Part / 2f) - MathF.Max(d - half, -Part / 2f)) / Part * up2;
        }
    }

    /// <summary>The share of the sky hidden, 0..1.</summary>
    public static float Hidden(ReadOnlySpan<float> parts)
    {
        float sum = 0f;
        foreach (float p in parts) sum += 1f - MathF.Exp(-1.5f * p);
        return sum / parts.Length;
    }

    /// <summary>What the exposure is multiplied by: 1 beside a wood, a street's row of trees or by night, all of it some 5 to 10 m inside a forest.</summary>
    public static float Gain(float hidden, float night)
    {
        float t = Math.Clamp((hidden - 0.6f) / (0.88f - 0.6f), 0f, 1f);
        return MathF.Pow(2f, MostStops * t * t * (3f - 2f * t) * (1f - Math.Clamp(night, 0f, 1f)));
    }

    /// <summary>The next value of a gain that follows <paramref name="to"/>, slowly: in and out of a wood's edge must not pump.</summary>
    public static float Follow(float from, float to, float seconds) => to + (from - to) * MathF.Exp(-MathF.Max(seconds, 0f) / 3f);
}
