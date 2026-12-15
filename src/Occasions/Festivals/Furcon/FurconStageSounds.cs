using Godot;
using UnitSport.Audio;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The puppets' voices (#2342, phase 4): synthesised babble, no words, one syllable a word. Murmel the marmot squeaks high with a quick wobble,
/// Zottel the goat bleats low with a slow, wide vibrato; each syllable is a vowel (a few harmonics shaped by two formants) with a short attack, so a
/// line sounds like talk. A line's clip is made once per cue and played from the puppet's node when the cue's time comes (<see cref="FurconStage"/>);
/// the sound player lists every line (<see cref="ShowcaseVoices"/>).
/// </summary>
public static class FurconStageSounds
{
    private static readonly Dictionary<int, AudioStreamWav> Cache = [];

    private static readonly (float F1, float F2)[] Vowels = [(730, 1090), (270, 2290), (570, 840), (300, 870), (530, 1840)];

    /// <summary>The clip of cue <paramref name="cue"/> of the script (its line's words, over its hold), cached.</summary>
    public static AudioStreamWav? Voice(int cue)
    {
        if (cue < 0 || cue >= PuppetTimeline.Cues.Length || PuppetTimeline.Cues[cue].Line.Length == 0) return null;
        if (Cache.TryGetValue(cue, out var have)) return have;
        return Cache[cue] = Dsp.Encode(Samples(PuppetTimeline.Cues[cue]));
    }

    /// <summary>The samples of a line, deterministic from the cue.</summary>
    public static float[] Samples(PuppetCue c)
    {
        int words = Math.Max(1, c.Line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        float span = Math.Min(c.Hold > 0 ? c.Hold * 0.9f : 2f, words * 0.34f);
        float each = span / words;
        int n = (int)((span + 0.15f) * Dsp.Rate);
        var s = new float[n];
        int seed = (int)(c.T * 10);
        foreach (char ch in c.Line) seed = seed * 31 + ch;   // string.GetHashCode differs per process
        var rng = new Random(seed);
        bool marmot = c.Who == Puppet.Murmel;
        float basePitch = marmot ? 520f : 210f;
        bool question = c.Line.EndsWith('?'), shout = c.Line.EndsWith('!');
        for (int w = 0; w < words; w++)
        {
            float start = w * each;
            float len = each * 0.78f;
            var (f1, f2) = Vowels[rng.Next(Vowels.Length)];
            float pitch = basePitch * (0.85f + 0.4f * (float)rng.NextDouble());
            // a question ends up, a shout starts high
            if (question && w >= words - 2) pitch *= 1.25f;
            if (shout) pitch *= 1.1f;
            int from = (int)(start * Dsp.Rate), to = Math.Min(n, from + (int)(len * Dsp.Rate));
            float phase = 0;
            for (int i = from; i < to; i++)
            {
                float t = (i - from) / (float)Dsp.Rate;
                float env = Mathf.Min(1f, t * 60f) * Mathf.Min(1f, (len - t) * 40f);
                float vib = marmot ? 1f + 0.05f * Mathf.Sin(Mathf.Tau * 11f * t) : 1f + 0.09f * Mathf.Sin(Mathf.Tau * 6f * t);
                float f = pitch * vib * (1f - 0.12f * t / len);
                phase += Mathf.Tau * f / Dsp.Rate;
                float v = 0;
                for (int h = 1; h <= 9; h++)
                {
                    float hz = f * h;
                    float gain = 1f / h * (Res(hz, f1, 140) + 0.7f * Res(hz, f2, 220));
                    v += gain * Mathf.Sin(phase * h);
                }
                s[i] += v * env * 0.25f;
            }
        }
        return Dsp.Normalise(s, 0.8f);
    }

    private static float Res(float hz, float centre, float width)
    {
        float d = (hz - centre) / width;
        return 1f / (1f + d * d);
    }

    /// <summary>Every line of the show, in the sound player.</summary>
    [SoundShowcase("Puppet show")]
    private static IEnumerable<(string, string, Func<float[]>)> ShowcaseVoices() =>
        PuppetTimeline.Cues.Select((c, i) => (c, i)).Where(x => x.c.Line.Length > 0)
            .Select(x => ("Puppet show", $"{x.c.Who}: {Short(x.c.Line)}", (Func<float[]>)(() => Samples(x.c))));

    private static string Short(string line) => line.Length <= 34 ? line : line[..32] + "...";
}
