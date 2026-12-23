using System;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// The 28 GoEmotions labels of the emotion classifier (#2552) on the lyric axes. A label at its publisher's
/// threshold scores the axis's <c>on</c>; a side is its strongest label, an axis the positive side less the
/// negative one. Pure.
/// </summary>
public static class EmotionMap
{
    /// <summary>The model's output order, each with the publisher's threshold.</summary>
    public static readonly (string Label, float Threshold)[] Labels =
    {
        ("admiration", .4f), ("amusement", .2f), ("anger", .28f), ("annoyance", .16f), ("approval", .16f), ("caring", .28f),
        ("confusion", .16f), ("curiosity", .26f), ("desire", .3f), ("disappointment", .16f), ("disapproval", .2f),
        ("disgust", .32f), ("embarrassment", .2f), ("excitement", .18f), ("fear", .2f), ("gratitude", .6f), ("grief", .1f),
        ("joy", .26f), ("love", .5f), ("nervousness", .62f), ("optimism", .4f), ("pride", .28f), ("realization", .18f),
        ("relief", .32f), ("remorse", .14f), ("sadness", .34f), ("surprise", .2f), ("neutral", .36f),
    };

    // no label means calm or bored: the negative sides of excitement_calm and surprise_boredom stay 0
    private static readonly (string[] Positive, string[] Negative)[] Axes =
    {
        (new[] { "joy", "amusement", "gratitude", "optimism" }, new[] { "sadness", "grief", "disappointment", "remorse" }),
        (new[] { "love", "caring", "desire" }, new[] { "anger", "annoyance", "disgust", "disapproval" }),
        (new[] { "excitement" }, Array.Empty<string>()),
        (new[] { "surprise" }, Array.Empty<string>()),
    };

    /// <summary>Whether any label stands for that side of an axis.</summary>
    public static bool Covers(int axis, bool positive) => (positive ? Axes[axis].Positive : Axes[axis].Negative).Length > 0;

    /// <summary>Linear from 0 to <paramref name="on"/> at the threshold, then from there to 1 at certainty.</summary>
    public static float Normalise(float probability, float threshold, float on) => Math.Clamp(probability <= threshold
        ? on * probability / threshold
        : on + (1f - on) * (probability - threshold) / (1f - threshold), 0f, 1f);

    /// <summary>One score in [-1, 1] per axis from the model's logits; <paramref name="on"/> is per axis.</summary>
    public static float[] Score(ReadOnlySpan<float> logits, ReadOnlySpan<float> on)
    {
        var scores = new float[Axes.Length];
        for (int a = 0; a < Axes.Length; a++)
            scores[a] = Side(logits, Axes[a].Positive, on[a]) - Side(logits, Axes[a].Negative, on[a]);
        return scores;
    }

    private static float Side(ReadOnlySpan<float> logits, string[] labels, float on)
    {
        float best = 0f;
        foreach (string label in labels)
        {
            int i = 0;
            while (Labels[i].Label != label) i++;
            best = Math.Max(best, Normalise(1f / (1f + MathF.Exp(-logits[i])), Labels[i].Threshold, on));
        }
        return best;
    }
}
