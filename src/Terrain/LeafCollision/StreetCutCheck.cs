using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--streetcutcheck [--leaves dir] [--spots name:E,N[:R];...]</c> (#3527): how often a street cuts a bank steeply, to size a low
/// retaining wall at the pavement's back. Every leaf with buildings within R (500 m) of each spot is prepared as the collision
/// source does and its drawn ground made as <c>EarthWorld.Load</c> makes it (the road blend at the visual clearance, the sites'
/// pads). A street edge point is a lattice point off the roads (pavements included) with a 4-neighbour under one; from it the
/// check walks away from that road up to <see cref="ReachM"/> and takes how far the ground rises over the road's edge (a cut) or
/// falls below it (a fill), stopping at a building or another road. Counted by height band, in towns or villages, and before a
/// door (within 3 m); the worst 10 m cells with their LV95 place. Builds no world; prints a RESULT line (always PASS: a count).
/// </summary>
public static class StreetCutCheck
{
    public static bool Requested => Array.IndexOf(OS.GetCmdlineUserArgs(), "--streetcutcheck") >= 0;

    private const string DefaultSpots = "lausanne:2538100,1152500;renens:2535359,1154645;onex:2496700,1115800:250;cully:2545664,1148818";
    private const float ReachM = 3f;
    private static readonly float[] Bands = [0.5f, 1f, 2f, 3f];

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string? Arg(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var store = LeafStore.Open(Arg("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        // [cut 0 / fill 1][town 0 / village 1][band]
        var all = new long[2, 2, Bands.Length];
        long allEdge = 0, allDoor = 0, allLeaves = 0;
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
            var count = new long[2, 2, Bands.Length];
            long edge = 0, door = 0;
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
                bool Inside(int i) => footprints != null && footprints.Inside(drawn[i * 3] + shift, drawn[i * 3 + 2] + shift);
                for (int row = 1; row < side - 1; row++)
                    for (int col = 1; col < side - 1; col++)
                    {
                        int i = row * side + col;
                        if (under[i] || float.IsNaN(drawn[i * 3 + 1]) || Inside(i)) continue;
                        // the road beside it, and the way away from it (the first under-road 4-neighbour)
                        int o = under[i - 1] ? i - 1 : under[i + 1] ? i + 1 : under[i - side] ? i - side : under[i + side] ? i + side : -1;
                        if (o < 0) continue;
                        edge++;
                        int step = i - o;
                        float roadY = drawn[o * 3 + 1], most = 0f;
                        for (int k = i; ; k += step)
                        {
                            int kr = k / side, kc = k % side;
                            if (kr <= 0 || kr >= side - 1 || kc <= 0 || kc >= side - 1 || under[k] || Inside(k)) break;
                            float dx = drawn[k * 3] - drawn[o * 3], dz = drawn[k * 3 + 2] - drawn[o * 3 + 2];
                            if (dx * dx + dz * dz > ReachM * ReachM) break;
                            float dy = drawn[k * 3 + 1] - roadY;
                            if (float.IsNaN(dy)) break;
                            if (MathF.Abs(dy) > MathF.Abs(most)) most = dy;
                        }
                        float h = MathF.Abs(most);
                        if (h < Bands[0]) continue;
                        int kind = most > 0 ? 0 : 1, band = 0;
                        while (band + 1 < Bands.Length && h >= Bands[band + 1]) band++;
                        var at = new Vector2(bare[i * 3] + shift, bare[i * 3 + 2] + shift);
                        bool town = !VillageGround.IsVillage(map.At(at.X, at.Y));
                        count[kind, town ? 0 : 1, band]++;
                        if (kind == 0) foreach (var d in doorsAt) if (d.DistanceSquaredTo(at) < 9f) { door++; break; }
                        if (h < 1f) continue;
                        var (ee, nn, _) = SwissGeodesy.FromEcef(key.Anchor.ToEcef(drawn[i * 3], drawn[i * 3 + 1], drawn[i * 3 + 2]));
                        if (!double.IsFinite(ee) || !double.IsFinite(nn)) continue;
                        var ck = (kind, (long)Math.Floor(ee / 10), (long)Math.Floor(nn / 10));
                        var c0 = cells.GetValueOrDefault(ck);
                        cells[ck] = (Math.Max(c0.Most, h), c0.Count + 1, h >= c0.Most ? ee : c0.E, h >= c0.Most ? nn : c0.N, town || c0.Town);
                    }
            }
            string Line(int kind, int where) => string.Join(", ", Enumerable.Range(0, Bands.Length)
                .Select(b => $"{Bands[b]:0.#}{(b + 1 < Bands.Length ? $"-{Bands[b + 1]:0.#}" : "+")} m {count[kind, where, b]}"));
            GD.Print($"[streetcutcheck] {p[0]}: {keys.Count} leaves, street edge points {edge}; cut, town: {Line(0, 0)}; cut, village: {Line(0, 1)}; "
                + $"fill, town: {Line(1, 0)}; fill, village: {Line(1, 1)}; cuts of 0.5 m and more within 3 m of a door {door}");
            foreach (int kind in (ReadOnlySpan<int>)[0, 1])
            {
                var mine = cells.Where(kv => kv.Key.Item1 == kind).ToList();
                GD.Print($"[streetcutcheck]   {(kind == 0 ? "cut" : "fill")} 1 m and more in {mine.Count} 10 m cells ({mine.Count(c => c.Value.Town)} in a town); the highest:");
                foreach (var (_, c) in mine.OrderByDescending(kv => kv.Value.Most).Take(8))
                    GD.Print($"[streetcutcheck]     {c.E:F1},{c.N:F1}: {c.Most:F1} m, {c.Count} point(s), {(c.Town ? "town" : "village")}");
            }
            for (int a = 0; a < 2; a++) for (int b = 0; b < 2; b++) for (int c = 0; c < Bands.Length; c++) all[a, b, c] += count[a, b, c];
            allEdge += edge; allDoor += door;
        }
        long Sum(int kind, int where, int from) { long s = 0; for (int b = from; b < Bands.Length; b++) s += all[kind, where, b]; return s; }
        GD.Print($"[streetcutcheck] RESULT PASS {allLeaves} leaves, street edge points {allEdge}; cuts of 0.5 m and more: town {Sum(0, 0, 0)} "
            + $"(1 m and more {Sum(0, 0, 1)}), village {Sum(0, 1, 0)} (1 m and more {Sum(0, 1, 1)}); fills of 0.5 m and more: town {Sum(1, 0, 0)}, "
            + $"village {Sum(1, 1, 0)}; cuts within 3 m of a door {allDoor}");
        return 0;
    }
}
