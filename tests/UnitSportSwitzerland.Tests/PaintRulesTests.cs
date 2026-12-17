using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The paint arena's dive and charge rules (#2408 tuning, src/PaintArena/PaintRules.cs, linked in).</summary>
public class PaintRulesTests
{
    private static PaintGrid Yard() => new(new ArenaLayout(
    [
        new ArenaBox(new Vector3(0, -0.5f, 0), new Vector3(20, 1, 20), Faces: ArenaFaces.PosY),
    ], [], [], new Aabb()).Panels);

    private static void Disc(PaintGrid g, float x, float z, float r, PaintTeam t = PaintTeam.A) => g.Apply(Splat.At(new Vector3(x, 0, z), r, t, 1));

    [Fact]
    public void A_lone_cell_is_not_enough_and_a_puddle_is()
    {
        var g = Yard();
        Assert.Equal(0f, PaintDiveRules.OwnFraction(g, new Vector3(0.125f, 0, 0.125f), PaintTeam.A));
        Disc(g, 0.125f, 0.125f, 0.14f);   // about one cell
        float one = PaintDiveRules.OwnFraction(g, new Vector3(0.125f, 0, 0.125f), PaintTeam.A);
        Assert.InRange(one, 0.01f, PaintTuning.DiveEnterFraction - 0.05f);
        Disc(g, 5.125f, 5.125f, 1.2f);
        Assert.Equal(1f, PaintDiveRules.OwnFraction(g, new Vector3(5.125f, 0, 5.125f), PaintTeam.A));
    }

    [Fact]
    public void The_fraction_ignores_the_other_teams_paint_and_is_a_pure_function_of_the_grid()
    {
        var g = Yard();
        Disc(g, 2.125f, 2.125f, 1.2f, PaintTeam.B);
        Assert.Equal(0f, PaintDiveRules.OwnFraction(g, new Vector3(2.125f, 0, 2.125f), PaintTeam.A));
        Assert.Equal(1f, PaintDiveRules.OwnFraction(g, new Vector3(2.125f, 0, 2.125f), PaintTeam.B));
        Assert.Equal(PaintDiveRules.OwnFraction(g, new Vector3(2f, 0, 2f), PaintTeam.B), PaintDiveRules.OwnFraction(g, new Vector3(2f, 0, 2f), PaintTeam.B));
    }

    [Fact]
    public void Going_under_needs_more_paint_than_staying_under()
    {
        var s = new PaintDiveState();
        float between = (PaintTuning.DiveEnterFraction + PaintTuning.DiveStayFraction) / 2f;
        Assert.Equal(PaintDiveEvent.Refused, PaintDiveRules.Step(ref s, between, true, 0.016f));
        Assert.False(s.Submerged);
        Assert.Equal(PaintDiveEvent.Entered, PaintDiveRules.Step(ref s, PaintTuning.DiveEnterFraction, true, 0.016f));
        // once under, the middle share holds it for as long as it likes
        for (int i = 0; i < 300; i++) Assert.Equal(PaintDiveEvent.None, PaintDiveRules.Step(ref s, between, true, 0.016f));
        Assert.True(s.Submerged);
    }

    [Fact]
    public void Under_the_stay_share_the_dive_lets_go_only_after_the_grace_and_a_gap_shorter_than_it_is_forgiven()
    {
        var s = new PaintDiveState();
        PaintDiveRules.Step(ref s, 1f, true, 0.016f);
        float t = 0f;
        // a gap in the paint shorter than the grace: still under
        while (t < PaintTuning.DiveGraceSeconds * 0.8f) { PaintDiveRules.Step(ref s, 0f, true, 0.016f); t += 0.016f; }
        Assert.True(s.Submerged);
        PaintDiveRules.Step(ref s, 1f, true, 0.016f);   // paint again: the grace is full again
        t = 0f;
        var ev = PaintDiveEvent.None;
        while (s.Submerged && t < 2f) { ev = PaintDiveRules.Step(ref s, 0f, true, 0.016f); t += 0.016f; }
        Assert.Equal(PaintDiveEvent.Left, ev);
        Assert.InRange(t, PaintTuning.DiveGraceSeconds - 0.03f, PaintTuning.DiveGraceSeconds + 0.03f);
    }

    [Fact]
    public void Letting_go_of_the_key_surfaces_at_once_and_the_speed_eases_both_ways_without_a_step()
    {
        var s = new PaintDiveState();
        PaintDiveRules.Step(ref s, 1f, true, 0.016f);
        float last = s.Blend;
        for (int i = 0; i < 40; i++)
        {
            PaintDiveRules.Step(ref s, 1f, true, 0.016f);
            Assert.InRange(s.Blend - last, 0f, 0.016f / PaintTuning.DiveBlendSeconds + 1e-4f);
            last = s.Blend;
        }
        Assert.Equal(1f, s.Blend);
        Assert.Equal(PaintDiveEvent.Left, PaintDiveRules.Step(ref s, 1f, false, 0.016f));
        Assert.False(s.Submerged);
        Assert.True(s.Blend < 1f && s.Blend > 0f);
        Assert.Equal(PaintTuning.SwimSpeed, PaintDiveRules.SpeedCap(1f));
        Assert.Equal(PaintTuning.MarmotBareSpeed, PaintDiveRules.SpeedCap(0f));
    }

    [Fact]
    public void A_charge_fills_in_the_tuned_time_and_a_release_fires_or_fizzles()
    {
        float c = 0f;
        float t = 0f;
        while (c < 1f) { Assert.Equal(PaintChargeEvent.Charging, PaintCharge.Step(ref c, true, 0.01f)); t += 0.01f; }
        Assert.InRange(t, PaintTuning.ChargeSeconds - 0.02f, PaintTuning.ChargeSeconds + 0.02f);
        Assert.Equal(PaintChargeEvent.Fire, PaintCharge.Step(ref c, false, 0.01f));
        c = PaintTuning.ChargeMin * 0.9f;
        Assert.Equal(PaintChargeEvent.Fizzle, PaintCharge.Step(ref c, false, 0.01f));
        c = 0f;
        Assert.Equal(PaintChargeEvent.None, PaintCharge.Step(ref c, false, 0.01f));
    }

    [Fact]
    public void A_charged_shot_hurts_by_its_charge_never_takes_a_whole_bar_and_costs_its_share_of_the_tank()
    {
        Assert.Equal(PaintTuning.ChargeDamageMin, PaintCharge.Damage(PaintTuning.ChargeMin), 3);
        Assert.Equal(PaintTuning.ChargeDamageMax, PaintCharge.Damage(1f), 3);
        Assert.True(PaintCharge.Damage(1f) < PaintTuning.HealthMax, "never a one-hit splat at full health");
        Assert.True(2 * PaintCharge.Damage(1f) >= PaintTuning.HealthMax, "two full charges are the floor");
        Assert.True(PaintCharge.Damage(0.6f) > PaintCharge.Damage(0.4f));
        Assert.Equal(PaintTuning.TankMax * PaintTuning.ChargeTankShare, PaintCharge.TankCost(1f), 3);
        var v = new PaintVitals();
        Assert.True(v.TryFireCharged(1f));
        Assert.Equal(PaintTuning.TankMax * (1f - PaintTuning.ChargeTankShare), v.Tank, 3);
        Assert.False(v.TryFireCharged(PaintTuning.ChargeMin * 0.5f), "too little a charge is no shot");
        v.Drain(1000f);
        Assert.False(v.TryFireCharged(1f), "an empty tank fires nothing");
        Assert.Equal(0f, v.Tank);
    }

    [Fact]
    public void A_charged_shot_is_bigger_faster_and_reaches_further_than_a_plain_one()
    {
        Assert.True(PaintCharge.Speed(1f) > PaintTuning.ShotSpeed);
        Assert.True(PaintCharge.FloatTime(1f) > PaintTuning.ShotFloatTime);
        Assert.True(PaintCharge.SplashRadius(1f) > PaintTuning.ImpactRadius * 2f);
        Assert.True(PaintCharge.DripRadius(1f) > PaintTuning.DripRadius);
    }

    [Theory]
    [InlineData(-50f)]
    [InlineData(0f)]
    [InlineData(50f)]
    public void The_two_sockets_stay_a_fixed_distance_apart_along_the_barrel_and_in_reach_of_both_shoulders(float deg)
    {
        float pitch = deg * MathF.PI / 180f;
        var (grip, fore) = PaintGrip.Sockets(pitch);
        Assert.Equal(PaintTuning.MarkerSocketGap, grip.DistanceTo(fore), 3);
        // the barrel runs along the aim: up for a positive pitch
        Assert.Equal(MathF.Sin(pitch), (fore - grip).Normalized().Y, 3);
        // shoulders are at about (+-0.175, 1.43, 0); an arm and a closed fist reach about 0.6 m
        Assert.True(grip.DistanceTo(new Vector3(0.175f, 1.43f, 0f)) < 0.5f);
        Assert.True(fore.DistanceTo(new Vector3(-0.175f, 1.43f, 0f)) < 0.58f);
    }

    [Fact]
    public void The_marker_stops_following_the_view_past_its_tilt_limit()
    {
        Assert.Equal(PaintGrip.Tilt(1.4f), PaintTuning.MarkerTiltMax);
        Assert.Equal(PaintGrip.Tilt(-1.4f), -PaintTuning.MarkerTiltMax);
        Assert.Equal(0.3f, PaintGrip.Tilt(0.3f));
    }
    [Fact]
    public void The_vr_controllers_make_the_markers_intent()
    {
        var none = PaintVrKeys.Read(Vector2.Zero, 0f, 0f, false, 0f, 0f, false);
        Assert.False(none.Fire || none.Dive || none.Charge || none.Jump);
        Assert.True(PaintVrKeys.Read(Vector2.Zero, 0f, 0f, false, 0f, 0.9f, false).Fire);      // right trigger fires
        Assert.True(PaintVrKeys.Read(Vector2.Zero, 0f, 0f, false, 0.9f, 0f, false).Dive);      // left trigger dives
        Assert.False(PaintVrKeys.Read(Vector2.Zero, 0f, 0f, false, 0.9f, 0f, false).Fire);
        Assert.True(PaintVrKeys.Read(Vector2.Zero, 0f, 0f, false, 0f, 0f, true).Charge);       // B charges
        Assert.False(PaintVrKeys.Read(Vector2.Zero, 0f, 0f, false, 0.3f, 0.3f, false).Dive);   // a light touch is nothing
    }

    // ---- shooting with the dive key held (#2408) ---------------------------------------------------------------

    private const float Dt = 1f / 60f;

    private static PaintShootDiveOut Tick(ref PaintShootDiveState s, bool dive, bool fire, bool charge = false, bool tank = true, int n = 1)
    {
        var o = default(PaintShootDiveOut);
        for (int i = 0; i < n; i++) o = PaintShootDive.Step(ref s, dive, fire, charge, tank, Dt);
        return o;
    }

    [Fact]
    public void Without_a_trigger_the_dive_key_is_the_dive()
    {
        var s = default(PaintShootDiveState);
        Assert.True(Tick(ref s, true, false).Dive);
        Assert.False(Tick(ref s, false, false).Dive);
    }

    [Fact]
    public void Holding_fire_in_the_paint_pops_out_and_keeps_firing_then_goes_back_under_after_the_release()
    {
        var s = default(PaintShootDiveState);
        Tick(ref s, true, false, n: 10);
        var o = Tick(ref s, true, true, n: 30);
        Assert.False(o.Dive);
        Assert.True(o.Fire);
        o = Tick(ref s, true, false);
        Assert.False(o.Dive);   // stays up a moment after the last shot
        Tick(ref s, true, false, n: (int)(PaintTuning.ShootStayUp / Dt) - 3);
        Assert.False(Tick(ref s, true, false).Dive);
        Assert.True(Tick(ref s, true, false, n: 6).Dive);
    }

    [Fact]
    public void A_tap_of_fire_still_owes_its_shot_and_does_not_flicker()
    {
        var s = default(PaintShootDiveState);
        Tick(ref s, true, false, n: 5);
        Assert.True(Tick(ref s, true, true).Fire);
        var o = Tick(ref s, true, false);   // released before the shot was ready
        Assert.True(o.Fire);
        Assert.False(o.Dive);
        s.Pending = false;   // the caller shot it
        Assert.False(Tick(ref s, true, false).Fire);
        int upTicks = 0;
        while (!Tick(ref s, true, false).Dive && upTicks < 100) upTicks++;
        Assert.InRange(upTicks * Dt, PaintTuning.ShootStayUp - 0.05f, PaintTuning.ShootStayUp + 0.05f);
    }

    [Fact]
    public void A_charge_started_with_dive_held_fills_standing_and_its_release_gets_out_before_the_dive()
    {
        var s = default(PaintShootDiveState);
        Tick(ref s, true, false, n: 5);
        var o = Tick(ref s, true, false, charge: true, n: 40);
        Assert.False(o.Dive);
        Assert.True(o.Charge);
        o = Tick(ref s, true, false);   // the release tick: still up, so the shot leaves
        Assert.False(o.Dive);
    }

    [Fact]
    public void A_dive_pressed_after_the_trigger_went_down_is_a_plain_dive_that_cancels_a_charge()
    {
        var s = default(PaintShootDiveState);
        Tick(ref s, false, false, charge: true, n: 20);
        var o = Tick(ref s, true, false, charge: true);
        Assert.True(o.Dive);
        Assert.True(o.Charge);   // the body then cancels it (it is diving)
    }

    [Fact]
    public void An_empty_tank_does_not_pop()
    {
        var s = default(PaintShootDiveState);
        Tick(ref s, true, false, n: 5);
        var o = Tick(ref s, true, true, tank: false);
        Assert.True(o.Empty);
        Assert.True(o.Dive);
        Assert.False(o.Fire);
        Assert.False(Tick(ref s, true, true, tank: false).Empty);   // the cue is once
    }

    [Fact]
    public void A_tank_that_runs_dry_while_up_goes_back_under_and_stays_locked_until_the_trigger_is_pressed_afresh()
    {
        var s = default(PaintShootDiveState);
        Tick(ref s, true, false, n: 5);
        Assert.False(Tick(ref s, true, true, n: 20).Dive);
        var o = Tick(ref s, true, true, tank: false);
        Assert.True(o.Dive);
        Assert.True(o.Empty);
        // refilled under the paint, the trigger still held: no oscillation
        for (int i = 0; i < 120; i++)
        {
            o = Tick(ref s, true, true);
            Assert.True(o.Dive);
            Assert.False(o.Fire);
        }
        // let go: back under for good (no stay-up from the last shot), then a fresh press pops again
        Assert.True(Tick(ref s, true, false).Dive);
        Assert.False(Tick(ref s, true, true).Dive);
    }
}
