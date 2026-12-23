using Godot;
using UnitSport.Adventure.Story;
using UnitSport.Audio;

namespace UnitSport.Airports.Radio;

/// <summary>
/// An exchange as one hears it in a headset (#2642): each transmission opens with the button's click, is babble through a narrow,
/// overdriven radio over its hiss, and ends in the squelch's tail. To the second as <see cref="RadioWords.Times"/> has it, made on a worker.
/// </summary>
public static class RadioSounds
{
    public static float[] Render(RadioCall call, RadioLine[] lines)
    {
        var times = RadioWords.Times(call, lines);
        var s = new float[(int)((times[^1] + 0.25) * Dsp.Rate)];
        var rng = new Random(call.Number * 31 + (int)call.Kind);
        for (int k = 0; k < lines.Length; k++)
        {
            int from = (int)(times[k] * Dsp.Rate), n = Math.Min((int)(RadioWords.Seconds(call, lines[k]) * Dsp.Rate), s.Length - from);
            var x = new float[n];
            var words = BabbleSynth.Say(RadioWords.Voice(call, lines[k].Pilot), RadioWords.Spoken(lines[k].Text), Dsp.Rate);
            int into = (int)(RadioWords.Key * Dsp.Rate);
            for (int i = 0; i < words.Length && into + i < n; i++) x[into + i] = words[i];
            // the set's own narrow band, and what it does to a loud voice; a pilot's has the engines behind it
            x = Dsp.BandPass(x, Dsp.Coef(420), Dsp.Coef(2700));
            var hiss = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(700), Dsp.Coef(3400));
            float bed = lines[k].Pilot ? 0.075f : 0.035f, rumble = 0;
            int tail = (int)(RadioWords.Tail * Dsp.Rate), click = (int)(0.012f * Dsp.Rate);
            for (int i = 0; i < n; i++)
            {
                if (lines[k].Pilot) rumble = MathF.Sin(MathF.Tau * 96 * i / Dsp.Rate) * 0.02f * (1 + 0.4f * MathF.Sin(MathF.Tau * 7 * i / Dsp.Rate));
                float v = MathF.Tanh(x[i] * 3.4f) * 0.62f + hiss[i] * bed + rumble;
                if (i < click) v += (i < click / 2 ? 0.5f : -0.3f) * (1 - i / (float)click);
                int left = n - i;
                if (left < tail) v = hiss[i] * 0.5f * Math.Min(1, left / (tail * 0.35f));   // the squelch closes
                s[from + i] += v;
            }
        }
        return Dsp.Normalise(s, 0.8f);
    }

    [SoundShowcase("Airport")]
    private static IEnumerable<(string, string, Func<float[]>)> Showcase()
    {
        var at = new RadioStation("LSXX", "Fixture", 90);
        RadioCall Of(RadioChannel on, RadioKind kind, string who, ushort n) => new(on, kind, 0, 1, n, who, Runway: "22L", Stand: "14", Via: "C A3", Other: "Porto", Hold: "A1", WindFrom: 220, WindKnots: 8);
        foreach (var c in new[]
        {
            Of(RadioChannel.Delivery, RadioKind.Clearance, "Swiss 23K", 1), Of(RadioChannel.Ground, RadioKind.Taxi, "Speedbird 743", 2), Of(RadioChannel.Tower, RadioKind.TakeOff, "Easy 12B", 3),
            Of(RadioChannel.Tower, RadioKind.Land, "Lufthansa 1120", 4), Of(RadioChannel.Approach, RadioKind.Arrival, "Airfrans 1642", 5), Of(RadioChannel.Tower, RadioKind.GoAround, "HB-KLA", 6),
        })
            yield return ("Airport radio", $"{c.Channel}: {c.Kind}", () => Render(c, RadioWords.Lines(c, at)));
    }
}
