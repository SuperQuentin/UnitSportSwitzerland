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

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var store = LeafStore.Open(Arg("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        long allSingle = 0, allBank = 0, allPaved = 0, allAlt = 0, allTurned = 0, allAtDoor = 0, allLeaves = 0;
        double allTicks = 0, allMain = 0, allNew = 0;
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
            long underRoad = 0;
            var patchN = new long[4, 3]; var patchPts = new long[4, 3]; var patchGrass = new long[4, 3];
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
                    var mw = System.Diagnostics.Stopwatch.StartNew(); SettlementMap.For(stand.Buildings, stand.Id); GD.Print($"[bankcovercheck] timing map {mw.Elapsed.TotalMilliseconds:F1}");
                    Array.Clear(VillageGround.SpentT);
                    Func<float, float, bool>? under = prepared.Bands is { } bb ? (x, z) => LeafRoadBlend.UnderRoad(bb, x, z) : null;
                    var feetIn = stand.Doors?.Select(d => new DoorFoot(new Vector2(d.Position.X, d.Position.Z), new Vector2(d.Outward.X, d.Outward.Z))).ToArray();
                    // both once to warm up, then timed: the first call pays the cold caches
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side);
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    Array.Clear(VillageGround.SpentT);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    ticks += watch.Elapsed.TotalMilliseconds;
                    GD.Print($"[bankcovercheck] timing {watch.Elapsed.TotalMilliseconds:F1}: loop {VillageGround.SpentT[0]:F1} grassable {VillageGround.SpentT[1]:F1} footprints {VillageGround.SpentT[2]:F1} yards {VillageGround.SpentT[3]:F1} remaps {VillageGround.SpentT[5]}");
                    // main's rule against this one on the same leaf in turn (#3166): only their difference counts
                    VillageGround.BeforeT = true;
                    VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                    for (int rep = 0; rep < 3; rep++)
                    {
                        VillageGround.BeforeT = true;
                        watch.Restart();
                        VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                        ticksMain += watch.Elapsed.TotalMilliseconds / 3;
                        VillageGround.BeforeT = false;
                        watch.Restart();
                        VillageGround.OnLeaf(own, stand.Buildings, key, stand.Id, bare, side, stand.Walked, feetIn, under);
                        ticksNew += watch.Elapsed.TotalMilliseconds / 3;
                    }
                    for (int i = 0; i < cover.Length; i++)
                    {
                        // the bank rule's grass: a town's paved point (a village's yards and verges are #2388's)
                        if (!Paved(own[i]) || cover[i] != (byte)CoverClass.Open || own[i] == (byte)CoverClass.TownPaving && !Town(i)) continue;
                        turned++;
                        if (AtDoor(i, 2f)) atDoor++;
                        if (under?.Invoke(bare[i * 3], bare[i * 3 + 2]) == true) underRoad++;
                    }
                    // TEMP patch count: the paved patches (4-connected, off roads and footprints) by their bank share
                    var seen = new bool[cover.Length];
                    var stack = new Stack<int>();
                    for (int i0 = 0; i0 < cover.Length; i0++)
                    {
                        if (seen[i0] || !PatchPoint(i0)) continue;
                        int size = 0, steep = 0, grass = 0; bool door = false, wayIn = false, bay = false;
                        seen[i0] = true; stack.Push(i0);
                        while (stack.Count > 0)
                        {
                            int i = stack.Pop(), rr = i / side, c = i % side;
                            size++;
                            float sl = Slope(bare, side, c, rr);
                            if (stand.Walked.Length == bare.Length) sl = MathF.Max(sl, Slope(stand.Walked, side, c, rr));
                            if (sl > VillageGround.BankSlope) steep++;
                            if (cover[i] == (byte)CoverClass.Open) grass++;
                            if (!door && feet.Contains(new Vector2(bare[i * 3] + shift, bare[i * 3 + 2] + shift))) door = true;
                            if (own[i] is (byte)CoverClass.ParkingPublic or (byte)CoverClass.ParkingPrivate) bay = true;
                            if (!wayIn && own[i] != (byte)CoverClass.TownPaving && NearRoad(i)) wayIn = true;
                            if (c > 0) Visit(i - 1);
                            if (c < side - 1) Visit(i + 1);
                            if (rr > 0) Visit(i - side);
                            if (rr < side - 1) Visit(i + side);
                        }
                        if (steep == 0) continue;
                        float share = (float)steep / size;
                        int band = share < 0.2f ? 0 : share < 0.5f ? 1 : share <= 0.8f ? 2 : 3;
                        int kind = door ? 1 : wayIn || bay ? 2 : 0;
                        patchN[band, kind]++;
                        patchPts[band, kind] += size;
                        patchGrass[band, kind] += grass;
                    }

                    bool PatchPoint(int i)
                    {
                        if (!Paved(own[i]) || own[i] == (byte)CoverClass.TownPaving && !Town(i)) return false;
                        if (under?.Invoke(bare[i * 3], bare[i * 3 + 2]) == true) return false;
                        return footprints == null || !footprints.Inside(bare[i * 3] + shift, bare[i * 3 + 2] + shift);
                    }
                    void Visit(int o)
                    {
                        if (seen[o] || !PatchPoint(o)) return;
                        seen[o] = true;
                        stack.Push(o);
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
            string[] bandName = ["under 20 %", "20-50 %", "50-80 %", "over 80 %"], kindName = ["free", "a door", "a way in or bay"];
            for (int b = 0; b < 4; b++)
                GD.Print($"[bankcovercheck] {p[0]}: patches {bandName[b]} bank: " + string.Join(", ", Enumerable.Range(0, 3).Select(k =>
                    $"{kindName[k]} {patchN[b, k]} ({patchPts[b, k]} pts, {100.0 * patchGrass[b, k] / Math.Max(1, patchPts[b, k]):F0} % grass now)")));
            GD.Print($"[bankcovercheck] {p[0]}: turned to grass under a road, kerb or sidewalk (walked ground lifted): {underRoad}");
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
            GD.Print($"[bankcovercheck] {p[0]}: {keys.Count} leaves; bank points (off roads and footprints, over {VillageGround.BankSlope * 100:F0} % drawn) {bank}, "
                + $"paved {paved} ({100.0 * paved / Math.Max(1, bank):F1} %), beside a grass bank point {alt} in {cells.Count} 10 m cells; "
                + $"paved why: town paving gentle where OnLeaf read it {gentleThere}, not town paving {notTown} ({string.Join(", ", classes.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"))})");
            foreach (var (cell, v) in cells.OrderByDescending(kv => kv.Value.Alt).Take(10))
                GD.Print($"[bankcovercheck]   {v.E:F0},{v.N:F0}: {v.Alt} alternating point(s), steepest {v.Slope * 100:F0} % drawn, read {v.Read * 100:F0} % by OnLeaf");
        }
        GD.Print($"[bankcovercheck] RESULT {(allAtDoor == 0 ? "PASS" : "FAIL")} bank points {allBank}, paved {allPaved}, alternating {allAlt} (single points {allSingle}); "
            + $"turned to grass {allTurned}, at a door {allAtDoor}; the cover rule {allTicks / Math.Max(1, allLeaves):F1} ms a leaf; in turn: main's {allMain / Math.Max(1, allLeaves):F1}, this {allNew / Math.Max(1, allLeaves):F1}, difference {(allNew - allMain) / Math.Max(1, allLeaves):+0.0;-0.0} ms a leaf");
        return allAtDoor == 0 ? 0 : 1;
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
