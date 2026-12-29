using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Audio;

namespace UnitSport.Airports.Ramp;

/// <summary>The fire engines' siren (#3006): two tones in turn, as in most of the world, or, in North America, a wail that rises and falls. Loops, each made once.</summary>
public static class ServiceSounds
{
    private const float TwoTone = 2.6f, Wail = 4.4f;
    private static readonly AudioStreamWav?[] Made = new AudioStreamWav?[2];

    /// <summary>By the airport's code: K and C are the United States and Canada.</summary>
    public static bool Wails(string icao) => icao.Length == 4 && icao[0] is 'K' or 'C';

    private static readonly byte[]?[] Rendered = new byte[]?[2];

    /// <summary>The samples, some tens of milliseconds: on a worker, before one is heard.</summary>
    public static void Warm(bool wail) => Rendered[wail ? 1 : 0] ??= Dsp.Pcm16(Render(wail));

    public static AudioStreamWav Siren(bool wail)
    {
        int i = wail ? 1 : 0;
        if (Made[i] is { } had) return had;
        Warm(wail);
        return Made[i] = Dsp.LoopWav(Rendered[i]!, stereo: false, Dsp.Rate);
    }

    private static float[] Render(bool wail)
    {
        float seconds = wail ? Wail : TwoTone;
        var x = new float[(int)(seconds * Dsp.Rate)];
        // a whole number of turns in the loop, so that its end meets its beginning
        double turns = 0;
        double Pitch(double at) => wail ? 560 + 780 * (0.5 - 0.5 * Math.Cos(Math.Tau * Math.Pow(at, 0.75))) : at < 0.5 ? 440 : 585;
        for (int i = 0; i < x.Length; i++) turns += Pitch(i / (double)x.Length) / Dsp.Rate;
        double scale = Math.Round(turns) / turns, p = 0;
        for (int i = 0; i < x.Length; i++)
        {
            // a horn: many overtones, pressed flat
            float v = 0;
            for (int k = 1; k <= 7; k++) v += MathF.Sin((float)(p % 1 * Math.Tau * k)) / (k * (k % 2 == 0 ? 1.7f : 1f));
            x[i] = MathF.Tanh(v * 1.6f);
            p += Pitch(i / (double)x.Length) * scale / Dsp.Rate;
        }
        // from one tone to the other without a click
        if (!wail)
            foreach (int cut in new[] { 0, x.Length / 2 })
                for (int i = 0; i < 180; i++) { float k = i / 180f; x[cut + i] *= k; x[(cut - 1 - i + x.Length) % x.Length] *= k; }
        return Dsp.Normalise(x, 0.8f);
    }

    private static AudioStreamWav? _water;
    /// <summary>A fire engine's water out of its monitor (#3163): a roar with a hiss over it. A loop.</summary>
    public static AudioStreamWav Water => _water ??= Dsp.LoopWav(Dsp.Pcm16(RenderWater()), stereo: false, Dsp.Rate);

    private static float[] RenderWater()
    {
        const int fade = 4000;
        int n = Dsp.Rate * 2;
        var rng = new Random(3163);
        var (roar, hiss) = (Dsp.BandPass(Dsp.Noise(rng, n + fade), Dsp.Coef(120), Dsp.Coef(900)), Dsp.BandPass(Dsp.Noise(rng, n + fade), Dsp.Coef(1800), Dsp.Coef(7000)));
        var x = new float[n];
        for (int i = 0; i < n; i++)
        {
            float At(int j) => roar[j] * 1.5f + hiss[j] * 0.5f;
            // its end runs into its beginning
            float k = i < fade ? i / (float)fade : 1;
            x[i] = At(i) * MathF.Sqrt(k) + (i < fade ? At(n + i) * MathF.Sqrt(1 - k) : 0);
        }
        return Dsp.Normalise(x, 0.7f);
    }

    private static AudioStreamWav? _bang;
    /// <summary>A cracker that scares birds (#3006): it whistles up and bursts.</summary>
    public static AudioStreamWav Bang => _bang ??= Dsp.Encode(RenderBang());

    private static float[] RenderBang() => Dsp.RenderOneShot(2.6f, 3006, (rng, n) =>
    {
        var (burst, tail) = (Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(180), Dsp.Coef(5200)), Dsp.LowPass(Dsp.Noise(rng, n), Dsp.Coef(420)));
        var x = new float[n];
        double p = 0;
        const float up = 0.85f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            p += (1500 + 1500 * Math.Min(1, t / up)) / Dsp.Rate;
            if (t < up) x[i] = 0.16f * MathF.Sin((float)(p % 1 * Math.Tau)) * MathF.Min(1, t * 20) * MathF.Min(1, (up - t) * 30);
            else x[i] = burst[i] * 1.6f * MathF.Exp(-(t - up) * 26) + tail[i] * 3.2f * MathF.Exp(-(t - up) * 4.2f);
        }
        return x;
    });

    [SoundShowcase("Airport")]
    private static IEnumerable<(string, string, Func<float[]>)> Showcase()
    {
        yield return ("Airport vehicles", "Fire engine: two tones", () => Render(false));
        yield return ("Airport vehicles", "Fire engine: wail", () => Render(true));
        yield return ("Airport vehicles", "Bird control: cracker", RenderBang);
        yield return ("Airport vehicles", "Fire engine: water", RenderWater);
    }
}
