using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--shopfrontsurvey[,out.txt] --reasons [--tiles ...]</c> (#2715): why a planned shop unit shows no front. Each tile's doors with
/// #2715's rules off (main before it), each rule alone, and all of them: the unit doors that face a street and have no glass, by
/// reason, the planned units with no door at all, by reason, the mapped shops shown, and the glass on the town's street fronts;
/// with <c>--rooms</c>, the first and the last pass only, and what is behind each front: a doorway into a sales floor, or none.
/// </summary>
internal static class ShopFrontReasons
{
    /// <summary>The city tiles #2715 counts: Servette, west of it, Eaux-Vives, the old town's edge, Carouge, Pâquis.</summary>
    private const string CityTiles = "2499_1118,2498_1118,2501_1117,2500_1117,2499_1115,2500_1118";

    private static readonly (string Name, bool Runs, bool Slides, bool Sides, bool Venues, bool Checked)[] Passes =
    [
        ("before", false, false, false, false, false), ("whole runs", true, false, false, false, false), ("glass slides", false, true, false, false, false),
        ("side fronts", false, false, true, false, false), ("venue shares", false, false, false, true, false), ("all unchecked", true, true, true, true, false),
        ("all", true, true, true, true, true),
    ];

    private static readonly ConcurrentDictionary<string, byte> Fronted = new();

    private sealed class Tally
    {
        public int Units, UnitDoors, Fronts, Second, Offices, Invented, MainFronts, Mapped, Shown, Locked, WrongRoom, Opened;
        public double FrontM, GlassM, Ms;
        public readonly Dictionary<string, int> Plain = new(), PlainNoStreet = new(), Unplaced = new(), Unshown = new();
        public void Add(Tally o)
        {
            Units += o.Units; UnitDoors += o.UnitDoors; Fronts += o.Fronts; Second += o.Second; Offices += o.Offices; Invented += o.Invented; MainFronts += o.MainFronts;
            Mapped += o.Mapped; Shown += o.Shown; Locked += o.Locked; WrongRoom += o.WrongRoom; Opened += o.Opened;
            FrontM += o.FrontM; GlassM += o.GlassM; Ms += o.Ms;
            foreach (var (a, b) in new[] { (Plain, o.Plain), (PlainNoStreet, o.PlainNoStreet), (Unplaced, o.Unplaced), (Unshown, o.Unshown) })
                foreach (var (k, v) in b) a[k] = a.GetValueOrDefault(k) + v;
        }
        public void Print(StringBuilder sb, string name)
        {
            static string By(Dictionary<string, int> d) => string.Join("; ", d.OrderByDescending(k => k.Value).ThenBy(k => k.Key).Select(k => $"{k.Key} {k.Value}"));
            sb.AppendLine($"  {name}: unit doors {UnitDoors}, unit fronts {Fronts} (second windows {Second}, offices {Offices}, shops the map does not name {Invented}), main-door fronts {MainFronts}; mapped shops {Mapped}, shown {Shown}; " +
                          $"glass {GlassM:F0} of {FrontM:F0} m of town street front ({(FrontM > 0 ? 100 * GlassM / FrontM : 0):F1} %); doors {Ms:F0} ms");
            sb.AppendLine($"    plain on a street {Plain.Values.Sum()}: {By(Plain)}");
            sb.AppendLine($"    plain off the street {PlainNoStreet.Values.Sum()}: {By(PlainNoStreet)}");
            sb.AppendLine($"    units with no door {Unplaced.Values.Sum()}: {By(Unplaced)}");
            sb.AppendLine($"    mapped shops not shown {Unshown.Values.Sum()}: {By(Unshown)}");
            if (Opened + Locked > 0) sb.AppendLine($"    behind the unit fronts: into a sales floor {Opened - WrongRoom}, another room {WrongRoom}, no doorway {Locked}");
        }
    }

    public static int Run(string outPath)
    {
        var clock = Stopwatch.StartNew();
        var src = new LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks");
        var ids = (CmdArgs.Value("--tiles") ?? CityTiles).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Split('_')).Select(p => new TileId(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
        // each tile once, as CachingChunkSource gives it to every peer; the passes change only the door rules, nothing cached on it
        var tiles = ids.AsParallel().AsOrdered().Select(id =>
        {
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult() ?? throw new InvalidOperationException($"{id}: no buildings");
            Terrain.TownBlocks.Apply(tile, src.LoadAddressesAsync(id).GetAwaiter().GetResult());
            Terrain.FloorLift.Apply(tile, grid, roads);
            return (Id: id, Tile: tile, Roads: roads, Grid: grid);
        }).ToArray();
        var sb = new StringBuilder();
        var perTile = tiles.Select(_ => new StringBuilder()).ToArray();
        var lines = new ConcurrentBag<string>();
        int locked0 = 0, locked1 = 0;
        // the rooms behind the fronts are planned only on request: flats of seven storeys take minutes over six tiles
        bool withRooms = CmdArgs.Has("--rooms");
        GD.Print($"[reasons] tiles read in {clock.Elapsed.TotalSeconds:F0} s");
        // the buildings the rules can touch: units, a venue or a mapped shop. Found once, on the rules before
        (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) = (false, false, false, false);
        BuildingFootprint.DoorwayCheck = BuildingFootprint.OfficeUnits = false;
        BuildingFootprint.UnplacedWhy = new();
        BuildingFootprint.StreetFronts = new();
        var touched = tiles.Select(at => (List<int>)[]).ToArray();
        for (int i = 0; i < tiles.Length; i++)
        {
            var (id, tile, _, _) = tiles[i];
            string stem = Terrain.Leaves.LeafTileName.FileStem(id);
            var map = BuildingTypes.For(tile);
            var prints = Prints(tiles[i], Enumerable.Range(0, tile.Buildings.Count).ToList());
            var unplaced = BuildingFootprint.UnplacedWhy.Keys.Select(k => k[..k.IndexOf('|')]).ToHashSet();
            for (int b = 0; b < prints.Length; b++)
                if (prints[b] is { } fp && (fp.Extra.Any(d => d.Unit) || unplaced.Contains($"{stem}_{b}")
                    || map.DiningOf(b).Count > 0 || StreetShops.HeldBy(tile, b).Count > 0 || VenueFront.Has(fp.Door))) touched[i].Add(b);
        }
        var streetFronts = BuildingFootprint.StreetFronts;
        BuildingFootprint.StreetFronts = null;
        GD.Print($"[reasons] {touched.Sum(t => t.Count)} of {tiles.Sum(t => t.Tile.Buildings.Count)} buildings to count, {clock.Elapsed.TotalSeconds:F0} s");
        foreach (var pass in Passes)
        {
            if (withRooms && pass.Name is not ("before" or "all unchecked" or "all")) continue;
            (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) =
                (pass.Runs, pass.Slides, pass.Sides, pass.Venues);
            (BuildingFootprint.DoorwayCheck, BuildingFootprint.OfficeUnits) = (pass.Checked, pass.Checked);
            BuildingFootprint.PlainWhy = new();
            BuildingFootprint.UnplacedWhy = new();
            var tallies = new Tally[tiles.Length];
            for (int i = 0; i < tiles.Length; i++) tallies[i] = Count(tiles[i], touched[i], streetFronts, withRooms, pass.Name, lines);
            var sum = new Tally();
            for (int i = 0; i < tiles.Length; i++)
            {
                if (pass.Name is "before" or "all") tallies[i].Print(perTile[i], pass.Name);
                sum.Add(tallies[i]);
            }
            sum.Print(sb, pass.Name);
            if (pass.Name == "before") locked0 = sum.Locked; else locked1 = sum.Locked;
            GD.Print($"[reasons] {pass.Name}: {clock.Elapsed.TotalSeconds:F0} s");
        }
        (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) = (true, true, true, true);
        BuildingFootprint.DoorwayCheck = BuildingFootprint.OfficeUnits = true;
        BuildingFootprint.PlainWhy = BuildingFootprint.UnplacedWhy = null;
        sb.Insert(0, $"{tiles.Length} tiles\n");
        for (int i = 0; i < tiles.Length; i++) sb.AppendLine($"{ids[i]}:").Append(perTile[i]);
        foreach (var l in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.AppendLine(l);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        GD.Print($"RESULT shopfrontreasons PASS (fronts with no doorway behind: {locked0} before, {locked1} after)");
        return 0;
    }

    /// <summary>The footprints of some of a tile's buildings, a few at a time on every core: a pure function of the tile.</summary>
    private static Footprint?[] Prints((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid) at, List<int> indices) =>
        indices.Chunk(8).AsParallel().AsOrdered().SelectMany(c => BuildingFootprint.Compute(at.Tile, c, at.Roads, at.Grid)).ToArray();

    private static Tally Count((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid) at, List<int> touched,
        ConcurrentDictionary<string, List<BuildingFootprint.StreetFront>> streetFronts, bool rooms, string pass, ConcurrentBag<string> lines)
    {
        var (id, tile, roads, grid) = at;
        var t = new Tally();
        var sw = Stopwatch.StartNew();
        var map = BuildingTypes.For(tile);
        // as ComputeDoors gives them: a venue with no door of its own is on the main door
        var doors = Prints(at, touched).Where(fp => fp != null).SelectMany(fp => fp!.Extra.Prepend(fp.Door with
        {
            Venue = map.VenueOf(fp.Door.Index) + 1 is var v && fp.Extra.Any(e => e.Venue == v) ? 0 : v,
        })).ToArray();
        t.Ms = sw.Elapsed.TotalMilliseconds;
        var street = BuildingFootprint.StreetInFront(roads);
        string stem = Terrain.Leaves.LeafTileName.FileStem(id);
        foreach (var d in doors)
        {
            if (d.Width <= 0) continue;
            if (ShopDress.Has(d)) 
            {
                if (d.Unit) t.Fronts++; else t.MainFronts++;
                if (d.Unit && BuildingFootprint.PlainWhy!.GetValueOrDefault(BuildingFootprint.PlainKey($"{stem}_{d.Index}", d)) == BuildingFootprint.SecondFront) t.Second++;
                else if (d.Front == ShopFrontKind.Office) t.Offices++;
                else if (d.Front != ShopFrontKind.Vacant) t.Invented++;
            }
            if (!d.Unit) continue;
            t.UnitDoors++;
            if (d.Span > 0 || d.Venue > 0) continue;
            string key = $"{stem}_{d.Index}";
            string why = BuildingFootprint.PlainWhy!.GetValueOrDefault(BuildingFootprint.PlainKey(key, d)) ?? "side door, plain by rule";
            var by = street(d.Position, d.Outward) <= StreetShops.FacingM ? t.Plain : t.PlainNoStreet;
            by[why] = by.GetValueOrDefault(why) + 1;
        }
        foreach (var (k, why) in BuildingFootprint.UnplacedWhy!)
            if (k.StartsWith(stem + "_", StringComparison.Ordinal)) t.Unplaced[why] = t.Unplaced.GetValueOrDefault(why) + 1;
        // the mapped shops shown: a building's fronts of a kind, as many as it holds of it (a corner shop's two windows show one shop)
        var byBuilding = doors.Where(d => d.Width > 0).ToLookup(d => d.Index);
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var held = StreetShops.HeldBy(tile, i).Where(h => h.Kind != ShopFrontKind.None)
                .Select(h => StreetShops.Localise(h.Kind, StreetShops.PlaceAt(tile, h.X, h.Z))).ToList();
            if (held.Count == 0) continue;
            var fronts = byBuilding[i].Where(ShopDress.Has).ToList();
            int shown = held.GroupBy(k => k).Sum(g => Math.Min(g.Count(), fronts.Count(d => d.Front == g.Key)));
            t.Mapped += held.Count;
            t.Shown += shown;
            if (shown == held.Count) continue;
            bool venue = byBuilding[i].Any(d => d.Venue > 0);
            string why = fronts.Count > 0 ? $"{tile.Buildings[i].Kind}: more shops than fronts"
                : byBuilding[i].Any(d => d.Unit && d.Venue == 0) ? $"{tile.Buildings[i].Kind}: units, none with a front"
                : $"{tile.Buildings[i].Kind}{(venue ? " with a venue" : "")}: no unit, no front";
            t.Unshown[why] = t.Unshown.GetValueOrDefault(why) + held.Count - shown;
        }
        foreach (var (k, runs) in streetFronts)
        {
            if (!k.StartsWith(stem + "_", StringComparison.Ordinal)) continue;
            foreach (var r in runs)
            {
                var mid = r.Normal * r.Offset + new Vector2(-r.Normal.Y, r.Normal.X) * ((r.S0 + r.S1) / 2);
                if (StreetShops.PlaceAt(tile, mid.X, mid.Y) is SettlementClass.OldTown or SettlementClass.CityCentre) t.FrontM += r.S1 - r.S0;
            }
        }
        t.GlassM = doors.Where(d => VenueFront.Has(d) && street(d.Position, d.Outward) <= StreetShops.FacingM
            && StreetShops.PlaceAt(tile, d.Position.X, d.Position.Z) is SettlementClass.OldTown or SettlementClass.CityCentre).Sum(d => d.Span);
        t.Invented -= t.Shown;
        // the level shops only the new rules front, with their LV95: somewhere to stand for a picture or a walk (--interiorcheck --at)
        foreach (var d in doors.Where(d => d.Unit && ShopDress.Has(d) && d.Span >= VenueFront.MinSpan && d.Steps == 0))
        {
            string key = $"{stem}_{d.Index}@{d.Position.X:F1},{d.Position.Z:F1}";
            if (pass == "before") Fronted.TryAdd(key, 0);
            else if (pass == "all" && !Fronted.ContainsKey(key) && d.Front is not (ShopFrontKind.Office or ShopFrontKind.Vacant))
            {
                var (e, n) = id.Global(d.Position.X + d.Outward.X * 2, d.Position.Z + d.Outward.Z * 2);
                lines.Add(FormattableString.Invariant($"  new shop {stem} #{d.Index}/{d.Slot} --at {e:F1},{n:F1} front {d.Span:F1} m {d.Front}"));
            }
        }
        if (!rooms) return t;
        Parallel.ForEach(doors.Where(d => d.Unit && ShopDress.Has(d)).GroupBy(d => d.Index), g =>
        {
            var l = InteriorGenerator.Generate(tile, g.Key, roads, grid);
            BuildingKey.TryParse($"{id}_{g.Key}", out var building);
            foreach (var d in g)
            {
                var e = l.EntranceOf(new DoorKey(building, d.Slot).ToString());
                if (e == null || InteriorGenerator.EntryRoom(l.GroundFloor.Rooms, e) is not int room)
                {
                    Interlocked.Increment(ref t.Locked);
                    lines.Add($"  {pass}: no doorway behind {stem} #{g.Key} door {d.Slot} at {d.Position.X:F0},{d.Position.Z:F0}, front {d.Span:F1} m {d.Front}, plan {l.Type}");
                    continue;
                }
                Interlocked.Increment(ref t.Opened);
                if (l.GroundFloor.Rooms[room].Type != RoomType.Shop) Interlocked.Increment(ref t.WrongRoom);
            }
        });
        return t;
    }
}
