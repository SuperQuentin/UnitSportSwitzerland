using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Trolleybus wires through junction cores (#1107): a pair strung from each pair's end to an onward pair's start across the
/// core, the trolleybus lines' moves where routes are known (and straight on where no line leaves), every drivable move
/// without them; a frog where a pair splits or joins, a crossing piece where joins cross.
/// </summary>
public class TrolleyJunctionTests
{
    private static readonly TileId Tile = new(2600, 1200);
    private static readonly Vec2 Centre = new(2600500, 1200500);
    private const double Core = 8, Arm = 60;

    /// <summary>A cross of four two-way trolleybus streets stopping <see cref="Core"/> m from the centre, the north and east arms drawn outward, the others inward.</summary>
    private static List<CatenaryPlanner.Rail> Cross()
    {
        var offsets = CatenaryPlanner.TrolleyOffsets(new RoadAttributes(LanesForward: 1, LanesBackward: 1), 7f);
        CatenaryPlanner.Rail Road(Vec2 a, Vec2 b) =>
            new([a, b], [400f, 400f], RoadFlags.None, Street: true, Embedded: false, 0, Tile, offsets);
        return
        [
            Road(Centre + new Vec2(0, Core), Centre + new Vec2(0, Arm)),     // north, outward
            Road(Centre + new Vec2(Core, 0), Centre + new Vec2(Arm, 0)),     // east, outward
            Road(Centre + new Vec2(0, -Arm), Centre + new Vec2(0, -Core)),   // south, inward
            Road(Centre + new Vec2(-Arm, 0), Centre + new Vec2(-Core, 0)),   // west, inward
        ];
    }

    private static (List<CatenarySupport> Supports, List<CatenaryWire> Joins, List<CatenaryWire> Streets, CatenaryPlanner.Stats Stats) Run(
        IReadOnlyList<Vec2[]>? routes)
    {
        var rails = Cross();
        var supports = new Dictionary<TileId, List<CatenarySupport>>();
        var wires = new Dictionary<TileId, List<CatenaryWire>>();
        var stats = new CatenaryPlanner.Stats();
        CatenaryPlanner.Plan(rails, [], _ => false, p => Math.Abs(p.X - Centre.X) > 4 && Math.Abs(p.Y - Centre.Y) > 4, supports, wires, stats);
        int streets = wires[Tile].Count, spans = supports[Tile].Count;
        TrolleyJunctions.Connect(rails, routes, supports, wires, stats);
        return (supports[Tile].Skip(spans).ToList(), wires[Tile].Skip(streets).ToList(), wires[Tile].Take(streets).ToList(), stats);
    }

    [Fact]
    public void Without_lines_every_drivable_move_is_strung_with_frogs_and_crossings()
    {
        var (fittings, joins, streets, stats) = Run(null);
        // four ways in, each straight on, left and right: 12 joins of two wires each, never back the way it came
        Assert.Equal(12, stats.TrolleyJoins);
        Assert.Equal(24, joins.Count);
        Assert.All(joins, w => Assert.Equal(CatenaryLine.Trolley, w.Line));
        // each pair in splits three ways at a frog, each pair out is joined from three at one
        Assert.Equal(8, fittings.Count(f => f.Kind == CatenarySupportKind.Frog));
        Assert.True(stats.Crossings > 0);
        Assert.All(fittings, f => Assert.True(f.AWall && f.BWall));   // no foot: an older build draws no mast in the core
        // every join starts and ends on a street wire's end, at its height (5.5 m over the road)
        var ends = streets.SelectMany(w => new[] { (w.Points[0], w.Points[2]), (w.Points[^3], w.Points[^1]) }).ToList();
        foreach (var j in joins)
        {
            foreach (var (x, z) in new[] { (j.Points[0], j.Points[2]), (j.Points[^3], j.Points[^1]) })
                Assert.True(ends.Any(e => MathF.Abs(e.Item1 - x) < 0.02f && MathF.Abs(e.Item2 - z) < 0.02f),
                    $"join end {x:F2},{z:F2} not on a street wire's end ({string.Join(" ", ends.Select(e => $"{e.Item1:F2},{e.Item2:F2}"))})");
            Assert.Equal(405.5f, j.Points[1], 3);
        }
    }

    [Fact]
    public void With_lines_only_their_moves_and_straight_on_are_strung()
    {
        // one line west to east straight through, one from the south turning left into the west arm
        Vec2[] throughWE = [Centre + new Vec2(-Arm, 0), Centre + new Vec2(Arm, 0)];
        Vec2[] southToWest = [Centre + new Vec2(0, -Arm), Centre + new Vec2(0, -2), Centre + new Vec2(-2, 0), Centre + new Vec2(-Arm, 0)];
        var (fittings, joins, _, stats) = Run([throughWE, southToWest]);
        Assert.Equal(2, stats.TrolleyJoinsRouted);
        // and straight on for the two ways in no line leaves (east and north arms'): 4 joins
        Assert.Equal(4, stats.TrolleyJoins);
        Assert.Equal(8, joins.Count);
        // the westbound pair out of the core is joined from the east (straight) and from the south (the turn): one frog
        Assert.Equal(1, fittings.Count(f => f.Kind == CatenarySupportKind.Frog));
        // the left turn crosses the eastbound and the southbound pairs
        Assert.Equal(2, fittings.Count(f => f.Kind == CatenarySupportKind.Crossing));
    }

    [Fact]
    public void A_pair_cut_mid_street_goes_on_and_joins_nothing()
    {
        var offsets = CatenaryPlanner.TrolleyOffsets(new RoadAttributes(LanesForward: 1, LanesBackward: 1), 7f);
        var rails = new List<CatenaryPlanner.Rail>
        {
            new([Centre, Centre + new Vec2(30, 0)], [400f, 400f], RoadFlags.None, true, false, 0, Tile, offsets),
            new([Centre + new Vec2(30, 0), Centre + new Vec2(60, 0)], [400f, 400f], RoadFlags.None, true, false, 30, Tile, offsets),
        };
        var stats = new CatenaryPlanner.Stats();
        TrolleyJunctions.Connect(rails, null, new(), new(), stats);
        Assert.Equal(0, stats.TrolleyJoins);
    }

    [Fact]
    public void A_one_way_street_has_one_pair_its_way()
    {
        var a = new RoadAttributes(OneWay: -1, LanesBackward: 2);
        var rail = new CatenaryPlanner.Rail([Centre, Centre + new Vec2(30, 0)], [0f, 0f], RoadFlags.None, true, false, 0, Tile,
            CatenaryPlanner.TrolleyOffsets(a, 6f), a.OneWay);
        var pair = Assert.Single(rail.TrolleyPairs());
        Assert.Equal(-1, pair.Travel);
        Assert.True(pair.Centre < 0);
    }
}
