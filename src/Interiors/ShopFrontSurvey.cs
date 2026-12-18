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

    public static int Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string arg = args.First(a => a.StartsWith("--shopfrontsurvey", StringComparison.Ordinal));
        string outPath = arg.Contains(',') ? arg[(arg.IndexOf(',') + 1)..] : "test_output/shopfrontsurvey.txt";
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
                Terrain.TownBlocks.Apply(wtile);
                Terrain.FloorLift.Apply(wtile, wgrid, wroads);
                var wdoors = BuildingFootprint.ComputeDoors(wtile, wroads, wgrid);
                string stem = Terrain.Leaves.LeafTileName.FileStem(wid);
                sb.AppendLine($"why round {we:F0},{wn:F0} (tile {stem}, {wx:F0},{wz:F0}):");
                foreach (var g in wdoors.GroupBy(d => d.Index)
                             .Where(g => g.Any(d => (d.Position with { Y = 0 }).DistanceTo(near) < 60f))
                             .OrderBy(g => g.Min(d => (d.Position with { Y = 0 }).DistanceTo(near))))
                {
                    var b = wtile.Buildings[g.Key];
                    var (_, storeys) = InteriorGenerator.Storeys(b);
                    string reason = StreetShops.Why.TryGetValue($"{stem}_{g.Key}", out var r) ? r : "no rule ran (no main door found on a street wall)";
                    var main = g.First(d => d.Slot == 0);
                    sb.AppendLine($"  #{g.Key} {b.Kind} {storeys} storeys, {g.Count()} doors ({g.Count(d => d.Unit)} unit, {g.Count(ShopDress.Has)} dressed), " +
                                  $"main door {(main.Position with { Y = 0 }).DistanceTo(near):F0} m away: {reason}");
                    foreach (var d in g)
                        sb.AppendLine($"     door {d.Slot}: {d.Position.X - near.X:F0},{d.Position.Z - near.Z:F0} from the point, out {d.Outward.X:F1},{d.Outward.Z:F1}" +
                                      $"{(d.Unit ? " unit" : "")}{(d.Span > 0 ? $" front {d.Span:F1} m" : "")} {d.Front}");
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
                Terrain.TownBlocks.Apply(t);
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
            bool town = places.Keys.Any(k => k is SettlementClass.OldTown or SettlementClass.CityCentre);
            if (town && units + mains == 0) { ok = false; sb.AppendLine("  BAD: a town tile with no shop front"); }
        }
        sb.AppendLine($"all kinds: {string.Join(", ", allKinds.OrderByDescending(k => k.Value).Select(k => $"{k.Key} {k.Value}"))}");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, sb.ToString());
        GD.Print(sb.ToString());
        GD.Print($"RESULT shopfrontsurvey {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }
}
