using System;
using Godot;
using UnitSport.Audio;
using static UnitSport.Audio.Dsp;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint arena's sounds (#2408), synthesised and in the sound player (static banks found by reflection, <c>--sounds</c>): the marker's
/// shot, a splash where it lands, the dive's gulp and the pop-up's bubble, a paint swimmer's loop, the dry click of an empty tank, a hit's
/// tick, and the splat with the marmot's whistle fading out. The empty click is <see cref="SfxSynth.TickBank"/>'s.
/// </summary>
public static class PaintSounds
{
    private static float Env(float t, float attack, float decay) => t < attack ? t / attack : MathF.Exp(-(t - attack) * decay);

    /// <summary>One shot: a wet puff with a quick falling blurp under it.</summary>
    public static SfxBank Shot => _shot ??= SfxBank.Build("paint shot", 4, 0.2f, 21081, (rng, n) =>
    {
        var noise = BandPass(Noise(rng, n), Coef(700f), Coef(4200f));
        float f0 = 520f * (0.9f + (float)rng.NextDouble() * 0.25f);
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (f0 * MathF.Exp(-t * 14f) + 120f) / Rate;
            s[i] = noise[i] * Env(t, 0.004f, 30f) * 0.55f + MathF.Sin((float)ph) * Env(t, 0.003f, 22f) * 0.45f;
        }
        return s;
    });

    /// <summary>A shot landing: a heavier splash, noise and a low thud.</summary>
    public static SfxBank Splash => _splash ??= SfxBank.Build("paint splash", 4, 0.3f, 21082, (rng, n) =>
    {
        var noise = BandPass(Noise(rng, n), Coef(350f), Coef(2600f));
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (170f * MathF.Exp(-t * 9f) + 70f) / Rate;
            s[i] = noise[i] * Env(t, 0.006f, 16f) * 0.6f + MathF.Sin((float)ph) * Env(t, 0.004f, 14f) * 0.5f;
        }
        return s;
    });

    /// <summary>Diving in: a gulp, a bubble falling in pitch.</summary>
    public static SfxBank Dive => _dive ??= SfxBank.Build("paint dive", 3, 0.32f, 21083, (rng, n) =>
    {
        var noise = LowPass(Noise(rng, n), Coef(1400f));
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (620f * MathF.Exp(-t * 7f) + 140f) / Rate;
            s[i] = MathF.Sin((float)ph) * Env(t, 0.01f, 9f) * 0.55f + noise[i] * Env(t, 0.01f, 12f) * 0.45f;
        }
        return s;
    });

    /// <summary>Popping up: the bubble rising.</summary>
    public static SfxBank Pop => _pop ??= SfxBank.Build("paint pop up", 3, 0.28f, 21084, (rng, n) =>
    {
        var noise = BandPass(Noise(rng, n), Coef(500f), Coef(3000f));
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (180f + 520f * (1f - MathF.Exp(-t * 18f))) / Rate;
            s[i] = MathF.Sin((float)ph) * Env(t, 0.006f, 12f) * 0.55f + noise[i] * Env(t, 0.004f, 20f) * 0.35f;
        }
        return s;
    });

    /// <summary>A hit on a target: a bright tick.</summary>
    public static SfxBank Hit => _hit ??= SfxBank.Build("paint hit", 3, 0.12f, 21085, (rng, n) =>
    {
        float f = 1500f * (0.95f + (float)rng.NextDouble() * 0.1f);
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            s[i] = (MathF.Sin(MathF.Tau * f * t) * 0.6f + MathF.Sin(MathF.Tau * f * 1.5f * t) * 0.25f) * Env(t, 0.002f, 38f);
        }
        return s;
    });

    /// <summary>The splat: a big wet burst.</summary>
    public static SfxBank Splat => _splat ??= SfxBank.Build("paint splat", 3, 0.6f, 21086, (rng, n) =>
    {
        var noise = BandPass(Noise(rng, n), Coef(200f), Coef(3200f));
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (130f * MathF.Exp(-t * 6f) + 55f) / Rate;
            s[i] = noise[i] * Env(t, 0.008f, 7f) * 0.7f + MathF.Sin((float)ph) * Env(t, 0.005f, 8f) * 0.6f;
        }
        return s;
    });

    /// <summary>The marmot's alarm whistle: a high pure tone that leaps up, wavers and fades out.</summary>
    public static SfxBank Whistle => _whistle ??= SfxBank.Build("marmot whistle", 2, 1.1f, 21087, (rng, n) =>
    {
        float f0 = 1900f * (0.93f + (float)rng.NextDouble() * 0.14f);
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = f0 * (1f + 0.35f * (1f - MathF.Exp(-t * 25f))) * (1f + 0.025f * MathF.Sin(t * 38f));
            ph += MathF.Tau * f / Rate;
            s[i] = (MathF.Sin((float)ph) + 0.18f * MathF.Sin((float)ph * 2f)) * Env(t, 0.03f, 3.4f) * 0.4f;
        }
        return s;
    });

    /// <summary>A paint swimmer: a soft, wet rush that loops (its volume follows the speed).</summary>
    public static AudioStreamWav SwimLoop => _swim ??= Loop(2f, 21088, (rng, n) =>
    {
        var noise = BandPass(Noise(rng, n), Coef(260f), Coef(1500f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            s[i] = noise[i] * (0.65f + 0.35f * MathF.Sin(MathF.Tau * 3f * t) * MathF.Sin(MathF.Tau * 1.3f * t + 1f));
        }
        return s;
    });

    private static SfxBank? _shot, _splash, _dive, _pop, _hit, _splat, _whistle;
    private static AudioStreamWav? _swim;
}
