namespace UnitSport.Tools.RoadGen.TestRegion;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;

/// <summary>
/// The Ontario zone (#2482, the user: "ontario should be added as a region in the roads test world"): Ontario's junctions beside the
/// Swiss ones in the one test world, every tile of it under the <c>ontario</c> rules profile (<see cref="DesignZone.Rules"/>), so
/// both rule sets are seen and tested side by side in one build and from the world picker. Its tiles (<see cref="OntarioTiles"/>,
/// E 2910-2915 N 1327-1331) are a 6 km rewrite block of their own (blocks are 6 km of the LV95 grid: E 2910-2915, N 1326-1331),
/// two empty rows north of the rail row, so no Swiss block, halo or whole line sees them and the Swiss tiles keep their bytes.
/// <list type="bullet">
/// <item>E 2910-2913: the design example <c>examples/ontario-junctions.json</c> (#2228, #2246) laid in whole, ids prefixed
/// <see cref="OntarioPrefix"/>: all-way stops (a crossroads, a tee), a tagged two-way stop, the inferred two-way stop and the first to
/// arrive of an untagged tertiary and residential grid, lights with right on red, a NO RIGHT TURN ON RED approach and a rush-hour
/// left ban, a one-way pair's lights (left on red), a big junction's dual left, Highbury's BRT and a Type B crossover.</item>
/// <item>E 2914-2915, the cases the example has not: a tee's one-direction advance, a median-separated arterial (#2443's merged
/// dual carriageway: one road, a raised island), a kerb-side red bus lane, and two left lanes (the only guide lines Ontario
/// paints through a junction).</item>
/// </list>
/// Everything else Ontario's (far-side heads, the countdown under the walk head, STOP HERE ON RED, yellow centre lines, ladders,
/// ONE WAY, cobra lights, the furniture) comes from the profile on these tiles: docs/notes/tools/signal-test-region.md.
/// </summary>
public static partial class SignalTestRegion
{
    /// <summary>
    /// The zone's km tiles (inclusive): its own 6 km block (N 1326 stays empty, the gap to the rail row), every tile under the
    /// <c>ontario</c> profile. The street junctions take N 1327-1329; N 1330-1331 (and E 2914-2915 N 1329) are the Ontario
    /// motorway case's (the highway session's, its own partial file), under this one rule.
    /// </summary>
    public const int OntarioMinTileE = 2910, OntarioMaxTileE = 2915, OntarioMinTileN = 1327, OntarioMaxTileN = 1331;

    /// <summary>Where the example design's origin lands (its tile 0, 0 is the zone's south-west tile).</summary>
    public const double OntarioE = OntarioMinTileE * 1000.0, OntarioN = OntarioMinTileN * 1000.0;

    /// <summary>The prefix of the zone's ids (roads, junctions, stops, restrictions), clear of the Swiss ones.</summary>
    public const string OntarioPrefix = "ON-";

    /// <summary>The example laid into the zone, as RoadGen embeds it (the game builds the region from RoadGen alone).</summary>
    private const string OntarioExampleResource = "ontario-junctions.json";

    /// <summary>The zone's centres of its own cases, E 2914-2915.</summary>
    public const double OntarioAdvanceE = 2914500, OntarioMedianE = 2914500, OntarioBusLaneE = 2915500, OntarioDualLeftE = 2915500;
    public const double OntarioRowN = 1327500, OntarioRow2N = 1328500;

    /// <summary>
    /// The two-way left-turn lane case's junction (#2516): in the example's south-east tile (E 2913 N 1327), south of its only road
    /// there (ON-ON0, from N 1327900 north).
    /// </summary>
    public const double OntarioTurnLaneE = 2913500, OntarioTurnLaneN = 1327400;

    /// <summary>Whether a km tile is in the Ontario zone.</summary>
    public static bool IsOntarioTile(int e, int n) => e is >= OntarioMinTileE and <= OntarioMaxTileE && n is >= OntarioMinTileN and <= OntarioMaxTileN;

    /// <summary>The zone's tiles.</summary>
    public static IEnumerable<(int E, int N)> OntarioTiles()
    {
        for (int e = OntarioMinTileE; e <= OntarioMaxTileE; e++)
            for (int n = OntarioMinTileN; n <= OntarioMaxTileN; n++)
                yield return (e, n);
    }

    /// <summary>The rules profile a km tile of the region is built under: Ontario's in the zone, else Switzerland's.</summary>
    public static RulesProfileId RulesAt(int e, int n) => IsOntarioTile(e, n) ? RulesProfileId.Ontario : RulesProfileId.Switzerland;

    /// <summary>The example design (#2228), read from RoadGen's embedded copy.</summary>
    private static RoadDesign OntarioExample()
    {
        using var stream = typeof(SignalTestRegion).Assembly.GetManifestResourceStream(OntarioExampleResource)
            ?? throw new InvalidOperationException($"{OntarioExampleResource} is not embedded in RoadGen");
        using var reader = new StreamReader(stream);
        return DesignJson.Read(reader.ReadToEnd());
    }

    /// <summary>
    /// The zone's lines, lit junctions, crossings, stops and restrictions, in the region's notation (LV95 points through <see cref="Local"/>).
    /// </summary>
    private static void Ontario(List<DesignRoad> lines, List<Junction> junctions, List<DesignCrossing> crossings,
        List<DesignStop> stops, List<DesignRestriction> restrictions)
    {
        // ---- the example, whole: its points moved from its origin onto the zone's, every id prefixed
        var ex = OntarioExample();
        double de = OntarioE - ex.Area.Origin.E, dn = OntarioN - ex.Area.Origin.N;
        (double E, double N) Moved(DesignPoint p) => (p.E + ex.Area.Origin.E + de, p.N + ex.Area.Origin.N + dn);
        foreach (var r in ex.Roads)
        {
            r.Id = OntarioPrefix + r.Id;
            r.Points = r.Points.Select(p => Local(Moved(p))).ToList();
            // town streets: sidewalks on both sides (the example has none), so the profile's street look has its kerbs
            r.Sidewalk ??= "yes";
            lines.Add(r);
        }
        double oe = ex.Area.Origin.E, on = ex.Area.Origin.N;
        foreach (var s in ex.Signals)
            junctions.Add(new Junction(OntarioPrefix + s.Id, s.At.E + oe + de, s.At.N + on + dn, s.Note ?? "",
                (IReadOnlyDictionary<string, string?>?)s.Expect ?? new Dictionary<string, string?>(),
                s.Nodes?.Select(p => (p.E + oe + de, p.N + on + dn)).ToArray()));
        foreach (var c in ex.Crossings)
        {
            c.Id = OntarioPrefix + c.Id;
            c.Road = OntarioPrefix + c.Road;
            crossings.Add(c);
        }
        foreach (var s in ex.Stops ?? [])
        {
            s.Id = OntarioPrefix + s.Id;
            s.At = Local(Moved(s.At));
            s.Roads = s.Roads?.Select(id => OntarioPrefix + id).ToList();
            stops.Add(s);
        }
        foreach (var r in ex.Restrictions ?? [])
        {
            r.Id = OntarioPrefix + r.Id;
            r.At = Local(Moved(r.At));
            r.From = OntarioPrefix + r.From;
            r.To = OntarioPrefix + r.To;
            restrictions.Add(r);
        }

        static Dictionary<string, string?> Arms(string? w, string? e, string? s, string? n) => new() { ["W"] = w, ["E"] = e, ["S"] = s, ["N"] = n };
        const double arm = 400;

        // ---- a tee's one-direction advance (#2246 Advance): a 3+3 arterial, a left lane only westbound (into the stem), the stem
        // from the south; every approach has two through lanes but one side turns left, so its left leads alone
        {
            const double e = OntarioAdvanceE, n = OntarioRowN;
            lines.Add(Line("ON-ADW", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e - arm, n), (e, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "5", LanesFwd: "2", LanesBwd: "3", TurnFwd: "through|through;right")]));
            lines.Add(Line("ON-ADE", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n), (e + arm, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "5", LanesFwd: "2", LanesBwd: "3", TurnBwd: "left|through|through")]));
            lines.Add(Line("ON-ADS", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n - arm), (e, n)], "secondary", "yes",
                Rows: [Row(0, arm, Lanes: "3", LanesFwd: "2", LanesBwd: "1", TurnFwd: "left|right")]));
            junctions.Add(new Junction("ON-J30-advance-tee", e, n, "#2246 a tee's advance: the westbound left leads alone (green ball and arrow, the eastbound red), then the ball", Arms(null, null, null, null)));
        }

        // ---- a median-separated arterial (#2443: a dual carriageway as one road with a raised median) across a 2-lane street
        {
            const double e = OntarioMedianE, n = OntarioRow2N;
            static List<DesignStrip> Median() =>
            [
                new() { Kind = "sidewalk", Width = 2 },
                new() { Kind = "lane", Width = 3.5, Travel = "backward" }, new() { Kind = "lane", Width = 3.5, Travel = "backward" },
                new() { Kind = "island", Width = 4 },
                new() { Kind = "lane", Width = 3.5, Travel = "forward" }, new() { Kind = "lane", Width = 3.5, Travel = "forward" },
                new() { Kind = "sidewalk", Width = 2 },
            ];
            var west = Line("ON-MDW", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e - arm, n), (e, n)], "primary");
            var east = Line("ON-MDE", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n), (e + arm, n)], "primary");
            west.Profile = Median();
            east.Profile = Median();
            lines.Add(west);
            lines.Add(east);
            lines.Add(Line("ON-MDS", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n - arm), (e, n)], "secondary", "yes"));
            lines.Add(Line("ON-MDN", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n), (e, n + arm)], "secondary", "yes"));
            junctions.Add(new Junction("ON-J31-median-arterial", e, n, "#2443 a 2+2 arterial with a 4 m raised median (one road, as London's dual carriageways are merged) across a 2-lane street", Arms(null, null, null, null)));
        }

        // ---- a stroad with a two-way left-turn lane (#2516, OTM Book 11 Fig. 34) across a 2-lane street: at the lights the centre lane is
        // each approach's left pocket
        {
            const double e = OntarioTurnLaneE, n = OntarioTurnLaneN, side = 300;
            static List<DesignStrip> Stroad() =>
            [
                new() { Kind = "sidewalk", Width = 2 },
                new() { Kind = "lane", Width = 3.3, Travel = "backward" }, new() { Kind = "lane", Width = 3.3, Travel = "backward" },
                new() { Kind = "turnLane", Width = 3.3 },
                new() { Kind = "lane", Width = 3.3, Travel = "forward" }, new() { Kind = "lane", Width = 3.3, Travel = "forward" },
                new() { Kind = "sidewalk", Width = 2 },
            ];
            var west = Line("ON-TWW", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e - arm, n), (e, n)], "primary");
            var east = Line("ON-TWE", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n), (e + arm, n)], "primary");
            west.Profile = Stroad();
            east.Profile = Stroad();
            lines.Add(west);
            lines.Add(east);
            lines.Add(Line("ON-TWS", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n - side), (e, n)], "secondary"));
            lines.Add(Line("ON-TWN", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n), (e, n + 250)], "secondary"));
            junctions.Add(new Junction("ON-J34-turn-lane", e, n, "#2516 a 2+2 stroad with a two-way left-turn lane (London's tagged ones) across a 2-lane street: the centre lane becomes each approach's left pocket", Arms(null, null, null, null)));
        }

        // ---- a kerb-side bus lane (#2441: red between its lines under Ontario's markings) into lights, as J23 (#1189) but Ontario's
        {
            const double e = OntarioBusLaneE, n = OntarioRowN;
            lines.Add(Line("ON-BLW", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e - arm, n), (e, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "5", LanesFwd: "3", LanesBwd: "2", TurnFwd: "left|through|through;right", BusRight: "+")]));
            lines.Add(Line("ON-BLE", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n), (e + arm, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "5", LanesFwd: "3", LanesBwd: "2", BusRight: "+")]));
            lines.Add(Line("ON-BLS", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n - arm), (e, n)], "secondary", "yes"));
            lines.Add(Line("ON-BLN", "8m Strasse", "Verbindungsstrasse", "Gemeinde", [(e, n), (e, n + arm)], "secondary", "yes"));
            junctions.Add(new Junction("ON-J32-red-bus-lane", e, n, "#2441 a kerb-side bus lane, red under Ontario's markings, on the buses' own group", Arms(null, null, null, null)));
        }

        // ---- two left lanes (#2441: Ontario paints guide lines through a junction only between two lanes of one turn) on a 4+4
        // arterial across a 3+3 one: its dual left leads on both sides
        {
            const double e = OntarioDualLeftE, n = OntarioRow2N;
            const string Two = "left|left|through|through;right", One = "left|through|through;right";
            lines.Add(Line("ON-DLW", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e - arm, n), (e, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "8", TurnFwd: Two, TurnBwd: "through|through|through")]));
            lines.Add(Line("ON-DLE", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n), (e + arm, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "8", TurnFwd: "through|through|through", TurnBwd: Two)]));
            lines.Add(Line("ON-DLS", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n - arm), (e, n)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "6", TurnFwd: One, TurnBwd: "through|through")]));
            lines.Add(Line("ON-DLN", "10m Strasse", "Durchgangsstrasse", "Kanton", [(e, n), (e, n + arm)], "primary", "yes",
                Rows: [Row(0, arm, Lanes: "6", TurnFwd: "through|through", TurnBwd: One)]));
            junctions.Add(new Junction("ON-J33-two-left-lanes", e, n, "#2441 two left lanes: guide lines through the junction between them only; a dual left on every road", Arms(null, null, null, null)));
        }
    }
}
