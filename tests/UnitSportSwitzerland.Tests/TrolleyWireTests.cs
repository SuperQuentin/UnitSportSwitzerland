using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Trolleybus wires (#1107, phase 3): the overlay's <c>trolley_wire</c> column into the attributes' second flags byte, the
/// codec keeping it, a pair of wires over each direction's rightmost lane (its bus lane where it has one), and the overhead
/// line's spans carrying them.
/// </summary>
public class TrolleyWireTests
{
    private static readonly TileId Tile = new(2600, 1200);

    [Fact]
    public void Wires_hang_over_each_directions_kerb_lane()
    {
        // 9 m, one lane each way: lane centres at +-2.25, wires 0.3 m either side
        Assert.Equal([-2.55f, -1.95f, 1.95f, 2.55f], CatenaryPlanner.TrolleyOffsets(new RoadAttributes(LanesForward: 1, LanesBackward: 1), 9f), new Tol());
        // 12 m with a bus lane on the right: the forward pair over its middle (6 - 1.5 = 4.5)
        var bus = new RoadAttributes(LanesForward: 1, LanesBackward: 1, Right: new RoadSide(BusDm: 30, BusTravel: 1));
        var o = CatenaryPlanner.TrolleyOffsets(bus, 12f);
        Assert.Equal(4.2f, o[2], 3);
        Assert.Equal(4.8f, o[3], 3);
        // a one-way of two lanes, 6 m: one pair, over the right lane (1.5)
        Assert.Equal([1.2f, 1.8f], CatenaryPlanner.TrolleyOffsets(new RoadAttributes(OneWay: 1, LanesForward: 2), 6f), new Tol());
        // one-way against the drawing: the pair on the left
        Assert.Equal([-1.8f, -1.2f], CatenaryPlanner.TrolleyOffsets(new RoadAttributes(OneWay: -1, LanesBackward: 2), 6f), new Tol());
    }

    private sealed class Tol : IEqualityComparer<float>
    {
        public bool Equals(float a, float b) => Math.Abs(a - b) < 1e-3f;
        public int GetHashCode(float v) => 0;
    }

    [Fact]
    public void The_flag_comes_from_the_overlay_and_survives_the_codec()
    {
        var cols = new string[31];
        Array.Fill(cols, "");
        (cols[0], cols[1], cols[2], cols[3], cols[4], cols[5], cols[6], cols[18], cols[19], cols[30]) = ("{u}", "0", "0.0", "100.0", "1", "+", "primary", "0", "0", "1");
        var a = OsmOverlayReader.Apply(new RoadAttributes(), OsmOverlayReader.Parse([string.Join('\t', cols)]).Best("{u}", 0, 0, 100)!);
        Assert.True(a.Has(RoadAttrFlags2.TrolleyWire));
        // a v5 row (30 columns): no wires
        Assert.False(OsmOverlayReader.Parse([string.Join('\t', cols[..30])]).Best("{u}", 0, 0, 100)!.TrolleyWire);

        var road = new RoadSegment
        {
            Class = RoadClass.Major, Surface = RoadSurface.Paved, Width = 9, Points = [100, 400, 500, 200, 400, 500],
            Attributes = a with { WidthCm = 900, LanesForward = 1, LanesBackward = 1 },
        };
        var tile = new RoadTile { Id = Tile, Segments = [road], Flags = RoadTileFlags.Network | RoadTileFlags.Bikes };
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        ms.Position = 0;
        Assert.Equal(road.Attributes, RoadCodec.Decode(ms).Segments[0].Attributes);
    }

    [Fact]
    public void A_trolleybus_street_gets_its_wires_and_spans()
    {
        var offsets = CatenaryPlanner.TrolleyOffsets(new RoadAttributes(LanesForward: 1, LanesBackward: 1), 9f);
        var road = new CatenaryPlanner.Rail([new Vec2(2600000, 1200500), new Vec2(2600100, 1200500)], [500f, 500f], RoadFlags.None,
            Street: true, Embedded: false, 0, Tile, offsets);
        var supports = new Dictionary<TileId, List<CatenarySupport>>();
        var wires = new Dictionary<TileId, List<CatenaryWire>>();
        var stats = new CatenaryPlanner.Stats();
        // the road 9 m wide: off it past 4.5 m either side
        CatenaryPlanner.Plan([road], [], _ => false, p => Math.Abs(p.Y - 1200500) > 4.5, supports, wires, stats);
        var w = wires[Tile];
        Assert.Equal(4, w.Count);
        Assert.All(w, x => Assert.Equal(CatenaryLine.Trolley, x.Line));
        // 5.5 m over the road
        Assert.All(w, x => Assert.Equal(505.5f, x.Points[1], 3));
        // spans every 30 m across the street, each carrying the four wires
        var spans = supports[Tile];
        Assert.True(spans.Count >= 3);
        Assert.All(spans, s => { Assert.Equal(CatenarySupportKind.Span, s.Kind); Assert.Equal(8, s.Over.Length); });
        Assert.Equal(1, stats.Trolley);
    }
}
