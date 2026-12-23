using Godot;
using UnitSport.Adventure.Story;
using UnitSport.Audio;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>
/// An airport's loudspeakers (#2608): the chime, then the words as babble in the announcer's voice, all through a small horn
/// in a big hall. One announcement is one sound, made on a worker before it is due.
/// </summary>
public static class AirportSounds
{
    /// <summary>The chime: four soft falling notes.</summary>
    private static void Chime(float[] s)
    {
        ReadOnlySpan<float> notes = [880f, 698.5f, 587.3f, 440f];
        for (int k = 0; k < notes.Length; k++)
        {
            int from = (int)(k * 0.3f * Dsp.Rate), to = Math.Min(s.Length, (int)(Announcer.Chime * Dsp.Rate) + Dsp.Rate / 2);
            for (int i = from; i < to; i++)
            {
                float t = (i - from) / (float)Dsp.Rate;
                s[i] += (MathF.Sin(MathF.Tau * notes[k] * t) + 0.22f * MathF.Sin(MathF.Tau * notes[k] * 2.01f * t)) * 0.26f * MathF.Min(1, t / 0.006f) * MathF.Exp(-t * 3.4f);
            }
        }
    }

    /// <summary>The whole announcement, to the second as <see cref="Announcer.At"/> has it.</summary>
    public static float[] Render(string[] lines)
    {
        double takes = Announcer.Chime + lines.Sum(Announcer.Spoken) + Announcer.Breath * (lines.Length - 1);
        var s = new float[(int)((takes + 0.6) * Dsp.Rate)];
        Chime(s);
        double at = Announcer.Chime;
        foreach (string line in lines)
        {
            var words = BabbleSynth.Say(Announcer.Voice, line, Dsp.Rate);
            int from = (int)(at * Dsp.Rate);
            for (int i = 0; i < words.Length && from + i < s.Length; i++) s[from + i] += words[i] * 0.9f;
            at += Announcer.Spoken(line) + Announcer.Breath;
        }
        // the horn: nothing low, little high; then the hall's far wall
        float low = 0, soft = 0, a = 1 - MathF.Exp(-MathF.Tau * 260 / Dsp.Rate), b = 1 - MathF.Exp(-MathF.Tau * 3600 / Dsp.Rate);
        for (int i = 0; i < s.Length; i++)
        {
            low += a * (s[i] - low);
            soft += b * (s[i] - low - soft);
            s[i] = MathF.Tanh(soft * 1.5f);
        }
        int one = (int)(0.071f * Dsp.Rate), two = (int)(0.163f * Dsp.Rate);
        for (int i = s.Length - 1; i >= 0; i--) s[i] += (i >= one ? s[i - one] * 0.22f : 0) + (i >= two ? s[i - two] * 0.12f : 0);
        return Dsp.Normalise(s, 0.85f);
    }

    [SoundShowcase("Airport")]
    private static IEnumerable<(string, string, Func<float[]>)> Showcase()
    {
        yield return ("Airport", "Chime", () => Render([]));
        foreach (var (name, l) in new[] { ("Geneva, French then English", StreetLanguage.French), ("Zurich, German then English", StreetLanguage.German), ("Ontario, English", StreetLanguage.English) })
            foreach (var call in new[] { InfoCall.Boarding, InfoCall.FinalCall, InfoCall.Belt })
                yield return ("Airport", $"{call}: {name}", () => Render([.. InfoWords.Languages(l).Select(k => InfoWords.Call(call, k, "Swiss", "LX 1013", "London", "5", "14:35"))]));
    }
}
