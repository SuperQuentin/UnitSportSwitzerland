using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnitSport.Audio.Arrival;

// Plain C#, no Godot: linked into the unit tests; rendered on a worker thread.

/// <summary>One bar: its chord and the melody over it, "F#5:2 A4:1 r:1" (note:beats, r a rest).</summary>
public readonly record struct ArrivalBar(string Chord, string Melody = "", bool Second = false);

/// <summary>An original piece of the arrival music.</summary>
/// <param name="Key">The pitch classes it is written in (0 = C).</param>
public sealed record ArrivalPiece(string Id, string Title, int Bpm, int BeatsPerBar, int[] Key, ArrivalBar[] Bars);

/// <summary>
/// The arrival music (#3295): three pieces written for the game, and the small synthesiser that
/// plays them (string pad, bass, harp, flute, a soft horn under the second section, reverb),
/// 22 050 Hz stereo.
/// </summary>
public static class ArrivalPieces
{
    public const int Rate = 22050;
    private const double TailS = 5;

    private static readonly int[] GMajor = { 7, 9, 11, 0, 2, 4, 6 }, DMajor = { 2, 4, 6, 7, 9, 11, 1 }, CMajor = { 0, 2, 4, 5, 7, 9, 11 };

    /// <summary>D major, 4/4: the warm one of the day.</summary>
    public static readonly ArrivalPiece Col = new("col", "The Col", 72, 4, DMajor, new ArrivalBar[]
    {
        new("D"), new("Gmaj7"), new("D"), new("Asus4"),
        new("D", "F#4:2 A4:1 D5:1"), new("Bm", "D5:3 B4:1"), new("G", "B4:2 D5:1 E5:1"), new("A", "E5:3 r:1"),
        new("D", "F#5:2 E5:1 D5:1"), new("F#m", "C#5:3 A4:1"), new("G", "B4:1.5 C#5:0.5 D5:1 G4:1"), new("A", "A4:4"),
        new("Bm", "B4:1 D5:1 F#5:2", true), new("G", "G5:2 F#5:1 D5:1", true), new("D", "A5:3 F#5:1", true), new("A", "E5:4", true),
        new("Bm", "D5:2 F#5:1 B4:1", true), new("G", "D5:2 B4:1 G4:1", true), new("Em", "E4:1 G4:1 B4:1 E5:1", true), new("A", "C#5:2 E5:2", true),
        new("G", "D5:2 B4:2"), new("A", "C#5:2 E5:2"), new("D", "D5:4"), new("D"),
    });

    /// <summary>F lydian, slow and open: high up.</summary>
    public static readonly ArrivalPiece Firn = new("firn", "Firn", 60, 4, CMajor, new ArrivalBar[]
    {
        new("Fmaj7"), new("G"), new("Fmaj7"), new("G"),
        new("Fmaj7", "A5:3 G5:1"), new("G", "G5:2 D5:2"), new("Em7", "B4:2 E5:2"), new("Am", "C5:3 E5:1"),
        new("Fmaj7", "A4:1 C5:1 E5:2"), new("G", "D5:4"),
        new("Am", "E5:2 A5:2", true), new("Em", "G5:3 E5:1", true), new("Fmaj7", "F5:2 A5:1 C6:1", true),
        new("C", "G5:4", true), new("Dm7", "F5:2 D5:2", true), new("G", "D5:2 B4:2", true),
        new("Fmaj7", "E5:2 C5:2"), new("Fmaj7", "A4:4"),
    });

    /// <summary>G major, 3/4: the evening.</summary>
    public static readonly ArrivalPiece Vesper = new("vesper", "Vesper", 66, 3, GMajor, new ArrivalBar[]
    {
        new("G"), new("Cmaj7"), new("G"), new("D"),
        new("G", "B4:2 D5:1"), new("Em", "G5:2 E5:1"), new("C", "E5:2 C5:1"), new("D", "D5:3"),
        new("G", "D5:2 B4:1"), new("Bm", "F#5:2 D5:1"), new("C", "E5:1 D5:1 C5:1"), new("D", "A4:3"),
        new("Em", "E5:1 F#5:1 G5:1", true), new("C", "G5:2 E5:1", true), new("G", "D5:2 B4:1", true), new("D", "A4:2 D5:1", true),
        new("Am", "C5:2 E5:1", true), new("C", "G5:2 E5:1", true), new("D", "F#5:3", true), new("D", "A5:2 F#5:1", true),
        new("G", "G5:2 D5:1"), new("Em", "B4:3"), new("C", "C5:1 E5:1 G5:1"), new("D", "F#5:2 A4:1"),
        new("C", "E5:2 C5:1"), new("D", "D5:2 A4:1"),
        new("G", "B4:3"), new("G", "G4:3"), new("G"),
    });

    public static readonly ArrivalPiece[] All = { Col, Firn, Vesper };

    /// <summary>Which piece for this hour and height: Firn high up, Vesper in the evening and night, the Col by day.</summary>
    public static ArrivalPiece Choose(double hour, double alt) =>
        alt >= 2300 ? Firn : hour is >= 17 or < 6 ? Vesper : Col;

    // ---- notation --------------------------------------------------------------------------

    private static readonly Dictionary<char, int> Letters = new() { ['C'] = 0, ['D'] = 2, ['E'] = 4, ['F'] = 5, ['G'] = 7, ['A'] = 9, ['B'] = 11 };

    /// <summary>The MIDI number of "F#4".</summary>
    public static int Midi(string note)
    {
        int i = 1, semi = Letters[note[0]];
        if (note[i] is '#') { semi++; i++; }
        else if (note[i] is 'b') { semi--; i++; }
        return 12 * (int.Parse(note[i..], CultureInfo.InvariantCulture) + 1) + semi;
    }

    /// <summary>A bar's melody as (MIDI number or -1 for a rest, beats).</summary>
    public static List<(int Note, double Beats)> Melody(string bar)
    {
        var notes = new List<(int, double)>();
        foreach (string token in bar.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = token.IndexOf(':');
            string name = token[..colon];
            notes.Add((name == "r" ? -1 : Midi(name), double.Parse(token[(colon + 1)..], CultureInfo.InvariantCulture)));
        }
        return notes;
    }

    /// <summary>A chord's notes as MIDI numbers, root in octave 3 ("Gmaj7", "F#m", "Asus4").</summary>
    public static int[] Chord(string name)
    {
        int split = name.Length > 1 && name[1] is '#' or 'b' ? 2 : 1;
        int root = Midi(name[..split] + "3");
        int[] shape = name[split..] switch
        {
            "" => new[] { 0, 4, 7 },
            "m" => new[] { 0, 3, 7 },
            "maj7" => new[] { 0, 4, 7, 11 },
            "m7" => new[] { 0, 3, 7, 10 },
            "7" => new[] { 0, 4, 7, 10 },
            "sus4" => new[] { 0, 5, 7 },
            var other => throw new ArgumentException($"unknown chord '{other}'"),
        };
        var notes = new int[shape.Length];
        for (int i = 0; i < shape.Length; i++) notes[i] = root + shape[i];
        return notes;
    }

    /// <summary>A bar's length, seconds; the last three slow down.</summary>
    private static double BarSeconds(ArrivalPiece p, int bar)
    {
        int left = p.Bars.Length - bar;
        double slow = left <= 3 ? 1 + 0.08 * (4 - left) : 1;
        return p.BeatsPerBar * 60.0 / p.Bpm * slow;
    }

    public static double Seconds(ArrivalPiece p)
    {
        double t = TailS;
        for (int b = 0; b < p.Bars.Length; b++) t += BarSeconds(p, b);
        return t;
    }

    // ---- synthesis -------------------------------------------------------------------------

    private static double Freq(int midi) => 440 * Math.Pow(2, (midi - 69) / 12.0);

    /// <summary>One sine table for every oscillator: a render is some hundred million samples of them.</summary>
    private static readonly float[] Sine = BuildSine();
    private static float[] BuildSine()
    {
        var t = new float[4097];
        for (int i = 0; i < t.Length; i++) t[i] = (float)Math.Sin(2 * Math.PI * i / 4096);
        return t;
    }

    /// <summary>One note: its partials, a linear attack, a decay towards nothing and a release after its end.</summary>
    private static void Note(float[] left, float[] right, double start, double length, double hz, float gain, float pan,
        ReadOnlySpan<float> partials, double attack, double release, double decayPerS = 0, double vibrato = 0, float partialDecay = 0)
    {
        int from = (int)(start * Rate), body = (int)(length * Rate), tail = (int)(release * Rate);
        int att = Math.Max(1, (int)(attack * Rate));
        float gl = gain * MathF.Sqrt((1 - pan) * 0.5f), gr = gain * MathF.Sqrt((1 + pan) * 0.5f);
        for (int k = 0; k < partials.Length; k++)
        {
            double f = hz * (k + 1);
            if (f > Rate * 0.45 || partials[k] <= 0) continue;
            double step = f * 4096 / Rate, phase = (k * 977 + from) % 4096;
            double decay = Math.Exp(-(decayPerS + partialDecay * k) / Rate);
            double env = partials[k];
            int end = Math.Min(body + tail, left.Length - from);
            for (int i = 0; i < end; i++)
            {
                double a = i < att ? (double)i / att : 1;
                if (i >= body) a *= 1 - (double)(i - body) / tail;
                env *= decay;
                double v = vibrato > 0 && i > Rate * 0.35 ? 1 + vibrato * Sine[(int)(i * 5.2 * 4096 / Rate) & 4095] : 1;
                phase += step * v;
                if (phase >= 4096) phase -= 4096;
                int at = (int)phase;
                float s = (float)(a * env) * (Sine[at] + (Sine[at + 1] - Sine[at]) * (float)(phase - at));
                left[from + i] += s * gl;
                right[from + i] += s * gr;
            }
        }
    }

    private static readonly float[] PadTone = { 1f, 0.35f, 0.18f, 0.09f, 0.05f };
    private static readonly float[] BassTone = { 1f, 0.45f, 0.15f };
    private static readonly float[] HarpTone = { 1f, 0.5f, 0.3f, 0.2f, 0.12f, 0.08f, 0.05f };
    private static readonly float[] FluteTone = { 1f, 0.28f, 0.14f, 0.05f, 0.03f };
    private static readonly float[] HornTone = { 1f, 0.55f, 0.3f, 0.12f };

    /// <summary>The piece as left and right samples, within ±0.8.</summary>
    public static (float[] Left, float[] Right) Render(ArrivalPiece p)
    {
        int n = (int)(Seconds(p) * Rate);
        var left = new float[n];
        var right = new float[n];
        double t = 0;
        for (int b = 0; b < p.Bars.Length; b++)
        {
            var bar = p.Bars[b];
            double len = BarSeconds(p, b), beat = len / p.BeatsPerBar;
            bool last = b == p.Bars.Length - 1;
            double hold = last ? len + 1.5 : len;
            var chord = Chord(bar.Chord);

            // strings: two slightly detuned players a note, spread over the stage
            for (int i = 0; i < chord.Length; i++)
            {
                float pan = -0.6f + 1.2f * i / (chord.Length - 1);
                double f = Freq(chord[i] + 12);
                Note(left, right, t, hold, f * 1.0025, 0.035f, pan, PadTone, 1.3, 1.6);
                Note(left, right, t, hold, f * 0.9975, 0.035f, -pan, PadTone, 1.3, 1.6);
            }
            Note(left, right, t, hold, Freq(chord[0] - 12), 0.11f, 0f, BassTone, 0.09, 0.6, decayPerS: 0.25);

            // the harp: the chord rolled in eighths, up and back; a single roll on the last bar
            int strokes = last ? chord.Length + 1 : p.BeatsPerBar * 2;
            for (int i = 0; i < strokes; i++)
            {
                int cycle = 2 * chord.Length - 2, at = i % cycle;
                if (at >= chord.Length) at = cycle - at;
                int octave = 12 + (i == chord.Length && last ? 12 : 0);
                double when = t + (last ? i * 0.22 : i * beat / 2);
                Note(left, right, when, 1.6, Freq(chord[i == chord.Length && last ? 0 : at] + octave), i == 0 ? 0.06f : 0.045f,
                    0.35f, HarpTone, 0.004, 0.5, decayPerS: 2.2, partialDecay: 1.1f);
            }

            double m = t;
            foreach (var (note, beats) in Melody(bar.Melody))
            {
                double length = beats * beat;
                if (note >= 0)
                {
                    Note(left, right, m, length * 0.95, Freq(note), 0.11f, -0.18f, FluteTone, 0.11, 0.3, decayPerS: 0.12, vibrato: 0.004);
                    // the second section: a soft horn a chord tone under the flute
                    if (bar.Second && beats >= 1)
                        Note(left, right, m, length * 0.95, Freq(Under(chord, note)), 0.05f, 0.45f, HornTone, 0.18, 0.4);
                }
                m += length;
            }
            t += len;
        }
        Reverb(left, 0);
        Reverb(right, 23);
        Finish(left, right);
        return (left, right);
    }

    /// <summary>The highest chord tone at least a minor third under <paramref name="note"/>.</summary>
    private static int Under(int[] chord, int note)
    {
        int best = note - 12;
        foreach (int c in chord)
        {
            int below = note - 3 - ((note - 3 - c) % 12 + 12) % 12;
            if (below > best) best = below;
        }
        return best;
    }

    /// <summary>A small hall: four damped combs and two all-passes, mixed under the dry signal.</summary>
    private static void Reverb(float[] x, int spread)
    {
        var wet = new float[x.Length];
        foreach (int delay in stackalloc[] { 778, 871, 965, 1058 })
        {
            var line = new float[delay + spread];
            float store = 0;
            for (int i = 0, at = 0; i < x.Length; i++)
            {
                float y = line[at];
                store = y * 0.65f + store * 0.35f;
                line[at] = x[i] + store * 0.82f;
                wet[i] += y;
                if (++at == line.Length) at = 0;
            }
        }
        foreach (int delay in stackalloc[] { 278, 112 })
        {
            var line = new float[delay + spread];
            for (int i = 0, at = 0; i < x.Length; i++)
            {
                float buffered = line[at], input = wet[i];
                wet[i] = buffered - input;
                line[at] = input + buffered * 0.5f;
                if (++at == line.Length) at = 0;
            }
        }
        for (int i = 0; i < x.Length; i++) x[i] = x[i] * 0.8f + wet[i] * 0.09f;
    }

    /// <summary>Out with the offset, one gain for both sides (peak 0.8), a soft start and an end in silence.</summary>
    private static void Finish(float[] left, float[] right)
    {
        float max = 1e-6f;
        foreach (var x in new[] { left, right })
        {
            // a one-pole high-pass at 30 Hz
            float a = 1f - MathF.Exp(-MathF.Tau * 30f / Rate), low = 0;
            for (int i = 0; i < x.Length; i++)
            {
                low += a * (x[i] - low);
                x[i] -= low;
                max = Math.Max(max, Math.Abs(x[i]));
            }
        }
        int fadeIn = Rate * 2, fadeOut = Rate * 4;
        foreach (var x in new[] { left, right })
        {
            for (int i = 0; i < x.Length; i++) x[i] *= 0.8f / max;
            for (int i = 0; i < fadeIn; i++) x[i] *= (float)i / fadeIn;
            for (int i = 0; i < fadeOut; i++) x[x.Length - 1 - i] *= (float)i / fadeOut;
        }
    }

    /// <summary>Interleaved 16-bit little-endian stereo, as an AudioStreamWav holds it.</summary>
    public static byte[] Pcm(float[] left, float[] right)
    {
        var bytes = new byte[left.Length * 4];
        for (int i = 0; i < left.Length; i++)
        {
            short l = (short)(Math.Clamp(left[i], -1f, 1f) * 32767f), r = (short)(Math.Clamp(right[i], -1f, 1f) * 32767f);
            (bytes[i * 4], bytes[i * 4 + 1], bytes[i * 4 + 2], bytes[i * 4 + 3]) = ((byte)l, (byte)(l >> 8), (byte)r, (byte)(r >> 8));
        }
        return bytes;
    }

    /// <summary>A stereo 16-bit WAV file of <see cref="Pcm"/>'s bytes.</summary>
    public static void WriteWav(string path, byte[] pcm, int rate = Rate)
    {
        using var f = System.IO.File.Create(path);
        using var w = new System.IO.BinaryWriter(f);
        w.Write("RIFF"u8); w.Write(36 + pcm.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2);
        w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(pcm.Length);
        w.Write(pcm);
    }
}
