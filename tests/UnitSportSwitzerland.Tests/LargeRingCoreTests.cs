using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A larger ring where dual carriageways meet (#2759, Sion 2910723,1320643: ring radius 14 m, two lanes, nine arms, most of them one-way
/// halves running onto and off the ring at up to 56 degrees from its radius): laid whole as any roundabout. Before, one such arm refused
/// the ring; its nodes were laid as one plain junction, kerbs straight between the arms, and written "as laid" though its checks failed.
/// </summary>
public sealed class LargeRingCoreTests
{
    private const double Radius = 14.2;
    private const float RingWidth = 8;

    private static RoundaboutShaper.Ring Ring() => new(Vec2.Zero, Radius, RingWidth, [(0, 500)]);

    /// <summary>An arm drawn from its node on the ring outward; way +1 an exit, -1 an entry, 0 both ways.</summary>
    private static ArmPlan Arm(int id, int way, int lanes, double width, double reach, params (double X, double Y)[] points)
    {
        var section = Section.Normal(new RoadAttributes(OneWay: (sbyte)way, LanesForward: (byte)lanes, LanesBackward: (byte)(way == 0 ? lanes : 0),
            WidthCm: (ushort)Math.Round(width * 100)), (float)width, junctionAtEnd: false);
        var axis = new ArmAxis(points.Select(p => new Vec2(p.X, p.Y)).ToList());
        return new ArmPlan { Arm = id, LinkId = id, AtEnd = false, Heading = axis.DirAt(0).Heading, Normal = section, Wanted = section, Mouth = section, Base = section,
            Wants = new ArmWants(false, SignalMoves.Through, SignalMoves.None, [], null, [], false, false), Axis = axis, Length = axis.Length, Reach = reach };
    }

    /// <summary>The Sion ring's arms, about its centre, as OSM draws them.</summary>
    private static JunctionPlan Sion()
    {
        var jp = new JunctionPlan { Node = 1, Centre = Vec2.Zero, Lights = false };
        jp.Arms.AddRange([
            Arm(0, -1, 2, 6, 1e9, (13.6, 4.7), (19.7, 0.6), (24.4, -1.8), (30.5, -4), (46.8, -8.7), (95.1, -19.5)),
            Arm(1, 0, 1, 6, 1e9, (29.7, 25.2), (60, 50)),
            Arm(2, 1, 1, 4, 1e9, (-0.1, 14.4), (-4.3, 20.4), (-11, 31.9), (-34.6, 108.1)),
            Arm(3, 1, 1, 5, 1e9, (-10, 10.3), (-17, 9.2), (-28.4, 8.3), (-67.1, 16.2)),
            Arm(4, -1, 1, 5, 1e9, (-13.1, -5), (-19.6, -1.6), (-25.6, 1.2), (-29.3, 2.1), (-79.5, 17.1)),
            Arm(5, 1, 1, 4, 1e9, (-9, -10.6), (-12.9, -16.1), (-22.5, -23.6), (-65.3, -40)),
            Arm(6, 1, 1, 3, 1e9, (-7.3, -11.9), (-4, -19.5), (-1.3, -25), (7.2, -43.8), (16.5, -76.1)),
            Arm(7, -1, 2, 6, 9, (7.4, -11.9), (7, -18.4), (6.9, -23.9), (8.2, -29.8)),
            Arm(8, 1, 2, 6, 21, (8.7, -10.9), (17.1, -10.2), (21.9, -10.2), (28.9, -11.4), (50.2, -16.1)),
        ]);
        return jp;
    }

    [Fact]
    public void A_ring_of_dual_carriageways_is_laid_whole()
    {
        var core = RoundaboutCore.Plan(Sion(), Ring());
        Assert.Null(core.Refused);
        Assert.True(core.IsRing);
        Assert.True(core.Simple, "the outline crosses itself");
        Assert.Equal(0, core.ConnectorsOutside);
        Assert.Equal(0, RoundaboutCore.Unpaved(core.Outline, core.Triangles, Ring()));
        // a give-way row at each entry's ring edge: its middle on it, the row of the entry leaning past the limit (arm 0) along it end to end
        double edge = Radius + RingWidth / 2;
        Assert.Equal(4, core.Teeth.Count);
        Assert.All(core.Teeth, t => Assert.InRange(((t.Left + t.Right) * 0.5).Length, edge - 0.5, edge + 1.5));
        Assert.Equal(1, core.Teeth.Count(t => Math.Abs(t.Left.Length - edge - RoundaboutCore.TeethOut) < 0.05 && Math.Abs(t.Right.Length - edge - RoundaboutCore.TeethOut) < 0.05));
        // no mouth of an arm starting on the ring far out along it, and none past its share of a short street
        Assert.All(core.Mouths.Where(m => m.Arm != 1), m => Assert.True(m.Station < 22, $"arm {m.Arm} mouth {m.Station:F1}"));
        Assert.True(core.Mouths.Single(m => m.Arm == 7).Station < 11);
        // every path goes round the ring its way, less than once
        foreach (var c in core.Connectors)
        {
            double turned = 0;
            for (int k = 1; k < c.Centre.Count; k++) turned += Angles.Delta(c.Centre[k - 1].Heading, c.Centre[k].Heading);
            Assert.InRange(turned, -0.6, 2 * Math.PI);
            Assert.True(c.Centre.All(p => p.Length > Radius - 1), $"{c.FromArm}->{c.ToArm} crosses the central island");
        }
    }

    [Fact]
    public void An_arm_turned_against_the_traffic_still_refuses_the_ring()
    {
        var jp = Sion();
        // the west exit drawn as an entry: 55 degrees the wrong way round
        jp.Arms[3] = Arm(3, -1, 1, 5, 1e9, (-10, 10.3), (-17, 9.2), (-28.4, 8.3), (-67.1, 16.2));
        Assert.NotNull(RoundaboutCore.Plan(jp, Ring()).Refused);
    }

    [Fact]
    public void A_plain_core_for_a_rings_nodes_is_seen_to_cut_into_the_ring()
    {
        // (the arms' moves as a junction's: none given, the kerbs straight between the mouths)
        var plain = CorePlanner.Plan(Sion());
        Assert.False(plain.IsRing);
        Assert.True(RoundaboutCore.Unpaved(plain.Outline, plain.Triangles, Ring()) > RoundaboutCore.MostUnpaved);
    }
}
