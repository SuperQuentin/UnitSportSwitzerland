using Godot;
using UnitSport.Audio;

namespace UnitSport.Airports.Terminal;

/// <summary>What a terminal's lifts and its cabins to other buildings sound like (#3007): the doors, a chime, the ride.</summary>
public static class TerminalSounds
{
    private static AudioStreamWav? _cabinDoors, _cabinArrives, _cabinLeaves, _cabinRide, _liftDoors, _liftBell, _liftRide;

    /// <summary>Two wide leaves on rollers, with air behind them, and the rubber edges at the end.</summary>
    public static AudioStreamWav CabinDoors => _cabinDoors ??= Dsp.OneShot(TerminalMotion.ShuttleDoors + 0.35f, 30071, (rng, n) => Slide(rng, n, TerminalMotion.ShuttleDoors, 0.5f));

    /// <summary>A lift's lighter leaves.</summary>
    public static AudioStreamWav LiftDoors => _liftDoors ??= Dsp.OneShot(TerminalMotion.LiftDoors + 0.3f, 30072, (rng, n) => Slide(rng, n, TerminalMotion.LiftDoors, 0.12f));

    /// <summary>The cabin is there: two soft notes upwards.</summary>
    public static AudioStreamWav CabinArrives => _cabinArrives ??= Dsp.OneShot(1.5f, 30073, (_, n) => Notes(n, [659.3f, 880f], 0.24f, 3.2f));

    /// <summary>The doors are about to shut: three short notes, all the same.</summary>
    public static AudioStreamWav CabinLeaves => _cabinLeaves ??= Dsp.OneShot(1.4f, 30074, (_, n) => Notes(n, [987.8f, 987.8f, 987.8f], 0.36f, 9));

    /// <summary>A lift's bell.</summary>
    public static AudioStreamWav LiftBell => _liftBell ??= Dsp.OneShot(1.3f, 30075, (_, n) => Notes(n, [1318.5f], 0, 3.8f));

    /// <summary>The cabin at full speed: its motors, the rubber wheels, the wind of the tunnel.</summary>
    public static AudioStreamWav CabinRide => _cabinRide ??= Dsp.Loop(3, 30076, (rng, n) =>
    {
        var roll = Dsp.LowPass(Dsp.LowPass(Dsp.Noise(rng, n), Dsp.Coef(130)), Dsp.Coef(130));
        var wind = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(300), Dsp.Coef(1100));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            s[i] = roll[i] * 3.2f + wind[i] * 0.35f + 0.10f * MathF.Sin(MathF.Tau * 196 * t) + 0.05f * MathF.Sin(MathF.Tau * 393 * t + 0.4f * MathF.Sin(MathF.Tau * 5 * t));
        }
        return Dsp.Normalise(s, 0.7f);
    });

    /// <summary>A lift between its floors: the motor's hum and the rails.</summary>
    public static AudioStreamWav LiftRide => _liftRide ??= Dsp.Loop(2, 30077, (rng, n) =>
    {
        var rails = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(120), Dsp.Coef(500));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            s[i] = rails[i] * 0.3f + 0.22f * MathF.Sin(MathF.Tau * 100 * t) + 0.12f * MathF.Sin(MathF.Tau * 200 * t) + 0.04f * MathF.Sin(MathF.Tau * 605 * t);
        }
        return Dsp.Normalise(s, 0.6f);
    });

    /// <summary>Leaves that slide for some seconds, faster in the middle, and stop with a soft knock.</summary>
    private static float[] Slide(Random rng, int n, float seconds, float air)
    {
        var roll = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(180), Dsp.Coef(900));
        var hiss = Dsp.HighPass(Dsp.Noise(rng, n), Dsp.Coef(2500));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate, u = t / seconds, going = u < 1 ? MathF.Sin(MathF.PI * u) : 0, after = t - seconds;
            s[i] = roll[i] * going * 0.8f + hiss[i] * air * MathF.Exp(-t * 7) * MathF.Min(1, t / 0.02f);
            if (after >= 0) s[i] += (0.7f * MathF.Sin(MathF.Tau * 85 * after) + roll[i] * 0.6f) * MathF.Exp(-after * 28) * MathF.Min(1, after / 0.004f);
        }
        return Dsp.Normalise(s, 0.7f);
    }

    /// <summary>Bell-like notes, one after the other.</summary>
    private static float[] Notes(int n, float[] notes, float apart, float fall)
    {
        var s = new float[n];
        for (int k = 0; k < notes.Length; k++)
            for (int i = (int)(k * apart * Dsp.Rate); i < n; i++)
            {
                float t = i / (float)Dsp.Rate - k * apart, end = MathF.Min(1, (n - i) / (0.05f * Dsp.Rate));
                s[i] += (MathF.Sin(MathF.Tau * notes[k] * t) + 0.25f * MathF.Sin(MathF.Tau * notes[k] * 2.01f * t) * MathF.Exp(-t * 6)) * MathF.Min(1, t / 0.005f) * MathF.Exp(-t * fall) * end;
            }
        return Dsp.Normalise(s, 0.6f);
    }
}
