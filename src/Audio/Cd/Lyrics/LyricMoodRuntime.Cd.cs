using System;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>The part of <see cref="LyricMoodRuntime"/> that needs a CD and its music.</summary>
public static partial class LyricMoodRuntime
{
    /// <summary>The CD's lyric mood at <paramref name="songT"/>; all zero with no lyrics.</summary>
    public static void Sample(CdInfo cd, double songT, Span<float> axes) => Sample(cd.Lyrics, songT, axes);

    /// <summary>
    /// The mean <see cref="SongMoodReader.MusicAt"/> energy of a stretch of the CD, for <see cref="LyricGate"/>; null with no
    /// analysis. The music alone: with the words in, a stored timeline would change its own gate. Main thread: the mood table is built on first use.
    /// </summary>
    public static Func<float, float, float?> MusicEnergy(CdInfo cd) => (t0, t1) =>
    {
        if (cd.Analysis == null) return null;
        float sum = 0f;
        int n = 0;
        for (float t = t0; t <= t1 || n == 0; t += 0.5f, n++) sum += SongMoodReader.MusicAt(cd, t).Energy;
        return sum / n;
    };
}
