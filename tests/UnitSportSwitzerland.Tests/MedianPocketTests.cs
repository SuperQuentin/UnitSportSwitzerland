using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Left pockets in a merged dual carriageway's median (#2930). A London arterial mapped as two one-ways is one road with an
/// <see cref="StripKind.Island"/> down the middle (#2439). OSM's <c>turn:lanes</c> list its left-only lane, and the merge counts
/// that lane in the island's width, not in the through lanes. At the lights the left pocket is built in the median: the island
/// gives the pocket its width and keeps the rest beside it, and the pocket closes over its taper as the island opens again,
/// with no step in the road's edge. Where the median is narrower than the pocket, the approach widens outward by the rest.
/// The merge's side (the island's width): <c>TerrainPreprocessor --osm-check</c>.
/// </summary>
public sealed class MedianPocketTests
{
    private static DesignStrip S(string kind, double width, string? travel = null) => new() { Kind = kind, Width = width, Travel = travel };

    /// <summary>Two through lanes each way and a median of <paramref name="island"/> metres.</summary>
    private static List<DesignStrip> Arterial(double island) =>
    [
        S("sidewalk", 2), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"), S("island", island),
        S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("sidewalk", 2),
    ];

    private static List<List<string>> Turns(params string[] lanes) => lanes.Select(t => t.Length == 0 ? new List<string>() : t.Split(';').ToList()).ToList();

    /// <summary>
    /// A lit crossroads of the arterial (west and east arms, each arriving with <c>left|||right</c> on its two through lanes,
    /// as the merge writes them) and a tertiary street.
    /// </summary>
    private static RoadDesign Design(double island, bool lefts = true) => new()
    {
        Name = "median-pockets",
        Rules = "ontario",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad
            {
                Id = "W", Points = [new(50, 500), new(500, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
                Highway = "primary", Profile = Arterial(island),
                Stretches = [new DesignStretch { From = 0, To = 450, LanesForward = 2, LanesBackward = 2, TurnForward = lefts ? Turns("left", "", "", "right") : Turns("through", "through", "right") }],
            },
            new DesignRoad
            {
                Id = "E", Points = [new(500, 500), new(950, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
                Highway = "primary", Profile = Arterial(island),
                Stretches = [new DesignStretch { From = 0, To = 450, LanesForward = 2, LanesBackward = 2, TurnBackward = lefts ? Turns("left", "", "", "right") : Turns("through", "through", "right") }],
            },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            new DesignRoad { Id = "N", Points = [new(500, 500), new(500, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    private static string Show(RoadTransition t) => $"{t.Stations.Length} st {t.Stations[^1]:0} m: "
        + string.Join(",", t.Strips.Select(s => $"{s.Kind}#{s.Id}/{s.Moves}[{s.Widths[0]:0.00}-{s.Widths[^1]:0.00}]"));

    /// <summary>The arterial's two approaches: the transitions with a left pocket and the median.</summary>
    private static List<RoadTransition> Approaches(RoadTile tile) => tile.Transitions
        .Where(t => t.Stations.Length > 2 && t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId) && t.Strips.Any(s => s.Kind == StripKind.Island)).ToList();

    [Fact]
    public void The_left_pocket_is_built_in_the_median()
    {
        var design = Design(6.3);
        var errors = DesignValidator.Validate(design).Where(e => e.Severity == DesignSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.ToString())));
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var approaches = Approaches(tile);
        Assert.True(approaches.Count == 2, string.Join(" || ", tile.Transitions.Select(Show)));
        foreach (var t in approaches)
        {
            var pocket = Assert.Single(t.Strips, s => s.Id == MouthPlanner.LeftPocketId);
            Assert.Equal(SignalMoves.Left, pocket.Moves);
            Assert.True(pocket.Widths.Max() >= MouthPlanner.Lane - 0.01f && pocket.Widths.Min() < 0.01f, Show(t));
            // no lead-in hatch: the median gives way to the pocket
            Assert.DoesNotContain(t.Strips, s => s.Id == TransitionPlanner.LeadInHatchId);
            // the island keeps what the pocket leaves of it at the mouth, its whole width at the far end
            var island = Assert.Single(t.Strips, s => s.Kind == StripKind.Island);
            Assert.True(Math.Abs(island.Widths.Max() - 6.3f) < 0.02f && Math.Abs(island.Widths.Min() - (6.3f - pocket.Widths.Max())) < 0.02f, Show(t));
            // the pocket closes as the island opens: the road is as wide all along but for the right pocket at the kerb
            float Inner(int k) => t.Strips.Where(s => s.Kind is not (StripKind.BikeLane or StripKind.Hatch) && StripKinds.InCarriageway(s.Kind) && !PocketRules.Right.Owns(s.Id)).Sum(s => s.Widths[k]);
            for (int k = 1; k < t.Stations.Length; k++)
                Assert.True(Math.Abs(Inner(k) - Inner(0)) < 0.05f, $"at {t.Stations[k]:0.0} m the lanes and median are {Inner(k):0.00} m, at the mouth {Inner(0):0.00} m; " + Show(t));
        }
    }

    /// <summary>
    /// The car paths from an approach's mouth (#2944, the traffic in the pocket): every left starts on the pocket's centre, and no
    /// other move starts there. A path end's offset is metres right of a driver arriving on the arm; the transition's are right of
    /// its drawing, so they flip where the segment starts at the junction.
    /// </summary>
    [Fact]
    public void The_left_paths_start_in_the_pocket()
    {
        var tile = Assert.Single(DesignBuild.Run(Design(6.3)).RoadTiles);
        var approaches = Approaches(tile);
        Assert.Equal(2, approaches.Count);
        foreach (var t in approaches)
        {
            var p = t.Segment.Points;
            bool atEnd = Math.Abs(p[^3] - 500) < 30 && Math.Abs(p[^1] - 500) < 30;
            float mx = atEnd ? p[^3] : p[0], mz = atEnd ? p[^1] : p[2];
            double s = atEnd ? t.Stations[^1] : 0;
            int k = t.Strips.FindIndex(x => x.Id == MouthPlanner.LeftPocketId);
            var (a, b) = t.SpanAt(k, s);
            float pocket = (a + b) / 2 * (atEnd ? 1 : -1);
            Assert.True(t.WidthAt(k, s) > MouthPlanner.Lane - 0.05f, "the pocket is open at the mouth: " + Show(t));
            // (the mouth may be a short piece of the same section past the transition: the paths from the arm's side of the core)
            var from = tile.JunctionPaths.Where(j => j.Kind == JunctionPathKind.Car && Math.Abs(j.From.Z - mz) < 0.5f
                && Math.Sign(j.From.X - 500) == Math.Sign(mx - 500) && Math.Abs(j.From.X - mx) < 10f).ToList();
            var lefts = from.Where(j => j.Move == SignalMoves.Left).ToList();
            Assert.True(lefts.Count > 0, $"no left from the mouth at {mx:0.0},{mz:0.0}: " + string.Join(", ", tile.JunctionPaths.Select(j => $"{j.Kind}/{j.Move}@{j.From.X:0.0},{j.From.Z:0.0}")));
            foreach (var j in lefts)
                Assert.True(Math.Abs(j.From.Offset - pocket) < 0.3f, $"a left starts {j.From.Offset:0.00} m right of the driver, the pocket's centre is {pocket:0.00} m: " + Show(t));
            Assert.DoesNotContain(from, j => j.Move != SignalMoves.Left && Math.Abs(j.From.Offset - pocket) < 1f);
        }
    }

    [Fact]
    public void Arrows_only_in_the_turn_lanes()
    {
        var tile = Assert.Single(DesignBuild.Run(Design(6.3)).RoadTiles);
        foreach (var t in Approaches(tile))
        {
            var cars = t.Strips.Where(s => s.Kind == StripKind.CarLane && s.Moves != SignalMoves.None).Select(s => s.Moves).ToList();
            // (left to right, or right to left where the arm's strips run against the drawing)
            SignalMoves[] wanted = [SignalMoves.Left, SignalMoves.Through, SignalMoves.Through, SignalMoves.Right];
            Assert.True(cars.SequenceEqual(wanted) || cars.SequenceEqual(wanted.AsEnumerable().Reverse()),
                "the pocket turns left, the two through lanes go straight on, the right pocket turns right: " + Show(t));
        }
    }

    [Fact]
    public void A_narrow_median_widens_the_approach_outward()
    {
        var tile = Assert.Single(DesignBuild.Run(Design(1.2)).RoadTiles);
        var approaches = Approaches(tile);
        Assert.True(approaches.Count == 2, string.Join(" || ", tile.Transitions.Select(Show)));
        foreach (var t in approaches)
        {
            var pocket = Assert.Single(t.Strips, s => s.Id == MouthPlanner.LeftPocketId);
            var island = Assert.Single(t.Strips, s => s.Kind == StripKind.Island);
            Assert.True(island.Widths.Min() < 0.01f && Math.Abs(island.Widths.Max() - 1.2f) < 0.02f, Show(t));
            // the carriageway is wider at the mouth by what the median lacks, and no narrower than the street anywhere
            // (the departing side's exit hatch, lining its lanes up across the junction, left out)
            float mouth = t.Strips.Sum(s => s.Kind is StripKind.CarLane or StripKind.Island ? s.Widths[0] : 0);
            float street = t.Strips.Sum(s => s.Kind is StripKind.CarLane or StripKind.Island ? s.Widths[^1] : 0);
            float grown = Math.Abs(mouth - street);
            Assert.True(Math.Abs(grown - (pocket.Widths.Max() - 1.2f + RightPocketWidth(t))) < 0.1f, $"grown {grown:0.00}: " + Show(t));
        }
    }

    [Fact]
    public void Without_a_left_pocket_the_median_runs_on_to_the_mouth()
    {
        // (Highbury Ave S: dropped at the mouth, the median came back as hatches the transition's first section missed)
        var tile = Assert.Single(DesignBuild.Run(Design(6.3, lefts: false)).RoadTiles);
        var islands = tile.Transitions.SelectMany(t => t.Strips.Where(s => s.Kind == StripKind.Island).Select(s => (t, s))).ToList();
        Assert.NotEmpty(islands);
        Assert.DoesNotContain(islands, x => x.t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId));
        foreach (var (t, s) in islands)
            Assert.True(s.Widths.All(w => Math.Abs(w - 6.3f) < 0.02f), Show(t));
    }

    [Fact]
    public void A_short_street_between_two_lights_has_one_median()
    {
        // (Highbury Ave: one transition for both ends of a short street; the median left of the centre line at each end came
        // out twice, the lanes beside it a median's width off the far mouth, and the junction was left to the old layout)
        var design = Design(6.3);
        design.Roads[1].Points = [new(500, 500), new(560, 500)];
        design.Roads[1].Stretches![0].To = 60;
        design.Roads.Add(new DesignRoad
        {
            Id = "E2", Points = [new(560, 500), new(950, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
            Highway = "primary", Profile = Arterial(6.3),
            Stretches = [new DesignStretch { From = 0, To = 390, LanesForward = 2, LanesBackward = 2, TurnBackward = Turns("left", "", "", "right") }],
        });
        design.Roads.Add(new DesignRoad { Id = "S2", Points = [new(560, 100), new(560, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
        design.Roads.Add(new DesignRoad { Id = "N2", Points = [new(560, 500), new(560, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
        design.Signals.Add(new DesignSignal { Id = "J2", At = new(560, 500) });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        Assert.Contains(tile.Transitions, t => t.Strips.Any(s => s.Kind == StripKind.Island));
        foreach (var t in tile.Transitions)
            Assert.True(t.Strips.Count(s => s.Kind == StripKind.Island) <= 1, Show(t));
    }

    /// <summary>No band outside the carriageway (a verge, a sidewalk) between two of its open strips, anywhere along a transition.</summary>
    private static string? BandBetweenLanes(RoadTransition t)
    {
        for (double s = 0; s <= t.Stations[^1] + 1e-6; s += 0.25)
        {
            var open = Enumerable.Range(0, t.Strips.Count).Where(k => t.WidthAt(k, s) > 1e-3f).ToList();
            int first = open.FindIndex(k => t.Strips[k].InCarriageway), last = open.FindLastIndex(k => t.Strips[k].InCarriageway);
            for (int i = first + 1; i < last; i++)
                if (!t.Strips[open[i]].InCarriageway)
                    return $"{t.Strips[open[i]].Kind} {t.Strips[open[i]].Id} ({t.WidthAt(open[i], s):0.00} m) between lanes at {s:0.0} m: " + Show(t);
        }
        return null;
    }

    /// <summary>
    /// (#2944) A short arm held to the seam with a right pocket and a verge at the kerb, onto a street with a lane more: no band
    /// between the lanes anywhere along it (London's two junctions not built had the verge opening inside the closing pocket; this
    /// design's arm is long enough that it did not, see <see cref="A_band_changes_at_a_seam_once_the_lanes_outside_it_closed"/>).
    /// </summary>
    [Fact]
    public void A_verge_opens_beyond_a_held_arms_right_pocket()
    {
        // (London, 42.937,-81.309: one lane each way and a 1.2 m median, left|through|right, onto a street with a lane more toward
        // the lights and a 2.3 m median 65 m out)
        static List<DesignStrip> Profile(int forward, double island) =>
        [
            S("sidewalk", 1.5), S("verge", 2), S("lane", 3.5, "backward"), S("island", island),
            .. Enumerable.Range(0, forward).Select(_ => S("lane", 3.5, "forward")), S("verge", 2), S("sidewalk", 1.5),
        ];
        var design = Design(1.2);
        design.Roads[0].Profile = Profile(1, 1.2);
        design.Roads[0].Points = [new(435, 500), new(500, 500)];
        design.Roads[0].Stretches = [new DesignStretch { From = 0, To = 65, LanesForward = 1, LanesBackward = 1, TurnForward = Turns("left", "", "right") }];
        design.Roads.Add(new DesignRoad
        {
            Id = "W0", Points = [new(50, 500), new(435, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
            Highway = "primary", Profile = Profile(2, 2.3),
            Stretches = [new DesignStretch { From = 0, To = 385, LanesForward = 2, LanesBackward = 1 }],
        });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var west = tile.Transitions.Where(t => t.Segment.Points[0] < 499 && t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId)).ToList();
        Assert.True(west.Count > 0, "the west arm's pocket transition: " + string.Join(" || ", tile.Transitions.Select(Show)));
        foreach (var t in tile.Transitions)
            Assert.Null(BandBetweenLanes(t));
    }

    /// <summary>
    /// (#2944, London 42.937,-81.309 and 42.958,-81.220: two junctions not built) At a held seam a band (a verge) changes over the
    /// seam's taper, but never before its side's last opening has closed: a verge opening over 31-61 m beside a right pocket closing
    /// over 25-35 m lay between the lanes from 31 to 35 m.
    /// </summary>
    [Theory]
    [InlineData(35, 2, 0, 61, 30, 35, 61)]    // the pocket outside closes at 35: the verge from there
    [InlineData(20, 2, 0, 61, 30, 31, 61)]    // closed long before: over the seam's taper, as before
    [InlineData(10, 2, 40, 61, 30, 40, 61)]   // the band already held to 40 m
    [InlineData(0, 40, 0, 61, 30, 21, 61)]    // its own ease longer than the taper
    [InlineData(70, 2, 0, 61, 30, 61, 61)]    // nothing left before the seam: at it
    public void A_band_changes_at_a_seam_once_the_lanes_outside_it_closed(double outsideClosed, double ease, double end, double seam, double taper, double wantFrom, double wantTo)
    {
        var (f, t) = TransitionPlanner.SeamSpan(outsideClosed, ease, end, seam, taper);
        Assert.Equal(wantFrom, f, 3);
        Assert.Equal(wantTo, t, 3);
    }

    /// <summary>
    /// (#2944) A held end only where the street leaves the far end its least past the seam: a seam within a metre of the far mouth
    /// left the far end laid at its full length over the held one (Single squeezes only into more than a metre), and a seam past the
    /// far mouth (its mouth moved out further than the street beyond is long) ran the held pocket into the far core.
    /// </summary>
    [Theory]
    [InlineData(40, 60, 30, false, true)]    // 20 m left, the far end needs 6
    [InlineData(40, 40.5, 30, false, false)] // half a metre left: the far end would be laid whole over the held one
    [InlineData(50, 45, 30, false, false)]   // the seam past the far mouth
    [InlineData(40, 46, 30, false, true)]    // just its least
    [InlineData(40, 60, 25, true, false)]    // the far end held too: all of it
    [InlineData(40, 40.9, 0.5, false, false)] // a short far end still needs more than the metre Single squeezes into
    public void A_hold_needs_the_far_ends_least_past_its_seam(double held, double room, double farLength, bool farHeld, bool fits) =>
        Assert.Equal(fits, TransitionPlanner.HoldFits(held, room, TransitionPlanner.FarLeast(farLength, farHeld)));

    /// <summary>
    /// (#2930 seams) The arterial's west arm in two streets end to end at x 350: the outer one with <paramref name="outerIsland"/>
    /// metres of median (none: 0) and <paramref name="outerForward"/> lanes toward the lights, the inner one with a median of
    /// <paramref name="island"/> metres arriving <c>left|||right</c> on its two through lanes (the merge's turn:lanes way).
    /// </summary>
    private static RoadDesign SeamDesign(double outerIsland, int outerForward, double island, double outerWalk = 2)
    {
        var design = Design(island);
        var outer = new List<DesignStrip> { S("sidewalk", outerWalk), S("lane", 3.3, "backward"), S("lane", 3.3, "backward") };
        if (outerIsland > 0) outer.Add(S("island", outerIsland));
        for (int k = 0; k < outerForward; k++) outer.Add(S("lane", 3.3, "forward"));
        outer.Add(S("sidewalk", outerWalk));
        design.Roads[0].Points = [new(350, 500), new(500, 500)];
        design.Roads[0].Stretches![0].To = 150;
        design.Roads.Add(new DesignRoad
        {
            Id = "W0", Points = [new(50, 500), new(350, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
            Highway = "primary", Profile = outer,
            Stretches = [new DesignStretch { From = 0, To = 300, LanesForward = outerForward, LanesBackward = 2 }],
        });
        return design;
    }

    /// <summary>The pieces (transitions, explicit pieces) with an end at the seam, each with its end's station there.</summary>
    private static List<(RoadTransition T, double S)> AtSeam(RoadTile tile)
    {
        // the seam: the one point where a piece without the inner street's median and one with it meet, west of the lights
        var ends = tile.Transitions.SelectMany(t => new[] { (t, S: 0.0, P: 0), (t, S: (double)t.Stations[^1], P: t.Segment.PointCount - 1) })
            .Select(e => (e.t, e.S, X: e.t.Segment.Points[e.P * 3], Z: e.t.Segment.Points[e.P * 3 + 2])).ToList();
        var west = ends.Min(e => e.X);
        var east = ends.Max(e => e.X);
        // x 350 of the design's 50..950: a third of the arterial's span from its west end
        double seamX = west + (east - west) * (300.0 / 900.0);
        return ends.Where(e => Math.Abs(e.X - seamX) < 1.0).Select(e => (e.t, e.S)).ToList();
    }

    private static float IslandAt(RoadTransition t, double s) =>
        Enumerable.Range(0, t.Strips.Count).Where(k => t.Strips[k].Kind == StripKind.Island).Sum(k => t.WidthAt(k, s));

    /// <summary>The car lanes' edges at a piece's end, metres right of the drawing, left to right.</summary>
    private static List<float> LaneEdges(RoadTransition t, double s) => Enumerable.Range(0, t.Strips.Count)
        .Where(k => t.Strips[k].Kind == StripKind.CarLane && t.WidthAt(k, s) > 0.05f)
        .SelectMany(k => new[] { t.SpanAt(k, s).From, t.SpanAt(k, s).To }).Distinct().OrderBy(v => v).ToList();

    private static void SeamMeets(RoadTile tile, double outerIsland)
    {
        var seam = AtSeam(tile);
        Assert.True(seam.Count == 2, $"{seam.Count} pieces end at the seam: " + string.Join(" || ", tile.Transitions.Select(Show)));
        // the inner street's median comes down to the outer one's there: no blunt end across a lane
        foreach (var (t, s) in seam)
            Assert.True(Math.Abs(IslandAt(t, s) - outerIsland) < 0.05f, $"median {IslandAt(t, s):0.00} m at the seam, wanted {outerIsland:0.00}: " + Show(t));
        // every lane that continues has its lines on across the seam
        var a = LaneEdges(seam[0].T, seam[0].S);
        var b = LaneEdges(seam[1].T, seam[1].S);
        Assert.True(a.Count == b.Count && a.Zip(b).All(p => Math.Abs(p.First - p.Second) < 0.05f),
            $"lane edges [{string.Join(" ", a.Select(v => v.ToString("0.00")))}] against [{string.Join(" ", b.Select(v => v.ToString("0.00")))}]");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.2)]
    public void The_median_narrows_to_the_neighbours_at_a_seam(double outerIsland)
    {
        // (London: Oxford Street W, a raised median meeting the street beyond's centre line blunt; Wonderland Road N, 1.2 m against 4.7)
        var tile = Assert.Single(DesignBuild.Run(SeamDesign(outerIsland, 2, 4.7)).RoadTiles);
        SeamMeets(tile, outerIsland);
        // over a taper of the left pocket's tiers (the shortest: 20 m), not at once
        var inner = AtSeam(tile).Select(x => x.T).First(t => t.Strips.Any(s => s.Kind == StripKind.Island && s.Widths.Max() > 4.6f));
        for (int k = 1; k < inner.Stations.Length; k++)
        {
            double ds = inner.Stations[k] - inner.Stations[k - 1];
            float dw = Math.Abs(IslandAt(inner, inner.Stations[k]) - IslandAt(inner, inner.Stations[k - 1]));
            Assert.True(dw <= (4.7 - outerIsland) * ds / 20 + 0.02, $"the median changes {dw:0.00} m over {ds:0.0} m: " + Show(inner));
        }
    }

    [Fact]
    public void A_left_lane_the_street_beyond_carries_runs_on_into_the_pocket()
    {
        // (London: Oxford Street E, the westbound left|none|none lane of a five-lane road running into the merged way's pocket)
        var tile = Assert.Single(DesignBuild.Run(SeamDesign(0, 3, 4.7)).RoadTiles);
        SeamMeets(tile, 0);
        var (t, s) = AtSeam(tile).First(x => x.T.Strips.Any(z => z.Id == MouthPlanner.LeftPocketId));
        var pocket = t.Strips.FindIndex(z => z.Id == MouthPlanner.LeftPocketId);
        Assert.True(t.WidthAt(pocket, s) > 3.2f, $"the pocket is {t.WidthAt(pocket, s):0.00} m at the seam: " + Show(t));
    }

    [Fact]
    public void The_kerbs_and_the_lane_widths_run_on_across_a_held_seam()
    {
        // (London: Oxford Street E, the sidewalk stepping out 2 m at the seam; Wonderland Road N, four lanes widening 2.8 to 3.5 m
        // within 6 m) the street beyond with wider sidewalks: the outer edges meet them, and no width changes faster than the
        // left pocket's shortest taper allows
        var tile = Assert.Single(DesignBuild.Run(SeamDesign(0, 3, 4.7, outerWalk: 3)).RoadTiles);
        SeamMeets(tile, 0);
        var seam = AtSeam(tile);
        float Outer(RoadTransition t, double s, bool right) => right
            ? Enumerable.Range(0, t.Strips.Count).Max(k => t.SpanAt(k, s).To)
            : Enumerable.Range(0, t.Strips.Count).Min(k => t.SpanAt(k, s).From);
        foreach (bool right in new[] { false, true })
        {
            var e = seam.Select(x => Outer(x.T, x.S, right)).ToList();
            Assert.True(Math.Abs(e[0] - e[1]) < 0.05f, $"the {(right ? "right" : "left")} edge {e[0]:0.00} against {e[1]:0.00}: " + string.Join(" || ", seam.Select(x => Show(x.T))));
        }
        var (held, at) = seam.First(x => x.T.Strips.Any(z => z.Id == MouthPlanner.LeftPocketId));
        for (int i = 0; i < held.Strips.Count; i++)
            for (int k = 1; k < held.Stations.Length; k++)
            {
                double ds = held.Stations[k] - held.Stations[k - 1];
                // the seam's taper only (the mouth's eases are the junction's)
                if (Math.Abs(held.Stations[k] - at) > 30.5 && Math.Abs(held.Stations[k - 1] - at) > 30.5) continue;
                float a = held.WidthAt(i, held.Stations[k - 1]), b = held.WidthAt(i, held.Stations[k]);
                // a pocket closing at its own taper is not the seam's
                if (a < 0.05f || b < 0.05f || held.Strips[i].Kind is not (StripKind.CarLane or StripKind.Sidewalk or StripKind.Verge)) continue;
                Assert.True(Math.Abs(b - a) <= 1.0 * ds / 20 + 0.02, $"{held.Strips[i].Kind}#{held.Strips[i].Id} changes {Math.Abs(b - a):0.00} m over {ds:0.0} m: " + Show(held));
            }
    }

    private static float RightPocketWidth(RoadTransition t) =>
        t.Strips.Where(s => PocketRules.Right.Owns(s.Id)).Sum(s => s.Widths.Max());
}
