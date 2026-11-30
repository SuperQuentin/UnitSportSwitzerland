using Godot;

namespace UnitSport.Player;

/// <summary>The driver's protection and vigilance state (#71), for the cab's lamps and the HUD.</summary>
[Flags]
public enum TrainAlarm : byte
{
    None = 0,
    /// <summary>The deadman wants an answer (lamp, 30 s without one).</summary>
    DeadmanLamp = 1,
    /// <summary>The deadman's buzzer (34 s).</summary>
    DeadmanBuzzer = 2,
    /// <summary>The deadman braked the train (37 s): emergency until it stands and the lever is in braking.</summary>
    DeadmanTripped = 4,
    /// <summary>5 km/h over the limit: the protection's warning.</summary>
    Overspeed = 8,
    /// <summary>10 km/h over: the protection brakes to the limit.</summary>
    Intervention = 16,
}

/// <summary>The warning lamps on a cab's desk (#2135); each flag is a lamp, in the order the cab builds them.</summary>
[System.Flags]
public enum CabLamp : byte
{
    None = 0,
    /// <summary>Yellow: the deadman wants an answer, or it braked the train.</summary>
    Deadman = 1,
    /// <summary>Red: the speed protection warns (+5 km/h) or brakes (+10).</summary>
    Protection = 2,
    /// <summary>Green: the doors are not shut.</summary>
    Doors = 4,
    /// <summary>Red: emergency braking.</summary>
    Emergency = 8,
}

/// <summary>
/// What a cab's dials and lamps show (#2135), pure: the speed and the line's limit now (km/h; a limit of 0 hides its mark),
/// the brake cylinders' and the main brake pipe's pressures (bar) and the lamps.
/// </summary>
public readonly record struct CabReading(float SpeedKmh, float LimitKmh, float CylinderBar, float PipeBar, CabLamp Lamps)
{
    /// <summary>The cylinders at a full service application (bar), the main pipe released and its drop at a full service.</summary>
    public const float CylinderFullBar = 3.8f, PipeReleasedBar = 5f, PipeServiceDrop = 1.5f;

    /// <summary>The cylinders' pressure for <see cref="TrainDynamics.Cylinder"/> (a share of a full service).</summary>
    public static float CylinderBarOf(float cylinder) => Mathf.Clamp(cylinder, 0f, 1f) * CylinderFullBar;

    /// <summary>
    /// The main pipe, derived from the cylinders: 5 bar released, down to 3.5 as they fill to a full service (the distributor
    /// valves answer the pipe's drop), vented to 0 in emergency.
    /// </summary>
    public static float PipeBarOf(float cylinder, bool emergency) =>
        emergency ? 0f : PipeReleasedBar - PipeServiceDrop * Mathf.Clamp(cylinder, 0f, 1f);

    public static CabLamp LampsOf(TrainAlarm alarm, bool emergency, bool doorsOpen)
    {
        var lamps = CabLamp.None;
        if ((alarm & (TrainAlarm.DeadmanLamp | TrainAlarm.DeadmanTripped)) != 0) lamps |= CabLamp.Deadman;
        if ((alarm & (TrainAlarm.Overspeed | TrainAlarm.Intervention)) != 0) lamps |= CabLamp.Protection;
        if (doorsOpen) lamps |= CabLamp.Doors;
        if (emergency) lamps |= CabLamp.Emergency;
        return lamps;
    }

    /// <summary>The driver's own cab: the train's dynamics, the limit it holds now (m/s) and its doors (0 shut .. 1 open).</summary>
    public static CabReading Of(TrainDynamics d, float limit, float doors) => new(
        Mathf.Abs(d.Speed) * 3.6f, limit * 3.6f, CylinderBarOf(d.Cylinder), PipeBarOf(d.Cylinder, d.Emergency),
        LampsOf(d.Alarm, d.Emergency, doors > 0.001f));

    /// <summary>
    /// A remote copy's cab, from what its pose carries (the lever, the doors, the alarms) and the speed it is drawn at: the
    /// cylinders at the lever's brake notch (no lag), the protection's full service or emergency once the deadman tripped; no
    /// limit mark (the line's limit is not sent).
    /// </summary>
    public static CabReading Remote(float lever, float doors, TrainAlarm alarm, float speedKmh)
    {
        bool emergency = (alarm & TrainAlarm.DeadmanTripped) != 0;
        float share = emergency || (alarm & TrainAlarm.Intervention) != 0 ? 1f
            : lever < 0f ? Mathf.Round(-lever * TrainDynamics.BrakeNotches) / TrainDynamics.BrakeNotches : 0f;
        return new(Mathf.Abs(speedKmh), 0f, CylinderBarOf(share), PipeBarOf(share, emergency), LampsOf(alarm, emergency, doors > 0.001f));
    }
}

/// <summary>
/// A train's longitudinal dynamics along its track (#71), pure: one speed for the whole train, the master controller's lever
/// (power notches 1-8, brake notches 1-7, emergency), traction from the consist's starting force and power
/// (<c>min(F0, P/v)</c>) capped by adhesion on its powered axles (the rack's pinions on a rack: no cap), the electric brake and
/// the air brake building up with its delay (passenger or goods setting), rolling and air resistance, the gradient under each
/// car, a Sifa-like deadman and a ZUB-like speed protection. The caller gives the gradient force and the limit; this gives the
/// speed.
/// </summary>
public sealed class TrainDynamics
{
    public const int PowerNotches = 8, BrakeNotches = 7;
    public const float Gravity = 9.81f;
    /// <summary>Wheel-rail adhesion on dry rail (a share of the powered axles' load).</summary>
    public const float Adhesion = 0.33f;
    /// <summary>Deadman times (s): lamp, buzzer, brake.</summary>
    public const float DeadmanLampAt = 30f, DeadmanBuzzerAt = 34f, DeadmanBrakeAt = 37f;
    /// <summary>Protection margins over the limit (m/s): warning, intervention.</summary>
    public const float WarnOver = 5f / 3.6f, BrakeOver = 10f / 3.6f;
    /// <summary>Emergency braking against the full service brake.</summary>
    public const float EmergencyFactor = 1.35f;

    private readonly ConsistSpec _consist;

    /// <summary>Mass as it runs (kg), the powered axles' share of it (kg), and the air-drag area (m²).</summary>
    public readonly float Mass, PoweredMass, DragArea;

    /// <summary>Speed along the track (m/s), + the way the cab at the head faces.</summary>
    public float Speed;

    /// <summary>The controller lever: +1 full power, 0 neutral, -1 the seventh brake notch; <see cref="Emergency"/> is past it.</summary>
    public float Lever;
    public bool Emergency;

    /// <summary>The reverser: +1 forward, -1 back, 0 neutral (no traction).</summary>
    public int Reverser = 1;

    /// <summary>The air brake cylinders' share of a full service application (it lags the lever).</summary>
    public float Cylinder;

    /// <summary>Seconds since the deadman was last answered (moving only).</summary>
    public float SinceAnswer;
    public TrainAlarm Alarm;

    /// <summary>The last step's forces (N): traction (signed along the track), braking, resistance, gradient; for the HUD and checks.</summary>
    public float Traction, Braking, Resistance, GradeForce;

    public TrainDynamics(ConsistSpec consist)
    {
        _consist = consist;
        float mass = 0f, powered = 0f;
        foreach (var s in consist.Slots)
        {
            var v = RollingStock.Vehicles[s.Vehicle];
            mass += v.MassT * 1000f;
            powered += v.MassT * 1000f * v.Powered;
        }
        Mass = mass;
        PoweredMass = powered;
        DragArea = 9f + 1.2f * consist.Slots.Length;
    }

    /// <summary>The power notch (1-8), the brake notch (-1..-7), 0 neutral: the lever quantised as the cab shows it.</summary>
    public int Notch => Lever >= 0f ? Mathf.RoundToInt(Lever * PowerNotches) : -Mathf.RoundToInt(-Lever * BrakeNotches);

    /// <summary>
    /// One step. <paramref name="leverRate"/> moves the lever (per s, +: toward power), <paramref name="emergency"/> throws it into
    /// emergency, <paramref name="answer"/> is the deadman's answer (any control the driver works counts), <paramref name="grade"/>
    /// the gravity force along the track (N, + pushing toward the head), <paramref name="limit"/> the line's limit here (m/s), and
    /// <paramref name="onRack"/> whether the train is on a rack.
    /// </summary>
    public void Step(float dt, float leverRate, bool emergency, bool answer, float grade, float limit, bool onRack)
    {
        if (leverRate != 0f) Lever = Mathf.Clamp(Lever + leverRate * dt, -1f, 1f);
        if (emergency) Emergency = true;
        // out of emergency: the lever back in neutral or power, and standing still
        if (Emergency && Mathf.Abs(Speed) < 0.1f && Lever >= 0f && !emergency && (Alarm & TrainAlarm.DeadmanTripped) == 0) Emergency = false;

        // the deadman (Sifa): any working of the controls answers it; only while moving
        if (answer || leverRate != 0f || emergency) SinceAnswer = 0f;
        else if (Mathf.Abs(Speed) > 0.5f) SinceAnswer += dt;
        var alarm = TrainAlarm.None;
        if (SinceAnswer >= DeadmanLampAt) alarm |= TrainAlarm.DeadmanLamp;
        if (SinceAnswer >= DeadmanBuzzerAt) alarm |= TrainAlarm.DeadmanBuzzer;
        bool tripped = (Alarm & TrainAlarm.DeadmanTripped) != 0;
        if (SinceAnswer >= DeadmanBrakeAt) { tripped = true; Emergency = true; }
        // a tripped deadman lets go once the train stands with the lever in braking
        if (tripped && Mathf.Abs(Speed) < 0.1f && Lever < 0f) { tripped = false; SinceAnswer = 0f; }
        if (tripped) alarm |= TrainAlarm.DeadmanTripped;

        // the speed protection (ZUB-like): a warning past +5 km/h, braking to the limit past +10
        float lim = onRack && _consist.RackKmh > 0f ? Mathf.Min(limit, _consist.RackKmh / 3.6f) : limit;
        lim = Mathf.Min(lim, _consist.TopKmh / 3.6f);
        float v = Mathf.Abs(Speed);
        bool intervening = (Alarm & TrainAlarm.Intervention) != 0;
        if (v > lim + BrakeOver) intervening = true;
        else if (v <= lim) intervening = false;
        if (v > lim + WarnOver) alarm |= TrainAlarm.Overspeed;
        if (intervening) alarm |= TrainAlarm.Intervention;
        Alarm = alarm;

        // traction: power notches, the reverser's way, none while braking or in emergency
        float powerShare = Lever > 0f && !Emergency && !intervening ? Mathf.Round(Lever * PowerNotches) / PowerNotches : 0f;
        bool rack = onRack && _consist.RackForceKn > 0f;
        float f0 = (rack ? _consist.RackForceKn : _consist.StartForceKn) * 1000f;
        float pull = Mathf.Min(f0, _consist.PowerKw * 1000f / Mathf.Max(v, 0.5f));
        if (!rack) pull = Mathf.Min(pull, Adhesion * PoweredMass * Gravity);
        Traction = powerShare * pull * Reverser;

        // braking: the brake notch, the protection's full service, or emergency; air lags, the electric brake is at once
        float brakeShare = Emergency ? EmergencyFactor : intervening ? 1f : Lever < 0f ? Mathf.Round(-Lever * BrakeNotches) / BrakeNotches : 0f;
        float airTarget = Mathf.Min(1f, brakeShare);
        float apply = _consist.GoodsBrake ? 6f : 1.5f, release = _consist.GoodsBrake ? 12f : 3f;
        float rate = (airTarget > Cylinder ? 1f / apply : 1f / release) * (Emergency ? 2f : 1f);
        Cylinder = Mathf.MoveToward(Cylinder, airTarget, rate * dt);
        float electric = v > 1.5f && _consist.ElectricBrakeKn > 0f && !Emergency
            ? Mathf.Min(brakeShare * _consist.BrakeDecel * Mass, Mathf.Min(_consist.ElectricBrakeKn * 1000f, _consist.PowerKw * 1000f / v))
            : 0f;
        float air = Cylinder * _consist.BrakeDecel * Mass * (Emergency ? EmergencyFactor : 1f);
        Braking = Mathf.Max(air, electric);

        // resistance: rolling (2 N/kN) and air
        Resistance = Mass * Gravity * 0.002f + 0.5f * 1.2f * DragArea * 0.8f * v * v;
        GradeForce = grade;

        // integrate: the forces that only oppose motion cannot reverse it
        float drive = Traction + grade;
        float oppose = Braking + Resistance;
        float accel = drive / Mass;
        float next = Speed + accel * dt;
        float stop = oppose / Mass * dt;
        if (Mathf.Abs(next) <= stop && Mathf.Abs(drive) <= oppose) next = 0f;   // held by its brakes and resistance
        else next -= Mathf.Sign(next) * stop;
        Speed = next;
    }

    /// <summary>The distance to stop from <paramref name="speed"/> at the full service brake, the air's build-up included (m).</summary>
    public float StopDistance(float speed)
    {
        float apply = _consist.GoodsBrake ? 6f : 1.5f;
        // half the build-up time at the initial speed, then the full deceleration
        return speed * apply * 0.5f + speed * speed / (2f * _consist.BrakeDecel);
    }
}
