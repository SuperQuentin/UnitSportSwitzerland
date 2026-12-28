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
        long allBank = 0, allPaved = 0, allAlt = 0;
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
            long bank = 0, paved = 0, alt = 0, gentleThere = 0, notTown = 0;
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
                        bool beside = false;
                        foreach (int o in (ReadOnlySpan<int>)[i - 1, i + 1, i - side, i + side])
                            if (isBank[o] && !Paved(cover[o])) beside = true;
                        if (!beside) continue;
                        alt++;
                        var (e, n, _) = SwissGeodesy.FromEcef(anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                        var cell = ((long)Math.Floor(e / 10), (long)Math.Floor(n / 10));
                        var had = cells.GetValueOrDefault(cell);
                        cells[cell] = (had.Alt + 1, e, n, Math.Max(had.Slope, Slope(drawn, side, c, rr)), read);
                    }
            }
            allBank += bank; allPaved += paved; allAlt += alt;
            GD.Print($"[bankcovercheck] {p[0]}: {keys.Count} leaves; bank points (off roads and footprints, over {VillageGround.BankSlope * 100:F0} % drawn) {bank}, "
                + $"paved {paved} ({100.0 * paved / Math.Max(1, bank):F1} %), beside a grass bank point {alt} in {cells.Count} 10 m cells; "
                + $"paved why: town paving gentle where OnLeaf read it {gentleThere}, not town paving {notTown} ({string.Join(", ", classes.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"))})");
            foreach (var (cell, v) in cells.OrderByDescending(kv => kv.Value.Alt).Take(10))
                GD.Print($"[bankcovercheck]   {v.E:F0},{v.N:F0}: {v.Alt} alternating point(s), steepest {v.Slope * 100:F0} % drawn, read {v.Read * 100:F0} % by OnLeaf");
        }
        GD.Print($"[bankcovercheck] RESULT PASS bank points {allBank}, paved {allPaved}, alternating {allAlt}");
        return 0;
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
