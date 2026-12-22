using Godot;
using UnitSport.Audio;

namespace UnitSport.World.Coasters;

/// <summary>
/// What a train sounds like (#2585), on its middle car: the wheels' roar rising with the speed, the launch motors' whine while
/// they push, the brakes' hiss while they hold. The timetable says which, so every peer hears the same train. A player's level
/// and pitch are set only when they change enough to hear; a silent one is stopped.
/// </summary>
public partial class CoasterSounds : Node3D
{
    private static AudioStreamWav? _roar, _launch, _brake;

    /// <summary>Polyurethane wheels on steel tube: a broad low rumble with a hollow ring from the tubes.</summary>
    public static AudioStreamWav Roar => _roar ??= Dsp.Loop(2.4f, 25851, (rng, n) =>
    {
        var low = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(60f), Dsp.Coef(420f));
        var ring = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(700f), Dsp.Coef(1300f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Dsp.Rate;
            s[i] = low[i] * (1f + 0.25f * Mathf.Sin(Mathf.Tau * 7.5f * t)) + ring[i] * 0.35f;
        }
        return s;
    });

    /// <summary>The linear motors: a hard electric hum and its overtones.</summary>
    public static AudioStreamWav Launch => _launch ??= Dsp.Loop(1f, 25852, (rng, n) =>
    {
        var air = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(1500f), Dsp.Coef(4000f));
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = Mathf.Tau * i / Dsp.Rate;
            s[i] = 0.5f * Mathf.Sin(110f * t) + 0.35f * Mathf.Sin(220f * t) + 0.25f * Mathf.Sin(440f * t + Mathf.Sin(6f * t)) + 0.12f * Mathf.Sin(880f * t) + air[i] * 0.12f;
        }
        return s;
    });

    /// <summary>Eddy-current and friction brakes letting the speed out: air and a faint high scrape.</summary>
    public static AudioStreamWav Brake => _brake ??= Dsp.Loop(1.6f, 25853, (rng, n) =>
    {
        var hiss = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(1800f), Dsp.Coef(6000f));
        var rub = Dsp.BandPass(Dsp.Noise(rng, n), Dsp.Coef(300f), Dsp.Coef(700f));
        var s = new float[n];
        for (int i = 0; i < n; i++) s[i] = hiss[i] * 0.8f + rub[i] * 0.5f;
        return s;
    });

    private readonly CoasterRide _ride;
    private readonly int _train;
    private readonly AudioStreamPlayer3D[] _players = new AudioStreamPlayer3D[3];
    private readonly Vector2[] _shown = new Vector2[3];
    private float _launchLevel, _brakeLevel;

    public CoasterSounds(CoasterRide ride, int train)
    {
        Name = "Sounds";
        (_ride, _train) = (ride, train);
    }

    public CoasterSounds() : this(null!, 0) { }

    public override void _Ready()
    {
        AudioStreamWav[] streams = [Roar, Launch, Brake];
        for (int i = 0; i < streams.Length; i++)
            AddChild(_players[i] = new AudioStreamPlayer3D { Stream = streams[i], UnitSize = i == 1 ? 14f : 11f, MaxDistance = 420f, VolumeDb = -80f, Bus = SfxBus.Name });
    }

    public override void _Process(double delta)
    {
        double now = CoasterRide.Now;
        var (s, speed) = _ride.Timetable.At(_train, now);
        bool launching = false, braking = false;
        if (!_ride.Timetable.InStation(_train, now))
            foreach (var z in BlueFire.Zones)
            {
                if (_ride.Track.Wrap(s - z.From) > _ride.Track.Wrap(z.To - z.From)) continue;
                launching |= z.Drive == CoasterDrive.Launch && speed > 0.3 && speed < z.Speed - 0.2;
                braking |= z.Drive == CoasterDrive.Brake && speed > z.Speed + 0.3;
            }
        float dt = (float)delta;
        _launchLevel = Mathf.MoveToward(_launchLevel, launching ? 1 : 0, dt * 6f);
        _brakeLevel = Mathf.MoveToward(_brakeLevel, braking ? 1 : 0, dt * 5f);
        float share = (float)speed / BlueFire.LaunchSpeed;
        Set(0, Mathf.Pow(share, 1.3f), 0.55f + 0.75f * share);
        Set(1, _launchLevel * 0.8f, 0.6f + 1.5f * share);
        Set(2, _brakeLevel * Mathf.Min(1f, share * 1.6f) * 0.7f, 0.8f + 0.5f * share);
    }

    private void Set(int i, float gain, float pitch)
    {
        var p = _players[i];
        if (gain < 0.004f)
        {
            if (p.Playing) p.Stop();
            _shown[i] = Vector2.Zero;
            return;
        }
        if (!p.Playing) p.Play();
        if (Mathf.Abs(gain - _shown[i].X) < 0.01f && Mathf.Abs(pitch - _shown[i].Y) < 0.01f) return;
        _shown[i] = new Vector2(gain, pitch);
        p.VolumeDb = Mathf.LinearToDb(gain) + 2f;
        p.PitchScale = pitch;
    }
}
