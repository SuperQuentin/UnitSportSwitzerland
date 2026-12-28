using Godot;
using UnitSport.Concert;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The concert recording's sums (src/Concert/RecordPlan.cs, linked in, #2833).</summary>
public class ConcertRecordTests
{
    [Fact]
    public void AFeedDrawsOnTheFirstFrameOfEachSlot()
    {
        int last = -1;
        Assert.True(RecordPlan.Due(0, ref last));   // at once
        Assert.False(RecordPlan.Due(0.016, ref last));
        Assert.True(RecordPlan.Due(0.034, ref last));
        Assert.False(RecordPlan.Due(0.050, ref last));
        Assert.True(RecordPlan.Due(0.20, ref last));   // under 30 fps: every frame
        Assert.True(RecordPlan.Due(0.25, ref last));
        // at 60 fps for a second: one picture a slot, none twice
        last = -1;
        int drawn = Enumerable.Range(0, 60).Count(k => RecordPlan.Due(k / 60.0 + 0.001, ref last));
        Assert.Equal(30, drawn);
    }

    [Fact]
    public void Frames_due_follow_the_clock_not_the_frames_drawn()
    {
        Assert.Equal(0, RecordPlan.Slot(-0.1));
        Assert.Equal(0, RecordPlan.Slot(0.033));
        Assert.Equal(1, RecordPlan.Slot(0.034));
        Assert.Equal(30, RecordPlan.Slot(1.0));
        Assert.Equal(108_000, RecordPlan.Slot(3600));
    }

    [Fact]
    public void Sound_is_padded_or_trimmed_only_past_the_tolerance()
    {
        Assert.Equal((0L, 0), RecordPlan.Align(48000, 4800, 52000, 7200));      // a burst's jitter
        Assert.Equal((40000L, 0), RecordPlan.Align(48000, 0, 88000, 7200));     // a hole: silence
        Assert.Equal((35200L, 0), RecordPlan.Align(48000, 4800, 88000, 7200));  // silence before what came
        Assert.Equal((0L, 9000), RecordPlan.Align(48000, 9000, 40000, 7200));   // surplus, never more than came
    }

    [Fact]
    public void Two_loud_buses_never_pass_full_scale()
    {
        Assert.Equal(16384, RecordPlan.Sample(0.5f));
        Assert.InRange(RecordPlan.Sample(2f), 32000, 32767);
        Assert.InRange(RecordPlan.Sample(-2f), -32767, -32000);
        Assert.Equal(0, RecordPlan.Sample(float.NaN));
        var to = new short[2];
        float gain = 1;
        RecordPlan.Mix([new Vector2(0.5f, -0.5f)], to, ref gain);
        Assert.Equal(new short[] { 16384, -16384 }, to);
    }

    [Fact]
    public void A_loud_song_is_turned_down_not_clipped()
    {
        // a sine that jumps from quiet to twice full scale and back
        const int n = 48000;
        var a = new Vector2[n];
        for (int i = 0; i < n; i++) a[i] = Vector2.One * MathF.Sin(i * 0.05f) * (i is > 12000 and < 24000 ? 2f : 0.5f);
        var to = new short[n * 2];
        float gain = 1;
        RecordPlan.Mix(a, to, ref gain);
        for (int i = 0; i < n; i++) Assert.InRange(MathF.Abs(to[2 * i] / 32767f), 0f, RecordPlan.Ceiling + 0.001f);
        for (int i = 14000; i < 23000; i++) Assert.Equal(a[i].X * RecordPlan.Ceiling / 2f, to[2 * i] / 32767f, 0.02f);   // its shape is kept
        Assert.Equal(1f, gain, 3);
        Assert.Equal(a[47000].X, to[94000] / 32767f, 0.001f);   // and the quiet part comes back untouched
    }

    [Fact]
    public void Surround_captures_fold_into_stereo()
    {
        // two rounds of 7.1 with a block of 1: front, centre + LFE, rear, side
        Vector2[] f = [new(0.1f, 0.2f), new(1f, 9f), new(0.1f, 0f), new(0f, 0.1f), new(0.3f, 0.3f), new(0f, 0f), new(0f, 0f), new(0f, 0f)];
        Assert.Equal(2, RecordPlan.Downmix(f, 4, 1));
        Assert.Equal(0.907f, f[0].X, 3);
        Assert.Equal(1.007f, f[0].Y, 3);
        Assert.Equal(new Vector2(0.3f, 0.3f), f[1]);
        Assert.Equal(8, RecordPlan.Downmix(f, 1, 1));
    }

    [Theory]
    [InlineData("my show", "my show")]
    [InlineData("../../etc/passwd", "etc_passwd")]
    [InlineData("a\\b:c*d?", "a_b_c_d")]
    [InlineData("CON", "_CON")]
    [InlineData("com1.backup", "_com1.backup")]
    [InlineData("...", "concert")]
    [InlineData(null, "concert")]
    public void Names_are_plain_file_names(string? wanted, string safe) => Assert.Equal(safe, RecordPlan.SafeName(wanted));

    [Fact]
    public void Names_are_short_and_never_overwrite()
    {
        Assert.Equal(RecordPlan.MaxName, RecordPlan.SafeName(new string('x', 300)).Length);
        Assert.Equal("a_3", RecordPlan.FreeName("a", n => n is "a" or "a_2"));
    }

    [Fact]
    public void Start_takes_a_name_and_a_size()
    {
        Assert.Equal((null, 1080), RecordPlan.ParseStart([]));
        Assert.Equal((null, 720), RecordPlan.ParseStart(["720"]));
        Assert.Equal(("my show", 720), RecordPlan.ParseStart(["my", "show", "720p"]));
        Assert.Equal(("encore", 1080), RecordPlan.ParseStart(["encore"]));
    }

    [Fact]
    public void X264_first_then_openh264_else_nothing()
    {
        Assert.Contains("libx264", RecordPlan.Encoder(" V....D libx264 H.264\n V....D libopenh264 x\n", 1080)!);
        var open = RecordPlan.Encoder(" V....D libopenh264 OpenH264\n", 1080)!;
        Assert.Contains("12M", open);
        Assert.Contains("7M", RecordPlan.Encoder(" V....D libopenh264 OpenH264\n", 720)!);
        Assert.Null(RecordPlan.Encoder(" V....D h264_nvenc NVIDIA\n", 720));
    }
}
