using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The motorway offset (#117) undoes how swissTLM3D draws a motorway, its two carriageways 2.3 m apart. OpenStreetMap draws them
/// where they lie, so its lines keep their place (#3212: London's 401 stood 6.7 m out, on its own on-ramp),
/// or move by what the two pavings lack between them (Highbury Avenue, 9 m apart and 10.5 m wide each).
/// </summary>
public class MotorwayOffsetTests
{
    private static readonly TileId Tile = new(2600, 1200);

    /// <summary>A line of the tile, a point every 4 m, through these corners (m from the tile's west and north edge).</summary>
    private static CrossSectionPlanner.Line Line(RoadClass c, string? uuid, sbyte oneWay, params (double X, double Z)[] corners)
    {
        var pts = new List<float> { (float)corners[0].X, 0, (float)corners[0].Z };
        for (int k = 1; k < corners.Length; k++)
        {
            var (p, q) = (corners[k - 1], corners[k]);
            int n = (int)Math.Ceiling(Math.Sqrt((q.X - p.X) * (q.X - p.X) + (q.Z - p.Z) * (q.Z - p.Z)) / 4);
            for (int j = 1; j <= n; j++) pts.AddRange([(float)(p.X + (q.X - p.X) * j / n), 0, (float)(p.Z + (q.Z - p.Z) * j / n)]);
        }
        var flags = c == RoadClass.Ramp ? RoadFlags.None : RoadFlags.Divided;
        return new CrossSectionPlanner.Line
        {
            Tile = Tile, Write = true, Key = uuid is null ? null : new RawRoads.Key(uuid, 0, 0),
            Segment = new RoadSegment { Class = c, Flags = flags, Width = RoadFormat.WidthFor(c, flags), Points = pts.ToArray(), Attributes = new RoadAttributes(OneWay: oneWay) },
        };
    }

    /// <summary>A motorway's two carriageways <paramref name="apart"/> m apart, the westbound one in two pieces with an on-ramp at their node.</summary>
    private static (CrossSectionPlanner.Line East, CrossSectionPlanner.Line WestA, CrossSectionPlanner.Line WestB, CrossSectionPlanner.Line Ramp) Plan(double apart, Func<int, string?> uuid)
    {
        double s = 500 + apart / 2, n = 500 - apart / 2;
        var east = Line(RoadClass.Motorway, uuid(1), 1, (100, s), (900, s));
        var westA = Line(RoadClass.Motorway, uuid(2), 1, (900, n), (500, n));
        var westB = Line(RoadClass.Motorway, uuid(3), 1, (500, n), (100, n));
        var ramp = Line(RoadClass.Ramp, uuid(4), 1, (680, n - 45), (500, n));
        CrossSectionPlanner.Plan([east, westA, westB, ramp], null, new CrossSectionPlanner.Stats());
        return (east, westA, westB, ramp);
    }

    private static double Off(CrossSectionPlanner.Line l) => l.Plan.Zip(l.Shifted, (a, b) => a.DistanceTo(b)).Max();

    [Fact]
    public void AnOsmMotorwayKeepsItsLineAndSoDoesItsRamp()
    {
        var (east, westA, westB, ramp) = Plan(24, i => $"w149833922{i}");
        foreach (var l in new[] { east, westA, westB, ramp })
        {
            Assert.True(Off(l) < 0.01, $"{l.Segment.Class} {l.Key} moved {Off(l):F2} m");
            Assert.False(l.IsShifted);
        }
    }

    /// <summary>10 m apart, two 10.5 m pavings lack 1.9 m for the 1.4 m median: 0.95 m each, and the paving is as far apart as Switzerland's.</summary>
    [Fact]
    public void OsmCarriagewaysTooCloseMoveByWhatIsMissing()
    {
        var (east, westA, westB, ramp) = Plan(10, i => $"w{i}");
        foreach (var l in new[] { east, westA, westB })
            Assert.All(l.Plan.Zip(l.Shifted, (a, b) => a.DistanceTo(b)), d => Assert.Equal(0.95, d, 2));
        Assert.Equal(2 * CrossSectionPlanner.InnerEdgeFromAxis, westA.Shifted[0].Y - east.Shifted[^1].Y - 10.5, 2);
        Assert.True(ramp.Shifted[^1].DistanceTo(westA.Shifted[^1]) < 0.01);
    }

    [Fact]
    public void AnOsmCarriagewayWithNoPartnerStays()
    {
        var alone = Line(RoadClass.Motorway, "w1", 1, (100, 500), (900, 500));
        var beside = Line(RoadClass.Ramp, "w2", 1, (900, 492), (100, 492));         // a ramp beside it the other way
        var sameWay = Line(RoadClass.Motorway, "w3", 1, (100, 509), (900, 509));    // a parallel road the same way
        CrossSectionPlanner.Plan([alone, beside, sameWay], null, new CrossSectionPlanner.Stats());
        Assert.All(new[] { alone, beside, sameWay }, l => Assert.True(Off(l) < 0.01));
    }

    /// <summary>From 24 m to 9 m apart and on: the push follows the gap, never faster than 1 in 40, over the lines' nodes too.</summary>
    [Fact]
    public void ThePushGrowsGently()
    {
        var east = Line(RoadClass.Motorway, "w1", 1, (100, 512), (400, 512), (450, 504.5), (900, 504.5));
        var westA = Line(RoadClass.Motorway, "w2", 1, (900, 495.5), (450, 495.5));
        var westB = Line(RoadClass.Motorway, "w3", 1, (450, 495.5), (400, 488), (100, 488));
        CrossSectionPlanner.Plan([east, westA, westB], null, new CrossSectionPlanner.Stats());
        Assert.True(east.Shifted[0].DistanceTo(east.Plan[0]) < 0.01, "24 m apart: where OSM draws it");
        Assert.Equal(1.45, east.Shifted[^1].DistanceTo(east.Plan[^1]), 2);
        Assert.True(westA.Shifted[^1].DistanceTo(westB.Shifted[0]) < 0.001);
        foreach (var l in new[] { east, westA, westB })
            for (int i = 1; i < l.Plan.Length; i++)
            {
                double step = Math.Abs(l.Shifted[i].DistanceTo(l.Plan[i]) - l.Shifted[i - 1].DistanceTo(l.Plan[i - 1]));
                Assert.True(step <= l.Plan[i].DistanceTo(l.Plan[i - 1]) / 40 + 0.05, $"{l.Key} at {i}: {step:F2} m");   // (a bend's mitre on top)
            }
    }

    [Theory]
    [InlineData("{{7A3C1D5E-0000-4000-8000-00000000000{0}}}")]   // swissTLM3D
    [InlineData("{{386-ON-FE{0}}}")]                            // a design's: the test region's Ontario freeway, drawn as TLM draws one
    [InlineData("{{osm-w2735451{0}}}")]                          // a design imported from OSM: not the way itself
    [InlineData(null)]                                          // no key (BD TOPO without one)
    public void EveryOtherMotorwayIsStillMovedApart(string? uuid)
    {
        var (east, westA, westB, ramp) = Plan(2 * CrossSectionPlanner.TlmHalfSeparation, i => uuid is null ? null : string.Format(uuid, i));
        double gap = westB.Shifted[^1].Y - east.Shifted[0].Y - east.Width / 2 - westB.Width / 2;
        Assert.Equal(2 * CrossSectionPlanner.InnerEdgeFromAxis, gap, 2);
        Assert.True(ramp.Shifted[^1].DistanceTo(westA.Shifted[^1]) < 0.01, "the ramp's end stays on the carriageway's node");
        Assert.True(Off(ramp) > 4);
    }

    [Theory]
    [InlineData("w27354514", true)]
    [InlineData("w", false)]
    [InlineData("west", false)]
    [InlineData("{w27354514}", false)]
    [InlineData("-", false)]
    public void OnlyAnOsmWaysOwnKeyIsOne(string uuid, bool osm) => Assert.Equal(osm, new RawRoads.Key(uuid, 0, 0).IsOsmWay);
}
