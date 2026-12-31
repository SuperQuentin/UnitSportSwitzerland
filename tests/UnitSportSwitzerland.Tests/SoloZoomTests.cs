using System;
using UnitSport.Birds;
using Xunit;

namespace UnitSport.Tests;

public class SoloZoomTests
{
    private static float Run(ref SoloZoom zoom, float seconds, double? solo = 1, bool framed = true, bool allowed = true, bool acted = false, bool vr = false)
    {
        float f = 1f;
        for (float t = 0; t < seconds; t += 0.1f) f = zoom.Update(0.1f, solo, framed, allowed, acted, vr);
        return f;
    }

    [Fact]
    public void Eases_in_when_looked_at_and_back_to_exactly_one()
    {
        var zoom = new SoloZoom();
        Assert.InRange(Run(ref zoom, 0.7f), SoloZoom.Narrow + 0.1f, 0.99f);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 2f), 3);
        Assert.Equal(1f, zoom.Weight, 3);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 1f, framed: false), 3);   // it has started: a glance's edge no longer matters
        Assert.Equal(1f, Run(ref zoom, 1.5f, solo: null));
        Assert.Equal(0f, zoom.Weight);
    }

    [Fact]
    public void Does_not_start_unframed_disallowed_or_while_the_player_acts()
    {
        var zoom = new SoloZoom();
        Assert.Equal(1f, Run(ref zoom, 2f, framed: false));
        Assert.Equal(1f, Run(ref zoom, 2f, allowed: false));
        Assert.Equal(1f, Run(ref zoom, 2f, acted: true));
        Assert.Equal(1f, Run(ref zoom, 2f, solo: null));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Once_ended_it_does_not_start_again_in_that_solo(bool acted, bool allowed)
    {
        var zoom = new SoloZoom();
        Run(ref zoom, 2f);
        float out1 = zoom.Update(0.1f, 1, true, allowed, acted, false);
        Assert.InRange(out1, SoloZoom.Narrow, 0.4f);   // eases out, no snap
        Assert.Equal(1f, Run(ref zoom, 2f));
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 2f, solo: 2), 3);   // the next one may
    }

    [Theory]
    [InlineData(1f, -1f)]
    [InlineData(-1f, 1f)]
    public void A_soloist_at_the_gate_s_edge_ends_inside_the_zoomed_frame(float side, float high)
    {
        // a level view north, the soloist just inside the gate, 0.2 m from the ring's middle
        float x = side * MathF.Tan(24.9f * MathF.PI / 180f) * 20f, y = high * MathF.Tan(14.9f * MathF.PI / 180f) * 20f;
        Assert.True(SoloZoom.Framed(x, y, -20f));
        var zoom = new SoloZoom();
        Run(ref zoom, 3f);
        var (yaw, pitch) = SoloZoom.Turn(0f, 0f, -1f, x, y, -20f);
        yaw *= zoom.Weight;
        pitch *= zoom.Weight;
        float soloistYaw = MathF.Atan2(-(x + 0.2f), 20f), soloistPitch = MathF.Atan2(y, MathF.Sqrt((x + 0.2f) * (x + 0.2f) + 400f));
        float halfHigh = MathF.Atan(MathF.Tan(34f * MathF.PI / 180f) * SoloZoom.Narrow);
        Assert.InRange(MathF.Abs(soloistPitch - pitch), 0f, 0.25f * halfHigh);
        Assert.InRange(MathF.Abs(soloistYaw - yaw), 0f, 0.25f * halfHigh);
        Run(ref zoom, 2f, solo: null);
        Assert.Equal(0f, zoom.Weight);   // the offset is the turn times this, so exactly none
    }

    [Fact]
    public void Never_in_vr()
    {
        var zoom = new SoloZoom();
        Assert.Equal(1f, Run(ref zoom, 2f, vr: true));
    }

    [Fact]
    public void Framed_is_ahead_and_near_the_middle()
    {
        Assert.True(SoloZoom.Framed(0f, -1.6f, -20f));
        Assert.False(SoloZoom.Framed(0f, 0f, 20f));
        Assert.False(SoloZoom.Framed(12f, 0f, -20f));
        Assert.False(SoloZoom.Framed(0f, -8f, -20f));
    }
}
