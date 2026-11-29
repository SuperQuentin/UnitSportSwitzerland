using System;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using UnitSport.World;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Dead reckoning along a path (#2062 P3, <c>TrafficMotion</c>), the path and motion records (<c>TrafficWire</c>), and the
/// edge keys a path names its legs by, the same on every peer whatever its origin.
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
    public void Paths_round_trip_and_a_bad_block_is_refused()
    {
        var paths = new[]
        {
            new TrafficWire.Path(11, 4, [new(123456789012L, -987654321098L, 84.37f, true), new(-987654321098L, 5L, 12.04f, false)]),
            new TrafficWire.Path(12, 0, []),
        };
        var buf = new byte[TrafficWire.PathsSize(paths)];
        Assert.Equal(buf.Length, TrafficWire.WritePaths(buf, 3.25, paths));
        var h = TrafficWire.ReadHeader(buf)!.Value;
        Assert.Equal((TrafficWire.Block.Paths, 2), (h.Block, h.Count));
        var got = TrafficWire.ReadPaths(buf, h.Count);
        Assert.Equal(2, got.Length);
        Assert.Equal((11u, (byte)4, 2), (got[0].Id, got[0].Epoch, got[0].Legs.Length));
        Assert.True(got[0].Legs[0].Names(123456789012L, -987654321098L, 84.37f));
        Assert.True(got[0].Legs[0].Forward && !got[0].Legs[1].Forward);
        Assert.Equal(12.0f, got[0].Legs[1].Length, 3);
        Assert.Empty(got[1].Legs);
        Assert.Null(TrafficWire.ReadHeader(buf.AsSpan(0, buf.Length - 1)));   // a leg short
        Assert.Equal(6 + 2 * 19, TrafficWire.PathBytes(paths[0]));
    }

    [Fact]
    public void An_edge_ref_names_an_edge_by_its_ends_and_its_length_to_the_decimetre()
    {
        var e = new TrafficWire.EdgeRef(1, 2, 84.4f, true);
        Assert.True(e.Names(1, 2, 84.449f) && e.Names(1, 2, 84.351f));
        Assert.False(e.Names(1, 2, 84.5f));    // a junction path between the same ends
        Assert.False(e.Names(2, 1, 84.4f));    // the other way round is not the same record order
        Assert.False(e.Names(1, 3, 84.4f));
    }

    // ---- the keys every peer names a leg by ----

    private static readonly CubeKey Geneva = LeafFrames.LeafAt(46.2075, 6.1490);

    /// <summary>
    /// Two peers with their own origins (one at the leaf, one 3 km away and so turned by the Earth's curve, as an anchor frame
    /// is) place a road record of the leaf and key its ends: the keys are the same (they come from the record and the leaf's
    /// anchor in doubles, never from a peer's frame), and the edge's length agrees far inside the wire's decimetre, so
    /// <see cref="TrafficWire.EdgeRef.Names"/> matches the server's leg on either peer.
    /// </summary>
    [Fact]
    public void Two_peers_with_different_origins_name_a_leafs_road_edge_alike()
    {
        var anchor = Geneva.Anchor;
        var tile = TilePlace.OnAnchor(new RoadTile { Id = default, Segments = [] }, Geneva);
        var peers = new[]
        {
            OriginFrame.AnchorAt(anchor.ToEcef(0, 0, 0)),
            OriginFrame.AnchorAt(anchor.ToEcef(3000, 0, -1500)),
            OriginFrame.AnchorAt(anchor.ToEcef(-250, 0, 400)),
        };
        // a road record in the leaf's frame: a curve of 30 points over ~180 m, rising 6 m
        var points = new (float X, float Y, float Z)[30];
        for (int i = 0; i < points.Length; i++)
        {
            float u = i / (float)(points.Length - 1);
            points[i] = (-80f + 160f * u, 372f + 6f * u, 140f - 60f * u * u);
        }
        TrafficWire.EdgeRef? server = null;
        foreach (var frame in peers)
        {
            var place = TilePlace.Of(frame, tile);
            long start = place.Key(points[0].X, points[0].Y, points[0].Z), end = place.Key(points[^1].X, points[^1].Y, points[^1].Z);
            float length = 0f;
            for (int i = 1; i < points.Length; i++)
                length += place.World(points[i].X, points[i].Y, points[i].Z).DistanceTo(place.World(points[i - 1].X, points[i - 1].Y, points[i - 1].Z));
            if (server is null)
            {
                // what goes on the wire: the length to the decimetre
                var buf = new byte[TrafficWire.PathsSize([new TrafficWire.Path(1, 0, [new(start, end, length, true)])])];
                TrafficWire.WritePaths(buf, 0, [new TrafficWire.Path(1, 0, [new(start, end, length, true)])]);
                server = TrafficWire.ReadPaths(buf, 1)[0].Legs[0];
                continue;
            }
            Assert.True(server.Value.Names(start, end, length), $"{frame}: {start}/{end} {length:F4} m vs {server}");
            Assert.Equal(server.Value.KeyStart, start);
            Assert.Equal(server.Value.KeyEnd, end);
        }
    }
}
