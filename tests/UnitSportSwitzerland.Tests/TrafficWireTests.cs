using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Net;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The server traffic's packets, interest and client tracks (#2062 P3, <c>docs/plans/server-traffic.md</c>):
/// <c>TrafficWire</c> round trips and sizes, <c>TrafficInterest</c>'s ranges, hysteresis and spread, <c>TrafficTrack</c>'s
/// interpolation, snaps and shifts.
/// </summary>
public class TrafficWireTests
{
    private static TrafficWire.State State(uint id, float x, float yaw = 0.3f, float speed = 14.2f) =>
        new(id, new Vector3(x, 12.5f, -840.25f), yaw, 0.05f, speed, TrafficWire.Flags.Braking | TrafficWire.Flags.Holding);

    [Fact]
    public void A_states_block_round_trips_within_its_steps()
    {
        var states = new[] { State(1, 0.125f), State(70_000, -2_999.5f, -3.0f, -2.5f), State(uint.MaxValue, 1_234.0f, 3.1f, 33f) };
        var buf = new byte[TrafficWire.Size(TrafficWire.Block.States, states.Length)];
        int n = TrafficWire.WriteStates(buf, 1234.5678, 4_353_000.25, 462_000.5, 4_621_000.75, 3, states);
        Assert.Equal(buf.Length, n);
        var h = TrafficWire.ReadHeader(buf)!.Value;
        Assert.Equal(TrafficWire.Block.States, h.Block);
        Assert.Equal((1234.5678, 4_353_000.25, 462_000.5, 4_621_000.75, (byte)3, 3), (h.Time, h.X, h.Y, h.Z, h.Body, h.Count));
        for (int i = 0; i < states.Length; i++)
        {
            var got = TrafficWire.ReadState(buf, i);
            var want = states[i];
            Assert.Equal(want.Id, got.Id);
            Assert.Equal(want.Flags, got.Flags);
            Assert.Equal(want.Offset, got.Offset);   // floats, exact
            Assert.True(Math.Abs(Mathf.Wrap(got.Yaw - want.Yaw, -Mathf.Pi, Mathf.Pi)) < 1e-4f, $"yaw {got.Yaw} vs {want.Yaw}");
            Assert.True(Math.Abs(got.Pitch - want.Pitch) < 0.007f, $"pitch {got.Pitch}");
            Assert.True(Math.Abs(got.Speed - want.Speed) <= 0.005f, $"speed {got.Speed}");
        }
    }

    [Fact]
    public void A_state_is_22_bytes_and_a_full_packet_stays_under_the_MTU()
    {
        Assert.Equal(22, TrafficWire.StateBytes);
        Assert.True(TrafficWire.Size(TrafficWire.Block.States, TrafficWire.MaxStates) <= TrafficWire.MaxPacket);
        Assert.True(TrafficWire.Size(TrafficWire.Block.Spawns, TrafficWire.MaxSpawns) <= TrafficWire.MaxPacket);
        Assert.True(TrafficWire.Size(TrafficWire.Block.Despawns, TrafficWire.MaxDespawns) <= TrafficWire.MaxPacket);
        Assert.True(TrafficWire.MaxStates >= 50, $"{TrafficWire.MaxStates} states a packet");
    }

    [Fact]
    public void Spawns_and_despawns_round_trip()
    {
        var spawns = new[]
        {
            new TrafficWire.Spawn(5, TrafficWire.Kind.Car, 0x0712, 0xDEADBEEF, 0, 0, 4.62f),
            new TrafficWire.Spawn(6, TrafficWire.Kind.Tram, 2, 1, 42, 2, 9f),
        };
        var buf = new byte[TrafficWire.Size(TrafficWire.Block.Spawns, spawns.Length)];
        TrafficWire.WriteSpawns(buf, 10, spawns);
        var h = TrafficWire.ReadHeader(buf)!.Value;
        Assert.Equal((TrafficWire.Block.Spawns, 2), (h.Block, h.Count));
        for (int i = 0; i < spawns.Length; i++)
        {
            var got = TrafficWire.ReadSpawn(buf, i);
            Assert.Equal(spawns[i] with { Length = 0 }, got with { Length = 0 });
            Assert.True(Math.Abs(got.Length - spawns[i].Length) < 0.006f);
        }

        var ids = new uint[] { 3, 9, 1_000_000 };
        var dbuf = new byte[TrafficWire.Size(TrafficWire.Block.Despawns, ids.Length)];
        TrafficWire.WriteDespawns(dbuf, 11, ids);
        Assert.Equal(TrafficWire.Block.Despawns, TrafficWire.ReadHeader(dbuf)!.Value.Block);
        for (int i = 0; i < ids.Length; i++) Assert.Equal(ids[i], TrafficWire.ReadDespawn(dbuf, i));
    }

    [Fact]
    public void A_foreign_or_short_packet_is_refused()
    {
        var buf = new byte[TrafficWire.Size(TrafficWire.Block.States, 2)];
        TrafficWire.WriteStates(buf, 1, 0, 0, 0, 0, new[] { State(1, 0), State(2, 1) });
        Assert.Null(TrafficWire.ReadHeader(buf.AsSpan(0, buf.Length - 1)));   // one state short
        var other = (byte[])buf.Clone();
        other[0] = 99;
        Assert.Null(TrafficWire.ReadHeader(other));   // another version
        other = (byte[])buf.Clone();
        other[1] = 7;
        Assert.Null(TrafficWire.ReadHeader(other));   // an unknown block
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-3.14159f)]
    [InlineData(3.14159f)]
    [InlineData(1.0f)]
    [InlineData(-0.00001f)]
    [InlineData(7.0f)]
    public void Headings_go_in_steps_of_a_65536th_turn(float yaw)
    {
        float back = TrafficWire.YawFromWire(TrafficWire.YawToWire(yaw));
        Assert.True(Math.Abs(Mathf.Wrap(back - yaw, -Mathf.Pi, Mathf.Pi)) <= Mathf.Pi / 65536f + 1e-6f, $"{yaw} -> {back}");
        Assert.InRange(back, -Mathf.Pi, Mathf.Pi);
    }

    // ---- interest ----

    [Fact]
    public void A_car_enters_at_650_m_and_leaves_past_its_hysteresis()
    {
        var car = TrafficWire.Kind.Car;
        Assert.True(TrafficInterest.Wanted(car, 640f, has: false));
        Assert.False(TrafficInterest.Wanted(car, 660f, has: false));
        Assert.True(TrafficInterest.Wanted(car, 700f, has: true));
        Assert.False(TrafficInterest.Wanted(car, 760f, has: true));
        // every kind exists on the peer before it is drawn (cars 600 m, riders 400, walkers 250, trams 1.2 km)
        Assert.True(TrafficInterest.Range(TrafficWire.Kind.Rider) > 400f && TrafficInterest.Range(TrafficWire.Kind.Walker) > 250f
            && TrafficInterest.Range(TrafficWire.Kind.Tram) > 1200f && TrafficInterest.Range(car) > 600f);
        Assert.Equal(3200f, TrafficInterest.Range(TrafficWire.Kind.Train));
    }

    [Fact]
    public void Near_states_go_every_round_far_ones_every_third_spread_over_the_rounds()
    {
        Assert.Equal(1, TrafficInterest.Every(100f));
        Assert.Equal(3, TrafficInterest.Every(400f));
        var perRound = new int[3];
        for (uint id = 1; id <= 300; id++)
        {
            int sent = 0;
            for (long round = 0; round < 30; round++)
                if (TrafficInterest.Due(id, round, 400f)) { sent++; perRound[round % 3]++; }
            Assert.Equal(10, sent);   // 30 rounds, one in three
            Assert.True(TrafficInterest.Due(id, 7, 50f));
        }
        // spread: each third of the rounds carries about a third of the far states (300 ids x 10)
        foreach (int c in perRound) Assert.InRange(c, 700, 1300);
    }

    // ---- client tracks ----

    /// <summary>A car on a circle of radius 40 m at 12 m/s round (0, 0, 0), its heading along the circle.</summary>
    private static (Vector3 Pos, float Yaw) Circle(double t)
    {
        const float r = 40f, s = 12f;
        double th = s * t / r;
        var pos = new Vector3(r * (float)Math.Cos(th), 0f, r * (float)Math.Sin(th));
        var v = new Vector3(-(float)Math.Sin(th), 0f, (float)Math.Cos(th));
        return (pos, Mathf.Atan2(-v.X, -v.Z));
    }

    [Fact]
    public void Forward_is_minus_Z_at_yaw_0_and_west_at_a_quarter_turn()
    {
        Assert.True(TrafficTrack.Forward(0f, 0f).DistanceTo(Vector3.Forward) < 1e-6f);
        Assert.True(TrafficTrack.Forward(Mathf.Pi / 2, 0f).DistanceTo(Vector3.Left) < 1e-6f);
        Assert.True(TrafficTrack.Forward(0f, Mathf.Pi / 2).DistanceTo(Vector3.Up) < 1e-6f);
    }

    [Fact]
    public void A_track_at_10_Hz_stays_within_centimetres_of_a_turning_car()
    {
        var track = new TrafficTrack();
        float worst = 0f;
        for (int k = 0; k <= 50; k++)
        {
            double t = k * 0.1;
            var (p, yaw) = Circle(t);
            track.Push(t, p, yaw, 0f, 12f, jumped: false);
            if (k < 2) continue;
            for (double tr = t - 0.2; tr < t - 0.1; tr += 0.01)
            {
                Assert.True(track.At(tr, out var at, out _, out _));
                worst = Math.Max(worst, at.DistanceTo(Circle(tr).Pos));
            }
        }
        Assert.True(worst < 0.05f, $"worst {worst:F3} m");
    }

    [Fact]
    public void Past_the_newest_state_it_carries_on_for_half_a_second_at_most()
    {
        var track = new TrafficTrack();
        track.Push(0, Vector3.Zero, 0f, 0f, 10f, false);
        Assert.True(track.At(0.2, out var at, out _, out _));
        Assert.True(at.DistanceTo(new Vector3(0, 0, -2f)) < 1e-4f, $"{at}");
        track.At(3.0, out at, out _, out _);
        Assert.True(at.DistanceTo(new Vector3(0, 0, -5f)) < 1e-4f, $"{at}");
    }

    [Fact]
    public void A_jump_or_a_state_far_from_the_track_starts_it_again()
    {
        var track = new TrafficTrack();
        track.Push(0, Vector3.Zero, 0f, 0f, 10f, false);
        track.Push(0.1, new Vector3(0, 0, -1), 0f, 0f, 10f, false);
        Assert.Equal(2, track.Count);
        track.Push(0.2, new Vector3(0, 0, -1.5f), 0f, 0f, 10f, jumped: true);
        Assert.Equal(1, track.Count);
        track.Push(0.3, new Vector3(100, 0, 0), 0f, 0f, 10f, false);   // 100 m from where it was going
        Assert.Equal(1, track.Count);
        track.At(0.25, out var at, out _, out _);
        Assert.Equal(new Vector3(100, 0, 0), at);   // older than all it keeps: no easing back to the old place
        track.Push(0.25, Vector3.Zero, 0f, 0f, 10f, false);   // older than the newest: dropped
        Assert.Equal(0.3, track.Newest);
    }

    [Fact]
    public void A_shift_moves_every_kept_state()
    {
        var track = new TrafficTrack();
        track.Push(0, new Vector3(5, 0, 0), 0f, 0f, 10f, false);
        track.Push(0.1, new Vector3(5, 0, -1), 0f, 0f, 10f, false);
        var d = new Vector3(-1000, 0, 500);
        track.Shift(p => p + d, v => v, 0f);
        track.At(0.05, out var at, out _, out _);
        Assert.True(at.DistanceTo(new Vector3(5, 0, -0.5f) + d) < 1e-3f, $"{at}");
    }

    [Fact]
    public void Headings_interpolate_the_short_way_round()
    {
        var track = new TrafficTrack();
        track.Push(0, Vector3.Zero, 3.1f, 0f, 0f, false);
        track.Push(0.1, Vector3.Zero, -3.1f, 0f, 0f, false);
        track.At(0.05, out _, out float yaw, out _);
        Assert.True(Math.Abs(Mathf.Wrap(yaw - Mathf.Pi, -Mathf.Pi, Mathf.Pi)) < 1e-3f, $"{yaw}");
    }
}
