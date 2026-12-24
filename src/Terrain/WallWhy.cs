using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --wallwhy E,N[,radius][,out.txt] --chunks D:/.../terrain_chunks</c> (#2385): what the
/// walls round a point carry into the facade shader, from the tile's mesh built as the game builds it (the floor lift, the
/// doors, <see cref="Styles.MeshDetail.High"/>). For each building with a wall facing the point within the radius (40 m):
/// its kind, cadastre floors and part, then per wall run facing the point its length, height, storey height and count
/// (UV2.x), flag (UV2.y) and whether its triangles get a window grid at all. A street wall with no windows shows which rule
/// blanked it. No window, no world.
/// </summary>
public static class WallWhy
{
    public static bool Requested => Array.Exists(OS.GetCmdlineUserArgs(), a => a.StartsWith("--wallwhy", StringComparison.Ordinal));

    public static int Run()
    {
        var arg = OS.GetCmdlineUserArgs().First(a => a.StartsWith("--wallwhy", StringComparison.Ordinal));
        var parts = (CmdArgs.Value("--wallwhy") ?? "").Split(',');
        double e = double.Parse(parts[0], CultureInfo.InvariantCulture), n = double.Parse(parts[1], CultureInfo.InvariantCulture);
        float radius = parts.Length > 2 && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : 40f;
        string outPath = parts.Length > 3 ? parts[3] : "test_output/wallwhy.txt";

        var src = new LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks");
        var id = TileId.FromLv95(e, n);
        var (px, pz) = id.Local(e, n);
        var point = new Vector2((float)px, (float)pz);
        var sb = new StringBuilder();
        sb.AppendLine($"walls round {e:F0},{n:F0} (tile {id}, local {px:F0},{pz:F0}), radius {radius:F0} m");
        var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
        if (tile == null) { sb.AppendLine("no buildings"); return Finish(sb, outPath, 1); }
        var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
        var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
        var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
        var others = addresses != null ? TownBlockRule.OtherEntrances(tile, addresses.Entrances) : null;
        var recorded = tile.Buildings.Select(b => b.Kind).ToArray();
        TownBlocks.Apply(tile, addresses);
        FloorLift.Apply(tile, grid, roads);
        var doors = BuildingFootprint.ComputeDoors(tile, roads, grid);
        var mesh = BuildingMeshBuilder.Build(tile, Styles.MeshDetail.High, doors, grid);
        if (mesh == null) { sb.AppendLine("no mesh"); return Finish(sb, outPath, 1); }
        var types = BuildingTypes.For(tile);
        // the walked ground (the terrain with the roads blended in, as the floor lift reads it)
        var walk = grid != null && grid.Stride == 1 ? new FloorLift.Walk(grid, roads != null ? TerrainMeshBuilder.ComputeRoadBlend(roads) : null) : null;

        // the solids come first in the mesh, building by building, each one's triangles in order
        int v = 0;
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            var b = tile.Buildings[bi];
            if (!BuildingMeshBuilder.Drawn(b)) continue;
            int first = v;
            v += b.TriangleCount * 3;
            if (v > mesh.Vertices.Length) { sb.AppendLine($"#{bi}: the mesh is shorter than the solids (a ruin?); stopped"); break; }
            // the wall triangles facing the point, grouped by what the shader gets
            var walls = new Dictionary<string, (float Area, float Near)>();
            var above = new List<float>();   // the walked ground over the floor, at the feet of the walls facing the point
            for (int t = 0; t < b.TriangleCount; t++)
            {
                int k = first + t * 3;
                Vector3 a = mesh.Vertices[k], c = mesh.Vertices[k + 1], d = mesh.Vertices[k + 2];
                var normal = (c - a).Cross(d - a);
                float area = normal.Length() * 0.5f;
                if (area < 0.05f) continue;
                var nh = new Vector2(normal.X, normal.Z);
                if (nh.Length() < 0.9f * normal.Length()) continue;   // a roof or a sloped face
                var centre = new Vector2(a.X + c.X + d.X, a.Z + c.Z + d.Z) / 3f;
                float dist = centre.DistanceTo(point);
                if (dist > radius) continue;
                // facing the point either way round: the winding is the TIN's, so take the side the point is on
                var uv = mesh.Uvs[k];
                var uv2 = mesh.Uv2s[k];
                float storey = mesh.Frames[k * 4 + 2];
                var tangent = new Vector2(mesh.Frames[k * 4], mesh.Frames[k * 4 + 1]);
                bool windowed = uv.Y >= 0f || mesh.Uvs[k + 1].Y >= 0f || mesh.Uvs[k + 2].Y >= 0f;
                string what = !windowed && storey <= 0f ? "no storeys (no window grid)"
                    : uv2.Y == BuildingMeshBuilder.BlankWallFlag ? "blank: a run too short for a window"
                    : uv2.Y == BuildingMeshBuilder.BlindGroundFlag ? "blind ground storey (a hall venue)"
                    : uv2.Y == BuildingMeshBuilder.GarageWallFlag ? "garage wall"
                    : uv2.Y >= 4f ? $"castle wall (flag {uv2.Y:F0})"
                    : $"windows: {uv2.X:F0} storeys of {storey:F2} m, flag {uv2.Y:F2}";
                string key = $"facing {Mathf.RadToDeg(Mathf.Atan2(-tangent.X, tangent.Y)):F0}°: {what}";
                // the base corners of this triangle: the walked ground there, over the ground floor
                if (walk != null)
                    foreach (var p in (ReadOnlySpan<Vector3>)[a, c, d])
                        if (Mathf.Abs(p.Y - b.MinY) < 0.05f && walk.Sample(p.X, p.Z) is var g && !float.IsNaN(g)) above.Add(g - b.FloorY);
                walls.TryGetValue(key, out var w);
                walls[key] = (w.Area + area, w.Area == 0f ? dist : Mathf.Min(w.Near, dist));
            }
            if (walls.Count == 0) continue;
            var (h, count) = BuildingMeshBuilder.Storeys(b);
            sb.AppendLine($"#{bi} {b.Kind}{(recorded[bi] != b.Kind ? $" (filed as {recorded[bi]})" : "")}, egid {b.Egid}, " +
                          $"{others?[bi] ?? 0} other buildings' entrances on it, {b.Floors} floors on record, {b.MaxY - b.MinY:F1} m solid, lift {b.FloorLift:F2} m, " +
                          $"part {types.PartOf(bi)}, type {types.TypeOf(bi)}, castle {types.CastleOf(bi) >= 0}, Storeys() {count} x {h:F2} m, place {RegionalLooks.PlaceOf(tile, b)}, " +
                          $"built {b.YearBuilt}, dress {TownBlocks.DressOf(b.YearBuilt, b.Kind, RegionalLooks.PlaceOf(tile, b))}");
            if (above.Count > 0)
            {
                above.Sort();
                sb.AppendLine($"    walked ground at those walls' feet, over the ground floor: min {above[0]:F2}, median {above[above.Count / 2]:F2}, " +
                              $"max {above[^1]:F2} m ({above.Count} corners); the ground storey's window sills stand at {0.32f * h:F2} m");
            }
            foreach (var (key, (area, near)) in walls.OrderBy(w => w.Value.Near))
                sb.AppendLine($"    {area,7:F0} m² {near,4:F0} m away, {key}");
        }
        return Finish(sb, outPath, 0);
    }

    private static int Finish(StringBuilder sb, string outPath, int code)
    {
        string dir = System.IO.Path.GetDirectoryName(outPath) ?? ".";
        if (dir.Length > 0) System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        GD.Print($"[wallwhy] RESULT: {(code == 0 ? "ok" : "failed")} ({outPath})");
        return code;
    }
}
