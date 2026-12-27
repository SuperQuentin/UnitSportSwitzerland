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
/// number. <c>--plinthcost N</c>: on the tiles that hold one, the High mesh with and without the estate plinth
/// (<see cref="BuildingMeshBuilder.PlinthOff"/>), triangles and the median build time of N builds each way, turn about.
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
        var src = new LocalChunkSource(dir);
        var sb = new StringBuilder("tile\tindex\tegid\tkind\tform\tfloors\tE\tN\tperimeter\tregister\tplaced\tunits\tmatched\tbudget\n");
        int tiles = 0, blocks = 0, register = 0, placed = 0, units = 0, matched = 0, atBudget = 0, fewer = 0, none = 0;
        long triOff = 0, triOn = 0; double msOff = 0, msOn = 0;
        foreach (var id in ids)
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            if (tile == null) continue;
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            TownBlocks.Apply(tile, addresses);
            if (!tile.Buildings.Any(b => b.Estate != EstateRule.Form.None)) continue;
            tiles++;
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            HouseRows.Read(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            var doors = BuildingFootprint.ComputeDoors(tile, roads, grid);
            var entrances = addresses?.Entrances ?? [];
            var owners = TownBlockRule.DoorOwners(tile, entrances);
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var b = tile.Buildings[i];
                if (b.Estate == EstateRule.Form.None) continue;
                // one entrance a number: the register repeats a number for each of a building's records
                var reg = Enumerable.Range(0, entrances.Length).Where(k => owners[k] == i && TownBlockRule.StreetDoor(entrances[k]))
                    .Select(k => entrances[k]).DistinctBy(e => (e.Street, e.Number)).ToList();
                var mine = doors.Where(d => d.Index == i && d.Width > 0 && !d.Unit && !d.Vehicle).ToList();
                int shop = doors.Count(d => d.Index == i && d.Width > 0 && d.Unit);
                int near = reg.Count(e => mine.Any(d => new Vector2(d.Position.X - e.X, d.Position.Z - e.Z).Length() <= Same));
                var (perimeter, budget) = Budget(tile, i, roads, grid);
                var (x, z, _) = SettlementMap.Footprint(b);
                var (ge, gn) = id.Global(x, z);
                blocks++; register += reg.Count; placed += mine.Count; units += shop; matched += near;
                if (mine.Count == 0) none++;
                if (mine.Count < reg.Count) { fewer++; if (mine.Count >= budget) atBudget++; }
                sb.Append(string.Create(CultureInfo.InvariantCulture,
                    $"{id}\t{i}\t{b.Egid}\t{b.Kind}\t{b.Estate}\t{b.Floors}\t{ge:F0}\t{gn:F0}\t{perimeter:F0}\t{reg.Count}\t{mine.Count}\t{shop}\t{near}\t{budget}\n"));
            }
            if (reps <= 0) continue;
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
            off.Sort(); on.Sort();
            double m0 = off[off.Count / 2], m1 = on[on.Count / 2];
            triOff += t0; triOn += t1; msOff += m0; msOn += m1;
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[estates] {id}: plinth triangles {t0} -> {t1} (+{100.0 * (t1 - t0) / Math.Max(1, t0):F2} %), build {m0:F1} -> {m1:F1} ms"));
        }
        BuildingMeshBuilder.PlinthOff = false;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print($"[estates] {tiles} tiles, {blocks} estate blocks: register entrances {register}, doors placed {placed} (shop units {units} more), entrances with a door within {Same:F0} m {matched}");
        GD.Print($"[estates] blocks with fewer doors than entrances {fewer}, of them at their door budget {atBudget}; blocks with no door {none}");
        if (reps > 0)
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"[estates] plinth, all tiles: triangles {triOff} -> {triOn} (+{100.0 * (triOn - triOff) / Math.Max(1, triOff):F2} %), build {msOff:F0} -> {msOn:F0} ms ({100.0 * (msOn - msOff) / Math.Max(1, msOff):F2} %)"));
        GD.Print($"RESULT estates {(blocks > 0 ? "PASS" : "FAIL")}");
        return blocks > 0 ? 0 : 1;
    }

    /// <summary>A block's plan perimeter and its door budget (<see cref="DoorBudget.Total"/>).</summary>
    private static (float Perimeter, int Budget) Budget(BuildingTile tile, int index, RoadTile? roads, ChunkGrid? grid)
    {
        if (BuildingFootprint.Compute(tile, index, roads, grid) is not { } fp) return (0f, 0);
        return (2 * (fp.Width + fp.Depth), DoorBudget.Total(tile.Buildings[index].Kind, fp.Width, fp.Depth));
    }
}
