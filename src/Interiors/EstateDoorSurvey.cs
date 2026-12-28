using System.Diagnostics;
using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--shopfrontsurvey[,out.tsv] --estatedoors --chunks DIR [--tiles E_N,...]</c> (#3145): every housing-estate block
/// (<see cref="EstateRule"/>) with the entrances the register gives it, the doors the game places on it and what bounded their
/// number. <c>--addr DIR</c>: address files to read instead of the tiles' own (version 2: the entrances' class and year).
/// <c>--plinthcost N</c>: on the tiles that hold one, the High mesh with and without the estate plinth
/// (<see cref="BuildingMeshBuilder.PlinthOff"/>), triangles and the fastest of N builds each way, turn about.
/// <c>--leaves DIR</c>: the same blocks on the cube leaves the game draws them from (#3216), prepared as the collision source does, with
/// the leaves' own address sections; the tiles say where to look, and a block standing beside them is not counted.
/// <c>--no-entrances</c>: the doors as they were before #3145, without the register's; <c>--jobs N</c>: tiles at a time (4), for less memory.
/// </summary>
internal static class EstateDoorSurvey
{
    /// <summary>How far a placed door may stand from a register entrance and still be it, m.</summary>
    private const float Same = 6f;

    /// <summary>A tile's addresses: <c>--addr DIR</c>'s when it has them, else the tile's own.</summary>
    internal static AddressTile? Addresses(LocalChunkSource src, TileId id) =>
        CmdArgs.Value("--addr") is { } dir && Path.Combine(dir, AddressFormat.FileName(id)) is var newer && File.Exists(newer)
            ? AddressFormat.Read(newer) : src.LoadAddressesAsync(id).GetAwaiter().GetResult();

    /// <summary><c>--no-entrances</c>: the tile's doors as they were before #3145.</summary>
    internal static void WithoutEntrances(BuildingTile tile)
    {
        if (CmdArgs.Has("--no-entrances")) foreach (var b in tile.Buildings) b.EntrancePoints = [];
    }

    public static int Run(string outPath)
    {
        string dir = CmdArgs.Value("--chunks") ?? "terrain_chunks";
        var ids = (CmdArgs.Value("--tiles")?.Split(',', StringSplitOptions.RemoveEmptyEntries)
                ?? Directory.GetFiles(dir, "buildings_*.bldg").Select(f => Path.GetFileNameWithoutExtension(f)[10..]).OrderBy(n => n, StringComparer.Ordinal).ToArray())
            .Select(n => n.Split('_')).Select(p => new TileId(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
        int reps = CmdArgs.Value("--plinthcost") is { } r ? int.Parse(r, CultureInfo.InvariantCulture) : 0;
        var src = new LocalChunkSource(dir);
        int onWall = 0, oneSide = 0;
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var whys = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        int tiles = 0, blocks = 0, register = 0, placed = 0, units = 0, matched = 0, atBudget = 0, fewer = 0, none = 0;
        var forms = new System.Collections.Concurrent.ConcurrentBag<FormRow>();
        // the entrances as placed (#3145): their forms, the ones with no stairwell planned behind, the highest door slot, blocks not planned as flats
        var built = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        int shut = 0, shutUnits = 0, topSlot = 0, plain = 0, unseen = 0, unseenBlocks = 0;
        long triOff = 0, triOn = 0; double msOff = 0, msOn = 0;
        Ground? OnTile(TileId id)
        {
            if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } tile) return null;
            var addresses = Addresses(src, id);
            TownBlocks.Apply(tile, addresses);
            var estates = Estates(tile);
            if (estates.Count == 0) return null;
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            HouseRows.Read(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            return new(id, tile, roads, grid, addresses, estates);
        }
        var work = CmdArgs.Value("--leaves") is { } leafDir ? OnLeaves(leafDir, ids) : ids.Select(id => (Func<Ground?>)(() => OnTile(id))).ToList();
        // one tile at a time when it is timed
        Parallel.ForEach(work, new ParallelOptions { MaxDegreeOfParallelism = reps > 0 ? 1 : int.Parse(CmdArgs.Value("--jobs") ?? "4", CultureInfo.InvariantCulture) }, load =>
        {
            if (load() is not { } ground) return;
            var (id, tile, roads, grid, addresses, estates) = ground;
            WithoutEntrances(tile);
            Interlocked.Increment(ref tiles);
            var entrances = addresses?.Entrances ?? [];
            var owners = TownBlockRule.DoorOwners(tile, entrances);
            foreach (int i in estates)
            {
                var b = tile.Buildings[i];
                var trace = BuildingFootprint.ExtraTrace = [];
                var fp = BuildingFootprint.Compute(tile, [i], roads, grid)[0];
                BuildingFootprint.ExtraTrace = null;
                // one entrance a number, without the secondary ones (12.1)
                var reg = Enumerable.Range(0, entrances.Length)
                    .Where(k => owners[k] == i && TownBlockRule.StreetDoor(entrances[k]) && !TownBlockRule.Secondary(entrances[k].Number))
                    .Select(k => entrances[k]).DistinctBy(e => (e.Street, e.Number)).ToList();
                var all = fp == null ? [] : fp.Doors.Where(d => d.Width > 0 && !d.Vehicle).ToList();
                var mine = all.Where(d => !d.Unit).ToList();
                bool spent = trace.Any(t => t.At == null);
                foreach (var d in mine)
                    built.AddOrUpdate(d.Entrance is not { } s ? fp!.RegisterDoors ? "no form fits" : "an ordinary door" : s.Boxes > 0 ? "whole" : s.SideGlass ? "side glass" : "bells only", 1, (_, n) => n + 1);
                if (fp is { RegisterDoors: true } || fp != null && all.Count > 0 && CmdArgs.Has("--no-entrances"))
                {
                    lock (built) topSlot = Math.Max(topSlot, all.Max(d => d.Slot));
                    var wells = InteriorGenerator.WellTrace = [];
                    var late = InteriorGenerator.DoorWhy = [];
                    var plan = InteriorGenerator.Generate(tile, i, roads, grid);
                    InteriorGenerator.WellTrace = null;
                    InteriorGenerator.DoorWhy = null;
                    if (plan != null && all.Any(d => plan.EntranceOf(d.KeyIn(id).ToString()) == null))
                        GD.Print($"[estates]   {id}_{i}: {b.Kind}, plan {plan.Type}, wings {InteriorGenerator.WingFailure ?? "planned"}, {fp.Width:F0} x {fp.Depth:F0} m; {string.Join("; ", wells.Distinct())}");
                    if (plan != null)
                        foreach (var d in all)
                            if (plan.EntranceOf(d.KeyIn(id).ToString()) == null)
                            {
                                if (d.Unit) Interlocked.Increment(ref shutUnits); else Interlocked.Increment(ref shut);
                                GD.Print($"[estates]   no doorway behind {d.KeyIn(id)}{(d.Unit ? $" (a shop's{(d.Venue > 0 ? ", a venue" : "")})" : "")}: {late.GetValueOrDefault(d.KeyIn(id).ToString(), "never tried")}");
                            }
                }
                else if (fp != null && reg.Count > 0) Interlocked.Increment(ref plain);
                // entrances with no door though one sees them from a street: its nearest point is out in front of their wall
                int dark = reg.Count(e =>
                {
                    var at = new Vector2(e.X, e.Z);
                    return !mine.Any(d => new Vector2(d.Position.X, d.Position.Z).DistanceTo(at) <= Same) && WallAt(b, at) is { } n
                        && BuildingFootprint.StreetNear(roads, at) is { } st && st.DistanceTo(at) < 40f && (st - at).Normalized().Dot(n) > 0.5f;
                });
                Interlocked.Add(ref unseen, dark);
                if (dark > 0) Interlocked.Increment(ref unseenBlocks);
                int near = 0;
                var refused = new List<string>();
                foreach (var e in reg)
                {
                    var at = new Vector2(e.X, e.Z);
                    if (mine.Any(d => new Vector2(d.Position.X, d.Position.Z).DistanceTo(at) <= Same)) { near++; continue; }
                    // why no door there: the nearest spot tried within half a spacing, else none was tried
                    var tried = trace.Where(t => t.At is { } p && p.DistanceTo(at) <= DoorBudget.Spacing / 2).OrderBy(t => t.At!.Value.DistanceTo(at)).Select(t => t.Why).FirstOrDefault();
                    string why = tried ?? (mine.Any(d => new Vector2(d.Position.X, d.Position.Z).DistanceTo(at) <= DoorBudget.Spacing / 2)
                        ? "a door stands 6-11 m away" : spent ? "budget spent" : "no spot tried within 11 m");
                    whys.AddOrUpdate(why, 1, (_, n) => n + 1);
                    refused.Add($"{e.Number} {why}");
                }
                // the wall each entrance is at, and the side of the block that holds the most of them
                var sides = new List<Vector2>();
                foreach (var e in reg)
                    if (WallAt(b, new Vector2(e.X, e.Z)) is { } n) sides.Add(n);
                int front = sides.Count == 0 ? 0 : sides.Max(n => sides.Count(m => m.Dot(n) > 0.8f));
                Interlocked.Add(ref onWall, sides.Count); Interlocked.Add(ref oneSide, front);
                Forms(b, reg.Select(e => new Vector2(e.X, e.Z)).ToList(), all.Where(d => d.Unit).ToList(), $"{id}\t{i}", forms);
                float perimeter = fp == null ? 0f : 2 * (fp.Width + fp.Depth);
                int budget = fp == null ? 0 : DoorBudget.Total(b.Kind, fp.Width, fp.Depth);
                var (x, z, _) = SettlementMap.Footprint(b);
                var lv = GlobalPos.OfTile(id, x, 0, z).Lv95;   // a leaf's stand-in tile has no LV95 of its own
                Interlocked.Increment(ref blocks); Interlocked.Add(ref register, reg.Count); Interlocked.Add(ref placed, mine.Count);
                Interlocked.Add(ref units, all.Count - mine.Count); Interlocked.Add(ref matched, near);
                if (mine.Count == 0) Interlocked.Increment(ref none);
                if (mine.Count < reg.Count) { Interlocked.Increment(ref fewer); if (mine.Count >= budget) Interlocked.Increment(ref atBudget); }
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{id}\t{i}\t{b.Egid}\t{b.Kind}\t{b.Estate}\t{b.Floors}\t{lv.E:F0}\t{lv.N:F0}\t{perimeter:F0}\t{reg.Count}\t{mine.Count}\t{all.Count - mine.Count}\t{near}\t{budget}\t{sides.Count}\t{front}\t{string.Join(", ", reg.Select(e => e.Number))}\t{string.Join(' ', mine.Select(d => Stands(id, d)))}\t{string.Join("; ", refused)}"));
            }
            if (reps <= 0) return;
            var doors = BuildingFootprint.ComputeDoors(tile, roads, grid);
            var rows = HouseRows.For(tile, addresses);
            int Tri(bool off, out double ms)
            {
                BuildingMeshBuilder.PlinthOff = off;
                var sw = Stopwatch.StartNew();
                var mesh = BuildingMeshBuilder.Build(tile, doors, MeshDetail.High, grid, 1, rows);
                ms = sw.Elapsed.TotalMilliseconds;
                return (mesh?.Vertices.Length ?? 0) / 3;
            }
            Tri(true, out _); Tri(false, out _);   // warm-up
            var off = new List<double>(); var on = new List<double>();
            int t0 = 0, t1 = 0;
            for (int k = 0; k < reps; k++) { t0 = Tri(true, out double a); off.Add(a); t1 = Tri(false, out double c); on.Add(c); }
            // the fastest build of each: what else the computer does only ever adds time
            double m0 = off.Min(), m1 = on.Min();
            triOff += t0; triOn += t1; msOff += m0; msOn += m1;
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[estates] {id}: plinth triangles {t0} -> {t1} (+{100.0 * (t1 - t0) / Math.Max(1, t0):F2} %), build {m0:F1} -> {m1:F1} ms"));
        });
        BuildingMeshBuilder.PlinthOff = false;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        var sb = new StringBuilder("tile\tindex\tegid\tkind\tform\tfloors\tE\tN\tperimeter\tregister\tplaced\tunits\tmatched\tbudget\tonwall\toneside\tnumbers\tdoors\trefused\n");
        foreach (var l in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.Append(l).Append('\n');
        File.WriteAllText(outPath, sb.ToString());
        if (_noSection > 0) GD.Print($"[estates] {_noSection} leaves with estate blocks have no address section: no entrance is known on them");
        GD.Print($"[estates] {tiles} {(CmdArgs.Has("--leaves") ? "leaves" : "tiles")}, {blocks} estate blocks: register entrances {register}, doors placed {placed} (shop units {units} more), entrances with a door within {Same:F0} m {matched}");
        GD.Print($"[estates] blocks with fewer doors than entrances {fewer}, of them at their door budget {atBudget}; blocks with no door {none}");
        GD.Print($"[estates]   entrances within {WallReach:F0} m of a wall {onWall}, on their block's fullest side {oneSide}");
        GD.Print($"[estates] doors as built: {string.Join(", ", built.OrderByDescending(p => p.Value).Select(p => $"{p.Key} {p.Value}"))}; blocks not planned at their entrances {plain}");
        GD.Print($"[estates] doors with no doorway behind: stairwells {shut}, shops {shutUnits}; highest door slot {topSlot} (a wing's links start at 60)");
        GD.Print($"[estates] entrances a street is in front of and no door stands at: {unseen}, on {unseenBlocks} blocks");
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[estates] shop doors checked against the finished plan: {BuildingFootprint.OpenShopsBlocks} blocks, {Stopwatch.GetElapsedTime(0, BuildingFootprint.OpenShopsTicks).TotalMilliseconds / Math.Max(1, BuildingFootprint.OpenShopsBlocks):F1} ms each"));
        ReportForms(forms, Path.ChangeExtension(outPath, ".forms.tsv"));
        foreach (var (why, n) in whys.OrderByDescending(p => p.Value)) GD.Print($"[estates]   no door at {n} entrances: {why}");
        if (reps > 0)
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[estates] plinth, all tiles: triangles {triOff} -> {triOn} (+{100.0 * (triOn - triOff) / Math.Max(1, triOff):F2} %), build {msOff:F0} -> {msOn:F0} ms ({100.0 * (msOn - msOff) / Math.Max(1, msOff):F2} %)"));
        GD.Print($"RESULT estates {(blocks > 0 ? "PASS" : "FAIL")}");
        return blocks > 0 ? 0 : 1;
    }

    /// <summary>A door as <c>slot@E,N/bearing</c>: a metre in front of it, in LV95, to walk or look there.</summary>
    private static string Stands(TileId id, DoorSpot d)
    {
        var p = GlobalPos.OfTile(id, d.Position.X + d.Outward.X, 0, d.Position.Z + d.Outward.Z).Lv95;
        return string.Create(CultureInfo.InvariantCulture, $"{d.Slot}@{p.E:F1},{p.N:F1}/{(Mathf.RadToDeg(Mathf.Atan2(d.Outward.X, -d.Outward.Z)) + 360) % 360:F0}");
    }

    /// <summary>Buildings as the game plans them, a tile's or a leaf's, and the estate blocks among them to count.</summary>
    private sealed record Ground(TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid, AddressTile? Addresses, List<int> Estates);

    private static List<int> Estates(BuildingTile tile) =>
        Enumerable.Range(0, tile.Buildings.Count).Where(i => tile.Buildings[i].Estate != EstateRule.Form.None).ToList();

    private static int _noSection;

    /// <summary>The leaves over the tiles, each prepared when its turn comes; a block counts where its middle stands in one of the tiles.</summary>
    private static List<Func<Ground?>> OnLeaves(string dir, TileId[] ids)
    {
        var store = LeafStore.Open(dir);
        var keys = new Dictionary<string, CubeKey>();
        // a leaf is some 300 m across: a point every 40 m meets them all
        foreach (var id in ids)
            for (int x = 0; x <= 1000; x += 40)
                for (int z = 0; z <= 1000; z += 40)
                {
                    var (e, n) = id.Global(x, z);
                    var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                    keys[key.ToString()] = key;
                }
        GD.Print($"[estates] {keys.Count} leaves over {ids.Length} tiles, from {dir}");
        var inside = ids.ToHashSet();
        CubeLeafContent? Get(CubeKey key) { lock (store) return store.Get(key); }
        return keys.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => (Func<Ground?>)(() =>
        {
            if (Get(k.Value) is not { Heights: not null, Buildings.Buildings.Count: > 0 } content) return null;
            // town blocks, house rows and the floor lift are applied in there
            var stand = LeafCollision.Prepare(content, n => Get(n)?.Roads, neighbours: Get).Stand;
            if (stand.Buildings is not { } tile) return null;
            var estates = Estates(tile).Where(i =>
            {
                var (x, z, _) = SettlementMap.Footprint(tile.Buildings[i]);
                var at = GlobalPos.OfTile(tile.Id, x, 0, z).Lv95;
                return inside.Contains(TileId.FromLv95(at.E, at.N));
            }).ToList();
            if (estates.Count == 0) return null;
            var addresses = content.Addresses is { } section ? AddressesOnLeaf.OfSection(content.Key, section) : null;
            if (addresses == null) Interlocked.Increment(ref _noSection);
            return new Ground(tile.Id, tile, stand.Roads, stand.PlanGrid, addresses, estates);
        })).ToList();
    }

    /// <summary>One entrance of a block's fullest side: the wall left to it, its place with the door moved for its windows and with the door
    /// where the register has it (null: no form fits), the door in front of it and the block's storeys.</summary>
    private readonly record struct FormRow(string Block, int Storeys, float Room, float Next, bool InShop, EstateEntrance.Place? Moved, EstateEntrance.Place? Still);

    /// <summary>
    /// The form <see cref="EstateEntrance.Choose"/> gives every register entrance on the block's fullest side: each on the wall run
    /// it is nearest to, with the wall up to half way to the next entrance, to the run's end or to a shop's front.
    /// </summary>
    private static void Forms(Building b, List<Vector2> entrances, List<DoorSpot> shops, string block, System.Collections.Concurrent.ConcurrentBag<FormRow> into)
    {
        var grids = BuildingMeshBuilder.WindowGrids(b);
        var on = new List<(int Grid, Vector2 Normal, float U)>();
        foreach (var at in entrances)
        {
            if (WallAt(b, at) is not { } n) continue;
            int best = -1; float off = WallReach;
            for (int g = 0; g < grids.Count; g++)
            {
                var r = grids[g];
                float u = at.Dot(r.Tangent) - r.Start, d = MathF.Abs(at.Dot(n) - r.Offset);
                if (MathF.Abs(r.Tangent.Dot(n)) > 0.1f || u < -1f || u > r.Length + 1f || d >= off) continue;
                (best, off) = (g, d);
            }
            if (best >= 0) on.Add((best, n, Math.Clamp(at.Dot(grids[best].Tangent) - grids[best].Start, 0f, grids[best].Length)));
        }
        if (on.Count == 0) return;
        var front = on.MaxBy(e => on.Count(o => o.Normal.Dot(e.Normal) > 0.8f)).Normal;
        foreach (var run in on.Where(e => e.Normal.Dot(front) > 0.8f).GroupBy(e => e.Grid))
        {
            var r = grids[run.Key];
            var wall = new EstateEntrance.Wall(r.Length, r.Scale, EstateEntrance.MayHaveShutters(r.Count, r.Storey));
            var us = run.Select(e => e.U).Order().ToList();
            float sign = r.Tangent.Dot(new Vector2(front.Y, -front.X)) >= 0f ? 1f : -1f;
            // the shops' fronts on this wall
            var taken = shops.Where(d => new Vector2(d.Outward.X, d.Outward.Z).Dot(front) > 0.8f && MathF.Abs(new Vector2(d.Position.X, d.Position.Z).Dot(front) - r.Offset) < 1f)
                .Select(d => (U: new Vector2(d.Position.X, d.Position.Z).Dot(r.Tangent) - r.Start, Half: MathF.Max(d.Span, d.Width) / 2)).ToList();
            for (int k = 0; k < us.Count; k++)
            {
                float u = us[k];
                float from = k > 0 ? (us[k - 1] + u) / 2 : 0.1f, to = k + 1 < us.Count ? (u + us[k + 1]) / 2 : r.Length - 0.1f;
                bool inShop = false;
                foreach (var (s, half) in taken)
                    if (MathF.Abs(s - u) < half) inShop = true;
                    else if (s < u) from = MathF.Max(from, s + half);
                    else to = MathF.Min(to, s - half);
                EstateEntrance.Place? At(float shift) => inShop ? null : EstateEntrance.Choose(wall, (from, to), u, sign,
                    DoorBudget.ServiceWidth, DoorBudget.ServiceHeight, EstateEntrance.BoxesFor(r.Count), shift);
                into.Add(new FormRow(block, r.Count, to - from, k + 1 < us.Count ? us[k + 1] - u : 0f, inShop, At(EstateEntrance.MaxShift), At(0f)));
            }
        }
    }

    private static string FormName(EstateEntrance.Place? p) => p is not { } q ? "none"
        : q.Shape.Boxes > 0 ? $"{q.Shape.Boxes} letterboxes" : q.Shape.SideGlass ? "side glass" : "bells only";

    private static void ReportForms(IReadOnlyCollection<FormRow> rows, string path)
    {
        void Say(string what, Func<FormRow, EstateEntrance.Place?> of)
        {
            GD.Print($"[forms] {what}: {rows.Count} entrances on their block's fullest side");
            foreach (var g in rows.GroupBy(r => FormName(of(r))).OrderByDescending(g => g.Count()))
            {
                var fit = g.Select(of).OfType<EstateEntrance.Place>().ToList();
                string wall = fit.Count == 0 ? "" : string.Create(CultureInfo.InvariantCulture,
                    $"; panel {fit.Average(p => p.To - p.From):F1} m on average, widest {fit.Max(p => p.To - p.From):F1}; windows taken 0/1/2/3+: {fit.Count(p => p.Windows == 0)}/{fit.Count(p => p.Windows == 1)}/{fit.Count(p => p.Windows == 2)}/{fit.Count(p => p.Windows > 2)}");
                GD.Print(string.Create(CultureInfo.InvariantCulture, $"[forms]   {g.Key}: {g.Count()} ({100.0 * g.Count() / rows.Count:F1} %){wall}"));
            }
        }
        if (rows.Count == 0) return;
        Say("door where the register has it", r => r.Still);
        Say($"door moved up to {EstateEntrance.MaxShift} m", r => r.Moved);
        GD.Print($"[forms] in a shop's front {rows.Count(r => r.InShop)}; blocks {rows.Select(r => r.Block).Distinct().Count()}");
        var next = rows.Where(r => r.Next > 0f).Select(r => r.Next).Order().ToList();
        if (next.Count > 0) GD.Print(string.Create(CultureInfo.InvariantCulture, $"[forms] from one entrance to the next on a wall: median {next[next.Count / 2]:F1} m, tenth {next[next.Count / 10]:F1} m"));
        var sb = new StringBuilder("tile\tindex\tstoreys\troom\tnext\tinshop\tstill\tstillwin\tmoved\tmovedwin\tfrom\tto\tat\n");
        foreach (var r in rows.OrderBy(r => r.Block, StringComparer.Ordinal))
            sb.Append(string.Create(CultureInfo.InvariantCulture,
                $"{r.Block}\t{r.Storeys}\t{r.Room:F1}\t{r.Next:F1}\t{(r.InShop ? 1 : 0)}\t{FormName(r.Still)}\t{r.Still?.Windows}\t{FormName(r.Moved)}\t{r.Moved?.Windows}\t{r.Moved?.From:F1}\t{r.Moved?.To:F1}\t{r.Moved?.At:F1}\n"));
        File.WriteAllText(path, sb.ToString());
    }

    /// <summary>How far a register entrance may be from the wall it is in, m.</summary>
    private const float WallReach = 4f;

    /// <summary>The outward normal of the wall nearest a point in plan, or null when none is within <see cref="WallReach"/>.</summary>
    private static Vector2? WallAt(Building b, Vector2 at)
    {
        float best = WallReach; Vector2? normal = null;
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (p0, p1, p2) = b.Tri(t);
            // wound clockwise from outside: the right-hand cross points in
            var n = (p2 - p0).Cross(p1 - p0);
            if (n.LengthSquared() < 1e-6f) continue;
            n = n.Normalized();
            if (MathF.Abs(n.Y) > 0.2f) continue;
            foreach (var (u, v) in new[] { (p0, p1), (p1, p2), (p2, p0) })
            {
                var (a, c) = (new Vector2(u.X, u.Z), new Vector2(v.X, v.Z));
                float d = Geometry2D.GetClosestPointToSegment(at, a, c).DistanceTo(at);
                if (d < best) { best = d; normal = new Vector2(n.X, n.Z).Normalized(); }
            }
        }
        return normal;
    }
}
