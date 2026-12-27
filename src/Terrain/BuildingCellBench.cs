using System.Diagnostics;
using System.IO;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// <c>godot --headless --path . -- --buildingcellbench N (--chunks DIR --tiles E,N;E,N... | --cubes DIR [--leafcount K])</c> (#2839):
/// what giving every building one occlusion cell does to a tile's building meshes. Each flat tile listed, or each leaf of the
/// cube bundles in <c>--cubes</c> (the first K with buildings), has its building mesh (High detail; no doors and no ground, so
/// both sides build the same thing) and its stand-ins built, then cut into cells the old way (each triangle by its centroid)
/// and the new way (<see cref="BuildingOcclusion.SplitByCell"/>), <c>N</c> times each, keeping the best time of each.
/// Prints the totals and a RESULT line:
/// <list type="bullet">
/// <item>triangles before and after (they must be equal);</item>
/// <item>buildings split over cells, counted on each building's own solid;</item>
/// <item>full cells, stand-in cells and draws per tile;</item>
/// <item>how far a cell reaches past its 125 m square;</item>
/// <item>the time to build and cut a tile.</item>
/// </list>
/// Real data only: in no tier.
/// </summary>
public static class BuildingCellBench
{
    public static bool Requested => CmdArgs.Has("--buildingcellbench");

    public static int Run()
    {
        int reps = Math.Max(1, (int)(CmdArgs.Double("--buildingcellbench") ?? 5));
        var tiles = new List<(string Name, BuildingTile Tile)>();
        if (CmdArgs.Value(CmdArgs.All, "--cubes") is { } cubes)
        {
            int want = (int)(CmdArgs.Double("--leafcount") ?? int.MaxValue);
            foreach (var f in Directory.GetFiles(cubes, "*.cubl").OrderBy(p => p))
                foreach (var (key, _) in CubeBundle.ReadAllEntries(f))
                {
                    if (tiles.Count >= want) break;
                    var leaf = CubeBundle.ReadLeaf(f, key);
                    if (leaf?.Sections.FirstOrDefault(x => x.Kind == LeafKind.Buildings) is not { } bs) continue;
                    var raw = LeafBuildings.Decode(bs);
                    raw.Profile = leaf.Profile;
                    // in its stand-in tile's frame, as EarthWorld cuts it (the leaf's own frame is centred on the leaf)
                    var t = Leaves.LeafStandIn.Buildings(raw, Leaves.LeafStandIn.Id(key));
                    if (t.Buildings.Count > 0) tiles.Add((key.ToString(), t));
                }
        }
        else
        {
            var src = new LocalChunkSource(CmdArgs.Value(CmdArgs.All, "--chunks") ?? "terrain_chunks");
            foreach (var s in (CmdArgs.Value(CmdArgs.All, "--tiles") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = s.Split(',');
                var id = new TileId(int.Parse(p[0]), int.Parse(p[1]));
                if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is { Buildings.Count: > 0 } t) tiles.Add((id.ToString(), t));
            }
        }

        long trisOld = 0, trisNew = 0, proxyTrisOld = 0, proxyTrisNew = 0;
        int buildings = 0, splitOld = 0, splitNew = 0, fullOld = 0, fullNew = 0, proxyOld = 0, proxyNew = 0;
        double buildMs = 0, cutOldMs = 0, cutNewMs = 0;
        float reach = 0f, farthest = 0f;
        long compared = 0, differ = 0, roofRuns = 0, oneBoxNoRoof = 0;
        int farBuildings = 0, farCellCount = 0;
        string farthestWhat = "none";
        const float size = (float)(ChunkFormat.TileSizeM / BuildingOcclusion.Cells);
        foreach (var (name, tile) in tiles)
        {
            double build = double.MaxValue, cutOld = double.MaxValue, cutNew = double.MaxValue;
            BuildingMeshBuilder.MeshData? full = null, proxies = null;
            BuildingMeshBuilder.MeshData?[] oldF = [], oldP = [], newF = [], newP = [];
            for (int r = 0; r < reps; r++)
            {
                long t0 = Stopwatch.GetTimestamp();
                full = BuildingMeshBuilder.Build(tile, null, Styles.MeshDetail.High);
                proxies = BuildingMeshBuilder.BuildProxies(tile);
                build = Math.Min(build, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                if (full == null) break;
                t0 = Stopwatch.GetTimestamp();
                oldF = ByCentroid(full);
                oldP = proxies != null ? ByCentroid(proxies) : [];
                cutOld = Math.Min(cutOld, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                t0 = Stopwatch.GetTimestamp();
                var owners = BuildingOcclusion.OwnersOf(tile);
                newF = BuildingOcclusion.SplitByCell(full, owners);
                newP = proxies != null ? BuildingOcclusion.SplitByCell(proxies, owners) : [];
                cutNew = Math.Min(cutNew, Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }
            if (full == null) continue;
            buildMs += build; cutOldMs += cutOld; cutNewMs += cutNew;
            trisOld += Tris(oldF); trisNew += Tris(newF); proxyTrisOld += Tris(oldP); proxyTrisNew += Tris(newP);
            fullOld += oldF.Count(c => c != null); fullNew += newF.Count(c => c != null);
            proxyOld += oldP.Count(c => c != null); proxyNew += newP.Count(c => c != null);
            for (int c = 0; c < newF.Length; c++)
                if (newF[c] is { } cell)
                {
                    float x0 = (c % BuildingOcclusion.Cells) * size, z0 = (c / BuildingOcclusion.Cells) * size;
                    foreach (var v in cell.Vertices)
                        reach = Math.Max(reach, Math.Max(Math.Max(x0 - v.X, v.X - x0 - size), Math.Max(z0 - v.Z, v.Z - z0 - size)));
                }
            var lookup = BuildingOcclusion.OwnersOf(tile);
            // the roof test on ties only against the roof test always, triangle by triangle, full mesh and stand-ins
            foreach (var mesh in new[] { full, proxies })
            {
                if (mesh == null) continue;
                var mv = mesh.Vertices;
                for (int t = 0; t + 2 < mv.Length; t += 3)
                {
                    var mid = (mv[t] + mv[t + 1] + mv[t + 2]) / 3f;
                    compared++;
                    if (lookup.CellFor(mid.X, mid.Z) != lookup.CellForRoofAlways(mid.X, mid.Z)) differ++;
                    int holders = lookup.HoldersAt(mid.X, mid.Z);
                    if (holders > 1) roofRuns++;
                    else if (holders == 1 && lookup.OwnerAt(mid.X, mid.Z) is int o1 and >= 0 && !lookup.RoofCovers(o1, mid.X, mid.Z)) oneBoxNoRoof++;
                }
            }
            // buildings whose plan box reaches far past the square of the cell that draws them
            var farCells = new HashSet<int>();
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                int c = lookup.CellOfBuilding(i);
                if (c < 0) continue;
                var (bx0, bx1, bz0, bz1) = lookup.BoxOf(i);
                float cx0 = (c % BuildingOcclusion.Cells) * size, cz0 = (c / BuildingOcclusion.Cells) * size;
                float past = Math.Max(Math.Max(cx0 - bx0, bx1 - cx0 - size), Math.Max(cz0 - bz0, bz1 - cz0 - size));
                if (past > 60f) { farBuildings++; farCells.Add(c); }
                if (past > farthest)
                {
                    var b = tile.Buildings[i];
                    farthest = past;
                    farthestWhat = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"{name} building {i} ({b.Kind}, egid {b.Egid}, box {bx1 - bx0:F0} x {bz1 - bz0:F0} m at {bx0:F0},{bz0:F0}, {b.MaxY - b.MinY:F0} m high), {past:F1} m past cell {c}");
                }
            }
            farCellCount += farCells.Count;
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var t = tile.Buildings[i].Triangles;
                if (t.Length < 9) continue;
                buildings++;
                var before = new HashSet<int>();
                var after = new HashSet<int>();
                for (int k = 0; k + 8 < t.Length; k += 9)
                {
                    float mx = (t[k] + t[k + 3] + t[k + 6]) / 3f, mz = (t[k + 2] + t[k + 5] + t[k + 8]) / 3f;
                    before.Add(lookup.CellAt(mx, mz));
                    after.Add(lookup.CellFor(mx, mz));
                }
                if (before.Count > 1) splitOld++;
                if (after.Count > 1) splitNew++;
            }
            if (CmdArgs.Has("--verbose"))
                GD.Print($"[buildingcellbench] {name}: {tile.Buildings.Count} buildings, build {build:F1} ms, cut {cutOld:F2} -> {cutNew:F2} ms, cells {oldF.Count(c => c != null)}+{oldP.Count(c => c != null)} -> {newF.Count(c => c != null)}+{newP.Count(c => c != null)}");
        }
        int n = Math.Max(1, tiles.Count);
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[buildingcellbench] {tiles.Count} tiles, {buildings} buildings: triangles {trisOld} -> {trisNew}, stand-in triangles {proxyTrisOld} -> {proxyTrisNew}"));
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[buildingcellbench] buildings split over cells {splitOld} ({100.0 * splitOld / Math.Max(1, buildings):F1}%) -> {splitNew} ({100.0 * splitNew / Math.Max(1, buildings):F2}%)"));
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[buildingcellbench] per tile: full cells {fullOld / (double)n:F1} -> {fullNew / (double)n:F1}, stand-in cells {proxyOld / (double)n:F1} -> {proxyNew / (double)n:F1}, draws {(fullOld + proxyOld) / (double)n:F1} -> {(fullNew + proxyNew) / (double)n:F1}; a cell reaches {reach:F1} m past its square at most"));
        double before2 = buildMs + cutOldMs, after2 = buildMs + cutNewMs;
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[buildingcellbench] time per tile: build {buildMs / n:F1} ms, cut {cutOldMs / n:F2} -> {cutNewMs / n:F2} ms; build and cut {before2 / n:F1} -> {after2 / n:F1} ms ({(before2 > 0 ? (after2 / before2 - 1) * 100 : 0):+0.0;-0.0}%)"));
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[buildingcellbench] roof test on ties only: {differ} of {compared} triangles in another cell than with it always; it ran for {roofRuns} ({100.0 * roofRuns / Math.Max(1, compared):F1}%); one box and no roof over it {oneBoxNoRoof}"));
        GD.Print(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"[buildingcellbench] buildings more than 60 m past their cell's square {farBuildings}, in {farCellCount} cells; the farthest: {farthestWhat}"));
        bool ok = trisOld == trisNew && proxyTrisOld == proxyTrisNew && differ == 0;
        GD.Print(ok ? "RESULT buildingcellbench PASS" : differ != 0 ? $"RESULT buildingcellbench FAIL: {differ} triangles change cell with the roof test on ties only" : "RESULT buildingcellbench FAIL: triangle totals differ");
        return ok ? 0 : 1;
    }

    /// <summary>The cut before #2839: each triangle by its own centroid.</summary>
    private static BuildingMeshBuilder.MeshData?[] ByCentroid(BuildingMeshBuilder.MeshData data)
    {
        var owners = new BuildingCellOwners(new BuildingTile { Buildings = [] }, BuildingOcclusion.Cells, (float)ChunkFormat.TileSizeM);
        return BuildingOcclusion.SplitByCell(data, owners);
    }

    private static long Tris(BuildingMeshBuilder.MeshData?[] cells) => cells.Sum(c => c == null ? 0L : c.Vertices.Length / 3);
}
