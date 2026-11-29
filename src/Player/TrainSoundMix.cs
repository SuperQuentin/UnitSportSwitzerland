using Godot;

namespace UnitSport.Player;

/// <summary>
/// What a driven train's sounds are told each frame (#2135): the owner's from its <see cref="TrainDynamics"/>, a remote
/// copy's from the pose its owner publishes (<see cref="Train.WritePose"/>), so both hear the same train.
/// </summary>
/// <param name="Horn">The horn held.</param>
/// <param name="Speed">Speed along the track, m/s (either way).</param>
/// <param name="Power">The power notch's share (0..1): what the traction motors are asked.</param>
/// <param name="Brake">The brake notch's share (0..1), the lever in braking.</param>
/// <param name="Emergency">The emergency brake (the button, the deadman or the protection's).</param>
/// <param name="Doors">The doors, 0 shut, 1 open.</param>
/// <param name="Buzzer">The deadman's buzzer (<see cref="TrainAlarm.DeadmanBuzzer"/>).</param>
/// <param name="ElectricBrake">The consist brakes on its motors too: they whine under the brake at speed.</param>
/// <param name="GoodsBrake">The air brake's goods setting: slower to apply and release.</param>
public readonly record struct TrainSoundCue(bool Horn, float Speed, float Power, float Brake, bool Emergency, float Doors,
    bool Buzzer, bool ElectricBrake, bool GoodsBrake)
{
    /// <summary>
    /// The cue from what the pose carries, the same on the owner and a remote copy: the lever quantised to its notch as
    /// <see cref="TrainDynamics"/> reads it, the protection's intervention as the full service brake, the buzzer's bit.
    /// </summary>
    public static TrainSoundCue From(float lever, TrainAlarm alarm, bool emergency, bool horn, float speed, float doors, ConsistSpec spec)
    {
        bool intervening = (alarm & TrainAlarm.Intervention) != 0;
        float power = lever > 0f && !emergency && !intervening ? Mathf.Round(lever * TrainDynamics.PowerNotches) / TrainDynamics.PowerNotches : 0f;
        float brake = intervening ? 1f : lever < 0f ? Mathf.Round(-lever * TrainDynamics.BrakeNotches) / TrainDynamics.BrakeNotches : 0f;
        return new TrainSoundCue(horn, speed, power, brake, emergency, doors, (alarm & TrainAlarm.DeadmanBuzzer) != 0,
            spec.ElectricBrakeKn > 0f, spec.GoodsBrake);
    }
}

/// <summary>
/// A driven train's sound levels (#2135), pure (tier 0 <c>TrainSoundTests</c>): stepped once a frame with a
/// <see cref="TrainSoundCue"/>, it gives each loop's gain (linear, 0..1) and pitch and counts the doors' thumps; the cab's
/// <c>Avatar.TrainCabSounds</c> sets its players from them, only on change. No allocation.
/// <list type="bullet">
/// <item>The horn: a Makrofon-type two-tone horn at UIC 644 / EN 15153-2's pair, 660 Hz high and 370 Hz low. Held, it sounds
/// the high tone first, then the low one until let go: a tap is the high tone alone. 50 ms up, 120 ms away.</item>
/// <item>The traction motors' inverter whine: under power as loud as the notch, quieter coasting, under the electric brake at
/// speed too; its pitch climbs with the speed.</item>
/// <item>The air brake: the cylinders follow the brake asked for with <see cref="TrainDynamics"/>' lags; the air hisses while
/// they fill (the brake pipe venting, low) or empty (releasing, bright), harder in emergency.</item>
/// <item>The brake squeal: under the brake below 25 km/h, swelling as the train slows, gone at a stand.</item>
/// <item>The doors: the warning beeps while they close, their slide while they move, a thump when they shut home.</item>
/// <item>The deadman's buzzer while it sounds.</item>
/// </list>
/// </summary>
public sealed class TrainSoundMix
{
    public const float HornHighHz = 660f, HornLowHz = 370f;
    /// <summary>How long the high tone sounds before the low one takes over (s), and the crossfade between them.</summary>
    public const float HornHighFor = 0.45f, HornSwap = 0.04f;
    public const float HornAttack = 0.05f, HornRelease = 0.12f;
    /// <summary>The brake squeals below this speed (m/s, 25 km/h).</summary>
    public const float SquealBelow = 7f;

    public float HornHigh, HornLow, HornPitch = 1f;
    public float Motor, MotorPitch = 1f;
    public float Air, AirPitch = 1f;
    public float Squeal, SquealPitch = 1f;
    public float Beeps, Slide;
    public float Buzzer;
    /// <summary>The doors' thumps so far: the cab plays one each time it rises.</summary>
    public int Shuts;
    /// <summary>The air brake cylinders' share of a full application (lagging the brake asked for).</summary>
    public float Cylinder;

    private bool _horn;
    private float _hornFor = 10f, _hornHighAtRelease = 1f, _hornReleasedAt;
    private float _doors = -1f, _doorMoving, _doorWay;

    public void Step(float dt, in TrainSoundCue c)
    {
        if (dt <= 0f) return;
        StepHorn(dt, c.Horn);
        float v = Mathf.Abs(c.Speed);

        // the motors: what the notch asks, a murmur coasting, the electric brake's whine at speed
        float motor = c.Power > 0f && !c.Emergency ? 0.35f + 0.65f * c.Power
            : c.ElectricBrake && c.Brake > 0f && v > 1.5f && !c.Emergency ? 0.25f + 0.45f * c.Brake
            : 0.12f * Mathf.SmoothStep(0f, 6f, v);
        Motor = Mathf.MoveToward(Motor, motor, 2.5f * dt);
        MotorPitch = Mathf.Clamp(0.32f + v / 24f, 0.32f, 2.8f);

        // the air brake: the cylinders' lag (TrainDynamics' times), the air heard while they fill or empty
        float target = c.Emergency ? 1f : Mathf.Clamp(c.Brake, 0f, 1f);
        float apply = c.GoodsBrake ? 6f : 1.5f, release = c.GoodsBrake ? 12f : 3f;
        float rate = (target > Cylinder ? 1f / apply : 1f / release) * (c.Emergency ? 2f : 1f);
        float was = Cylinder;
        Cylinder = Mathf.MoveToward(Cylinder, target, rate * dt);
        float flow = Cylinder - was;
        float air = Mathf.Abs(flow) < 1e-6f ? 0f : c.Emergency && flow > 0f ? 1f : flow > 0f ? 0.6f : 0.8f;
        Air = Mathf.MoveToward(Air, air, (air > Air ? 12f : 5f) * dt);
        if (Mathf.Abs(flow) > 1e-6f) AirPitch = c.Emergency && flow > 0f ? 0.7f : flow > 0f ? 0.85f : 1.25f;

        // the squeal: braking hard enough, slow, still moving
        float squeal = Mathf.SmoothStep(0.2f, 0.5f, Cylinder) * (1f - Mathf.SmoothStep(2f, SquealBelow, v)) * Mathf.SmoothStep(0.05f, 0.6f, v);
        Squeal = Mathf.MoveToward(Squeal, squeal, 3f * dt);
        SquealPitch = 0.92f + 0.12f * Mathf.Clamp(v / SquealBelow, 0f, 1f);

        // the doors: moving (held a moment over a remote copy's gaps between updates), which way, shut home
        if (_doors < 0f) _doors = c.Doors;
        float moved = c.Doors - _doors;
        if (Mathf.Abs(moved) > 1e-5f) { _doorMoving = 0.25f; _doorWay = Mathf.Sign(moved); }
        else _doorMoving = Mathf.Max(0f, _doorMoving - dt);
        if (c.Doors <= 0f && _doors > 0f) { Shuts++; _doorMoving = 0f; }
        _doors = c.Doors;
        bool moving = _doorMoving > 0f;
        Beeps = moving && _doorWay < 0f ? 1f : 0f;
        Slide = Mathf.MoveToward(Slide, moving ? 1f : 0f, 8f * dt);

        Buzzer = c.Buzzer ? 1f : 0f;
    }

    private void StepHorn(float dt, bool held)
    {
        if (held != _horn)
        {
            _horn = held;
            if (held) _hornFor = 0f;
            else { _hornHighAtRelease = HighShare(_hornFor); _hornReleasedAt = Envelope(_hornFor); _hornFor = 0f; }
        }
        else _hornFor += dt;
        float gain, high;
        if (_horn)
        {
            gain = Envelope(_hornFor);
            high = HighShare(_hornFor);
            HornPitch = Mathf.Lerp(0.97f, 1f, gain);
        }
        else
        {
            float r = Mathf.Clamp(_hornFor / HornRelease, 0f, 1f);
            gain = _hornReleasedAt * (1f - r) * (1f - r);
            high = _hornHighAtRelease;
            HornPitch = Mathf.Lerp(1f, 0.97f, r);
        }
        HornHigh = gain * high;
        HornLow = gain * (1f - high);
    }

    private static float Envelope(float on)
    {
        float k = Mathf.Clamp(on / HornAttack, 0f, 1f);
        return k * (2f - k);
    }

    /// <summary>The high tone's share of the blast <paramref name="on"/> seconds into it: all of it, then the low one.</summary>
    private static float HighShare(float on) => 1f - Mathf.Clamp((on - HornHighFor) / HornSwap, 0f, 1f);

    /// <summary>The horn is sounding (rising, held or dying away).</summary>
    public bool HornSounding => HornHigh + HornLow > 0.001f;
}
