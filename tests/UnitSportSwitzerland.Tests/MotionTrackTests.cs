using UnitSport.Audio.Cd.Motion;
using Xunit;

namespace UnitSportSwitzerland.Tests;

public class MotionTrackTests
{
    [Fact]
    public void Synth_reads_back_and_fades_round_the_gap()
    {
        var t = MotionTrack.Read(MotionTrack.Synth(20f))!;
        Assert.Equal(500, t.Frames);
        Assert.Equal(0.9f, t.DanceShare, 2);
        var p = new float[MotionTrack.Joints * 3];
        Assert.Equal(1f, t.SampleBody(5.0, p));
        Assert.InRange(p[(int)MotionJoint.Pelvis * 3 + 1], 0.91f, 0.94f);
        Assert.True(p[(int)MotionJoint.WristL * 3] < 0 && p[(int)MotionJoint.WristR * 3] > 0);
        Assert.InRange(t.SampleBody(9.9, p), 0.05f, 0.6f);
        Assert.Equal(0f, t.SampleBody(11.0, p));
        Assert.Equal(0f, t.SampleBody(-1, p));
        Assert.Equal(0f, t.SampleBody(99, p));
    }

    [Fact]
    public void Lips_stage_and_shots()
    {
        var t = MotionTrack.Read(MotionTrack.Synth(20f))!;
        Assert.Equal(1f, t.SampleLips(5.24, out var lips));
        Assert.InRange(lips.Open, 0.7f, 0.79f);
        Assert.Equal(1f, t.SampleStage(5.0, out var spot));
        Assert.Equal(2f * System.MathF.Sin(2f), spot.X, 1);
        Assert.Equal(0.5f * System.MathF.Sin(2.5f), spot.Yaw, 1);
        Assert.Equal(1, t.ShotAt(5.0));
        Assert.Equal(-1, t.ShotAt(21));
    }

    [Fact]
    public void Damaged_files_are_refused()
    {
        Assert.Null(MotionTrack.Read(new byte[40]));
        Assert.Null(MotionTrack.Read(System.Array.Empty<byte>()));
        Assert.Null(MotionTrack.Read(MotionTrack.Synth(5f)[..200]));
    }
}
