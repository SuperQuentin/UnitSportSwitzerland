using Godot;
using UnitSport.Audio;

namespace UnitSport.Airports.Passenger;

/// <summary>What security's arch and a gate's reader say (#2935): heard by everybody near.</summary>
public static class PassengerSounds
{
    /// <summary>The arch found something: three harsh beeps.</summary>
    public static readonly SfxBank Alarm = Tone("AirportScannerAlarm", 0.75f, (0f, 1250f), (0.22f, 1250f), (0.44f, 1250f));
    /// <summary>The gate has read a pass: two soft notes, up.</summary>
    public static readonly SfxBank Read = Tone("AirportPassRead", 0.42f, (0f, 880f), (0.13f, 1318.5f));
    /// <summary>The gate does not take the pass: one low note twice.</summary>
    public static readonly SfxBank Refused = Tone("AirportPassRefused", 0.55f, (0f, 330f), (0.22f, 330f));

    /// <summary>An officer stamps a passport: the lever down on the page, and up again.</summary>
    public static readonly SfxBank Stamp = SfxBank.Build("AirportPassportStamp", 3, 0.34f, 12, (rng, n) =>
    {
        var s = new float[n];
        float low = 0, deep = 88 + 10 * (float)rng.NextDouble();
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate, noise = (float)rng.NextDouble() * 2 - 1;
            low += (noise - low) * 0.22f;
            // the thump on the counter, then the lever's click
            float hit = t < 0.004f ? t / 0.004f : MathF.Exp(-(t - 0.004f) * 34), click = t < 0.17f ? 0 : MathF.Exp(-(t - 0.17f) * 95);
            s[i] = (0.6f * MathF.Sin(MathF.Tau * deep * t) + 0.7f * low) * hit * 0.8f + (0.5f * MathF.Sin(MathF.Tau * 1900 * t) + 0.4f * noise) * click * 0.22f;
        }
        return s;
    });

    private static SfxBank Tone(string name, float seconds, params (float At, float Hz)[] notes) =>
        SfxBank.Build(name, 1, seconds, 11, (_, n) =>
        {
            var s = new float[n];
            foreach (var (at, hz) in notes)
                for (int i = (int)(at * Dsp.Rate); i < n; i++)
                {
                    float t = i / (float)Dsp.Rate - at;
                    if (t > 0.16f) break;
                    float env = MathF.Min(1, t / 0.004f) * MathF.Min(1, (0.16f - t) / 0.03f);
                    s[i] += (MathF.Sin(MathF.Tau * hz * t) + 0.25f * MathF.Sin(MathF.Tau * 3 * hz * t)) * 0.4f * env;
                }
            return s;
        });

    /// <summary>One sound at a place, gone when it is over.</summary>
    public static void Play(Node3D at, Vector3 local, SfxBank bank)
    {
        var (stream, _, _) = bank.Pick(Random.Shared);
        var player = new AudioStreamPlayer3D { Stream = stream, Bus = SfxBus.Name, UnitSize = 4, MaxDistance = 40, VolumeDb = -8, Position = local };
        at.AddChild(player);
        player.Finished += player.QueueFree;
        player.Play();
    }
}
