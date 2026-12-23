using System;
using Godot;
using UnitSport.Avatar.Face;

namespace UnitSport.Concert;

/// <summary>
/// The rules of the lyric emoji (#2552): which glyph a pole of a lyric axis is, the desk's level, how many a second
/// and whose head one leaves over the crowd (<see cref="ConcertEmoji"/>), and which rise on the stage's screens
/// (<see cref="ConcertScreenEmoji"/>). Pure.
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

    // ---- on the screens (ConcertScreenEmoji): fixed slots of the song's time, so every client draws the same ----

    /// <summary>How long one takes from a screen's bottom edge to its top, s.</summary>
    public const float ScreenLife = 5f;
    /// <summary>An emoji's side, and how far it sways either way, as fractions of the screen's height.</summary>
    public const float ScreenMinSize = 0.3f, ScreenMaxSize = 0.4f, ScreenSway = 0.02f;

    /// <summary>One on a screen: <see cref="X"/> its centre as a fraction of the screen's width from the middle, <see cref="Size"/> of its height (0: the slot is empty).</summary>
    public readonly record struct ScreenEmoji(HeadGlyph Glyph, float X, float Size, float Seed);

    /// <summary>The most at once on a screen <paramref name="aspect"/> (width / height) wide, at full strength.</summary>
    public static int ScreenMax(float aspect) => Math.Clamp((int)MathF.Round(aspect * 3.5f), 3, 10);

    /// <summary>A slot's length on such a screen, s: one emoji at most is born in each.</summary>
    public static float ScreenPeriod(float aspect) => ScreenLife / ScreenMax(aspect);

    /// <summary>When the emoji of a slot is born, in song time.</summary>
    public static double ScreenBirth(int songId, int screen, long slot, float aspect) =>
        (slot + 0.6 * Hash01(songId, screen, slot, 0)) * ScreenPeriod(aspect);

    /// <summary>
    /// The emoji of a slot, with the lyric <paramref name="axes"/> as they are at its birth: none when their sum
    /// times the desk's <paramref name="level"/> does not reach the slot's own threshold. The axis is drawn in proportion to
    /// their strengths. Always inside the screen's width; in an outer third with <paramref name="outer"/>, or as far
    /// out as it goes on a screen too narrow for that.
    /// </summary>
    public static ScreenEmoji OnScreen(int songId, int screen, long slot, ReadOnlySpan<float> axes, float level, float aspect, bool outer)
    {
        float sum = 0f;
        foreach (float a in axes) sum += MathF.Abs(a) < 0.02f ? 0f : MathF.Abs(a);
        if (MathF.Min(1f, sum) * Level(level) <= Hash01(songId, screen, slot, 1)) return default;
        float pick = Hash01(songId, screen, slot, 2) * sum;
        int axis = 0;
        for (int i = 0; i < axes.Length; i++)
        {
            if (MathF.Abs(axes[i]) < 0.02f) continue;
            axis = i;
            if ((pick -= MathF.Abs(axes[i])) <= 0f) break;
        }
        float size = float.Lerp(ScreenMinSize, ScreenMaxSize, Hash01(songId, screen, slot, 3));
        // half of it and its sway, of the width
        float half = (size / 2 + ScreenSway) / aspect, edge = MathF.Max(0f, 0.5f - half);
        // across by the golden ratio from slot to slot, a little shaken: two in a row never pile up
        float u = (float)((slot * 0.618034 + Hash01(songId, screen, 0, 4) + 0.15 * Hash01(songId, screen, slot, 4)) % 1.0);
        float x = outer
            ? ((slot & 1) == 0 ? -1f : 1f) * float.Lerp(MathF.Min(edge, 1f / 6 + half), edge, u)
            : float.Lerp(-edge, edge, u);
        return new ScreenEmoji(Glyph(axis, axes[axis] > 0f), x, size, Hash01(songId, screen, slot, 5));
    }

    // a mix of its own (splitmix64's finish): the same on every machine and run
    private static float Hash01(int songId, int screen, long slot, int salt)
    {
        ulong x = (uint)songId * 0x9E3779B97F4A7C15UL ^ (ulong)slot * 0xD1B54A32D192ED03UL ^ (uint)(screen * 16 + salt) * 0x8CB92BA72F3D8DD7UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return ((x ^ (x >> 31)) >> 40) * (1f / (1 << 24));
    }
}
