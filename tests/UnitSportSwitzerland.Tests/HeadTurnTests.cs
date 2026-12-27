using System;
using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A moving head following somebody (<see cref="FixtureType.Turn"/>, #2597): the shortest way, by either side of its yoke.</summary>
public class HeadTurnTests
{
    private static readonly FixtureType Head = FixtureType.Spot;

    private static (double X, double Y, double Z) Beam(float pan, float tilt)
    {
        double p = pan * Math.PI / 180, t = tilt * Math.PI / 180;
        return (Math.Sin(p) * Math.Sin(t), Math.Cos(t), Math.Cos(p) * Math.Sin(t));
    }

    [Fact]
    public void EitherWayIsTheSameBeamWithinTheRange()
    {
        for (float was = -260; was <= 260; was += 20)
            foreach (float side in new[] { 30f, -30f })
                for (float pan = -180; pan <= 180; pan += 5)
                {
                    var (p, t) = Head.Turn(pan, 40f, (was, side));
                    Assert.InRange(p, -Head.PanRange / 2, Head.PanRange / 2);
                    var a = Beam(pan, 40f);
                    var b = Beam(p, t);
                    Assert.True(Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z) < 1e-4, $"pan {pan} from {was}: {p}, {t}");
                }
    }

    [Fact]
    public void SomebodyWalkingBehindTheYokeIsFollowedWithoutAWholeTurn()
    {
        // the singer upstage of the front truss, from one side to the other and a little in front of it, there and back
        var was = (Pan: 0f, Tilt: 0f);
        bool first = true;
        for (int i = 0; i <= 2000; i++)
        {
            double a = Math.PI + Math.Sin(i * Math.PI / 500) * 1.9;
            float pan = (float)(Math.Atan2(Math.Sin(a), Math.Cos(a)) * 180 / Math.PI);
            var now = Head.Turn(pan, 35f, was);
            if (!first) Assert.True(Math.Abs(now.Pan - was.Pan) + Math.Abs(now.Tilt - was.Tilt) < 2f, $"step {i}: {was} -> {now}");
            (was, first) = (now, false);
        }
    }
}
