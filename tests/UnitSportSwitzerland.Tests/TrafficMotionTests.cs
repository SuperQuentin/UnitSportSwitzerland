using System;
using Godot;
using UnitSport.Net;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Dead reckoning along a path (#2062 P3, <c>TrafficMotion</c>), the path and motion records (<c>TrafficWire</c>), and the
/// geometry a path record carries and a client follows (<c>TrafficPath</c>): no lane graph on the client.
/// </summary>
public class TrafficMotionTests
{
    private static TrafficMotion.Motion M(double t, float s, float v, float a, float lat = 0f, float latRate = 0f) => new(t, s, v, a, lat, latRate);

    [Fact]
    public void A_steady_car_is_predicted_exactly()
    {
        var (s, v, _) = TrafficMotion.Predict(M(10, 5f, 12f, 0f), 12.5);
        Assert.Equal(35f, s, 3);
        Assert.Equal(12f, v, 3);
    }

    [Fact]
    public void A_braking_car_stops_and_stays()
    {
        // 10 m/s at -4 m/s²: stands after 2.5 s, 12.5 m on
        var m = M(0, 0f, 10f, -4f);
        Assert.Equal(12.5f, TrafficMotion.Predict(m, 2.5).S, 3);
        var (s, v, _) = TrafficMotion.Predict(m, 5.0);
        Assert.Equal(12.5f, s, 3);
        Assert.Equal(0f, v);
        // a standing car predicts standing
        Assert.Equal((3f, 0f), (TrafficMotion.Predict(M(0, 3f, 0f, -1f), 4).S, TrafficMotion.Predict(M(0, 3f, 0f, -1f), 4).Speed));
    }

    [Fact]
    public void A_prediction_holds_after_its_horizon_and_a_lane_change_ends()
    {
        var m = M(0, 0f, 10f, 0f, 0f, 1.2f);
        Assert.Equal(TrafficMotion.Predict(m, TrafficMotion.MaxAhead).S, TrafficMotion.Predict(m, 60).S);
        Assert.Equal(1.2f * TrafficMotion.LateralFor, TrafficMotion.Predict(m, 30).Lateral, 3);
    }

    [Fact]
    public void Near_its_body_a_peer_gets_a_motion_for_5_cm_of_drift_far_away_for_60()
    {
        var sent = M(0, 0f, 10f, 0f);
        // the car brakes gently: after 0.2 s at -1 m/s² it is 2 cm short of the prediction, after 0.4 s 8 cm, after 1.1 s 60 cm
        TrafficMotion.Motion Real(double t) => M(t, 10f * (float)t - 0.5f * (float)(t * t), 10f - (float)t, -1f);
        Assert.False(TrafficMotion.Due(sent, Real(0.2), fromBody: 20f));
        Assert.True(TrafficMotion.Due(sent, Real(0.4), fromBody: 20f));
        Assert.False(TrafficMotion.Due(sent, Real(0.4), fromBody: 400f));
        Assert.False(TrafficMotion.Due(sent, Real(1.05), fromBody: 400f));
        Assert.True(TrafficMotion.Due(sent, Real(1.2), fromBody: 400f));
    }

    [Fact]
    public void A_start_from_a_stand_and_the_keep_alive_send_at_once()
    {
        var stood = M(0, 50f, 0f, 0f);
        Assert.False(TrafficMotion.Due(stood, M(0.5, 50f, 0f, 0f), 400f));
        Assert.True(TrafficMotion.Due(stood, M(0.5, 50.01f, 0.3f, 2.2f), 400f));   // it moves off: under any tolerance yet
        Assert.True(TrafficMotion.Due(stood, M(5.0, 50f, 0f, 0f), 400f));          // far: every 5 s
        Assert.True(TrafficMotion.Due(stood, M(1.0, 50f, 0f, 0f), 100f));          // near: every second
        Assert.False(TrafficMotion.Due(stood, M(0.9, 50f, 0f, 0f), 100f));
    }

    [Fact]
    public void Far_away_a_motion_with_an_acceleration_is_refreshed_every_second()
    {
        // (#2717) a lost unreliable motion leaves the peer on the one before: with an acceleration that runs off, so it lasts 1 s
        var speeding = M(0, 0f, 8f, 1.5f);
        TrafficMotion.Motion Real(double t) => M(t, 8f * (float)t + 0.75f * (float)(t * t), 8f + 1.5f * (float)t, 1.5f);
        Assert.False(TrafficMotion.Due(speeding, Real(0.9), 400f));
        Assert.True(TrafficMotion.Due(speeding, Real(1.0), 400f));
        var steady = M(0, 0f, 8f, 0f);
        Assert.False(TrafficMotion.Due(steady, M(4.9, 8f * 4.9f, 8f, 0f), 400f));
    }

    [Fact]
    public void Motions_round_trip_to_their_steps_and_the_server_judges_what_the_peer_got()
    {
        var motions = new[]
        {
            new TrafficWire.Motion(7, 3, TrafficWire.Flags.Braking, 1234.567f, 13.333f, -2.27f, 1.234f, -0.335f),
            new TrafficWire.Motion(8, 255, TrafficWire.Flags.None, 0f, 0f, 0f, -3.5f, 0f),
        };
        var buf = new byte[TrafficWire.Size(TrafficWire.Block.Motions, motions.Length)];
        Assert.Equal(buf.Length, TrafficWire.WriteMotions(buf, 99.5, motions));
        var h = TrafficWire.ReadHeader(buf)!.Value;
        Assert.Equal((TrafficWire.Block.Motions, 2, 99.5), (h.Block, h.Count, h.Time));
        for (int i = 0; i < motions.Length; i++)
            Assert.Equal(TrafficWire.Quantize(motions[i]), TrafficWire.ReadMotion(buf, i));
        var q = TrafficWire.Quantize(motions[0]);
        Assert.Equal(1234.567f, q.S);          // the distance as a float, exact
        Assert.Equal(13.33f, q.Speed, 3);
        Assert.Equal(-2.25f, q.Accel, 3);
        Assert.Equal(1.23f, q.Lateral, 3);
        Assert.Equal(-0.34f, q.LateralRate, 3);
        Assert.Equal(16, TrafficWire.MotionBytes);
    }

    [Fact]
    public void Paths_round_trip_their_geometry_to_the_centimetre_and_a_bad_block_is_refused()
    {
        var curve = Arc(new Vector3(1200.25f, 371.5f, -840.75f), 60f, 0f, 1.5f, 40);
        var paths = new[]
        {
            new TrafficWire.Path(11, 4, 1234.5f, TrafficPath.Simplify(curve, 0.05f)),
            new TrafficWire.Path(12, 0, 0f, [new Vector3(-5f, 0f, 3f)]),
        };
        var buf = new byte[TrafficWire.PathsSize(paths)];
        Assert.Equal(buf.Length, TrafficWire.WritePaths(buf, 3.25, 4_353_000.25, 462_000.5, 4_621_000.75, 0, paths));
        var h = TrafficWire.ReadHeader(buf)!.Value;
        Assert.Equal((TrafficWire.Block.Paths, 2, 4_353_000.25), (h.Block, h.Count, h.X));
        var got = TrafficWire.ReadPaths(buf, h.Count);
        Assert.Equal((11u, (byte)4, 1234.5f), (got[0].Id, got[0].Epoch, got[0].S0));
        Assert.Equal(paths[0].Points.Length, got[0].Points.Length);
        Assert.Equal(paths[0].Points[0], got[0].Points[0]);   // the first point in floats, exact
        for (int k = 0; k < got[0].Points.Length; k++)
            Assert.True(got[0].Points[k].DistanceTo(paths[0].Points[k]) < 0.009f, $"point {k}: {got[0].Points[k].DistanceTo(paths[0].Points[k]):F4} m");
        Assert.Single(got[1].Points);
        Assert.Null(TrafficWire.ReadHeader(buf.AsSpan(0, buf.Length - 1)));   // a step short
        Assert.Equal(22 + (paths[0].Points.Length - 1) * 6, TrafficWire.PathBytes(paths[0]));
    }

    // ---- the path a client follows ----

    /// <summary>Points round a circle of radius <paramref name="r"/> at <paramref name="c"/>, from angle a0 to a1, n of them.</summary>
    private static Vector3[] Arc(Vector3 c, float r, float a0, float a1, int n)
    {
        var p = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float a = a0 + (a1 - a0) * i / (n - 1);
            p[i] = c + new Vector3(r * Mathf.Cos(a), 0f, r * Mathf.Sin(a));
        }
        return p;
    }

    [Fact]
    public void A_straight_is_two_points_and_a_bend_keeps_what_it_needs()
    {
        var straight = new Vector3[50];
        for (int i = 0; i < 50; i++) straight[i] = new Vector3(0f, 0.1f * i, -4f * i);
        Assert.Equal(2, TrafficPath.Simplify(straight, 0.05f).Length);
        var dense = Arc(Vector3.Zero, 30f, 0f, Mathf.Pi / 2, 400);
        var kept = TrafficPath.Simplify(dense, 0.05f);
        Assert.InRange(kept.Length, 5, 40);
        // no dropped point is more than the tolerance off the line kept
        var path = new TrafficPath(0f, 0, kept);
        foreach (var p in dense)
        {
            float best = float.MaxValue;
            for (float s = 0; s <= path.Length; s += 0.05f) best = Mathf.Min(best, path.At(s, 0f).Pos.DistanceTo(p));
            Assert.True(best < 0.06f, $"{best:F3} m off");
        }
    }

    [Fact]
    public void A_long_straight_is_cut_into_steps_the_wire_can_carry_and_a_path_holds_64_points()
    {
        var kept = TrafficPath.Simplify(new[] { Vector3.Zero, new Vector3(0f, 0f, -1000f) }, 0.05f);
        Assert.Equal(5, kept.Length);   // 1 km in steps of at most 327 m: four steps
        var zigzag = new Vector3[300];
        for (int i = 0; i < 300; i++) zigzag[i] = new Vector3(i % 2 * 3f, 0f, -2f * i);
        Assert.Equal(TrafficWire.MaxPoints, TrafficPath.Simplify(zigzag, 0.05f).Length);
    }

    [Fact]
    public void A_distance_and_an_offset_put_the_vehicle_on_its_line_and_to_the_right_of_it()
    {
        // north 100 m, then east 50 m, starting 250 m along the route
        var path = new TrafficPath(250f, 3, [Vector3.Zero, new Vector3(0f, 0f, -100f), new Vector3(50f, 0f, -100f)]);
        Assert.Equal(150f, path.Length, 3);
        Assert.Equal(400f, path.End, 3);
        var (at, fwd) = path.At(300f, 0f);
        Assert.True(at.DistanceTo(new Vector3(0f, 0f, -50f)) < 1e-4f && fwd.DistanceTo(Vector3.Forward) < 1e-5f, $"{at}");
        // 1.5 m right of a north-going line is 1.5 m east
        Assert.True(path.At(300f, 1.5f).Pos.DistanceTo(new Vector3(1.5f, 0f, -50f)) < 1e-4f);
        // east-going, right is south (+Z)
        Assert.True(path.At(375f, 2f).Pos.DistanceTo(new Vector3(25f, 0f, -98f)) < 1e-4f);
        // before it and past it: held at its ends
        Assert.Equal(Vector3.Zero, path.At(100f, 0f).Pos);
        Assert.True(path.At(900f, 0f).Pos.DistanceTo(new Vector3(50f, 0f, -100f)) < 1e-4f);
        path.Shift(p => p + new Vector3(10f, 0f, 0f));
        Assert.True(path.At(300f, 0f).Pos.DistanceTo(new Vector3(10f, 0f, -50f)) < 1e-4f);
    }

    [Fact]
    public void A_path_with_a_jog_behind_its_head_puts_the_car_on_its_head()
    {
        // a lane line sampled every metre of route, stepping 3 m sideways at a join 5 m behind the head (#2062 P6): longer than
        // the route's 10 m, so counted in route metres the car was drawn short of its head
        var line = new System.Collections.Generic.List<Vector3>();
        for (int k = 10; k > 5; k--) line.Add(new Vector3(3f, 0f, k));
        for (int k = 5; k >= -20; k--) line.Add(new Vector3(0f, 0f, k));
        int head = line.FindIndex(p => p == Vector3.Zero);
        head = TrafficPath.TrimBehind(line, head, 10f);
        Assert.Equal(Vector3.Zero, line[head]);
        var path = new TrafficPath(100f - 10f, 1, line.ToArray());
        Assert.True(path.At(100f, 0f).Pos.DistanceTo(Vector3.Zero) < 1e-4f);
        Assert.True(path.At(110f, 0f).Pos.DistanceTo(new Vector3(0f, 0f, -10f)) < 1e-4f);

        // too short behind (the line bends tighter than the route): carried on straight back
        var shortLine = new System.Collections.Generic.List<Vector3> { new(0f, 0f, 4f), new(0f, 0f, 0f), new(0f, 0f, -5f) };
        int h = TrafficPath.TrimBehind(shortLine, 1, 10f);
        Assert.Equal(1, h);
        Assert.True(shortLine[0].DistanceTo(new Vector3(0f, 0f, 10f)) < 1e-4f);

        // a car just spawned 4.6 m into its route (#2353): the route clamps at its start, so the points behind it coincide there;
        // carried back along the first step with a length, the head is where the path's start (odometer - behind) puts it
        var spawned = new System.Collections.Generic.List<Vector3>();
        for (int k = 10; k > 0; k--) spawned.Add(new Vector3(0f, 0f, MathF.Min(k, 4.6f)));
        int sh = spawned.Count;
        for (int k = 0; k <= 20; k++) spawned.Add(new Vector3(0f, 0f, -k));
        sh = TrafficPath.TrimBehind(spawned, sh, 10f);
        Assert.Equal(Vector3.Zero, spawned[sh]);
        var fresh = new TrafficPath(50f - 10f, 1, spawned.ToArray());
        Assert.True(fresh.At(50f, 0f).Pos.DistanceTo(Vector3.Zero) < 1e-4f, $"drawn at {fresh.At(50f, 0f).Pos}");
        Assert.True(fresh.At(45f, 0f).Pos.DistanceTo(new Vector3(0f, 0f, 5f)) < 1e-4f);
    }
}
