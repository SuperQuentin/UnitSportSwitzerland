using System.Globalization;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Interiors;

/// <summary>
/// A drawn house on the Earth's leaves (#3269): an L-shaped house turned off the axes gets a drawing, read in both ways the game
/// reads one (a custom interior's file, the approved export), and must come out with the same rooms in the same place as on the
/// flat tile. The self-test copies a synthetic house through the Earth, at Geneva and in the far east, where the leaf's frame is
/// turned against LV95 by the convergence of the meridians. <c>--houselayoutcheck leaves --chunks dir --leaves dir --tiles E_N,...</c>
/// does it with real houses of those tiles; <c>--houselayoutcheck lost --chunks dir --leaves dir</c> lists the houses whose EGID has
/// a solid on the flat tiles and none on the leaves.
/// </summary>
public partial class HouseLayoutCheck
{
    /// <summary>How far a drawn room's side may stand from the flat map's, m.</summary>
    private const double SamePlace = 0.1;

    private sealed record Planned(string Rooms, string All, SortedDictionary<string, double[]> Boxes, string Wall, double DoorX, double DoorZ, string? House);

    /// <summary>The synthetic house of the quick tier.</summary>
    private void OnLeaves()
    {
        foreach (var (e, n) in new[] { (2499500.0, 1118500.0), (2828500.0, 1168500.0) })
            foreach (float turn in new[] { 25f, 115f, 205f, 295f })
            {
                var flatId = TileId.FromLv95(e, n);
                var b = LShape(500, 500, turn);
                var leafId = LeafStandIn.Id(CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 0), LeafFrames.LeafLevel));
                var moved = (float[])b.Triangles.Clone();
                for (int k = 0; k + 2 < moved.Length; k += 3)
                {
                    var (ve, vn) = flatId.Global(moved[k], moved[k + 2]);
                    var (x, z) = GlobalPos.Lv95In(leafId, ve, vn);
                    (moved[k], moved[k + 2]) = ((float)x, (float)z);
                }
                var c = new Building { Kind = b.Kind, Egid = b.Egid, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = moved };
                Both($"L turned {turn} at {e:F0},{n:F0}", b.Egid, new BuildingTile { Id = flatId, Buildings = [b] }, 0, null, null,
                    new BuildingTile { Id = leafId, Profile = RulesProfileId.Switzerland, Buildings = [c] }, 0, null, null, sameWall: true);
            }
    }

    /// <summary>Plans one house from one drawing on both maps, through both ways in, and compares them.</summary>
    private bool Both(string what, uint egid, BuildingTile flat, int fi, RoadTile? fr, ChunkGrid? fg, BuildingTile leaf, int li, RoadTile? lr, ChunkGrid? lg, bool sameWall)
    {
        var o = BuildingOutline.Compute(flat.Buildings[fi], flat.Id);
        if (Draw(o, egid) is not { } h) return false;
        var wrong = h.Validate(o.LocalRings());
        if (wrong.Count > 0) { if (sameWall) Check(false, $"{what}: the drawing breaks the web's rules: {wrong[0]}"); return false; }
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "houselayoutleaf_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        var read = HouseLayouts.Read;
        HouseLayouts.Read = p => System.IO.File.Exists(p) ? System.IO.File.ReadAllText(p) : null;
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, $"{egid}.json"), h.ToJson());
            string export = System.IO.Path.Combine(dir, "house-layouts.export");
            System.IO.File.WriteAllText(export, $"{{\"layouts\":[{h.ToJson()}]}}");
            foreach (bool custom in new[] { true, false })
            {
                HouseLayouts.CustomDir = custom ? dir : null;
                HouseLayouts.Path = custom ? null : export;
                _warned.Clear();
                string way = $"{what}, {(custom ? "custom interior" : "approved layout")}";
                var a = PlanOf(flat, fi, fr, fg, h);
                var b = PlanOf(leaf, li, lr, lg, h);
                if (a?.House == null) { Check(!sameWall, $"{way}: flat, not planned from the drawing: {string.Join("; ", _warned)}"); return !sameWall; }
                if (b?.House == null) { Check(false, $"{way}: leaf, not planned from the drawing: {string.Join("; ", _warned)}"); continue; }
                Check(a.House == b.House, $"{way}: another drawing on the leaf");
                foreach (var (map, p) in new[] { ("flat", a), ("leaf", b) })
                    Check(h.Floors[0].Rooms.All(r => p.Boxes.ContainsKey(r.Type)), $"{way}: {map}, a drawn room is missing, the ground floor holds {p.All}");
                Check(a.Rooms == b.Rooms, $"{way}: rooms {a.Rooms} on the flat tile, {b.Rooms} on the leaf");
                double off = 0, drawn = 0;
                foreach (var (type, box) in a.Boxes)
                {
                    if (!b.Boxes.TryGetValue(type, out var other)) continue;
                    var room = h.Floors[0].Rooms.First(r => r.Type == type).Points;
                    double[] want = [room.Min(p => p[0]), room.Min(p => p[1]), room.Max(p => p[0]), room.Max(p => p[1])];
                    for (int k = 0; k < 4; k++) { off = Math.Max(off, Math.Abs(box[k] - other[k])); drawn = Math.Max(drawn, Math.Abs(want[k] - other[k])); }
                }
                Check(off <= SamePlace, $"{way}: a room's side stands {off:F2} m from the flat tile's");
                Check(!sameWall || a.Wall == b.Wall, $"{way}: the front wall is {a.Wall} on the flat tile, {b.Wall} on the leaf");
                double door = Math.Sqrt((a.DoorX - b.DoorX) * (a.DoorX - b.DoorX) + (a.DoorZ - b.DoorZ) * (a.DoorZ - b.DoorZ));
                GD.Print(string.Format(CultureInfo.InvariantCulture, "[houselayout] {0}: yaw {1:F1}, rooms {2}, sides within {3:F3} m of the flat tile's and {4:F2} m of the drawing's, front {5} and {6}, doors {7:F2} m apart",
                    way, h.YawDeg, b.Rooms, off, drawn, a.Wall, b.Wall, door));
            }
            return true;
        }
        finally
        {
            HouseLayouts.CustomDir = null;
            HouseLayouts.Path = null;
            HouseLayouts.Read = read;
            System.IO.Directory.Delete(dir, true);
        }
    }

    /// <summary>The plan's rooms in the drawing's own frame, read back through LV95.</summary>
    private static Planned? PlanOf(BuildingTile tile, int i, RoadTile? roads, ChunkGrid? grid, HouseLayout h)
    {
        var l = InteriorGenerator.Generate(tile, i, roads, grid);
        if (l == null || BuildingFootprint.Compute(tile, i, roads, grid) is not { } fp) return null;
        (double X, double Z) Local(double x, double z)
        {
            return h.ToLocal(Lv95(tile.Id, x, z));
        }
        var boxes = new SortedDictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var r in l.GroundFloor.Rooms)
        {
            var type = r.Type.ToString();
            if (h.Floors[0].Rooms.All(q => q.Type != type)) continue;
            if (!boxes.TryGetValue(type, out var box)) boxes[type] = box = [double.MaxValue, double.MaxValue, double.MinValue, double.MinValue];
            foreach (var c in r.Corners())
            {
                var at = fp.Center + fp.AxisU * c.X + fp.AxisV * c.Y;
                var (x, z) = Local(at.X, at.Y);
                (box[0], box[1], box[2], box[3]) = (Math.Min(box[0], x), Math.Min(box[1], z), Math.Max(box[2], x), Math.Max(box[3], z));
            }
        }
        var d = fp.Door;
        var (dx, dz) = Local(d.Position.X, d.Position.Z);
        var (ox, oz) = Local(d.Position.X + d.Outward.X, d.Position.Z + d.Outward.Z);
        string wall = Math.Abs(ox - dx) > Math.Abs(oz - dz) ? (ox > dx ? "x+" : "x-") : oz > dz ? "z+" : "z-";
        return new Planned(string.Join(",", boxes.Keys), string.Join(", ", l.Floors.Select((f, k) => $"floor {k - l.Below}: " + string.Join(" ", f.Rooms.Select(r => $"{r.Type}{(r.Piece ? "(piece)" : "")}")))), boxes, wall, dx, dz, l.House);
    }

    /// <summary>
    /// A drawing for an L-shaped outline: a living room over its whole side, a kitchen in the short wing, a door between them, the
    /// front door on the long wall away from the notch. Null for any other shape: nothing in it is symmetric, so a wrong turn shows.
    /// </summary>
    private static HouseLayout? Draw(BuildingOutline o, uint egid)
    {
        var rings = o.LocalRings();
        if (rings.Count != 1) return null;
        var c = new List<(double X, double Z)>();
        var ring = rings[0];
        for (int i = 0; i < ring.Length; i++)
        {
            var (p, q, r) = (ring[(i + ring.Length - 1) % ring.Length], ring[i], ring[(i + 1) % ring.Length]);
            double ax = q.X - p.X, az = q.Z - p.Z, bx = r.X - q.X, bz = r.Z - q.Z;
            double la = Math.Sqrt(ax * ax + az * az), lb = Math.Sqrt(bx * bx + bz * bz);
            if (la > 0.01 && lb > 0.01 && Math.Abs(ax * bz - az * bx) / (la * lb) > 0.1) c.Add(q);
        }
        if (c.Count != 6) return null;
        double x0 = c.Min(p => p.X), x1 = c.Max(p => p.X), z0 = c.Min(p => p.Z), z1 = c.Max(p => p.Z);
        bool Near(double a, double b) => Math.Abs(a - b) < 0.2;
        for (int i = 0; i < 6; i++)
            if (!Near(c[i].X, c[(i + 1) % 6].X) && !Near(c[i].Z, c[(i + 1) % 6].Z)) return null;
        var missing = new[] { (X: x0, Z: z0), (X: x1, Z: z0), (X: x1, Z: z1), (X: x0, Z: z1) }.Where(m => !c.Any(p => Near(p.X, m.X) && Near(p.Z, m.Z))).ToList();
        var notch = c.Where(p => !Near(p.X, x0) && !Near(p.X, x1) && !Near(p.Z, z0) && !Near(p.Z, z1)).ToList();
        if (missing.Count != 1 || notch.Count != 1) return null;
        var (mx, mz) = missing[0];
        var (rx, rz) = notch[0];
        double far = mx == x0 ? x1 : x0, long0 = mz == z0 ? z1 : z0;
        if (Math.Abs(far - rx) < 3.5 || Math.Abs(mx - rx) < 3 || Math.Abs(long0 - rz) < 3 || Math.Abs(mz - rz) < 1.5) return null;
        double mid = (rx + far) / 2, wing = (rz + long0) / 2;
        return new HouseLayout
        {
            Egid = egid, E = o.CenterE, N = o.CenterN, YawDeg = o.YawDeg,
            Floors =
            [
                new HouseFloor
                {
                    Level = 0,
                    Rooms =
                    [
                        HouseRoom.Rect(Math.Min(rx, far), z0, Math.Max(rx, far), z1, "Living"),
                        HouseRoom.Rect(Math.Min(rx, mx), Math.Min(rz, long0), Math.Max(rx, mx), Math.Max(rz, long0), "Kitchen"),
                    ],
                    Openings =
                    [
                        new HouseOpening { Kind = "door", X0 = rx, Z0 = wing - 0.45, X1 = rx, Z1 = wing + 0.45 },
                        new HouseOpening { Kind = "door", X0 = mid - 0.5, Z0 = long0, X1 = mid + 0.5, Z1 = long0 },
                        new HouseOpening { Kind = "window", X0 = mx, Z0 = wing - 0.5, X1 = mx, Z1 = wing + 0.5 },
                    ],
                },
            ],
        };
    }

    /// <summary>A 12 x 8 m L (its notch 6 x 4 m) with a floor, turned round its middle.</summary>
    private static Building LShape(float cx, float cz, float turnDeg, float height = 3)
    {
        float c = MathF.Cos(Mathf.DegToRad(turnDeg)), s = MathF.Sin(Mathf.DegToRad(turnDeg));
        float H = height;
        var t = new List<float>();
        void V(float u, float y, float v) => t.AddRange([cx + u * c - v * s, y, cz + u * s + v * c]);
        void Tri((float U, float V) a, float ya, (float U, float V) b, float yb, (float U, float V) e, float ye) { V(a.U, ya, a.V); V(b.U, yb, b.V); V(e.U, ye, e.V); }
        // three squares sharing whole sides, so the floor's boundary is the L
        foreach (var (u, v) in new[] { (-6f, -4f), (-6f, 0f), (0f, -4f) })
            foreach (float y in new[] { 0f, H })
            {
                Tri((u, v), y, (u + 6, v), y, (u + 6, v + 4), y);
                Tri((u, v), y, (u + 6, v + 4), y, (u, v + 4), y);
            }
        (float, float)[] ring = [(-6, -4), (0, -4), (6, -4), (6, 0), (0, 0), (0, 4), (-6, 4), (-6, 0)];
        for (int i = 0; i < ring.Length; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Length]);
            Tri(a, 0, b, 0, b, H);
            Tri(a, 0, b, H, a, H);
        }
        return new Building { Kind = BuildingKind.House, Egid = 777, Floors = 1, MinY = 0, MaxY = H, Triangles = t.ToArray() };
    }

    private static (double E, double N) Lv95(TileId id, double x, double z)
    {
        var p = GlobalPos.OfTile(id, x, 0, z).Lv95;
        return (p.E, p.N);
    }

    private static (double X, double Z) Middle(Building b)
    {
        float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
        for (int k = 0; k + 2 < b.Triangles.Length; k += 3)
        {
            (x0, x1) = (Math.Min(x0, b.Triangles[k]), Math.Max(x1, b.Triangles[k]));
            (z0, z1) = (Math.Min(z0, b.Triangles[k + 2]), Math.Max(z1, b.Triangles[k + 2]));
        }
        return ((x0 + x1) / 2, (z0 + z1) / 2);
    }

    /// <summary>Real L-shaped houses of <c>--tiles</c>, turned 15 to 75 degrees off the axes, three a tile.</summary>
    private void RealOnLeaves(string chunks, string leaves)
    {
        var src = new LocalChunkSource(chunks);
        var store = LeafStore.Open(leaves);
        int done = 0;
        foreach (var name in (CmdArgs.Value("--tiles") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = name.Split('_');
            var id = new TileId(int.Parse(p[0]), int.Parse(p[1]));
            if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } flat) { GD.Print($"[houselayout] {name}: no buildings"); continue; }
            var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            var grid = src.LoadChunkAsync(id).GetAwaiter().GetResult();
            int here = 0;
            for (int i = 0; i < flat.Buildings.Count && here < 3; i++)
            {
                var b = flat.Buildings[i];
                if (b.Egid == 0 || b.Kind != BuildingKind.House || flat.Buildings.Count(x => x.Egid == b.Egid) != 1) continue;
                var o = BuildingOutline.Compute(b, id);
                double turn = ((o.YawDeg % 90) + 90) % 90;
                if (turn is < 15 or > 75 || Draw(o, (uint)b.Egid) == null) continue;
                var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(o.CenterE, o.CenterN, 500), LeafFrames.LeafLevel);
                if (store.Get(key) is not { Heights: not null, Buildings.Buildings.Count: > 0 } content) continue;
                var stand = LeafCollision.Prepare(content, k => store.Get(k)?.Roads, neighbours: k => store.Get(k)).Stand;
                int li = stand.Buildings?.Buildings.FindIndex(x => x.Egid == b.Egid) ?? -1;
                if (li < 0) continue;
                if (Both($"EGID {b.Egid} ({id}_{i}, {key})", (uint)b.Egid, flat, i, roads, grid, stand.Buildings!, li, stand.Roads, stand.PlanGrid, sameWall: false)) { here++; done++; }
            }
            GD.Print($"[houselayout] {name}: {here} houses compared");
        }
        Check(done > 0, "no L-shaped house off the axes in these tiles");
    }

    /// <summary>The buildings of the flat tiles under the leaves whose EGID no solid carries on them: <c>egid;kind;e;n;the EGID of the leaf's solid there</c>.</summary>
    private void Lost(string chunks, string leaves)
    {
        var src = new LocalChunkSource(chunks);
        var store = LeafStore.Open(leaves);
        var held = new HashSet<ulong>();
        var tiles = new Dictionary<CubeKey, BuildingTile>();
        var flat = new HashSet<TileId>();
        foreach (var key in store.Keys)
        {
            if (store.Sections(key, LeafKind.Buildings)?.Buildings is not { Buildings.Count: > 0 } raw) continue;
            var tile = tiles[key] = LeafStandIn.Buildings(raw, LeafStandIn.Id(key));
            foreach (var b in tile.Buildings)
            {
                held.Add(b.Egid);
                var (x, z) = Middle(b);
                var (e, n) = Lv95(tile.Id, x, z);
                flat.Add(TileId.FromLv95(e, n));
            }
        }
        System.IO.Directory.CreateDirectory(Out);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(Out, "tiles.txt"), flat.Select(t => t.ToString()).Order(StringComparer.Ordinal));
        using var file = System.IO.File.CreateText(System.IO.Path.Combine(Out, "lost.csv"));
        var seen = new HashSet<ulong>();
        int lost = 0, merged = 0;
        foreach (var id in flat.OrderBy(t => t.ToString(), StringComparer.Ordinal))
        {
            if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } tile) continue;
            foreach (var b in tile.Buildings)
            {
                if (b.Egid == 0) continue;
                var (x, z) = Middle(b);
                var (e, n) = id.Global(x, z);
                var key = CubeKey.FromEcef(SwissGeodesy.ToEcef(e, n, 500), LeafFrames.LeafLevel);
                if (!tiles.TryGetValue(key, out var on) || !seen.Add(b.Egid) || held.Contains(b.Egid)) continue;
                lost++;
                var (lx, lz) = GlobalPos.Lv95In(on.Id, e, n);
                var there = on.Buildings.FirstOrDefault(s => s.Covers((float)lx, (float)lz));
                if (there != null) merged++;
                file.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{b.Egid};{b.Kind};{e:F1};{n:F1};{there?.Egid ?? 0}"));
            }
        }
        GD.Print($"[houselayout] {flat.Count} flat tiles under {tiles.Count} leaves with buildings: {seen.Count} EGIDs on the flat tiles, {lost} with no solid of their own on the leaves, {merged} of them under another solid ({Out}/lost.csv)");
    }
}
