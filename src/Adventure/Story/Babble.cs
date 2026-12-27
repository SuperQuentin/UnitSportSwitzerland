using System;
using System.Collections.Generic;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-dialogue.md).

/// <summary>
/// One babble voice (#2564): how high (<see cref="PitchHz"/>), how big the throat (<see cref="Tract"/> scales the vowels'
/// formants: under 1 a big man, over 1 a small woman), how fast it talks (<see cref="LettersPerSecond"/>, the text's reveal
/// too), and its colour: breath, roughness (an uneven pulse), a tremor, how much its melody moves (<see cref="Lilt"/>).
/// </summary>
public sealed record BabbleVoice(string Id, float PitchHz, float Tract, float LettersPerSecond)
{
    public float Breath { get; init; } = 0.08f;
    public float Rough { get; init; }
    public float Tremor { get; init; }
    public float Lilt { get; init; } = 0.10f;
    public float SyllableSeconds { get; init; } = 0.115f;
    /// <summary>The voice in words (the sound player's and the notes' line).</summary>
    public string Sounds { get; init; } = "";
}

/// <summary>The cast's voices by <see cref="CastMember.VoiceId"/>: a row per person of <see cref="StoryCast"/>, and the newcomer's own.</summary>
public static class StoryVoices
{
    public static readonly BabbleVoice[] All =
    {
        new("anna", 238, 1.08f, 25) { Breath = 0.30f, Rough = 0.10f, Tremor = 0.05f, Lilt = 0.09f, SyllableSeconds = 0.145f, Sounds = "old, breathy, a slight tremor, takes her time" },
        new("edith", 252, 1.05f, 37) { Breath = 0.06f, Lilt = 0.17f, SyllableSeconds = 0.115f, Sounds = "warm and lively, sings a little" },
        new("sepp", 128, 0.92f, 28) { Breath = 0.08f, Rough = 0.22f, Lilt = 0.07f, SyllableSeconds = 0.135f, Sounds = "deep, rough, unhurried" },
        new("corinne", 218, 1.10f, 35) { Breath = 0.04f, Lilt = 0.05f, SyllableSeconds = 0.095f, Sounds = "clear, even, clipped" },
        new("mirjam", 276, 1.14f, 42) { Breath = 0.10f, Lilt = 0.13f, SyllableSeconds = 0.095f, Sounds = "bright and quick" },
        new("gisler", 142, 0.98f, 24) { Breath = 0.18f, Rough = 0.32f, Tremor = 0.03f, Lilt = 0.05f, SyllableSeconds = 0.140f, Sounds = "dry, gravelly, every word an order" },
        new("remo", 166, 0.99f, 41) { Breath = 0.05f, Lilt = 0.15f, SyllableSeconds = 0.100f, Sounds = "smooth, fast, selling something" },
        new("lina", 298, 1.18f, 38) { Breath = 0.07f, Lilt = 0.11f, SyllableSeconds = 0.105f, Sounds = "light, young, calm" },
        new("filmlab", 154, 0.95f, 31) { Breath = 0.28f, Rough = 0.05f, Lilt = 0.12f, SyllableSeconds = 0.125f, Sounds = "soft, whispery, amused" },
        new(StoryScene.You, 198, 1.03f, 36) { Breath = 0.10f, Lilt = 0.10f, Sounds = "the newcomer: neither high nor low" },
    };

    private static readonly Dictionary<string, BabbleVoice> ById = Index();

    private static Dictionary<string, BabbleVoice> Index()
    {
        var d = new Dictionary<string, BabbleVoice>(StringComparer.Ordinal);
        foreach (var v in All) d[v.Id] = v;
        return d;
    }

    /// <summary>A voice by its id, or null.</summary>
    public static BabbleVoice? Get(string id) => ById.GetValueOrDefault(id);

    /// <summary>The voice of a speaker (a cast id or <see cref="StoryScene.You"/>), or null: a narrator's caption and a prop are silent.</summary>
    public static BabbleVoice? Of(string speaker) =>
        speaker == StoryScene.You ? Get(speaker) : StoryCast.Get(speaker) is { IsProp: false } c ? Get(c.VoiceId) : null;
}

/// <summary>The vowel a syllable is sung on; the bank holds each once per <see cref="BabbleOnset"/>.</summary>
public enum BabbleVowel { A, E, I, O, U }

/// <summary>How a syllable starts: open (a vowel, l, r, m, n), a hiss (s, f, sch), a stop (p, t, k, b, d, g).</summary>
public enum BabbleOnset { Open, Hiss, Stop }

/// <summary>One syllable of a line: at which letter it sounds, on what, how much higher or lower than the voice, how loud.</summary>
public readonly record struct BabbleSyllable(int Letter, BabbleVowel Vowel, BabbleOnset Onset, float Pitch, float Gain);

/// <summary>
/// A line planned once when it starts (#2564): when each letter shows (commas and full stops hold the voice) and the syllables
/// those letters set off. The same text and voice give the same plan on every peer. Playing it only walks the two arrays.
/// </summary>
public sealed class BabbleLine
{
    /// <summary>The shortest time between two syllables, seconds: closer ones are a stutter.</summary>
    public const float MinGap = 0.085f;
    private const float CommaPause = 0.16f, StopPause = 0.32f, TrailPause = 0.45f;

    private BabbleLine(float[] at, BabbleSyllable[] syllables, float seconds)
    {
        LetterAt = at;
        Syllables = syllables;
        Seconds = seconds;
    }

    /// <summary>When each letter of the text shows, seconds from the line's start (never falling).</summary>
    public float[] LetterAt { get; }
    public BabbleSyllable[] Syllables { get; }
    /// <summary>When the whole line stands.</summary>
    public float Seconds { get; }

    /// <summary>Plans <paramref name="text"/>; a null voice (a narrator) types at a reading pace without a sound.</summary>
    public static BabbleLine Plan(string text, BabbleVoice? voice)
    {
        float step = 1f / (voice?.LettersPerSecond ?? 40f);
        var at = new float[text.Length];
        var syllables = new List<BabbleSyllable>();
        float t = 0, last = -1;
        bool inVowels = false;
        var onset = BabbleOnset.Open;
        int sentence = 0, sentenceEnd = SentenceEnd(text, 0);
        uint hash = Seed(text);
        for (int i = 0; i < text.Length; i++)
        {
            char c = char.ToLowerInvariant(text[i]);
            at[i] = t;
            var vowel = VowelOf(c);
            if (voice != null && (vowel != null && !inVowels || char.IsAsciiDigit(c)) && (last < 0 || t - last >= MinGap))
            {
                hash = Mix(hash + (uint)i);
                float into = sentenceEnd > sentence ? (i - sentence) / (float)(sentenceEnd - sentence) : 0f;
                float wander = ((hash & 1023) / 1023f - 0.5f) * 2f * voice.Lilt;
                syllables.Add(new BabbleSyllable(i, vowel ?? (BabbleVowel)(hash % 5), onset, Melody(EndOf(text, sentenceEnd), into) + wander,
                    0.85f + (hash >> 12 & 255) / 255f * 0.15f));
                last = t;
            }
            inVowels = vowel != null;
            onset = vowel != null ? BabbleOnset.Open : OnsetOf(c);
            t += step;
            // a pause belongs inside a line, not at its end, and once per run of marks ("?!", "...")
            if (i + 1 < text.Length && Pause(c) is > 0 and var hold && Pause(text[i + 1]) <= 0) t += hold;
            if (i >= sentenceEnd)
            {
                sentence = i + 1;
                sentenceEnd = SentenceEnd(text, sentence);
            }
        }
        return new BabbleLine(at, syllables.ToArray(), t);
    }

    /// <summary>The pitch along a sentence: a statement falls, a question rises at its end, a call starts high.</summary>
    private static float Melody(char end, float into) => end switch
    {
        '?' => 0.98f + (into > 0.7f ? (into - 0.7f) / 0.3f * 0.28f : 0f),
        '!' => 1.12f - 0.14f * into,
        _ => 1.05f - 0.13f * into,
    };

    private static char EndOf(string text, int at) => at < text.Length ? text[at] : '.';

    private static int SentenceEnd(string text, int from)
    {
        for (int i = from; i < text.Length; i++)
            if (text[i] is '.' or '!' or '?' or '…') return i;
        return text.Length - 1;
    }

    private static float Pause(char c) => c switch
    {
        '.' or '!' or '?' => StopPause,
        '…' => TrailPause,
        ',' or ';' or ':' or '—' or '–' => CommaPause,
        _ => 0,
    };

    private static BabbleVowel? VowelOf(char c) => c switch
    {
        'a' or 'à' or 'â' or 'á' => BabbleVowel.A,
        'e' or 'ä' or 'é' or 'è' or 'ê' => BabbleVowel.E,
        'i' or 'y' or 'ï' or 'í' => BabbleVowel.I,
        'o' or 'ö' or 'ô' or 'ó' => BabbleVowel.O,
        'u' or 'ü' or 'û' or 'ù' => BabbleVowel.U,
        _ => null,
    };

    private static BabbleOnset OnsetOf(char c) => c switch
    {
        's' or 'f' or 'z' or 'h' or 'c' or 'x' or 'v' or 'ß' => BabbleOnset.Hiss,
        'p' or 't' or 'k' or 'b' or 'd' or 'g' or 'q' => BabbleOnset.Stop,
        _ => BabbleOnset.Open,
    };

    private static uint Seed(string text)
    {
        uint h = 2166136261;
        foreach (char c in text) h = (h ^ c) * 16777619;
        return h;
    }

    private static uint Mix(uint h)
    {
        h ^= h >> 15; h *= 0x2c1b3c6d;
        h ^= h >> 12; h *= 0x297a2d39;
        return h ^ h >> 15;
    }
}

/// <summary>
/// The syllables' samples (#2564): a buzzing pulse through three resonances at a vowel's formants, with the voice's breath,
/// roughness and tremor, and a hiss or a click in front. Made once per voice, vowel and onset; a line plays them at its own pitch.
/// </summary>
public static class BabbleSynth
{
    // a man's formants (Peterson and Barney), scaled by the voice's tract: A E I O U
    private static readonly (float F1, float F2, float F3)[] Formants =
        { (730, 1090, 2440), (530, 1840, 2480), (300, 2200, 2950), (520, 900, 2400), (330, 820, 2250) };

    public const int Vowels = 5, Onsets = 3;

    /// <summary>One syllable, mono at <paramref name="rate"/>: the same samples for the same arguments.</summary>
    public static float[] Syllable(BabbleVoice voice, BabbleVowel vowel, BabbleOnset onset, int rate)
    {
        float lead = onset switch { BabbleOnset.Hiss => 0.032f, BabbleOnset.Stop => 0.010f, _ => 0f };
        int from = (int)(lead * rate), n = from + (int)(voice.SyllableSeconds * rate);
        var rng = new Random(HashCode(voice.Id) * 31 + (int)vowel * Onsets + (int)onset);
        var s = new float[n];
        var (f1, f2, f3) = Formants[(int)vowel];
        var a = new Resonator(f1 * voice.Tract, 90, rate);
        var b = new Resonator(f2 * voice.Tract, 120, rate);
        var c = new Resonator(f3 * voice.Tract, 180, rate);
        double phase = 0;
        float period = 1f, soft = 0f;
        for (int i = from; i < n; i++)
        {
            float t = (i - from) / (float)rate, u = t / voice.SyllableSeconds;
            // a small fall over the syllable, and the tremor
            float f = voice.PitchHz * (1.03f - 0.07f * u) * (1f + voice.Tremor * MathF.Sin(MathF.Tau * 6.5f * t + 0.8f));
            phase += f * period / rate;
            if (phase >= 1)
            {
                phase -= 1;
                period = 1f + voice.Rough * 0.35f * ((float)rng.NextDouble() - 0.5f);
            }
            // the pulse: opens slowly, shuts fast; softened, or it buzzes like a wasp
            float p = (float)phase, pulse = p < 0.6f ? 0.5f - 0.5f * MathF.Cos(MathF.PI * p / 0.6f) : MathF.Max(0f, 1f - (p - 0.6f) / 0.16f);
            float noise = (float)rng.NextDouble() * 2f - 1f;
            float source = (pulse - 0.4f) * (1f - voice.Breath * 0.5f) + noise * voice.Breath * 0.45f;
            soft += 0.55f * (source - soft);
            float v = a.Step(soft) + 0.55f * b.Step(soft) + 0.22f * c.Step(soft);
            float attack = MathF.Min(1f, t / 0.012f), release = MathF.Min(1f, (1f - u) / 0.35f);
            s[i] = v * attack * release * release;
        }
        Level(s, 0.17f);
        if (lead > 0)
        {
            float prev = 0;
            for (int i = 0; i < from + rate / 100 && i < n; i++)
            {
                float x = (float)rng.NextDouble() * 2f - 1f, high = x - prev;
                prev = x;
                float q = i / (float)(from + rate / 100);
                s[i] += onset == BabbleOnset.Hiss ? high * 0.07f * MathF.Sin(MathF.PI * q) : high * 0.20f * MathF.Exp(-q * 5f);
            }
        }
        return s;
    }

    /// <summary>A few words said in a voice, mixed offline (the sound player's row and the listening file).</summary>
    public static float[] Say(BabbleVoice voice, string text, int rate)
    {
        var line = BabbleLine.Plan(text, voice);
        var mix = new float[(int)((line.Seconds + 0.4f) * rate)];
        var bank = new float[Vowels * Onsets][];
        foreach (var y in line.Syllables)
        {
            var one = bank[(int)y.Vowel * Onsets + (int)y.Onset] ??= Syllable(voice, y.Vowel, y.Onset, rate);
            int at = (int)(line.LetterAt[y.Letter] * rate);
            // resampled at its pitch, as the player's PitchScale does
            for (int i = 0; at + i < mix.Length; i++)
            {
                float x = i * y.Pitch;
                int k = (int)x;
                if (k + 1 >= one.Length) break;
                mix[at + i] += (one[k] + (one[k + 1] - one[k]) * (x - k)) * y.Gain;
            }
        }
        for (int i = 0; i < mix.Length; i++) mix[i] = Math.Clamp(mix[i], -0.98f, 0.98f);
        return mix;
    }

    /// <summary>Every syllable at the same loudness (its RMS), no peak over 0.9: an "i" must not vanish beside an "a".</summary>
    private static void Level(float[] s, float rms)
    {
        double sum = 0;
        float peak = 1e-6f;
        int n = 0;
        foreach (float v in s)
        {
            if (v == 0) continue;
            sum += v * (double)v;
            peak = MathF.Max(peak, MathF.Abs(v));
            n++;
        }
        float gain = MathF.Min(rms / MathF.Max(1e-6f, (float)Math.Sqrt(sum / Math.Max(1, n))), 0.9f / peak);
        for (int i = 0; i < s.Length; i++) s[i] *= gain;
    }

    /// <summary>A string's hash that is the same in every process (string.GetHashCode is not).</summary>
    private static int HashCode(string id)
    {
        int h = 17;
        foreach (char c in id) h = unchecked(h * 31 + c);
        return h & 0xFFFF;
    }

    /// <summary>A two-pole resonance at a frequency, its peak about 1.</summary>
    private struct Resonator
    {
        private readonly float _b1, _b2, _gain;
        private float _y1, _y2;

        public Resonator(float hz, float width, int rate)
        {
            float r = MathF.Exp(-MathF.PI * width / rate);
            _b1 = 2f * r * MathF.Cos(MathF.Tau * hz / rate);
            _b2 = -r * r;
            _gain = 1f - r;
            _y1 = _y2 = 0;
        }

        public float Step(float x)
        {
            float y = _gain * x + _b1 * _y1 + _b2 * _y2;
            _y2 = _y1;
            _y1 = y;
            return y;
        }
    }
}
