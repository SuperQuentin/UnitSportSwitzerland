using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Interiors;

/// <summary>
/// The shop counts on the ground the game draws (#3216). <c>--shopfrontsurvey[,out] --reasons --leaves dir [--tiles E_N,...]</c>
/// counts the buildings standing in those LV95 tiles on their cube leaves, prepared as the collision source does; with
/// <c>--pairs</c> each LV95 building is set beside its leaf's (same EGID, nearest centre) instead: their storeys, floor, plan box and
/// doors, once with the leaf's own seeds and once with the LV95 building's, so a difference that goes with the seeds is a
/// different roll of the dice and one that stays is the ground's or the frame's. <c>--pair E_N_I</c> lists one building's doors.
/// </summary>
internal static class ShopLeafPairs
{
    /// <summary>LV95 of a place in a tile's own frame, a leaf's stand-in too.</summary>
    internal static (double E, double N) Lv95(TileId id, double x, double z)
    {
        var p = GlobalPos.OfTile(id, x, 0, z).Lv95;
        return (p.E, p.N);
    }

    /// <summary>The leaves with buildings over the tiles, as the game plans them; the buildings standing outside the tiles go to <paramref name="beside"/>.</summary>
    internal static (TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] Leaves(string dir, TileId[] ids, HashSet<string> beside)
    {
        var store = LeafStore.Open(dir);
        var keys = new SortedDictionary<string, CubeKey>(StringComparer.Ordinal);
        foreach (var id in ids)
            for (int x = 0; x <= 1000; x += 40)
                for (int z = 0; z <= 1000; z += 40)
                {
                    var (e, n) = id.Global(x, z);
                    var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                    keys[key.ToString()] = key;
                }
        var inside = ids.ToHashSet();
        var all = new List<(TileId, BuildingTile, RoadTile?, ChunkGrid?)>();
        int missing = 0, kept = 0;
        foreach (var key in keys.Values)
        {
            if (store.Get(key) is not { Heights: not null, Buildings.Buildings.Count: > 0 } content) { missing++; continue; }
            var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
            if (stand.Buildings is not { } tile) continue;
            string stem = LeafTileName.FileStem(tile.Id);
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var c = Centre(tile.Buildings[i]);
                var (e, n) = Lv95(tile.Id, c.X, c.Y);
                if (inside.Contains(TileId.FromLv95(e, n))) kept++; else beside.Add($"{stem}_{i}");
            }
            all.Add((tile.Id, tile, stand.Roads, stand.PlanGrid));
        }
        GD.Print($"[leaves] {dir}: {all.Count} leaves with buildings over {ids.Length} tiles, {missing} without; {kept} buildings in the tiles, {beside.Count} beside them");
        if (all.Count == 0) throw new InvalidOperationException($"{dir}: no leaf with buildings over {string.Join(", ", ids)}");
        return all.ToArray();
    }

    /// <summary>The middle of a building's box in its tile's frame.</summary>
    private static Vector2 Centre(Building b)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        for (int k = 0; k + 2 < b.Triangles.Length; k += 3)
        {
            (x0, x1) = (Math.Min(x0, b.Triangles[k]), Math.Max(x1, b.Triangles[k]));
            (z0, z1) = (Math.Min(z0, b.Triangles[k + 2]), Math.Max(z1, b.Triangles[k + 2]));
        }
        return new((x0 + x1) / 2, (z0 + z1) / 2);
    }

    private sealed record Side(TileId Id, Building Solid, Footprint Print, string Rule)
    {
        public List<DoorSpot> Doors => Print.Extra.Prepend(Print.Door).ToList();
        public int Units => Doors.Count(d => d.Unit);
        public int Fronts => Doors.Count(d => d.Unit && ShopDress.Has(d));
        public float Glass => Doors.Sum(d => d.Span);
        public (double E, double N) Main => Lv95(Id, Print.Door.Position.X, Print.Door.Position.Z);
        public (float Height, int Count) Storeys => InteriorGenerator.Storeys(Solid);
    }

    internal static int Run(LocalChunkSource src, TileId[] ids, string outPath)
    {
        string dir = CmdArgs.Value("--leaves") ?? throw new ArgumentException("--pairs needs --leaves <dir>");
        string? one = CmdArgs.Value("--pair");
        var leaves = Leaves(dir, ids, new());
        var byEgid = leaves.SelectMany((l, k) => l.Tile.Buildings.Select((b, i) => (Leaf: k, Index: i, b.Egid, At: Lv95(l.Id, Centre(b).X, Centre(b).Y)))).ToLookup(x => x.Egid);
        var pairs = new List<(string Key, Side Flat, int Leaf, int Index)>();
        int alone = 0;
        foreach (var id in ids)
        {
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } tile) continue;
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            TownBlocks.Apply(tile, addresses);
            HouseRows.Read(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            foreach (var (i, side) in Sides(id, tile, roads, grid))
            {
                var c = Centre(tile.Buildings[i]);
                var (e, n) = id.Global(c.X, c.Y);
                var twin = byEgid[tile.Buildings[i].Egid].Select(x => (x.Leaf, x.Index, Off: Math.Sqrt((x.At.E - e) * (x.At.E - e) + (x.At.N - n) * (x.At.N - n)))).OrderBy(x => x.Off).FirstOrDefault((-1, -1, 99));
                if (twin.Item3 > 5) { if (side.Units > 0) alone++; continue; }
                pairs.Add(($"{id.E}_{id.N}_{i}", side, twin.Item1, twin.Item2));
            }
        }
        var own = leaves.Select(l => Sides(l.Id, l.Tile, l.Roads, l.Grid)).ToArray();
        // again on fresh tiles (what is cached is cached on the tile), each building's seeds named as its LV95 twin's
        foreach (var p in pairs) Fnv.Alias($"{leaves[p.Leaf].Id.E}_{leaves[p.Leaf].Id.N}_{p.Index}", p.Key);
        var seeded = leaves.Select(l =>
        {
            var copy = l.Tile.With(l.Tile.Buildings, l.Id);
            copy.Houses = l.Tile.Houses;
            return Sides(l.Id, copy, l.Roads, l.Grid);
        }).ToArray();

        var sb = new StringBuilder();
        foreach (var (name, sides) in new[] { ("the leaf's own seeds", own), ("the LV95 building's seeds", seeded) })
        {
            int same = 0, shops = 0, units0 = 0, units1 = 0, fronts0 = 0, fronts1 = 0;
            float glass0 = 0, glass1 = 0;
            var causes = new Dictionary<string, int>();
            foreach (var p in pairs)
            {
                if (!sides[p.Leaf].TryGetValue(p.Index, out var leaf) || p.Flat.Units == 0 && leaf.Units == 0) continue;
                shops++;
                (units0, units1, fronts0, fronts1) = (units0 + p.Flat.Units, units1 + leaf.Units, fronts0 + p.Flat.Fronts, fronts1 + leaf.Fronts);
                (glass0, glass1) = (glass0 + p.Flat.Glass, glass1 + leaf.Glass);
                if (p.Flat.Units == leaf.Units && p.Flat.Fronts == leaf.Fronts && Math.Abs(p.Flat.Glass - leaf.Glass) < 0.5f) { same++; continue; }
                foreach (string why in Differs(p.Flat, leaf)) causes[why] = causes.GetValueOrDefault(why) + 1;
            }
            sb.AppendLine(FormattableString.Invariant($"{name}: {shops} buildings with shop units on either side, {same} with the same units, fronts and glass; LV95 -> leaf: units {units0} -> {units1}, fronts {fronts0} -> {fronts1}, glass {glass0:F0} -> {glass1:F0} m"));
            sb.AppendLine($"    what else differs in the {shops - same}: {string.Join("; ", causes.OrderByDescending(c => c.Value).Select(c => $"{c.Key} {c.Value}"))}");
        }
        sb.AppendLine($"{pairs.Count} buildings paired; {alone} with shop units on LV95 have no twin on the leaves");
        foreach (var p in pairs)
        {
            if (one != null ? p.Key != one : !own[p.Leaf].TryGetValue(p.Index, out var l) || Math.Abs(l.Glass - p.Flat.Glass) < 0.5f) continue;
            Tell(sb, $"{p.Key} on LV95", p.Flat, one != null);
            if (own[p.Leaf].TryGetValue(p.Index, out var a)) Tell(sb, $"  leaf {LeafTileName.FileStem(leaves[p.Leaf].Id)}_{p.Index}, own seeds", a, one != null);
            if (seeded[p.Leaf].TryGetValue(p.Index, out var b)) Tell(sb, $"  leaf {LeafTileName.FileStem(leaves[p.Leaf].Id)}_{p.Index}, LV95 seeds", b, one != null);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(string.Join("\n", sb.ToString().Split('\n').Take(one != null ? 200 : 6)));
        GD.Print("RESULT shopleafpairs PASS");
        return 0;
    }

    /// <summary>Every building of a tile as the doors are placed, with the rule that gave its ground floor shops or not.</summary>
    private static Dictionary<int, Side> Sides(TileId id, BuildingTile tile, RoadTile? roads, ChunkGrid? grid)
    {
        StreetShops.Why = new();
        var prints = BuildingFootprint.Compute(tile, Enumerable.Range(0, tile.Buildings.Count).ToArray(), roads, grid);
        var why = StreetShops.Why;
        StreetShops.Why = null;
        string stem = LeafTileName.FileStem(id);
        return prints.Where(fp => fp != null).ToDictionary(fp => fp!.Key.Index, fp => new Side(id, tile.Buildings[fp!.Key.Index], fp, why.GetValueOrDefault($"{stem}_{fp.Key.Index}", "no rule ran")));
    }

    /// <summary>What two plans of one building differ in, before the doors.</summary>
    private static IEnumerable<string> Differs(Side a, Side b)
    {
        bool any = false;
        if (a.Solid.Kind != b.Solid.Kind) { any = true; yield return "the kind"; }
        if (a.Storeys.Count != b.Storeys.Count) { any = true; yield return "the storeys"; }
        if (a.Print.GroundShops != b.Print.GroundShops) { any = true; yield return "shops on the ground floor or not"; }
        if (Math.Abs(a.Print.Width - b.Print.Width) + Math.Abs(a.Print.Depth - b.Print.Depth) > 0.5f) { any = true; yield return "the plan's box"; }
        if (Math.Abs(a.Main.E - b.Main.E) + Math.Abs(a.Main.N - b.Main.N) > 1) { any = true; yield return "the main door's place"; }
        if (Math.Abs(a.Solid.FloorY - a.Solid.MinY - (b.Solid.FloorY - b.Solid.MinY)) > 0.05f) { any = true; yield return "the ground floor's level"; }
        if (!any) yield return "none of these";
    }

    private static void Tell(StringBuilder sb, string name, Side s, bool doors)
    {
        sb.AppendLine(FormattableString.Invariant($"{name}: EGID {s.Solid.Egid} {s.Solid.Kind}, {s.Storeys.Count} storeys of {s.Storeys.Height:F2} m, floor {s.Solid.FloorY - s.Solid.MinY:F2} m over its base, plan {s.Print.Width:F1} x {s.Print.Depth:F1}, main door at {s.Main.E:F1},{s.Main.N:F1}, {s.Doors.Count} doors, {s.Units} units, {s.Fronts} fronts, glass {s.Glass:F1} m: {s.Rule}"));
        if (!doors) return;
        foreach (var d in s.Doors)
        {
            var (e, n) = Lv95(s.Id, d.Position.X, d.Position.Z);
            sb.AppendLine(FormattableString.Invariant($"      door {d.Slot} at {e:F1},{n:F1} facing {d.Outward.X:F2},{d.Outward.Z:F2}{(d.Unit ? " unit" : "")} front {d.Span:F1} m {d.Front}, sill {d.Position.Y - s.Solid.FloorY:F2}, {d.Steps} steps"));
        }
    }
}
