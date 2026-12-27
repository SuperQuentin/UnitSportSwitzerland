using System.Collections.Generic;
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

    /// <summary>
    /// #2665: people spawned one by one in one place, each wanting a look from a habit's roll: (looks) of them all differ, and past
    /// that each takes the look worn farthest away, never failing.
    /// </summary>
    [Theory]
    [InlineData(10, 40)]
    [InlineData(40, 40)]
    [InlineData(80, 40)]
    [InlineData(10, 8)]
    [InlineData(20, 8)]
    public void Neighbours_never_share_a_look_until_every_look_is_worn(int people, int looks)
    {
        var rng = new System.Random(people * 31 + looks);
        // wearers along a street, a metre apart: the one spawned k turns ago is k m from the spawn point
        var at = new List<(int Look, float Distance)>();
        var seen = new HashSet<int>();
        for (int n = 0; n < people; n++)
        {
            var nearest = new float[looks];
            System.Array.Fill(nearest, float.MaxValue);
            foreach (var (l, d) in at) WalkerPairs.Wears(nearest, l, d);
            int look = WalkerPairs.Spread(rng.Next(looks), nearest, looks, 40f, avoid: -1);
            Assert.InRange(look, 0, looks - 1);
            if (n < looks) Assert.True(seen.Add(look), $"person {n} took look {look}, already worn nearby");
            else
            {
                // more people than looks: one worn only 40 m or more away, else the look whose nearest wearer is farthest
                float far = 0f;
                for (int k = 0; k < looks; k++) far = System.Math.Max(far, nearest[k]);
                if (far >= 40f) Assert.True(nearest[look] >= 40f);
                else Assert.Equal(far, nearest[look]);
            }
            // the others step a metre away as each new one comes
            for (int i = 0; i < at.Count; i++) at[i] = (at[i].Look, at[i].Distance + 1f);
            at.Add((look, 0f));
        }
    }

    [Fact]
    public void A_look_worn_only_far_off_is_free_and_the_partner_and_unbuilt_looks_are_skipped()
    {
        var nearest = new float[] { 0f, 50f, 5f, float.MaxValue };
        Assert.Equal(1, WalkerPairs.Spread(0, nearest, 4, 40f, avoid: -1));
        Assert.Equal(3, WalkerPairs.Spread(0, nearest, 4, 40f, avoid: 1));
        Assert.Equal(1, WalkerPairs.Spread(0, nearest, 4, 40f, avoid: 3, usable: k => k != 3));
        // all worn near: the farthest, never the partner's; none usable: -1
        var crowd = new float[] { 3f, 9f, 1f, 7f };
        Assert.Equal(1, WalkerPairs.Spread(2, crowd, 4, 40f, avoid: -1));
        Assert.Equal(3, WalkerPairs.Spread(2, crowd, 4, 40f, avoid: 1));
        Assert.Equal(-1, WalkerPairs.Spread(0, crowd, 4, 40f, avoid: -1, usable: _ => false));
    }
}
