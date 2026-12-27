using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--shopfrontsurvey[,out.tsv] --doorwalls --chunks DIR [--tiles E_N,...]</c> (#3070): every drawn door of every built tile
/// against the wall behind it (<see cref="DoorWall"/>): one line per door or glazed front that stands over its wall, and the counts.
/// </summary>
internal static class DoorWallSurvey
{
    public static int Run(string outPath)
    {
        string dir = CmdArgs.Value("--chunks") ?? "terrain_chunks";
        var ids = (CmdArgs.Value("--tiles")?.Split(',', StringSplitOptions.RemoveEmptyEntries)
                ?? Directory.GetFiles(dir, "buildings_*.bldg").Select(f => Path.GetFileNameWithoutExtension(f)[10..]).OrderBy(n => n, StringComparer.Ordinal).ToArray())
            .Select(n => n.Split('_')).Select(p => new TileId(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
        var src = new LocalChunkSource(dir);
        int doors = 0, main = 0, over = 0, overMain = 0, fronts = 0, frontsOver = 0, bare = 0, buildings = 0;
        var lines = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(ids, new ParallelOptions { MaxDegreeOfParallelism = 4 }, id =>
        {
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult();
            if (tile == null) return;
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            var addresses = src.LoadAddressesAsync(id).GetAwaiter().GetResult();
            TownBlocks.Apply(tile, addresses); HouseRows.Read(tile, addresses);
            FloorLift.Apply(tile, grid, roads);
            Interlocked.Add(ref buildings, tile.Buildings.Count);
            var walls = new Dictionary<int, DoorWall>();
            foreach (var d in BuildingFootprint.ComputeDoors(tile, roads, grid))
            {
                if (d.Kind == BuildingKind.UnderConstruction) continue;
                if (d.Width <= 0) { Interlocked.Increment(ref bare); continue; }
                Interlocked.Increment(ref doors);
                if (d.Slot == 0) Interlocked.Increment(ref main);
                var b = tile.Buildings[d.Index];
                if (!walls.TryGetValue(d.Index, out var wall)) walls[d.Index] = wall = new DoorWall(b);
                float top = d.Position.Y + d.Height;
                float missing = top - wall.TopBehind(d.Position, d.Outward, d.Width);
                bool bad = missing > DoorWall.Slack;
                if (bad) { Interlocked.Increment(ref over); if (d.Slot == 0) Interlocked.Increment(ref overMain); }
                float glass = 0;
                if (d.Span > 0 && d.FrontTop > 0)
                {
                    Interlocked.Increment(ref fronts);
                    glass = d.Position.Y + d.FrontTop - wall.TopBehind(d.Position, d.Outward, d.Span);
                    if (glass > DoorWall.Slack) Interlocked.Increment(ref frontsOver);
                }
                if (!bad && glass <= DoorWall.Slack) continue;
                var (e, n) = id.Global(d.Position.X, d.Position.Z);
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{id.E}_{id.N}\t{d.Index}\t{b.Egid}\t{b.Kind}\t{d.Slot}\t{(d.Unit ? "unit" : d.Vehicle ? "vehicle" : "door")}\t{e:F1}\t{n:F1}\t{d.Position.Y:F2}\t{d.Outward.X:F2},{d.Outward.Z:F2}\t{d.Width:F2}\t{d.Height:F2}\t{missing:F2}\t{d.Span:F2}\t{d.FrontTop:F2}\t{glass:F2}\t{b.MaxY - b.MinY:F1}"));
            }
        });
        var sb = new StringBuilder("tile\tindex\tegid\tkind\tslot\twhat\tE\tN\tsill\tout\twidth\theight\tmissing\tspan\tfrontTop\tglassMissing\tsolidH\n");
        foreach (var l in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.Append(l).Append('\n');
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print($"[doorwalls] {ids.Length} tiles, {buildings} buildings, {doors} doors ({main} main), buildings with no door {bare}");
        GD.Print($"[doorwalls] doors over their wall {over} ({overMain} main); glazed fronts {fronts}, over their wall {frontsOver}");
        GD.Print("RESULT doorwalls PASS");
        return 0;
    }
}
