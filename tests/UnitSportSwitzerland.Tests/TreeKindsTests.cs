using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>What a tile's tree is drawn as by the realistic styles (#2734, <see cref="TreeKinds"/>).</summary>
public class TreeKindsTests
{
    private static Dictionary<TreeSpecies, double> Forest(float altitude)
    {
        var random = new Random(4);
        var n = new Dictionary<TreeSpecies, double>();
        foreach (var s in Enum.GetValues<TreeSpecies>()) n[s] = 0;
        for (int i = 0; i < 20000; i++)
            n[TreeKinds.Of(new TreeInstance(random.NextSingle() * 1000, altitude, random.NextSingle() * 1000, 20, 0))] += 1 / 20000.0;
        return n;
    }

    [Fact]
    public void AForestIsBroadleafInTheValleyAndLarchAndArollaUnderTheTreeLine()
    {
        var valley = Forest(450);
        Assert.InRange(valley[TreeSpecies.Beech] + valley[TreeSpecies.Maple] + valley[TreeSpecies.Lime], 0.55, 0.8);
        Assert.True(valley[TreeSpecies.Spruce] > 0.2);
        Assert.Equal(0, valley[TreeSpecies.Arolla]);

        var mid = Forest(1300);
        Assert.True(mid[TreeSpecies.Spruce] > 0.7, $"{mid[TreeSpecies.Spruce]}");

        var high = Forest(1950);
        Assert.InRange(high[TreeSpecies.Larch], 0.35, 0.6);
        Assert.InRange(high[TreeSpecies.Arolla], 0.1, 0.4);
        Assert.True(high[TreeSpecies.Spruce] > 0.15);
        Assert.Equal(0, high[TreeSpecies.Beech] + high[TreeSpecies.Maple] + high[TreeSpecies.Lime]);
    }

    [Fact]
    public void ALeafsTreeIsTheSameTreeNearAndFar()
    {
        var random = new Random(9);
        for (int i = 0; i < 2000; i++)
        {
            // LeafStandIn.Offset apart, as floats
            float x = MathF.Round(random.NextSingle() * 6000 - 3000) / 10 + 0.02f, z = MathF.Round(random.NextSingle() * 6000 - 3000) / 10 + 0.02f;
            var far = new TreeInstance(x, 900, z, 20, 0);
            Assert.Equal(TreeKinds.Code(far), TreeKinds.Code(far with { X = x + 500, Z = z + 500 }));
        }
    }

    [Fact]
    public void TheCodeHoldsTheTreeAndItsTurn()
    {
        var random = new Random(2);
        var turns = new HashSet<float>();
        for (byte kind = 0; kind <= StreetTreeLayout.KindStreetConifer; kind++)
            for (int i = 0; i < 300; i++)
            {
                var t = new TreeInstance(random.NextSingle() * 1000, random.NextSingle() * 2400, random.NextSingle() * 1000, 10, kind);
                float code = TreeKinds.Code(t);
                Assert.Equal((int)TreeKinds.Of(t), TreeKinds.Tree(code) / TreeKinds.Shapes);
                Assert.Equal(code, (float)(Half)code);
                turns.Add(code % 1);
            }
        Assert.Equal(64, turns.Count);
        Assert.Equal("spruce_1", TreeKinds.Name(0));
        Assert.Equal("shrub_2", TreeKinds.Name(TreeKinds.Count - 1));
    }

    [Fact]
    public void ADyingTreeStandsInAMountainForestOnly()
    {
        int Dying(float altitude, byte kind)
        {
            var random = new Random(6);
            return Enumerable.Range(0, 40000).Select(_ => TreeKinds.Code(new TreeInstance(random.NextSingle() * 1000, altitude, random.NextSingle() * 1000, 20, kind)))
                .Count(c => c % 1 == TreeKinds.DyingTurn / 64f && TreeKinds.Tree(c) % TreeKinds.Shapes == 1);
        }
        Assert.InRange(Dying(1500, 0), 150, 500);
        Assert.Equal(0, Dying(400, 0));
        for (byte kind = 1; kind <= StreetTreeLayout.KindStreetConifer; kind++) Assert.Equal(0, Dying(1500, kind));
    }

    [Fact]
    public void ATreeAloneIsAFarmsBroadleafInTheValleyAndMostlyASpruceOnTheAlps()
    {
        Dictionary<TreeSpecies, int> Alone(float altitude)
        {
            var random = new Random(3);
            return Enumerable.Range(0, 5000).Select(_ => TreeKinds.Of(new TreeInstance(random.NextSingle() * 1000, altitude, random.NextSingle() * 1000, 14, 3)))
                .GroupBy(s => s).ToDictionary(g => g.Key, g => g.Count());
        }
        Assert.DoesNotContain(Alone(450).Keys, s => s <= TreeSpecies.Arolla);
        var high = Alone(1900);
        Assert.DoesNotContain(high.Keys, s => s > TreeSpecies.Arolla);
        Assert.InRange(high[TreeSpecies.Spruce], 2500, 3000);
        Assert.InRange(high[TreeSpecies.Larch], 1100, 1600);
    }

    [Fact]
    public void AStreetsTreesKeepTheirSpecies()
    {
        TreeSpecies Of(StreetTreeSpecies s) => TreeKinds.Of(new TreeInstance(12, 400, 30, 12, StreetTreeLayout.KindOf(s)));
        Assert.Equal(TreeSpecies.Lime, Of(StreetTreeSpecies.Lime));
        Assert.Equal(TreeSpecies.Maple, Of(StreetTreeSpecies.Plane));
        Assert.Equal(TreeSpecies.Maple, Of(StreetTreeSpecies.Maple));
        Assert.Equal(TreeSpecies.Spruce, Of(StreetTreeSpecies.Conifer));
        Assert.Equal(TreeSpecies.Fruit, Of(StreetTreeSpecies.Small));
    }

    [Fact]
    public void ThePlacesAreSpreadEvenly()
    {
        // half of the trees each shape
        var random = new Random(1);
        int one = Enumerable.Range(0, 10000).Count(_ => TreeKinds.Tree(TreeKinds.Code(new TreeInstance(random.NextSingle() * 1000, 500, random.NextSingle() * 1000, 20, 0))) % 2 == 0);
        Assert.InRange(one, 4700, 5300);
    }
}
