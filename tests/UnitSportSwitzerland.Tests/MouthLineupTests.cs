using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Junction cores that became a slab of asphalt since #2944's wider medians (#3019): a mouth pushed out towards
/// <c>CorePlanner.MostMouth</c>, or two near junctions merged into one core paving the block between. Two of the four causes
/// measured in London are tested here on designs, the third (oversized merges refused) by its limit: London's refused merges did
/// not reproduce from designed arms nor from a London OSM extract, and the network stage lists them (<c>[merge-refused]</c>).
/// </summary>
public sealed class MouthLineupTests
{
    private static DesignStrip S(string kind, double width, string? travel = null) => new() { Kind = kind, Width = width, Travel = travel };

    /// <summary>Three car lanes each way round an island of <paramref name="island"/> m (none at 0).</summary>
    private static List<DesignStrip> Wide(double island) => island > 0
        ? [S("sidewalk", 1.5), S("verge", 2), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"), S("island", island),
           S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("verge", 2), S("sidewalk", 1.5)]
        : [S("sidewalk", 1.5), S("verge", 2), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"),
           S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("verge", 2), S("sidewalk", 1.5)];

    /// <summary>
    /// #3019's #2 (London 43.0074,-81.2120): a crossroads A on an arterial whose east arm carries an island of
    /// <paramref name="island"/> m, and a small crossroads B <paramref name="street"/> m south of it on the side street.
    /// </summary>
    private static RoadDesign NearPair(double island, double street) => new()
    {
        Name = "near-pair",
        Rules = "ontario",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad { Id = "W", Points = [new(50, 500), new(500, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "primary", Profile = Wide(0) },
            new DesignRoad { Id = "E", Points = [new(500, 500), new(950, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "primary", Profile = Wide(island) },
            new DesignRoad { Id = "N", Points = [new(500, 500), new(500, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            new DesignRoad { Id = "AB", Points = [new(500, 500 - street), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            new DesignRoad { Id = "BS", Points = [new(500, 100), new(500, 500 - street)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            new DesignRoad { Id = "BW", Points = [new(300, 500 - street), new(500, 500 - street)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "residential" },
            new DesignRoad { Id = "BE", Points = [new(500, 500 - street), new(700, 500 - street)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "residential" },
        ],
    };

    /// <summary>The paved area of a tile's junction caps (m²).</summary>
    private static double CoreArea(RoadTile tile)
    {
        double area = 0;
        foreach (var j in tile.Junctions)
        {
            var v = j.Vertices;
            for (int q = 0; q < j.Indices.Length; q += 3)
            {
                int a = j.Indices[q] * 3, b = j.Indices[q + 1] * 3, c = j.Indices[q + 2] * 3;
                area += Math.Abs((v[b] - v[a]) * (v[c + 2] - v[a + 2]) - (v[c] - v[a]) * (v[b + 2] - v[a + 2])) * 0.5;
            }
        }
        return area;
    }

    /// <summary>
    /// Rule B's limit (#3019): a merged core is refused where it paves more than 1.5 times and more than 300 m² beyond the cores it
    /// takes in. The measured London places: #1's regrowth (3,117 m² for 1,235), Perly's merge in Geneva's test region (817 for 201,
    /// refused when the rules ran there too), #6's plain core (1,108 for today's 369); and merges that only grow a junction: two
    /// small crossroads doubled (2 x 150 into 600), a big one gaining a third (900 into 1,300).
    /// </summary>
    [Theory]
    [InlineData(3117, 1235, true)]
    [InlineData(817, 201, true)]
    [InlineData(1108, 369, true)]
    [InlineData(600, 300, false)]
    [InlineData(1300, 900, false)]
    [InlineData(1400, 1000, false)]
    public void A_core_paving_far_more_than_it_replaces_is_refused(double area, double before, bool refused) =>
        Assert.Equal(refused, UnitSport.Tools.RoadGen.Rewrite.TileRewriter.PavesFarMore(area, before));

    /// <summary>
    /// #2: the island at A's east mouth widens A's right turn off the side street, so A needs more of the street to B than its
    /// half. B needs far less than its own, so A takes what B leaves: two cores, as without the island. Before #3019 both
    /// stayed at half, A's turn failed and A and B merged into one core.
    /// </summary>
    [Fact]
    public void A_street_left_over_is_taken()
    {
        var plain = Assert.Single(DesignBuild.Run(NearPair(0, 22)).RoadTiles);
        var island = Assert.Single(DesignBuild.Run(NearPair(3.12, 22)).RoadTiles);
        Assert.Equal(2, plain.Junctions.Count);
        Assert.True(island.Junctions.Count == 2, $"the island merges A and B into {island.Junctions.Count} core(s), {CoreArea(island):0} m² (without it {CoreArea(plain):0} m²)");
    }

    /// <summary>
    /// A T on a four-lane street whose east arm leaves the node over a 2 m stub turned <paramref name="kink"/> degrees off its
    /// line, then runs on <paramref name="after"/> degrees off the west arm's line (#3019's #5: London's link 1819 at 42.9395,-81.2745).
    /// </summary>
    private static JunctionPlan StubT(double kink, double after = 0)
    {
        var centre = new Vec2(2600000, 1200000);
        var jp = new JunctionPlan { Node = 1, Centre = centre, Lights = false, SlabGuards = true };
        var side = new RoadSide(SidewalkDm: 20, KerbCm: 12);
        var street = new RoadAttributes(LanesForward: 2, LanesBackward: 2, WidthCm: 1400, Left: side, Right: side);
        var k = kink * Math.PI / 180;
        var stub = centre + Vec2.FromHeading(k) * 2;
        var axes = new[]
        {
            new ArmAxis([centre, stub, stub + Vec2.FromHeading(after * Math.PI / 180) * 200]),
            ArmAxis.Straight(centre, Math.PI / 2 * 3),
            ArmAxis.Straight(centre, Math.PI),
        };
        var headings = new[] { k, Math.PI / 2 * 3, Math.PI };
        for (int i = 0; i < 3; i++)
        {
            var normal = Section.Normal(street, 14f, junctionAtEnd: true);
            var moves = i == 1 ? SignalMoves.Left | SignalMoves.Right : SignalMoves.Through | (i == 0 ? SignalMoves.Right : SignalMoves.Left);
            var wants = new ArmWants(false, moves, SignalMoves.None, [], null, [], false, false);
            var mouth = MouthPlanner.Wanted(normal, wants);
            var arm = new ArmPlan { Arm = i, LinkId = i, Heading = headings[i], Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Axis = axes[i] };
            if (i == 0) { arm.Toward[SignalMoves.Through] = 2; arm.Toward[SignalMoves.Right] = 1; }
            if (i == 2) { arm.Toward[SignalMoves.Through] = 0; arm.Toward[SignalMoves.Left] = 1; }
            if (i == 1) { arm.Toward[SignalMoves.Left] = 2; arm.Toward[SignalMoves.Right] = 0; }
            jp.Arms.Add(arm);
        }
        return jp;
    }

    /// <summary>
    /// #5: whether a connector turns was told from the arms' first metre. Over the 2 m stub the through lanes counted as a
    /// turn, and at the real mouths their lines meet a degree or two apart, far out: that "turn" pushed two mouths out to
    /// 27-29 m (959 m² where the straight T paves 464). It no longer turns there, so it sets no mouth.
    /// </summary>
    [Theory]
    [InlineData(35, -2.5)]
    [InlineData(-35, 2.5)]
    [InlineData(35, -4)]
    public void A_bend_through_a_kinked_stub_sets_no_mouth(double kink, double after)
    {
        var straight = CorePlanner.Plan(StubT(0));
        var core = CorePlanner.Plan(StubT(kink, after));
        string Show() => $"{core.Area:0} m² (straight {straight.Area:0}), mouths {string.Join(" ", core.Mouths.Select(m => $"{m.Arm}:{m.Station:0.0}"))}";
        Assert.All(core.Mouths, m => Assert.True(m.Station < 17, Show()));
        Assert.True(core.Area < straight.Area * 1.1, Show());
    }
}
