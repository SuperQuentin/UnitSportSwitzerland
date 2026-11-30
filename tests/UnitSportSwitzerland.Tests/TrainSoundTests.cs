using Godot;
using UnitSport.Player;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// A driven train's sound levels (#2135, <see cref="TrainSoundMix"/>): the two-tone horn's high then low tone and its
/// release, the motors under power and coasting with their pitch, the air brake's hiss and the squeal at low speed, the
/// doors' beeps and thump, the deadman's buzzer, and the cue packed the same on the owner and a remote copy.
/// </summary>
public class TrainSoundTests
{
    private const float Dt = 1f / 60f;
    private static ConsistSpec Flirt => RollingStock.Consists[RollingStock.Flirt];

    private static TrainSoundCue Cue(bool horn = false, float speed = 0f, float power = 0f, float brake = 0f,
        bool emergency = false, float doors = 0f, bool buzzer = false) =>
        new(horn, speed, power, brake, emergency, doors, buzzer, ElectricBrake: true, GoodsBrake: false);

    private static void Run(TrainSoundMix m, float seconds, TrainSoundCue c)
    {
        for (float t = 0f; t < seconds; t += Dt) m.Step(Dt, c);
    }

    [Fact]
    public void The_horn_sounds_high_then_low_while_held_and_dies_away()
    {
        var m = new TrainSoundMix();
        Run(m, 0.2f, Cue(horn: true));
        Assert.True(m.HornHigh > 0.99f, $"high {m.HornHigh}");
        Assert.True(m.HornLow < 0.001f);
        Run(m, 0.5f, Cue(horn: true));
        Assert.True(m.HornLow > 0.99f, $"low {m.HornLow}");
        Assert.True(m.HornHigh < 0.001f);
        Run(m, 0.05f, Cue());
        Assert.True(m.HornLow > 0.05f && m.HornLow < 0.9f, $"dying {m.HornLow}");
        Run(m, 0.2f, Cue());
        Assert.False(m.HornSounding);
        // a tap is the high tone alone
        var tap = new TrainSoundMix();
        Run(tap, 0.15f, Cue(horn: true));
        tap.Step(Dt, Cue());
        Assert.True(tap.HornHigh > 0.3f && tap.HornLow < 0.001f);
        Assert.Equal(660f, TrainSoundMix.HornHighHz);
        Assert.Equal(370f, TrainSoundMix.HornLowHz);
    }

    [Fact]
    public void The_motors_whine_under_power_rising_with_speed_and_are_quiet_coasting()
    {
        var m = new TrainSoundMix();
        Run(m, 1f, Cue(speed: 5f, power: 1f));
        float slow = m.MotorPitch, loud = m.Motor;
        Run(m, 1f, Cue(speed: 40f, power: 1f));
        Assert.True(m.MotorPitch > slow * 2f, $"pitch {slow} -> {m.MotorPitch}");
        Assert.True(loud > 0.9f);
        Run(m, 1f, Cue(speed: 40f));
        Assert.InRange(m.Motor, 0.05f, 0.2f);
        // the electric brake whines at speed, standing it is silent
        Run(m, 1f, Cue(speed: 20f, brake: 0.5f));
        Assert.True(m.Motor > 0.4f);
        Run(m, 1f, Cue());
        Assert.True(m.Motor < 0.001f);
    }

    [Fact]
    public void The_air_hisses_applying_and_releasing_and_the_brake_squeals_slow()
    {
        var m = new TrainSoundMix();
        m.Step(Dt, Cue(speed: 5f, brake: 1f));
        Run(m, 0.2f, Cue(speed: 5f, brake: 1f));
        Assert.True(m.Air > 0.5f, $"applying {m.Air}");
        float applyPitch = m.AirPitch;
        Run(m, 2f, Cue(speed: 4f, brake: 1f));
        Assert.True(m.Air < 0.01f, "full: no more air");
        Assert.True(m.Squeal > 0.3f, $"squeal at 4 m/s {m.Squeal}");
        Run(m, 1f, Cue(speed: 20f, brake: 1f));
        Assert.True(m.Squeal < 0.01f, "fast: no squeal");
        Run(m, 1f, Cue(speed: 0f, brake: 1f));
        Assert.True(m.Squeal < 0.01f, "standing: no squeal");
        Run(m, 0.3f, Cue());
        Assert.True(m.Air > 0.5f && m.AirPitch > applyPitch, $"releasing {m.Air} at {m.AirPitch}");
        Run(m, 4f, Cue());
        Assert.True(m.Air < 0.01f && m.Cylinder < 0.001f);
    }

    [Fact]
    public void The_doors_beep_closing_slide_moving_and_thump_shut()
    {
        var m = new TrainSoundMix();
        float doors = 0f;
        for (int i = 0; i < 150; i++) { doors = Mathf.MoveToward(doors, 1f, 0.5f * Dt); m.Step(Dt, Cue(doors: doors)); }
        Assert.Equal(1f, doors);
        Assert.Equal(0f, m.Beeps);
        bool beeped = false, slid = false;
        for (int i = 0; i < 150; i++)
        {
            doors = Mathf.MoveToward(doors, 0f, 0.5f * Dt);
            m.Step(Dt, Cue(doors: doors));
            beeped |= m.Beeps > 0f;
            slid |= m.Slide > 0.9f;
        }
        Assert.True(beeped && slid);
        Assert.Equal(1, m.Shuts);
        Assert.Equal(0f, m.Beeps);
        Run(m, 0.5f, Cue());
        Assert.True(m.Slide < 0.001f);
    }

    [Fact]
    public void The_deadman_buzzes_and_the_cue_reads_the_lever_as_the_dynamics_do()
    {
        var m = new TrainSoundMix();
        m.Step(Dt, Cue(buzzer: true));
        Assert.Equal(1f, m.Buzzer);
        var c = TrainSoundCue.From(0.5f, TrainAlarm.DeadmanBuzzer, false, true, 10f, 0f, Flirt);
        Assert.True(c.Buzzer && c.Horn);
        Assert.Equal(0.5f, c.Power);
        Assert.Equal(0f, c.Brake);
        var braking = TrainSoundCue.From(-1f, TrainAlarm.None, false, false, 10f, 0f, Flirt);
        Assert.Equal(1f, braking.Brake);
        // the protection's intervention is the full service brake and no power
        var ziv = TrainSoundCue.From(1f, TrainAlarm.Intervention, false, false, 30f, 0f, Flirt);
        Assert.Equal(0f, ziv.Power);
        Assert.Equal(1f, ziv.Brake);
        Assert.True(c.ElectricBrake == Flirt.ElectricBrakeKn > 0f);
    }
}
