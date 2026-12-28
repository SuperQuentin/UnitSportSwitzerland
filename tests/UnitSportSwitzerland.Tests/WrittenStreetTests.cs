using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2998: a transition is written over the street it was planned for. The planned length and the pieces written come from the
/// same final mouths, so a joined transition's far end lies on its far mouth, not in the middle of the street.
/// </summary>
[Collection(TimingTests.Collection)]   // the run's counts are the process's: no other run beside it
public sealed class WrittenStreetTests
{
    private static readonly TileRewriter.Options Options = new(BlockSize: 1, Halo: 1);

    private static DesignRoad Road(string id, string cls, string highway, params (double X, double Y)[] points) => new()
    {
        Id = id, Points = points.Select(p => new DesignPoint(p.X, p.Y)).ToList(), Class = cls, Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = highway,
    };

    /// <summary>Junctions close together on 2 x 2 tiles, each case another way two junctions share a short street.</summary>
    public static TheoryData<string> Cases => new() { "stagger", "pair-lit", "fork", "wide-tee", "skew" };

    private static RoadDesign Design(string name) => new()
    {
        Name = name,
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 2, TilesN = 2 },
        Roads = name switch
        {
            // a main road with two side roads 16 m apart, one each side
            "stagger" =>
            [
                Road("W", "10m Strasse", "secondary", (200, 700), (900, 700)), Road("M", "10m Strasse", "secondary", (900, 700), (916, 700)),
                Road("E", "10m Strasse", "secondary", (916, 700), (1800, 700)),
                Road("N", "6m Strasse", "tertiary", (900, 700), (900, 1500)), Road("S", "6m Strasse", "tertiary", (916, 700), (916, 200)),
            ],
            // two crossroads 24 m apart, lights at the first
            "pair-lit" =>
            [
                Road("W", "10m Strasse", "secondary", (200, 700), (900, 700)), Road("M", "10m Strasse", "secondary", (900, 700), (924, 700)),
                Road("E", "10m Strasse", "secondary", (924, 700), (1800, 700)),
                Road("N1", "6m Strasse", "tertiary", (900, 700), (900, 1500)), Road("S1", "6m Strasse", "tertiary", (900, 700), (900, 200)),
                Road("N2", "6m Strasse", "tertiary", (924, 700), (924, 1500)), Road("S2", "6m Strasse", "tertiary", (924, 700), (924, 200)),
            ],
            // a road forking at a shallow angle 20 m before a crossroads
            "fork" =>
            [
                Road("W", "8m Strasse", "secondary", (200, 700), (900, 700)), Road("M", "8m Strasse", "secondary", (900, 700), (920, 700)),
                Road("E", "8m Strasse", "secondary", (920, 700), (1800, 700)),
                Road("F", "6m Strasse", "tertiary", (900, 700), (1500, 800)),
                Road("N", "6m Strasse", "tertiary", (920, 700), (920, 1500)), Road("S", "6m Strasse", "tertiary", (920, 700), (920, 200)),
            ],
            // a wide road's tee 12 m from a crossroads of two narrow ones
            "wide-tee" =>
            [
                Road("W", "10m Strasse", "secondary", (200, 700), (900, 700)), Road("M", "6m Strasse", "tertiary", (900, 700), (900, 712)),
                Road("E", "10m Strasse", "secondary", (900, 700), (1800, 700)),
                Road("N", "6m Strasse", "tertiary", (900, 712), (900, 1500)), Road("NW", "4m Strasse", "tertiary", (900, 712), (300, 712)),
                Road("NE", "4m Strasse", "tertiary", (900, 712), (1500, 712)),
            ],
            // two skewed crossroads 18 m apart
            "skew" =>
            [
                Road("W", "8m Strasse", "secondary", (200, 700), (900, 700)), Road("M", "8m Strasse", "secondary", (900, 700), (918, 700)),
                Road("E", "8m Strasse", "secondary", (918, 700), (1800, 700)),
                Road("N1", "6m Strasse", "tertiary", (900, 700), (700, 1500)), Road("S1", "6m Strasse", "tertiary", (900, 700), (1100, 200)),
                Road("N2", "6m Strasse", "tertiary", (918, 700), (1118, 1500)), Road("S2", "6m Strasse", "tertiary", (918, 700), (718, 200)),
            ],
            _ => throw new ArgumentException(name),
        },
        Signals = name == "pair-lit" ? [new DesignSignal { Id = "J", At = new(900, 700) }] : [],
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_transition_is_written_over_the_street_it_was_planned_for(string name)
    {
        var loop = new MemoryTileLoop(DesignCompiler.Compile(Design(name)).Region, Options, _ => { });
        int before = TileRewriter.TransitionsWrittenShort;
        var stats = loop.Run(_ => { });
        Assert.True(stats.Junctions > 0, "no junction written");
        Assert.Equal(0, TileRewriter.TransitionsWrittenShort - before);
    }
}
