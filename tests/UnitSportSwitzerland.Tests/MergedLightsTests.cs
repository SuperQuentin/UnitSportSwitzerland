using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3262: where junctions are merged (#818 phase 5c), every approach that had a signal head at any of its members keeps one;
/// otherwise the merge does not happen. Geneva, Acacias (2501984,1114418): a split pair of lights 20 m apart; the staged build drew
/// one signal of 3 approaches where the live one had 5, the east member's three approaches left with their road and no head.
/// </summary>
public sealed class MergedLightsTests
{
    /// <summary>
    /// A main road east-west; two cross streets <paramref name="apart"/> m apart, each crossing it; OSM signals on both nodes.
    /// </summary>
    private static RoadDesign SplitPair(double apart, bool bothLit = true)
    {
        double x0 = 500, x1 = 500 + apart;
        var design = new RoadDesign
        {
            Name = "merged-lights",
            Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
            Roads =
            [
                Main("W", new(100, 500), new(x0, 500)),
                Main("M", new(x0, 500), new(x1, 500)),
                Main("E", new(x1, 500), new(900, 500)),
                Side("N0", new(x0, 500), new(x0, 900)),
                Side("S0", new(x0, 100), new(x0, 500)),
                Side("N1", new(x1, 500), new(x1, 900)),
                Side("S1", new(x1, 100), new(x1, 500)),
            ],
            Signals = bothLit
                ? [new DesignSignal { Id = "L0", At = new(x0, 500) }, new DesignSignal { Id = "L1", At = new(x1, 500) }]
                : [new DesignSignal { Id = "L0", At = new(x0, 500) }],
        };
        return design;

        static DesignRoad Main(string id, DesignPoint a, DesignPoint b) => new()
        {
            Id = id, Points = [a, b], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "primary", Sidewalk = "both",
            Stretches = [new DesignStretch { From = 0, To = Math.Sqrt((b.E - a.E) * (b.E - a.E) + (b.N - a.N) * (b.N - a.N)), LanesForward = 2, LanesBackward = 2 }],
        };
        static DesignRoad Side(string id, DesignPoint a, DesignPoint b) => new()
        {
            Id = id, Points = [a, b], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary", Sidewalk = "both",
        };
    }

    /// <summary>Each approach (a stop line in a signal record) and whether a car head faces it: a Main or Second pole of the arm
    /// whose car heads face out along it (within 60 degrees), or an overhead of the arm with heads.</summary>
    private static List<(float X, float Z, bool Head)> Approaches(RoadTile tile) => Approaches(tile.Signals);

    private static List<(float X, float Z, bool Head)> Approaches(IEnumerable<RoadSignal> signals)
    {
        var list = new List<(float, float, bool)>();
        foreach (var s in signals)
            for (int a = 0; a * 3 + 2 < s.Stops.Length; a++)
            {
                float px = s.Stops[a * 3], pz = s.Stops[a * 3 + 2];
                if (float.IsNaN(px)) continue;
                float ox = px - s.X, oz = pz - s.Z, ol = MathF.Sqrt(ox * ox + oz * oz);
                if (ol > 1e-3f) { ox /= ol; oz /= ol; }
                bool head = s.Overheads.Any(o => o.Arm == a && o.Heads.Count > 0);
                foreach (var pole in s.Poles)
                {
                    if (pole.Arm != a || (pole.Flags & (SignalPoleFlags.Main | SignalPoleFlags.Second)) == 0) continue;
                    float fx = -MathF.Sin(pole.CarHeading), fz = -MathF.Cos(pole.CarHeading);
                    if (fx * ox + fz * oz > 0.5f) head = true;
                }
                list.Add((px, pz, head));
            }
        return list;
    }

    private static string Show(RoadTile tile) => string.Join("; ", tile.Signals.Select(s =>
        $"signal at {s.X:F0},{s.Z:F0}: {string.Join(", ", Approaches([s]).Select(a => $"{a.X:F0},{a.Z:F0}{(a.Head ? "" : " NO HEAD")}"))}"));

    [Theory]
    [InlineData(20)]
    [InlineData(28)]
    public void A_split_pair_of_lights_keeps_a_head_on_every_approach(double apart)
    {
        var tile = Assert.Single(DesignBuild.Run(SplitPair(apart)).RoadTiles);
        var approaches = Approaches(tile);
        // six roads come in: the main road from west and east, the four cross streets
        Assert.True(approaches.Count >= 6, $"every road in is an approach ({Show(tile)})");
        Assert.True(approaches.All(a => a.Head), $"every approach has a head facing it ({Show(tile)})");
    }

    [Theory]
    [InlineData(20)]
    [InlineData(28)]
    public void A_lit_node_beside_an_unlit_one_keeps_its_heads(double apart)
    {
        var tile = Assert.Single(DesignBuild.Run(SplitPair(apart, bothLit: false)).RoadTiles);
        var approaches = Approaches(tile);
        Assert.True(approaches.Count >= 3, $"the lit node's roads in are approaches ({Show(tile)})");
        Assert.True(approaches.All(a => a.Head), $"every approach has a head facing it ({Show(tile)})");
    }

    /// <summary>
    /// Acacias, Geneva (#3262): the lit node east of a merged pair of lights, its four arms as the layout gave them (the
    /// internal link to the merged core with no road in). Its riders' left-turn group off a bike box never turned green, the
    /// plan failed and the junction lost its lights without a word. Dropping that group keeps the plan, with a car group on
    /// every approach.
    /// </summary>
    [Fact]
    public void A_riders_left_turn_group_never_green_costs_the_riders_group_not_the_lights()
    {
        var arms = new List<SignalArm>
        {
            new(-2.5390730293609973, In: false, Out: true, SpeedKmh: 50, CrossingM: 8, Rank: 22, ThroughLanes: 2),
            new(5.3722912716129825, In: true, Out: true, RightPocket: true, Pedestrians: true, SpeedKmh: 60, CrossingM: 13, Rank: 6,
                BikeRightOnRed: true, RiderLeft: true, StorageM: 13.029254f, LeftStorageM: 11.35f, RightStorageM: 13.029254f, RiderBox: true, ThroughLanes: 1),
            new(0.5641342705557123, In: true, Out: true, LeftPocket: true, Pedestrians: true, SpeedKmh: 50, CrossingM: 6, Rank: 22,
                StorageM: 6, LeftStorageM: 6, RightStorageM: 6, ThroughLanes: 1),
            new(2.247697141466947, In: true, Out: true, LeftPocket: true, SpeedKmh: 60, CrossingM: 11.055884f, Rank: 22, Banned: SignalMoves.Right,
                StorageM: 6, LeftStorageM: 6, RightStorageM: 6, ThroughLanes: 1),
        };
        SignalPlan Build() => SignalPlan.Build(arms, 1989466370u, false, true, SignalTiming.Swiss);
        var plan = Build();
        Assert.Contains(plan.Validate(), e => e.Contains("(Bike arm 1)"));   // as the layout built it

        plan = UnitSport.Tools.RoadGen.Rewrite.TileRewriter.WithoutRidersNeverGreen(arms, plan, Build);

        Assert.Empty(plan.Validate());
        for (int a = 1; a < arms.Count; a++)
            Assert.Contains(plan.Groups, g => g.Kind == SignalGroupKind.Car && g.Arm == a);
        Assert.False(arms[1].RiderLeft);   // the riders turn left with the cars
        Assert.True(arms[1].Pedestrians);  // and nothing else was taken
    }
}
