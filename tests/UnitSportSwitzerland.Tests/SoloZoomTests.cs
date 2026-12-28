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
        Assert.InRange(Run(ref zoom, 0.5f), SoloZoom.Narrow + 0.1f, 0.99f);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 2f), 3);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 1f, framed: false), 3);   // it has started: a glance's edge no longer matters
        Assert.Equal(1f, Run(ref zoom, 1.2f, solo: null));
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
        Assert.InRange(out1, SoloZoom.Narrow, 0.7f);   // eases out, no snap
        Assert.Equal(1f, Run(ref zoom, 2f));
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 2f, solo: 2), 3);   // the next one may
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
