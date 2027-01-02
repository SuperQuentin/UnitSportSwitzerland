using System;
using UnitSport.Birds;
using Xunit;

namespace UnitSport.Tests;

public class SoloZoomTests
{
    private const float Deg = MathF.PI / 180f;

    private static float Step(ref SoloZoom zoom, out string? said, double? solo = 1, bool early = true, bool framed = true,
        bool kept = true, string? stop = null, float yaw = 0f, float pitch = 0f, bool vr = false) =>
        zoom.Update(0.1f, solo, early, framed, kept, stop, yaw, pitch, vr, out said);

    private static float Run(ref SoloZoom zoom, float seconds, double? solo = 1, bool early = true, bool framed = true,
        bool kept = true, string? stop = null, float yaw = 0f, float pitch = 0f, bool vr = false)
    {
        float f = 1f;
        for (float t = 0; t < seconds - 0.05f; t += 0.1f) f = Step(ref zoom, out _, solo, early, framed, kept, stop, yaw, pitch, vr);
        return f;
    }

    [Fact]
    public void Eases_in_when_looked_at_and_back_to_exactly_one()
    {
        var zoom = new SoloZoom();
        Assert.InRange(Run(ref zoom, 0.7f), SoloZoom.Narrow + 0.1f, 0.99f);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 2f), 3);
        Assert.Equal(1f, zoom.Weight, 3);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 1f, framed: false), 3);   // started: the start gate no longer matters
        Assert.Equal(1f, Run(ref zoom, 1.5f, solo: null));
        Assert.Equal(0f, zoom.Weight);   // the drawn offset is the turn times this, so exactly none
    }

    [Fact]
    public void A_hand_on_the_mouse_neither_delays_nor_ends_it()
    {
        var zoom = new SoloZoom();
        float f = 1f;
        for (int i = 0; i < 80; i++)
        {
            // a few counts back and forth every frame, and a slow sway of 4 degrees
            float yaw = (i % 2 == 0 ? 0.4f : -0.4f) * Deg + 4f * Deg * MathF.Sin(i * 0.1f);
            f = Step(ref zoom, out var said, yaw: yaw, pitch: (i % 3 - 1) * 0.3f * Deg);
            Assert.Equal(i == 0 ? "solo zoom starts" : null, said);
        }
        Assert.Equal(SoloZoom.Narrow, f, 3);
    }

    [Theory]
    [InlineData(10f, 0f)]
    [InlineData(0f, -9f)]
    [InlineData(6f, 6f)]
    public void A_deliberate_turn_ends_it(float yaw, float pitch)
    {
        var zoom = new SoloZoom();
        Run(ref zoom, 2.5f);
        float f = Step(ref zoom, out var said, yaw: yaw * Deg, pitch: pitch * Deg);
        Assert.Equal("solo zoom ends: turned away", said);
        Assert.InRange(f, SoloZoom.Narrow, 0.4f);   // eases out, no snap
    }

    [Theory]
    [InlineData("walking")]
    [InlineData("a menu or the mouse let go")]   // alt-tab: a moment is enough to end it, not for good
    [InlineData("a key or button")]
    public void It_starts_again_after_a_moment_of_calm(string what)
    {
        var zoom = new SoloZoom();
        Run(ref zoom, 2.5f);
        Step(ref zoom, out var said, stop: what);
        Assert.Equal($"solo zoom ends: {what}", said);
        Assert.Equal(1f, Run(ref zoom, 1.3f), 2);   // out first
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 2.5f), 3);
        var other = new SoloZoom();
        Run(ref other, 2.5f);
        Run(ref other, 0.1f, stop: what);
        Assert.Equal(1f, Run(ref other, 4f, early: false));   // under 3 s left: it stays ended
    }

    [Fact]
    public void Looking_about_is_not_calm()
    {
        var zoom = new SoloZoom();
        Run(ref zoom, 2.5f);
        Step(ref zoom, out _, yaw: 15f * Deg);
        float f = 1f;
        for (int i = 0; i < 40; i++) f = Step(ref zoom, out _, yaw: (i / 5 % 2 == 0 ? 15f : -15f) * Deg);
        Assert.Equal(1f, f);
        Assert.Equal(SoloZoom.Narrow, Run(ref zoom, 3.5f, yaw: 15f * Deg), 3);
    }

    [Fact]
    public void The_soloist_leaving_the_wider_gate_ends_it()
    {
        var zoom = new SoloZoom();
        Run(ref zoom, 2.5f);
        Step(ref zoom, out var said, framed: false, kept: false);
        Assert.Equal("solo zoom ends: the soloist left the view", said);
    }

    [Theory]
    [InlineData(false, null, "the soloist was not looked at")]
    [InlineData(true, "walking", "walking")]
    public void A_solo_that_passes_without_it_says_why_once(bool framed, string? stop, string why)
    {
        var zoom = new SoloZoom();
        for (int i = 0; i < 30; i++)
        {
            Assert.Equal(1f, Step(ref zoom, out var line, framed: framed, stop: stop));
            Assert.Null(line);
        }
        Step(ref zoom, out var said, solo: null);
        Assert.Equal($"no zoom this solo: {why}", said);
        Step(ref zoom, out said, solo: null);
        Assert.Null(said);
    }

    [Fact]
    public void Never_in_vr()
    {
        var zoom = new SoloZoom();
        Assert.Equal(1f, Run(ref zoom, 2f, vr: true));
        Assert.Equal(0f, zoom.Weight);
    }

    [Theory]
    [InlineData(1f, -1f)]
    [InlineData(-1f, 1f)]
    public void A_soloist_at_the_gate_s_edge_ends_inside_the_zoomed_frame(float side, float high)
    {
        // a level view north, the soloist just inside the gate, 0.2 m from the ring's middle
        float x = side * MathF.Tan(SoloZoom.Across * 0.99f) * 20f, y = high * MathF.Tan(SoloZoom.Up * 0.99f) * 20f;
        Assert.True(SoloZoom.Framed(x, y, -20f));
        var zoom = new SoloZoom();
        Run(ref zoom, 3f);
        var (yaw, pitch) = SoloZoom.Turn(0f, 0f, -1f, x, y, -20f);
        float soloistYaw = MathF.Atan2(-(x + 0.2f), 20f), soloistPitch = MathF.Atan2(y, MathF.Sqrt((x + 0.2f) * (x + 0.2f) + 400f));
        float halfHigh = MathF.Atan(MathF.Tan(34f * Deg) * SoloZoom.Narrow);
        Assert.InRange(MathF.Abs(soloistPitch - pitch * zoom.Weight), 0f, 0.25f * halfHigh);
        Assert.InRange(MathF.Abs(soloistYaw - yaw * zoom.Weight), 0f, 0.25f * halfHigh);
    }

    [Fact]
    public void Framed_is_ahead_and_near_the_middle()
    {
        Assert.True(SoloZoom.Framed(0f, -1.6f, -20f));
        Assert.False(SoloZoom.Framed(0f, 0f, 20f));
        Assert.False(SoloZoom.Framed(12f, 0f, -20f));
        Assert.False(SoloZoom.Framed(0f, -12f, -20f));
        Assert.True(SoloZoom.Framed(12f, 0f, -20f, SoloZoom.Slack + 5f * Deg));
    }
}
