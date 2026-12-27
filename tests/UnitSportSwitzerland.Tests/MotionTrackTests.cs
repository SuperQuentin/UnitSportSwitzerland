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
    public void Made_up_moves_are_given_only_when_asked_for()
    {
        var t = MotionTrack.Read(MotionTrack.Synth(20f, guess: true))!;
        var p = new float[MotionTrack.Joints * 3];
        Assert.Equal(0.9f, t.DanceShare, 2);
        Assert.Equal(0.1f, t.GuessShare, 2);
        Assert.Equal(0f, t.SampleBody(11.0, p));
        Assert.Equal(1f, t.SampleBody(11.0, p, guess: true));
        Assert.Equal(1f, t.SampleBody(9.9, p, guess: true));   // no fade where the made up part joins
        Assert.True(t.GuessedAt(11.0) && !t.GuessedAt(5.0) && !t.GuessedAt(-1) && !t.GuessedAt(99));
        Assert.Equal(0f, t.SampleLips(11.0, out _));
    }

    [Fact]
    public void Hands_open_and_close_and_are_unknown_in_a_gap()
    {
        var t = MotionTrack.Read(MotionTrack.Synth(20f, guess: true))!;
        var (l, r) = t.SampleHands(5.24);   // the right arm is up
        Assert.InRange(l, 0f, 0.01f);
        Assert.InRange(r, 0.99f, 1f);
        Assert.Equal((-1f, -1f), t.SampleHands(11.0));
        Assert.True(t.SampleHands(11.24, guess: true).R > 0.98f);
        Assert.Equal((-1f, -1f), t.SampleHands(99));
    }

    [Fact]
    public void A_file_from_before_the_hands_still_plays()
    {
        // version 1: the same frames without their last two bytes
        using var zip = new System.IO.Compression.GZipStream(new System.IO.MemoryStream(MotionTrack.Synth(4f)), System.IO.Compression.CompressionMode.Decompress);
        using var all = new System.IO.MemoryStream();
        zip.CopyTo(all);
        var raw = all.ToArray();
        raw[4] = 1;
        using var to = new System.IO.MemoryStream();
        using (var w = new System.IO.Compression.GZipStream(to, System.IO.Compression.CompressionLevel.Fastest, true))
        {
            w.Write(raw, 0, 14);
            for (int i = 14; i < raw.Length; i += MotionTrack.FrameBytes) w.Write(raw, i, MotionTrack.FrameBytes - 2);
        }
        var old = MotionTrack.Read(to.ToArray())!;
        var now = MotionTrack.Read(MotionTrack.Synth(4f))!;
        float[] a = new float[MotionTrack.Joints * 3], b = new float[MotionTrack.Joints * 3];
        Assert.Equal(now.SampleBody(3.3, b), old.SampleBody(3.3, a));
        Assert.Equal(b, a);
        now.SampleLips(3.3, out var lips);
        old.SampleLips(3.3, out var was);
        Assert.Equal(lips, was);
        Assert.Equal((-1f, -1f), old.SampleHands(3.3));
    }

    [Fact]
    public void A_hand_microphone_is_in_its_hand_through_the_gaps_and_none_is_the_headset()
    {
        var plain = MotionTrack.Read(MotionTrack.Synth(40f))!;
        Assert.False(plain.HandMic);
        Assert.Equal(-1, plain.MicHandAt(5.0));
        var t = MotionTrack.Read(MotionTrack.Synth(40f, mic: true))!;
        Assert.True(t.HandMic);
        Assert.Equal((0, 0, 1, 1), (t.MicHandAt(5.0), t.MicHandAt(11.0), t.MicHandAt(25.0), t.MicHandAt(31.0)));
        Assert.Equal((0, 1), (t.MicHandAt(-1), t.MicHandAt(99)));
        // the other parts read as without it
        Assert.Equal(plain.DanceShare, t.DanceShare);
        Assert.Equal(plain.LipShare, t.LipShare);
        Assert.Equal(0f, t.SampleBody(11.0, new float[MotionTrack.Joints * 3]));
    }

    [Fact]
    public void Damaged_files_are_refused()
    {
        Assert.Null(MotionTrack.Read(new byte[40]));
        Assert.Null(MotionTrack.Read(System.Array.Empty<byte>()));
        Assert.Null(MotionTrack.Read(MotionTrack.Synth(5f)[..200]));
    }
}
