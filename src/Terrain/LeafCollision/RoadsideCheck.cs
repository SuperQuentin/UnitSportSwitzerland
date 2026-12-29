using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using UnitSport.Vehicles;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// <c>--roadsidecheck [--leaves dir] [--roadsidepart i/n | --roadsidekeys x_y,x_y]</c> (#3357): what the yards and the village dressing put beside the roads,
/// over a store of earth leaves, without a world: parked vehicles and pallets, fences, garden paths and drives. Counted twice, by the
/// segments' width alone as before (<see cref="RoadSurfaces.WidthOnly"/>) and by the road as built, each with how many stand on a
/// carriageway or a junction, and what each plan costs a leaf (the best of three). A drive meets the road at its end, so it is
/// judged by its middle. Prints a RESULT line; fails when a vehicle, a pallet or a fence is left on the road.
/// </summary>
public static class RoadsideCheck
{
    public static bool Requested => CmdArgs.Has("--roadsidecheck");

    private const int Rounds = 3;

    public static int Run()
    {
        var clock = Stopwatch.StartNew();
        string dir = CmdArgs.Value("--leaves") ?? "D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube";
        var store = LeafStore.Open(dir, kept: 48);
        var keys = store.Keys.OrderBy(k => k.Face).ThenBy(k => k.X >> 2).ThenBy(k => k.Y >> 2).ThenBy(k => k.X).ThenBy(k => k.Y).ToList();
        if (CmdArgs.Value("--roadsidepart")?.Split('/') is [var a, var b])
        {
            int i = int.Parse(a, CultureInfo.InvariantCulture), n = int.Parse(b, CultureInfo.InvariantCulture);
            keys = keys.GetRange(keys.Count * (i - 1) / n, keys.Count * i / n - keys.Count * (i - 1) / n);
        }
        if (CmdArgs.Value("--roadsidekeys")?.Split(',') is { } only) keys = keys.Where(k => only.Any(o => k.ToString().EndsWith("/" + o, StringComparison.Ordinal))).ToList();
        // one worker: the two ways share a switch, and the times are one leaf's
        var counts = new SortedDictionary<string, int[]>();
        double[] yardMs = new double[2], dressMs = new double[2];
        double indexMs = 0;
        int yards = 0, dressed = 0, failed = 0, first = 0, builds = 0, most = 0;
        var prepared = new LeafCollisionSource(store.Get) { Drawn = false };
        var source = new StandInChunkSource(EmptyChunkSource.Instance, k => prepared.Prepared(k)?.Stand, store.Get);
        foreach (var key in keys)
        {
            try
            {
                if (store.Get(key) is not { Heights: not null, Buildings.Buildings.Count: > 0, Roads.Segments.Count: > 0 } content) continue;
                // as the game has it: the leaf prepared, then the yards' road tile through the chunk source
                int built = RoadSurfaces.Built;
                if (prepared.Prepared(key) is not { Stand: { Buildings: { } tile } stand } held) continue;
                prepared.Pin(held);   // as the leaves in the game: the cache may drop it otherwise, and prepare it again for the chunk source
                if (System.Threading.Tasks.Task.Run(() => source.LoadRoadsAsync(stand.Id)).GetAwaiter().GetResult() is not { } roads) continue;
                var judge = new RoadSurfaces(roads, islands: false);
                bool site = SiteYards.HasSite(tile);
                var fronts = site ? SiteYards.Fronts(tile, roads, stand.Grid) : null;
                if (site) yards++;
                dressed++;
                // what the first to ask of a leaf pays, whoever it is
                indexMs += Best(() => new RoadSurfaces(roads));
                // the clutter asks with the stand's roads as the leaf is prepared, the yards with the source's: one index, the same object
                if (stand.Roads is { } own) RoadSurfaces.Of(own);
                RoadSurfaces.Of(roads);
                for (int mode = 0; mode < 2; mode++)
                {
                    RoadSurfaces.WidthOnly = mode == 0;
                    if (fronts != null)
                    {
                        List<(string What, Vector2 At, float Radius)> put = [];
                        yardMs[mode] += Best(() => put = Yard(stand.Id, tile, roads, fronts));
                        foreach (var (what, at, _) in put) Add(what, mode, judge.OnRoad(at.X, at.Y), at);
                    }
                    List<DressItem> items = [];
                    dressMs[mode] += Best(() => items = VillageBuilder.Plan(stand.Id, tile, roads, stand.Grid, stand.Doors ?? [], out _));
                    foreach (var it in items)
                    {
                        string? what = it.Kind switch
                        {
                            DressKind.Hedge or DressKind.PicketFence or DressKind.RailFence or DressKind.StoneWall or DressKind.WallFence => "fence",
                            DressKind.Drive => "path or drive",
                            DressKind.GatePosts or DressKind.Letterbox => "gate or letterbox",
                            _ => null,
                        };
                        if (what == null) continue;
                        var along = new Vector2(MathF.Cos(it.Yaw), -MathF.Sin(it.Yaw)) * (what == "fence" ? it.Length * 0.4f : 0);
                        Add(what, mode, judge.OnRoad(it.At.X, it.At.Y) || judge.OnRoad(it.At.X + along.X, it.At.Y + along.Y)
                            || judge.OnRoad(it.At.X - along.X, it.At.Y - along.Y), it.At, () => $", {it.Length:F1} m long, {Why(roads, it.At)}");
                    }
                }
                most = Math.Max(most, RoadSurfaces.Built - built);
                builds += RoadSurfaces.Built - built;

                void Add(string what, int mode, bool on, Vector2 at, Func<string>? why = null)
                {
                    if (!counts.TryGetValue(what, out var c)) counts[what] = c = new int[4];
                    c[mode * 2]++;
                    if (!on) return;
                    c[mode * 2 + 1]++;
                    if (mode == 0 ? first++ >= 20 : c[3] > 20) return;
                    var g = GlobalPos.OfTile(stand.Id, at.X, 0, at.Y).Geodetic;
                    GD.Print(string.Create(CultureInfo.InvariantCulture, $"[roadside] {(mode == 0 ? "before" : "still")}: {what} on the road at {g.LatDeg:F6},{g.LonDeg:F6} ({key})") + (mode == 0 ? null : why?.Invoke()));
                }
            }
            catch (Exception e)
            {
                if (failed++ < 5) GD.Print($"[roadside] {key}: {e}");
            }
            finally
            {
                RoadSurfaces.WidthOnly = false;
                prepared.Unpin(key);
            }
        }
        foreach (var (what, c) in counts)
            GD.Print($"[roadside] {what}: before {c[0]}, {c[1]} on the road; now {c[2]}, {c[3]} on the road");
        GD.Print(string.Create(CultureInfo.InvariantCulture, $"[roadside] {dressed} leaves, {yards} with a yard: yard {yardMs[0] / Math.Max(1, yards):F2} -> {yardMs[1] / Math.Max(1, yards):F2} ms a leaf with one, dressing {dressMs[0] / Math.Max(1, dressed):F2} -> {dressMs[1] / Math.Max(1, dressed):F2} ms a leaf, the shared index {indexMs / Math.Max(1, dressed):F2} ms, built {builds} times for {dressed} leaves, {most} at most; {failed} failed, {clock.Elapsed.TotalSeconds:F0} s"));
        int left = counts.Where(c => c.Key is not ("path or drive" or "gate or letterbox")).Sum(c => c.Value[3]);
        bool ok = left == 0 && failed == 0 && dressed > 0;
        GD.Print($"[roadside] RESULT {(ok ? "PASS" : "FAIL")} {left} vehicle(s), pallet(s) and fence(s) on the road");
        return ok ? 0 : 1;
    }

    /// <summary>A leaf's yard vehicles and pallets as <c>DormantVehicles</c> keeps them.</summary>
    private static List<(string, Vector2, float)> Yard(TileId id, BuildingTile tile, RoadTile roads, List<SiteFront> fronts)
    {
        var map = Interiors.BuildingTypes.For(tile);
        var slots = new List<VehicleSlot>();
        DormantSlots.ForSite(id, fronts.Select(f => f.Yard).ToList(), DormantVehicles.ParkedKinds, YardFleet.Heavies, YardFleet.Trailers,
            (int)RideKind.Trailer, YardFleet.Accepts, slots);
        var kept = new List<(string, Vector2, float)>();
        foreach (var s in slots)
        {
            var (x, z) = id.Local(s.E, s.N);
            var at = new Vector2((float)x, (float)z);
            float radius = s.Train != 0 || s.KindId >= HeavyCatalog.First ? 3.2f : 1.6f;
            if (!SiteYards.Blocked(tile, roads, map, at, radius)) kept.Add(("yard vehicle", at, radius));
        }
        foreach (var p in SiteYards.Pallets(tile, roads, null, fronts))
        {
            var (x, z) = id.Local(p.E, p.N);
            kept.Add(("pallet", new Vector2((float)x, (float)z), 0.9f));
        }
        return kept;
    }

    /// <summary>What a place on the road lies on: the nearest car road, as wide as it says it is, and the junction surfaces over it.</summary>
    private static string Why(RoadTile roads, Vector2 at)
    {
        float best = float.MaxValue;
        string road = "no car road";
        var transitions = SegmentSections.TransitionsOf(roads);
        for (int si = 0; si < roads.Segments.Count; si++)
        {
            var s = roads.Segments[si];
            if (!UnitSport.Tools.RoadGen.Junctions.PriorityPlanner.IsCarRoad(s.Class)) continue;
            for (int k = 0; k + 1 < s.PointCount; k++)
            {
                Vector2 a = new(s.Points[k * 3], s.Points[k * 3 + 2]), b = new(s.Points[k * 3 + 3], s.Points[k * 3 + 5]);
                float d = Geometry2D.GetClosestPointToSegment(at, a, b).DistanceTo(at);
                if (d >= best) continue;
                best = d;
                road = string.Create(CultureInfo.InvariantCulture, $"{d:F1} m from the line of a {s.Class} {s.Width:F1} m wide ({s.Flags}{(transitions[si] != null ? ", in transition" : "")})");
            }
        }
        foreach (var j in roads.Junctions)
            for (int k = 0; k + 2 < j.Indices.Length; k += 3)
            {
                Vector2 V(int i) => new(j.Vertices[j.Indices[i] * 3], j.Vertices[j.Indices[i] * 3 + 2]);
                if (Geometry2D.PointIsInsideTriangle(at, V(k), V(k + 1), V(k + 2))) return road + $", on a junction's surface ({j.Class}, layer {j.Layer})";
            }
        return road;
    }

    private static double Best(Action run)
    {
        double best = double.MaxValue;
        for (int r = 0; r < Rounds; r++)
        {
            long t0 = Stopwatch.GetTimestamp();
            run();
            best = Math.Min(best, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
        }
        return best;
    }
}
