using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --houserowbench N --chunks D:/.../terrain_chunks [--addresses DIR] --tiles E,N;E,N...</c> (#2711):
/// what the rows of houses cost a near tile's building mesh. Each listed tile is read as a peer reads it (its town blocks
/// applied), its doors computed, then its building mesh at High detail built <c>N</c> times without the rows and <c>N</c> times
/// with them (the rule on the tile's entrances included), the sides alternating; the best of each is kept. Prints per tile the
/// row solids, their houses and the split wall runs, the vertices and the times, then the totals and a RESULT line. Real data
/// only: in no tier.
/// </summary>
public static class HouseRowBench
{
    public static bool Requested => CmdArgs.Has("--houserowbench");

    public static int Run()
    {
        string dir = CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks";
        int reps = Math.Max(1, (int)(CmdArgs.Double("--houserowbench") ?? 7));
        var src = new LocalChunkSource(dir);
        var ids = new List<TileId>();
        foreach (var t in (CmdArgs.Value(CmdArgs.All, "--tiles") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = t.Split(',');
            ids.Add(new TileId(int.Parse(p[0]), int.Parse(p[1])));
        }
        double offSum = 0, onSum = 0;
        long offVerts = 0, onVerts = 0;
        int solids = 0, houses = 0;
        foreach (var id in ids)
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            if (tile == null || tile.Buildings.Count == 0 || grid == null) { GD.Print($"[houserowbench] {id}: no buildings or ground"); continue; }
            TownBlocks.Apply(tile, addresses);
            var doors = Interiors.DoorWarden.Openable(tile, Interiors.BuildingFootprint.ComputeDoors(tile, roads, grid));
            double off = double.MaxValue, on = double.MaxValue;
            int vOff = 0, vOn = 0;
            HouseRowRule.House[]?[]? rows = null;
            for (int r = 0; r < reps * 2; r++)
            {
                bool with = r % 2 == 1;
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                rows = with ? HouseRows.For(tile, addresses) : null;
                var mesh = BuildingMeshBuilder.Build(tile, doors, Styles.MeshDetail.High, grid, 1, rows);
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                if (with) { on = Math.Min(on, ms); vOn = mesh?.Vertices.Length ?? 0; }
                else { off = Math.Min(off, ms); vOff = mesh?.Vertices.Length ?? 0; }
            }
            int s = 0, h = 0;
            var listed = new List<string>();
            if (rows != null)
                for (int i = 0; i < rows.Length; i++)
                    if (rows[i] is { } row)
                    {
                        s++; h += row.Length;
                        if (listed.Count < 12)
                        {
                            var bb = tile.Buildings[i];
                            float cx = 0f, cz = 0f;
                            for (int k = 0; k + 2 < bb.Triangles.Length; k += 3) { cx += bb.Triangles[k]; cz += bb.Triangles[k + 2]; }
                            int nv = Math.Max(1, bb.Triangles.Length / 3);
                            listed.Add($"#{i} {row.Length} houses (egid {bb.Egid}, {bb.YearBuilt}, at {cx / nv:F0},{cz / nv:F0})");
                        }
                    }
            int v2 = 0, entrances = addresses?.Entrances.Length ?? 0;
            if (addresses != null) foreach (var e in addresses.Entrances) if (e.Class != EntranceClass.Unknown) v2++;
            GD.Print($"[houserowbench] {id}: {tile.Buildings.Count} buildings, {entrances} entrances ({v2} with a class), {s} row solids of {h} houses"
                + $"{(listed.Count > 0 ? ": " + string.Join("; ", listed) : "")}; mesh {off:F1} -> {on:F1} ms ({(on / off - 1) * 100:+0.0;-0.0}%),"
                + $" {vOff} -> {vOn} vertices ({(vOff > 0 ? (vOn / (double)vOff - 1) * 100 : 0):+0.0;-0.0}%)");
            offSum += off; onSum += on; offVerts += vOff; onVerts += vOn; solids += s; houses += h;
        }
        GD.Print($"[houserowbench] {ids.Count} tiles: {solids} row solids of {houses} houses; mesh {offSum:F1} -> {onSum:F1} ms"
            + $" ({(offSum > 0 ? (onSum / offSum - 1) * 100 : 0):+0.0;-0.0}%), {offVerts} -> {onVerts} vertices");
        GD.Print("RESULT houserowbench PASS");
        return 0;
    }
}
