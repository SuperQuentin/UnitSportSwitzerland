using UnitSport.Avatar.Face;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The first-person face mirror's timing (#2495, src/Avatar/Face/FaceMirrorWindow.cs).</summary>
public class FaceMirrorWindowTests
{
    private const double Dt = 1.0 / 60;

    private static void Run(FaceMirrorWindow w, double seconds, bool held, bool allowed = true)
    {
        for (double t = 0; t < seconds; t += Dt) w.Step(Dt, held, allowed);
    }

    [Fact]
    public void Away_until_a_face_is_held()
    {
        var w = new FaceMirrorWindow();
        Run(w, 1, held: false);
        Assert.False(w.Active);
        Assert.Equal(0f, w.Position);
    }

    [Fact]
    public void Slides_up_stays_while_held_then_lingers_and_slides_down()
    {
        var w = new FaceMirrorWindow();
        Run(w, FaceMirrorWindow.SlideInSeconds + 0.05, held: true);
        Assert.Equal(1f, w.Position);
        Run(w, 5, held: true);
        Assert.Equal(1f, w.Position);
        // the face is over: still up for the linger
        Run(w, FaceMirrorWindow.LingerSeconds - 0.1, held: false);
        Assert.Equal(1f, w.Position);
        // then it goes, and is away after the slide out
        Run(w, 0.2 + FaceMirrorWindow.SlideOutSeconds, held: false);
        Assert.False(w.Active);
    }

    [Fact]
    public void Slide_is_eased_and_monotonic()
    {
        var w = new FaceMirrorWindow();
        float last = 0;
        for (int i = 0; i < 40; i++)
        {
            w.Step(Dt, true, true);
            Assert.True(w.Position >= last);
            last = w.Position;
        }
        Assert.InRange(FaceMirrorWindow.Ease(0.5), 0.49, 0.51);
        Assert.Equal(0f, FaceMirrorWindow.Ease(0));
        Assert.Equal(1f, FaceMirrorWindow.Ease(1));
    }

    [Fact]
    public void A_new_pick_during_the_slide_out_brings_it_back_from_where_it_is()
    {
        var w = new FaceMirrorWindow();
        Run(w, 1, held: true);
        Run(w, FaceMirrorWindow.LingerSeconds + FaceMirrorWindow.SlideOutSeconds / 2, held: false);
        float mid = w.Position;
        Assert.InRange(mid, 0.05f, 0.95f);
        w.Step(Dt, true, true);
        // no jump: one frame later it is within one frame's slide of where it was
        Assert.True(System.Math.Abs(w.Position - mid) < 0.1f);
        Assert.True(w.Position >= mid);
        Run(w, 1, held: true);
        Assert.Equal(1f, w.Position);
    }

    [Fact]
    public void A_new_pick_during_the_linger_keeps_it_up_for_a_fresh_linger()
    {
        var w = new FaceMirrorWindow();
        Run(w, 1, held: true);
        Run(w, 1.5, held: false);
        w.Step(Dt, true, true);
        w.Step(Dt, false, true);
        Run(w, FaceMirrorWindow.LingerSeconds - 0.2, held: false);
        Assert.Equal(1f, w.Position);
    }

    [Fact]
    public void Not_allowed_sends_it_away_at_once_and_it_stays_away()
    {
        var w = new FaceMirrorWindow();
        Run(w, 1, held: true);
        w.Step(Dt, true, allowed: false);
        Assert.False(w.Active);
        Assert.Equal(0f, w.Position);
        Run(w, 1, held: true, allowed: false);
        Assert.False(w.Active);
    }

    [Fact]
    public void The_face_is_hidden_from_behind_and_seen_from_in_front()
    {
        Assert.False(FaceMirrorWindow.FaceHidden(0, false));
        Assert.True(FaceMirrorWindow.FaceHidden(180, false));
        Assert.False(FaceMirrorWindow.FaceHidden(30, true));
    }

    [Fact]
    public void Between_the_two_limits_the_state_holds_so_the_edge_does_not_flicker()
    {
        for (double deg = FaceMirrorWindow.SeenBelowDegrees + 0.5; deg < FaceMirrorWindow.HiddenAboveDegrees; deg += 0.5)
        {
            Assert.False(FaceMirrorWindow.FaceHidden(deg, false));
            Assert.True(FaceMirrorWindow.FaceHidden(deg, true));
        }
        // a camera wobbling round one limit changes state once
        bool hidden = false;
        int changes = 0;
        for (int i = 0; i < 200; i++)
        {
            double deg = FaceMirrorWindow.HiddenAboveDegrees + 3 * System.Math.Sin(i * 0.7);
            bool now = FaceMirrorWindow.FaceHidden(deg, hidden);
            if (now != hidden) changes++;
            hidden = now;
        }
        Assert.Equal(1, changes);
    }
}
