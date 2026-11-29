using Godot;
using UnitSport.Player;
using UnitSport.World.Rail;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The driven train's track and dynamics (#71), on the fixture course: the route follows the main and takes the loop when set,
/// grows behind when backing, names its pieces the same way twice; the train accelerates, stops within its braking distance,
/// holds the protection, climbs and is tripped by the deadman.
/// </summary>
public class TrainDrivingTests
{
    private static FixtureTracks Course() => new(Vector3.Zero, new UnitSport.Core.OriginFrame(0, 0, 0));

    private static TrackPath OnCourse(FixtureTracks t, float s = 50f) => new(t, new TrackSpot(new TrackLeg(t.Named["a1"], true), s));

    [Fact]
    public void The_route_keeps_to_the_main_and_takes_the_loop_when_set()
    {
        var t = Course();
        var main = OnCourse(t);
        main.Ensure(400f, 0f);
        Assert.Contains(main.SwitchesAhead(400f), s => s.Role == SwitchRole.Straight);
        main.Advance(400f);   // past the first switch
        Assert.Same(t.Named["a2"], main.Piece);

        var loop = OnCourse(t);
        loop.SetChoice(RouteChoice.Left);
        loop.Ensure(400f, 0f);
        var sw = loop.SwitchesAhead(400f).First();
        Assert.Equal(SwitchRole.Diverging, sw.Role);
        Assert.InRange(sw.DivergingKmh, 20f, 60f);
        loop.Advance(400f);
        Assert.Same(t.Named["loop"], loop.Piece);
        Assert.Equal(RouteChoice.Straight, loop.Choice);   // spent on that switch
        var (p, _, _) = loop.At(0f);
        Assert.InRange(p.X, -FixtureTracks.LoopOffset - 0.1f, -FixtureTracks.LoopOffset + 0.1f);
        // the loop and the main between the same two switches are different pieces
        Assert.NotEqual(t.Named["loop"].Id, t.Named["a2"].Id);
    }

    [Fact]
    public void Round_the_oval_and_back_again()
    {
        var t = Course();
        var path = OnCourse(t, 10f);
        float lap = 0f;
        foreach (var name in new[] { "a1", "a2", "a3", "c1", "b1", "b2", "c2" }) lap += t.Named[name].Length;
        float moved = 0f;
        for (int i = 0; i < 400; i++) { moved += path.Advance(lap / 400f); path.Trim(500f, 300f); }
        Assert.Equal(lap, moved, 0);
        Assert.Same(t.Named["a1"], path.Piece);
        Assert.Equal(10f, path.Arc, 1);
        // backing over the start of the oval grows the route behind
        Assert.Equal(-200f, path.Advance(-200f), 1);
        Assert.Same(t.Named["c2"], path.Piece);
        // the cars behind the head: 150 m back lies on the route
        path.Ensure(100f, 150f);
        var (rear, dir, _) = path.At(150f);
        Assert.True(rear.DistanceTo(path.At(0f).Pos) > 100f);
        Assert.Equal(1f, dir.Length(), 3);
    }

    [Fact]
    public void The_limit_ahead_is_a_braking_curve_and_the_zone_holds_the_whole_train()
    {
        var t = Course();
        var path = OnCourse(t, 0f);
        path.Ensure(2000f, 0f);
        float far = path.Limit(2000f, 70f, 0.8f, (_, _) => 40f);
        // 300 m before the 60 km/h zone: braking at 0.8 m/s² from at most sqrt(16.7² + 2·0.8·300) = 27.5 m/s
        Assert.InRange(far, 16.6f, 27.6f);
        path.Advance(330f);
        Assert.Equal(60f / 3.6f, path.Limit(500f, 70f, 0.8f, (_, _) => 40f), 1);
    }

    [Fact]
    public void A_regional_train_accelerates_and_stops_within_its_braking_distance()
    {
        var flirt = RollingStock.Consists[RollingStock.Flirt];
        var d = new TrainDynamics(flirt) { Lever = 1f };
        float t = 0f;
        while (d.Speed < 100f / 3.6f && t < 120f) { d.Step(0.02f, 0f, false, true, 0f, 50f, false); t += 0.02f; }
        // a FLIRT reaches 100 km/h in well under a minute (published 0-100 ~ 40 s)
        Assert.InRange(t, 20f, 60f);
        d.Lever = -1f;
        float dist = 0f, v0 = d.Speed, expect = d.StopDistance(v0);
        while (d.Speed > 0f) { d.Step(0.02f, 0f, false, true, 0f, 50f, false); dist += d.Speed * 0.02f; }
        Assert.InRange(dist, expect * 0.75f, expect * 1.1f);
    }

    [Fact]
    public void A_goods_train_brakes_slower_and_cannot_start_up_a_steep_grade_with_little_power()
    {
        var goods = RollingStock.Consists[RollingStock.Freight];
        var d = new TrainDynamics(goods) { Speed = 80f / 3.6f, Lever = -1f };
        float dist = 0f;
        while (d.Speed > 0f) { d.Step(0.02f, 0f, false, true, 0f, 50f, false); dist += d.Speed * 0.02f; }
        Assert.True(dist > 400f, $"goods train stopped in {dist:F0} m");
        // on 8% the loco's adhesion (0.33 · 80 t: 259 kN) does not hold 440 t (345 kN of grade): it rolls back
        var up = new TrainDynamics(goods) { Lever = 1f };
        float grade = -up.Mass * TrainDynamics.Gravity * 0.08f;
        for (int i = 0; i < 300; i++) up.Step(0.02f, 0f, false, true, grade, 50f, false);
        Assert.True(up.Speed < 0f);
    }

    [Fact]
    public void The_deadman_and_the_protection_brake_the_train()
    {
        var d = new TrainDynamics(RollingStock.Consists[RollingStock.InterCity]) { Speed = 30f, Lever = 0.25f };
        float t = 0f;
        while (t < 36f) { d.Step(0.05f, 0f, false, false, 0f, 45f, false); t += 0.05f; }
        Assert.True((d.Alarm & TrainAlarm.DeadmanBuzzer) != 0);
        Assert.False(d.Emergency);
        while (t < 38f) { d.Step(0.05f, 0f, false, false, 0f, 45f, false); t += 0.05f; }
        Assert.True(d.Emergency);
        while (d.Speed > 0f) d.Step(0.05f, 0f, false, false, 0f, 45f, false);
        // standing, the lever pulled into braking: it lets go
        d.Step(0.05f, -40f, false, true, 0f, 45f, false);
        d.Step(0.05f, 0f, false, true, 0f, 45f, false);
        Assert.Equal(TrainAlarm.None, d.Alarm & TrainAlarm.DeadmanTripped);

        // 12 km/h over a 60 limit: the protection brakes it back to 60, then lets go
        var p = new TrainDynamics(RollingStock.Consists[RollingStock.InterCity]) { Speed = 72f / 3.6f, Lever = 0f };
        p.Step(0.05f, 0f, false, true, 0f, 60f / 3.6f, false);
        Assert.True((p.Alarm & TrainAlarm.Intervention) != 0);
        for (int i = 0; i < 400 && (p.Alarm & TrainAlarm.Intervention) != 0; i++) p.Step(0.05f, 0f, false, true, 0f, 60f / 3.6f, false);
        Assert.InRange(p.Speed * 3.6f, 50f, 60.01f);
    }

    [Fact]
    public void The_cab_shows_the_brake_pressures_lamps_and_a_scale_past_the_top_speed()
    {
        // released: cylinders empty, the main pipe at 5 bar; the full service: 3.8 and 3.5 once the air has built up
        var d = new TrainDynamics(RollingStock.Consists[RollingStock.Flirt]) { Speed = 20f };
        var r = CabReading.Of(d, 25f, 0f);
        Assert.Equal(72f, r.SpeedKmh, 2);
        Assert.Equal(90f, r.LimitKmh, 2);
        Assert.Equal(0f, r.CylinderBar, 3);
        Assert.Equal(5f, r.PipeBar, 3);
        Assert.Equal(CabLamp.None, r.Lamps);
        d.Lever = -1f;
        for (int i = 0; i < 100; i++) d.Step(0.05f, 0f, false, true, 0f, 25f, false);
        r = CabReading.Of(d, 25f, 0f);
        Assert.Equal(3.8f, r.CylinderBar, 2);
        Assert.Equal(3.5f, r.PipeBar, 2);
        // emergency vents the pipe; the doors, the deadman and the protection light their lamps
        d.Step(0.05f, 0f, true, true, 0f, 25f, false);
        r = CabReading.Of(d, 25f, 1f);
        Assert.Equal(0f, r.PipeBar);
        Assert.Equal(CabLamp.Emergency | CabLamp.Doors, r.Lamps);
        Assert.Equal(CabLamp.Deadman | CabLamp.Protection,
            CabReading.LampsOf(TrainAlarm.DeadmanLamp | TrainAlarm.Overspeed, false, false));
        Assert.Equal(CabLamp.Deadman, CabReading.LampsOf(TrainAlarm.DeadmanTripped, false, false));

        // a remote copy: the cylinders at the lever's notch, emergency once the deadman tripped, no limit mark
        var remote = CabReading.Remote(-1f, 0f, TrainAlarm.None, 50f);
        Assert.Equal(3.8f, remote.CylinderBar, 3);
        Assert.Equal(0f, remote.LimitKmh);
        Assert.Equal(0f, CabReading.Remote(0.5f, 0f, TrainAlarm.DeadmanTripped, 0f).PipeBar);

        // every consist's speedometer runs a little past its top speed
        foreach (var c in RollingStock.Consists)
            Assert.InRange(RollingStock.SpeedoKmh(c.TopKmh), c.TopKmh + 5f, c.TopKmh * 1.1f + 20f);
        Assert.Equal(180f, RollingStock.SpeedoKmh(160f));
        Assert.Equal(220f, RollingStock.SpeedoKmh(200f));
        Assert.Equal(160f, RollingStock.CabTopKmh(0));   // the FLIRT's end car
        Assert.Equal(200f, RollingStock.CabTopKmh(2));   // the Re 460
    }
}
