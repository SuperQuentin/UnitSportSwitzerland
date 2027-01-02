using Godot;
using UnitSport.Audio;

namespace UnitSport.Items;

/// <summary>The cardboard box's synthesised sounds (#3294), built once on first use (so <c>--sounds</c> lists them).</summary>
public static class CardboardBoxSounds
{
    private static AudioStreamWav? _spotted;

    /// <summary>Somebody saw the box move: a knock on card, then a quick rising reedy chirp with a fifth on top.</summary>
    public static AudioStreamWav Spotted => _spotted ??= Dsp.OneShot(0.55f, 3294, (rng, n) =>
    {
        var knock = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(160f), Dsp.Coef(900f));
        var s = new float[n];
        float phase = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            s[i] = knock[i] * Mathf.Exp(-t * 45f) * 1.2f;
            float u = t - 0.05f;
            if (u < 0f) continue;
            float hz = Mathf.Lerp(520f, 1180f, Mathf.Min(1f, u / 0.11f));
            phase += Mathf.Tau * hz / Dsp.Rate;
            float env = Mathf.Min(1f, u * 120f) * Mathf.Exp(-u * 7f);
            s[i] += env * (Mathf.Sin(phase) * 0.55f + Mathf.Sin(phase * 1.5f) * 0.25f + Mathf.Sin(phase * 3f) * 0.12f);
        }
        return s;
    });
}
