using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>#2331: the two people of a walker pair never share a look.</summary>
public class WalkerPairsTests
{
    [Fact]
    public void The_partner_is_never_the_first_and_every_other_look_is_reached()
    {
        const int n = 40;
        for (int first = 0; first < n; first++)
        {
            var seen = new HashSet<int>();
            for (int pick = 0; pick < n - 1; pick++)
            {
                int p = WalkerPairs.Partner(first, pick, n);
                Assert.InRange(p, 0, n - 1);
                Assert.NotEqual(first, p);
                seen.Add(p);
            }
            Assert.Equal(n - 1, seen.Count);
        }
    }

    [Fact]
    public void A_stand_in_skips_the_partners_look()
    {
        // early in a session only the first person's look is built: no stand-in, the wanted look is built instead
        Assert.Equal(-1, WalkerPairs.StandIn(start: 5, count: 40, built: i => i == 7, avoid: 7));
        // another look built: that one stands in
        Assert.Equal(9, WalkerPairs.StandIn(start: 5, count: 40, built: i => i is 7 or 9, avoid: 7));
        // no partner: the first built from the start, wrapping
        Assert.Equal(2, WalkerPairs.StandIn(start: 38, count: 40, built: i => i == 2, avoid: -1));
    }
}
