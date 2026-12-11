using Godot;
using UnitSport.Audio;
using UnitSport.Player;

namespace UnitSport.Avatar;

/// <summary>
/// A driven train's sounds where they come from (#2135), on its leading car: the horn on the cab's roof, the motors and the
/// brakes under it, the doors at its side, the deadman's buzzer in the desk. One spatial player a loop, set from a
/// <see cref="TrainSoundMix"/> stepped with the cue the owner or a remote copy gives (<see cref="TrainVisual.Sound"/>), so
/// the driver and everyone near hear the same train. A player's volume and pitch are set only when they change; a silent
/// one is stopped.
/// </summary>
public sealed partial class TrainCabSounds : Node3D
{
    private enum Voice { HornHigh, HornLow, Motor, Air, Squeal, Beeps, Slide, Buzzer, Count }

    /// <summary>Each loop's stream, its place on the leading car (from the car's front, +z back along it), level (dB), unit size and reach (m).</summary>
    private static readonly (Func<AudioStreamWav> Stream, Vector3 At, float Db, float Unit, float Max)[] Voices =
    {
        (() => TrainSounds.HornHigh, new(0.3f, 3.9f, 0.6f), 4f, 60f, 3000f),
        (() => TrainSounds.HornLow, new(-0.3f, 3.9f, 0.6f), 4f, 60f, 3000f),
        (() => TrainSounds.Traction, new(0f, 0.6f, 3f), -4f, 12f, 500f),
        (() => TrainSounds.AirHiss, new(0f, 0.8f, 4f), -6f, 6f, 200f),
        (() => TrainSounds.BrakeSqueal, new(0f, 0.4f, 2.5f), -6f, 14f, 700f),
        (() => TrainSounds.DoorBeeps, new(1.4f, 2.3f, 5f), -10f, 4f, 80f),
        (() => TrainSounds.DoorSlide, new(1.4f, 1.5f, 5f), -8f, 4f, 60f),
        (() => TrainSounds.DeadmanBuzzer, new(0f, 2.1f, 1.4f), -10f, 1.5f, 25f),
    };
    private const float ShutDb = -4f;

    private readonly AudioStreamPlayer3D[] _players = new AudioStreamPlayer3D[(int)Voice.Count];
    private readonly Vector2[] _shown = new Vector2[(int)Voice.Count];
    private AudioStreamPlayer3D _shut = null!;
    private int _shuts;

    public readonly TrainSoundMix Mix = new();

    /// <summary>The players for a leading car <paramref name="half"/> metres from its middle to its front (its −Z).</summary>
    public static TrainCabSounds Create(float half)
    {
        var s = new TrainCabSounds { Name = "Sounds" };
        for (int i = 0; i < Voices.Length; i++)
        {
            var v = Voices[i];
            var p = new AudioStreamPlayer3D
            {
                Name = ((Voice)i).ToString(), Stream = v.Stream(), Position = v.At + new Vector3(0f, 0f, -half),
                UnitSize = v.Unit, MaxDistance = v.Max, VolumeDb = -80f, Bus = SfxBus.Name,
            };
            s.AddChild(p);
            s._players[i] = p;
        }
        s._shut = new AudioStreamPlayer3D
        {
            Name = "DoorShut", Stream = TrainSounds.DoorShut, Position = new Vector3(1.4f, 1.5f, 5f - half),
            UnitSize = 5f, MaxDistance = 80f, VolumeDb = ShutDb, Bus = SfxBus.Name,
        };
        s.AddChild(s._shut);
        return s;
    }

    public void Step(float dt, in TrainSoundCue cue)
    {
        var m = Mix;
        m.Step(dt, cue);
        for (int i = 0; i < (int)Voice.Count; i++)
        {
            var (gain, pitch) = Level(m, (Voice)i);
            Set(i, gain, pitch);
        }
        if (m.Shuts != _shuts)
        {
            _shuts = m.Shuts;
            _shut.Play();
        }
    }

    private static (float Gain, float Pitch) Level(TrainSoundMix m, Voice v) => v switch
    {
        Voice.HornHigh => (m.HornHigh, m.HornPitch),
        Voice.HornLow => (m.HornLow, m.HornPitch),
        Voice.Motor => (m.Motor, m.MotorPitch),
        Voice.Air => (m.Air, m.AirPitch),
        Voice.Squeal => (m.Squeal, m.SquealPitch),
        Voice.Beeps => (m.Beeps, 1f),
        Voice.Slide => (m.Slide, 1f),
        _ => (m.Buzzer, 1f),
    };

    private void Set(int i, float gain, float pitch)
    {
        var p = _players[i];
        if (gain > 0.001f)
        {
            if (!p.Playing) p.Play();
            if (gain != _shown[i].X) p.VolumeDb = Voices[i].Db + Mathf.LinearToDb(gain);
            if (pitch != _shown[i].Y) p.PitchScale = pitch;
            _shown[i] = new Vector2(gain, pitch);
        }
        else if (p.Playing)
        {
            p.Stop();
            _shown[i] = Vector2.Zero;
        }
    }

    // ---- for the checks -------------------------------------------------------------------------------------------

    public bool HornHighPlaying => _players[(int)Voice.HornHigh].Playing;
    public bool HornLowPlaying => _players[(int)Voice.HornLow].Playing;
    public bool MotorPlaying => _players[(int)Voice.Motor].Playing;
    public float MotorPitchNow => _players[(int)Voice.Motor].PitchScale;
    public bool AirPlaying => _players[(int)Voice.Air].Playing;
    public bool SquealPlaying => _players[(int)Voice.Squeal].Playing;
    public bool BeepsPlaying => _players[(int)Voice.Beeps].Playing;
    public bool SlidePlaying => _players[(int)Voice.Slide].Playing;
    public bool BuzzerPlaying => _players[(int)Voice.Buzzer].Playing;
    public int ShutsPlayed => _shuts;

    // ---- the sound player (#2135, audio/sound-player) ---------------------------------------------------------------

    /// <summary>
    /// The train as its cab plays it, mixed offline through the same <see cref="TrainSoundMix"/> at 60 steps a second and each
    /// loop's level here: the horn tapped and held, pulling away to 110 km/h then coasting, braking to a stand from 40 km/h
    /// and releasing, the doors opened and shut, the deadman's buzzer.
    /// </summary>
    [SoundShowcase("Train")]
    private static IEnumerable<(string Category, string Name, Func<float[]> Make)> TrainSet()
    {
        yield return ("Train", "horn tapped", () => Scene(1.2f, t => new(t < 0.3f, 0f, 0f, 0f, false, 0f, false, true, false)));
        yield return ("Train", "horn held 2 s", () => Scene(2.6f, t => new(t < 2f, 0f, 0f, 0f, false, 0f, false, true, false)));
        yield return ("Train", "pulling away to 110 km/h, coasting", () => Scene(16f, t =>
            new(false, Mathf.Min(t, 12f) * 2.55f, t < 12f ? 1f : 0f, 0f, false, 0f, false, true, false)));
        yield return ("Train", "braking to a stand from 40 km/h, released", () => Scene(13f, t =>
            new(false, Mathf.Max(0f, 11f - t * 1.25f), 0f, t < 10f ? 1f : 0f, false, 0f, false, true, false)));
        yield return ("Train", "doors opened and shut", () => Scene(6.5f, t =>
            new(false, 0f, 0f, 0f, false, t < 2f ? t * 0.5f : t < 3f ? 1f : Mathf.Max(0f, 1f - (t - 3f) * 0.5f), false, true, false)));
        yield return ("Train", "deadman buzzer", () => Scene(2f, t => new(false, 20f, 0f, 0f, false, 0f, t < 1.5f, true, false)));
    }

    /// <summary>A scene mixed offline: the cue at each 1/60 s step, every loop resampled at its pitch and gain, the thumps on top.</summary>
    private static float[] Scene(float seconds, Func<float, TrainSoundCue> cue)
    {
        var loops = new float[Voices.Length][];
        for (int i = 0; i < Voices.Length; i++) loops[i] = Decode(Voices[i].Stream());
        var shut = Decode(TrainSounds.DoorShut);
        var phase = new double[Voices.Length];
        var s = new float[(int)(seconds * Dsp.Rate)];
        var m = new TrainSoundMix();
        int perStep = Dsp.Rate / 60, shuts = 0;
        for (int start = 0; start < s.Length; start += perStep)
        {
            m.Step(1f / 60f, cue((float)start / Dsp.Rate));
            if (m.Shuts != shuts)
            {
                shuts = m.Shuts;
                float g = Mathf.DbToLinear(ShutDb);
                for (int k = 0; k < shut.Length && start + k < s.Length; k++) s[start + k] += shut[k] * g;
            }
            for (int v = 0; v < Voices.Length; v++)
            {
                var (gain, pitch) = Level(m, (Voice)v);
                if (gain <= 0.001f) { phase[v] = 0; continue; }
                float g = gain * Mathf.DbToLinear(Voices[v].Db);
                var loop = loops[v];
                for (int i = start; i < Math.Min(s.Length, start + perStep); i++)
                {
                    phase[v] = (phase[v] + pitch) % loop.Length;
                    int a = (int)phase[v];
                    float f = (float)(phase[v] - a);
                    s[i] += (loop[a] * (1f - f) + loop[(a + 1) % loop.Length] * f) * g;
                }
            }
        }
        // the levels as the cab sets them; above full scale the whole scene is scaled down, never clipped
        float peak = 0f;
        foreach (float v in s) peak = Math.Max(peak, Math.Abs(v));
        if (peak > 0.95f) for (int i = 0; i < s.Length; i++) s[i] *= 0.95f / peak;
        return s;
    }

    private static float[] Decode(AudioStreamWav w)
    {
        var d = w.Data;
        int n = w.LoopMode == AudioStreamWav.LoopModeEnum.Forward ? w.LoopEnd : d.Length / 2;
        var s = new float[n];
        for (int i = 0; i < n; i++) s[i] = (short)(d[i * 2] | (d[i * 2 + 1] << 8)) / 32767f;
        return s;
    }
}
