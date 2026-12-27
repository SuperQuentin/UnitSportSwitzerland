using UnitSport.Adventure.Story;

namespace UnitSport.Airports.Info;

// Plain C#, no Godot: linked into the unit tests (docs/notes/world/airport-voice.md).

/// <summary>
/// An announcement as one sound (#2608, #3026): the chime, then every line's clips stitched, or its babble, all through a small
/// horn in a big hall. The same samples for the same arguments, on any thread.
/// </summary>
public static class SpeakerMix
{
    public const int Rate = SpokenBank.Rate;
    /// <summary>The hall's far walls: seconds after the sound, and how loud.</summary>
    public const float EchoOne = 0.071f, EchoTwo = 0.163f, LoudOne = 0.22f, LoudTwo = 0.12f;
    /// <summary>What rings on after the last word, seconds.</summary>
    public const double Tail = 0.6;
    private const float ClipLoud = 0.8f;

    /// <summary>The chime: four soft falling notes.</summary>
    private static void Chime(float[] s)
    {
        ReadOnlySpan<float> notes = [880f, 698.5f, 587.3f, 440f];
        for (int k = 0; k < notes.Length; k++)
        {
            int from = (int)(k * 0.3f * Rate), to = Math.Min(s.Length, (int)(Announcer.Chime * Rate) + Rate / 2);
            for (int i = from; i < to; i++)
            {
                float t = (i - from) / (float)Rate;
                s[i] += (MathF.Sin(MathF.Tau * notes[k] * t) + 0.22f * MathF.Sin(MathF.Tau * notes[k] * 2.01f * t)) * 0.26f * MathF.Min(1, t / 0.006f) * MathF.Exp(-t * 3.4f);
            }
        }
    }

    /// <summary>The whole announcement, to the second as <see cref="Announcer.At"/> has it.</summary>
    /// <param name="read">A clip's samples, null for a missing one; null for no voice. One missing clip leaves all of it babble: half a voice is worse than none.</param>
    /// <param name="spoken">Whether it is the voice.</param>
    public static float[] Render(AnnouncedLine[] lines, Func<SpokenClip, float[]?>? read, out bool spoken)
    {
        var clips = Clips(lines, read);
        spoken = clips != null;
        var s = new float[(int)((Announcer.Length(lines) + Tail) * Rate)];
        Chime(s);
        double at = Announcer.Chime;
        for (int k = 0; k < lines.Length; k++)
        {
            if (clips != null)
                for (int c = 0; c < clips[k].Length; c++) Lay(s, clips[k][c], (int)Math.Round((at + lines[k].Spoken!.Clips[c].At) * Rate));
            else
            {
                var words = BabbleSynth.Say(Announcer.Voice, lines[k].Text, Rate);
                int from = (int)(at * Rate);
                for (int i = 0; i < words.Length && from + i < s.Length; i++) s[from + i] += words[i] * 0.9f;
            }
            at += lines[k].Seconds + Announcer.Breath;
        }
        Hall(s);
        return s;
    }

    private static float[][][]? Clips(AnnouncedLine[] lines, Func<SpokenClip, float[]?>? read)
    {
        if (read == null || lines.Length == 0) return null;
        // (a digit said twice is read once)
        var had = new Dictionary<string, float[]>(StringComparer.Ordinal);
        var all = new float[lines.Length][][];
        for (int k = 0; k < lines.Length; k++)
        {
            if (lines[k].Spoken is not { } line) return null;
            all[k] = new float[line.Clips.Length][];
            for (int c = 0; c < line.Clips.Length; c++)
            {
                string file = line.Clips[c].Clip.File;
                if (!had.TryGetValue(file, out var s))
                {
                    if (read(line.Clips[c].Clip) is not { } made) return null;
                    had[file] = s = made;
                }
                all[k][c] = s;
            }
        }
        return all;
    }

    /// <summary>Lays a clip in, its ends softened by three thousandths of a second: a cut in the middle of a wave clicks.</summary>
    private static void Lay(float[] s, float[] clip, int from)
    {
        int soft = Math.Max(1, Math.Min(Rate * 3 / 1000, clip.Length / 2));
        for (int i = 0; i < clip.Length && from + i < s.Length; i++) s[from + i] += clip[i] * ClipLoud * Math.Min(1, Math.Min(i, clip.Length - 1 - i) / (float)soft);
    }

    /// <summary>The horn: nothing low, little high; then the hall's far wall.</summary>
    public static void Hall(float[] s)
    {
        float low = 0, soft = 0, a = 1 - MathF.Exp(-MathF.Tau * 260 / Rate), b = 1 - MathF.Exp(-MathF.Tau * 3600 / Rate);
        for (int i = 0; i < s.Length; i++)
        {
            low += a * (s[i] - low);
            soft += b * (s[i] - low - soft);
            s[i] = MathF.Tanh(soft * 1.5f);
        }
        int one = (int)(EchoOne * Rate), two = (int)(EchoTwo * Rate);
        for (int i = s.Length - 1; i >= 0; i--) s[i] += (i >= one ? s[i - one] * LoudOne : 0) + (i >= two ? s[i - two] * LoudTwo : 0);
        float max = 1e-6f;
        foreach (float v in s) max = Math.Max(max, Math.Abs(v));
        for (int i = 0; i < s.Length; i++) s[i] *= 0.85f / max;
    }
}
