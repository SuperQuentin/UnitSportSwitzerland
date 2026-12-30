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
/// with <c>--rooms</c>, the first and the last pass only, and what is behind each front: a doorway into a sales floor, or none;
/// with <c>--cost</c>, only what the doors cost. <c>--addr</c> and <c>--no-entrances</c> as in <see cref="EstateDoorSurvey"/>.
/// </summary>
internal static class ShopFrontReasons
{
    /// <summary>The city tiles #2715 counts: Servette, west of it, Eaux-Vives, the old town's edge, Carouge, Pâquis.</summary>
    private const string CityTiles = "2499_1118,2498_1118,2501_1117,2500_1117,2499_1115,2500_1118";

    /// <summary>A door the plan has no doorway for (#3095): where it stands in the plan's frame, and the ground-floor rooms within 4 m.</summary>
    private static string Near(InteriorLayout l, Footprint? fp, DoorSpot d)
    {
        if (fp == null) return "";
        var rel = new Vector2(d.Position.X - fp.Center.X, d.Position.Z - fp.Center.Y);
        var o = new Vector2(d.Outward.X, d.Outward.Z);
        float x = rel.Dot(fp.AxisU), z = rel.Dot(fp.AxisV);
        float Off(RoomPlan r) => new Vector2(Math.Max(0, Math.Max(r.X0 - x, x - r.X1)), Math.Max(0, Math.Max(r.Z0 - z, z - r.Z1))).Length();
        return FormattableString.Invariant($"; at {x:F1},{z:F1} facing {o.Dot(fp.AxisU):F1},{o.Dot(fp.AxisV):F1} of {l.Width:F1}x{l.Depth:F1}, venues {(fp.Doors.Any(v => v.Venue > 0) ? "yes" : "no")}, rooms: ")
            + string.Join("; ", l.GroundFloor.Rooms.Where(r => Off(r) < 4f).OrderBy(Off).Take(5).Select(r => FormattableString.Invariant($"{r.Type} {r.X0:F1},{r.Z0:F1}..{r.X1:F1},{r.Z1:F1}")
                + (r.Openings.Any(q => q.Kind == OpeningKind.Entry) ? " entered" : "")));
    }

    private static readonly (string Name, bool Runs, bool Slides, bool Sides, bool Venues, bool Offices)[] Passes =
    [
        ("before", false, false, false, false, false), ("whole runs", true, false, false, false, false), ("glass slides", false, true, false, false, false),
        ("side fronts", false, false, true, false, false), ("venue shares", false, false, false, true, false), ("all, no offices", true, true, true, true, false),
        ("all, side streets not held", true, true, true, true, true), ("all, one side", true, true, true, true, true), ("all", true, true, true, true, true),
    ];

    private static readonly ConcurrentDictionary<string, byte> Fronted = new();

    /// <summary>With <c>--leaves</c>: the buildings (<c>stem_index</c>) of the leaves read that stand outside the tiles asked for.</summary>
    private static readonly HashSet<string> Beside = new();

    private sealed class Tally
    {
        public int Units, UnitDoors, Fronts, Second, Offices, Invented, MainFronts, Mapped, Shown, Locked, WrongRoom, Opened, Crossing, Outside, Late;
        public int WrongLevel, Small, StoopsHigh, MainOpen, MainShut, Repeats, RepeatsLeft, Invalid, VenuePlans, VenueInvalid, Joined;
        /// <summary>Every door that is a building's own way in (as <c>EarthCheck</c> reads it: main, shop's, office's, venue's, a plain unit's): how many, and with no doorway.</summary>
        public readonly Dictionary<string, (int All, int Shut)> Own = new();
        public readonly ConcurrentQueue<DoorSpot> Stripped = new();
        /// <summary>The mapped shops not shown by what stands in the way (#3024), a finer grouping than <see cref="Unshown"/>.</summary>
        public readonly Dictionary<string, int> Missing = new();
        /// <summary>The metres of street wall of blocks planned with shops that show hardly any glass (#3024), by which wall of the plan it is.</summary>
        public readonly Dictionary<string, int> Bare = new();
        public float DepthLeast = float.MaxValue, AreaLeast = float.MaxValue;
        public double FrontM, GlassM, Ms;
        public readonly Dictionary<string, int> Plain = new(), PlainNoStreet = new(), Unplaced = new(), Unshown = new(), Streets = new(), Signs = new(), Behind = new(), SameWord = new();
        public void Add(Tally o)
        {
            Units += o.Units; UnitDoors += o.UnitDoors; Fronts += o.Fronts; Second += o.Second; Offices += o.Offices; Invented += o.Invented; MainFronts += o.MainFronts;
            foreach (var (k, v) in o.Own) Own[k] = (Own.GetValueOrDefault(k).All + v.All, Own.GetValueOrDefault(k).Shut + v.Shut);
            Mapped += o.Mapped; Shown += o.Shown; Locked += o.Locked; WrongRoom += o.WrongRoom; Opened += o.Opened; Crossing += o.Crossing; Outside += o.Outside; Late += o.Late;
            FrontM += o.FrontM; GlassM += o.GlassM; Ms += o.Ms;
            WrongLevel += o.WrongLevel; Invalid += o.Invalid; Joined += o.Joined; VenuePlans += o.VenuePlans; VenueInvalid += o.VenueInvalid; Small += o.Small; StoopsHigh += o.StoopsHigh; MainOpen += o.MainOpen; MainShut += o.MainShut; Repeats += o.Repeats; RepeatsLeft += o.RepeatsLeft;
            (DepthLeast, AreaLeast) = (Math.Min(DepthLeast, o.DepthLeast), Math.Min(AreaLeast, o.AreaLeast));
            foreach (var d in o.Stripped) Stripped.Enqueue(d);
            foreach (var (a, b) in new[] { (Streets, o.Streets), (Signs, o.Signs), (Behind, o.Behind), (SameWord, o.SameWord), (Plain, o.Plain), (PlainNoStreet, o.PlainNoStreet), (Unplaced, o.Unplaced), (Unshown, o.Unshown), (Missing, o.Missing), (Bare, o.Bare) })
                foreach (var (k, v) in b) a[k] = a.GetValueOrDefault(k) + v;
        }
        public void Print(StringBuilder sb, string name)
        {
            static string By(Dictionary<string, int> d) => string.Join("; ", d.OrderByDescending(k => k.Value).ThenBy(k => k.Key).Select(k => $"{k.Key} {k.Value}"));
            sb.AppendLine($"  {name}: unit doors {UnitDoors}, unit fronts {Fronts} (second windows {Second}, offices {Offices}, shops the map does not name {Invented}), main-door fronts {MainFronts}, fronts running over a house joint {Joined}; mapped shops {Mapped}, shown {Shown}; " +
                          $"glass {GlassM:F0} of {FrontM:F0} m of town street front ({(FrontM > 0 ? 100 * GlassM / FrontM : 0):F1} %); doors {Ms:F0} ms");
            sb.AppendLine($"    plain on a street {Plain.Values.Sum()}: {By(Plain)}");
            sb.AppendLine($"    plain off the street {PlainNoStreet.Values.Sum()}: {By(PlainNoStreet)}");
            sb.AppendLine($"    units with no door {Unplaced.Values.Sum()}: {By(Unplaced)}");
            sb.AppendLine($"    mapped shops not shown {Unshown.Values.Sum()}: {By(Unshown)}");
            if (Missing.Count > 0) sb.AppendLine($"    of those {Missing.Values.Sum()}, by what stands in the way: {By(Missing)}");
            if (Bare.Count > 0) sb.AppendLine($"    blocks with shops: {Bare.Values.Sum()} m of street wall with hardly any glass, by wall of the plan, m: {By(Bare)}");
            sb.AppendLine($"    unit fronts by place and street: {By(Streets)}");
            sb.AppendLine($"    shops the map does not name: {By(Signs)}");
            sb.AppendLine($"    fronts with another of their trade within {StreetShops.RepeatM:F0} m {Repeats}, showing its word too {RepeatsLeft}: {By(SameWord)}");
            if (Own.Count > 0) sb.AppendLine($"    own doors with no doorway behind, of all: {string.Join(", ", Own.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value.Shut} of {k.Value.All}"))}");
            if (Opened + Locked > 0) sb.AppendLine($"    the rooms: {Small} too small, least {DepthLeast:F1} m deep and {AreaLeast:F0} m2; {WrongLevel} on another floor; {StoopsHigh} doors over 0.35 m off the main door's level; main-door fronts opening {MainOpen}, not {MainShut}: {By(Behind)}");
            if (Opened + Locked > 0) sb.AppendLine($"    behind the unit fronts: into a sales floor {Opened - WrongRoom}, another room {WrongRoom}, no doorway {Locked}; {Late} fitted late, {Crossing} crossing another opening, {Outside} outside the outline; the door warden takes the glass off {Stripped.Count}, {Stripped.Count(d => d.Front == ShopFrontKind.Office)} of them offices; {Invalid} plans of buildings with a front do not validate; of {VenuePlans} buildings holding a dining venue {VenueInvalid}");
        }
    }

    public static int Run(string outPath)
    {
        var clock = Stopwatch.StartNew();
        var src = new LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks");
        var ids = (CmdArgs.Value("--tiles") ?? CityTiles).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(n => n.Split('_')).Select(p => new TileId(int.Parse(p[0]), int.Parse(p[1]))).ToArray();
        if (CmdArgs.Has("--awnings")) return ShopLeafPairs.Awnings(CmdArgs.Value("--leaves") ?? throw new ArgumentException("--awnings needs --leaves <dir>"), ids, outPath);
        if (CmdArgs.Has("--maindoors")) return MainDoorSurvey.Run(ids, CmdArgs.Value("--leaves") ?? throw new ArgumentException("--maindoors needs --leaves <dir>"), outPath);
        if (CmdArgs.Has("--pairs")) return ShopLeafPairs.Run(src, ids, outPath);
        // --leaves: the same area on the game's own cube leaves (#3216), only the buildings standing in the tiles asked for; else
        // each tile once, as CachingChunkSource gives it to every peer; the passes change only the door rules, nothing cached on it
        Beside.Clear();
        var tiles = CmdArgs.Value("--leaves") is { } leavesDir ? ShopLeafPairs.Leaves(leavesDir, ids, Beside) : ids.AsParallel().AsOrdered().Select(id =>
        {
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            var tile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult() ?? throw new InvalidOperationException($"{id}: no buildings");
            var addresses = EstateDoorSurvey.Addresses(src, id);
            Terrain.TownBlocks.Apply(tile, addresses); Terrain.HouseRows.Read(tile, addresses);
            EstateDoorSurvey.WithoutEntrances(tile);
            Terrain.FloorLift.Apply(tile, grid, roads);
            return (Id: id, Tile: tile, Roads: roads, Grid: grid);
        }).ToArray();
        ids = tiles.Select(t => t.Id).ToArray();
        if (CmdArgs.Has("--cost")) return Cost(tiles, outPath);
        if (CmdArgs.Has("--plandiff")) return ShopLeafPairs.PlanDiff(tiles, Beside, outPath);
        if (CmdArgs.Value("--plan") is { } plans) return ShopLeafPairs.Plans(tiles, plans.Split(','), outPath);
        var sb = new StringBuilder();
        var perTile = tiles.Select(_ => new StringBuilder()).ToArray();
        var lines = new ConcurrentBag<string>();
        int locked0 = 0, locked1 = 0, crossing1 = 0;
        // the rooms behind the fronts are planned only on request: flats of seven storeys take minutes over six tiles
        bool withRooms = CmdArgs.Has("--rooms");
        GD.Print($"[reasons] tiles read in {clock.Elapsed.TotalSeconds:F0} s");
        // the buildings the rules can touch: units, a venue or a mapped shop. Found once, on the rules before
        (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) = (false, false, false, false);
        BuildingFootprint.OfficeUnits = BuildingFootprint.QuietSides = BuildingFootprint.HouseFronts = BuildingFootprint.EndShops = false;
        BuildingFootprint.UnplacedWhy = new();
        BuildingFootprint.StreetFronts = new();
        var touched = tiles.Select(at => (List<int>)[]).ToArray();
        for (int i = 0; i < tiles.Length; i++)
        {
            var (id, tile, _, _) = tiles[i];
            string stem = $"{id.E}_{id.N}"; // as BuildingKey writes it, a leaf's stand-in too
            var map = BuildingTypes.For(tile);
            var prints = Prints(tiles[i], Enumerable.Range(0, tile.Buildings.Count).ToList());
            var unplaced = BuildingFootprint.UnplacedWhy.Keys.Select(k => k[..k.IndexOf('|')]).ToHashSet();
            for (int b = 0; b < prints.Length; b++)
                if (prints[b] is { } fp && !Beside.Contains($"{stem}_{b}") && (fp.Extra.Any(d => d.Unit) || unplaced.Contains($"{stem}_{b}")
                    || map.DiningOf(b).Count > 0 || StreetShops.HeldBy(tile, b).Count > 0 || VenueFront.Has(fp.Door))) touched[i].Add(b);
        }
        var streetFronts = BuildingFootprint.StreetFronts;
        BuildingFootprint.StreetFronts = null;
        GD.Print($"[reasons] {touched.Sum(t => t.Count)} of {tiles.Sum(t => t.Tile.Buildings.Count)} buildings to count, {clock.Elapsed.TotalSeconds:F0} s");
        foreach (var pass in Passes)
        {
            if (withRooms && pass.Name is not ("before" or "all, one side" or "all")) continue;
            (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) =
                (pass.Runs, pass.Slides, pass.Sides, pass.Venues);
            BuildingFootprint.OfficeUnits = pass.Offices;
            BuildingFootprint.QuietSides = BuildingFootprint.HouseFronts = pass.Name is "all" or "all, one side";
            BuildingFootprint.EndShops = pass.Name == "all";
            BuildingFootprint.PlainWhy = new();
            BuildingFootprint.UnplacedWhy = new();
            StreetShops.Why = pass.Name is "all" or "all, one side" ? new() : null;
            var tallies = new Tally[tiles.Length];
            for (int i = 0; i < tiles.Length; i++) tallies[i] = Count(tiles[i], touched[i], streetFronts, withRooms, pass.Name, lines);
            var sum = new Tally();
            for (int i = 0; i < tiles.Length; i++)
            {
                if (pass.Name is "before" or "all, one side" or "all") tallies[i].Print(perTile[i], pass.Name);
                sum.Add(tallies[i]);
            }
            sum.Print(sb, pass.Name);
            if (pass.Name == "before") locked0 = sum.Locked; else (locked1, crossing1) = (sum.Locked, sum.Crossing);
            GD.Print($"[reasons] {pass.Name}: {clock.Elapsed.TotalSeconds:F0} s");
        }
        (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) = (true, true, true, true);
        BuildingFootprint.OfficeUnits = BuildingFootprint.QuietSides = BuildingFootprint.HouseFronts = BuildingFootprint.EndShops = true;
        BuildingFootprint.PlainWhy = BuildingFootprint.UnplacedWhy = null;
        StreetShops.Why = null;
        sb.Insert(0, $"{tiles.Length} tiles\n");
        for (int i = 0; i < tiles.Length; i++) sb.AppendLine($"{ids[i]}:").Append(perTile[i]);
        foreach (var l in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.AppendLine(l);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        // every shop's own door opens, and its doorway crosses no other (#3095)
        bool ok = locked1 == 0 && crossing1 == 0;
        GD.Print($"RESULT shopfrontreasons {(ok ? "PASS" : "FAIL")} (fronts with no doorway behind: {locked0} before, {locked1} after; doorways crossing another opening: {crossing1})");
        return ok ? 0 : 1;
    }

    /// <summary>
    /// <c>--cost</c>: what every door of the tiles costs, on one thread, in processor time (another program's load does not count):
    /// the rules before #2715 and all of them in turn, the least of six.
    /// </summary>
    private static int Cost((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid)[] tiles, string outPath)
    {
        string[] names = ["before", "all"];
        var least = Enumerable.Repeat(double.MaxValue, names.Length).ToArray();
        var stage = (double[])least.Clone();
        var self = Process.GetCurrentProcess();
        double Cpu() { self.Refresh(); return self.TotalProcessorTime.TotalMilliseconds; }
        for (int k = 0; k < 6 * names.Length; k++)
        {
            int n = k % names.Length;
            bool on = n > 0;
            (BuildingFootprint.WholeRuns, BuildingFootprint.GlassSlides, BuildingFootprint.SideFronts, BuildingFootprint.VenueShares) = (on, on, on, on);
            BuildingFootprint.OfficeUnits = BuildingFootprint.QuietSides = BuildingFootprint.HouseFronts = BuildingFootprint.EndShops = on;
            double t0 = Cpu();
            foreach (var at in tiles) BuildingFootprint.Compute(at.Tile, Enumerable.Range(0, at.Tile.Buildings.Count).ToArray(), at.Roads, at.Grid);
            least[n] = Math.Min(least[n], Cpu() - t0);
            // what a tile's building stage does with them (ChunkManager): the doors kept, the buildings' mesh
            double m0 = Cpu();
            foreach (var at in tiles)
                BuildingMeshBuilder.Build(at.Tile, DoorWarden.Openable(at.Tile, BuildingFootprint.ComputeDoors(at.Tile, at.Roads, at.Grid)), Styles.MeshDetail.High, at.Grid, 1);
            stage[n] = Math.Min(stage[n], Cpu() - m0);
        }
        var sb = new StringBuilder();
        for (int n = 0; n < names.Length; n++)
            sb.AppendLine($"cost: {names[n]}: {least[n]:F0} ms for {tiles.Length} tile(s) ({100 * (least[n] / least[0] - 1):F0} % over before), the whole building stage {stage[n]:F0} ms ({100 * (stage[n] / stage[0] - 1):F0} %)");
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        GD.Print("RESULT shopfrontcost PASS");
        return 0;
    }

    /// <summary>
    /// The mapped shops of a building its fronts do not show (#3024), one line each and counted by what stands in the way: the shop
    /// away from every street wall (a courtyard, an upper floor's or a mall's point), the building no shop candidate (its type, hall
    /// or site), its main door off the street, or no front or too few of them on the wall by the shop.
    /// </summary>
    private static void Missing((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid) at, int i, List<DoorSpot> fronts, List<DoorSpot> doors,
        ConcurrentDictionary<string, List<BuildingFootprint.StreetFront>> streetFronts, Tally t, ConcurrentBag<string> lines)
    {
        var (id, tile, _, _) = at;
        var b = tile.Buildings[i];
        var map = BuildingTypes.For(tile);
        string key = $"{id.E}_{id.N}_{i}";
        string rule = StreetShops.Why?.GetValueOrDefault(key) ?? "no rule ran";
        var runs = streetFronts.GetValueOrDefault(key) ?? [];
        var left = fronts.ToList();
        foreach (var h in StreetShops.HeldBy(tile, i))
        {
            if (h.Kind == ShopFrontKind.None) continue;
            var kind = StreetShops.Localise(h.Kind, StreetShops.PlaceAt(tile, h.X, h.Z));
            int own = left.FindIndex(d => d.Front == kind);
            if (own >= 0) { left.RemoveAt(own); continue; }
            var p = new Vector2(h.X, h.Z);
            float wall = 99f, run = 0f;
            foreach (var r in runs)
            {
                float along = new Vector2(-r.Normal.Y, r.Normal.X).Dot(p), gap = Math.Max(0, Math.Max(r.S0 - along, along - r.S1));
                float off = new Vector2(gap, r.Normal.Dot(p) - r.Offset).Length();
                if (off < wall) (wall, run) = (off, r.S1 - r.S0);
            }
            var hall = Venues.HallOf(map, i);
            int units = doors.Count(d => d.Unit && d.Venue == 0), dining = map.DiningOf(i).Count;
            string why = runs.Count == 0 ? "the building faces no street"
                : wall > DeepM ? $"over {DeepM:F0} m in from the street wall"
                : map.TypeOf(i) != BuildingType.None ? "a typed building (a landmark, a brand)"
                : hall != VenueType.None ? $"a hall venue ({hall})"
                : b.Kind is not (BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Other) ? $"a {b.Kind} building"
                : fronts.Count > 0 ? dining > 0 ? "a venue and too few fronts" : "too few fronts"
                : dining > 0 ? units > 0 ? "a venue, units without a front" : "a venue, no unit"
                : units > 0 ? "units without a front" : "no unit, no front";
            t.Missing[why] = t.Missing.GetValueOrDefault(why) + 1;
            var (e, n) = ShopLeafPairs.Lv95(id, h.X, h.Z);
            lines.Add(FormattableString.Invariant($"  {(BuildingFootprint.EndShops ? "" : "one side: ")}missing [{why}] {key} EGID {b.Egid} {b.Kind} {kind} at {e:F0},{n:F0}, {wall:F0} m from a {run:F0} m street wall; {InteriorGenerator.Storeys(b).Count} storeys, {doors.Count} doors, {units} units, {fronts.Count} fronts, {left.Count} of them another shop's, {dining} dining; {rule}"));
        }
    }

    /// <summary>
    /// The street walls of a block planned with shops that show hardly any glass (#3024): which wall of its plan each is (the main
    /// door's, the opposite one, an end), and whether the block is planned as one box or as wings.
    /// </summary>
    private static void BareWalls((TileId Id, BuildingTile Tile, RoadTile? Roads, ChunkGrid? Grid) at, Footprint fp, BuildingTypeMap map, List<DoorSpot> doors,
        ConcurrentDictionary<string, List<BuildingFootprint.StreetFront>> streetFronts, Tally t, ConcurrentBag<string> lines)
    {
        int i = fp.Key.Index;
        var b = at.Tile.Buildings[i];
        string key = $"{at.Id.E}_{at.Id.N}_{i}";
        if (!doors.Any(d => d.Unit) || !streetFronts.TryGetValue(key, out var runs)) return;
        bool dining = map.DiningOf(i).Count > 0;
        var flats = InteriorGenerator.ApartmentTypeFor(fp, b.Kind, InteriorGenerator.Storeys(b).Count, false);
        if (flats != BuildingType.MixedUse && !(flats != BuildingType.None && dining)) return;
        string? plan = null;
        foreach (var r in runs)
        {
            float len = r.S1 - r.S0;
            if (len < 6f) continue;
            var along = new Vector2(-r.Normal.Y, r.Normal.X);
            bool On(DoorSpot d) => new Vector2(d.Outward.X, d.Outward.Z).Dot(r.Normal) > 0.9f && Math.Abs(r.Normal.Dot(new Vector2(d.Position.X, d.Position.Z)) - r.Offset) < 1f
                && along.Dot(new Vector2(d.Position.X, d.Position.Z)) is var s && s > r.S0 - 0.5f && s < r.S1 + 0.5f;
            float glass = doors.Where(On).Sum(d => d.Span);
            if (glass > 0.25f * len) continue;
            if (plan == null)
            {
                int wings = PlanOutline.Wings(b, fp.Center, fp.AxisU, fp.Width, fp.Depth)?.Count ?? 0;
                if (wings > 0) InteriorGenerator.StreetUnits(fp, b, flats, dining);
                plan = wings == 0 ? "a box" : InteriorGenerator.WingFailure is { } fail ? $"a box, its {wings} wings: {fail}" : $"{wings} wings";
            }
            float v = r.Normal.Dot(fp.AxisV);
            string side = v < -0.7f ? "front" : v > 0.7f ? "back" : "end";
            string kind = plan.StartsWith("a box", StringComparison.Ordinal) ? plan == "a box" ? "a box" : "a box, its wings do not plan" : "wings";
            lock (t.Bare) t.Bare[$"{kind}, {side}"] = t.Bare.GetValueOrDefault($"{kind}, {side}") + (int)len;
            var mid = r.Normal * r.Offset + along * ((r.S0 + r.S1) / 2);
            var (e, n) = ShopLeafPairs.Lv95(at.Id, mid.X, mid.Y);
            lines.Add(FormattableString.Invariant($"  {(BuildingFootprint.EndShops ? "" : "one side: ")}bare [{kind}, {side}] {key} EGID {b.Egid} {b.Kind} {len:F0} m at {e:F0},{n:F0}, street {r.Street:F0} m, glass {glass:F0} m; plan {fp.Width:F0} x {fp.Depth:F0}: {plan}"));
        }
    }

    /// <summary>A mapped shop's point this far in from every street wall is a courtyard's, an upper floor's or a mall's, m.</summary>
    private const float DeepM = 15f;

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
        var prints = Prints(at, touched);
        var doors = prints.Where(fp => fp != null).SelectMany(fp => fp!.Extra.Prepend(fp.Door with
        {
            Venue = map.VenueOf(fp.Door.Index) + 1 is var v && fp.Extra.Any(e => e.Venue == v) ? 0 : v,
        })).ToArray();
        t.Ms = sw.Elapsed.TotalMilliseconds;
        var street = BuildingFootprint.StreetInFront(roads);
        string stem = $"{id.E}_{id.N}"; // as BuildingKey writes it, a leaf's stand-in too
        foreach (var d in doors)
        {
            if (d.Width <= 0) continue;
            if (VenueFront.Has(d) && tile.Houses is { } rows && rows[d.Index] is { } houses)
            {
                var n = new Vector2(d.Outward.X, d.Outward.Z);
                var p = new Vector2(d.Position.X, d.Position.Z);
                float room = BuildingFootprint.JointRoom(BuildingFootprint.JointsOf(tile.Buildings[d.Index], houses), n, n.Dot(p), new Vector2(-n.Y, n.X).Dot(p));
                if (room < d.Span - 0.6f) t.Joined++;
            }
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
            if (k.StartsWith(stem + "_", StringComparison.Ordinal) && !Beside.Contains(k[..k.IndexOf('|')])) t.Unplaced[why] = t.Unplaced.GetValueOrDefault(why) + 1;
        // the mapped shops shown: a building's fronts of a kind, as many as it holds of it (a corner shop's two windows show one shop)
        var byBuilding = doors.Where(d => d.Width > 0).ToLookup(d => d.Index);
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            var held = StreetShops.HeldBy(tile, i).Where(h => h.Kind != ShopFrontKind.None)
                .Select(h => StreetShops.Localise(h.Kind, StreetShops.PlaceAt(tile, h.X, h.Z))).ToList();
            if (held.Count == 0 || Beside.Contains($"{stem}_{i}")) continue;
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
            if (pass is "all" or "all, one side") Missing(at, i, fronts, byBuilding[i].ToList(), streetFronts, t, lines);
        }
        foreach (var (k, runs) in streetFronts)
        {
            if (!k.StartsWith(stem + "_", StringComparison.Ordinal) || Beside.Contains(k)) continue;
            foreach (var r in runs)
            {
                var mid = r.Normal * r.Offset + new Vector2(-r.Normal.Y, r.Normal.X) * ((r.S0 + r.S1) / 2);
                if (StreetShops.PlaceAt(tile, mid.X, mid.Y) is SettlementClass.OldTown or SettlementClass.CityCentre) t.FrontM += r.S1 - r.S0;
            }
        }
        t.GlassM = doors.Where(d => VenueFront.Has(d) && street(d.Position, d.Outward) <= StreetShops.FacingM
            && StreetShops.PlaceAt(tile, d.Position.X, d.Position.Z) is SettlementClass.OldTown or SettlementClass.CityCentre).Sum(d => d.Span);
        t.Invented -= t.Shown;
        var streetOf = BuildingFootprint.StreetOf(roads);
        var dressed = doors.Where(ShopDress.Has).ToList();
        foreach (var d in dressed.Where(d => d.Unit))
        {
            string where = $"{StreetShops.PlaceAt(tile, d.Position.X, d.Position.Z)} {(streetOf(d.Position, d.Outward) is not { } st ? "no street" : StreetShops.IsMain(st.Class) ? "main" : "side")}";
            t.Streets[where] = t.Streets.GetValueOrDefault(where) + 1;
        }
        // the trades of the fronts the map does not name: each building's fronts less the shops it holds, second windows with their shop
        foreach (var g in dressed.GroupBy(d => (d.Index, d.Front)))
        {
            int held = StreetShops.HeldBy(tile, g.Key.Index).Count(h => StreetShops.Localise(h.Kind, StreetShops.PlaceAt(tile, h.X, h.Z)) == g.Key.Front);
            int left = g.Count(d => BuildingFootprint.PlainWhy!.GetValueOrDefault(BuildingFootprint.PlainKey($"{stem}_{d.Index}", d)) != BuildingFootprint.SecondFront) - held;
            if (left > 0) t.Signs[g.Key.Front.ToString()] = t.Signs.GetValueOrDefault(g.Key.Front.ToString()) + left;
        }
        var signs = dressed.Select(d => (At: new Vector2(d.Position.X, d.Position.Z), d.Index, d.Front)).ToList();
        var variants = StreetShops.SignVariants(signs);
        for (int i = 0; i < signs.Count; i++)
        {
            var near = Enumerable.Range(0, signs.Count).Where(j => signs[j].Index != signs[i].Index && signs[j].Front == signs[i].Front
                && signs[j].At.DistanceTo(signs[i].At) < StreetShops.RepeatM).ToList();
            if (near.Count > 0) t.Repeats++;
            if (!near.Any(j => variants[j] == variants[i])) continue;
            t.RepeatsLeft++;
            t.SameWord[signs[i].Front.ToString()] = t.SameWord.GetValueOrDefault(signs[i].Front.ToString()) + 1;
        }
        if (pass is "all" or "all, one side")
            Parallel.ForEach(prints, fp => { if (fp != null) BareWalls(at, fp, map, byBuilding[fp.Key.Index].ToList(), streetFronts, t, lines); });
        // the level shops only the new rules front, with their LV95: somewhere to stand for a picture or a walk (--interiorcheck --at)
        foreach (var d in doors.Where(d => d.Unit && ShopDress.Has(d) && d.Span >= VenueFront.MinSpan && d.Steps == 0))
        {
            string key = $"{stem}_{d.Index}@{d.Position.X:F1},{d.Position.Z:F1}";
            if (pass == "before") Fronted.TryAdd(key, 0);
            else if (pass == "all" && !Fronted.ContainsKey(key) && d.Front is not (ShopFrontKind.Office or ShopFrontKind.Vacant))
            {
                var (e, n) = ShopLeafPairs.Lv95(id, d.Position.X + d.Outward.X * 2, d.Position.Z + d.Outward.Z * 2);
                lines.Add(FormattableString.Invariant($"  new shop {stem} #{d.Index}/{d.Slot} --at {e:F1},{n:F1} front {d.Span:F1} m {d.Front}"));
            }
        }
        if (!rooms) return t;
        // the buildings holding a dining venue, with a shop's front or none: every room of theirs reached, on both sets of rules
        Parallel.ForEach(touched.Where(i => map.DiningOf(i).Count > 0), i =>
        {
            Interlocked.Increment(ref t.VenuePlans);
            var l = InteriorGenerator.Generate(tile, i, roads, grid);
            if (l == null) { lines.Add($"  {pass}: no plan for {stem} #{i} {tile.Buildings[i].Kind}, holding a dining venue"); return; }
            if (InteriorValidator.Validate(l) is not { Count: > 0 } wrong) return;
            Interlocked.Increment(ref t.VenueInvalid);
            var own = doors.Where(d => d.Index == i && d.Venue > 0).Select(d => $"door {d.Slot} venue {d.Venue} span {d.Span:F1}");
            lines.Add($"  {pass}: venue plan {stem} #{i} {l.Kind} {l.Type} does not validate: {string.Join("; ", wrong.Take(3))} ({string.Join(", ", own)})");
        });
        var mainY = doors.Where(d => d.Slot == 0).GroupBy(d => d.Index).ToDictionary(g => g.Key, g => g.First().Position.Y);
        Parallel.ForEach(doors.Where(d => d.Width > 0 && (d.Unit || d.Slot == 0)).GroupBy(d => d.Index), g =>
        {
            var why = InteriorGenerator.DoorWhy = [];
            var l = InteriorGenerator.Generate(tile, g.Key, roads, grid);
            InteriorGenerator.DoorWhy = null;
            if (l == null) { lines.Add($"  {pass}: no plan for {stem} #{g.Key} {tile.Buildings[g.Key].Kind}, with a door of its own"); return; }
            if (g.Any(ShopDress.Has) && InteriorValidator.Validate(l) is { Count: > 0 } wrong)
            {
                Interlocked.Increment(ref t.Invalid);
                lines.Add($"  {pass}: plan {stem} #{g.Key} {l.Type} does not validate: {string.Join("; ", wrong.Take(2))}");
            }
            BuildingKey.TryParse($"{id}_{g.Key}", out var building);
            var outline = BuildingFootprint.Compute(tile, g.Key, roads, grid) is { } foot ? InteriorGenerator.OutlineOf(foot, tile.Buildings[g.Key]) : null;
            foreach (var d in g)
            {
                var e = l.EntranceOf(new DoorKey(building, d.Slot).ToString());
                string kind = d.Venue > 0 ? d.Unit ? "a venue's" : "a venue's main" : !d.Unit ? "main" : !ShopDress.Has(d) ? "a plain unit's" : d.Front == ShopFrontKind.Office ? "an office's" : "a shop's";
                lock (t) t.Own[kind] = (t.Own.GetValueOrDefault(kind).All + 1, t.Own.GetValueOrDefault(kind).Shut + (e == null ? 1 : 0));
                if (e == null && !(d.Unit && ShopDress.Has(d)))
                    lines.Add($"  {pass}: own door shut, {kind}: {stem} #{g.Key} door {d.Slot} front {d.Span:F1} m, plan {l.Type} [{why.GetValueOrDefault(new DoorKey(building, d.Slot).ToString(), "?")}]");
                if (!ShopDress.Has(d)) continue;
                int? behind = e == null ? null : InteriorGenerator.EntryRoom(l.GroundFloor.Rooms, e);
                if (!d.Unit)
                {
                    // a main-door front: the building's own plan is behind it (a shop's room, a house's hall)
                    lock (t)
                    {
                        if (behind == null) t.MainShut++; else t.MainOpen++;
                        string room0 = behind is int m ? l.GroundFloor.Rooms[m].Type.ToString() : "nothing";
                        t.Behind[room0] = t.Behind.GetValueOrDefault(room0) + 1;
                    }
                    continue;
                }
                if (e == null || !InteriorGenerator.ShopBehind(l, e)) t.Stripped.Enqueue(d);
                if (e == null || behind is not int room)
                {
                    Interlocked.Increment(ref t.Locked);
                    lines.Add($"  {pass}: no doorway behind {stem} #{g.Key} door {d.Slot} at {d.Position.X:F0},{d.Position.Z:F0}, front {d.Span:F1} m {d.Front}, plan {l.Type} [{why.GetValueOrDefault(new DoorKey(building, d.Slot).ToString(), "never tried")}]{Near(l, BuildingFootprint.Compute(tile, g.Key, roads, grid), d)}");
                    continue;
                }
                var (depth, area) = InteriorGenerator.Behind(l.GroundFloor.Rooms[room], e);
                string? fault = InteriorGenerator.DoorwayFault(l, outline, e);
                string how = why.GetValueOrDefault(e.Door, "planned");
                lock (t)
                {
                    if (how is "a shop's doorway fitted" or "a recess to a shop's door")
                    {
                        t.Late++;
                        lines.Add(FormattableString.Invariant($"  {pass}: {how} behind {stem} #{g.Key} door {d.Slot}, {InteriorGenerator.DoorGap(l, e).Gap:F1} m from its door, room {depth:F1} m deep"));
                    }
                    if (fault != null)
                    {
                        if (fault.StartsWith("crosses")) t.Crossing++; else t.Outside++;
                        lines.Add($"  {pass}: a doorway that {fault} behind {stem} #{g.Key} door {d.Slot} ({how}), front {d.Span:F1} m {d.Front}, plan {l.Type}");
                    }
                    (t.DepthLeast, t.AreaLeast) = (Math.Min(t.DepthLeast, depth), Math.Min(t.AreaLeast, area));
                    if (depth < InteriorGenerator.ShopDepthMin || area < InteriorGenerator.ShopAreaMin)
                    {
                        t.Small++;
                        lines.Add($"  {pass}: a room {depth:F1} m deep, {area:F0} m2 behind {stem} #{g.Key} door {d.Slot}, front {d.Span:F1} m {d.Front}");
                    }
                    if (l.EntranceFloor(e) != l.Below) t.WrongLevel++;
                    if (mainY.TryGetValue(g.Key, out float y) && Math.Abs(d.Position.Y - y) > 0.35f) t.StoopsHigh++;
                }
                Interlocked.Increment(ref t.Opened);
                if (l.GroundFloor.Rooms[room].Type != RoomType.Shop) Interlocked.Increment(ref t.WrongRoom);
            }
        });
        return t;
    }
}
