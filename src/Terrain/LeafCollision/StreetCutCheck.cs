using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--streetcutcheck [--leaves dir] [--spots name:E,N[:R];...]</c> (#3527): how often a street cuts a bank steeply, to size a low
/// retaining wall at the pavement's back. Every leaf with buildings within R (500 m) of each spot is prepared as the collision
/// source does and its drawn ground made as <c>EarthWorld.Load</c> makes it (the road blend at the visual clearance, the sites'
/// pads). A street edge point is a lattice point off the roads (pavements included) with a 4-neighbour under one; from it the
/// check walks away from that road up to <see cref="ReachM"/> and takes how far the ground rises over the road's edge (a cut) or
/// falls below it (a fill), stopping at a building or another road. Only a steep one counts: somewhere on that way the ground
/// climbs or drops at least as far as it goes (1:1). One held already is counted apart, by what holds it: a road's retaining wall
/// or railing (the map's LPRP, within <see cref="HeldM"/>), or a tunnel mouth's wall and railing (<see cref="MouthWorks"/>). Counted
/// by height band, in metres of edge (a point stands for its lattice step), in towns or villages, and before a door (within 3 m);
/// the worst 10 m cells with their LV95 place. Builds no world; prints a RESULT line (always PASS: a count).
/// </summary>
public static class StreetCutCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--streetcutcheck") >= 0;

    private const string DefaultSpots = "lausanne:2538100,1152500;renens:2535359,1154645;onex:2496700,1115800:250";
    private const float ReachM = 3f, HeldM = 2f;
    private static readonly float[] Bands = [0.5f, 1f, 2f, 3f];

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var store = LeafStore.Open(Arg("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        // [cut 0 / fill 1][town 0 / village 1][band]
        var all = new double[2, 2, Bands.Length];
        double allEdge = 0, allDoor = 0;
        long allLeaves = 0;
        var allHeld = new double[2, 3];
        // the streets' works (#3527): what became of each metre of edge their rule found dropping, the downhill edges left
        // unheld by what explains them, the ways a wall stands across, and the planning's time a leaf
        var allWhy = new double[Enum.GetValues<MouthWorks.StreetWhy>().Length];
        var allExplained = new double[allWhy.Length];
        double allUnexplained = 0;
        var neither = new Dictionary<(long, long), (double M, double E, double N)>();
        long allBlockedDoor = 0, allBlockedWay = 0, allBlockedPath = 0;
        var planMs = new List<double>();
        foreach (var spec in (Arg("--spots") ?? DefaultSpots).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = spec.Split(':');
            var en = p[1].Split(',').Select(s => double.Parse(s, ci)).ToArray();
            double r = p.Length > 2 ? double.Parse(p[2], ci) : 500;
            var keys = new SortedDictionary<string, CubeKey>();
            for (double e = en[0] - r; e <= en[0] + r; e += 40)
                for (double n = en[1] - r; n <= en[1] + r; n += 40)
                {
                    var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                    if (store.Get(key) is { Heights: not null, Buildings.Buildings.Count: > 0 }) keys[key.ToString()] = key;
                }
            var count = new double[2, 2, Bands.Length];
            double edge = 0, door = 0;
            // metres held already: [cut, fill][a road's wall, a road's railing, a mouth's works]
            var held = new double[2, 3];
            // 10 m cells: the most a street cut (or filled) there, and how many edge points of 1 m and more
            var cells = new Dictionary<(int, long, long), (float Most, int Count, double E, double N, bool Town)>();
            foreach (var key in keys.Values)
            {
                var content = store.Get(key)!;
                var prepared = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k));
                if (prepared.Bands is not { } bands) continue;
                var stand = prepared.Stand;
                int side = prepared.Side;
                var bare = prepared.Bare;
                if (bare.Length != side * side * 3) continue;
                var drawn = (float[])bare.Clone();
                LeafRoadBlend.Apply(drawn, bands, TerrainMeshBuilder.VisualBlendClearance, content.Floored);
                SitePads.Apply(drawn, stand.Pads);
                allLeaves++;
                var footprints = stand.Buildings is { } bt ? new FootprintGrid(bt) : null;
                const float shift = (float)LeafStandIn.Offset;
                var doorsAt = stand.Doors?.Select(d => new Vector2(d.Position.X, d.Position.Z)).ToArray() ?? [];
                var map = SettlementMap.For(stand.Buildings, stand.Id);
                var under = new bool[side * side];
                for (int i = 0; i < under.Length; i++) under[i] = LeafRoadBlend.UnderRoad(bands, bare[i * 3], bare[i * 3 + 2]);
                // what holds an edge already, as segments in the stand-in's plan: 0 a road's retaining wall, 1 a road's railing, 2 a mouth's works
                var holds = new List<(Vector2 A, Vector2 B, int Kind)>();
                if (stand.Roads is { } roads)
                    foreach (var lp in roads.LinearProps)
                    {
                        int kind = RoadWallBuilder.IsWall(lp) ? 0 : RoadRailing.IsRailing(lp) ? 1 : -1;
                        if (kind < 0) continue;
                        for (int k = 1; k < lp.PointCount; k++)
                            holds.Add((new Vector2(lp.Points[k * 4 - 4], lp.Points[k * 4 - 2]), new Vector2(lp.Points[k * 4], lp.Points[k * 4 + 2]), kind));
                    }
                if (stand.Mouths is { } mouths)
                {
                    foreach (var w in mouths.Walls) for (int k = 1; k < w.Length; k++) holds.Add((w[k - 1].Inner, w[k].Inner, 2));
                    foreach (var lp in mouths.Rails)
                        for (int k = 1; k < lp.PointCount; k++)
                            holds.Add((new Vector2(lp.Points[k * 4 - 4], lp.Points[k * 4 - 2]), new Vector2(lp.Points[k * 4], lp.Points[k * 4 + 2]), 2));
                }
                int HeldBy(Vector2 at)
                {
                    int best = -1;
                    foreach (var (a, b, kind) in holds)
                    {
                        var ab = b - a;
                        float t = ab.LengthSquared() > 1e-6f ? Math.Clamp((at - a).Dot(ab) / ab.LengthSquared(), 0f, 1f) : 0f;
                        if ((a + ab * t).DistanceSquaredTo(at) <= HeldM * HeldM && (best < 0 || kind < best)) best = kind;
                    }
                    return best;
                }
                bool Inside(int i) => footprints != null && footprints.Inside(drawn[i * 3] + shift, drawn[i * 3 + 2] + shift);
                var streetSamples = new List<MouthWorks.StreetSample>();
                if (stand.Roads is { } sr && stand.Buildings is { } sb)
                {
                    var context = LeafStand.StreetWalls(sb, stand.Id, stand.Doors, stand.Sites, stand.StreetLights, stand.StreetTrees, stand.Clutter);
                    var mouthsOnly = MouthWorks.Plan(sr, stand.Grid);
                    double best = double.MaxValue;
                    MouthWorks? streets = null;
                    for (int rep = 0; rep < 3; rep++)
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        streets = MouthWorks.PlanStreets(sr, stand.Grid, context, mouthsOnly, rep == 0 ? streetSamples : null);
                        best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
                    }
                    planMs.Add(best);
                    foreach (var smp in streetSamples) allWhy[(int)smp.Why] += 1f;   // a sample a metre
                    if (streets != null) (allBlockedDoor, allBlockedWay, allBlockedPath) = Blocked(streets, stand, sr, allBlockedDoor, allBlockedWay, allBlockedPath);
                }
                MouthWorks.StreetWhy? ExplainedBy(Vector2 at)
                {
                    MouthWorks.StreetWhy? why = null;
                    float bestD = 4f;
                    foreach (var smp in streetSamples)
                    {
                        if (smp.Why == MouthWorks.StreetWhy.Walled) continue;
                        float d = new Vector2(smp.At.X, smp.At.Z).DistanceSquaredTo(at);
                        if (d < bestD) { bestD = d; why = smp.Why; }
                    }
                    return why;
                }
                for (int row = 1; row < side - 1; row++)
                    for (int col = 1; col < side - 1; col++)
                    {
                        int i = row * side + col;
                        if (under[i] || float.IsNaN(drawn[i * 3 + 1]) || Inside(i)) continue;
                        // the road beside it, and the way away from it (the first under-road 4-neighbour)
                        int o = under[i - 1] ? i - 1 : under[i + 1] ? i + 1 : under[i - side] ? i - side : under[i + side] ? i + side : -1;
                        if (o < 0) continue;
                        float stepM = new Vector2(drawn[i * 3] - drawn[o * 3], drawn[i * 3 + 2] - drawn[o * 3 + 2]).Length();
                        if (!float.IsFinite(stepM)) continue;   // beside a hole in the ground data
                        edge += stepM;
                        int step = i - o;
                        float roadY = drawn[o * 3 + 1], most = 0f;
                        bool steep = false;
                        for (int k = i, prev = o; ; prev = k, k += step)
                        {
                            int kr = k / side, kc = k % side;
                            if (kr <= 0 || kr >= side - 1 || kc <= 0 || kc >= side - 1 || under[k] || Inside(k)) break;
                            float dx = drawn[k * 3] - drawn[o * 3], dz = drawn[k * 3 + 2] - drawn[o * 3 + 2];
                            if (dx * dx + dz * dz > ReachM * ReachM) break;
                            float dy = drawn[k * 3 + 1] - roadY;
                            if (float.IsNaN(dy)) break;
                            if (MathF.Abs(dy) > MathF.Abs(most)) most = dy;
                            float run = new Vector2(drawn[k * 3] - drawn[prev * 3], drawn[k * 3 + 2] - drawn[prev * 3 + 2]).Length();
                            if (MathF.Abs(drawn[k * 3 + 1] - drawn[prev * 3 + 1]) >= run) steep = true;
                        }
                        float h = MathF.Abs(most);
                        if (h < Bands[0] || !steep) continue;
                        int kind = most > 0 ? 0 : 1, band = 0;
                        while (band + 1 < Bands.Length && h >= Bands[band + 1]) band++;
                        var at = new Vector2(bare[i * 3] + shift, bare[i * 3 + 2] + shift);
                        if (HeldBy(at) is int by and >= 0) { held[kind, by] += stepM; continue; }
                        bool town = !VillageGround.IsVillage(map.At(at.X, at.Y));
                        count[kind, town ? 0 : 1, band] += stepM;
                        if (kind == 1)
                        {
                            if (ExplainedBy(at) is { } why) allExplained[(int)why] += stepM;
                            else
                            {
                                allUnexplained += stepM;
                                var (ue, un, _) = SwissGeodesy.FromEcef(key.Anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                                var uk = ((long)Math.Floor(ue / 10), (long)Math.Floor(un / 10));
                                var u0 = neither.GetValueOrDefault(uk);
                                neither[uk] = (u0.M + stepM, ue, un);
                            }
                        }
                        if (kind == 0) foreach (var d in doorsAt) if (d.DistanceSquaredTo(at) < 9f) { door += stepM; break; }
                        if (h < 1f) continue;
                        var (ee, nn, _) = SwissGeodesy.FromEcef(key.Anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                        if (!double.IsFinite(ee) || !double.IsFinite(nn)) continue;
                        var ck = (kind, (long)Math.Floor(ee / 10), (long)Math.Floor(nn / 10));
                        var c0 = cells.GetValueOrDefault(ck);
                        cells[ck] = (Math.Max(c0.Most, h), c0.Count + 1, h >= c0.Most ? ee : c0.E, h >= c0.Most ? nn : c0.N, town || c0.Town);
                    }
            }
            string Line(int kind, int where) => string.Join(", ", Enumerable.Range(0, Bands.Length)
                .Select(b => $"{Bands[b]:0.#}{(b + 1 < Bands.Length ? $"-{Bands[b + 1]:0.#}" : "+")} m high {count[kind, where, b]:F0} m"));
            GD.Print($"[streetcutcheck] {p[0]}: {keys.Count} leaves, street edge {edge:F0} m; steep and not held: uphill (cut), town: {Line(0, 0)}; "
                + $"uphill, village: {Line(0, 1)}; downhill (fill), town: {Line(1, 0)}; downhill, village: {Line(1, 1)}; uphill within 3 m of a door {door:F0} m; "
                + $"held already, uphill/downhill: by a road's wall {held[0, 0]:F0}/{held[1, 0]:F0} m, a road's railing {held[0, 1]:F0}/{held[1, 1]:F0} m, a mouth's works {held[0, 2]:F0}/{held[1, 2]:F0} m");
            foreach (int kind in (ReadOnlySpan<int>)[0, 1])
            {
                var mine = cells.Where(kv => kv.Key.Item1 == kind).ToList();
                GD.Print($"[streetcutcheck]   {(kind == 0 ? "cut" : "fill")} 1 m and more in {mine.Count} 10 m cells ({mine.Count(c => c.Value.Town)} in a town); the highest:");
                foreach (var (_, c) in mine.OrderByDescending(kv => kv.Value.Most).Take(8))
                    GD.Print($"[streetcutcheck]     {c.E:F1},{c.N:F1}: {c.Most:F1} m, {c.Count} point(s), {(c.Town ? "town" : "village")}");
            }
            for (int a = 0; a < 2; a++) for (int b = 0; b < 2; b++) for (int c = 0; c < Bands.Length; c++) all[a, b, c] += count[a, b, c];
            allEdge += edge; allDoor += door;
            for (int a = 0; a < 2; a++) for (int b = 0; b < 3; b++) allHeld[a, b] += held[a, b];
        }
        double Sum(int kind, int where, int from) { double s = 0; for (int b = from; b < Bands.Length; b++) s += all[kind, where, b]; return s; }
        GD.Print($"[streetcutcheck] RESULT PASS {allLeaves} leaves, street edge {allEdge:F0} m; steep (1:1) and not held, 0.5 m high and more: "
            + $"uphill town {Sum(0, 0, 0):F0} m (1 m and more {Sum(0, 0, 1):F0}), uphill village {Sum(0, 1, 0):F0} m (1 m and more {Sum(0, 1, 1):F0}); "
            + $"downhill town {Sum(1, 0, 0):F0} m (1 m and more {Sum(1, 0, 1):F0}), downhill village {Sum(1, 1, 0):F0} m (1 m and more {Sum(1, 1, 1):F0}); "
            + $"uphill within 3 m of a door {allDoor:F0} m; held already uphill/downhill: road walls {allHeld[0, 0]:F0}/{allHeld[1, 0]:F0} m, "
            + $"road railings {allHeld[0, 1]:F0}/{allHeld[1, 1]:F0} m, mouth works {allHeld[0, 2]:F0}/{allHeld[1, 2]:F0} m");
        var names = Enum.GetNames<MouthWorks.StreetWhy>();
        planMs.Sort();
        double downAll = 0;
        for (int b = 0; b < 2; b++) for (int c = 0; c < Bands.Length; c++) downAll += all[1, b, c];
        double downHeld = allHeld[1, 0] + allHeld[1, 1] + allHeld[1, 2], downExplained = allExplained.Sum();
        double total = downAll + downHeld;
        GD.Print($"[streetcutcheck] STREETS the mouths' rule along the streets (m): {string.Join(", ", names.Select((n, k) => $"{n} {allWhy[k]:F0}"))}; "
            + $"downhill steep edges {total:F0} m: held {downHeld:F0} ({100 * downHeld / Math.Max(1, total):F0} %), not held but explained "
            + $"{downExplained:F0} ({string.Join(", ", names.Select((n, k) => $"{n} {allExplained[k]:F0}").Where((_, k) => allExplained[k] > 0))}), "
            + $"neither {allUnexplained:F0} ({100 * allUnexplained / Math.Max(1, total):F0} %); blocked: doors {allBlockedDoor}, drives and stoops {allBlockedWay}, "
            + $"paths and steps {allBlockedPath}; planning {(planMs.Count > 0 ? planMs.Average() : 0):F2} ms a leaf on average, "
            + $"{(planMs.Count > 0 ? planMs[^1] : 0):F2} the worst");
        foreach (var (_, c) in neither.OrderByDescending(kv => kv.Value.M).Take(10))
            GD.Print($"[streetcutcheck]   downhill, neither held nor explained: {c.E:F1},{c.N:F1}: {c.M:F0} m in 10 m");
        return 0;
    }

    /// <summary>
    /// What the streets' walls stand across, judged apart from the rule's own test: a door within 1.5 m of a wall point, a wall
    /// point on a garage's drive or a stoop, a footpath, track or flight of steps crossing a wall.
    /// </summary>
    private static (long Door, long Way, long Path) Blocked(MouthWorks streets, LeafStand stand, RoadTile roads, long door, long way, long path)
    {
        var doorsAt = stand.Doors?.Select(d => new Vector2(d.Position.X, d.Position.Z)).ToArray() ?? [];
        var ways = BuildingMeshBuilder.LinkFaces(stand.Doors).Concat(BuildingMeshBuilder.StoopFaces(stand.Doors)).ToArray();
        static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (b - a).Cross(p - a), d2 = (c - b).Cross(p - b), d3 = (a - c).Cross(p - c);
            return !((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0));
        }
        static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float d1 = (b - a).Cross(c - a), d2 = (b - a).Cross(d - a), d3 = (d - c).Cross(a - c), d4 = (d - c).Cross(b - c);
            return d1 * d2 < 0 && d3 * d4 < 0;
        }
        var paths = roads.Segments.Where(s => s.PointCount >= 2 && (s.Class is RoadClass.Path or RoadClass.Track || (s.Flags & RoadFlags.Stairs) != 0)).ToList();
        foreach (var wall in streets.Walls)
            for (int k = 0; k < wall.Length; k++)
            {
                var p = wall[k].Inner;
                if (doorsAt.Any(d => d.DistanceSquaredTo(p) < 2.25f)) door++;
                for (int t = 0; t + 2 < ways.Length; t += 3)
                    if (InTri(p, new(ways[t].X, ways[t].Z), new(ways[t + 1].X, ways[t + 1].Z), new(ways[t + 2].X, ways[t + 2].Z))) { way++; break; }
                if (k == 0) continue;
                var q = wall[k - 1].Inner;
                foreach (var s in paths)
                    for (int i = 0; i + 1 < s.PointCount; i++)
                        if (Cross(q, p, new(s.Points[i * 3], s.Points[i * 3 + 2]), new(s.Points[i * 3 + 3], s.Points[i * 3 + 5]))) path++;
            }
        return (door, way, path);
    }
}
