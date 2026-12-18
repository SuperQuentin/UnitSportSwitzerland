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
    private static (double Worst, int Through) Walk(double sendHz, double jitter, double loss, double frameDt, int seed)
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
                if (rng.NextDouble() >= loss) inFlight.Add((send + 0.03 + rng.NextDouble() * jitter, send));
            inFlight.Sort((a, b) => a.Arrive.CompareTo(b.Arrive));
            while (inFlight.Count > 0 && inFlight[0].Arrive <= now)
            {
                double t = inFlight[0].T;
                inFlight.RemoveAt(0);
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
}
