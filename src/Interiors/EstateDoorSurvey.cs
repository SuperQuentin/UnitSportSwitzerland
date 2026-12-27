using System.Diagnostics;
using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--shopfrontsurvey[,out.tsv] --estatedoors --chunks DIR [--tiles E_N,...]</c> (#3145): every housing-estate block
/// (<see cref="EstateRule"/>) with the entrances the register gives it, the doors the game places on it and what bounded their
/// number. <c>--addr DIR</c>: address files to read instead of the tiles' own (version 2: the entrances' class and year).
/// <c>--plinthcost N</c>: on the tiles that hold one, the High mesh with and without the estate plinth
/// (<see cref="BuildingMeshBuilder.PlinthOff"/>), triangles and the fastest of N builds each way, turn about.
/// </summary>
internal static class EstateDoorSurvey
{
    /// <summary>How far a placed door may stand from a register entrance and still be it, m.</summary>
    private const float Same = 6f;

    public static int Run(string outPath)
    {
        string dir = CmdArgs.Value("--chunks") ?? "terrain_chunks";
        var ids = (CmdArgs.Value("--tiles")?.Split(',', StringSplitOptions.RemoveEmptyEntries)
                ?? Directory.GetFiles(dir, "buildings_*.bldg").Select(f => Path.GetFileNameWithoutExtension(f)[10..]).OrderBy(n => n, StringComparer.Ordinal).ToArray())
            .Select(n => n.Split('_')).Select(p => new TileId(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
        int reps = CmdArgs.Value("--plinthcost") is { } r ? int.Parse(r, CultureInfo.InvariantCulture) : 0;
        string? addrDir = CmdArgs.Value("--addr");
        var src = new LocalChunkSource(dir);
        int onWall = 0, oneSide = 0;
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        var whys = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        int tiles = 0, blocks = 0, register = 0, placed = 0, units = 0, matched = 0, atBudget = 0, fewer = 0, none = 0;
        long triOff = 0, triOn = 0; double msOff = 0, msOn = 0;
        // one tile at a time when it is timed
        Parallel.ForEach(ids, new ParallelOptions { MaxDegreeOfParallelism = reps > 0 ? 1 : 4 }, id =>
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            if (tile == null) return;
            string? newer = addrDir == null ? null : Path.Combine(addrDir, AddressFormat.FileName(id));
            var addresses = newer != null && File.Exists(newer) ? AddressFormat.Read(newer) : src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            TownBlocks.Apply(tile, addresses);
            var estates = Enumerable.Range(0, tile.Buildings.Count).Where(i => tile.Buildings[i].Estate != EstateRule.Form.None).ToList();
            if (estates.Count == 0) return;
            Interlocked.Increment(ref tiles);
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            HouseRows.Read(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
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
                int near = 0;
                foreach (var e in reg)
                {
                    var at = new Vector2(e.X, e.Z);
                    if (mine.Any(d => new Vector2(d.Position.X, d.Position.Z).DistanceTo(at) <= Same)) { near++; continue; }
                    // why no door there: the nearest spot tried within half a spacing, else none was tried
                    var tried = trace.Where(t => t.At is { } p && p.DistanceTo(at) <= DoorBudget.Spacing / 2).OrderBy(t => t.At!.Value.DistanceTo(at)).Select(t => t.Why).FirstOrDefault();
                    string why = tried ?? (mine.Any(d => new Vector2(d.Position.X, d.Position.Z).DistanceTo(at) <= DoorBudget.Spacing / 2)
                        ? "a door stands 6-11 m away" : spent ? "budget spent" : "no spot tried within 11 m");
                    whys.AddOrUpdate(why, 1, (_, n) => n + 1);
                }
                // the wall each entrance is at, and the side of the block that holds the most of them
                var sides = new List<Vector2>();
                foreach (var e in reg)
                    if (WallAt(b, new Vector2(e.X, e.Z)) is { } n) sides.Add(n);
                int front = sides.Count == 0 ? 0 : sides.Max(n => sides.Count(m => m.Dot(n) > 0.8f));
                Interlocked.Add(ref onWall, sides.Count); Interlocked.Add(ref oneSide, front);
                float perimeter = fp == null ? 0f : 2 * (fp.Width + fp.Depth);
                int budget = fp == null ? 0 : DoorBudget.Total(b.Kind, fp.Width, fp.Depth);
                var (x, z, _) = SettlementMap.Footprint(b);
                var (ge, gn) = id.Global(x, z);
                Interlocked.Increment(ref blocks); Interlocked.Add(ref register, reg.Count); Interlocked.Add(ref placed, mine.Count);
                Interlocked.Add(ref units, all.Count - mine.Count); Interlocked.Add(ref matched, near);
                if (mine.Count == 0) Interlocked.Increment(ref none);
                if (mine.Count < reg.Count) { Interlocked.Increment(ref fewer); if (mine.Count >= budget) Interlocked.Increment(ref atBudget); }
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{id}\t{i}\t{b.Egid}\t{b.Kind}\t{b.Estate}\t{b.Floors}\t{ge:F0}\t{gn:F0}\t{perimeter:F0}\t{reg.Count}\t{mine.Count}\t{all.Count - mine.Count}\t{near}\t{budget}\t{sides.Count}\t{front}\t{string.Join(", ", reg.Select(e => e.Number))}"));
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
        var sb = new StringBuilder("tile\tindex\tegid\tkind\tform\tfloors\tE\tN\tperimeter\tregister\tplaced\tunits\tmatched\tbudget\tonwall\toneside\tnumbers\n");
        foreach (var l in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.Append(l).Append('\n');
        File.WriteAllText(outPath, sb.ToString());
        GD.Print($"[estates] {tiles} tiles, {blocks} estate blocks: register entrances {register}, doors placed {placed} (shop units {units} more), entrances with a door within {Same:F0} m {matched}");
        GD.Print($"[estates] blocks with fewer doors than entrances {fewer}, of them at their door budget {atBudget}; blocks with no door {none}");
        GD.Print($"[estates]   entrances within {WallReach:F0} m of a wall {onWall}, on their block's fullest side {oneSide}");
        foreach (var (why, n) in whys.OrderByDescending(p => p.Value)) GD.Print($"[estates]   no door at {n} entrances: {why}");
        if (reps > 0)
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[estates] plinth, all tiles: triangles {triOff} -> {triOn} (+{100.0 * (triOn - triOff) / Math.Max(1, triOff):F2} %), build {msOff:F0} -> {msOn:F0} ms ({100.0 * (msOn - msOff) / Math.Max(1, msOff):F2} %)"));
        GD.Print($"RESULT estates {(blocks > 0 ? "PASS" : "FAIL")}");
        return blocks > 0 ? 0 : 1;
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
