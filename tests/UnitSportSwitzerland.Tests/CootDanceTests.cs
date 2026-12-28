using UnitSport.Birds;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The coot dance (#3290): who sets it off, its rest, and the choreography every peer plays.</summary>
public class CootDanceTests
{
    [Theory]
    [InlineData(0, 20, true)]     // straight ahead
    [InlineData(11, 20, true)]    // 29 degrees off
    [InlineData(20, 20, false)]   // 45 degrees off
    [InlineData(0, 46, false)]    // too far
    [InlineData(0, -20, false)]   // behind
    public void Facing_is_near_and_in_front(float dx, float dz, bool faced) =>
        Assert.Equal(faced, CootDance.Faces(dx, dz, 0, 1));

    [Fact]
    public void A_steady_look_starts_the_dance_and_then_it_rests()
    {
        var watch = new CootDance.Watch();
        for (int i = 0; i < 5; i++) Assert.False(watch.Update(i * 0.1, true, 0.1f));
        Assert.True(watch.Update(0.5, true, 0.1f));
        double restEnd = 0.5 + CootDance.Duration + CootDance.Cooldown;
        for (double t = 0.6; t < restEnd; t += 0.1) Assert.False(watch.Update(t, true, 0.1f));
        bool again = false;
        for (int i = 0; i < 7; i++) again |= watch.Update(restEnd + i * 0.1, true, 0.1f);
        Assert.True(again);
    }

    [Fact]
    public void Looking_away_starts_the_count_over()
    {
        var watch = new CootDance.Watch();
        for (int i = 0; i < 20; i++) Assert.False(watch.Update(i * 0.1, i % 5 != 4, 0.1f));
    }

    [Fact]
    public void A_broken_dance_rests_from_when_it_broke()
    {
        var watch = new CootDance.Watch { RestUntil = 1000 };
        watch.Broken(10);
        Assert.Equal(10 + CootDance.Cooldown, watch.RestUntil);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(20)]
    public void Dancers_keep_apart_on_the_ring(int count)
    {
        float radius = CootDance.RingRadius(count);
        for (float t = 0; t <= CootDance.Duration; t += 0.25f)
        {
            float a = CootDance.Pose(t, 0, count, radius).Angle, b = CootDance.Pose(t, 1, count, radius).Angle;
            Assert.True(2 * radius * MathF.Abs(MathF.Sin((b - a) / 2)) > 0.6f);
        }
    }

    [Fact]
    public void The_pose_moves_without_jumps_and_ends_folded()
    {
        const float dt = 1f / 60f;
        for (int index = 0; index < 2; index++)
        {
            var before = CootDance.Pose(CootDance.Gather, index, 6, 1f);
            for (float t = CootDance.Gather + dt; t <= CootDance.Duration; t += dt)
            {
                var now = CootDance.Pose(t, index, 6, 1f);
                Assert.True(MathF.Abs(MathF.IEEERemainder(now.Angle - before.Angle, MathF.Tau)) < 0.05f, $"angle at {t}");
                Assert.True(MathF.Abs(now.Hop - before.Hop) < 0.04f, $"hop at {t}");
                before = now;
            }
            var end = CootDance.Pose(CootDance.Duration, index, 6, 1f);
            Assert.False(end.Wings);
            Assert.Equal(0f, end.Hop, 3);
        }
    }

    [Fact]
    public void The_same_moment_is_the_same_pose() => Assert.Equal(CootDance.Pose(23.7f, 3, 7, 1.2f), CootDance.Pose(23.7f, 3, 7, 1.2f));
}
