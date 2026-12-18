using System;

namespace UnitSport.Audio.Cd;

/// <summary>
/// Reads a CD's mood at a moment (#2501, <see cref="SongMoodMath"/>) from the analysis it already carries: no new version,
/// no re-analysis. The sections' moods are worked out once per CD (<see cref="CdAnalysis.MoodTable"/>), the read itself
/// allocates nothing, eases across a section change and follows the loudness and the melody a little inside one. A CD with
/// no analysis, no vocal or no sections still has a mood (from the sound, the tempo and the form), or <see cref="SongMood.Neutral"/>.
/// </summary>
public static class SongMoodReader
{
    /// <summary>Seconds a new section's mood takes to arrive.</summary>
    public const double Ease = 2.0;

    public static SongMood At(CdInfo cd, double songT)
    {
        if (cd.Analysis is not { } a) return SongMood.Neutral;
        var table = a.MoodTable ??= Build(cd, a);
        if (table.Length == 0) return SongMood.Neutral;
        var starts = a.SectionStarts;
        int idx = 0;
        for (int i = 1; i < starts.Length && songT >= starts[i]; i++) idx = i;
        idx = Math.Min(idx, table.Length - 1);
        var mood = table[idx];
        if (idx > 0)
        {
            double since = songT - starts[idx];
            if (since < Ease)
            {
                float k = (float)(since / Ease);
                mood = SongMoodMath.Lerp(table[idx - 1], mood, k * k * (3f - 2f * k));
            }
        }
        // inside a section: the moment's loudness and the melody's climb move it a little
        float energy = mood.Energy, valence = mood.Valence;
        if (songT >= 0 && CdAnalysisRuntime.Sample(cd, songT, out float level, out _) && level > 0f) energy = 0.8f * energy + 0.2f * level;
        CdAnalysisRuntime.MelodyAt(cd, songT, out float rise, out _, out _);
        valence = Math.Clamp(valence + 0.08f * rise, -1f, 1f);
        return new SongMood(valence, energy, mood.Feel);
    }

    /// <summary>The feel of the section at <paramref name="songT"/>, steady through it (no easing, no live loudness): what the move picks read.</summary>
    public static SongFeel SectionFeel(CdInfo cd, double songT)
    {
        if (cd.Analysis is not { } a) return SongFeel.Neutral;
        var table = a.MoodTable ??= Build(cd, a);
        int idx = 0;
        for (int i = 1; i < a.SectionStarts.Length && songT >= a.SectionStarts[i]; i++) idx = i;
        return table.Length == 0 ? SongFeel.Neutral : table[Math.Min(idx, table.Length - 1)].Feel;
    }

    /// <summary>One mood per section (a song without sections is one), built from the envelope, the bands and the sung pitches.</summary>
    private static SongMood[] Build(CdInfo cd, CdAnalysis a)
    {
        float[] starts = a.SectionStarts.Length > 0 ? a.SectionStarts : new[] { 0f };
        var moods = new SongMood[starts.Length];
        byte[] env = a.EnvBytes(), bands = a.BandBytes(), voc = a.VocalBytes();
        int vsb = a.Version >= 4 ? VocalAnalyzer.FrameBytes : 4;
        int envN = env.Length / 2, bandN = bands.Length / 4, vocN = voc.Length / vsb;
        float tempo = cd.Hard ? HardDance.Tempo(cd) : cd.Bpm;
        // the whole song's sung pitches: a section with next to no voice reads its key from here
        var song = new float[12];
        float songVoiced = SungPitches(voc, vsb, vocN, 0, vocN, song);
        var section = new float[12];
        for (int i = 0; i < starts.Length; i++)
        {
            float t0 = starts[i], t1 = i + 1 < starts.Length ? starts[i + 1] : Math.Max(cd.Duration, t0 + 1f);
            int f0 = (int)(t0 * CdAnalysis.EnvRate), f1 = Math.Max(f0 + 1, (int)(t1 * CdAnalysis.EnvRate));
            float level = Mean(env, 2, 0, envN, f0, f1, 0.5f), bass = Mean(bands, 4, 2, bandN, f0, f1, 0.5f);
            float bright = Mean(bands, 4, 3, bandN, f0, f1, 0.5f);
            Array.Clear(section);
            float voiced = SungPitches(voc, vsb, vocN, f0, f1, section);
            var pitches = voiced >= 2f ? section : song;
            float seconds = voiced >= 2f ? voiced : songVoiced;
            float len = Math.Max(t1 - t0, 1f);
            var f = new MoodFeatures(level, bright, bass, tempo, i < a.SectionKinds.Length ? a.SectionKinds[i] : 1, seconds,
                Count(a.Rises, t0, t1) / len, Count(a.Falls, t0, t1) / len, Held(a.Holds, t0, t1) / len,
                Any(a.Drops, t0, t1), Any(a.BuildStarts, t0, t1));
            moods[i] = SongMoodMath.Of(f, pitches);
        }
        return moods;
    }

    /// <summary>Adds the sung frames' pitch classes (weighted by the voice's level) to <paramref name="into"/>; seconds of pitched voice.</summary>
    private static float SungPitches(byte[] voc, int stride, int n, int f0, int f1, float[] into)
    {
        float frames = 0f;
        for (int f = f0; f < Math.Min(f1, n); f++)
        {
            byte pitch = voc[stride * f + 3];
            if (pitch == 0) continue;
            float w = voc[stride * f] / 255f;
            if (w < 0.05f) continue;
            into[pitch % 12] += w;
            frames += 1f;
        }
        return frames / CdAnalysis.EnvRate;
    }

    private static float Mean(byte[] data, int stride, int lane, int n, int f0, int f1, float none)
    {
        f1 = Math.Min(f1, n);
        if (f0 >= f1) return none;
        float sum = 0f;
        for (int f = f0; f < f1; f++) sum += data[stride * f + lane];
        return sum / (f1 - f0) / 255f;
    }

    private static int Count(float[] pairs, float t0, float t1)
    {
        int n = 0;
        for (int i = 0; i + 1 < pairs.Length; i += 2) if (pairs[i] >= t0 && pairs[i] < t1) n++;
        return n;
    }

    private static float Held(float[] pairs, float t0, float t1)
    {
        float s = 0f;
        for (int i = 0; i + 1 < pairs.Length; i += 2) s += Math.Max(0f, Math.Min(pairs[i + 1], t1) - Math.Max(pairs[i], t0));
        return s;
    }

    private static bool Any(float[] times, float t0, float t1)
    {
        foreach (float t in times) if (t >= t0 && t < t1) return true;
        return false;
    }

    // ---------------------------------------------------------------- self-test (--beatcheck)

    /// <summary>
    /// A song built by hand (a 20 s major verse sung over a quiet bed, then a 20 s minor one, 20 s of a louder instrumental
    /// chorus), read through the real path: the major verse is happier than the minor one, the mood eases over the change,
    /// the instrumental part has one from the sound alone, and a CD with no analysis reads neutral.
    /// </summary>
    public static bool SelfCheck()
    {
        const int rate = CdAnalysis.EnvRate, secs = 60;
        var env = new byte[secs * rate * 2];
        var bands = new byte[secs * rate * 4];
        var voc = new byte[secs * rate * VocalAnalyzer.FrameBytes];
        int[] major = { 60, 64, 67, 64, 62, 60, 67, 69 }, minor = { 57, 60, 64, 60, 59, 57, 64, 65 };   // C major, A minor tunes
        for (int f = 0; f < secs * rate; f++)
        {
            double t = f / (double)rate;
            bool chorus = t >= 40;
            env[2 * f] = (byte)(chorus ? 230 : 110);
            bands[4 * f + 2] = (byte)(chorus ? 200 : 90);
            bands[4 * f + 3] = (byte)(chorus ? 170 : 110);
            if (chorus) continue;
            int[] tune = t < 20 ? major : minor;
            voc[VocalAnalyzer.FrameBytes * f] = 200;
            voc[VocalAnalyzer.FrameBytes * f + 3] = (byte)tune[(int)(t * 1.5) % tune.Length];
        }
        var analysis = new CdAnalysis
        {
            Version = CdAnalysis.CurrentVersion, Env = Convert.ToBase64String(env), Bands = Convert.ToBase64String(bands),
            Vocal = Convert.ToBase64String(voc), SectionStarts = new[] { 0f, 20f, 40f }, SectionKinds = new[] { 1, 1, 3 },
        };
        var cd = new CdInfo(990001, "mood", secs, 118f, 0f, MusicStyle.Pop, 0.5f, Analysis: analysis);
        SongMood happy = At(cd, 15), sad = At(cd, 35), loud = At(cd, 55), easing = At(cd, 21), bare = At(cd with { Analysis = null }, 15);
        bool pass = happy.Valence > sad.Valence + 0.2f && happy.Valence > 0f && sad.Valence < happy.Valence
            && easing.Valence < happy.Valence && easing.Valence > sad.Valence - 0.01f   // 1 s into the minor verse: on its way
            && loud.Energy > happy.Energy && loud.Energy > 0.6f
            && bare == SongMood.Neutral
            && SectionFeel(cd, 15) == happy.Feel;
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[beatcheck] mood major verse {happy.Valence:F2}/{happy.Energy:F2} {happy.Feel}, minor verse {sad.Valence:F2}/{sad.Energy:F2} {sad.Feel}, chorus {loud.Valence:F2}/{loud.Energy:F2} {loud.Feel}, "
            + $"1 s into the minor {easing.Valence:F2}, no analysis {bare.Feel} {(pass ? "ok" : "FAIL")}"));
        return pass;
    }
}
