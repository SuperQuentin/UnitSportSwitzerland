using Godot;
using UnitSport.Audio;

namespace UnitSport.World;

/// <summary>
/// A timetabled bus's or tram's own sounds aboard (#2105 B2): the doors' closing chime 2 s before they shut, the ding of a stop
/// asked for, the arrival gong (B3) (each built once, static: the sound player lists them by itself). Played on every peer from the vehicle's transit
/// record (<see cref="TrafficDeckHost"/>), so riders and those waiting hear the same.
/// </summary>
public static class TransitSounds
{
    private static AudioStreamWav? _closing, _stop, _arrival;

    /// <summary>The doors closing: three short falling beeps, as Swiss city buses sound them.</summary>
    public static AudioStreamWav Closing => _closing ??= Dsp.OneShot(1.1f, 21051, (_, n) =>
    {
        var s = new float[n];
        float[] notes = { 1318.5f, 1174.7f, 1046.5f };
        for (int k = 0; k < notes.Length; k++) Beep(s, notes[k], k * 0.32f, 0.22f, 0.35f);
        return s;
    });

    /// <summary>A stop asked for: one soft two-tone ding.</summary>
    public static AudioStreamWav StopAsked => _stop ??= Dsp.OneShot(1.2f, 21052, (_, n) =>
    {
        var s = new float[n];
        Bell(s, 987.8f, 0f, 0.9f, 0.32f);
        Bell(s, 784.0f, 0.18f, 1.0f, 0.3f);
        return s;
    });

    /// <summary>Standing at a stop (#2105 B3): the gong before the stop's name, three soft rising notes.</summary>
    public static AudioStreamWav Arrival => _arrival ??= Dsp.OneShot(1.6f, 21053, (_, n) =>
    {
        var s = new float[n];
        Bell(s, 659.3f, 0f, 1.0f, 0.22f);
        Bell(s, 784.0f, 0.22f, 1.0f, 0.22f);
        Bell(s, 1046.5f, 0.44f, 1.2f, 0.22f);
        return s;
    });

    /// <summary>A plain beep with a soft attack and release (no click).</summary>
    private static void Beep(float[] s, float hz, float at, float length, float gain)
    {
        int from = (int)(at * Dsp.Rate), to = System.Math.Min(s.Length, (int)((at + length) * Dsp.Rate));
        for (int i = from; i < to; i++)
        {
            float t = (i - from) / (float)Dsp.Rate;
            float env = Mathf.Min(1f, t / 0.01f) * Mathf.Min(1f, (length - t) / 0.03f);
            s[i] += Mathf.Sin(Mathf.Tau * hz * t) * gain * env;
        }
    }

    /// <summary>A struck bell tone: the note and a quiet octave, dying away.</summary>
    private static void Bell(float[] s, float hz, float at, float decay, float gain)
    {
        int from = (int)(at * Dsp.Rate);
        for (int i = from; i < s.Length; i++)
        {
            float t = (i - from) / (float)Dsp.Rate;
            float env = Mathf.Min(1f, t / 0.004f) * Mathf.Exp(-t * 4f / decay);
            s[i] += (Mathf.Sin(Mathf.Tau * hz * t) + 0.25f * Mathf.Sin(Mathf.Tau * hz * 2f * t)) * gain * env;
        }
    }
}
