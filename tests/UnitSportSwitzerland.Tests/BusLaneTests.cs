using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Bus lanes in the road data (#1107, phase 1): the OSM schemes read into each edge's lane, the overlay column, the codec's
/// pad word and flag bits, the car lanes they leave, and the paint (the yellow line and the "BUS" letters).
/// </summary>
public class BusLaneTests
{
    private static Dictionary<string, string> Tags(params string[] kv) =>
        Enumerable.Range(0, kv.Length / 2).ToDictionary(i => kv[i * 2], i => kv[i * 2 + 1]);

    [Theory]
    // busway per side: the right edge's lane runs with the way, the left's against it on a two-way road
    [InlineData(0, 0, 1, "busway:right", "lane")]
    [InlineData(0, -1, 0, "busway:left", "lane")]
    [InlineData(0, -1, 1, "busway", "lane")]
    [InlineData(0, -1, 1, "busway:both", "lane")]
    // on a one-way every lane runs with its traffic; a contraflow lane at its own traffic's kerb
    [InlineData(1, 1, 0, "busway:left", "lane")]
    [InlineData(1, 0, 1, "busway", "lane")]
    [InlineData(1, -1, 0, "busway", "opposite_lane")]
    [InlineData(-1, 0, 1, "busway", "opposite_lane")]
    // the lanes: designated last is the direction's kerb, first on a one-way the way's other edge
    [InlineData(0, -1, 0, "psv:lanes:backward", "yes|designated")]
    [InlineData(0, 0, 1, "bus:lanes:forward", "yes|yes|designated")]
    [InlineData(1, 1, 0, "psv:lanes", "designated|yes")]
    [InlineData(1, 0, 1, "psv:lanes", "yes|designated")]
    // counts: the kerb lane
    [InlineData(0, 0, 1, "lanes:psv:forward", "1")]
    [InlineData(0, -1, 0, "lanes:bus:backward", "1")]
    [InlineData(-1, -1, 0, "lanes:psv", "1")]
    // nothing to read
    [InlineData(0, 0, 0, "busway:right", "no")]
    [InlineData(0, 0, 0, "lanes:psv", "1")]   // a two-way road's count without a direction: which edge is not said
    public void Each_scheme_marks_its_edge_and_way(int flow, int left, int right, string key, string value)
    {
        var (l, r, _) = OsmBusLanes.Sides(Tags(key, value), flow);
        Assert.Equal((sbyte)left, l);
        Assert.Equal((sbyte)right, r);
    }

    [Fact]
    public void One_lane_in_three_schemes_is_one_lane_and_a_central_lane_is_counted_apart()
    {
        // Geneva's usual: the same right-hand lane in three schemes
        var (l, r, central) = OsmBusLanes.Sides(Tags("busway:right", "lane", "psv:lanes:forward", "yes|designated", "lanes:psv:forward", "1"), 0);
        Assert.Equal((0, 1, false), ((int)l, (int)r, central));
        // a two-way road's forward lane next to the centre line
        Assert.True(OsmBusLanes.Sides(Tags("psv:lanes:forward", "designated|yes"), 0).Central);
        Assert.Equal("+", OsmBusLanes.Column(1));
        Assert.Equal("-", OsmBusLanes.Column(-1));
        Assert.Equal("", OsmBusLanes.Column(0));
    }

    [Fact]
    public void The_overlay_column_puts_the_lanes_on_the_sides()
    {
        // a v5 row: 28 columns of v4, then bus_left and bus_right
        var cols = new string[30];
        Array.Fill(cols, "");
        (cols[0], cols[1], cols[2], cols[3], cols[4], cols[5], cols[6], cols[18], cols[19]) = ("{u}", "0", "0.0", "100.0", "1", "+", "busway", "0", "0");
        (cols[28], cols[29]) = ("-", "+");
        var row = OsmOverlayReader.Parse([string.Join('\t', cols)]).Best("{u}", 0, 0, 100)!;
        Assert.Equal((sbyte)-1, row.BusLeft);
        Assert.Equal((sbyte)1, row.BusRight);
        var a = OsmOverlayReader.Apply(new RoadAttributes(), row);
        Assert.Equal(OsmOverlayReader.BusLaneDm, a.Left.BusDm);
        Assert.Equal((sbyte)-1, a.Left.BusTravel);
        Assert.Equal((sbyte)1, a.Right.BusTravel);
        Assert.True(a.Has(RoadAttrFlags.BusOnly));
        // a v4 row has none
        var v4 = OsmOverlayReader.Parse([string.Join('\t', cols[..28])]).Best("{u}", 0, 0, 100)!;
        Assert.False(v4.HasBusLane);
    }

    private static RoadSegment Road(float width, RoadAttributes a)
    {
        var pts = new float[] { 100, 400, 500, 200, 400, 500 };
        return new RoadSegment { Class = RoadClass.Major, Surface = RoadSurface.Paved, Width = width, Points = pts, Attributes = a };
    }

    [Fact]
    public void Bus_lanes_survive_the_codec_both_ways_round()
    {
        // the usual way on the right, and a left lane with the drawing (a one-way's): both kept, flags as they were
        var a = new RoadAttributes(Flags: RoadAttrFlags.Osm | RoadAttrFlags.BusOnly, OneWay: 1, LanesForward: 2, WidthCm: 900,
            Left: new RoadSide(SidewalkDm: 15, BusDm: 30, BusTravel: 1), Right: new RoadSide(Bike: BikeKind.Lane, BikeDm: 15, BusDm: 32, BusTravel: -1));
        var road = Road(9, a);
        var tile = new RoadTile { Id = new TileId(2600, 1200), Segments = [road], Flags = RoadTileFlags.Network | RoadTileFlags.Bikes };
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        ms.Position = 0;
        Assert.Equal(a, RoadCodec.Decode(ms).Segments[0].Attributes);
        // and the usual ways round
        var usual = a with { Left = a.Left with { BusTravel = -1 }, Right = a.Right with { BusTravel = 1 } };
        tile.Segments[0] = Road(9, usual);
        using var ms2 = new MemoryStream();
        RoadCodec.Encode(tile, ms2);
        ms2.Position = 0;
        Assert.Equal(usual, RoadCodec.Decode(ms2).Segments[0].Attributes);
    }

    [Fact]
    public void A_bus_lane_leaves_its_car_lanes_room_or_goes()
    {
        static CrossSectionPlanner.Line Line(float width)
        {
            var line = new CrossSectionPlanner.Line { Tile = new TileId(2600, 1200), Write = true, Segment = Road(width, new RoadAttributes()) };
            CrossSectionPlanner.Plan([line], null, new CrossSectionPlanner.Stats());
            return line;
        }
        var bus = new RoadAttributes(LanesForward: 1, LanesBackward: 1, Right: new RoadSide(BusDm: 30, BusTravel: 1));
        // 9 m: 3 m of bus lane, two 3 m car lanes
        var kept = BusLanePlanner.Fit(bus, Line(9));
        Assert.True(kept.Right.HasBusLane);
        Assert.Equal(1, kept.LanesForward);
        // 7 m: two 2 m car lanes would be left, under 2.75 m: the bus lane goes
        var dropped = BusLanePlanner.Fit(bus, Line(7));
        Assert.False(dropped.Right.HasBusLane);
        Assert.Equal(0.0f, dropped.Right.EdgeLanes);
    }

    [Fact]
    public void A_bus_lane_is_painted_with_its_line_and_letters()
    {
        var a = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 900, Flags: RoadAttrFlags.Urban,
            Right: new RoadSide(BusDm: 30, BusTravel: 1));
        var paint = new List<RoadPaint>();
        var street = Road(9, a);
        PaintEmitter.Emit(street, 0, paint, startsAtJunction: true, endsAtJunction: true);
        // the lines and the letters say whose they are: painted again, a street takes them all back (#2980)
        Assert.All(paint, p => Assert.True(p.IsOf(street), $"{p.Type}"));
        // the yellow line 3 m in from the right edge (4.5 - 3)
        var line = Assert.Single(paint, p => p.Type == PaintType.YellowSolid);
        Assert.Equal(1.5f, line.Offset, 3);
        // the centre line between the two car lanes of 3 m: at (-4.5 + 3) = -1.5
        Assert.Contains(paint, p => p.Type == PaintType.WhiteDashed && Math.Abs(p.Offset + 1.5f) < 0.01f);
        // "BUS" at 15 m and 75 m of the 100 m piece, in the lane's middle (3 m right of the drawing)
        var texts = paint.Where(p => p.Type == PaintType.BusText).ToList();
        Assert.Equal(2, texts.Count);
        Assert.All(texts, t => Assert.Equal(PaintShape.Triangles, t.Shape));
        // the first: its letters from 15 to 17 m along, 3 m right of the line (z grows to the south: the drawing runs east, right is south)
        float minX = Enumerable.Range(0, texts[0].Vertices.Length / 3).Min(i => texts[0].Vertices[i * 3]);
        float maxX = Enumerable.Range(0, texts[0].Vertices.Length / 3).Max(i => texts[0].Vertices[i * 3]);
        Assert.Equal(115f, minX, 2);
        Assert.Equal(117f, maxX, 2);
        float midZ = Enumerable.Range(0, texts[0].Vertices.Length / 3).Average(i => texts[0].Vertices[i * 3 + 2]);
        Assert.Equal(503f, midZ, 0);
    }

    [Fact]
    public void No_BUS_is_written_twice_where_a_transition_took_part_of_its_street()
    {
        // (#2980: the street painted again on what its transitions left kept its first letters: 44 of the region's 90 words)
        var words = new List<(double E, double N)>();
        foreach (string file in Directory.EnumerateFiles(TestRegionBuilds.Region.Dir, "roads_*.road"))
        {
            using var fs = File.OpenRead(file);
            var tile = RoadCodec.Decode(fs);
            foreach (var p in tile.Paint.Where(p => p.Type == PaintType.BusText))
            {
                var at = Enumerable.Range(0, p.Vertices.Length / 3).ToList();
                words.Add((tile.Id.MinE + at.Average(i => p.Vertices[i * 3]), tile.Id.MaxN - at.Average(i => p.Vertices[i * 3 + 2])));
            }
        }
        Assert.True(words.Count > 20, $"{words.Count} words");
        Assert.Empty(words.Where((a, i) => words.Skip(i + 1).Any(b => Math.Abs(a.E - b.E) < 5 && Math.Abs(a.N - b.N) < 5)));
    }
}
