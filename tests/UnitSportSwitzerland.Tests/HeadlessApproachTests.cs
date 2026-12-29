using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3395: every lit approach has a car head facing it, or a [WARN] line naming it. #3262's count found 23 approaches without one
/// over the staged region: ten whose poles "faced away" (each faced its arm; the count took the bearing from the junction's centre
/// to the stop line, which in a merged core or a line 3 m from the centre is not the arm's), thirteen with no pole at all (every
/// spot beside both kerbs and round them blocked, and nothing said so).
/// </summary>
public sealed class HeadlessApproachTests
{
    private static SignalPlan FourArms() => SignalPlan.Build(
        [
            new SignalArm(0, In: true, Out: true),
            new SignalArm(Math.PI / 2, In: true, Out: true),
            new SignalArm(Math.PI, In: true, Out: true),
            new SignalArm(-Math.PI / 2, In: true, Out: true),
        ], 1u, false, false, SignalTiming.Swiss);

    /// <summary>A car head facing out along the leaf's (east, north) direction, as RoadGen writes CarHeading: atan2(-east, north).</summary>
    private static float Facing(double east, double north) => (float)Math.Atan2(-east, north);

    /// <summary>
    /// Arm 0 leaves east; its line stands 25 m due north of the centre, as in a merged core whose centre lies off the arm. A pole
    /// facing east faces the arm's drivers; the centre's bearing to the line (north) would have called it turned away. A pole
    /// facing west, back over the junction, does not face them.
    /// </summary>
    [Fact]
    public void A_pole_counts_by_the_arm_it_serves_not_by_the_bearing_to_its_line()
    {
        float[] stops = [0, 0, -25, float.NaN, 0, float.NaN, float.NaN, 0, float.NaN, float.NaN, 0, float.NaN];
        var facing = new RoadSignal { Stops = stops, Plan = FourArms(), Poles = [new SignalPole(3, 0, -24, Facing(1, 0), 0, 0, SignalPoleFlags.Main)] };
        Assert.True(facing.HasCarHead(0));

        var turned = new RoadSignal { Stops = stops, Plan = FourArms(), Poles = [new SignalPole(3, 0, -24, Facing(-1, 0), 0, 0, SignalPoleFlags.Main)] };
        Assert.False(turned.HasCarHead(0));

        // (a walkers' pole of the arm carries no car head; a car pole of another arm is not this arm's)
        var other = new RoadSignal
        {
            Stops = stops, Plan = FourArms(),
            Poles = [new SignalPole(3, 0, -24, Facing(1, 0), 0, 0, SignalPoleFlags.Pedestrian), new SignalPole(3, 0, -24, Facing(1, 0), 0, 1, SignalPoleFlags.Main)],
        };
        Assert.False(other.HasCarHead(0));
    }

    /// <summary>An approach with no pole has no head; its left pole carrying the main head (#1709) gives it one.</summary>
    [Fact]
    public void An_approach_without_a_pole_has_no_head_and_its_left_pole_gives_it_one()
    {
        float[] stops = [10, 0, 0, float.NaN, 0, float.NaN, float.NaN, 0, float.NaN, float.NaN, 0, float.NaN];
        Assert.False(new RoadSignal { Stops = stops, Plan = FourArms() }.HasCarHead(0));
        var left = new RoadSignal { Stops = stops, Plan = FourArms(), Poles = [new SignalPole(10, 0, -4, Facing(1, 0), 0, 0, SignalPoleFlags.Second)] };
        Assert.True(left.HasCarHead(0));
    }

    /// <summary>
    /// A lit crossroads; with <paramref name="walled"/>, the south street runs between two buildings standing on its kerbs right up
    /// to the main road, so its approach has no clear ground for a pole on either side or round them; the walls
    /// start <paramref name="wallFrom"/> m north of the tile's origin (440: 60 m back from the main road's centre, past any spot a
    /// pole or mast arm is looked for).
    /// </summary>
    private static RoadDesign Crossroads(bool walled, int wallFrom = 440) => new()
    {
        Name = "headless-approach",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            Road("W", new(100, 500), new(500, 500), "10m Strasse", "primary"),
            Road("E", new(500, 500), new(900, 500), "10m Strasse", "primary"),
            Road("N", new(500, 500), new(500, 900), "6m Strasse", "tertiary"),
            Road("S", new(500, 100), new(500, 500), "6m Strasse", "tertiary"),
        ],
        Signals = [new DesignSignal { Id = "L", At = new(500, 500) }],
        Buildings = walled
            ? [new DesignBuilding { Id = "SE", Min = new(501, wallFrom), Max = new(530, 495), Height = 15 },
               new DesignBuilding { Id = "SW", Min = new(470, wallFrom), Max = new(499, 495), Height = 15 }]
            : [],
    };

    private static DesignRoad Road(string id, DesignPoint a, DesignPoint b, string cls, string highway) => new()
    {
        Id = id, Points = [a, b], Class = cls, Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = highway, Sidewalk = "both",
    };

    private static (int Approaches, List<string> Headless) Count(RoadTile tile)
    {
        int n = 0;
        var headless = new List<string>();
        foreach (var s in tile.Signals)
            for (int a = 0; a * 3 + 2 < s.Stops.Length; a++)
            {
                if (float.IsNaN(s.Stops[a * 3])) continue;
                n++;
                if (!s.HasCarHead(a)) headless.Add($"arm {a} out at {s.Plan.Arms[a].Heading * 180 / Math.PI:F0} deg, line at {s.Stops[a * 3]:F0},{s.Stops[a * 3 + 2]:F0}");
            }
        return (n, headless);
    }

    /// <summary>An open crossroads: every approach has a head facing it, and none is named.</summary>
    [Fact]
    public void Every_approach_of_an_open_crossroads_has_a_head()
    {
        var build = DesignBuild.Run(Crossroads(walled: false));
        var (n, headless) = Count(Assert.Single(build.RoadTiles));
        Assert.Equal(4, n);
        Assert.Empty(headless);
        Assert.Equal(0, build.Stats.Network.LayoutWrite.ApproachesHeadless);
    }

    /// <summary>
    /// The walled street: whether or not a spot is found for its head, every approach without one is counted (and so has its
    /// [WARN] line): never silently, as #3262's thirteen were.
    /// </summary>
    [Fact]
    public void An_approach_with_no_clear_ground_for_a_pole_is_named()
    {
        var build = DesignBuild.Run(Crossroads(walled: true));
        var (n, headless) = Count(Assert.Single(build.RoadTiles));
        Assert.Equal(4, n);
        Assert.Equal(headless.Count, build.Stats.Network.LayoutWrite.ApproachesHeadless);
    }

    /// <summary>
    /// Walls only near the main road (#3395): no spot near the line is clear, but the kerb is further back, so the approach's heads
    /// hang on a mast arm from there, over its lane, facing its drivers, and nothing is left headless.
    /// </summary>
    [Fact]
    public void An_approach_walled_only_near_its_line_gets_a_mast_arm_from_further_back()
    {
        var build = DesignBuild.Run(Crossroads(walled: true, wallFrom: 480));
        var tile = Assert.Single(build.RoadTiles);
        var (n, headless) = Count(tile);
        Assert.Equal(4, n);
        Assert.Empty(headless);
        var stats = build.Stats.Network.LayoutWrite;
        Assert.Equal(0, stats.ApproachesHeadless);
        Assert.Equal(1, stats.MainHeadsMastArm);
        var mast = Assert.Single(tile.Signals.SelectMany(x => x.Overheads), o => o.Kind == OverheadKind.Arm);
        Assert.NotEmpty(mast.Heads);
    }
}
