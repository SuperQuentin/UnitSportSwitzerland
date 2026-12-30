using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--bankcovercheck [--leaves dir] [--spots name:E,N[:R];...]</c>: how much of the town's banks is drawn as paving. Every leaf
/// with buildings within R (500 m) of each spot is prepared as the collision source does (with its neighbours, the paving
/// graded); its drawn ground is made as <c>EarthWorld.Load</c> makes it (the road blend at the visual clearance, the sites' pads)
/// and its cover is the stand's (<see cref="VillageGround.OnLeaf"/> done). A bank point is a lattice point off the roads (the
/// blend left it where it was) and outside the footprints, steeper than <see cref="VillageGround.BankSlope"/> on the drawn ground.
/// Counted: the bank points, those with a paved cover, and those of them beside a grass bank point (the alternating triangles),
/// each paved one by why it stayed paved: its slope where <see cref="VillageGround.OnLeaf"/> read it (the graded bare ground,
/// before the road blend) was gentle, or its class is no town paving. The worst 10 m cells with their LV95 place. Builds no world;
/// prints a RESULT line (always PASS: a count) and exits 0.
/// </summary>
public static class BankCoverCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--bankcovercheck") >= 0;

    private const string DefaultSpots = "renens:2535359,1154645;servette:2499506,1118630;cully:2545664,1148818;lausanne:2538100,1152500;nyon:2507600,1137900;morges:2527900,1151200";

    private static bool Paved(byte c) => c is (byte)CoverClass.TownPaving or (byte)CoverClass.PavedArea or (byte)CoverClass.ParkingPublic
        or (byte)CoverClass.ParkingPrivate or (byte)CoverClass.RestArea;

    private static readonly Vector2[] Dump = (Array.IndexOf(OS.GetCmdlineUserArgs(), "--coverdump") is int di && di >= 0 && di + 1 < OS.GetCmdlineUserArgs().Length
        ? OS.GetCmdlineUserArgs()[di + 1] : "").Split(';', StringSplitOptions.RemoveEmptyEntries)
        .Select(t => t.Split(',')).Select(t => new Vector2(float.Parse(t[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(t[1], System.Globalization.CultureInfo.InvariantCulture))).ToArray();

    // two letters of a cover class: paving upper case, lawns lower, the rest their name's first two
    private static string Two(byte c) => CoverEdges.IsPaving(c) ? "PP" : CoverEdges.IsLawn(c) ? (c == (byte)CoverClass.Open ? "gg" : c == (byte)CoverClass.Park ? "kk" : "aa") : ((CoverClass)c).ToString()[..2];

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var store = LeafStore.Open(Arg("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        long allSingle = 0, allBank = 0, allPaved = 0, allAlt = 0, allTurned = 0, allAtDoor = 0, allLeaves = 0;
        double allTicks = 0, allMain = 0, allNew = 0;
        // the cost cuts change nothing (#3454): points whose cover differs with every door of the tile; and the seams: points
        // on a shared leaf edge whose cover, or whose colour (CoverEdges.ColourAt, the styles without jitter), the two leaves disagree on
        long allCutDiff = 0, allSeam = 0, allSeamCover = 0, allSeamColour = 0, allSeamRaw = 0, allSeamColourMain = 0, allNoPlace = 0;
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
            long bank = 0, paved = 0, alt = 0, gentleThere = 0, notTown = 0, turned = 0, atDoor = 0;
            long keptDoor = 0, keptAccess = 0, keptGentle = 0, keptKerb = 0, keptVillage = 0, keptOther = 0;
            double ticks0 = 0, ticksMain = 0, ticksNew = 0;
            // the alternating points by the same reasons: village, door, way in, gentle (beside a road's edge or not), other
            var altBy = new long[6];
            var singleBy = new long[6];
            // where the paving kept as gentle on the walked ground lies together (20 m squares), for a look at it
            var gentleCells = new Dictionary<(long, long), (int Count, double E, double N)>();
            double ticks = 0;
            var classes = new Dictionary<string, int>();
            var cells = new Dictionary<(long, long), (int Alt, double E, double N, float Slope, float Read)>();
            var leafCovers = new Dictionary<CubeKey, (byte[] Cover, int Side, byte[] Raw)>();
            // where paving meets a lawn in a line (#3454), by 25 m squares, for pictures: 0 a park, 1 a garden, 2 grass in a town, 3 grass in a village
            var edgeCells = new Dictionary<(int, long, long), (int Count, double E, double N)>();
            foreach (var key in keys.Values)
            {
                var content = store.Get(key)!;
                var prepared = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k));
                var stand = prepared.Stand;
                if (stand.Cover is not { } cover) continue;
                int side = prepared.Side;
                if (cover.Length != side * side) continue;
                var bare = prepared.Bare;
                var drawn = (float[])bare.Clone();
                if (prepared.Bands is { } bands) LeafRoadBlend.Apply(drawn, bands, TerrainMeshBuilder.VisualBlendClearance, content.Floored);
                SitePads.Apply(drawn, stand.Pads);
                var footprints = stand.Buildings is { } bt ? new FootprintGrid(bt) : null;
                const float shift = (float)LeafStandIn.Offset;
                // what the bank rule costs a leaf, and the paving it turned to grass (none of it at a door, #3166)
                var doorsAt = stand.Doors?.Select(d => new Vector2(d.Position.X, d.Position.Z)).ToArray() ?? [];
                var feet = new DoorFeet(stand.Doors?.Select(d => new DoorFoot(new Vector2(d.Position.X, d.Position.Z), new Vector2(d.Outward.X, d.Outward.Z))).ToArray() ?? []);
                var map = SettlementMap.For(stand.Buildings, stand.Id);
                bool Town(int i) => !VillageGround.IsVillage(map.At(bare[i * 3] + shift, bare[i * 3 + 2] + shift));
                bool AtDoor(int i, float m)
                {
                    var at = new Vector2(bare[i * 3] + shift, bare[i * 3 + 2] + shift);
                    foreach (var d in doorsAt) if (d.DistanceSquaredTo(at) < m * m) return true;
                    return false;
                }
                bool NearRoad(int i)
                {
                    int r0 = i / side, c0 = i % side;
                    for (int dr = -4; dr <= 4; dr++)
                        for (int dc = -4; dc <= 4; dc++)
                        {
                            int rr2 = r0 + dr, cc2 = c0 + dc;
                            if (rr2 < 0 || rr2 >= side || cc2 < 0 || cc2 >= side) continue;
                            int k = (rr2 * side + cc2) * 3 + 1;
                            if (stand.Walked.Length == bare.Length && MathF.Abs(stand.Walked[k] - bare[k]) > 0.01f
                                && new Vector2(bare[k - 1] - bare[i * 3], bare[k + 1] - bare[i * 3 + 2]).Length() <= VillageGround.AccessM) return true;
                        }
                    return false;
                }
                if (content.Cover is { } own && own.Length == cover.Length)
                {
                    Func<float, float, bool>? under = prepared.Bands is { } bb ? (x, z) => LeafRoadBlend.UnderRoad(bb, x, z) : null;
                    var feetIn = stand.Doors?.Select(d => new DoorFoot(new Vector2(d.Position.X, d.Position.Z), new Vector2(d.Outward.X, d.Outward.Z))).ToArray();
                    // both once to warm up, then timed: the first call pays the cold caches
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side);
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    // main's rule against this one on the same leaf in turn (#3166): only their difference counts
                    VillageGround.MainRule = true;
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    for (int rep = 0; rep < 3; rep++)
                    {
                        VillageGround.MainRule = true;
                        watch.Restart();
                        VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                        ticksMain += watch.Elapsed.TotalMilliseconds / 3;
                        VillageGround.MainRule = false;
                        watch.Restart();
                        VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                        ticksNew += watch.Elapsed.TotalMilliseconds / 3;
                        ticks += watch.Elapsed.TotalMilliseconds / 3;
                    }
                    VillageGround.AllDoors = true;
                    var every = VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    VillageGround.AllDoors = false;
                    var cut = VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    if (every != null && cut != null) for (int i = 0; i < every.Length; i++) { if (every[i] != cut[i]) allCutDiff++; }
                    else if ((every == null) != (cut == null)) allCutDiff += cover.Length;
                    leafCovers[key] = (cover, side, own);
                    // --coverdump E,N;E,N: the cover round a point, the tile's own then the drawn one (two letters a point), to read an edge in a picture
                    foreach (var at in Dump)
                    {
                        int best = -1; double bd = 1.5;
                        for (int i = 0; i < cover.Length; i++)
                        {
                            var (pe, pn, _) = SwissGeodesy.FromEcef(key.Anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                            double d = Math.Abs(pe - at.X) + Math.Abs(pn - at.Y);
                            if (d < bd) { bd = d; best = i; }
                        }
                        if (best < 0) continue;
                        int r0 = best / side, c0 = best % side;
                        GD.Print($"[bankcovercheck] cover round {at.X:F0},{at.Y:F0}, leaf row {r0} col {c0} (rows down the page, cols across; own | drawn):");
                        var seen = new SortedSet<byte>();
                        for (int dr = r0 - 10; dr <= r0 + 10; dr++)
                        {
                            var a = new System.Text.StringBuilder(); var b = new System.Text.StringBuilder();
                            for (int dc = c0 - 10; dc <= c0 + 10; dc++)
                            {
                                bool inside = dr >= 0 && dr < side && dc >= 0 && dc < side;
                                a.Append(inside ? Two(own[dr * side + dc]) : "  ");
                                b.Append(inside ? Two(cover[dr * side + dc]) : "  ");
                                if (inside) { seen.Add(own[dr * side + dc]); seen.Add(cover[dr * side + dc]); }
                            }
                            GD.Print($"[bankcovercheck]   {a} | {b}");
                        }
                        GD.Print($"[bankcovercheck]   key: {string.Join(", ", seen.Select(c => $"{Two(c)} {(CoverClass)c}"))}");
                    }
                    for (int i = side + 1; i < cover.Length - side - 1; i++)
                    {
                        if (!CoverEdges.IsPaving(cover[i])) continue;
                        int kind = -1;
                        foreach (int o in (ReadOnlySpan<int>)[i - 1, i + 1, i - side, i + side])
                        {
                            if (!CoverEdges.Hard(cover[i], cover[o])) continue;
                            int k = cover[o] == (byte)CoverClass.Park ? 0 : cover[o] == (byte)CoverClass.Allotment ? 1 : cover[o] == (byte)CoverClass.Open ? (Town(i) ? 2 : 3) : -1;
                            if (k >= 0 && (kind < 0 || k < kind)) kind = k;
                        }
                        if (kind < 0) continue;
                        var (ee, en2, _) = SwissGeodesy.FromEcef(key.Anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                        // a point beside a hole in the ground data has no place (its colour still has one: EarthWorld reads its altitude as 0)
                        if (!double.IsFinite(ee) || !double.IsFinite(en2)) { allNoPlace++; continue; }
                        var ek = (kind, (long)Math.Floor(ee / 25), (long)Math.Floor(en2 / 25));
                        var e0 = edgeCells.GetValueOrDefault(ek);
                        edgeCells[ek] = (e0.Count + 1, ee, en2);
                    }
                    for (int i = 0; i < cover.Length; i++)
                    {
                        // the bank rule's grass: a town's paved point (a village's yards and verges are #2388's)
                        if (!Paved(own[i]) || cover[i] != (byte)CoverClass.Open || own[i] == (byte)CoverClass.TownPaving && !Town(i)) continue;
                        turned++;
                        if (AtDoor(i, 2f)) atDoor++;
                    }
                }
                var anchor = key.Anchor;
                var isBank = new bool[side * side];
                for (int rr = 1; rr < side - 1; rr++)
                    for (int c = 1; c < side - 1; c++)
                    {
                        int i = rr * side + c;
                        if (float.IsNaN(drawn[i * 3 + 1]) || MathF.Abs(drawn[i * 3 + 1] - bare[i * 3 + 1]) > 0.01f) continue;
                        if (footprints != null && footprints.Inside(drawn[i * 3] + shift, drawn[i * 3 + 2] + shift)) continue;
                        if (Slope(drawn, side, c, rr) > VillageGround.BankSlope) isBank[i] = true;
                    }
                for (int rr = 1; rr < side - 1; rr++)
                    for (int c = 1; c < side - 1; c++)
                    {
                        int i = rr * side + c;
                        if (!isBank[i]) continue;
                        bank++;
                        if (!Paved(cover[i])) continue;
                        paved++;
                        string name = ((CoverClass)cover[i]).ToString();
                        classes[name] = classes.GetValueOrDefault(name) + 1;
                        float read = Slope(bare, side, c, rr);
                        if (cover[i] != (byte)CoverClass.TownPaving) notTown++;
                        else if (read <= VillageGround.BankSlope) gentleThere++;
                        // why the rule kept it paved
                        float walkedSlope = stand.Walked.Length == bare.Length ? Math.Max(read, Slope(stand.Walked, side, c, rr)) : read;
                        int why;
                        if (cover[i] == (byte)CoverClass.TownPaving && !Town(i)) { keptVillage++; why = 0; }
                        else if (feet.Contains(new Vector2(bare[i * 3] + shift, bare[i * 3 + 2] + shift))) { keptDoor++; why = 1; }
                        else if (cover[i] != (byte)CoverClass.TownPaving && NearRoad(i)) { keptAccess++; why = 2; }
                        else if (walkedSlope <= VillageGround.BankSlope)
                        {
                            keptGentle++;
                            why = 4;
                            // steep only where the drawn road stands its clearance over the walked one: a road's edge beside it
                            foreach (int o in (ReadOnlySpan<int>)[i - 1, i + 1, i - side, i + side])
                                if (MathF.Abs(drawn[o * 3 + 1] - bare[o * 3 + 1]) > 0.01f) { keptKerb++; why = 3; break; }
                        }
                        else { keptOther++; why = 5; }
                        if (why is 3 or 4)
                        {
                            var (ge, gn, _) = SwissGeodesy.FromEcef(anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                            var gc = ((long)Math.Floor(ge / 20), (long)Math.Floor(gn / 20));
                            var g0 = gentleCells.GetValueOrDefault(gc);
                            gentleCells[gc] = (g0.Count + 1, ge, gn);
                        }
                        bool beside = false;
                        foreach (int o in (ReadOnlySpan<int>)[i - 1, i + 1, i - side, i + side])
                            if (isBank[o] && !Paved(cover[o])) beside = true;
                        if (!beside) continue;
                        alt++;
                        altBy[why]++;
                        // a checkerboard's point: grass on two opposite sides (a line one point wide) or on three or four
                        bool G(int o) => isBank[o] && !Paved(cover[o]);
                        int grass = (G(i - 1) ? 1 : 0) + (G(i + 1) ? 1 : 0) + (G(i - side) ? 1 : 0) + (G(i + side) ? 1 : 0);
                        if (grass >= 3 || G(i - 1) && G(i + 1) || G(i - side) && G(i + side)) singleBy[why]++;
                        var (e, n, _) = SwissGeodesy.FromEcef(anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                        var cell = ((long)Math.Floor(e / 10), (long)Math.Floor(n / 10));
                        var had = cells.GetValueOrDefault(cell);
                        cells[cell] = (had.Alt + 1, e, n, Math.Max(had.Slope, Slope(drawn, side, c, rr)), read);
                    }
            }
            allBank += bank; allPaved += paved; allAlt += alt; allTurned += turned; allAtDoor += atDoor; allTicks += ticks; allLeaves += keys.Count;
            GD.Print($"[bankcovercheck] {p[0]}: alternating by why: a village's {altBy[0]}, before a door {altBy[1]}, a car park's way in {altBy[2]}, "
                + $"gentle on the walked ground beside a road's edge {altBy[3]}, gentle elsewhere {altBy[4]}, other {altBy[5]}");
            GD.Print($"[bankcovercheck] {p[0]}: single points (grass both sides or round): {singleBy.Sum()}; a village's {singleBy[0]}, before a door {singleBy[1]}, "
                + $"a car park's way in {singleBy[2]}, gentle beside a road's edge {singleBy[3]}, gentle elsewhere {singleBy[4]}, other {singleBy[5]}");
            allSingle += singleBy.Sum();
            foreach (var (_, g) in gentleCells.OrderByDescending(kv => kv.Value.Count).Take(5))
                GD.Print($"[bankcovercheck]   gentle on the walked ground together: {g.E:F0},{g.N:F0}: {g.Count} point(s) in 20 m");
            GD.Print($"[bankcovercheck] {p[0]}: kept paved on a bank: before a door {keptDoor}, a car park's way in {keptAccess}, "
                + $"gentle on the walked ground {keptGentle} (of it beside a road's edge {keptKerb}), a village's {keptVillage}, other {keptOther}");
            GD.Print($"[bankcovercheck] {p[0]}: paved turned to grass {turned}, of it within 2 m of a door {atDoor}; the cover rule {ticks / Math.Max(1, keys.Count):F1} ms a leaf (in turn on the same leaves: main's rule {ticksMain / Math.Max(1, keys.Count):F1}, this one {ticksNew / Math.Max(1, keys.Count):F1}, difference {(ticksNew - ticksMain) / Math.Max(1, keys.Count):+0.0;-0.0} ms a leaf)");
            allMain += ticksMain; allNew += ticksNew;
            string[] edgeName = ["a park", "a garden", "grass in a town", "grass in a village"];
            for (int k = 0; k < edgeName.Length; k++)
                foreach (var (_, g) in edgeCells.Where(kv => kv.Key.Item1 == k).OrderByDescending(kv => kv.Value.Count).Take(3))
                    GD.Print($"[bankcovercheck]   paving meets {edgeName[k]} at {g.E:F1},{g.N:F1}: {g.Count} point(s) in 25 m");
            foreach (var (key, a) in leafCovers)
                foreach (var (dx, dy) in (ReadOnlySpan<(int, int)>)[(1, 0), (0, 1)])
                {
                    if (!leafCovers.TryGetValue(key with { X = key.X + dx, Y = key.Y + dy }, out var b) || b.Side != a.Side) continue;
                    int sd = a.Side;
                    for (int t = 0; t < sd; t++)
                    {
                        // the east (or north) leaf's first column (row) is the west (south) one's last
                        int ca = dx == 1 ? sd - 1 : t, ra = dx == 1 ? t : sd - 1, cb = dx == 1 ? 0 : t, rb = dx == 1 ? t : 0;
                        allSeam++;
                        if (a.Raw[ra * sd + ca] != b.Raw[rb * sd + cb]) allSeamRaw++;
                        if (a.Cover[ra * sd + ca] != b.Cover[rb * sd + cb]) { allSeamCover++; continue; }
                        if (CoverEdges.ColourAt(a.Cover, sd, ca, ra, 500f, even: true, soft: false) != CoverEdges.ColourAt(b.Cover, sd, cb, rb, 500f, even: true, soft: false)) allSeamColour++;
                        // main's colour rule on the same points
                        if (CoverEdges.ColourAt(a.Cover, sd, ca, ra, 500f, even: true, soft: true) != CoverEdges.ColourAt(b.Cover, sd, cb, rb, 500f, even: true, soft: true)) allSeamColourMain++;
                    }
                }
            GD.Print($"[bankcovercheck] {p[0]}: {keys.Count} leaves; bank points (off roads and footprints, over {VillageGround.BankSlope * 100:F0} % drawn) {bank}, "
                + $"paved {paved} ({100.0 * paved / Math.Max(1, bank):F1} %), beside a grass bank point {alt} in {cells.Count} 10 m cells; "
                + $"paved why: town paving gentle where OnLeaf read it {gentleThere}, not town paving {notTown} ({string.Join(", ", classes.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"))})");
            foreach (var (cell, v) in cells.OrderByDescending(kv => kv.Value.Alt).Take(10))
                GD.Print($"[bankcovercheck]   {v.E:F0},{v.N:F0}: {v.Alt} alternating point(s), steepest {v.Slope * 100:F0} % drawn, read {v.Read * 100:F0} % by OnLeaf");
        }
        bool pass = allAtDoor == 0 && allCutDiff == 0;
        GD.Print($"[bankcovercheck] RESULT {(pass ? "PASS" : "FAIL")} bank points {allBank}, paved {allPaved}, alternating {allAlt} (single points {allSingle}); "
            + $"turned to grass {allTurned}, at a door {allAtDoor}; the cover rule {allTicks / Math.Max(1, allLeaves):F1} ms a leaf; in turn: main's {allMain / Math.Max(1, allLeaves):F1}, this {allNew / Math.Max(1, allLeaves):F1}, difference {(allNew - allMain) / Math.Max(1, allLeaves):+0.0;-0.0} ms a leaf; "
            + $"changed by the cost cuts {allCutDiff}; shared leaf-edge points {allSeam}, of them on another cover {allSeamCover} (in the tiles' own cover {allSeamRaw}), on another colour {allSeamColour} (main's colour rule {allSeamColourMain}); edge points without a place (beside a hole) {allNoPlace}");
        return pass ? 0 : 1;
    }

    /// <summary>The slope (rise over run) at a lattice point over its two neighbours each way, as <see cref="VillageGround.OnLeaf"/> reads it.</summary>
    private static float Slope(float[] v, int side, int c, int r)
    {
        Vector3 V(int cc, int rr) { int k = (rr * side + cc) * 3; return new Vector3(v[k], v[k + 1], v[k + 2]); }
        var dx = V(Math.Min(c + 1, side - 1), r) - V(Math.Max(c - 1, 0), r);
        var dz = V(c, Math.Min(r + 1, side - 1)) - V(c, Math.Max(r - 1, 0));
        float gx = dx.Y / new Vector2(dx.X, dx.Z).Length(), gz = dz.Y / new Vector2(dz.X, dz.Z).Length();
        float s = MathF.Sqrt(gx * gx + gz * gz);
        return float.IsNaN(s) ? 0f : s;
    }
}
