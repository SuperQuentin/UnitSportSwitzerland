using System.Collections.Concurrent;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>
/// <c>godot --headless --path . -- --villagesurvey --chunks D:/.../terrain_chunks [--tiles E,N;E,N...] [--villagedump]</c> (#2267): the village
/// dressing on real tiles. Plans every building tile in the directory (or the listed ones) as a tile build does, and prints the
/// settlement each tile's buildings fall in, the pieces by kind, the region, and what planning and drawing cost (footprints, plan,
/// mesh and faces), per tile and in all; <c>--villagedump</c> also prints where the fountains, bales and tractors are. Real data only: in no tier. Prints a RESULT line.
/// </summary>
public static class VillageSurvey
{
    public static bool Requested => CmdArgs.Has("--villagesurvey");

    public static int Run()
    {
        string dir = CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks";
        var src = new LocalChunkSource(dir);
        var ids = new List<TileId>();
        if (CmdArgs.Value(CmdArgs.All, "--tiles") is { } listed)
        {
            foreach (var t in listed.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = t.Split(',');
                ids.Add(new TileId(int.Parse(p[0]), int.Parse(p[1])));
            }
        }
        else
            foreach (var f in System.IO.Directory.GetFiles(dir, "buildings_*.bldg"))
            {
                var parts = System.IO.Path.GetFileNameWithoutExtension(f).Split('_');
                if (parts.Length == 3 && int.TryParse(parts[1], out int e) && int.TryParse(parts[2], out int n)) ids.Add(new TileId(e, n));
            }
        GD.Print($"[villagesurvey] {ids.Count} building tiles in {dir}");
        if (VillageBench.Requested) return VillageBench.Run(src, ids);

        var rows = new ConcurrentBag<(TileId Id, string Canton, DressRegion Region, int Open, int Village, int Town, int Items, Dictionary<DressKind, int> Kinds,
            double PlanMs, double DrawMs, int Vertices, int Faces)>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(ids, new ParallelOptions { MaxDegreeOfParallelism = 4 }, id =>
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            if (tile == null || tile.Buildings.Count == 0) return;
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            if (grid == null) return;
            var centres = tile.Buildings.Select(VillagePlan.Centre).ToList();
            var map = SettlementMap.For(tile, id);
            int open = 0, village = 0, town = 0;
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                if (tile.Buildings[i].Kind is BuildingKind.Annex or BuildingKind.Garage) continue;
                switch (VillageSense.Of(map, centres[i])) { case Settlement.Open: open++; break; case Settlement.Village: village++; break; default: town++; break; }
            }
            // the doors are the chunk build's own (computed for its buildings anyway): not the dressing's cost
            var doors = Interiors.DoorWarden.Openable(tile, Interiors.BuildingFootprint.ComputeDoors(tile, roads, grid));
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var items = VillageBuilder.Plan(id, tile, roads, grid, doors, out string? canton);
            var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            // drawn on the tile's ground, as the chunk build draws it (#2570: paths and steps follow it)
            var g = new VillagePieces.Geo { Ground = p => { var (e, n) = id.Global(p.X, p.Y); return (float)grid.SampleMeshHeight(e, n); } };
            foreach (var it in items) VillagePieces.Emit(g, it, canton);
            var t2 = System.Diagnostics.Stopwatch.GetTimestamp();
            // the landmarks of a listed tile, for a camera: the church squares, the farms and their tractors
            if (CmdArgs.Has("--villagedump"))
                foreach (var it in items.Where(i => i.Kind is DressKind.Fountain or DressKind.HayBales or DressKind.Tractor or DressKind.GatePosts or DressKind.Woodpile or DressKind.VegetablePatch or DressKind.LaundryLine or DressKind.Flag or DressKind.Linden or DressKind.Bench or DressKind.FacadeFlag or DressKind.Flagpole or DressKind.Steps or DressKind.RetainingWall or DressKind.Drive
                    or DressKind.Hedge or DressKind.PicketFence or DressKind.RailFence or DressKind.StoneWall or DressKind.WallFence))
                {
                    var (e, n) = id.Global(it.At.X, it.At.Y);
                    GD.Print($"[villagesurvey] {id} {it.Kind} at {e:F0},{n:F0} ground {it.Y:F1} yaw {Mathf.RadToDeg(it.Yaw):F0} length {it.Length:F1} variant {it.Variant}");
                }
            // every door's place, for a door way's check (#2570)
            if (CmdArgs.Has("--villagedump"))
                foreach (var d in doors.Where(d => d.Width > 0))
                {
                    var (e, n) = id.Global(d.Position.X, d.Position.Z);
                    GD.Print($"[villagesurvey] {id} Door of #{d.Index} at {e:F1},{n:F1} out {Mathf.RadToDeg(Mathf.Atan2(d.Outward.X, d.Outward.Z)):F0} slot {d.Slot} "
                        + $"vehicle {d.Vehicle} {VillageSense.Of(map, new Vector2(d.Position.X, d.Position.Z))}");
                }
            // the overhead layer's other half, drawn by the client (#2278): the shop fronts' projecting signs, and the doors' places
            if (CmdArgs.Has("--villagedump") || ids.Count <= 40)
            {
                var signs = doors.Where(Interiors.ShopDress.Has).Select(d => Interiors.ShopDress.SignOf(d, Interiors.ShopDress.Seed(d))).ToList();
                var places = doors.Where(d => d.Slot == 0 && d.Width > 0).GroupBy(d => d.Place).OrderBy(p => p.Key).Select(p => $"{p.Count()} {p.Key}");
                if (CmdArgs.Has("--villagedump"))
                    foreach (var d in doors.Where(Interiors.ShopDress.Has))
                        if (Interiors.ShopDress.SignOf(d, Interiors.ShopDress.Seed(d)) is var sign && sign != Interiors.ShopDress.Projecting.None)
                        {
                            var (e, n) = id.Global(d.Position.X, d.Position.Z);
                            GD.Print($"[villagesurvey] {id} Sign{sign} at {e:F0},{n:F0} ground {d.Position.Y:F1} out {Mathf.RadToDeg(Mathf.Atan2(d.Outward.X, d.Outward.Z)):F0}");
                        }
                GD.Print($"[villagesurvey] {id} signs: {signs.Count(s => s == Interiors.ShopDress.Projecting.Board)} boards, "
                    + $"{signs.Count(s => s == Interiors.ShopDress.Projecting.LitBox)} lit boxes on {signs.Count} shop fronts; main doors {string.Join(", ", places)}");
            }
            double Ms(long a, long b) => (b - a) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            var region = VillageSense.RegionOf(canton, id, (float)grid.SampleMeshHeight(id.Centre.Item1, id.Centre.Item2));
            rows.Add((id, canton ?? "-", region, open, village, town, items.Count, items.GroupBy(i => i.Kind).ToDictionary(k => k.Key, k => k.Count()),
                Ms(t0, t1), Ms(t1, t2), g.Vertices.Count, g.Faces.Count / 3));
        });
        GD.Print($"[villagesurvey] planned in {sw.Elapsed.TotalSeconds:F1} s");

        var all = rows.OrderBy(r => r.Id.Lv95Box.West).ThenBy(r => r.Id.Lv95Box.South).ToList();
        foreach (var r in all.Where(r => r.Items > 0 || ids.Count <= 40))
            GD.Print($"[villagesurvey] {r.Id} {r.Canton} {r.Region}: buildings open {r.Open} village {r.Village} town {r.Town}; {r.Items} pieces ("
                + string.Join(", ", r.Kinds.OrderBy(k => k.Key).Select(k => $"{k.Value} {k.Key}")) + $"); plan {r.PlanMs:F1} ms, draw {r.DrawMs:F1} ms, "
                + $"{r.Vertices} vertices, {r.Faces} collision triangles");
        if (all.Count == 0) { GD.Print("RESULT villagesurvey FAIL no tiles"); return 1; }
        var kinds = all.SelectMany(r => r.Kinds).GroupBy(k => k.Key).OrderBy(g => g.Key).Select(g => $"{g.Sum(k => k.Value)} {g.Key}");
        GD.Print($"[villagesurvey] in all: {all.Sum(r => r.Items)} pieces on {all.Count(r => r.Items > 0)} of {all.Count} tiles: " + string.Join(", ", kinds));
        GD.Print($"[villagesurvey] per tile with pieces: plan {all.Where(r => r.Items > 0).DefaultIfEmpty().Average(r => r.PlanMs):F1} ms (worst {all.Max(r => r.PlanMs):F1}), "
            + $"draw {all.Where(r => r.Items > 0).DefaultIfEmpty().Average(r => r.DrawMs):F1} ms (worst {all.Max(r => r.DrawMs):F1}), vertices worst {all.Max(r => r.Vertices)}, "
            + $"collision triangles worst {all.Max(r => r.Faces)}");
        GD.Print($"RESULT villagesurvey PASS {all.Sum(r => r.Items)} pieces, {all.Count(r => r.Items > 0)} tiles");
        return 0;
    }
}
