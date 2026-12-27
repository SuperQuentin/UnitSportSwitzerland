using System;
using System.Linq;
using Godot;
using UnitSport.World;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The server traffic's budget, spawns and culls round several foci (#2062 P2, <c>TrafficRings</c>).
/// </summary>
public class TrafficRingsTests
{
    private const float R = TrafficRings.CarLive;

    [Fact]
    public void A_lone_focus_is_one_disc_and_two_on_one_spot_share_it()
    {
        Assert.Equal(new[] { 1f }, TrafficRings.Shares([new Vector2(10, 20)], R));
        var twins = TrafficRings.Shares([new Vector2(10, 20), new Vector2(10, 20)], R);
        Assert.Equal(0.5f, twins[0], 2);
        Assert.Equal(0.5f, twins[1], 2);
        Assert.Equal(35, TrafficRings.Wanted(35, [new Vector2(10, 20), new Vector2(10, 20)], R));
    }

    [Fact]
    public void Two_foci_far_apart_want_two_discs_and_one_radius_apart_their_union()
    {
        var far = TrafficRings.Shares([Vector2.Zero, new Vector2(3000, 0)], R);
        // (the sampling grid's 1 %)
        Assert.InRange(far[0], 0.98f, 1.02f);
        Assert.InRange(far[1], 0.98f, 1.02f);
        Assert.Equal(70, TrafficRings.Wanted(35, [Vector2.Zero, new Vector2(3000, 0)], R));
        // a radius apart: two discs less their lens, 2 - (2pi/3 - sqrt(3)/2) / pi = 1.609 discs
        var near = TrafficRings.Shares([Vector2.Zero, new Vector2(R, 0)], R);
        Assert.InRange(near.Sum(), 1.58f, 1.64f);
        Assert.Equal(near[0], near[1], 2);
    }

    [Fact]
    public void A_crowd_round_one_spot_does_not_multiply_the_traffic()
    {
        var crowd = Enumerable.Range(0, 10).Select(i => new Vector2(i * 3f, 0)).ToArray();
        Assert.InRange(TrafficRings.Wanted(35, crowd, R), 35, 37);
    }

    [Fact]
    public void The_cap_scales_every_region_down_together()
    {
        Assert.Equal(new[] { 40, 40, 20 }, TrafficRings.Split(100, [60, 60, 30]));
        Assert.Equal(new[] { 10, 20 }, TrafficRings.Split(100, [10, 20]));   // under the cap: unchanged
        var thirds = TrafficRings.Split(10, [5, 5, 5]);
        Assert.Equal(10, thirds.Sum());
        Assert.All(thirds, n => Assert.InRange(n, 3, 4));
    }

    [Fact]
    public void A_vehicle_is_culled_only_past_every_focus()
    {
        var foci = new[] { Vector2.Zero, new Vector2(2000, 0) };
        Assert.False(TrafficRings.Outside(new Vector2(R - 50, 0), foci, R));
        Assert.False(TrafficRings.Outside(new Vector2(2000 - R + 50, 0), foci, R));
        Assert.True(TrafficRings.Outside(new Vector2(1000, 0), foci, R));
        Assert.True(TrafficRings.Outside(new Vector2(0, 900), foci, R));
    }

    [Fact]
    public void Spawns_go_round_the_foci_by_their_share()
    {
        var rng = new Random(2062);
        var shares = new[] { 1f, 0.5f, 0.5f, 0f };
        var picks = new int[4];
        for (int i = 0; i < 20000; i++) picks[TrafficRings.PickFocus(rng, shares)]++;
        Assert.InRange(picks[0], 9500, 10500);
        Assert.InRange(picks[1], 4600, 5400);
        Assert.Equal(0, picks[3]);
        Assert.Equal(-1, TrafficRings.PickFocus(rng, [0f, 0f]));
    }

    [Fact]
    public void The_cars_follow_the_road_in_reach_within_their_bounds()
    {
        // a disc of the reference road keeps the setting; four times it, twice the cars; a city is capped, a mountain road floored
        Assert.Equal(1f, TrafficRings.PlaceShare(TrafficRings.PlaceRefKm, 1f), 3);
        Assert.Equal(2f, TrafficRings.PlaceShare(4 * TrafficRings.PlaceRefKm, 1f), 3);
        Assert.Equal(TrafficRings.PlaceMax, TrafficRings.PlaceShare(100f, 1f));
        Assert.Equal(TrafficRings.PlaceMin, TrafficRings.PlaceShare(0.1f, 1f));
        // as measured on earth (#2717): Hermance's core about as set, Carouge and Lausanne about three times
        Assert.InRange(TrafficRings.PlaceShare(1.2f, 1f), 0.9f, 1.1f);
        Assert.Equal(TrafficRings.PlaceMax, TrafficRings.PlaceShare(12.0f, 1f));   // a city street: capped (#2717, x2.5)
        // two players far apart: two discs of road keep twice the setting, which Wanted already counts
        Assert.Equal(1f, TrafficRings.PlaceShare(2 * TrafficRings.PlaceRefKm, 2f), 3);
        Assert.Equal(1f, TrafficRings.PlaceShare(5f, 0f));
    }

    [Fact]
    public void Cars_live_just_past_the_drawn_range()
    {
        Assert.True(TrafficRings.CarNear < TrafficRings.CarSpawnMin && TrafficRings.CarSpawnMin < TrafficRings.CarSpawnMax);
        Assert.InRange(TrafficRings.CarLive, 600f + 1f, 750f);
        Assert.True(TrafficRings.CarSpawnMax < TrafficRings.CarLive);
    }
}
