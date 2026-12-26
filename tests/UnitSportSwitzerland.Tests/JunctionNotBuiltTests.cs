using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2991: a junction whose exterior (or transition, or transition paint) throws is not written in that round. The next round
/// caps it without transitions, and the block and its neighbours are written. One that throws again even as a cap stays not
/// written: the roads stage's cap with the streets up to it, no hole, counted at the end of the run.
/// </summary>
[Collection(TimingTests.Collection)]   // the run's counts are the process's: no other run beside it
public sealed class JunctionNotBuiltTests
{
    private static readonly TileRewriter.Options Options = new(BlockSize: 1, Halo: 1);

    /// <summary>Two crossroads, lights at the first, on 2 x 2 tiles (as <see cref="BlocksSideBySideTests"/>).</summary>
    private static MemoryRegion Region()
    {
        DesignRoad Road(string id, double x0, double y0, double x1, double y1, string highway) => new()
        {
            Id = id, Points = [new(x0, y0), new(x1, y1)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = highway,
        };
        return DesignCompiler.Compile(new RoadDesign
        {
            Name = "not-built",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 2, TilesN = 2 },
            Roads =
            [
                Road("W", 200, 700, 900, 700, "secondary"), Road("E", 900, 700, 1800, 700, "secondary"),
                Road("S", 900, 200, 900, 700, "tertiary"), Road("N", 900, 700, 900, 1500, "tertiary"),
                Road("N2", 900, 1500, 900, 1800, "tertiary"), Road("NE", 900, 1500, 1800, 1500, "tertiary"),
            ],
            Signals = [new DesignSignal { Id = "J", At = new(900, 700) }],
        }).Region;
    }

    private static (TileRewriter.Stats Stats, List<string> Log, int Junctions, int Faults) Run(Func<int, bool>? fault)
    {
        var log = new List<string>();
        var loop = new MemoryTileLoop(Region(), Options, _ => { });
        int faults = 0;
        TileRewriter.ExteriorFaultForTests.Value = fault is null ? null : jp =>
        {
            // the crossroads with the lights, in the block it is its own
            if (jp.Beyond || Math.Abs(jp.Centre.X - 2930900) > 30 || Math.Abs(jp.Centre.Y - 1330700) > 30) return false;
            return fault(Interlocked.Increment(ref faults));
        };
        try
        {
            var stats = loop.Run(log.Add);
            return (stats, log, loop.Output.Values.Sum(t => t.Tile.Junctions.Count), faults);
        }
        finally { TileRewriter.ExteriorFaultForTests.Value = null; }
    }

    [Fact]
    public void A_junction_whose_exterior_throws_is_capped_and_the_rest_written()
    {
        var clean = Run(null);
        var once = Run(n => n == 1);
        Assert.True(once.Faults >= 2, "planned again after the throw");
        var w = once.Stats.Network.LayoutWrite;
        var c = clean.Stats.Network.LayoutWrite;
        Assert.Equal(0, w.Skipped);
        Assert.Equal(c.Junctions, w.Junctions);                 // its neighbours (and it) written
        Assert.Equal(c.Caps + 1, w.Caps);                       // it, as today's cap without transitions
        Assert.Equal(clean.Junctions, once.Junctions);
        Assert.Contains(once.Log, l => l.Contains("1 of them in a transition, an exterior or a transition's paint"));
        Assert.DoesNotContain(once.Log, l => l.Contains("still not written"));
    }

    [Fact]
    public void A_capped_junction_that_throws_again_keeps_the_roads_stage_cap_and_is_counted()
    {
        var clean = Run(null);
        var always = Run(_ => true);
        var w = always.Stats.Network.LayoutWrite;
        Assert.Equal(1, w.Skipped);
        Assert.Equal(clean.Stats.Network.LayoutWrite.Junctions - 1, w.Junctions);
        Assert.Equal(clean.Junctions, always.Junctions);       // no hole: a cap is there
        Assert.Contains(always.Log, l => l.Contains("still not written: 1"));
    }
}
