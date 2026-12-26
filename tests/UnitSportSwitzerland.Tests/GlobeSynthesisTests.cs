using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The globe's split down to a region's leaves (#2878), on a model of <c>Globe.Select</c> and <c>Globe.Request</c>: a tile
/// splits when it holds a near leaf or the far band wants its real leaves, and only once all four children can be drawn
/// (the pyramid's, a real leaf, or built from their ancestors as <see cref="GlobeSynthesis"/> allows).
/// </summary>
public class GlobeSynthesisTests
{
    private const int LeafLevel = 14;

    private sealed record World(int PyramidLevels, HashSet<CubeKey> Real, HashSet<CubeKey> Near, bool FarRule);

    private static bool Under(CubeKey tile, CubeKey leaf)
    {
        for (var k = leaf; k.Level >= tile.Level; k = k.Parent)
        {
            if (k == tile) return true;
            if (k.Level == 0) break;
        }
        return false;
    }

    /// <summary>The tiles drawn under <paramref name="root"/> (leaves the earth world draws as <c>near:</c>).</summary>
    private static HashSet<string> Plan(World w, CubeKey root)
    {
        var drawn = new HashSet<string>();
        void Select(CubeKey key)
        {
            if (w.Near.Contains(key)) { drawn.Add("near:" + key); return; }
            bool holds = w.Near.Any(n => Under(key, n) && n != key);
            bool far = key.Level < LeafLevel && w.Real.Any(r => Under(key, r) && r != key);
            if (key.Level < LeafLevel && (holds || far))
            {
                bool Drawable(CubeKey c) => w.Near.Contains(c) || c.Level <= w.PyramidLevels
                    || c.Level == LeafLevel && w.Real.Contains(c)
                    || GlobeSynthesis.Builds(c, holds, w.FarRule && far);
                var children = key.Children().ToList();
                if (children.All(Drawable))
                {
                    foreach (var c in children) Select(c);
                    return;
                }
            }
            drawn.Add(key.ToString());
        }
        Select(root);
        return drawn;
    }

    // London's edge: F4/L9/86_60 holds the near leaves, its sibling 87_60 only far ones (the leaves at x 2784)
    private static readonly CubeKey Root = new(4, 8, 43, 30);
    private static readonly CubeKey NearLeaf = new(4, LeafLevel, 2782, 1949);
    private static readonly CubeKey FarLeaf = new(4, LeafLevel, 2784, 1949);

    // the far leaves fill their level-13 tile (1392_974), as inside a city; 2786_1949 is alone in its tile (the data's rim)
    private static readonly CubeKey RimLeaf = new(4, LeafLevel, 2786, 1949);

    private static World London(bool farRule, int pyramidLevels = 4) =>
        new(pyramidLevels, [NearLeaf, new(4, LeafLevel, 2783, 1949), FarLeaf, new(4, LeafLevel, 2785, 1949),
            new(4, LeafLevel, 2784, 1948), new(4, LeafLevel, 2785, 1948), RimLeaf], [NearLeaf], farRule);

    [Fact]
    public void ASiblingCellWithNoNearLeafStayedOneTileAndNowSplitsDownToItsLeaves()
    {
        var before = Plan(London(farRule: false), Root);
        var after = Plan(London(farRule: true), Root);
        Assert.Contains(new CubeKey(4, 9, 87, 60).ToString(), before);
        Assert.DoesNotContain(FarLeaf.ToString(), before);
        Assert.Contains(FarLeaf.ToString(), after);
        Assert.DoesNotContain(new CubeKey(4, 9, 87, 60).ToString(), after);
        Assert.Contains("near:" + NearLeaf, after);
    }

    [Fact]
    public void NoDataUnderATileNoSynthesis()
    {
        // no real leaf under 87_60: nothing asks for it to split, before or after
        var w = new World(4, [NearLeaf], [NearLeaf], FarRule: true);
        var plan = Plan(w, Root);
        Assert.Contains(new CubeKey(4, 9, 87, 60).ToString(), plan);
        Assert.Equal(Plan(w with { FarRule = false }, Root), plan);
    }

    [Fact]
    public void WhereThePyramidHasEveryLevelThePlanIsTheSame()
    {
        // Switzerland: the pyramid's tiles down to level 13, nothing is synthesised either way
        Assert.Equal(Plan(London(farRule: false, pyramidLevels: 13), Root), Plan(London(farRule: true, pyramidLevels: 13), Root));
    }

    [Fact]
    public void AtTheDataRimALevel13TileStaysWhole()
    {
        // a leaf missing from the data is never built: the rim leaf's level-13 tile is drawn whole, as Switzerland's rim is
        var plan = Plan(London(farRule: true), Root);
        Assert.Contains(RimLeaf.Parent.ToString(), plan);
        Assert.DoesNotContain(RimLeaf.ToString(), plan);
        Assert.DoesNotContain(new CubeKey(4, LeafLevel, 2787, 1949).ToString(), plan);
    }

    [Fact]
    public void ALevelZeroTileIsNeverBuiltFromAncestors()
    {
        Assert.False(GlobeSynthesis.Builds(new CubeKey(4, 0, 0, 0), true, true));
        Assert.True(GlobeSynthesis.Builds(new CubeKey(4, 9, 87, 60), false, true));
        Assert.False(GlobeSynthesis.Builds(new CubeKey(4, 9, 87, 60), false, false));
        Assert.False(GlobeSynthesis.Builds(new CubeKey(4, LeafLevel, 2785, 1948), false, true));
        Assert.True(GlobeSynthesis.Builds(new CubeKey(4, LeafLevel, 2785, 1948), true, false));
    }
}
