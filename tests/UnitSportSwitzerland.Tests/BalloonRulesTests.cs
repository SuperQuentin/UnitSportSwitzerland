using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

public class BalloonRulesTests
{
    private static readonly BalloonFacts Fine = new(true, false, 2, true, BalloonRules.ConsentYes, false, false, false, false, false, false,
        false, false, false, false, 0);

    [Fact]
    public void A_person_in_front_who_allows_it_goes_up() => Assert.Equal(BalloonRefusal.None, BalloonRules.Check(Fine));

    [Fact]
    public void Every_refusal_of_the_design()
    {
        void Is(BalloonRefusal why, BalloonFacts f) => Assert.Equal(why, BalloonRules.Check(f));
        Is(BalloonRefusal.NoTarget, default);
        Is(BalloonRefusal.TooFar, Fine with { Distance = BalloonRules.Reach + BalloonRules.ReachSlack + 0.1 });
        Is(BalloonRefusal.TooFar, Fine with { Distance = double.NaN });
        Is(BalloonRefusal.NotAPerson, Fine with { Person = false });
        Is(BalloonRefusal.NoConsent, Fine with { Consent = BalloonRules.ConsentNo });
        Is(BalloonRefusal.NotReady, Fine with { Consent = 0 });
        Is(BalloonRefusal.InVehicle, Fine with { InVehicle = true });
        Is(BalloonRefusal.Seated, Fine with { Seated = true });
        Is(BalloonRefusal.Aboard, Fine with { Aboard = true });
        Is(BalloonRefusal.Indoors, Fine with { Indoors = true });
        Is(BalloonRefusal.Downed, Fine with { Downed = true });
        Is(BalloonRefusal.Swimming, Fine with { Swimming = true });
        Is(BalloonRefusal.Racing, Fine with { Racing = true });
        Is(BalloonRefusal.InMatch, Fine with { InMatch = true });
        Is(BalloonRefusal.Busy, Fine with { Busy = true });
        Is(BalloonRefusal.AlreadyUp, Fine with { Up = true });
        Is(BalloonRefusal.Cooldown, Fine with { CooldownLeft = 1 });
    }

    [Fact]
    public void Tying_oneself_needs_no_consent_and_no_reach() =>
        Assert.Equal(BalloonRefusal.None, BalloonRules.Check(Fine with { Self = true, Consent = BalloonRules.ConsentNo, Distance = 0 }));

    [Fact]
    public void A_moving_one_seen_late_over_a_slow_link_is_still_in_reach()
    {
        float still = BalloonRules.Reach + BalloonRules.ReachSlack;
        // running at 5 m/s, a 150 ms one-way link: there and back plus the drawing delay is some 2 m on
        Assert.Equal(BalloonRefusal.None, BalloonRules.Check(Fine with { Distance = still + 2, Speed = 5 }));
        Assert.Equal(BalloonRefusal.TooFar, BalloonRules.Check(Fine with { Distance = still + 2 }));
        // a claimed huge speed does not reach across the map
        Assert.Equal(BalloonRefusal.TooFar, BalloonRules.Check(Fine with { Distance = still + BalloonRules.LagCapM + 0.1, Speed = 1000 }));
    }

    [Fact]
    public void Each_refusal_says_why()
    {
        foreach (BalloonRefusal why in Enum.GetValues<BalloonRefusal>())
            if (why != BalloonRefusal.None) Assert.NotEqual("", BalloonRules.Message(why, false));
    }

    [Fact]
    public void The_flight_hovers_while_filling_then_climbs_to_the_top()
    {
        Assert.Equal(0f, BalloonRules.Height(0));
        Assert.Equal(BalloonRules.HoverM, BalloonRules.Height(BalloonRules.InflateSeconds), 3);
        float last = 0, fastest = 0;
        float t = 0;
        for (; BalloonRules.Height(t) < BalloonRules.TopM; t += 0.05f)
        {
            float h = BalloonRules.Height(t);
            Assert.True(h >= last, $"never down ({last} -> {h} at {t})");
            fastest = Math.Max(fastest, (h - last) / 0.05f);
            last = h;
        }
        Assert.InRange(t, 25f, 40f);
        Assert.InRange(fastest, BalloonRules.MaxSpeed - 1, BalloonRules.MaxSpeed + 1);
        Assert.Equal(0f, BalloonRules.Drift(1f));
        Assert.Equal(1f, BalloonRules.Drift(20f));
    }

    [Fact]
    public void A_target_is_left_alone_for_a_while()
    {
        var c = new BalloonCooldowns();
        Assert.Equal(0, c.Left(5, 100));
        c.Start(5, 100);
        Assert.Equal(BalloonRules.Cooldown - 10, c.Left(5, 110), 3);
        Assert.Equal(0, c.Left(6, 110));
        Assert.Equal(0, c.Left(5, 100 + BalloonRules.Cooldown + 1));
        c.Start(5, 100);
        c.Forget(5);
        Assert.Equal(0, c.Left(5, 101));
    }
}
