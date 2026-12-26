using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The network stage's blocks side by side (#2905, <see cref="TileRewriter.RunSideBySide"/>): the bytes of one block after another,
/// each loop finished once, and a block that throws ends the run with its own exception. The cube stage on real leaves is compared
/// by hand (docs/notes/tools/roadgen-units.md).
/// </summary>
public sealed class BlocksSideBySideTests
{
    /// <summary>A loop over a design's tiles that may be written from several threads; <paramref name="broken"/>: writing throws.</summary>
    private sealed class Loop(MemoryTileLoop inner, bool broken = false) : ITileLoop
    {
        public readonly System.Collections.Concurrent.ConcurrentDictionary<TileId, byte[]> Output = new();
        public int Finished;
        public IReadOnlyList<HashSet<TileId>> Blocks => inner.Blocks;
        public HashSet<TileId> Wanted => inner.Wanted;
        public TileRewriter.Inputs Inputs => inner.Inputs;
        public void Write(RoadTile tile, byte[] bytes)
        {
            if (broken) throw new InvalidDataException("broken tile");
            Assert.True(Output.TryAdd(tile.Id, bytes));
        }
        public void Finish() => Finished++;
    }

    private static readonly TileRewriter.Options Options = new(BlockSize: 1, Halo: 1);

    /// <summary>Streets across the edges of 2 x 2 tiles, a block each, with lights where they cross.</summary>
    private static MemoryRegion Region(double shift)
    {
        DesignRoad Road(string id, double x0, double y0, double x1, double y1, string highway) => new()
        {
            Id = id, Points = [new(x0, y0), new(x1, y1)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = highway,
        };
        double x = 900 + shift, y = 700 + shift;
        return DesignCompiler.Compile(new RoadDesign
        {
            Name = "blocks",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 2, TilesN = 2 },
            Roads =
            [
                Road("W", 200, y, x, y, "secondary"), Road("E", x, y, 1800, y, "secondary"),
                Road("S", x, 200, x, y, "tertiary"), Road("N", x, y, x, 1500, "tertiary"),
                Road("N2", x, 1500, x, 1800, "tertiary"), Road("NE", x, 1500, 1800, 1500, "tertiary"),
            ],
            Signals = [new DesignSignal { Id = "J", At = new(x, y) }],
        }).Region;
    }

    private static MemoryTileLoop Memory(double shift) => new(Region(shift), Options, _ => { });

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, true)]
    [InlineData(3, false)]   // no room for a second block: one after another
    public void The_bytes_are_those_of_one_block_after_another(int threads, bool room)
    {
        double[] shifts = [0, 37];
        var alone = shifts.Select(s => { var l = Memory(s); l.Run(_ => { }); return l.Output.ToDictionary(e => e.Key, e => e.Value.Bytes); }).ToList();
        var loops = shifts.Select(s => new Loop(Memory(s))).ToList();
        Assert.All(loops, l => Assert.Equal(4, l.Blocks.Count));
        int blocks = 0, done = 0, most = 0;
        TileRewriter.RunSideBySide(loops.Select(l => new TileRewriter.LoopWork(() => l, [1, 2, 3, 4], _ => blocks++, _ => done++)).ToList(),
            Options, threads, running => { most = Math.Max(most, running); return room || running == 0; });
        Assert.Equal((8, 2), (blocks, done));
        Assert.All(loops, l => Assert.Equal(1, l.Finished));
        for (int i = 0; i < loops.Count; i++)
        {
            Assert.NotEmpty(alone[i]);
            Assert.Equal(alone[i].Keys.ToHashSet(), loops[i].Output.Keys.ToHashSet());
            Assert.All(alone[i], e => Assert.Equal(e.Value, loops[i].Output[e.Key]));
        }
        Assert.InRange(most, 0, threads);
    }

    [Fact]
    public void A_block_that_throws_ends_the_run_with_its_exception()
    {
        var loop = new Loop(Memory(0), broken: true);
        var e = Assert.Throws<InvalidDataException>(() => TileRewriter.RunSideBySide(
            [new TileRewriter.LoopWork(() => loop, [1, 1, 1, 1], _ => { }, _ => Assert.Fail("finished"))], Options, 2));
        Assert.Equal("broken tile", e.Message);
        Assert.Equal(0, loop.Finished);
    }

    [Fact]
    public void The_heaviest_loop_goes_first_and_whole_its_heaviest_block_first() =>
        Assert.Equal([(1, 1), (1, 0), (0, 0), (0, 2), (0, 1), (2, 0)], TileRewriter.QueueOf([[4, 1, 4], [5, 6], [2]]));
}
