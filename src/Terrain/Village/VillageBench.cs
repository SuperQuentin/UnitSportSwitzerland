using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>
/// <c>godot --headless --path . -- --villagesurvey --villagebench N --chunks D:/.../terrain_chunks --tiles E,N;E,N...</c> (#2405): what a
/// near tile's building stage costs with the mountain villages (S11, #2283) on and off (<see cref="RegionalLooks.MountainOff"/>), in
/// one process on one thread, so other work on the machine weighs on both sides alike. Each listed tile is read afresh for each side
/// (nothing cached across), then its doors, the village plan, the plan drawn, and the building mesh at High detail are each timed
/// <c>N</c> times; the best of each is kept. Sides alternate off, on, off, on. Real data only: in no tier. Prints a RESULT line.
/// </summary>
public static class VillageBench
{
    public static bool Requested => CmdArgs.Has("--villagebench");

    public static int Run(LocalChunkSource src, List<TileId> ids)
    {
        int reps = Math.Max(1, (int)(CmdArgs.Double("--villagebench") ?? 5));
        string[] parts = ["doors", "plan", "draw", "bldg"];
        // per side (0 off, 1 on), per part: the best time of each round summed over the tiles
        var sums = new double[2, parts.Length];
        int rounds = 0;
        for (int round = 0; round < 4; round++)
        {
            bool on = round % 2 == 1;
            RegionalLooks.MountainOff = !on;
            var total = new double[parts.Length];
            foreach (var id in ids)
            {
                var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
                var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
                var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
                if (tile == null || tile.Buildings.Count == 0 || grid == null) continue;
                var best = new double[parts.Length];
                Array.Fill(best, double.MaxValue);
                int items = 0, verts = 0;
                for (int r = 0; r < reps; r++)
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    var doors = Interiors.DoorWarden.Openable(tile, Interiors.BuildingFootprint.ComputeDoors(tile, roads, grid));
                    long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                    var plan = VillageBuilder.Plan(id, tile, roads, grid, doors, out string? canton);
                    long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                    // as a client tile build draws it: the mesh, then the collision faces on their own (VillageBuilder.Build)
                    var g = new VillagePieces.Geo { Collision = false };
                    var faces = new VillagePieces.Geo { Mesh = false };
                    foreach (var it in plan) VillagePieces.Emit(g, it, canton);
                    foreach (var it in plan) VillagePieces.Emit(faces, it, canton);
                    long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
                    var mesh = BuildingMeshBuilder.Build(tile, doors, Styles.MeshDetail.High, grid, 1);
                    long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
                    long[] t = [t0, t1, t2, t3, t4];
                    for (int p = 0; p < parts.Length; p++)
                        best[p] = Math.Min(best[p], (t[p + 1] - t[p]) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                    items = plan.Count;
                    verts = mesh?.Vertices.Length ?? 0;
                }
                GD.Print($"[villagebench] {(on ? "on " : "off")} {id} {tile.Buildings.Count} buildings, {items} pieces, {verts} building vertices: "
                    + string.Join(", ", parts.Select((p, i) => $"{p} {best[i]:F1}")) + " ms");
                for (int p = 0; p < parts.Length; p++) total[p] += best[p];
            }
            for (int p = 0; p < parts.Length; p++) sums[on ? 1 : 0, p] += total[p];
            rounds++;
            GD.Print($"[villagebench] round {round} {(on ? "on" : "off")}: " + string.Join(", ", parts.Select((p, i) => $"{p} {total[i]:F0}")) + $" ms over {ids.Count} tiles");
        }
        RegionalLooks.MountainOff = false;
        string Side(int s) => string.Join(", ", parts.Select((p, i) => $"{p} {sums[s, i] / (rounds / 2) / ids.Count:F1}")) + $" = {Enumerable.Range(0, parts.Length).Sum(i => sums[s, i]) / (rounds / 2) / ids.Count:F1}";
        GD.Print($"[villagebench] per tile, off: {Side(0)} ms");
        GD.Print($"[villagebench] per tile, on:  {Side(1)} ms");
        GD.Print("RESULT villagebench PASS");
        return 0;
    }
}
