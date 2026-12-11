using Godot;
using UnitSport.Player;

namespace UnitSport.Audio;

/// <summary>
/// A driven train's sounds (#2135): the two-tone horn, the traction motors' whine, the air brake's hiss, the brake squeal,
/// the doors' warning beeps, slide and thump, and the deadman's buzzer. Static loops (the sound player lists them by
/// themselves, <c>audio/sound-player</c>); <see cref="TrainSoundMix"/> says how loud and how high each plays, the cab's
/// <c>Avatar.TrainCabSounds</c> plays them. Every tone is a whole number of Hz in its loop (half a Hz in a 2 s one), so the
/// crossfaded seam is in phase.
/// </summary>
public static class TrainSounds
{
    /// <summary>
    /// A horn trumpet's tone: the diaphragm's buzz is a pulse rich in harmonics, the trumpet lifts the band round 1-3 kHz,
    /// a soft saturation gives it its blare; a breath of air noise under it.
    /// </summary>
    private static AudioStreamWav Horn(float hz, int seed) => Dsp.Loop(1f, seed, (rng, n) =>
    {
        var air = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(1500f), Dsp.Coef(5000f));
        int top = (int)(9500f / hz);
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate, tone = 0f;
            for (int k = 1; k <= top; k++)
            {
                float f = hz * k;
                // the trumpet's formant: harmonics near 2 kHz carry
                float horn = 1f + 1.2f * Mathf.Exp(-Mathf.Pow((f - 2000f) / 1200f, 2f));
                tone += Mathf.Sin(Mathf.Tau * f * t + 0.7f * k) * horn / Mathf.Pow(k, 0.85f);
            }
            s[i] = Mathf.Tanh(tone * 0.55f) + air[i] * 0.25f;
        }
        return s;
    });

    /// <summary>The horn's high tone, <see cref="TrainSoundMix.HornHighHz"/> (UIC 644 / EN 15153-2's 660 Hz).</summary>
    public static AudioStreamWav HornHigh => _hornHigh ??= Horn(TrainSoundMix.HornHighHz, 21351);
    private static AudioStreamWav? _hornHigh;

    /// <summary>The horn's low tone, <see cref="TrainSoundMix.HornLowHz"/> (UIC 644's 370 Hz).</summary>
    public static AudioStreamWav HornLow => _hornLow ??= Horn(TrainSoundMix.HornLowHz, 21352);
    private static AudioStreamWav? _hornLow;

    /// <summary>
    /// The traction motors under an inverter: the motors' magnetic tone (180 Hz and its harmonics) and the inverter's
    /// switching whine (1.2 kHz with sidebands at twice the motor's tone), over a little gear mesh. The player pitches it
    /// with the speed (<see cref="TrainSoundMix.MotorPitch"/>), so it climbs as the train gathers way.
    /// </summary>
    public static AudioStreamWav Traction => _traction ??= Dsp.Loop(1f, 21353, (rng, n) =>
    {
        var mesh = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(300f), Dsp.Coef(900f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate;
            float motor = Mathf.Sin(Mathf.Tau * 180f * t) + 0.55f * Mathf.Sin(Mathf.Tau * 360f * t + 0.4f)
                + 0.3f * Mathf.Sin(Mathf.Tau * 540f * t + 1.1f) + 0.18f * Mathf.Sin(Mathf.Tau * 1080f * t + 2f);
            float inverter = Mathf.Sin(Mathf.Tau * 1200f * t) * 0.5f
                + 0.22f * Mathf.Sin(Mathf.Tau * 840f * t + 0.3f) + 0.22f * Mathf.Sin(Mathf.Tau * 1560f * t + 0.9f);
            s[i] = motor * 0.6f + inverter * 0.45f + mesh[i] * 1.5f;
        }
        return s;
    });
    private static AudioStreamWav? _traction;

    /// <summary>
    /// Compressed air rushing through the brake valve: broadband, brightest round 3-6 kHz, with the flutter of a valve not
    /// quite steady. Played low for the brake pipe venting (applying), brighter for the cylinders exhausting (releasing).
    /// </summary>
    public static AudioStreamWav AirHiss => _airHiss ??= Dsp.Loop(2f, 21354, (rng, n) =>
    {
        var bright = Dsp.HighPass(Dsp.Noise(rng, n), Dsp.Coef(2200f));
        var body = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(500f), Dsp.Coef(2500f));
        var flutter = Dsp.LowPass(Dsp.Noise(rng, n), Dsp.Coef(9f));
        var s = new float[n];
        for (int i = 0; i < n; i++) s[i] = (bright[i] * 1.1f + body[i] * 0.9f) * (0.8f + flutter[i] * 4f);
        return s;
    });
    private static AudioStreamWav? _airHiss;

    /// <summary>
    /// The blocks or discs squealing on the wheels as a train slows to a stand: a few stick-slip partials round 2.6-5.2 kHz
    /// trembling in pitch and level, over the grind of the blocks.
    /// </summary>
    public static AudioStreamWav BrakeSqueal => _brakeSqueal ??= Dsp.Loop(2f, 21355, (rng, n) =>
    {
        var grind = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(600f), Dsp.Coef(3000f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate;
            float wob = 0.01f * Mathf.Sin(Mathf.Tau * 4.5f * t) + 0.006f * Mathf.Sin(Mathf.Tau * 7f * t);
            float amp = 0.6f + 0.4f * Mathf.Sin(Mathf.Tau * 2.5f * t + 0.6f) * Mathf.Sin(Mathf.Tau * 1.5f * t);
            float a = Mathf.Sin(Mathf.Tau * 2600f * t + 60f * wob);
            float b = 0.5f * Mathf.Sin(Mathf.Tau * 3850.5f * t + 90f * wob + 0.8f);
            float c = 0.25f * Mathf.Sin(Mathf.Tau * 5200f * t + 120f * wob + 2.1f);
            s[i] = (a + b + c) * amp * 0.55f + grind[i] * 0.9f;
        }
        return s;
    });
    private static AudioStreamWav? _brakeSqueal;

    /// <summary>
    /// The doors' closing warning: a rectangular (odd harmonics) 1.9 kHz tone pulsed three times a second, as the BAV's door
    /// signal study asks for rectangular over sinusoidal tones (the limits are EN 16584-2's).
    /// </summary>
    public static AudioStreamWav DoorBeeps => _doorBeeps ??= Dsp.Loop(1f, 21356, (rng, n) =>
    {
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate;
            // on for 0.18 s of each third of a second (0.54 of a beat), with 3 ms edges so the pulse does not click
            float beat = t * 3f % 1f;
            float gate = beat < 0.54f ? Mathf.Clamp(Mathf.Min(beat, 0.54f - beat) / 0.009f, 0f, 1f) : 0f;
            float tone = 0f;
            for (int k = 1; k <= 5; k += 2) tone += Mathf.Sin(Mathf.Tau * 1900f * k * t) / k;
            s[i] = tone * gate;
        }
        return s;
    });
    private static AudioStreamWav? _doorBeeps;

    /// <summary>A sliding plug door on its rails: an electric drive's hum and the leaf's rumble along its runners.</summary>
    public static AudioStreamWav DoorSlide => _doorSlide ??= Dsp.Loop(1f, 21357, (rng, n) =>
    {
        var rumble = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(80f), Dsp.Coef(700f));
        var hiss = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(1500f), Dsp.Coef(4000f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate;
            float drive = Mathf.Sin(Mathf.Tau * 240f * t) + 0.4f * Mathf.Sin(Mathf.Tau * 480f * t + 0.5f);
            s[i] = rumble[i] * 3f + hiss[i] * 0.6f + drive * 0.12f;
        }
        return s;
    });
    private static AudioStreamWav? _doorSlide;

    /// <summary>The doors shut home: the leaf's thump on its seal and the lock's click.</summary>
    public static AudioStreamWav DoorShut => _doorShut ??= Dsp.OneShot(0.4f, 21358, (rng, n) =>
    {
        var thud = Dsp.LowPass(Dsp.Noise(rng, n), Dsp.Coef(220f));
        var click = Dsp.HighPass(Dsp.Noise(rng, n), Dsp.Coef(3000f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate;
            float body = Mathf.Sin(Mathf.Tau * 95f * t) * Mathf.Exp(-t * 28f) * 0.8f + thud[i] * 6f * Mathf.Exp(-t * 35f);
            float u = t - 0.06f;
            float lockClick = u > 0f ? click[i] * 1.5f * Mathf.Exp(-u * 400f) : 0f;
            s[i] = body * Mathf.Min(1f, t * 800f) + lockClick;
        }
        return s;
    });
    private static AudioStreamWav? _doorShut;

    /// <summary>
    /// The deadman's buzzer (Sifa, 4 s before it brakes): a harsh electric buzz, a 420 Hz rectangular tone broken 50 times a
    /// second by the buzzer's armature.
    /// </summary>
    public static AudioStreamWav DeadmanBuzzer => _buzzer ??= Dsp.Loop(1f, 21359, (rng, n) =>
    {
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Dsp.Rate, tone = 0f;
            for (int k = 1; k <= 15; k += 2) tone += Mathf.Sin(Mathf.Tau * 420f * k * t) / k;
            float rattle = 0.7f + 0.3f * Mathf.Sin(Mathf.Tau * 50f * t);
            s[i] = Mathf.Tanh(tone * 1.4f) * rattle;
        }
        return s;
    });
    private static AudioStreamWav? _buzzer;
}
