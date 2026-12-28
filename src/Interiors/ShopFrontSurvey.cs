using System.Diagnostics;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>godot --headless --path . -- --shopfrontsurvey[,out.txt] --chunks D:/.../terrain_chunks [--tiles E_N,E_N...]</c> (#2261):
/// the ground-floor shops of real places, with street life S7's rules and without them (<see cref="StreetShops.Off"/>). For each
/// tile: its doors computed as the game does, the places its buildings' doors stand in, the blocks of flats planned with shops under
/// them, the glazed fronts (units' and shops' main doors) by kind, how many show a mapped OSM shop, and the doors' build time on and
/// off. Exits 1 when a town tile gains no front or a front breaks a rule (no kind, a venue's door dressed, a span under the
/// minimum). No window, no world.
/// </summary>
public static class ShopFrontSurvey
{
    public static bool Requested => Array.Exists(OS.GetCmdlineUserArgs(), a => a.StartsWith("--shopfrontsurvey", StringComparison.Ordinal));

    /// <summary>The default tiles: Geneva's old town and Rues Basses, Lausanne's Cité and Flon, Onex, Jussy, Ovronnaz.</summary>
    private static readonly string[] Default = ["2500_1117", "2500_1118", "2538_1152", "2537_1152", "2496_1115", "2509_1121", "2584_1110"];

    /// <summary>How far along the street a door serves its ground floor, m (#2573): a door per 15 m of front leaves no point further.</summary>
    public const float DoorReach = 7.5f;

    /// <summary>A building's roof in its plan frame, a letter per 3 m where a wing is planned, '#' where the roof has none (#3024).</summary>
    private static void WingMap(System.Text.StringBuilder sb, BuildingTile tile, int index, RoadTile? roads, ChunkGrid? grid)
    {
        const float step = 3f;
        var b = tile.Buildings[index];
        if (BuildingFootprint.Compute(tile, index, roads, grid) is not { } fp) return;
        PlanOutline.StreetWingNotes = [];
        var units = InteriorGenerator.StreetUnits(fp, b, BuildingType.MixedUse, false);
        sb.AppendLine("      units: " + string.Join("; ", units.Select(u => FormattableString.Invariant($"{u.X0:F1},{u.Z0:F1}..{u.X1:F1},{u.Z1:F1}"))));
        if (PlanOutline.StreetWingNotes.Count > 0) sb.AppendLine("      small wings: " + string.Join("; ", PlanOutline.StreetWingNotes));
        PlanOutline.StreetWingNotes = null;
        if ((InteriorGenerator.StreetWings(fp, b) ?? PlanOutline.Wings(b, fp.Center, fp.AxisU, fp.Width, fp.Depth)) is not { } wings
            || PlanOutline.Grid(b, fp.Center, fp.AxisU, fp.Width, fp.Depth, PlanOutline.Cell) is not { } roof) return;
        sb.AppendLine($"      plan {fp.Width:F0} x {fp.Depth:F0} m, u {fp.AxisU.X:F2},{fp.AxisU.Y:F2}, centre {fp.Center.X:F0},{fp.Center.Y:F0}; wings " +
                      string.Join(", ", wings.Select((w, k) => $"{(char)('A' + k)} {w.X1 - w.X0:F0}x{w.Z1 - w.Z0:F0}")) +
                      $"; street back {fp.StreetBack}, left {fp.StreetLeft}, right {fp.StreetRight} (the front is the first line)");
        for (float z = step / 2; z < fp.Depth; z += step)
        {
            var line = new System.Text.StringBuilder("      ");
            for (float x = step / 2; x < fp.Width; x += step)
            {
                int i = Math.Min((int)(x / PlanOutline.Cell), roof.GetLength(0) - 1), j = Math.Min((int)(z / PlanOutline.Cell), roof.GetLength(1) - 1);
                float px = x - fp.Width / 2, pz = z - fp.Depth / 2;
                int k = wings.FindIndex(w => px >= w.X0 && px <= w.X1 && pz >= w.Z0 && pz <= w.Z1);
                line.Append(k >= 0 ? (char)('A' + k) : roof[i, j] ? '#' : '.');
            }
            sb.AppendLine(line.ToString());
        }
    }

    private static double _frontM, _doorless;
    private static int _bare;

    /// <summary>
    /// The town's doorless ground floors (#2573): every wall run an old town's or a centre's street faces within
    /// <see cref="StreetShops.FacingM"/>, sampled every half metre, a sample doorless where no door facing that way (any building's)
    /// stands within <see cref="DoorReach"/>. Per tile the fronts' metres, the doorless ones, the buildings whose street fronts have no
    /// door at all, and the worst ten.
    /// </summary>
    private static void DoorlessFronts(StringBuilder sb, BuildingTile tile, DoorSpot[] doors,
        System.Collections.Concurrent.ConcurrentDictionary<string, List<BuildingFootprint.StreetFront>> fronts, Dictionary<string, string> reasons)
    {
        var byCause = new Dictionary<string, (double Front, double Bare, int Count)>();
        var bySide = new Dictionary<string, (double Front, double Bare)>();
        var real = doors.Where(d => d.Width > 0f).ToArray();
        string stem = Terrain.Leaves.LeafTileName.FileStem(tile.Id);
        double total = 0, bare = 0;
        int noDoor = 0;
        var worst = new List<(int Index, float Front, float Bare, SettlementClass Place)>();
        for (int i = 0; i < tile.Buildings.Count; i++)
        {
            if (!fronts.TryGetValue($"{stem}_{i}", out var runs) || runs.Count == 0) continue;
            float front = 0, open = 0;
            bool any = false;
            var place = SettlementClass.OpenCountry;
            var main0 = real.FirstOrDefault(d => d.Index == i && d.Slot == 0);
            var mainOut = new Vector2(main0.Outward.X, main0.Outward.Z);
            foreach (var r in runs)
            {
                var t = new Vector2(-r.Normal.Y, r.Normal.X);
                float open0 = open, front0 = front;
                var mid = r.Normal * r.Offset + t * ((r.S0 + r.S1) / 2);
                place = StreetShops.PlaceAt(tile, mid.X, mid.Y);
                if (place is not (SettlementClass.OldTown or SettlementClass.CityCentre)) continue;
                front += r.S1 - r.S0;
                for (float s = r.S0 + 0.25f; s < r.S1; s += 0.5f)
                {
                    var q = r.Normal * r.Offset + t * s;
                    bool served = false;
                    foreach (var d in real)
                    {
                        if (new Vector2(d.Outward.X, d.Outward.Z).Dot(r.Normal) < 0.5f) continue;
                        if (new Vector2(d.Position.X - q.X, d.Position.Z - q.Y).LengthSquared() > DoorReach * DoorReach) continue;
                        served = true;
                        if (d.Index == i) any = true;
                        break;
                    }
                    if (!served) open += 0.5f;
                }
                // which side of the building: the main door's, its back or an end
                string side = r.Normal.Dot(mainOut) > 0.7f ? "main-door side" : r.Normal.Dot(mainOut) < -0.7f ? "back" : "end";
                var s0 = bySide.GetValueOrDefault(side);
                bySide[side] = (s0.Front + front - front0, s0.Bare + open - open0);
                any |= real.Any(d => d.Index == i && Math.Abs(r.Normal.Dot(new Vector2(d.Position.X, d.Position.Z)) - r.Offset) < 0.6f
                                     && new Vector2(d.Outward.X, d.Outward.Z).Dot(r.Normal) > 0.85f);
            }
            if (front <= 0) continue;
            total += front;
            bare += open;
            // the cause, coarse: the kind, whether the ground floor is shop units, a front round the main door, or plain
            int unitDoors = real.Count(d => d.Index == i && d.Unit);
            string why = reasons.GetValueOrDefault($"{stem}_{i}", "");
            string cause = $"{tile.Buildings[i].Kind} " + (unitDoors > 0 ? "units" : why.Contains("units planned") ? "units planned, none placed"
                : real.Any(d => d.Index == i && d.Slot == 0 && d.Span > 0) ? "main-door front" : "plain");
            var c0 = byCause.GetValueOrDefault(cause);
            byCause[cause] = (c0.Front + front, c0.Bare + open, c0.Count + 1);
            if (!any) noDoor++;
            if (open > 0) worst.Add((i, front, open, place));
        }
        _frontM += total;
        _doorless += bare;
        _bare += noDoor;
        sb.AppendLine($"  doorless town fronts: {bare:F0} of {total:F0} m ({(total > 0 ? 100 * bare / total : 0):F1} %) further than {DoorReach} m from a door; " +
                      $"buildings with a street front and no door on it {noDoor}");
        foreach (var (side, v) in bySide.OrderByDescending(k => k.Value.Bare))
            sb.AppendLine($"    by side {side}: {v.Bare:F0} of {v.Front:F0} m doorless");
        foreach (var (cause, v) in byCause.OrderByDescending(k => k.Value.Bare))
            sb.AppendLine($"    by cause {cause}: {v.Count} buildings, {v.Bare:F0} of {v.Front:F0} m doorless");
        foreach (var w in worst.OrderByDescending(w => w.Bare).Take(10))
        {
            var b = tile.Buildings[w.Index];
            var first = real.FirstOrDefault(d => d.Index == w.Index && d.Slot == 0);
            sb.AppendLine($"    #{w.Index} {b.Kind} {w.Place}: {w.Bare:F0} of {w.Front:F0} m doorless, {real.Count(d => d.Index == w.Index)} doors " +
                          $"({real.Count(d => d.Index == w.Index && d.Unit)} unit), main door at {first.Position.X:F0},{first.Position.Z:F0} in the tile: " +
                          reasons.GetValueOrDefault($"{stem}_{w.Index}", "no rule ran"));
        }
    }

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string arg = args.First(a => a.StartsWith("--shopfrontsurvey", StringComparison.Ordinal));
        string outPath = arg.Contains(',') ? arg[(arg.IndexOf(',') + 1)..] : "test_output/shopfrontsurvey.txt";
        if (CmdArgs.Has("--estatedoors")) return EstateDoorSurvey.Run(outPath);   // #3145: an estate block's entrances
        if (CmdArgs.Has("--doorwalls")) return DoorWallSurvey.Run(outPath);   // #3070: the wall behind every door
        if (CmdArgs.Has("--reasons")) return ShopFrontReasons.Run(outPath);   // #2715: why a planned unit shows no front
        var src = new LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks");
        var names = (CmdArgs.Value("--tiles") ?? string.Join(',', Default)).Split(',', StringSplitOptions.RemoveEmptyEntries);
        var sb = new StringBuilder();
        bool ok = true;
        var allKinds = new Dictionary<ShopFrontKind, int>();
        // --why E,N: the buildings round a point, each with the rule that gave its ground floor shops or not
        if (CmdArgs.Value("--why") is { } why)
        {
            var parts = why.Split(',');
            double we = double.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            double wn = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            var wid = TileId.FromLv95(we, wn);
            var (wx, wz) = wid.Local(we, wn);
            var near = new Vector3((float)wx, 0, (float)wz);
            var wroads = src.LoadRoadsAsync(wid).GetAwaiter().GetResult();
            if (src.LoadBuildingsAsync(wid).GetAwaiter().GetResult() is { } wtile)
            {
                StreetShops.Why = new();
                // the game's ground: the stride-1 grid and the floor lift (#2271), as CachingChunkSource gives every peer
                var wgrid = src.LoadChunkAsync(wid).GetAwaiter().GetResult();
                Terrain.TownBlocks.Apply(wtile, src.LoadAddressesAsync(wid).GetAwaiter().GetResult()); Terrain.HouseRows.Read(wtile, src.LoadAddressesAsync(wid).GetAwaiter().GetResult());
                Terrain.FloorLift.Apply(wtile, wgrid, wroads);
                var wdoors = BuildingFootprint.ComputeDoors(wtile, wroads, wgrid);
                string stem = Terrain.Leaves.LeafTileName.FileStem(wid);
                sb.AppendLine($"why round {we:F0},{wn:F0} (tile {stem}, {wx:F0},{wz:F0}):");
                foreach (var g in wdoors.GroupBy(d => d.Index)
                             .Where(g => g.Any(d => (d.Position with { Y = 0 }).DistanceTo(near) < 60f))
                             .OrderBy(g => g.Min(d => (d.Position with { Y = 0 }).DistanceTo(near))))
                {
                    var b = wtile.Buildings[g.Key];
                    var (storeyH, storeys) = InteriorGenerator.Storeys(b);
                    string reason = StreetShops.Why.TryGetValue($"{stem}_{g.Key}", out var r) ? r : "no rule ran (no main door found on a street wall)";
                    var main = g.First(d => d.Slot == 0);
                    sb.AppendLine($"  #{g.Key} {b.Kind} {storeys} storeys of {storeyH:F2} m, {g.Count()} doors ({g.Count(d => d.Unit)} unit, {g.Count(ShopDress.Has)} dressed), " +
                                  $"main door {(main.Position with { Y = 0 }).DistanceTo(near):F0} m away: {reason}");
                    foreach (var d in g)
                        sb.AppendLine($"     door {d.Slot}: {d.Position.X - near.X:F0},{d.Position.Z - near.Z:F0} from the point, out {d.Outward.X:F1},{d.Outward.Z:F1}" +
                                      $"{(d.Unit ? " unit" : "")}{(d.Span > 0 ? $" front {d.Span:F1} m" : "")}{(d.Unit ? $" glass to {d.FrontTop:F2}, sill {d.Position.Y - b.FloorY:F2}" : "")}{(d.Venue > 0 ? $" venue {d.Venue - 1} {Venues.At(d.Venue - 1).Name}" : "")} {d.Front}");
                }
                // the walls by the point, whatever their doors (#2573): a plain ground floor may be a building whose doors
                // are all round the back, or far along its front
                sb.AppendLine("  walls within 25 m of the point:");
                for (int i = 0; i < wtile.Buildings.Count; i++)
                {
                    var t = wtile.Buildings[i].Triangles;
                    float best = float.MaxValue;
                    for (int k = 0; k + 2 < t.Length; k += 3)
                        best = Math.Min(best, new Vector2(t[k] - near.X, t[k + 2] - near.Z).Length());
                    if (best > 25f) continue;
                    var own = wdoors.Where(d => d.Index == i && d.Width > 0f).ToArray();
                    string nearest = own.Length == 0 ? "none" : $"{own.Min(d => (d.Position with { Y = 0 }).DistanceTo(near)):F0} m";
                    string reason = StreetShops.Why.TryGetValue($"{stem}_{i}", out var r) ? r : "no rule ran";
                    sb.AppendLine($"    #{i} {wtile.Buildings[i].Kind}, wall {best:F0} m off, {own.Length} doors, nearest {nearest}: {reason}");
                    WingMap(sb, wtile, i, wroads, wgrid);
                }
                StreetShops.Why = null;
            }
        }

        // the list's one-time load, then one discarded pass each way on the first tile (JIT, caches), so the per-tile
        // times below compare like with like
        var load = Stopwatch.StartNew();
        int listed = StreetShops.List.Count;
        sb.AppendLine($"list: {listed} mapped shops read in {load.Elapsed.TotalMilliseconds:F0} ms");
        if (names.Length > 0)
        {
            var p0 = names[0].Split('_');
            var id0 = new TileId(int.Parse(p0[0]), int.Parse(p0[1]));
            var roads0 = src.LoadRoadsAsync(id0).GetAwaiter().GetResult();
            foreach (bool offWarm in new[] { true, false })
            {
                StreetShops.Off = offWarm;
                if (src.LoadBuildingsAsync(id0).GetAwaiter().GetResult() is { } warm) BuildingFootprint.ComputeDoors(warm, roads0, null);
            }
            StreetShops.Off = false;
        }
        foreach (var name in names)
        {
            var p = name.Split('_');
            var id = new TileId(int.Parse(p[0]), int.Parse(p[1]));
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() == null) { sb.AppendLine($"{name}: no buildings"); continue; }

            // every pass on the game's tile: its town blocks and floor lift over the stride-1 grid, as CachingChunkSource
            // gives every peer (#2432: without them a lifted floor's stepped units counted here that the game never draws)
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            BuildingTile GameTile()
            {
                var t = src.LoadBuildingsAsync(id).GetAwaiter().GetResult()!;
                Terrain.TownBlocks.Apply(t, src.LoadAddressesAsync(id).GetAwaiter().GetResult()); Terrain.HouseRows.Read(t, src.LoadAddressesAsync(id).GetAwaiter().GetResult());
                Terrain.FloorLift.Apply(t, grid, roads);
                return t;
            }

            // off: as main (a fresh tile object, so no cache is shared)
            StreetShops.Off = true;
            var offTile = GameTile();
            var sw = Stopwatch.StartNew();
            var off = BuildingFootprint.ComputeDoors(offTile, roads, grid);
            double offMs = sw.Elapsed.TotalMilliseconds;
            StreetShops.Off = false;
            var tile = GameTile();
            sw.Restart();
            var on = BuildingFootprint.ComputeDoors(tile, roads, grid);
            double onMs = sw.Elapsed.TotalMilliseconds;
            // the street fronts and each building's shop rule again, on a fresh tile (#2573): the timed pass stays as the game runs it
            BuildingFootprint.StreetFronts = new();
            bool whyWas = StreetShops.Why != null;
            StreetShops.Why ??= new();
            BuildingFootprint.ComputeDoors(GameTile(), roads, grid);
            var streetFronts = BuildingFootprint.StreetFronts;
            var reasons = new Dictionary<string, string>(StreetShops.Why);
            BuildingFootprint.StreetFronts = null;
            if (!whyWas) StreetShops.Why = null;

            var places = new Dictionary<SettlementClass, int>();
            foreach (var d in on.Where(d => d.Slot == 0 && d.Width > 0))
            {
                var pl = StreetShops.PlaceAt(tile, d.Position.X, d.Position.Z);
                places[pl] = places.GetValueOrDefault(pl) + 1;
            }
            int offFronts = off.Count(VenueFront.Has), units = on.Count(d => d.Unit && ShopDress.Has(d)),
                mains = on.Count(d => !d.Unit && ShopDress.Has(d)), held = 0, mixedBlocks = on.Where(d => d.Unit && d.Venue == 0).Select(d => d.Index).Distinct().Count();
            var kinds = new Dictionary<ShopFrontKind, int>();
            foreach (var d in on.Where(ShopDress.Has))
            {
                kinds[d.Front] = kinds.GetValueOrDefault(d.Front) + 1;
                allKinds[d.Front] = allKinds.GetValueOrDefault(d.Front) + 1;
                if (StreetShops.HeldBy(tile, d.Index).Any(h => StreetShops.Localise(h.Kind, StreetShops.PlaceAt(tile, h.X, h.Z)) == d.Front)) held++;
            }
            int heldShops = Enumerable.Range(0, tile.Buildings.Count).Sum(i => StreetShops.HeldBy(tile, i).Count);
            sb.AppendLine($"{name}: {tile.Buildings.Count} buildings, places {string.Join(" ", places.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
            sb.AppendLine($"  fronts off {offFronts}, on {on.Count(VenueFront.Has)}: shop units {units} in {mixedBlocks} blocks, shops' main doors {mains}; " +
                          $"mapped shops in solids {heldShops}, fronts showing one {held}");
            // unit doors without glass (#2573): a ground storey too low for a front over the door (under 2.9 m) shows a plain door
            {
                var plain = on.Where(d => d.Unit && d.Width > 0 && d.Span <= 0 && d.Venue == 0).ToList();
                int low = plain.Count(d => InteriorGenerator.Storeys(tile.Buildings[d.Index]).Height < 2.9f);
                sb.AppendLine($"  unit doors {on.Count(d => d.Unit && d.Width > 0)}: plain (no glass, no venue) {plain.Count}, of them on a storey under 2.9 m {low}");
            }
            sb.AppendLine($"  kinds: {string.Join(", ", kinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
            sb.AppendLine($"  doors off {offMs:F0} ms, on {onMs:F0} ms");
            foreach (var d in on.Where(ShopDress.Has))
            {
                if (d.Venue > 0 || d.Span < VenueFront.DoorOnlySpan(d.Width) - 1e-3f || d.FrontTop <= d.Height) { ok = false; sb.AppendLine($"  BAD front {d.Index}/{d.Slot}: venue {d.Venue} span {d.Span:F1} top {d.FrontTop:F2}"); }
            }
            // a street-level view of the densest run of fronts: across the street from the front with most others within 40 m,
            // looking along the street at it (for --shot with --origin at the tile's NW corner: x = E - MinE, z = MaxN - N)
            var dressed = on.Where(ShopDress.Has).ToList();
            if (dressed.Count > 0)
            {
                var best = dressed.MaxBy(d => dressed.Count(o => o.Position.DistanceTo(d.Position) < 40f));
                var o = new Vector3(best.Outward.X, 0, best.Outward.Z).Normalized();
                var along = new Vector3(-o.Z, 0, o.X);
                var cam = best.Position + o * 9f - along * 10f;
                var look = best.Position + along * 3f - cam;
                float yaw = Mathf.RadToDeg(MathF.Atan2(-look.X, -look.Z));
                var (ce, cn) = id.Global(cam.X, cam.Z);
                var (e0, n0) = id.Global(0, 0);
                sb.AppendLine($"  shot: --origin {e0:F0},{n0:F0} --shot {cam.X:F1},g1.7,{cam.Z:F1},4,{yaw:F1},8,<png>   (camera E {ce:F0} N {cn:F0}, front {best.Front})");
                // the same front face on, from across the street, a little to one side
                var face = best.Position + o * 12f + along * 4f;
                var at = best.Position + Vector3.Up * 1.5f - face;
                float faceYaw = Mathf.RadToDeg(MathF.Atan2(-at.X, -at.Z));
                sb.AppendLine($"  front: {face.X:F1},g1.7,{face.Z:F1},0,{faceYaw:F1}");
            }
            // the units crooked rows add (#2432): the doors again without them; each unit front's street in front, old and new
            {
                BuildingFootprint.CrookedRows = false;
                var old = BuildingFootprint.ComputeDoors(GameTile(), roads, grid);
                BuildingFootprint.CrookedRows = true;
                var street = BuildingFootprint.StreetInFront(roads);
                var oldUnits = old.Where(d => d.Unit && ShopDress.Has(d)).ToList();
                var added = on.Where(d => d.Unit && ShopDress.Has(d) && !old.Any(o => o.Unit && o.Position.DistanceTo(d.Position) < 1.5f)).ToList();
                string Facing(List<DoorSpot> ds) => ds.Count == 0 ? "none" :
                    $"{ds.Count}: a street or lane within {StreetShops.FacingM:F0} m in front {ds.Count(d => street(d.Position, d.Outward) <= StreetShops.FacingM)}, " +
                    $"within 6 m {ds.Count(d => street(d.Position, d.Outward) <= 6f)}, vacant {ds.Count(d => d.Front == ShopFrontKind.Vacant)}";
                sb.AppendLine($"  unit fronts without crooked rows {Facing(oldUnits)}; added by them {Facing(added)}");
                foreach (var d in added)
                {
                    var (ge, gn) = id.Global(d.Position.X, d.Position.Z);
                    sb.AppendLine($"    added #{d.Index}/{d.Slot} E {ge:F1} N {gn:F1} out {d.Outward.X:F2},{-d.Outward.Z:F2} front {d.Span:F1} m {d.Front}, street {street(d.Position, d.Outward):F1} m");
                }
            }
            DoorlessFronts(sb, tile, on, streetFronts, reasons);
            bool town = places.Keys.Any(k => k is SettlementClass.OldTown or SettlementClass.CityCentre);
            if (town && units + mains == 0) { ok = false; sb.AppendLine("  BAD: a town tile with no shop front"); }
        }
        sb.AppendLine($"doorless town fronts, all tiles: {_doorless:F0} of {_frontM:F0} m ({(_frontM > 0 ? 100 * _doorless / _frontM : 0):F1} %), " +
                      $"buildings with a street front and no door on it {_bare}");
        sb.AppendLine($"all kinds: {string.Join(", ", allKinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        GD.Print($"RESULT shopfrontsurvey {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }
}
