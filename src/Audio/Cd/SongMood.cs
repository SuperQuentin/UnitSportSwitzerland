using System;

namespace UnitSport.Audio.Cd;

// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, SongMoodTests).

/// <summary>What a stretch of a song feels like, for the faces, the move picks and the singing gestures (#2501). Append only.</summary>
public enum SongFeel : byte { Neutral, Joyful, Euphoric, Tender, Melancholic, Intense, Dreamy }

/// <summary>
/// The musical mood of a song at a moment (#2501): <paramref name="Valence"/> -1 sad .. +1 happy,
/// <paramref name="Energy"/> 0..1, and the <paramref name="Feel"/> they add up to. Worked out from the CD's own analysis
/// (<see cref="SongMoodReader"/>): there are no lyrics to read, only the sung notes, the sound and the form.
/// </summary>
public readonly record struct SongMood(float Valence, float Energy, SongFeel Feel)
{
    /// <summary>No analysis, no vocal, nothing playing: the face and the moves stay as they were before the mood.</summary>
    public static readonly SongMood Neutral = new(0f, 0.5f, SongFeel.Neutral);
}

/// <summary>What the analysis measured over one section of a song, the mood's whole input.</summary>
/// <param name="Level">Mean loudness, 0..1 of the track's own range.</param>
/// <param name="Bright">Mean brightness (spectral centroid), 0..1.</param>
/// <param name="Bass">Mean bass level, 0..1.</param>
/// <param name="Bpm">The tempo the kicks are at.</param>
/// <param name="Kind">The section's <see cref="SectionKind"/> number: 0 calm .. 3 chorus.</param>
/// <param name="VoicedSeconds">How long the voice is on a pitch in the stretch the key was read from.</param>
/// <param name="RiseRate">Climbing runs of the melody per second; <paramref name="FallRate"/> the falling ones.</param>
/// <param name="HoldShare">The share of the section on a long sung note, 0..1.</param>
/// <param name="Drop">A drop starts in the section (the bass comes back hard).</param>
/// <param name="Build">A build into a drop runs in it.</param>
public readonly record struct MoodFeatures(float Level, float Bright, float Bass, float Bpm, int Kind, float VoicedSeconds,
    float RiseRate, float FallRate, float HoldShare, bool Drop, bool Build);

/// <summary>The mood's maths on those features (#2501): pure, no allocation but the key's two 12-number rotations on the stack.</summary>
public static class SongMoodMath
{
    // Krumhansl-Schmuckler key profiles (tonic first): how much each pitch class weighs in a major / minor key
    private static readonly float[] Major = { 6.35f, 2.23f, 3.48f, 2.33f, 4.38f, 4.09f, 2.52f, 5.19f, 2.39f, 3.66f, 2.29f, 2.88f };
    private static readonly float[] Minor = { 6.33f, 2.68f, 3.52f, 5.38f, 2.60f, 3.53f, 2.54f, 4.75f, 3.98f, 2.69f, 3.34f, 3.17f };

    /// <summary>Seconds of sung pitch for the key to count in full.</summary>
    public const float KeySeconds = 5f;

    /// <summary>
    /// The mode of a pitch-class histogram (12 weights, C first): the best major key's correlation less the best minor
    /// key's, about -0.5 (minor) .. +0.5 (major); <paramref name="strength"/> is the better of the two, how much like a key it is.
    /// </summary>
    public static float Mode(ReadOnlySpan<float> pitchClasses, out float strength)
    {
        strength = 0f;
        if (pitchClasses.Length < 12) return 0f;
        float sum = 0f;
        for (int i = 0; i < 12; i++) sum += pitchClasses[i];
        if (sum <= 1e-6f) return 0f;
        float bestMajor = -1f, bestMinor = -1f;
        for (int tonic = 0; tonic < 12; tonic++)
        {
            bestMajor = MathF.Max(bestMajor, Correlation(pitchClasses, Major, tonic));
            bestMinor = MathF.Max(bestMinor, Correlation(pitchClasses, Minor, tonic));
        }
        strength = MathF.Max(bestMajor, bestMinor);
        return bestMajor - bestMinor;
    }

    /// <summary>Pearson correlation of the histogram with a profile starting at <paramref name="tonic"/>.</summary>
    private static float Correlation(ReadOnlySpan<float> x, float[] profile, int tonic)
    {
        float mx = 0f, my = 0f;
        for (int i = 0; i < 12; i++) { mx += x[i]; my += profile[i]; }
        mx /= 12f; my /= 12f;
        float sxy = 0f, sxx = 0f, syy = 0f;
        for (int i = 0; i < 12; i++)
        {
            float a = x[(i + tonic) % 12] - mx, b = profile[i] - my;
            sxy += a * b; sxx += a * a; syy += b * b;
        }
        return sxx <= 1e-9f ? 0f : sxy / MathF.Sqrt(sxx * syy);
    }

    /// <summary>The mood of a stretch of a song.</summary>
    public static SongMood Of(in MoodFeatures f, ReadOnlySpan<float> pitchClasses)
    {
        float mode = Mode(pitchClasses, out float strength);
        // a key is trusted by how long it was sung and how much like a key it is
        float conf = Math.Clamp(f.VoicedSeconds / KeySeconds, 0f, 1f) * Math.Clamp((strength - 0.25f) / 0.45f, 0f, 1f);
        float modeV = Math.Clamp(mode / 0.35f, -1f, 1f);
        float brightV = Math.Clamp((f.Bright - 0.5f) * 2.5f, -1f, 1f);
        float tempoV = Math.Clamp((f.Bpm - 105f) / 50f, -1f, 1f);
        float kindV = f.Kind switch { 0 => -0.2f, 2 => 0.3f, 3 => 0.4f, _ => 0f };
        float riseV = Math.Clamp((f.RiseRate - f.FallRate) * 15f, -1f, 1f);
        // without a trusted key the mood rests on the sound alone, a little less sure of itself
        float valence = conf > 0.15f
            ? conf * 0.55f * modeV + (1f - conf * 0.55f) * (0.35f * brightV + 0.3f * tempoV + 0.2f * kindV + 0.15f * riseV)
            : 0.8f * (0.4f * brightV + 0.35f * tempoV + 0.15f * kindV + 0.1f * riseV);
        if (f.Drop) valence += 0.15f;
        valence = Math.Clamp(valence, -1f, 1f);

        float kindE = f.Kind switch { 0 => 0.15f, 2 => 0.8f, 3 => 0.95f, _ => 0.45f };
        float tempoE = Math.Clamp((f.Bpm - 70f) / 110f, 0f, 1f);
        float energy = Math.Clamp(0.4f * f.Level + 0.15f * f.Bass + 0.15f * tempoE + 0.25f * kindE + (f.Drop ? 0.08f : 0f) + (f.Build ? 0.05f : 0f), 0f, 1f);
        return new SongMood(valence, energy, FeelOf(valence, energy, f.HoldShare));
    }

    /// <summary>The feel a valence and an energy add up to.</summary>
    public static SongFeel FeelOf(float valence, float energy, float holdShare = 0f)
    {
        if (energy >= 0.72f && valence >= 0.12f) return SongFeel.Euphoric;
        if (energy >= 0.65f) return SongFeel.Intense;
        if (valence <= -0.2f) return SongFeel.Melancholic;
        if (valence >= 0.2f && energy >= 0.4f) return SongFeel.Joyful;
        if (energy < 0.42f) return valence >= 0.12f && holdShare < 0.5f ? SongFeel.Tender : SongFeel.Dreamy;
        return SongFeel.Neutral;
    }

    /// <summary>One mood eased towards another by <paramref name="t"/> 0..1 (a section change): the feel switches halfway.</summary>
    public static SongMood Lerp(in SongMood a, in SongMood b, float t) =>
        new(a.Valence + (b.Valence - a.Valence) * t, a.Energy + (b.Energy - a.Energy) * t, t < 0.5f ? a.Feel : b.Feel);
}
