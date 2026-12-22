using System;
using Godot;
using UnitSport.Avatar.Face;

namespace UnitSport.Concert;

/// <summary>
/// The rules of the emoji over the crowd (#2552, <see cref="ConcertEmoji"/>): which glyph a pole of a lyric axis is,
/// how many a second, the desk's level and whose head one leaves. Pure.
/// </summary>
public static class EmojiRules
{
    public const int Pool = 96;
    /// <summary>How long one is in the air, s.</summary>
    public const float LifeSeconds = 2.5f;
    /// <summary>Emoji a second from one axis at full strength and level.</summary>
    public const float RatePerAxis = 14f;
    /// <summary>Most leave a head between these distances from the camera, m; the <see cref="FarShare"/> anywhere past the nearest.</summary>
    public const float MinRange = 3f, NearRange = 60f, FarShare = 0.15f;
    private const int Tries = 32;
    /// <summary>Within this of the look's direction (cosine) a head counts as in view.</summary>
    private const float InView = 0.6f;

    // per axis of LyricConfig.AxisNames: its + pole, then its - pole
    private static readonly HeadGlyph[] Poles =
    {
        HeadGlyph.Joy, HeadGlyph.Sad, HeadGlyph.Heart, HeadGlyph.Angry, HeadGlyph.Star, HeadGlyph.Calm, HeadGlyph.Exclaim, HeadGlyph.Z,
    };

    public static HeadGlyph Glyph(int axis, bool positive) => Poles[axis * 2 + (positive ? 0 : 1)];

    /// <summary>The desk's level as it is kept: 0..1, not a number the default.</summary>
    public static float Level(float value) => float.IsNaN(value) ? 1f : Math.Clamp(value, 0f, 1f);

    /// <summary>Emoji a second for an axis at <paramref name="strength"/> -1..1.</summary>
    public static float Rate(float strength, float level) => MathF.Abs(strength) < 0.02f ? 0f : MathF.Abs(strength) * Level(level) * RatePerAxis;

    /// <summary>
    /// The head an emoji leaves, from <paramref name="heads"/> seen from <paramref name="eye"/> looking along the unit
    /// <paramref name="look"/> (all in the crowd's frame): a random one in view near the camera, now and then one further
    /// off, never one in its face; one out of view only when no other turns up, -1 if none will do.
    /// </summary>
    public static int Pick(ReadOnlySpan<Vector3> heads, Vector3 eye, Vector3 look, Random rng)
    {
        if (heads.IsEmpty) return -1;
        bool far = rng.NextDouble() < FarShare;
        int fallback = -1;
        for (int k = 0; k < Tries; k++)
        {
            int i = rng.Next(heads.Length);
            var to = heads[i] - eye;
            float d = to.LengthSquared();
            if (d < MinRange * MinRange) continue;
            float along = to.Dot(look);
            if ((far || d <= NearRange * NearRange) && along >= 0f && along * along >= InView * InView * d * look.LengthSquared()) return i;
            fallback = i;
        }
        return fallback;
    }
}
