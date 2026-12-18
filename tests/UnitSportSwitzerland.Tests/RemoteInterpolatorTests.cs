using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A remote body through a street door (#2342): the interior lies far from the street, so its states jump there, a teleport
/// for the interpolator. Drawn where the door maps it, the walk must go on at walking pace: the teleport is shown when the render
/// clock reaches it, not the moment its state arrives (that put the body a whole render delay ahead, 0.1-0.8 m, at the sill).
/// </summary>
public class RemoteInterpolatorTests
{
    private static readonly GlobalPos Street = GlobalPos.FromLv95(2_600_000, 1_200_000, 500);
    private const double Away = 200;   // where the "interior" lies, m east of the street: a teleport (over 25 m), near enough that the Earth's curve is a few millimetres

    /// <summary>The worst step of the drawn body in the door's frame (the inside mapped back onto the street) over v·dt, and the teleports drawn.</summary>
    private static (double Worst, int Through) Walk(double sendHz, double jitter, double loss, double frameDt, int seed, double lost = 0, bool bridge = false)
    {
        const float v = 1.9f;
        var rng = new Random(seed);
        var ip = new RemoteInterpolator();
        var inFlight = new List<(double Arrive, double T)>();
        double send = 0, worst = 0;
        int through = 0;
        GlobalPos? prev = null;
        bool wasIn = false;
        GlobalPos Truth(double t) { var p = Street.Moved(v * t, 0); return t >= 2.0 ? p.Moved(Away, 0) : p; }
        for (double now = 0; now < 4; now += frameDt)
        {
            for (; send <= now; send += 1 / sendHz)
                if (rng.NextDouble() >= loss && (send < 2 - lost || send >= 2)) inFlight.Add((send + 0.03 + rng.NextDouble() * jitter, send));
            inFlight.Sort((a, b) => a.Arrive.CompareTo(b.Arrive));
            while (inFlight.Count > 0 && inFlight[0].Arrive <= now)
            {
                double t = inFlight[0].T;
                inFlight.RemoveAt(0);
                // FootPlayer.BridgeDoor: the first state beyond the door, given on this side as well, just before its time
                if (bridge && ip.Newest is { } last && last.P.DistanceTo(Truth(t)) > RemoteInterpolator.TeleportMetres)
                {
                    ip.BeginCorrection(now);
                    ip.Push(t - 1e-4, now, Truth(t).Moved(-Away, 0), new Vector3(v, 0, 0), 0f);
                    ip.EndCorrection();
                }
                // the door is known (FootPlayer.BridgeDoor finds it built), bridged or not
                if (ip.Newest is { } before && before.P.DistanceTo(Truth(t)) > RemoteInterpolator.TeleportMetres) ip.Door(Basis.Identity);
                ip.BeginCorrection(now);
                ip.Push(t, now, Truth(t), new Vector3(v, 0, 0), 0f);
                ip.EndCorrection();
            }
            if (!ip.HasData) continue;
            var (drawn, _) = ip.Sample(now, (float)frameDt);
            bool inside = drawn.DistanceTo(Street) > Away / 2;
            if (inside && !wasIn) through++;
            wasIn = inside;
            var onStreet = inside ? drawn.Moved(-Away, 0) : drawn;
            if (prev is { } q && now > 0.5) worst = Math.Max(worst, onStreet.DistanceTo(q) / (v * frameDt));
            prev = onStreet;
        }
        return (worst, through);
    }

    [Theory]
    [InlineData(30, 0.01, 0.0, 1 / 60.0, 1)]    // a quiet loopback
    [InlineData(30, 0.06, 0.05, 1 / 60.0, 2)]   // jitter and loss
    [InlineData(10, 0.15, 0.1, 1 / 30.0, 3)]    // a loaded server sending a tenth of a second apart, a slow client
    public void A_walker_through_a_door_keeps_walking_pace(double hz, double jitter, double loss, double frameDt, int seed)
    {
        var (worst, through) = Walk(hz, jitter, loss, frameDt, seed);
        Assert.Equal(1, through);
        Assert.True(worst < 1.5, $"worst step {worst:F2} x v*dt");
    }

    /// <summary>
    /// The states of the last 0.6 s before the door are lost (a loaded server's): carried on its velocity, the last one this side
    /// stops after 250 ms and the rest jumped at the teleport. Given the first state beyond, carried back by the door's map
    /// (<c>FootPlayer.BridgeDoor</c>), the walk to the sill is drawn from states.
    /// </summary>
    [Fact]
    public void A_walker_whose_last_states_before_the_door_are_lost_keeps_walking_pace_when_bridged()
    {
        var (worst, through) = Walk(30, 0.01, 0, 1 / 60.0, 4, lost: 0.6, bridge: true);
        Assert.Equal(1, through);
        // the catch-up after 0.6 s lost is eased (~100 ms) as anywhere: SelfCheck allows a sender's hitch 3.5 x v*dt
        Assert.True(worst < 4, $"worst step {worst:F2} x v*dt");
        Assert.True(Walk(30, 0.01, 0, 1 / 60.0, 4, lost: 0.6).Worst > 5, "unbridged, the gap shows at the cut");
    }

    /// <summary>
    /// A loaded server stands 0.6 s (its bot moves 8 physics steps in that time, its states say walking pace), then sends a
    /// burst; the client's frame after it is reported 133 ms long (Godot's delta stops there) though its copy was drawn 33 ms
    /// before (the stall came before that draw in the last frame). The correction the burst made must ease over the time
    /// that really passed: eased over the frame delta, 80 % of it showed in one frame, 0.4 m at a door (#2342).
    /// </summary>
    [Fact]
    public void A_correction_eases_over_the_real_time_between_draws_not_the_frame_delta()
    {
        const float v = 1.9f;
        var ip = new RemoteInterpolator();
        var p0 = Street;
        double worst = 0;
        GlobalPos? prev = null;
        // the sender's clock and where its body is: walking, then 0.6 s standing still in a stall (0.25 m of catch-up), walking on
        double Along(double t) => t < 1 ? v * t : t < 1.6 ? v + 0.25 * (t - 1) / 0.6 : v + 0.25 + v * (t - 1.6);
        var pending = new List<double>();
        for (double s = 0; s < 3; s += 1 / 30.0) if (s < 1 || s >= 1.6) pending.Add(s);
        double frame = 1 / 60.0;
        bool lie = false;
        for (double now = 0.05; now < 3; now += frame)
        {
            bool burst = false;
            while (pending.Count > 0 && pending[0] + 0.03 <= now)
            {
                double t = pending[0];
                pending.RemoveAt(0);
                burst |= t >= 1.6 && t < 1.6 + 1 / 30.0;
                ip.BeginCorrection(now);
                ip.Push(t, now, p0.Moved(Along(t), 0), new Vector3(v, 0, 0), 0f);
                ip.EndCorrection();
            }
            lie = burst;
            if (!ip.HasData) continue;
            var (drawn, _) = ip.Sample(now, lie ? 0.133f : (float)frame);
            if (prev is { } q && now > 0.5) worst = Math.Max(worst, drawn.DistanceTo(q) - 6 * frame);
            prev = drawn;
        }
        Assert.True(worst < 0.1, $"worst step {worst:F2} m over a runner's");
    }
}
