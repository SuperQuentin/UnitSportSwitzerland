using UnitSport.Airports.Ramp;
using Xunit;

namespace UnitSport.Tests.Ramp;

/// <summary>A driven fire engine's aim in ten bits (#3163).</summary>
public class WaterAimTests
{
    [Fact]
    public void AnAimComesBackNearlyAsItWas()
    {
        for (float yaw = -1.9f; yaw <= 1.9f; yaw += 0.1f)
            for (float far = 9; far <= 72; far += 3)
            {
                int bits = WaterAim.Pack(yaw, far);
                Assert.InRange(bits, 0, 1023);
                var (y, f) = WaterAim.Of(bits);
                Assert.Equal(yaw, y, 0.035f);
                Assert.Equal(far, f, 2.2f);
            }
    }

    [Fact]
    public void WhatIsOutOfReachIsTheNearestInIt()
    {
        Assert.Equal(WaterAim.Pack(1.9f, 72), WaterAim.Pack(3, 500));
        Assert.Equal(WaterAim.Pack(-1.9f, 9), WaterAim.Pack(-3, 0));
    }
}
