using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using UnitSport.Terrain.Village;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--shopfrontsurvey,out.tsv --maindoors --leaves DIR [--tiles E_N,...] [--egids a,b]</c> (#3267): every building's main door on
/// the cube leaves over those tiles, aimed at the street alone and then at its register entrance
/// (<see cref="BuildingFootprint.RegisterMains"/>): how far it stands from the entrance, what it moved, and whether it came to stand
/// over a stoop too many, in a carriageway, against another building or in water. The table lists every building with an entrance;
/// <c>--egids</c> prints those buildings' doors.
/// </summary>
internal static class MainDoorSurvey
{
    private sealed class Count
    {
        public int Doors, None, Stoop, Steps, Road, Wall, Water, Fronts, Units, Windows, Cut;
        public readonly List<float> Off = [];
        public readonly HashSet<string> Bad = [];
        // the ways out of the main doors, and every fence, wall and hedge of the leaves, by tile-local LV95
        public readonly List<(TileId Leaf, Vector2 A, Vector2 B, string Who, bool Main)> Ways = [];
        public readonly List<(TileId Leaf, Vector2 A, Vector2 B, DressKind Kind)> Fences = [];
    }

    /// <summary>A main door's way is looked at this far out, or to the street, and is barred by a fence's middle within half a person of it, m; <see cref="WayNear"/> is told apart.</summary>
    private const float WayOut = 20f, WayNear = 6f, WayHalf = 0.35f;

    public static int Run(TileId[] ids, string dir, string outPath)
    {
        var store = LeafStore.Open(dir);
        var inside = ids.ToHashSet();
        var egids = (CmdArgs.Value("--egids") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToHashSet();
        Count was = new(), now = new();
        int leaves = 0, buildings = 0, known = 0, several = 0, moved1 = 0, moved5 = 0, otherWall = 0, noSection = 0;
        var why = new Dictionary<string, int>();
        var deep = new List<float>();
        var ms = new double[2];
        var shops = new List<string>();
        int without = 0, planned = 0;
        var shut = new List<string>();
        var halves = new List<string>();
        var covered = new SortedDictionary<int, int>();
        var many = new List<string>();
        int blind = 0;
        var bare = new List<string>();
        var broad = new List<string>();
        int kept = 0, shopBlocks = 0;
        bool rooms = CmdArgs.Has("--rooms");
        var rows = new StringBuilder("tile\tbuilding\tegid\tkind\tentrances\toff_before\toff_after\tmoved\tturned\te\tn\te0\tn0\toute\toutn\tsteps0\tsteps\n");
        foreach (var key in ShopLeafPairs.KeysOver(ids))
        {
            if (store.Get(key) is not { Heights: { } heights, Buildings.Buildings.Count: > 0 } content) continue;
            var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
            if (stand.Buildings is not { } tile) continue;
            leaves++;
            if (content.Addresses == null) noSection++;
            var water = content.Water is { } w ? LeafStandIn.Water(w, LeafFrames.Swiss.TransformOf(key), (1 << heights.Bits) + 1, stand.Nearest, stand.Grid) : null;
            var boxes = tile.Buildings.Select(Box).ToArray();
            var all = Enumerable.Range(0, tile.Buildings.Count).ToArray();
            Footprint?[] Doors(bool register)
            {
                BuildingFootprint.RegisterMains = register;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var prints = BuildingFootprint.Compute(tile, all, stand.Roads, stand.PlanGrid);
                ms[register ? 1 : 0] += clock.Elapsed.TotalMilliseconds;
                return prints;
            }
            _ = Doors(false);   // what is cached on the tile is paid here, not by the first of the two
            ms[0] = leaves == 1 ? 0 : ms[0];
            var before = Doors(false);
            var after = Doors(true);
            BuildingMeshBuilder.MeshData? Mesh(Footprint?[] prints, bool patched)
            {
                BuildingMeshBuilder.DoorPatchOff = !patched;
                var mesh = BuildingMeshBuilder.Build(tile, prints.SelectMany(p => p?.Doors ?? []).ToArray(), rows: tile.Houses);
                BuildingMeshBuilder.DoorPatchOff = false;
                return mesh;
            }
            var (mesh0, mesh1) = (Mesh(before, false), Mesh(after, true));
            var street = stand.Roads is { } net ? new RoadSurfaces(net, islands: false) : null;
            Vector2 Plan(Vector2 p) { var (pe, pn, _) = GlobalPos.OfTile(tile.Id, p.X, 0, p.Y).Lv95; var (px, pz) = ids[0].Local(pe, pn); return new((float)px, (float)pz); }
            Fences(was, before);
            Fences(now, after);
            void Fences(Count to, Footprint?[] prints)
            {
                var doors = DoorWarden.Openable(tile, prints.SelectMany(p => p?.Doors ?? []).ToArray());
                VillagePlan.OwnGateOnly = to == was;
                var items = VillageBuilder.Plan(stand.Id, tile, stand.Roads, stand.Grid, doors, out _);
                VillagePlan.OwnGateOnly = false;
                foreach (var it in items)
                {
                    if (it.Kind is not (DressKind.Hedge or DressKind.PicketFence or DressKind.RailFence or DressKind.StoneWall or DressKind.WallFence or DressKind.RetainingWall)) continue;
                    var half = new Vector2(MathF.Cos(it.Yaw), -MathF.Sin(it.Yaw)) * (it.Length / 2);
                    if (to == now && egids.Count > 0 && prints.Any(p => p != null && egids.Contains(tile.Buildings[p.Door.Index].Egid) && Flat(p).DistanceTo(it.At) < 15f))
                        GD.Print(FormattableString.Invariant($"[maindoors] near the asked: {it.Kind} at {Plan(it.At)}, {it.Length:F1} m"));
                    to.Fences.Add((tile.Id, Plan(it.At - half), Plan(it.At + half), it.Kind));
                }
            }
            for (int i = 0; i < all.Length; i++)
            {
                var b = tile.Buildings[i];
                var c = (boxes[i].Position + boxes[i].End) / 2;
                var (e, n, _) = GlobalPos.OfTile(tile.Id, c.X, 0, c.Y).Lv95;
                if (!inside.Contains(TileId.FromLv95(e, n)) || before[i] is not { } old || after[i] is not { } fresh) continue;
                buildings++;
                var points = Enumerable.Range(0, b.EntrancePoints.Length / 2).Select(k => new Vector2(b.EntrancePoints[2 * k], b.EntrancePoints[2 * k + 1])).ToArray();
                float off0 = Add(was, old, "before"), off1 = Add(now, fresh, "after");
                Halves(was, old, mesh0, false);
                Halves(now, fresh, mesh1, true);
                Covered();
                Shops(old, fresh);
                if (old.Doors.Any(d => d.Unit && ShopDress.Has(d))) shopBlocks++;
                if (fresh.KeptStreetDoor) { kept++; bare.Add(FormattableString.Invariant($"kept: EGID {b.Egid} {b.Kind}, {old.Doors.Count(d => d.Unit && ShopDress.Has(d))} fronts, {off1:F0} m off its entrance")); }
                if (points.Length == 0 || b.Estate != EstateRule.Form.None) continue;
                known++;
                if (points.Length > 1) several++;
                float move = Flat(old).DistanceTo(Flat(fresh)), turn = old.Door.Outward.Dot(fresh.Door.Outward);
                if (move > 1) moved1++;
                if (move > 5) moved5++;
                // --rooms: the plan behind every main door that moved has a doorway for it, and drops none another door had
                if (rooms && move > 1)
                {
                    planned++;
                    BuildingFootprint.RegisterMains = false;
                    var plan0 = InteriorGenerator.Generate(tile, i, stand.Roads, stand.PlanGrid);
                    BuildingFootprint.RegisterMains = true;
                    var plan1 = InteriorGenerator.Generate(tile, i, stand.Roads, stand.PlanGrid);
                    int Shut(InteriorLayout? l, Footprint fp) => fp.Doors.Count(d => d.Width > 0 && !d.Vehicle && d.Level == 0 && l?.EntranceOf(d.KeyIn(tile.Id).ToString()) == null);
                    bool main = plan1?.EntranceOf(fresh.Door.KeyIn(tile.Id).ToString()) != null;
                    int s0 = Shut(plan0, old), s1 = Shut(plan1, fresh);
                    if (!main || s1 > s0) shut.Add(FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} {b.Kind}: main door {(main ? "has its doorway" : "without a doorway")}, street doors without one {s0} -> {s1}"));
                }
                if (turn < 0.9f) otherWall++;
                foreach (var p in points) if (b.Covers(p.X, p.Y)) deep.Add(Inner(b, p)); else deep.Add(-1);
                if (off1 > 4)
                {
                    string reason = Why(tile, i, stand.Roads, stand.PlanGrid, old);
                    why[reason] = why.GetValueOrDefault(reason) + 1;
                }
                var at = GlobalPos.OfTile(tile.Id, fresh.Door.Position.X, 0, fresh.Door.Position.Z);
                var (de, dn, _) = at.Lv95;
                var (oe, on, _) = GlobalPos.OfTile(tile.Id, old.Door.Position.X, 0, old.Door.Position.Z).Lv95;
                var ahead = Flat(fresh) + new Vector2(fresh.Door.Outward.X, fresh.Door.Outward.Z).Normalized() * 10;
                var (ae, an, _) = GlobalPos.OfTile(tile.Id, ahead.X, 0, ahead.Y).Lv95;
                rows.AppendLine(FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}\t{i}\t{b.Egid}\t{b.Kind}\t{points.Length}\t{off0:F1}\t{off1:F1}\t{move:F1}\t{turn:F2}\t{de:F1}\t{dn:F1}\t{oe:F1}\t{on:F1}\t{(ae - de) / 10:F2}\t{(an - dn) / 10:F2}\t{old.Door.Steps}\t{fresh.Door.Steps}"));
                if (egids.Contains(b.Egid)) GD.Print(FormattableString.Invariant($"[maindoors] EGID {b.Egid} {b.Kind} {LeafTileName.FileStem(tile.Id)}_{i}: main door moves {move:F1} m to {de:F1},{dn:F1}, facing turned to {turn:F2}; off its entrance {off0:F1} -> {off1:F1} m, sill {old.Door.Position.Y:F2} -> {fresh.Door.Position.Y:F2}"));

                // the windows gone under the patches of all this building's doors, and the ground floor's left
                void Covered()
                {
                    if (mesh1 == null) return;
                    int gone = 0;
                    foreach (var d in fresh.Doors)
                    {
                        if (d.Width <= 0 || d.Span > 0 || d.Entrance != null || d.Level != 0) continue;
                        var (touched, _, columns) = BuildingMeshBuilder.WindowsAt(tile, mesh1, d);
                        gone += touched;
                        if (columns > 1) broad.Add(FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} {b.Kind}: a {(d.Slot == fresh.Door.Slot ? "main" : d.Vehicle ? "vehicle" : d.Unit ? "shop" : "side")} door {d.Width:F1} m wide over {columns} columns"));
                    }
                    covered[gone] = covered.GetValueOrDefault(gone) + 1;
                    if (gone == 0) return;
                    int row = BuildingMeshBuilder.WindowGrids(b, tile.Houses is { } h && i < h.Length ? h[i] : null, BuildingPlace.Of(tile, i).Seed).Sum(g => Mathf.RoundToInt(g.Length * g.Scale / BuildingMeshBuilder.WindowSpacing));
                    bool none = row > 0 && gone >= row;   // a barn's or a hall's openings are no storey grid: not known (row 0)
                    if (none) blind++;
                    if (gone <= 2 && !none) return;
                    many.Add(FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} {b.Kind} at {e:F0},{n:F0}: {gone} windows covered of {row} columns{(none ? ", none left" : "")}, doors {fresh.Doors.Count(d => d.Width > 0 && d.Span <= 0 && d.Level == 0)}"));
                }

                // the windows the main door's frame touches, and those that still show beside it; a shop's front hides its wall
                void Halves(Count to, Footprint fp, BuildingMeshBuilder.MeshData? mesh, bool say)
                {
                    if (mesh == null || fp.Door.Width <= 0 || fp.Door.Span > 0 || fp.Door.Entrance != null) return;
                    var (touched, cut, _) = BuildingMeshBuilder.WindowsAt(tile, mesh, fp.Door);
                    if (touched > 0) to.Windows++;
                    if (cut == 0) return;
                    to.Cut++;
                    if (say) halves.Add(FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} {b.Kind} at {e:F0},{n:F0}: {cut} of {touched} windows"));
                }

                // the shop fronts this building no longer has: taken by the main door, or gone; one left without any is told apart
                void Shops(Footprint a, Footprint z)
                {
                    var had = a.Doors.Where(x => x.Unit && ShopDress.Has(x)).ToArray();
                    var has = z.Doors.Where(x => x.Unit && ShopDress.Has(x)).ToArray();
                    if (has.Length >= had.Length) return;
                    Vector2 At(DoorSpot d) => new(d.Position.X, d.Position.Z);
                    bool taken = had.Any(d => At(d).DistanceTo(Flat(z)) < d.Span / 2 + z.Door.Width / 2 + 0.5f);
                    var lost = had.Where(d => d.Venue > 0 && z.Doors.All(x => x.Venue != d.Venue)).Select(d => d.Venue).Distinct().ToArray();
                    if (has.Length == 0) { without++; bare.Add($"EGID {b.Egid} {Rule(false)}"); bare.Add($"EGID {b.Egid} {Rule(true)}"); }
                    shops.Add(FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} at {e:F0},{n:F0}: fronts {had.Length} -> {has.Length}, shop doors {a.Doors.Count(x => x.Unit)} -> {z.Doors.Count(x => x.Unit)}, {(taken ? "the main door stands where one was" : "none under the main door")}, venues without a door {lost.Length}, entrance {points.Length}"));
                }

                // what the shop rule and the plan say of this building under either door rule
                string Rule(bool register)
                {
                    var asked = StreetShops.Why;
                    StreetShops.Why = new();
                    BuildingFootprint.RegisterMains = register;
                    var fp = BuildingFootprint.Compute(tile, i, stand.Roads, stand.PlanGrid);
                    var plan = InteriorGenerator.Generate(tile, i, stand.Roads, stand.PlanGrid);
                    string rule = string.Join(" | ", StreetShops.Why.Values);
                    StreetShops.Why = asked;
                    BuildingFootprint.RegisterMains = true;
                    var ground = plan?.GroundFloor.Rooms.GroupBy(r => r.Type).Select(g => $"{g.Count()} {g.Key}");
                    return FormattableString.Invariant($"by the {(register ? "register" : "street")}: {fp?.Width:F0} x {fp?.Depth:F0} m, shops below {fp?.GroundShops}, {fp?.Doors.Count()} doors, plan {plan?.Type}, wings {InteriorGenerator.WingFailure ?? "planned"}, ground floor {string.Join(", ", ground ?? [])}; {rule}");
                }

                float Add(Count to, Footprint fp, string pass)
                {
                    var d = fp.Door;
                    to.Units += fp.Doors.Count(x => x.Unit);
                    to.Fronts += fp.Doors.Count(x => x.Unit && ShopDress.Has(x));
                    if (d.Width <= 0) { to.None++; return float.NaN; }
                    to.Doors++;
                    if (d.Steps > 0) to.Steps++;
                    var outward = new Vector2(d.Outward.X, d.Outward.Z).Normalized();
                    foreach (var o in DoorWarden.Openable(tile, fp.Doors.ToArray()))
                    {
                        if (o.Vehicle || o.Width <= 0 || o.Level != 0) continue;
                        var from = new Vector2(o.Position.X, o.Position.Z);
                        var way = new Vector2(o.Outward.X, o.Outward.Z).Normalized();
                        float reach = 0.3f;
                        while (reach < WayOut && street?.OnRoad(from.X + way.X * reach, from.Y + way.Y * reach) != true) reach += 0.25f;
                        to.Ways.Add((tile.Id, Plan(from + way * 0.3f), Plan(from + way * reach),
                            FormattableString.Invariant($"{LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} {b.Kind} at {e:F0},{n:F0} {(o.Slot == d.Slot ? "main" : "other")} door"), o.Slot == d.Slot));
                    }
                    var foot = Flat(fp) + outward * BuildingFootprint.DoorFoot;
                    void Bad(ref int count, string what)
                    {
                        count++;
                        to.Bad.Add($"{what} {LeafTileName.FileStem(tile.Id)}_{i} EGID {b.Egid} at {e:F0},{n:F0}");
                    }
                    if (d.Steps == BuildingFootprint.MaxStoopSteps && Drop(d, stand.PlanGrid, tile.Id) > BuildingFootprint.MaxStoopDrop + 0.01f) Bad(ref to.Stoop, "over a stoop");
                    if (BuildingFootprint.OpensOnto(tile, BuildingTypes.For(tile), i, stand.Roads, foot) is { } onto)
                    {
                        if (onto == "in a carriageway") Bad(ref to.Road, onto); else Bad(ref to.Wall, onto);
                    }
                    if (water != null && !float.IsNaN(water.Level[WaterTile.Index(Math.Clamp((int)(foot.X / 2), 0, WaterTile.Size - 1), Math.Clamp((int)(foot.Y / 2), 0, WaterTile.Size - 1))])) Bad(ref to.Water, "in water");
                    if (points.Length == 0 || b.Estate != EstateRule.Form.None) return float.NaN;
                    float off = points.Min(p => p.DistanceTo(Flat(fp)));
                    to.Off.Add(off);
                    return off;
                }
            }
        }
        BuildingFootprint.RegisterMains = true;
        File.WriteAllText(outPath, rows.ToString());
        GD.Print($"[maindoors] {leaves} leaves over {ids.Length} tiles ({noSection} without an address section), {buildings} buildings; {known} with a register entrance of their own, {several} with more than one");
        foreach (var (name, c) in new[] { ("the street", was), ("the register", now) })
        {
            var o = c.Off.Order().ToArray();
            if (o.Length == 0) o = [float.NaN];
            GD.Print(FormattableString.Invariant($"[maindoors] by {name}: to the entrance median {o[o.Length / 2]:F2} m, 90 % within {o[(int)(o.Length * 0.9)]:F1} m, within 1 m {o.Count(x => x < 1)}, within 4 m {o.Count(x => x < 4)} of {o.Length}; doors {c.Doors}, none {c.None}, with steps {c.Steps}, over a 3-step stoop {c.Stoop}, in a carriageway {c.Road}, against a building {c.Wall}, in water {c.Water}; standing over a window {c.Windows}, a window cut by the frame {c.Cut}; shop units {c.Units}, fronts {c.Fronts}; {ms[c == was ? 0 : 1]:F0} ms"));
        }
        GD.Print($"[maindoors] moved over 1 m {moved1}, over 5 m {moved5}, to a wall facing another way {otherWall}");
        foreach (var (name, c) in new[] { ("the street", was), ("the register", now) })
        {
            var barred = Barred(c);
            GD.Print($"[maindoors] by {name}: a fence, wall or hedge across the way at {barred.Count(x => x.Contains("main door"))} of {c.Ways.Count(w => w.Main)} main doors (within {WayNear} m {barred.Count(x => x.Contains("main door") && x.Contains("near"))}) and {barred.Count(x => x.Contains("other door"))} of {c.Ways.Count(w => !w.Main)} others (within {WayNear} m {barred.Count(x => x.Contains("other door") && x.Contains("near"))}); {barred.Count(x => x.Contains("another leaf"))} by another leaf's alone; {c.Fences.Count} pieces");
            foreach (string line in barred.OrderByDescending(x => x.Contains("main door")).Take(c == now ? 60 : 0)) GD.Print($"[maindoors]   barred: {line}");
        }
        deep.Sort();
        if (deep.Count > 0) GD.Print(FormattableString.Invariant($"[maindoors] the {deep.Count} entrances: outside their solid {deep.Count(x => x < 0)}, inside to 1 m of a wall {deep.Count(x => x is >= 0 and < 1)}, 1-2.5 m {deep.Count(x => x is >= 1 and < 2.5f)}, 2.5-4 m {deep.Count(x => x is >= 2.5f and < 4)}, deeper {deep.Count(x => x >= 4)}"));
        foreach (var (r, k) in why.OrderByDescending(p => p.Value)) GD.Print($"[maindoors]   still over 4 m off, {k}: {r}");
        foreach (string bad in now.Bad.Except(was.Bad).Order().Take(40)) GD.Print($"[maindoors]   new: {bad}");
        GD.Print($"[maindoors]   no longer: {was.Bad.Except(now.Bad).Count()}");
        GD.Print($"[maindoors] windows covered per building: {string.Join(", ", covered.Select(c => $"{c.Key}: {c.Value}"))}; no window column left {blind}");
        foreach (string line in many.OrderByDescending(m => m.Contains("none left")).Take(60)) GD.Print($"[maindoors]   covered: {line}");
        foreach (string line in halves.Take(40)) GD.Print($"[maindoors]   cut: {line}");
        GD.Print($"[maindoors] buildings with fewer shop fronts {shops.Count}, left without any {without}");
        GD.Print($"[maindoors] keep the street's door for their shops or their way in: {kept}, of {shopBlocks} buildings with shop fronts");
        GD.Print($"[maindoors] one door over more than one window column: {broad.Count} doors, main {broad.Count(x => x.Contains("a main"))}, on {broad.Select(x => x.Split(':')[0]).Distinct().Count()} buildings");
        foreach (string line in broad.Take(60)) GD.Print($"[maindoors]   broad: {line}");
        foreach (string line in bare.Take(60)) GD.Print($"[maindoors]   bare: {line}");
        foreach (string line in shops.Take(60)) GD.Print($"[maindoors]   fewer: {line}");
        if (rooms) GD.Print($"[maindoors] planned {planned} buildings whose main door moved: main doors without a doorway {shut.Count(x => x.Contains("without a doorway"))}, more street doors shut in {shut.Count}");
        foreach (string line in shut.Take(60)) GD.Print($"[maindoors]   shut: {line}");
        // judged on all the tiles together: a small one's few fronts say little
        bool ok = !shut.Any(x => x.Contains("without a doorway")) && !now.Bad.Except(was.Bad).Any() && now.None <= was.None && now.Cut == 0 && now.Fronts >= was.Fronts * 0.99f;
        GD.Print($"RESULT maindoors {(ok ? "PASS" : "FAIL")}");
        return ok ? 0 : 1;
    }

    /// <summary>The main doors whose way out a fence, wall or hedge crosses, its own leaf's first.</summary>
    private static List<string> Barred(Count c)
    {
        const float cell = 16f;
        static (int, int) Cell(Vector2 p) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell));
        var fences = c.Fences.ToLookup(f => Cell((f.A + f.B) / 2));
        var barred = new List<string>();
        foreach (var w in c.Ways)
        {
            var (x, y) = Cell((w.A + w.B) / 2);
            var across = Enumerable.Range(0, 25).SelectMany(k => fences[(x + k % 5 - 2, y + k / 5 - 2)]).Select(f =>
            {
                var near = Geometry2D.GetClosestPointsBetweenSegments(w.A, w.B, f.A, f.B);
                return (f.Kind, Own: f.Leaf == w.Leaf, Off: near[0].DistanceTo(near[1]), Out: near[0].DistanceTo(w.A));
            }).Where(f => f.Off < WayHalf).OrderBy(f => f.Own ? 0 : 1).ThenBy(f => f.Out).ToArray();
            if (across.Length > 0) barred.Add(FormattableString.Invariant($"{w.Who}: {across[0].Kind} {across[0].Out:F1} m out{(across[0].Out < WayNear ? ", near" : "")}{(across[0].Own ? "" : ", of another leaf")}"));
        }
        return barred;
    }

    private static Vector2 Flat(Footprint fp) => new(fp.Door.Position.X, fp.Door.Position.Z);

    private static Rect2 Box(Building b)
    {
        var lo = new Vector2(float.MaxValue, float.MaxValue);
        var hi = -lo;
        for (int k = 0; k + 2 < b.Triangles.Length; k += 3) { var p = new Vector2(b.Triangles[k], b.Triangles[k + 2]); (lo, hi) = (lo.Min(p), hi.Max(p)); }
        return new Rect2(lo, hi - lo);
    }

    /// <summary>How far a point inside a solid lies from its outline, m, to 0.25 m and 6 m at most.</summary>
    private static float Inner(Building b, Vector2 p)
    {
        for (float r = 0.25f; r < 6f; r += 0.25f)
            for (int a = 0; a < 16; a++)
                if (Vector2.FromAngle(a * Mathf.Tau / 16) * r + p is var q && !b.Covers(q.X, q.Y)) return r;
        return 6f;
    }

    private static float Drop(DoorSpot d, ChunkGrid? grid, TileId id)
    {
        if (grid == null) return 0;
        var at = d.Position + d.Outward * BuildingFootprint.FrontReach;
        var (e, n) = id.Global(at.X, at.Z);
        return d.Position.Y - (float)grid.SampleMeshHeight(e, n);
    }

    private static string Why(BuildingTile tile, int i, RoadTile? roads, ChunkGrid? grid, Footprint old)
    {
        var trace = BuildingFootprint.ExtraTrace = [];
        BuildingFootprint.Compute(tile, [i], roads, grid);
        BuildingFootprint.ExtraTrace = null;
        if (old.Door.Vehicle) return "a barn's or a garage's own door";
        if (BuildingTypes.For(tile).TypeOf(i) != BuildingType.None) return "a landmark";
        return trace.Any(t => t.Why == BuildingFootprint.NoWall) ? "no wall within 4 m wide enough for the door" : "a works' site, or no place at the entrance takes a door";
    }
}
