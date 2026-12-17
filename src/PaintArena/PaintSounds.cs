using System;
using System.Linq;
using Godot;
using UnitSport.Audio;
using static UnitSport.Audio.Dsp;

namespace UnitSport.PaintArena;

/// <summary>
/// The paint arena's sounds (#2408), synthesised in code and in the sound player (static banks found by reflection, <c>--sounds</c>). The brief is
/// playful, punchy and juicy, all of it original: shots are bubbly plops that glide up (each variant its own pitch, and a play adds more), a landing
/// is a wet splat, the dive a slurp that sinks and the pop a comic cork leaving a bottle, the swim loop gurgles with bubbles, the marmot chirps,
/// an empty tank blows a raspberry, a charge whines up in pitch and lets go with a thoomp and a big bloop. Every bank is normalised to the
/// same peak, so how loud each one plays is set in <c>PaintPlay</c> (a few dB under each other, never a harsh one).
/// </summary>
public static class PaintSounds
{
    /// <summary>
    /// Builds one sound bank a call, in the order a match needs them, and says whether there are more: the countdown warms them a frame at a time, so the first shot, hit, dive or splat of a
    /// match never synthesises its own sound in the middle of a frame (a 100 ms frame in Playing, #2408).
    /// </summary>
    public static bool Warm(ref int step)
    {
        switch (step++)
        {
            case 0: _ = Beep; break;
            case 1: _ = Go; break;
            case 2: _ = Tick; break;
            case 3: _ = Shot; break;
            case 4: _ = Splash; break;
            case 5: _ = Hit; break;
            case 6: _ = Dive; break;
            case 7: _ = Pop; break;
            case 8: _ = Splat; break;
            case 9: _ = Respawn; break;
            case 10: _ = Jump; break;
            case 11: _ = Empty; break;
            case 12: _ = Refuse; break;
            case 13: _ = Fizzle; break;
            case 14: _ = Release; break;
            case 15: _ = ChargeLoop; break;
            case 16: _ = SwimLoop; break;
            case 17: _ = Whistle; break;
            case 18: _ = Fill; break;
            case 19: _ = Win; break;
            case 20: _ = Draw; break;
            default: return false;
        }
        return true;
    }

    private static float Env(float t, float attack, float decay) => t < attack ? t / attack : MathF.Exp(-(t - attack) * decay);

    private static SfxBank Bank(string name, int count, float seconds, int seed, Func<Random, int, float[]> make, float pitchJitter = 0.04f, float volumeJitterDb = 1.5f) =>
        new(name, Enumerable.Range(0, count).Select(v => OneShot(seconds, seed + v * 7919, make)).ToArray()) { PitchJitter = pitchJitter, VolumeJitterDb = volumeJitterDb };

    /// <summary>A bubble: a sine that glides up from <paramref name="from"/> to <paramref name="to"/> Hz in <paramref name="rise"/> s while it dies away, written into <paramref name="s"/> at <paramref name="start"/>.</summary>
    private static void Bubble(float[] s, int start, float from, float to, float rise, float decay, float gain)
    {
        double ph = 0;
        for (int i = 0; start + i < s.Length; i++)
        {
            float t = i / (float)Rate;
            float env = Env(t, 0.002f, decay);
            if (t > 0.01f && env < 0.003f) break;
            float f = from + (to - from) * (1f - MathF.Exp(-t / rise));
            ph += MathF.Tau * f / Rate;
            s[start + i] += MathF.Sin((float)ph) * env * gain;
        }
    }

    /// <summary>One shot: a bubbly plop that glides up, a tiny wet puff on its front.</summary>
    public static SfxBank Shot => _shot ??= Bank("paint shot", 6, 0.17f, 21081, (rng, n) =>
    {
        var s = new float[n];
        float f0 = 240f * (0.85f + (float)rng.NextDouble() * 0.35f);
        Bubble(s, 0, f0, f0 * 2.6f, 0.035f, 26f, 0.8f);
        Bubble(s, 0, f0 * 2f, f0 * 5.2f, 0.035f, 55f, 0.22f);
        var puff = BandPass(Noise(rng, n), Coef(1800f), Coef(5200f));
        for (int i = 0; i < n; i++) s[i] += puff[i] * Env(i / (float)Rate, 0.001f, 130f) * 0.35f;
        return s;
    }, pitchJitter: 0.1f, volumeJitterDb: 1.5f);

    /// <summary>A shot landing: a wet splat, a gurgling low wobble under a sloshing burst.</summary>
    public static SfxBank Splash => _splash ??= Bank("paint splash", 5, 0.26f, 21082, (rng, n) =>
    {
        var slosh = BandPass(Noise(rng, n), Coef(500f), Coef(3000f));
        var s = new float[n];
        double ph = 0;
        float f0 = 170f * (0.85f + (float)rng.NextDouble() * 0.3f);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (f0 * (1f + 0.35f * MathF.Sin(MathF.Tau * 34f * t)) * (0.6f + 0.4f * MathF.Exp(-t * 14f))) / Rate;
            s[i] = slosh[i] * Env(t, 0.002f, 24f) * 0.55f * (0.6f + 0.4f * MathF.Sin(MathF.Tau * 45f * t + 1f)) + MathF.Sin((float)ph) * Env(t, 0.003f, 15f) * 0.5f;
        }
        Bubble(s, (int)(0.05f * Rate), 420f, 900f, 0.02f, 40f, 0.18f);
        return s;
    }, pitchJitter: 0.08f);

    /// <summary>Diving in: a slurp that sinks, with a few bubbles popping on its way down.</summary>
    public static SfxBank Dive => _dive ??= Bank("paint dive", 4, 0.36f, 21083, (rng, n) =>
    {
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = 140f + 900f * MathF.Exp(-t * 8f);
            ph += MathF.Tau * f * (1f + 0.05f * MathF.Sin(MathF.Tau * 22f * t)) / Rate;
            s[i] = MathF.Sin((float)ph) * Env(t, 0.008f, 7f) * 0.6f;
        }
        var wet = LowPass(Noise(rng, n), Coef(1500f));
        for (int i = 0; i < n; i++) s[i] += wet[i] * Env(i / (float)Rate, 0.004f, 16f) * 0.4f;
        for (int k = 0; k < 3; k++) Bubble(s, (int)((0.07f + k * 0.07f + (float)rng.NextDouble() * 0.03f) * Rate), 360f - k * 50f, 760f, 0.018f, 45f, 0.25f);
        return s;
    }, pitchJitter: 0.06f);

    /// <summary>Popping up: a cork leaving a bottle, a quick rising glide ending in a bright pop.</summary>
    public static SfxBank Pop => _pop ??= Bank("paint pop up", 4, 0.24f, 21084, (rng, n) =>
    {
        var s = new float[n];
        Bubble(s, 0, 160f, 760f, 0.05f, 12f, 0.5f);
        int at = (int)(0.075f * Rate);
        float f = 620f * (0.9f + (float)rng.NextDouble() * 0.25f);
        Bubble(s, at, f * 0.8f, f * 1.8f, 0.01f, 60f, 0.8f);
        var click = HighPass(Noise(rng, n), Coef(2500f));
        for (int i = at; i < n; i++) s[i] += click[i] * Env((i - at) / (float)Rate, 0.0005f, 220f) * 0.3f;
        return s;
    }, pitchJitter: 0.07f);

    /// <summary>A hit on a target: a bright two-note blip, up.</summary>
    public static SfxBank Hit => _hit ??= Bank("paint hit", 3, 0.17f, 21085, (rng, n) =>
    {
        var s = new float[n];
        float f = 880f * (0.96f + (float)rng.NextDouble() * 0.08f);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float a = MathF.Sin(MathF.Tau * f * t) * Env(t, 0.002f, 38f);
            float t2 = t - 0.055f;
            float b = t2 > 0 ? MathF.Sin(MathF.Tau * f * 1.5f * t2) * Env(t2, 0.002f, 26f) : 0f;
            s[i] = (a * 0.55f + b * 0.7f) + 0.12f * MathF.Sin(MathF.Tau * f * 3f * t) * Env(t, 0.001f, 70f);
        }
        return s;
    }, pitchJitter: 0.03f);

    /// <summary>The splat: a big wet burst, a falling "wah" with a wobble and a last plop.</summary>
    public static SfxBank Splat => _splat ??= Bank("paint splat", 3, 0.7f, 21086, (rng, n) =>
    {
        var slosh = BandPass(Noise(rng, n), Coef(250f), Coef(3200f));
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = 90f + 330f * MathF.Exp(-t * 4.5f);
            ph += MathF.Tau * f * (1f + 0.08f * MathF.Sin(MathF.Tau * 9f * t)) / Rate;
            s[i] = slosh[i] * Env(t, 0.004f, 8f) * 0.5f * (0.65f + 0.35f * MathF.Sin(MathF.Tau * 26f * t)) + MathF.Sin((float)ph) * Env(t, 0.006f, 4.5f) * 0.6f;
        }
        Bubble(s, (int)(0.34f * Rate), 200f, 520f, 0.03f, 18f, 0.4f);
        return s;
    }, pitchJitter: 0.06f);

    /// <summary>The marmot's squeaky chirps: two short "eek" squeaks, each a quick glide up and a wobble down.</summary>
    public static SfxBank Whistle => _whistle ??= Bank("marmot chirp", 4, 0.5f, 21087, (rng, n) =>
    {
        var s = new float[n];
        float f0 = 1700f * (0.88f + (float)rng.NextDouble() * 0.3f);
        for (int k = 0; k < 2; k++)
        {
            int start = (int)((0.01f + k * 0.19f) * Rate);
            double ph = 0;
            for (int i = 0; start + i < n && i < Rate * 0.16f; i++)
            {
                float t = i / (float)Rate;
                float f = f0 * (1f + 0.5f * (1f - MathF.Exp(-t * 55f))) * (1f - 0.18f * t / 0.16f) * (1f + 0.03f * MathF.Sin(t * 150f)) * (k == 1 ? 1.12f : 1f);
                ph += MathF.Tau * f / Rate;
                float env = Env(t, 0.006f, 12f);
                s[start + i] += (MathF.Sin((float)ph) + 0.25f * MathF.Sin((float)ph * 2f)) * env * 0.5f;
            }
        }
        return s;
    }, pitchJitter: 0.05f);

    /// <summary>Respawn: a spring boing that rises and wobbles, a pop on top.</summary>
    public static SfxBank Respawn => _respawn ??= Bank("paint respawn", 3, 0.5f, 21089, (rng, n) =>
    {
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = 180f + 520f * (1f - MathF.Exp(-t * 7f));
            ph += MathF.Tau * f * (1f + 0.12f * MathF.Sin(MathF.Tau * 14f * t) * MathF.Exp(-t * 5f)) / Rate;
            s[i] = MathF.Sin((float)ph) * Env(t, 0.01f, 5f) * 0.65f;
        }
        Bubble(s, (int)(0.1f * Rate), 500f, 1200f, 0.02f, 35f, 0.3f);
        return s;
    }, pitchJitter: 0.05f);

    /// <summary>A jump, and a hop up a wall: a short spring boing.</summary>
    public static SfxBank Jump => _jump ??= Bank("paint jump", 3, 0.16f, 21090, (rng, n) =>
    {
        var s = new float[n];
        Bubble(s, 0, 230f, 540f, 0.03f, 20f, 0.8f);
        var air = BandPass(Noise(rng, n), Coef(900f), Coef(3000f));
        for (int i = 0; i < n; i++) s[i] += air[i] * Env(i / (float)Rate, 0.005f, 40f) * 0.18f;
        return s;
    }, pitchJitter: 0.08f);

    /// <summary>An empty tank: a raspberry, lips buzzing on a falling note.</summary>
    public static SfxBank Empty => _empty ??= Bank("paint empty", 3, 0.3f, 21091, (rng, n) =>
    {
        var s = new float[n];
        double ph = 0;
        var air = LowPass(Noise(rng, n), Coef(900f));
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (150f - 70f * t / 0.3f) / Rate;
            float saw = (float)((ph / MathF.Tau) % 1.0) * 2f - 1f;
            float buzz = 0.5f + 0.5f * MathF.Sin(MathF.Tau * (30f - 8f * t / 0.3f) * t);
            s[i] = (saw * 0.5f + air[i] * 0.9f) * buzz * Env(t, 0.01f, 5f);
        }
        return LowPass(s, Coef(1700f));
    }, pitchJitter: 0.05f);

    /// <summary>No paint to dive in: a soft descending "boop-bwop".</summary>
    public static SfxBank Refuse => _refuse ??= Bank("paint dive refused", 2, 0.22f, 21092, (rng, n) =>
    {
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float a = MathF.Sin(MathF.Tau * 330f * t) * Env(t, 0.004f, 22f);
            float t2 = t - 0.075f;
            float b = t2 > 0 ? MathF.Sin(MathF.Tau * 235f * t2) * Env(t2, 0.004f, 16f) : 0f;
            s[i] = (a * 0.7f + b * 0.8f);
        }
        return LowPass(s, Coef(1500f));
    }, pitchJitter: 0.03f);

    /// <summary>A charge let go too early: a small sad pfft.</summary>
    public static SfxBank Fizzle => _fizzle ??= Bank("paint fizzle", 2, 0.2f, 21093, (rng, n) =>
    {
        var s = new float[n];
        var air = BandPass(Noise(rng, n), Coef(700f), Coef(2600f));
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (520f - 330f * t / 0.2f) / Rate;
            s[i] = air[i] * Env(t, 0.004f, 14f) * 0.5f + MathF.Sin((float)ph) * Env(t, 0.004f, 18f) * 0.4f;
        }
        return s;
    }, pitchJitter: 0.05f);

    /// <summary>A full charge letting go: a low thoomp, a big rising bloop and a wet burst.</summary>
    public static SfxBank Release => _release ??= Bank("paint charged shot", 3, 0.42f, 21094, (rng, n) =>
    {
        var s = new float[n];
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            ph += MathF.Tau * (60f + 130f * MathF.Exp(-t * 22f)) / Rate;
            s[i] = MathF.Sin((float)ph) * Env(t, 0.003f, 11f) * 0.8f;
        }
        Bubble(s, 0, 300f, 1500f, 0.06f, 12f, 0.55f);
        Bubble(s, 0, 600f, 3000f, 0.06f, 22f, 0.15f);
        var burst = BandPass(Noise(rng, n), Coef(700f), Coef(4500f));
        for (int i = 0; i < n; i++) s[i] += burst[i] * Env(i / (float)Rate, 0.002f, 26f) * 0.4f;
        return s;
    }, pitchJitter: 0.05f);

    /// <summary>The charge's whine: a pure tone with a little wobble, whose pitch the player's code raises as the charge fills.</summary>
    public static AudioStreamWav ChargeLoop => _chargeLoop ??= Loop(1f, 21095, (rng, n) =>
    {
        // whole cycles in the loop (440 Hz, a 6 Hz wobble in a 1 s buffer of n + fade samples): the join is silent
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = 440f * (1f + 0.02f * MathF.Sin(MathF.Tau * 6f * t));
            s[i] = MathF.Sin(MathF.Tau * f * t) * 0.7f + 0.2f * MathF.Sin(MathF.Tau * f * 2f * t) + 0.08f * MathF.Sin(MathF.Tau * f * 3f * t);
        }
        return s;
    });

    /// <summary>A paint swimmer: a gurgle of bubbles over a soft wet rush, looped (the volume and the pitch follow the speed).</summary>
    public static AudioStreamWav SwimLoop => _swim ??= Loop(2f, 21088, (rng, n) =>
    {
        var rush = BandPass(Noise(rng, n), Coef(180f), Coef(1100f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            s[i] = rush[i] * (0.5f + 0.5f * MathF.Sin(MathF.Tau * 2f * t) * MathF.Sin(MathF.Tau * 1.5f * t + 1f)) * 0.55f;
        }
        for (float at = 0.02f; at < n / (float)Rate - 0.05f; at += 0.03f + (float)rng.NextDouble() * 0.07f)
        {
            float f = 260f + (float)rng.NextDouble() * 420f;
            Bubble(s, (int)(at * Rate), f, f * 1.9f, 0.012f, 70f, 0.12f + (float)rng.NextDouble() * 0.12f);
        }
        return s;
    });

    /// <summary>The countdown's beep, 5 to 1: one round bubble, a touch lower each variant.</summary>
    public static SfxBank Beep => _beep ??= Bank("paint countdown beep", 3, 0.22f, 21096, (rng, n) =>
    {
        var s = new float[n];
        Bubble(s, 0, 520f + 40f * (float)rng.NextDouble(), 700f, 0.05f, 11f, 0.7f);
        return s;
    }, pitchJitter: 0.01f);

    /// <summary>"Go": a bubble that climbs a fifth, with a pop on top.</summary>
    public static SfxBank Go => _go ??= Bank("paint go", 2, 0.5f, 21097, (rng, n) =>
    {
        var s = new float[n];
        Bubble(s, 0, 520f, 1040f, 0.06f, 7f, 0.55f);
        Bubble(s, (int)(0.07f * Rate), 780f, 1560f, 0.05f, 9f, 0.45f);
        Bubble(s, (int)(0.15f * Rate), 1040f, 2080f, 0.04f, 12f, 0.3f);
        return s;
    }, pitchJitter: 0.01f);

    /// <summary>The last ten seconds' tick: a short dry plop, once a second.</summary>
    public static SfxBank Tick => _tick ??= Bank("paint last seconds tick", 2, 0.1f, 21098, (rng, n) =>
    {
        var s = new float[n];
        Bubble(s, 0, 900f, 1100f, 0.008f, 55f, 0.8f);
        return s;
    }, pitchJitter: 0.01f);

    /// <summary>The reveal's bar filling: a bubble run that climbs while the two colours meet.</summary>
    public static SfxBank Fill => _fill ??= Bank("paint reveal fill", 1, 2.6f, 21099, (rng, n) =>
    {
        var s = new float[n];
        for (int k = 0; k < 28; k++)
        {
            float at = 0.06f + k * 0.085f * (1f - 0.012f * k);
            float f = 260f * MathF.Pow(2f, k / 9f) * (0.97f + 0.06f * (float)rng.NextDouble());
            Bubble(s, (int)(at * Rate), f, f * 1.7f, 0.012f, 50f, 0.2f + 0.2f * k / 28f);
        }
        return s;
    }, pitchJitter: 0f, volumeJitterDb: 0f);

    /// <summary>The winner is named: a bright run of bubbles up, ending on a held chirp.</summary>
    public static SfxBank Win => _win ??= Bank("paint winner", 1, 1.4f, 21100, (rng, n) =>
    {
        var s = new float[n];
        float[] notes = { 523f, 659f, 784f, 1047f };
        for (int k = 0; k < notes.Length; k++) Bubble(s, (int)(k * 0.12f * Rate), notes[k], notes[k] * 1.5f, 0.03f, 5f - k * 0.6f, 0.45f);
        Bubble(s, (int)(0.5f * Rate), 1047f, 2090f, 0.1f, 3f, 0.5f);
        return s;
    }, pitchJitter: 0f, volumeJitterDb: 0f);

    /// <summary>A draw: two soft wobbling notes that meet in the middle.</summary>
    public static SfxBank Draw => _draw ??= Bank("paint draw", 1, 1.0f, 21101, (rng, n) =>
    {
        var s = new float[n];
        Bubble(s, 0, 392f, 440f, 0.1f, 4f, 0.5f);
        Bubble(s, (int)(0.2f * Rate), 494f, 440f, 0.1f, 4f, 0.5f);
        return s;
    }, pitchJitter: 0f, volumeJitterDb: 0f);

    private static SfxBank? _shot, _splash, _dive, _pop, _hit, _splat, _whistle, _respawn, _jump, _empty, _refuse, _fizzle, _release, _beep, _go, _tick, _fill, _win, _draw;
    private static AudioStreamWav? _swim, _chargeLoop;
}
