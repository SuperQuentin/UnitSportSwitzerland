using System.Collections.Concurrent;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Farming;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--straycheck [--leaves dir] [--strayold] [--strayland dir] [--strayrows file] [--straypart i/n]
/// [--strayat lat,lon,metres] [--strayallland] [--straytime]</c> (#3279, #3280): what stands on the road, over a
/// whole store of earth leaves, without a world. Every leaf is prepared as the collision source does, and its cows and street
/// furniture are held against the carriageways, junction cores and crosswalks of the leaf and of those next to it:
/// the clutter piece by piece, each cow over an hour of its walk. Each find is printed with its latitude and longitude (the first
/// 40 of a kind; all of them to <c>--strayrows</c>, with every piece and herd placed). Lamps and street trees are counted beside, not judged.
/// <para>
/// <c>--strayold</c> gives the counts from before the fixes: the clutter placed without asking the road as drawn, the herds planned on
/// the LV95 tiles over the leaves, read from <c>--strayland</c>'s chunks and generated where it has none.
/// </para>
/// Prints a RESULT line and exits 0, or 1 when a cow or a piece stands on the road.
/// </summary>
public static class StrayCheck
{
    public static bool Requested => CmdArgs.Has("--straycheck");

    private sealed record Row(string Kind, string Where, GlobalPos At, string Road = "");

    public static int Run()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string dir = CmdArgs.Value("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube";
        bool old = CmdArgs.Has("--strayold");
        StreetClutterPlan.OnRoadToo |= old;
        var store = LeafStore.Open(dir, kept: 48);
        var judge = new Judge(store);
        var rows = new ConcurrentBag<Row>();
        var counts = new ConcurrentDictionary<string, int>();
        void Count(string what, int n = 1) => counts.AddOrUpdate(what, n, (_, was) => was + n);
        // every land cell given its herd, so a count of open land is no draw of lots (before and after draw different ones)
        float share = CmdArgs.Has("--strayallland") ? 1f : HerdPlan.LandShare;
        int failed = 0;
        // neighbours together, so the leaves kept are the ones asked for
        var keys = store.Keys.OrderBy(k => k.Face).ThenBy(k => k.X >> 2).ThenBy(k => k.Y >> 2).ThenBy(k => k.X).ThenBy(k => k.Y).ToList();
        if (CmdArgs.Value("--strayat")?.Split(',') is [var la, var lo, var ra]) keys = Around(keys, Num(la), Num(lo), Num(ra));
        var all = keys;
        keys = Part(keys);
        int workers = Math.Clamp(System.Environment.ProcessorCount / 4, 1, 4);

        Parallel.ForEach(Partitioner.Create(keys, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = workers }, key =>
        {
            try
            {
                if (store.Get(key) is not { Heights: not null } content) return;
                Count("leaves");
                var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, drawn: false, neighbours: k => store.Get(k)).Stand;
                foreach (var it in stand.Clutter ?? [])
                {
                    Count("pieces");
                    Count($"[{it.Kind}]");
                    Add("piece", it.Kind.ToString(), it.Foot);
                    var piece = it;
                    // a corral's racks stand in their bay, on the street by design (#2374)
                    if (it.Kind == ClutterKind.BikeRack && stand.Roads!.Parking.Any(b => b.Kind == ParkingBayKind.Bicycle
                        && (b.X - piece.Foot.X) * (b.X - piece.Foot.X) + (b.Z - piece.Foot.Z) * (b.Z - piece.Foot.Z) < 9)) { Count("corral racks"); continue; }
                    if (StreetClutter.Touches(it, (x, z) => judge.OnRoad(GlobalPos.OfTile(stand.Id, x, piece.Foot.Y, z)))) Add("road", it.Kind.ToString(), it.Foot);
                    else if (it.Kind != ClutterKind.Bollard
                        && StreetClutter.Touches(it, (x, z) => judge.OnCrosswalk(GlobalPos.OfTile(stand.Id, x, piece.Foot.Y, z)))) Add("crosswalk", it.Kind.ToString(), it.Foot);
                    if (it.Kind == ClutterKind.Robidog && !StreetLightPlan.Swiss(content.Profile)) Count("Robidogs abroad");
                }
                foreach (var l in stand.StreetLights ?? [])
                {
                    Count("lamps");
                    if (judge.OnRoad(GlobalPos.OfTile(stand.Id, l.Foot.X, l.Foot.Y, l.Foot.Z))) Add("lamp on road", "lamp", l.Foot);
                }
                foreach (var t in stand.StreetTrees ?? [])
                {
                    Count("street trees");
                    var foot = new Vector3(t.X, 0, t.Z);
                    if (judge.OnRoad(GlobalPos.OfTile(stand.Id, t.X, 0, t.Z))) Add("tree on road", "tree", foot);
                }
                if (!old && share == 1f) Count("herds before the ground rules", LeafHerds.For(content, stand, share, rules: false).Count);
                if (!old)
                    foreach (var herd in LeafHerds.For(content, stand, share))
                    {
                        // where the herds stand: which settlement class, and whether the field data or the open cover put them there
                        var (_, _, he, hn, _, _, _, _) = herd;
                        var at = GlobalPos.FromLv95(he, hn, 0);
                        var here = at.InTile(stand.Id);
                        var cls = stand.Buildings is { Buildings.Count: > 0 } houses ? SettlementMap.For(houses, stand.Id).At((float)here.X, (float)here.Z) : SettlementClass.OpenCountry;
                        Count($"herds in {cls}");
                        Count(content.Fields is { Count: > 0 } ? "herds on fields" : "herds on open cover");
                        rows.Add(new Row("herd", $"{herd.Count}", at, cls.ToString()));
                        Walk(herd);
                    }

                void Add(string how, string what, Vector3 foot) =>
                    rows.Add(new Row(how, what, GlobalPos.OfTile(stand.Id, foot.X, foot.Y, foot.Z), ClassAt(stand.Roads!, foot.X, foot.Z)));
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failed) <= 5) GD.Print($"[straycheck] {key}: {e.Message}");
            }
        });
        if (old) OldHerds();

        // every fifth second of an hour, so its walks between spots too; a cow counts once, where it first strayed
        void Walk(Herd herd)
        {
            Count("herds");
            var (_, _, he, hn, _, _, _, _) = herd;
            var anchor = GlobalPos.FromLv95(he, hn, 0);
            for (int i = 0; i < herd.Count; i++)
            {
                Count("cows");
                bool road = false, still = false;
                for (int t = 0; t < 3600 && !road; t += 5)
                {
                    var p = CowMotion.At(herd, i, t);
                    // before, a cow was drawn by its bare offsets in the world's axes, wherever the grid pointed
                    var at = old ? anchor.Moved(p.Offset.X, p.Offset.Y) : GlobalPos.FromLv95(he + p.Offset.X, hn + p.Offset.Y, 0);
                    if (judge.OnRoad(at)) { road = true; rows.Add(new Row("cow on road", "cow", at)); }
                    if (t == 0 && road) still = true;
                }
                if (still) Count("cows on the road at one moment");
            }
        }

        // the herds as the farm's LV95 tiles gave them, wherever such a tile's place lies on a leaf
        void OldHerds()
        {
            IChunkSource inner = CmdArgs.Value("--strayland") is { } land ? new LocalChunkSource(land) : EmptyChunkSource.Instance;
            var fill = new FallbackChunkSource(inner, new ProceduralWorld(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N), SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N);
            fill.SetReal(System.Threading.Tasks.Task.Run(() => inner.LoadManifestAsync()).Result.Tiles.Select(t => t.Id));
            var source = fill.Cached(128L * 1024 * 1024);
            var tiles = new HashSet<TileId>();
            foreach (var key in all)
                foreach (var (x, z) in (ReadOnlySpan<(double, double)>)[(0, 0), (280, 280), (-280, 280), (280, -280), (-280, -280)])
                    tiles.Add(GlobalPos.OfTile(LeafStandIn.Id(key), x + LeafStandIn.Offset, 0, z + LeafStandIn.Offset).Tile);
            foreach (var id in tiles) fill.Reach(id);
            // only herds on the leaves counted here, so before and after are of the same ground
            var counted = all.ToHashSet();
            var order = Part(tiles.Order(Comparer<TileId>.Create((a, b) => (a.ToString()).CompareTo(b.ToString()))).ToList());
            Parallel.ForEach(Partitioner.Create(order, EnumerablePartitionerOptions.NoBuffering), new ParallelOptions { MaxDegreeOfParallelism = workers }, id =>
            {
                try
                {
                    var cover = source.LoadCoverAsync(id).Result;
                    if (cover == null) return;
                    Count(fill.Covers(id) ? "LV95 tiles generated" : "LV95 tiles read");
                    var grid = source.LoadChunkAsync(id).Result;
                    foreach (var herd in HerdPlan.FromLand(id, cover, source.LoadBuildingsAsync(id).Result, source.LoadRoadsAsync(id).Result, grid is { Stride: 1 } ? grid : null, share: share))
                        if (counted.Contains(CubeKey.FromEcef(GlobalPos.FromLv95(herd.E, herd.N, 0).Ecef, LeafFrames.LeafLevel))) Walk(herd);
                }
                catch (Exception e)
                {
                    if (Interlocked.Increment(ref failed) <= 5) GD.Print($"[straycheck] {id}: {e.Message}");
                }
            });
        }

        foreach (var kind in rows.Where(r => r.Kind is not ("herd" or "piece")).GroupBy(r => r.Kind).OrderBy(g => g.Key))
        {
            GD.Print($"[straycheck] {kind.Key}: {kind.Count()} ({string.Join(", ", kind.GroupBy(r => r.Where).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}"))})");
            foreach (var r in kind.OrderBy(Line).Take(40)) GD.Print($"[straycheck]   {Line(r)}");
        }
        if (CmdArgs.Value("--strayrows") is { } file) System.IO.File.WriteAllLines(file, rows.OrderBy(r => r.Kind).ThenBy(Line).Select(r => $"{r.Kind};{Line(r)};{r.Road}"));
        GD.Print($"[straycheck] {dir}{(old ? " (as before)" : "")}: " + string.Join(", ", counts.OrderBy(c => c.Key).Select(c => $"{c.Value} {c.Key}")) + $", {failed} failed, {clock.Elapsed.TotalSeconds:F0} s");
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[straycheck] clutter planned in {(StreetClutterPlan.Time ? $"{Ms(StreetClutterPlan.BestBefore):F1} ms a leaf before, {Ms(StreetClutterPlan.BestAfter):F1} after, the best of {StreetClutterPlan.Rounds} each; " : "")}{System.Diagnostics.Stopwatch.GetElapsedTime(0, StreetClutterPlan.Spent).TotalMilliseconds / Math.Max(1, counts.GetValueOrDefault("leaves")):F1} ms a leaf"));
        int cowsOn = rows.Count(r => r.Kind == "cow on road"), piecesOn = rows.Count(r => r.Kind is "road" or "crosswalk");
        bool ok = cowsOn == 0 && piecesOn == 0 && failed == 0 && counts.GetValueOrDefault("leaves") > 0;
        GD.Print($"[straycheck] RESULT {(ok ? "PASS" : "FAIL")} {cowsOn} cow(s) of {counts.GetValueOrDefault("cows")} and {piecesOn} piece(s) of {counts.GetValueOrDefault("pieces")} on the road");
        return ok ? 0 : 1;
    }

    /// <summary><c>--straypart i/n</c>: the i-th (from 1) of n stretches, so a store is counted in runs that stay small.</summary>
    private static List<T> Part<T>(List<T> all)
    {
        if (CmdArgs.Value("--straypart")?.Split('/') is not [var a, var b]) return all;
        int i = int.Parse(a, CultureInfo.InvariantCulture), n = int.Parse(b, CultureInfo.InvariantCulture);
        return all.GetRange(all.Count * (i - 1) / n, all.Count * i / n - all.Count * (i - 1) / n);
    }

    private static double Ms(long ticks) => System.Diagnostics.Stopwatch.GetElapsedTime(0, ticks).TotalMilliseconds / Math.Max(1, StreetClutterPlan.TimedTiles);

    private static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary><c>--strayat</c>: the leaves whose middle is within <paramref name="metres"/> of a place.</summary>
    private static List<CubeKey> Around(List<CubeKey> all, double lat, double lon, double metres) => all.FindAll(k =>
    {
        var g = GlobalPos.OfTile(LeafStandIn.Id(k), LeafStandIn.Offset, 0, LeafStandIn.Offset).Geodetic;
        double north = (g.LatDeg - lat) * 111_200, east = (g.LonDeg - lon) * 111_200 * Math.Cos(lat * Math.PI / 180);
        return Math.Sqrt(north * north + east * east) <= metres;
    });

    /// <summary>The class of the road whose middle line runs nearest: which street a piece stands on.</summary>
    private static string ClassAt(RoadTile roads, float x, float z)
    {
        float best = float.MaxValue;
        var name = "";
        foreach (var s in roads.Segments)
        {
            if (s.Class is RoadClass.Path or RoadClass.Railway or >= RoadClass.Unknown || (s.Flags & RoadFlags.Tunnel) != 0) continue;
            for (int i = 0; i + 5 < s.Points.Length; i += 3)
            {
                var near = Geometry2D.GetClosestPointToSegment(new Vector2(x, z), new Vector2(s.Points[i], s.Points[i + 2]), new Vector2(s.Points[i + 3], s.Points[i + 5]));
                float d = near.DistanceSquaredTo(new Vector2(x, z));
                if (d < best) (best, name) = (d, s.Class.ToString());
            }
        }
        return name;
    }

    private static string Line(Row r)
    {
        var g = r.At.Geodetic;
        return string.Create(CultureInfo.InvariantCulture, $"{r.Where} {g.LatDeg:F6},{g.LonDeg:F6}");
    }

    /// <summary>The roads of a store's leaves, asked at a place on the Earth: its own leaf's, and the next one's near an edge.</summary>
    private sealed class Judge(LeafStore store)
    {
        private readonly ConcurrentDictionary<CubeKey, Lazy<RoadSurfaces?>> _roads = new();

        public bool OnRoad(GlobalPos at) => Any(at, (s, x, z) => s.OnRoad(x, z));
        public bool OnCrosswalk(GlobalPos at) => Any(at, (s, x, z) => s.OnCrosswalk((float)x, (float)z));

        private bool Any(GlobalPos at, Func<RoadSurfaces, double, double, bool> on)
        {
            var own = CubeKey.FromEcef(at.Ecef, LeafFrames.LeafLevel);
            if (Of(own) is { } s && at.InTile(LeafStandIn.Id(own)) is var p && on(s, p.X, p.Z)) return true;
            foreach (var (e, n) in (ReadOnlySpan<(double, double)>)[(15, 15), (-15, 15), (15, -15), (-15, -15)])
            {
                var next = CubeKey.FromEcef(at.Moved(e, n).Ecef, LeafFrames.LeafLevel);
                if (next != own && Of(next) is { } r && at.InTile(LeafStandIn.Id(next)) is var q && on(r, q.X, q.Z)) return true;
            }
            return false;
        }

        private RoadSurfaces? Of(CubeKey key) => _roads.GetOrAdd(key, k => new Lazy<RoadSurfaces?>(() =>
            store.Get(k)?.Roads is { Segments.Count: > 0 } r ? new RoadSurfaces(LeafStandIn.Roads(r, LeafStandIn.Id(k))) : null)).Value;
    }
}
