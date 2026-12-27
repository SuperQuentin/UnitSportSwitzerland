using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --storeyfootbench N --chunks D:/.../terrain_chunks --tiles E,N;E,N...</c> (#2777): what the
/// storeys' foot on a slope costs a near tile's building mesh. Each listed tile is read as a peer reads it (its town blocks and
/// floor lift applied, its doors computed), then its building mesh at High detail over its ground built <c>N</c> times without
/// the foot (<see cref="BuildingMeshBuilder.StoreyFootOff"/>) and <c>N</c> times with it, the sides alternating; the best of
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
            for (int r = 0; r < reps * 2; r++)
            {
                bool with = r % 2 == 1;
                BuildingMeshBuilder.StoreyFootOff = !with;
                BuildingMeshBuilder.FootTicks = 0;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var mesh = BuildingMeshBuilder.Build(tile, doors, Styles.MeshDetail.High, grid, 1);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (with) own = Math.Min(own, BuildingMeshBuilder.FootTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                if (with) { on = Math.Min(on, ms); vOn = mesh?.Vertices.Length ?? 0; }
                else { off = Math.Min(off, ms); vOff = mesh?.Vertices.Length ?? 0; }
            }
            GD.Print($"[storeyfootbench] {id}: {tile.Buildings.Count} buildings; mesh {off:F1} -> {on:F1} ms ({(on / off - 1) * 100:+0.0;-0.0}%),"
                + $" the foot's own {own:F1} ms ({own / on * 100:F1}% of the build),"
                + $" {vOff} -> {vOn} vertices");
            ownSum += own;
            offSum += off; onSum += on; offVerts += vOff; onVerts += vOn;
        }
        BuildingMeshBuilder.StoreyFootOff = false;
        GD.Print($"[storeyfootbench] {ids.Count} tiles: mesh {offSum:F1} -> {onSum:F1} ms, the foot's own {ownSum:F1} ms ({(onSum > 0 ? ownSum / onSum * 100 : 0):F1}%)"
            + $" ({(offSum > 0 ? (onSum / offSum - 1) * 100 : 0):+0.0;-0.0}%), {offVerts} -> {onVerts} vertices");
        GD.Print("RESULT storeyfootbench PASS");
        return 0;
    }
}
