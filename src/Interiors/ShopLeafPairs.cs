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
/// doors, with the leaf's own seeds, with the LV95 building's, and with those and the flat map's settlement classes, so a
/// difference that goes is the seeds' or the classes', and one that stays is the ground's, the frame's or the map data's. <c>--pair E_N_I</c> lists one building's doors.
/// </summary>
internal static class ShopLeafPairs
{
    /// <summary>LV95 of a place in a tile's own frame, a leaf's stand-in too.</summary>
    internal static (double E, double N) Lv95(TileId id, double x, double z)
    {
        var (e, n, _) = At(id, x, z).Lv95;
        return (e, n);
    }

    /// <summary>A place in a tile's own frame, at the frame's own level.</summary>
    private static GlobalPos At(TileId id, double x, double z) => GlobalPos.OfTile(id, x, 0, z);

    /// <summary>The leaves with buildings over the tiles, as the game plans them; the buildings standing outside the tiles go to <paramref name="beside"/>.</summary>
    internal static (TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] Leaves(string dir, TileId[] ids, HashSet<string> beside)
    {
        var store = LeafStore.Open(dir);
        var keys = KeysOver(ids);
        var inside = ids.ToHashSet();
        var all = new List<(TileId, BuildingTile, RoadTile?, ChunkGrid?)>();
        int missing = 0, kept = 0, classed = 0;
        foreach (var key in keys)
        {
            if (store.Get(key) is not { Heights: not null, Buildings.Buildings.Count: > 0 } content) { missing++; continue; }
            var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
            if (stand.Buildings is not { } tile) continue;
            if (tile.Settlement != null) classed++;
            string stem = $"{tile.Id}";
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var c = Centre(tile.Buildings[i]);
                var (e, n) = Lv95(tile.Id, c.X, c.Y);
                if (inside.Contains(TileId.FromLv95(e, n))) kept++; else beside.Add($"{stem}_{i}");
            }
            all.Add((tile.Id, tile, stand.Roads, stand.PlanGrid));
        }
        GD.Print($"[leaves] {dir}: {all.Count} leaves with buildings over {ids.Length} tiles, {missing} without; {classed} carry the settlement classes the build gave them, the others read their own buildings; {kept} buildings in the tiles, {beside.Count} beside them");
        if (all.Count == 0) throw new InvalidOperationException($"{dir}: no leaf with buildings over {string.Join(", ", ids)}");
        return all.ToArray();
    }

    /// <summary>The leaves lying on LV95 tiles, by name.</summary>
    private static IEnumerable<CubeKey> KeysOver(TileId[] ids)
    {
        var keys = new SortedDictionary<string, CubeKey>(StringComparer.Ordinal);
        foreach (var id in ids)
            for (int x = 0; x <= 1000; x += 40)
                for (int z = 0; z <= 1000; z += 40)
                {
                    var (e, n) = id.Global(x, z);
                    var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                    keys[key.ToString()] = key;
                }
        return keys.Values;
    }

    /// <summary>
    /// <c>--awnings --leaves dir [--tiles E_N,...]</c> (#3372): the venues' and shops' awnings with a lamp post, a sign or signal post, a
    /// trunk or a poster column inside their outline, as planned with nothing in the way and as drawn, round the posts
    /// (<see cref="AwningRoom"/>), and what each that gave way became. FAIL when one is drawn through a post. A neighbour leaf's posts are not seen.
    /// </summary>
    internal static int Awnings(string dir, TileId[] ids, string outPath)
    {
        var store = LeafStore.Open(dir);
        var inside = ids.ToHashSet();
        var sb = new StringBuilder();
        var hit = new SortedDictionary<PostKind, int>();
        var posts = new SortedDictionary<PostKind, int>();
        int[] fronts = new int[2], before = new int[2], after = new int[2], shorter = new int[2], parted = new int[2], narrower = new int[2], gone = new int[2];
        foreach (var key in KeysOver(ids))
        {
            if (store.Get(key) is not { Heights: not null, Buildings.Buildings.Count: > 0 } content) continue;
            var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
            if (stand.Doors is not { } doors) continue;
            var standing = StreetPosts.Of(stand.Roads, stand.StreetLights, stand.StreetTrees, content.Trees is { } own ? LeafStandIn.Trees(own) : null, stand.Clutter);
            foreach (var g in standing.GroupBy(q => q.Kind)) posts[g.Key] = posts.GetValueOrDefault(g.Key) + g.Count();
            float? Ground(Vector3 at)
            {
                var (e, n) = stand.Id.Global(at.X, at.Z);
                return (float)stand.Grid.SampleHeight(e, n);
            }
            foreach (var d in doors)
            {
                var (e, n) = Lv95(stand.Id, d.Position.X, d.Position.Z);
                if (d.Width <= 0 || !inside.Contains(TileId.FromLv95(e, n))) continue;
                var outward = (d.Outward with { Y = 0 }).Normalized();
                var along = new Vector3(outward.Z, 0, -outward.X);
                bool venue = d.Venue > 0;
                List<(Vector3 At, float Span, float Out)> Cloths(IReadOnlyList<StreetPost>? round)
                {
                    if (venue)
                        return VenueTerraces.Plan(d, Venues.At(d.Venue - 1), p => VenueTerraces.Carriageway(stand.Roads, p), Ground, round)
                            .Where(i => i.Kind == TerraceKind.Awning).Select(i => (i.At, i.Span, i.Out)).ToList();
                    return ShopDress.Has(d) ? ShopDress.AwningsOf(d, round).Select(p => (d.Position + along * p.Along, p.Span, p.Out)).ToList() : [];
                }
                // a post's middle within 0.1 m of a cloth's outline
                List<(PostKind What, float Out)> Through(List<(Vector3 At, float Span, float Out)> cloths) => standing
                    .Select(q => (q.Kind, Off: new Vector3(q.X, 0, q.Z)))
                    .Where(q => cloths.Any(c => (q.Off - c.At).Dot(outward) is var o && o > 0 && o < c.Out + 0.1f && Math.Abs((q.Off - c.At).Dot(along)) < c.Span / 2 + 0.1f))
                    .Select(q => (q.Kind, (q.Off - d.Position).Dot(outward))).ToList();
                var planned = Cloths(null);
                if (planned.Count == 0) continue;
                int k = venue ? 0 : 1;
                fronts[k]++;
                var drawn = Cloths(standing);
                var was = Through(planned);
                var still = Through(drawn);
                if (was.Count > 0) before[k]++;
                if (still.Count > 0) after[k]++;
                foreach (var what in was.Select(q => q.What).Distinct()) hit[what] = hit.GetValueOrDefault(what) + 1;
                if (was.Count == 0 && still.Count == 0 && drawn.SequenceEqual(planned)) continue;
                string became;
                if (drawn.Count == 0) { gone[k]++; became = "none"; }
                else
                {
                    if (drawn.Count > 1) parted[k]++;
                    else if (drawn[0].Span < planned[0].Span - 0.01f) narrower[k]++;
                    else shorter[k]++;
                    became = string.Join(" + ", drawn.Select(q => FormattableString.Invariant($"{q.Span:F1} x {q.Out:F1} m")));
                }
                string name = venue ? Venues.NameOf(Venues.At(d.Venue - 1)) : d.Front.ToString();
                sb.AppendLine(FormattableString.Invariant($"  {(still.Count > 0 ? "THROUGH " : "")}{(venue ? "venue" : "shop")} {name} at {e:F0},{n:F0}, {planned[0].Span:F1} x {planned[0].Out:F1} m -> {became}: ")
                    + (was.Count == 0 ? "a post within its air" : string.Join(", ", was.OrderBy(q => q.Out).Select(q => FormattableString.Invariant($"{q.What} {q.Out:F2} m out")))));
            }
        }
        string Line(string name, int k) => $"{name}: {fronts[k]} awnings, {before[k]} with a post through as planned, {after[k]} as drawn; {shorter[k]} shorter, {narrower[k]} narrower, {parted[k]} in two, {gone[k]} left out";
        string all = $"[awnings] {Line("venues", 0)}\n[awnings] {Line("shops", 1)}\n[awnings] through as planned: {string.Join(", ", hit.Select(h => $"{h.Key} {h.Value}"))}; "
            + $"standing on the leaves: {string.Join(", ", posts.Select(h => $"{h.Key} {h.Value}"))}";
        File.WriteAllText(outPath, all + "\n" + sb);
        GD.Print(sb.ToString());
        GD.Print(all);
        bool ok = after.Sum() == 0;
        GD.Print($"RESULT awnings {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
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
        public int Dining { get; init; }
        public int Units => Doors.Count(d => d.Unit);
        public int Fronts => Doors.Count(d => d.Unit && ShopDress.Has(d));
        public float Glass => Doors.Sum(d => d.Span);
        public GlobalPos Main => At(Id, Print.Door.Position.X, Print.Door.Position.Z);
        public (float Height, int Count) Storeys => InteriorGenerator.Storeys(Solid);
    }

    internal static int Run(LocalChunkSource src, TileId[] ids, string outPath)
    {
        string dir = CmdArgs.Value("--leaves") ?? throw new ArgumentException("--pairs needs --leaves <dir>");
        string? one = CmdArgs.Value("--pair");
        var leaves = Leaves(dir, ids, new());
        var byEgid = leaves.SelectMany((l, k) => l.Tile.Buildings.Select((b, i) => (Leaf: k, Index: i, b.Egid, At: At(l.Id, Centre(b).X, Centre(b).Y)))).ToLookup(x => x.Egid);
        var pairs = new List<(string Key, Side Flat, int Leaf, int Index)>();
        int alone = 0;
        var classes = new Dictionary<TileId, SettlementMap>();
        var flatVenues = new Dictionary<int, string>();
        var register = new List<(uint Egid, GlobalPos At, string Name)>();
        var flatTiles = new List<(TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)>();
        foreach (var id in ids)
        {
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } tile) continue;
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            TownBlocks.Apply(tile, addresses);
            HouseRows.Read(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            classes[id] = SettlementMap.For(tile, id);
            flatTiles.Add((id, tile, roads, grid));
            if (addresses != null)
                foreach (var x in addresses.Entrances) register.Add(((uint)x.Egid, At(id, x.X, x.Z), addresses.StreetOf(x)));
            foreach (var (v, b) in Venues.Contained(tile)) flatVenues.TryAdd(v, $"{id}_{b}");
            foreach (var (i, side) in Sides(id, tile, roads, grid))
            {
                var c = Centre(tile.Buildings[i]);
                var centre = At(id, c.X, c.Y);
                var twin = byEgid[tile.Buildings[i].Egid].Select(x => (x.Leaf, x.Index, Off: x.At.HorizontalDistanceTo(centre))).OrderBy(x => x.Off).FirstOrDefault((-1, -1, 99));
                if (twin.Item3 > 5) { if (side.Units > 0) alone++; continue; }
                pairs.Add(($"{id}_{i}", side, twin.Item1, twin.Item2));
            }
        }
        var own = leaves.Select(l => Sides(l.Id, l.Tile, l.Roads, l.Grid)).ToArray();
        // again on fresh tiles (what is cached is cached on the tile), each building's seeds named as its LV95 twin's
        foreach (var p in pairs) Fnv.Alias($"{leaves[p.Leaf].Id}_{p.Index}", p.Key);
        Dictionary<int, Side>[] Again(bool flatClasses) => leaves.Select(l =>
        {
            var copy = l.Tile.With(l.Tile.Buildings, l.Id);
            copy.Houses = l.Tile.Houses;
            if (flatClasses) copy.Settlement = FlatClasses(l.Id, SettlementMap.For(l.Tile, l.Id), classes);
            return Sides(l.Id, copy, l.Roads, l.Grid);
        }).ToArray();
        var seeded = Again(false);
        var classed = Again(true);

        var sb = new StringBuilder();
        foreach (var (name, sides) in new[] { ("the leaf's own seeds", own), ("the LV95 building's seeds", seeded), ("its seeds and the flat map's classes", classed) })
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
        DoorAims(sb, flatTiles.ToArray(), leaves, pairs.Select(p => (p.Key, p.Flat.Solid, p.Leaf, p.Index)).ToList(), register.ToLookup(r => r.Egid));
        Cost(sb, leaves);
        // the venues each side's solids hold (#3236): the same rows, whatever building of the leaf stands on the point
        var leafVenues = new Dictionary<int, string>();
        foreach (var l in leaves)
            foreach (var (v, b) in Venues.Contained(l.Tile))
                if (ids.Contains(Venues.TileOf(Venues.At(v), leaves: false)) || flatVenues.ContainsKey(v)) leafVenues.TryAdd(v, $"{LeafTileName.FileStem(l.Id)}_{b}");
        // one venue in two solids, of neighbouring leaves or of one: shown twice in the game
        var held = leaves.SelectMany(l => Venues.Contained(l.Tile).Select(c => (c.Venue, At: $"{LeafTileName.FileStem(l.Id)}_{c.Building}"))).ToLookup(x => x.Venue, x => x.At);
        sb.AppendLine($"venues held by more than one solid of the {leaves.Length} leaves: {held.Count(g => g.Count() > 1)} of {held.Count}");
        foreach (var g in held.Where(g => g.Count() > 1)) sb.AppendLine($"    {Venues.At(g.Key).Type} {Venues.NameOf(Venues.At(g.Key))} ({Venues.At(g.Key).Osm}): {string.Join(", ", g)}");
        sb.AppendLine($"venues in a solid, LV95 -> leaf: {flatVenues.Count} -> {leafVenues.Count}; {string.Join(", ", flatVenues.Keys.Union(leafVenues.Keys).GroupBy(v => Venues.At(v).Type).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count(flatVenues.ContainsKey)} -> {g.Count(leafVenues.ContainsKey)}"))}");
        foreach (int v in flatVenues.Keys.Union(leafVenues.Keys).Order())
            if (flatVenues.ContainsKey(v) != leafVenues.ContainsKey(v))
            {
                var (e, n) = Venues.Lv95Of(Venues.At(v));
                sb.AppendLine($"    {Venues.At(v).Type} {Venues.NameOf(Venues.At(v))} ({Venues.At(v).Osm}) at {e:F0},{n:F0}: {(flatVenues.TryGetValue(v, out var f) ? $"in {f} on LV95 only" : $"in {leafVenues[v]} on the leaf only")}");
            }
        sb.AppendLine($"{pairs.Count} buildings paired; {alone} with shop units on LV95 have no twin on the leaves");
        foreach (var p in pairs)
        {
            if (one != null ? p.Key != one : !own[p.Leaf].TryGetValue(p.Index, out var l) || Math.Abs(l.Glass - p.Flat.Glass) < 0.5f) continue;
            Tell(sb, $"{p.Key} on LV95", p.Flat, one != null);
            if (own[p.Leaf].TryGetValue(p.Index, out var a)) Tell(sb, $"  leaf {LeafTileName.FileStem(leaves[p.Leaf].Id)}_{p.Index}, own seeds", a, one != null);
            if (seeded[p.Leaf].TryGetValue(p.Index, out var b)) Tell(sb, $"  leaf {LeafTileName.FileStem(leaves[p.Leaf].Id)}_{p.Index}, LV95 seeds", b, one != null);
            if (classed[p.Leaf].TryGetValue(p.Index, out var c)) Tell(sb, $"  leaf {LeafTileName.FileStem(leaves[p.Leaf].Id)}_{p.Index}, LV95 seeds and classes", c, one != null);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(string.Join("\n", sb.ToString().Split('\n').Take(one != null ? 200 : 26)));
        GD.Print("RESULT shopleafpairs PASS");
        return 0;
    }

    /// <summary>What the venues of a leaf cost (#3236): finding them, and its doors with and without them; each on a fresh tile, the first leaf twice.</summary>
    private static void Cost(StringBuilder sb, (TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] leaves)
    {
        var find = new List<double>();
        foreach (var l in leaves.Prepend(leaves[0]))
        {
            var fresh = l.Tile.With(l.Tile.Buildings, l.Id);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _ = Venues.Contained(fresh);
            find.Add(clock.Elapsed.TotalMilliseconds);
        }
        sb.AppendLine(FormattableString.Invariant($"finding a leaf's venues, {leaves.Length} leaves: {find.Skip(1).Average():F2} ms on average, {find.Skip(1).Max():F2} ms at most (the first ever {find[0]:F1} ms, the list read)"));
    }

    /// <summary>
    /// The main doors against the building register's entrances (#3216), aimed three ways: at the nearest vertex of a street (today),
    /// at the nearest point along one (<see cref="BuildingFootprint.DenseAim"/>), at the register's own entrance
    /// (<see cref="BuildingFootprint.RegisterAim"/>, along the street where there is none); on the LV95 tiles and on the leaves.
    /// </summary>
    private static void DoorAims(StringBuilder sb, (TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] flat,
        (TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] leaves, List<(string Key, Building Solid, int Leaf, int Index)> pairs,
        ILookup<uint, (uint Egid, GlobalPos At, string Name)> register)
    {
        IReadOnlyList<Vector2> Local(BuildingTile tile, int i) => register[(uint)tile.Buildings[i].Egid].Select(r =>
        {
            var (x, _, z) = r.At.InTile(tile.Id);
            return new Vector2((float)x, (float)z);
        }).ToList();
        var flatAt = flat.Select((t, k) => (t.Id, k)).ToDictionary(x => x.Id, x => x.k);
        string[] aims = ["the nearest vertex (today)", "along the street", "the register's entrance"];
        Dictionary<int, Side>[][][] at = new Dictionary<int, Side>[3][][];
        for (int a = 0; a < 3; a++)
        {
            BuildingFootprint.DenseAim = a > 0;
            BuildingFootprint.RegisterAim = a == 2 ? Local : null;
            at[a] = [flat.Select(t => Sides(t.Id, t.Tile, t.Roads, t.Grid)).ToArray(), leaves.Select(t => Sides(t.Id, t.Tile, t.Roads, t.Grid)).ToArray()];
        }
        BuildingFootprint.DenseAim = false;
        BuildingFootprint.RegisterAim = null;

        static double Between(GlobalPos a, GlobalPos b) => a.HorizontalDistanceTo(b);
        // the door on a wall that faces the street of the address: a point of that street within 40 m, less than 60 degrees off the wall's normal; null when no road of that name is near
        bool? Faces((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid) t, Side side, string street)
        {
            if (t.Roads == null || street.Length == 0) return null;
            var p = new Vector2(side.Print.Door.Position.X, side.Print.Door.Position.Z);
            var o = new Vector2(side.Print.Door.Outward.X, side.Print.Door.Outward.Z);
            bool near = false;
            foreach (var s in t.Roads.Segments)
            {
                if (!string.Equals(s.Attributes.Name, street, StringComparison.OrdinalIgnoreCase)) continue;
                for (int k = 1; k < s.PointCount; k++)
                {
                    var a = new Vector2(s.Points[k * 3 - 3], s.Points[k * 3 - 1]);
                    var b = new Vector2(s.Points[k * 3], s.Points[k * 3 + 2]);
                    int n = Math.Max(1, (int)(a.DistanceTo(b) / 2));
                    for (int m = 0; m <= n; m++)
                    {
                        var to = a.Lerp(b, m / (float)n) - p;
                        if (to.Length() > 40) continue;
                        near = true;
                        if (to.Dot(o) > to.Length() * 0.5f) return true;
                    }
                }
            }
            return near ? false : null;
        }

        var rows = new List<(string Key, uint Egid, string Name, bool Shops, GlobalPos[,] Door, double[,] Off, bool?[,] Faces)>();
        foreach (var p in pairs)
        {
            uint egid = (uint)p.Solid.Egid;
            if (egid == 0 || !register.Contains(egid)) continue;
            var cut = p.Key.Split('_');
            int f = flatAt[new TileId(int.Parse(cut[0]), int.Parse(cut[1]))], fi = int.Parse(cut[2]);
            var door = new GlobalPos[3, 2];
            var off = new double[3, 2];
            var faces = new bool?[3, 2];
            bool whole = true, shops = false;
            for (int a = 0; a < 3 && whole; a++)
                for (int w = 0; w < 2 && whole; w++)
                {
                    if (!(w == 0 ? at[a][0][f].TryGetValue(fi, out var side) : at[a][1][p.Leaf].TryGetValue(p.Index, out side)) || side!.Print.Door.Width <= 0) { whole = false; break; }
                    shops |= side.Units > 0;
                    door[a, w] = side.Main;
                    var entry = register[egid].MinBy(r => Between(r.At, side.Main));
                    off[a, w] = Between(entry.At, side.Main);
                    faces[a, w] = Faces(w == 0 ? flat[f] : leaves[p.Leaf], side, entry.Name);
                }
            if (whole) rows.Add((p.Key, egid, register[egid].First().Name, shops, door, off, faces));
        }
        sb.AppendLine($"main doors of {rows.Count} paired buildings with a register entrance, by what the door is aimed at:");
        for (int a = 0; a < 3; a++)
            for (int w = 0; w < 2; w++)
            {
                var o = rows.Select(r => r.Off[a, w]).Order().ToArray();
                if (o.Length == 0) continue;
                int named = rows.Count(r => r.Faces[a, w] != null), facing = rows.Count(r => r.Faces[a, w] == true);
                sb.AppendLine(FormattableString.Invariant($"    {aims[a]}, {(w == 0 ? "LV95" : "leaf")}: to the entrance median {o[o.Length / 2]:F1} m, 90 % within {o[(int)(o.Length * 0.9)]:F1} m; facing the street of the address {facing} of {named} with it within 40 m; moved over 5 m against today {rows.Count(r => Between(r.Door[a, w], r.Door[0, w]) > 5)}; fronts {at[a][w].Sum(t => t.Values.Sum(s => s.Fronts))}"));
            }
        for (int a = 0; a < 3; a++)
            sb.AppendLine($"    {aims[a]}: LV95 and leaf door over 1 m apart {rows.Count(r => Between(r.Door[a, 0], r.Door[a, 1]) > 1)}, over 5 m {rows.Count(r => Between(r.Door[a, 0], r.Door[a, 1]) > 5)}");
        var moved = rows.Where(r => Between(r.Door[0, 0], r.Door[0, 1]) > 1).ToList();
        sb.AppendLine($"    of the {moved.Count} that stand over 1 m apart today, nearer their entrance by over 1 m: LV95 {moved.Count(r => r.Off[0, 0] < r.Off[0, 1] - 1)}, leaf {moved.Count(r => r.Off[0, 1] < r.Off[0, 0] - 1)}");
        foreach (var r in moved.OrderByDescending(r => Between(r.Door[0, 0], r.Door[0, 1])).Take(40))
            sb.AppendLine(FormattableString.Invariant($"    door {r.Key} EGID {r.Egid} {r.Name}: {Between(r.Door[0, 0], r.Door[0, 1]):F0} m apart; off the entrance LV95 {r.Off[0, 0]:F1}, leaf {r.Off[0, 1]:F1}; along the street {r.Off[1, 0]:F1}, {r.Off[1, 1]:F1}; by the register {r.Off[2, 0]:F1}, {r.Off[2, 1]:F1}"));
    }

    /// <summary>
    /// <c>--plandiff</c>: what #3236's two rules for a guest room's cuts (<see cref="InteriorGenerator.KeepWays"/>) change: every
    /// building holding a dining venue planned without and with them; and the buildings of the tiles that have no plan at all.
    /// </summary>
    internal static int PlanDiff((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] tiles, HashSet<string> beside, string outPath)
    {
        var all = tiles.SelectMany(t => Enumerable.Range(0, t.Tile.Buildings.Count).Where(i => !beside.Contains($"{t.Id}_{i}")).Select(i => (T: t, I: i))).ToArray();
        (string? Json, string Wrong, bool Dining)[] Pass(bool rules)
        {
            InteriorGenerator.KeepWays = rules;
            return all.AsParallel().AsOrdered().Select(x =>
            {
                bool dining = BuildingTypes.For(x.T.Tile).DiningOf(x.I).Count > 0;
                if (!rules && !dining) return (null, "", false);
                var l = InteriorGenerator.Generate(x.T.Tile, x.I, x.T.Roads, x.T.Grid);
                return (l?.ToJson(), l == null ? "" : string.Join("; ", InteriorValidator.Validate(l) ?? []), dining);
            }).ToArray();
        }
        var before = Pass(false);
        var after = Pass(true);
        var sb = new StringBuilder();
        int changed = 0, broke = 0, mended = 0, wrong = 0;
        for (int k = 0; k < all.Length; k++)
        {
            var (t, i) = all[k];
            var b = t.Tile.Buildings[i];
            string name = $"{t.Id}_{i} EGID {b.Egid} {b.Kind}";
            if (after[k].Json == null) { sb.AppendLine($"  no plan: {name}{(after[k].Dining ? ", holding a dining venue" : "")}, {b.MaxY - b.MinY:F1} m tall, {b.TriangleCount} triangles"); continue; }
            if (!after[k].Dining) continue;
            if (after[k].Wrong != "") { wrong++; sb.AppendLine($"  not valid: {name}: {after[k].Wrong}"); }
            if (before[k].Json == after[k].Json) continue;
            changed++;
            if (before[k].Wrong == "" && after[k].Wrong != "") broke++;
            if (before[k].Wrong != "" && after[k].Wrong == "") mended++;
            sb.AppendLine($"  changed: {name}: {(before[k].Wrong == "" ? "was valid" : "was not: " + before[k].Wrong)}");
        }
        string sum = $"{all.Length} buildings, {after.Count(a => a.Dining)} holding a dining venue: {changed} plans changed by the cut rules, {mended} valid now that were not, {broke} not valid now that were, {wrong} not valid; {after.Count(a => a.Json == null)} buildings with no plan";
        File.WriteAllText(outPath, sum + "\n" + sb);
        GD.Print($"[plandiff] {sum}");
        GD.Print($"RESULT plandiff {(broke == 0 ? "PASS" : "FAIL")}");
        return broke == 0 ? 0 : 1;
    }

    /// <summary><c>--plan</c>: the named buildings' plans (<c>E_N_I</c> or an EGID), with the venues they hold and without: what does not validate, the doors, the rooms.</summary>
    internal static int Plans((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] tiles, string[] names, string outPath)
    {
        var sb = new StringBuilder();
        foreach (var (id, tile, roads, grid) in tiles)
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var b = tile.Buildings[i];
                if (!names.Contains($"{id}_{i}") && !names.Contains($"{b.Egid}")) continue;
                var fp = BuildingFootprint.Compute(tile, i, roads, grid);
                var dining = BuildingTypes.For(tile).DiningOf(i);
                sb.AppendLine(FormattableString.Invariant($"{id}_{i}: EGID {b.Egid} {b.Kind}, {InteriorGenerator.Storeys(b).Count} storeys, box {fp?.Width:F1} x {fp?.Depth:F1}, {dining.Count} dining: {string.Join(", ", dining.Select(v => $"{v + 1} {Venues.At(v).Type} {Venues.NameOf(Venues.At(v))}"))}"));
                foreach (var d in fp?.Doors ?? [])
                    sb.AppendLine(FormattableString.Invariant($"  door {d.Slot} at {(new Vector2(d.Position.X, d.Position.Z) - fp!.Center).Dot(fp.AxisU):F1},{(new Vector2(d.Position.X, d.Position.Z) - fp.Center).Dot(fp.AxisV):F1} facing {new Vector2(d.Outward.X, d.Outward.Z).Dot(fp.AxisU):F2},{new Vector2(d.Outward.X, d.Outward.Z).Dot(fp.AxisV):F2}{(d.Unit ? " unit" : "")} venue {d.Venue} front {d.Span:F1} {d.Front}, sill {d.Position.Y - b.FloorY:F2}"));
                Dump(sb, "with its venues", InteriorGenerator.Generate(tile, i, roads, grid));
                if (fp != null && dining.Count > 0) Dump(sb, "without them", InteriorGenerator.Generate(fp, b, Loot.ShopTables.IsRural(tile.Buildings.Count)));
            }
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        GD.Print("RESULT shopplans PASS");
        return 0;
    }

    private static void Dump(StringBuilder sb, string name, InteriorLayout? l)
    {
        if (l == null) { sb.AppendLine($"  {name}: no plan"); return; }
        sb.AppendLine($"  {name}: {l.Type}, {l.Floors.Count} floors, {l.Below} below; does not validate: {string.Join("; ", InteriorValidator.Validate(l) ?? [])}");
        foreach (var e in l.Entrances) sb.AppendLine(FormattableString.Invariant($"    entrance {e.Door} at {e.X:F1},{e.Z:F1} level {e.Level}"));
        for (int f = 0; f < Math.Min(l.Floors.Count, l.Below + 2); f++)
        {
            foreach (var s in l.Floors[f].AllFlights()) sb.AppendLine(FormattableString.Invariant($"    floor {f} flight x {s.X0:F2}..{s.X1:F2}, foot {s.Bottom.X:F2},{s.Bottom.Z:F2}, top {s.TopEnd.X:F2},{s.TopEnd.Z:F2}"));
            for (int r = 0; r < l.Floors[f].Rooms.Count; r++)
                if (l.Floors[f].Rooms[r] is var m)
                    sb.AppendLine(FormattableString.Invariant($"    floor {f} room {r} {m.Type} unit {m.Unit} {m.X0:F2},{m.Z0:F2}..{m.X1:F2},{m.Z1:F2}{(m.Shape != null ? " shaped" : "")}: {string.Join(" ", m.Openings.Where(o => o.Kind != OpeningKind.Window).Select(o => $"{o.Kind}>{o.Other}@{o.Side}{o.Center:F1}"))}"));
        }
    }

    /// <summary>Every building of a tile as the doors are placed, with the rule that gave its ground floor shops or not.</summary>
    private static Dictionary<int, Side> Sides(TileId id, BuildingTile tile, RoadTile? roads, ChunkGrid? grid)
    {
        StreetShops.Why = new();
        var prints = BuildingFootprint.Compute(tile, Enumerable.Range(0, tile.Buildings.Count).ToArray(), roads, grid);
        var why = StreetShops.Why;
        StreetShops.Why = null;
        string stem = $"{id}";
        var map = BuildingTypes.For(tile);
        return prints.Where(fp => fp != null).ToDictionary(fp => fp!.Key.Index, fp => new Side(id, tile.Buildings[fp!.Key.Index], fp, why.GetValueOrDefault($"{stem}_{fp.Key.Index}", "no rule ran"))
            { Dining = map.DiningOf(fp.Key.Index).Count });
    }

    /// <summary>The flat tiles' settlement classes laid on a leaf's stand-in, cell by cell; its own where no tile read covers it.</summary>
    private static SettlementClass[] FlatClasses(TileId leaf, SettlementMap own, Dictionary<TileId, SettlementMap> flat)
    {
        var cells = new SettlementClass[SettlementMap.Side * SettlementMap.Side];
        for (int r = 0; r < SettlementMap.Side; r++)
            for (int c = 0; c < SettlementMap.Side; c++)
            {
                float x = (c + 0.5f) * SettlementMap.CellM, z = (r + 0.5f) * SettlementMap.CellM;
                var (e, n) = Lv95(leaf, x, z);
                var id = TileId.FromLv95(e, n);
                var (lx, lz) = id.Local(e, n);
                cells[r * SettlementMap.Side + c] = flat.TryGetValue(id, out var map) ? map.At((float)lx, (float)lz) : own.At(x, z);
            }
        return cells;
    }

    /// <summary>What two plans of one building differ in, before the doors.</summary>
    private static IEnumerable<string> Differs(Side a, Side b)
    {
        bool any = false;
        if (a.Solid.Kind != b.Solid.Kind) { any = true; yield return "the kind"; }
        if (a.Storeys.Count != b.Storeys.Count) { any = true; yield return "the storeys"; }
        if (a.Print.GroundShops != b.Print.GroundShops) { any = true; yield return "shops on the ground floor or not"; }
        if (Math.Abs(a.Print.Width - b.Print.Width) + Math.Abs(a.Print.Depth - b.Print.Depth) > 0.5f) { any = true; yield return "the plan's box"; }
        if (a.Main.HorizontalDistanceTo(b.Main) > 1) { any = true; yield return "the main door's place"; }
        if (Math.Abs(a.Solid.FloorY - a.Solid.MinY - (b.Solid.FloorY - b.Solid.MinY)) > 0.05f) { any = true; yield return "the ground floor's level"; }
        if (a.Dining != b.Dining) { any = true; yield return "the dining places held"; }
        if (!any) yield return "none of these";
    }

    private static void Tell(StringBuilder sb, string name, Side s, bool doors)
    {
        var (me, mn, _) = s.Main.Lv95;
        sb.AppendLine(FormattableString.Invariant($"{name}: EGID {s.Solid.Egid} {s.Solid.Kind}, {s.Storeys.Count} storeys of {s.Storeys.Height:F2} m, floor {s.Solid.FloorY - s.Solid.MinY:F2} m over its base, plan {s.Print.Width:F1} x {s.Print.Depth:F1}, main door at {me:F1},{mn:F1}, {s.Doors.Count} doors, {s.Units} units, {s.Fronts} fronts, {s.Dining} dining, glass {s.Glass:F1} m: {s.Rule}"));
        if (!doors) return;
        foreach (var d in s.Doors)
        {
            var (e, n) = Lv95(s.Id, d.Position.X, d.Position.Z);
            sb.AppendLine(FormattableString.Invariant($"      door {d.Slot} at {e:F1},{n:F1} facing {d.Outward.X:F2},{d.Outward.Z:F2}{(d.Unit ? " unit" : "")} front {d.Span:F1} m {d.Front}, sill {d.Position.Y - s.Solid.FloorY:F2}, {d.Steps} steps"));
        }
    }
}
