using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --storeyfootbench N --chunks D:/.../terrain_chunks --tiles E,N;E,N...</c> (#2777): what the
/// dressed slope base costs a near tile's building mesh. Each listed tile is read as a peer reads it (its town blocks and
/// floor lift applied, its doors computed), then its building mesh at High detail over its ground built <c>N</c> times without
/// the dress (<see cref="BuildingMeshBuilder.StoreyFootOff"/>) and <c>N</c> times with it, the sides alternating; the best of
/// each is kept. Prints per tile the times and vertices, then the totals and a RESULT line. Real data only: in no tier.
/// </summary>
public static class StoreyFootBench
{
    public static bool Requested => CmdArgs.Has("--storeyfootbench");

    public static int Run()
    {
        string dir = CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks";
        int reps = Math.Max(1, (int)(CmdArgs.Double("--storeyfootbench") ?? 7));
        var src = new LocalChunkSource(dir);
        var ids = new List<TileId>();
        foreach (var t in (CmdArgs.Value(CmdArgs.All, "--tiles") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = t.Split(',');
            ids.Add(new TileId(int.Parse(p[0]), int.Parse(p[1])));
        }
        double offSum = 0, onSum = 0, ownSum = 0;
        long offVerts = 0, onVerts = 0;
        foreach (var id in ids)
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            if (tile == null || tile.Buildings.Count == 0 || grid == null) { GD.Print($"[storeyfootbench] {id}: no buildings or ground"); continue; }
            TownBlocks.Apply(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            var doors = Interiors.DoorWarden.Openable(tile, Interiors.BuildingFootprint.ComputeDoors(tile, roads, grid));
            double off = double.MaxValue, on = double.MaxValue, own = double.MaxValue;
            int vOff = 0, vOn = 0;
            int nb = tile.Buildings.Count;
            var bOff = new long[nb]; var bOn = new long[nb];
            Array.Fill(bOff, long.MaxValue); Array.Fill(bOn, long.MaxValue);
            long fOff = long.MaxValue, fOn = long.MaxValue;
            // --walkedline (#3238): only the ground line on the walked surface switched, the roads passed both ways; and what one
            // road blend costs when nothing shares it
            bool walked = Core.CmdArgs.Has("--walkedline");
            if (walked && roads != null)
            {
                double blendMs = double.MaxValue;
                for (int r = 0; r < reps; r++)
                {
                    long b0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    TerrainMeshBuilder.ComputeRoadBlend(roads);
                    blendMs = Math.Min(blendMs, (System.Diagnostics.Stopwatch.GetTimestamp() - b0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                }
                GD.Print($"[storeyfootbench] {id}: one road blend {blendMs:F1} ms (shared with the floor lift and the terrain when they hold the same road tile)");
            }
            for (int r = 0; r < reps * 2; r++)
            {
                bool with = r % 2 == 1;
                if (walked) BuildingMeshBuilder.WalkedLineOff = BuildingMeshBuilder.SpanOff = !with;
                else BuildingMeshBuilder.StoreyFootOff = !with;
                BuildingMeshBuilder.FootTicks = 0;
                BuildingMeshBuilder.FootingTicks = 0;
                BuildingMeshBuilder.BenchTicks = new long[nb];
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var mesh = BuildingMeshBuilder.Build(tile, doors, Styles.MeshDetail.High, grid, 1, roads: walked ? roads : null);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (with) own = Math.Min(own, BuildingMeshBuilder.FootTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                if (with) { on = Math.Min(on, ms); vOn = mesh?.Vertices.Length ?? 0; }
                else { off = Math.Min(off, ms); vOff = mesh?.Vertices.Length ?? 0; }
                var per = BuildingMeshBuilder.BenchTicks!;
                for (int i = 0; i < nb; i++) { if (with) bOn[i] = Math.Min(bOn[i], per[i]); else bOff[i] = Math.Min(bOff[i], per[i]); }
                if (with) fOn = Math.Min(fOn, BuildingMeshBuilder.FootingTicks); else fOff = Math.Min(fOff, BuildingMeshBuilder.FootingTicks);
            }
            BuildingMeshBuilder.BenchTicks = null;
            // where the time goes: the footings' pass and the buildings' pass, and the buildings that cost the most more
            double Ms(long t) => t * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long sOff = 0, sOn = 0;
            for (int i = 0; i < nb; i++) { sOff += bOff[i]; sOn += bOn[i]; }
            GD.Print($"[storeyfootbench] {id}: footings {Ms(fOff):F1} -> {Ms(fOn):F1} ms, buildings' pass (sum of each one's least) {Ms(sOff):F1} -> {Ms(sOn):F1} ms");
            var order = new List<int>();
            for (int i = 0; i < nb; i++) order.Add(i);
            order.Sort((x, y) => (bOn[y] - bOff[y]).CompareTo(bOn[x] - bOff[x]));
            for (int k = 0; k < Math.Min(6, nb); k++)
            {
                int i = order[k];
                var b = tile.Buildings[i];
                GD.Print($"[storeyfootbench]   #{i} {b.Kind} floors {b.Floors} {b.TriangleCount} tris {b.MaxY - b.MinY:F0} m tall lift {b.FloorLift:F1}: {Ms(bOff[i]):F2} -> {Ms(bOn[i]):F2} ms");
            }
            GD.Print($"[storeyfootbench] {id}: {tile.Buildings.Count} buildings; mesh {off:F1} -> {on:F1} ms ({(on / off - 1) * 100:+0.0;-0.0}%),"
                + $" the dress's own {own:F1} ms ({own / on * 100:F1}% of the build),"
                + $" {vOff} -> {vOn} vertices");
            ownSum += own;
            offSum += off; onSum += on; offVerts += vOff; onVerts += vOn;
        }
        BuildingMeshBuilder.StoreyFootOff = false;
        BuildingMeshBuilder.WalkedLineOff = BuildingMeshBuilder.SpanOff = false;
        GD.Print($"[storeyfootbench] {ids.Count} tiles: mesh {offSum:F1} -> {onSum:F1} ms, the dress's own {ownSum:F1} ms ({(onSum > 0 ? ownSum / onSum * 100 : 0):F1}%)"
            + $" ({(offSum > 0 ? (onSum / offSum - 1) * 100 : 0):+0.0;-0.0}%), {offVerts} -> {onVerts} vertices");
        GD.Print("RESULT storeyfootbench PASS");
        return 0;
    }
}
