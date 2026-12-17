using System.Collections.Generic;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>One shot's flight, shared by client and server (#2408 phase 2, src/PaintArena/PaintArc.cs, linked in).</summary>
public class PaintArcTests
{
    private static readonly ArenaLayout Dorf = ArenaLayout.Dorfplatz();

    /// <summary>Flies a shot to its end in frames of <paramref name="dt"/>; returns its splats (drips, then the impact).</summary>
    private static List<PackedSplat> Fly(Vector3 muzzle, Vector3 dir, float charge, float dt, out PaintArc arc)
    {
        arc = PaintArc.Launch(muzzle, dir, PaintTeam.A, charge);
        var all = new List<PackedSplat>();
        var drips = new List<PackedSplat>();
        for (int i = 0; i < 100000 && !arc.Ended; i++)
        {
            drips.Clear();
            bool hit = arc.Advance(Dorf, dt, drips, out var impact);
            all.AddRange(drips);
            if (hit) all.Add(arc.ImpactSplat(impact));
        }
        return all;
    }

    private static readonly (Vector3 Muzzle, Vector3 Dir, float Charge)[] Shots =
    [
        (new Vector3(-10, 1.4f, 0), new Vector3(1, 0.05f, 0.1f).Normalized(), 0f),
        (new Vector3(-3, 1.4f, 4), new Vector3(0.3f, 0.2f, -1).Normalized(), 0f),
        (new Vector3(-12, 1.4f, 8), new Vector3(1, 0.1f, 0).Normalized(), 1f),
        (new Vector3(5, 1.4f, -6), new Vector3(-1, 0.02f, 0.4f).Normalized(), 0.5f),
        (new Vector3(0, 1.4f, 0), new Vector3(0, 1, 0), 0f),
    ];

    [Fact]
    public void Two_instances_give_identical_splats()
    {
        foreach (var (m, d, c) in Shots)
        {
            var a = Fly(m, d, c, 1f / 60f, out var arcA);
            var b = Fly(m, d, c, 1f / 60f, out var arcB);
            Assert.Equal(a, b);
            Assert.Equal(arcA.Steps, arcB.Steps);
            Assert.Equal(arcA.Pos, arcB.Pos);
        }
    }

    [Fact]
    public void The_flight_does_not_depend_on_the_frame_size()
    {
        foreach (var (m, d, c) in Shots)
        {
            var reference = Fly(m, d, c, 1f / 60f, out var refArc);
            Assert.True(reference.Count > 0);
            foreach (float dt in new[] { 1f / 240f, 1f / 144f, 1f / 90f, 1f / 45f, 1f / 30f, 1f / 15f })
            {
                var other = Fly(m, d, c, dt, out var arc);
                Assert.Equal(reference, other);
                Assert.Equal(refArc.Steps, arc.Steps);
            }
        }
    }

    [Fact]
    public void A_marker_shot_drips_and_ends_in_an_impact_splat_and_a_charged_one_in_its_size()
    {
        var marker = Fly(new Vector3(-10, 1.4f, 0), new Vector3(1, -0.02f, 0).Normalized(), 0f, 1f / 60f, out _);
        Assert.Contains(marker, s => s.Kind == PaintKind.Drip);
        Assert.Equal(PaintKind.Impact, marker[^1].Kind);
        var charged = Fly(new Vector3(-10, 1.4f, 0), new Vector3(1, -0.02f, 0).Normalized(), 1f, 1f / 60f, out _);
        Assert.Equal(PaintKind.Charge3, charged[^1].Kind);
        Assert.Contains(charged, s => s.Kind == PaintKind.ChargeDrip);
        Assert.All(marker, s => Assert.Equal(PaintTeam.A, s.Team));
    }

    [Fact]
    public void A_shot_flies_about_twelve_metres_nearly_straight_and_then_falls()
    {
        var arc = PaintArc.Launch(new Vector3(0, 3, 0), Vector3.Right, PaintTeam.A, 0f);
        var d = new List<PackedSplat>();
        float x04 = 0;
        for (int i = 0; i < 40 && !arc.Ended; i++)
        {
            arc.Step(Dorf, d, out _);
            if (i == 23) x04 = arc.Pos.X;
        }
        Assert.InRange(x04, 11.5f, 12.5f);
        Assert.True(arc.Pos.Y < 3f - 0.5f, "gravity takes hold after the float time");
    }

    [Fact]
    public void A_shot_ends_on_its_lifetime_or_below_the_world_without_an_impact()
    {
        var arc = PaintArc.Launch(new Vector3(0, 100, 0), Vector3.Up, PaintTeam.B, 0f);
        bool hit = false;
        for (int i = 0; i < 400 && !arc.Ended; i++) hit |= arc.Step(Dorf, null, out _);
        Assert.False(hit);
        Assert.True(arc.Ended);
        Assert.InRange(arc.Age, 0.5f, PaintTuning.ShotLifetime + 0.05f);
    }

    [Fact]
    public void What_the_shooter_predicts_from_the_quantised_message_is_what_the_server_flies()
    {
        var msg = FireMsg.Make(5, new Vector3(-10.123f, 1.456f, 0.789f), new Vector3(1, 0.05f, 0.1f).Normalized(), 0.5f);
        var mine = PaintArc.Launch(msg, PaintTeam.A, msg.ChargeValue);
        var server = PaintArc.Launch(msg.Muzzle.ToVector(), msg.Dir, PaintTeam.A, msg.Charge / 255f);
        var a = new List<PackedSplat>(); var b = new List<PackedSplat>();
        for (int i = 0; i < 120; i++)
        {
            mine.Step(Dorf, a, out var ia); server.Step(Dorf, b, out var ib);
            Assert.Equal(ia, ib);
        }
        Assert.Equal(a, b);
        Assert.Equal(mine.Pos, server.Pos);
    }

    [Fact]
    public void PointAfter_gives_the_flights_own_position_and_is_false_once_it_ended_on_a_face()
    {
        var m = new Vector3(-10, 1.4f, 0); var d = new Vector3(1, 0.05f, 0.1f).Normalized();
        var arc = PaintArc.Launch(m, d, PaintTeam.A, 0f);
        for (int i = 0; i < 12; i++) arc.Step(Dorf, null, out _);
        Assert.True(PaintArc.PointAfter(Dorf, m, d, PaintTeam.A, 0f, 12, out var prev, out var pos));
        Assert.Equal(arc.Pos, pos);
        Assert.Equal(arc.Prev, prev);
        // aimed at the floor at its feet: it ends on the first step or two, a later claim cannot be on it
        Assert.False(PaintArc.PointAfter(Dorf, new Vector3(-10, 0.3f, 0), Vector3.Down, PaintTeam.A, 0f, 30, out _, out _));
        Assert.True(PaintArc.PointAfter(Dorf, new Vector3(-10, 0.3f, 0), Vector3.Down, PaintTeam.A, 0f, 1, out _, out _));
    }

    [Fact]
    public void A_stall_in_the_frame_is_not_made_up_for()
    {
        var arc = PaintArc.Launch(new Vector3(0, 3, 0), Vector3.Right, PaintTeam.A, 0f);
        arc.Advance(Dorf, 5f, null, out _);
        Assert.Equal(PaintArc.MaxStepsPerAdvance, arc.Steps);
        arc.Advance(Dorf, PaintArc.StepSeconds, null, out _);
        Assert.Equal(PaintArc.MaxStepsPerAdvance + 1, arc.Steps);
    }
}
