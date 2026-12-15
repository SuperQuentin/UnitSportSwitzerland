using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The convention's outdoors (#2342, phase 3): the terrace's frame, the soak and its drying, the walk's route and the lead's run along it, and the
/// group photo. Pure rules; the pool's water, the nodes and the wire are <c>--furconoutside</c> and the net tier's.
/// </summary>
public class FurconOutsideTests
{
    [Fact]
    public void The_terrace_frame_round_trips_and_the_pool_is_where_it_says()
    {
        var (e, n) = TerraceLayout.ToOffset(3.5, -1.25);
        var (x, y) = TerraceLayout.ToLocal(e, n);
        Assert.Equal(3.5, x, 6);
        Assert.Equal(-1.25, y, 6);
        var mid = TerraceLayout.ToOffset(TerraceLayout.PoolX, TerraceLayout.PoolY);
        Assert.True(TerraceLayout.InPool(mid.East, mid.North));
        var rim = TerraceLayout.ToOffset(TerraceLayout.PoolX + TerraceLayout.PoolLength / 2 + 0.5, 0);
        Assert.False(TerraceLayout.InPool(rim.East, rim.North));
        // the hostel side is the frame's -X: the terrace's origin is west of the hotel's point, its +X turned away from the hostel (west-south-west)
        Assert.True(TerraceLayout.ToOffset(10, 0).East < TerraceLayout.OriginEast);
        // the pool is bigger than a bathtub and the water deep enough to swim in (the swim code wants 1.35 m under the feet)
        Assert.True(TerraceLayout.PoolLength * TerraceLayout.PoolWidth >= 30);
        Assert.True(TerraceLayout.WaterDepth > 1.4 && TerraceLayout.WaterDepth < TerraceLayout.TubHeight);
    }

    [Fact]
    public void A_swim_soaks_a_suit_and_the_lamp_dries_it_faster_than_the_air()
    {
        float wet = 0;
        bool soaked = false;
        for (int i = 0; i < 4; i++) { wet = SoakRules.Step(wet, true, false, 1); soaked = SoakRules.Soaked(wet, soaked); }
        Assert.True(soaked);
        Assert.True(wet > 0.99f);

        float open = wet, lamp = wet;
        int openSecs = 0, lampSecs = 0;
        bool so = true, sl = true;
        while (so && openSecs < 1000) { open = SoakRules.Step(open, false, false, 1); so = SoakRules.Soaked(open, so); openSecs++; }
        while (sl && lampSecs < 1000) { lamp = SoakRules.Step(lamp, false, true, 1); sl = SoakRules.Soaked(lamp, sl); lampSecs++; }
        Assert.InRange(lampSecs, 5, 30);
        Assert.True(openSecs > lampSecs * 4);
    }

    [Fact]
    public void The_soak_flag_does_not_flicker_between_wet_and_dry()
    {
        Assert.False(SoakRules.Soaked(0.5f, false));
        Assert.True(SoakRules.Soaked(0.5f, true));
        Assert.False(SoakRules.Soaked(0.1f, true));
    }

    [Fact]
    public void The_route_has_two_stops_and_ends_where_it_starts()
    {
        var p = WalkRoute.Path();
        Assert.InRange(p.Length, 800, 1500);
        var first = p.At(0);
        var last = p.At(p.Length);
        Assert.True(Math.Abs(first.East - last.East) < 1 && Math.Abs(first.North - last.North) < 1);
        Assert.Equal(2, WalkRoute.StopPoints.Length);
        // projecting a point of the route back finds it (the farthest, the viewpoint, is reached on the way out)
        var (along, off) = p.Project(150, 100);
        Assert.True(off < 1);
        Assert.InRange(along, p.AlongOf(WalkRoute.StopPoints[1]) - 1, p.AlongOf(WalkRoute.StopPoints[1]) + 1);
    }

    [Fact]
    public void The_lead_waits_for_someone_stops_for_the_photo_and_finishes()
    {
        var run = WalkRoute.Run();
        Assert.Equal(WalkEvent.None, run.Step(1, 0, 0));            // nobody joined: it stays
        Assert.False(run.Started);
        Assert.Equal(WalkEvent.Started, run.Step(1, 1, 0));
        var seen = new List<WalkEvent>();
        for (int s = 0; s < 5000 && !run.Done; s++)
        {
            var e = run.Step(1, 1, 0);
            if (e != WalkEvent.None) seen.Add(e);
        }
        Assert.True(run.Done);
        Assert.Equal(2, seen.Count(e => e == WalkEvent.ArrivedAtStop));
        Assert.Equal(2, seen.Count(e => e == WalkEvent.LeftStop));
        Assert.Equal(WalkEvent.Finished, seen[^1]);
    }

    [Fact]
    public void A_straggler_holds_the_lead_up()
    {
        var run = WalkRoute.Run();
        run.Step(1, 1, 0);
        for (int i = 0; i < 20; i++) run.Step(1, 1, 0);
        double at = run.Along;
        Assert.Equal(WalkEvent.Waiting, run.Step(1, 1, WalkRules.LagMax + 5));
        for (int i = 0; i < 10; i++) run.Step(1, 1, WalkRules.LagMax + 5);
        Assert.Equal(at, run.Along, 6);
        Assert.Equal(WalkEvent.Resumed, run.Step(1, 1, 3));
    }

    [Fact]
    public void Walking_it_means_standing_at_every_stop_and_being_near_the_end()
    {
        var m = new WalkMember();
        m.Stops.Add(0);
        Assert.False(WalkRules.Walked(m, 2, 1000, 1000));
        m.Stops.Add(1);
        Assert.True(WalkRules.Walked(m, 2, 990, 1000));
        Assert.False(WalkRules.Walked(m, 2, 500, 1000));
    }

    [Fact]
    public void A_group_photo_pays_one_per_suit_past_the_first_and_only_in_frame()
    {
        Assert.Equal(0, WalkRules.PhotoBonus(1));
        Assert.Equal(2, WalkRules.PhotoBonus(3));
        Assert.Equal(WalkRules.PhotoSuitsMax - 1, WalkRules.PhotoBonus(50));
        // a suit 10 m north of the camera is in a frame aimed north, not in one aimed south, not when too far
        Assert.True(WalkRules.InFrame(0, 10, 0, 0, 0, 60));
        Assert.False(WalkRules.InFrame(0, 10, 0, 180, 0, 60));
        Assert.False(WalkRules.InFrame(0, 30, 0, 0, 0, 60));
        Assert.False(WalkRules.InFrame(9, 10, 0, 0, 0, 60));
    }
}

public class FurconOutsideRouteTests
{
    [Fact]
    public void A_member_just_behind_the_lead_on_the_way_back_is_on_the_way_back()
    {
        var p = WalkRoute.Path();
        double turn = p.AlongOf(3);
        double lead = turn + 18;
        var (e, n) = p.At(lead - 3);
        var (along, off) = p.ProjectNear(e, n, lead, 80);
        Assert.InRange(lead - along, 2.5, 3.5);
        Assert.True(off < 0.5);
    }
}
