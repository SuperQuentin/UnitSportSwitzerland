using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The paint arena's player rules (#2408, linked in): vitals, damage by distance, shot arcs.</summary>
public class PaintPlayTests
{
    [Fact]
    public void Tank_runs_dry_one_shot_at_a_time_and_refuses_when_empty()
    {
        var v = new PaintVitals();
        int shots = 0;
        while (v.TryFire()) shots++;
        Assert.Equal((int)(PaintTuning.TankMax / PaintTuning.TankPerShot), shots);
        Assert.False(v.TryFire());
    }

    [Fact]
    public void Enemy_paint_hurts_to_a_floor_and_a_hit_splats_at_zero()
    {
        var v = new PaintVitals();
        for (int i = 0; i < 600; i++) v.Tick(0.05f, onEnemyPaint: true, swimming: false, firing: false);
        Assert.Equal(PaintTuning.HealthFloorInEnemyPaint, v.Health, 1);
        Assert.False(v.Hit(10f) && v.Health > 0f);
        Assert.True(v.Hit(100f));
        Assert.False(v.Alive);
        Assert.Equal(1, v.Splats);
    }

    [Fact]
    public void A_splatted_player_respawns_after_the_countdown_protected()
    {
        var v = new PaintVitals();
        v.Hit(200f);
        bool back = false;
        for (int i = 0; i < 200 && !back; i++) back = v.Tick(0.05f, false, false, false);
        Assert.True(back);
        v.Respawn();
        Assert.True(v.Alive);
        Assert.True(v.Protected > 0f);
        Assert.False(v.Hit(100f));
    }

    [Fact]
    public void Damage_falls_with_distance_and_a_shot_arc_drops_after_its_reach()
    {
        Assert.Equal(PaintTuning.DamageNear, PaintBallistics.DamageAt(1f), 3);
        Assert.Equal(PaintTuning.DamageFar, PaintBallistics.DamageAt(30f), 3);
        var pos = Vector3.Zero;
        var vel = Vector3.Forward * PaintTuning.ShotSpeed;
        float age = 0f, dt = 1f / 60f, atReach = 0f;
        for (int i = 0; i < 200 && pos.Y > -20f; i++)
        {
            PaintBallistics.Step(ref pos, ref vel, age, dt);
            age += dt;
            if (atReach == 0f && -pos.Z >= 12f) atReach = pos.Y;
        }
        Assert.True(atReach > -1f, $"still flying near level at 12 m ({atReach})");
        Assert.True(pos.Y < -5f, "then it falls steeply");
    }

    [Theory]
    [InlineData(4f, 1.2f)]
    [InlineData(10f, -0.5f)]
    [InlineData(15f, 0.8f)]
    [InlineData(20f, 1.0f)]
    public void A_solved_launch_passes_through_the_crosshair_point(float run, float rise)
    {
        var from = new Vector3(0.3f, 1.25f, 0f);
        var target = from + new Vector3(0.4f, rise, -run);
        float dt = 1f / 60f;
        var dir = PaintBallistics.SolveLaunch(from, target, PaintTuning.ShotSpeed, PaintTuning.ShotFloatTime, dt);
        var pos = from;
        var vel = dir * PaintTuning.ShotSpeed;
        float age = 0f, best = float.MaxValue;
        for (int i = 0; i < 120; i++)
        {
            var prev = pos;
            PaintBallistics.Step(ref pos, ref vel, age, dt);
            age += dt;
            var ab = pos - prev;
            float t = Math.Clamp((target - prev).Dot(ab) / ab.LengthSquared(), 0f, 1f);
            best = Math.Min(best, (prev + ab * t - target).Length());
        }
        Assert.True(best < 0.05f, $"the arc comes within {best} m of the point {run} m away");
    }
}
