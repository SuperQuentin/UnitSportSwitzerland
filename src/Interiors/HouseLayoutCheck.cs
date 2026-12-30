using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>--houselayoutcheck</c> (#1186): a house drawn on the web and approved is the interior the game plans. A box
/// house, square and then turned, gets a two-storey layout (hall with a stair, living room, kitchen; landing,
/// bedrooms, bathroom) through <see cref="HouseLayouts"/>; the real generator must plan it, the game's validator
/// pass it, the mesh build. A layout that does not fit (turned 45 degrees off the box) leaves the generated
/// interior; withdrawing a layout makes the stored plan stale. No world; prints a RESULT line.
/// <c>--houselayoutcheck &lt;house-layouts.json&gt; --chunks &lt;dir&gt;</c> plans every layout of an export on its real
/// building from the tiles instead, and fails on any the game would not use. The plans are written as SVG to
/// <c>test_output/houselayout/</c>. The argument may also be one <see cref="HouseLayout"/> file or a folder of them
/// (<c>assets/custom_interiors</c>, #2486), planned under the custom rules; the self-test plans a custom interior with
/// every extra room type and checks the order (custom, approved, generated).
/// </summary>
public partial class HouseLayoutCheck : Node
{
    public static bool Requested => CmdArgs.Has("--houselayoutcheck");

    private int _failures;
    private const string Out = "test_output/houselayout";
    private readonly List<string> _warned = new();

    public override void _Ready()
    {
        HouseLayouts.Warn = m => { _warned.Add(m); GD.Print("[houselayout] warned: " + m); };
        string? ask = CmdArgs.Value("--houselayoutcheck", notFlag: true), leaves = CmdArgs.Value("--leaves", notFlag: true);
        if (ask is "leaves" or "lost" or "places" && leaves != null)
        {
            string chunks = CmdArgs.Value("--chunks", notFlag: true) ?? "terrain_chunks";
            if (ask == "lost") Lost(chunks, leaves);
            else if (ask == "places") Places(chunks, leaves);
            else RealOnLeaves(chunks, leaves);
        }
        else if (ask is { } file) Files(file, CmdArgs.Value("--chunks", notFlag: true) ?? "terrain_chunks");
        else
        {
            foreach (float turn in new[] { 0f, 30f, 90f })
                House(turn);
            Angled();
            Custom();
            OnLeaves();
            MovedDoor();
        }
        HouseLayouts.Set([]);
        HouseLayouts.SetCustom([]);
        GD.Print($"[houselayout] RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
        GetTree().Quit(_failures == 0 ? 0 : 1);
    }

    private void Check(bool ok, string what)
    {
        if (ok) return;
        _failures++;
        GD.Print($"[houselayout] FAILED: {what}");
    }

    private void House(float turnDeg)
    {
        var id = new TileId(2594, 1120);
        var b = Box(500, 500, 12, 8, 6, turnDeg);
        var tile = new BuildingTile { Id = id, Buildings = [b] };
        var o = BuildingOutline.Compute(b, id);
        var layout = Layout(o);
        var drawn = layout.Validate(o.LocalRings());
        Check(drawn.Count == 0, $"turn {turnDeg}: the drawn layout breaks the web's rules: {string.Join("; ", drawn)}");

        HouseLayouts.Set([layout]);
        var l = InteriorGenerator.Generate(tile, 0, null, null);
        string at = $"turn {turnDeg} (box {o.Length:F1} x {o.Width:F1}, yaw {o.YawDeg:F0})";
        if (l == null) { Check(false, $"{at}: no plan"); return; }
        Check(l.House == layout.Hash(), $"{at}: planned without the drawn layout ({l.Floors.Count} floors)");
        Check(l.Floors.Count == 2 && l.Below == 0, $"{at}: {l.Floors.Count} floors, {l.Below} below, want 2 and 0");
        // the hall's stair is carved out as a lane of its own: count the rooms by type, not the pieces
        Check(l.Floors.Count == 2 && l.Floors[0].Rooms.Select(r => r.Type).Distinct().Count() == 3 && l.Floors[1].Rooms.Count == 4,
            $"{at}: rooms {string.Join("/", l.Floors.Select(f => f.Rooms.Count))}, want 3 types / 4");
        Check(l.Floors[0].AllFlights().Count() == 1 && l.Floors.Count > 1 && l.Floors[1].Holes.Count == 1, $"{at}: no stair with its hole above");
        Check(l.Floors[0].Rooms.Any(r => r.Type == RoomType.Kitchen) && l.Floors.Last().Rooms.Count(r => r.Type == RoomType.Bedroom) == 2,
            $"{at}: room types lost");
        Check(l.GroundFloor.Rooms.Any(r => r.Openings.Any(x => x.Kind == OpeningKind.Entry)), $"{at}: no entry");
        Check(l.Floors.All(f => f.Rooms.Any(r => r.Openings.Any(x => x.Kind == OpeningKind.Window))), $"{at}: a floor without windows");
        var problems = InteriorValidator.Validate(l);
        Check(problems.Count == 0, $"{at}: the game's validator: {string.Join("; ", problems.Take(4))}");
        Check(l.Furniture.Count > 0, $"{at}: not furnished");
        // a drawn house has no core: its first room is furnished like any other (#2486)
        Check(BareRooms(l).Count == 0, $"{at}: bare rooms {string.Join(", ", BareRooms(l).Select(b => $"{b.Room.Type} on {b.Floor}"))}");
        try { InteriorMeshBuilder.Build(l); }
        catch (Exception ex) { Check(false, $"{at}: the mesh builder threw {ex.GetType().Name}: {ex.Message}"); }
        Check(l.Matches(b, l.Group), $"{at}: the stored plan is stale at once");
        Svg($"box_turned_{turnDeg:F0}", l);

        // a restaurant OSM has in the building takes no room of it (#3269)
        var inn = new VenueRecord("n1", VenueType.Restaurant, o.CenterE, o.CenterN, VenueFix.Inside, VenueFlags.None, 0, "", "Inn");
        var held = InteriorGenerator.Generate(BuildingFootprint.Compute(tile, 0, null, null)!, b, dining: [inn]);
        Check(held.House == layout.Hash() && held.Floors[0].Rooms.Select(r => r.Type).SequenceEqual(l.Floors[0].Rooms.Select(r => r.Type)),
            $"{at}: a restaurant took rooms of the drawn house: {string.Join(" ", held.Floors[0].Rooms.Select(r => r.Type))}");

        // its own street door and its sign go too; with a room drawn for it (a custom interior) they stay, the door into that room. The same for a shop
        var plainFp = BuildingFootprint.Compute(tile, 0, null, null)!;
        DoorSpot Behind(int slot) => plainFp.Door with
        {
            Slot = slot, Unit = true, Span = 3f, FrontTop = 2.6f, Outward = -plainFp.Door.Outward,
            Position = new Vector3(2 * plainFp.Center.X - plainFp.Door.Position.X, plainFp.Door.Position.Y, 2 * plainFp.Center.Y - plainFp.Door.Position.Z),
        };
        foreach (bool venue in new[] { true, false })
        {
            string unit = venue ? "restaurant" : "shop";
            var own = venue ? Behind(1) with { Venue = 1 } : Behind(1);
            var with1 = plainFp with { Extra = [own] };
            string key = new DoorKey(with1.Key, 1).ToString();
            Check(DrawnDoors.Of(layout, with1.Doors) is [{ Slot: 0 }], $"{at}: the {unit}'s own door stays on the drawn house");
            Check(DrawnDoors.Of(layout, [plainFp.Door with { Venue = venue ? 1 : 0, Span = 3f, FrontTop = 2.6f }]) is [{ Venue: 0, Span: 0f }], $"{at}: the {unit}'s front stays on the drawn house's main door");
            Check(InteriorGenerator.Generate(with1, b, dining: venue ? [inn] : null).EntranceOf(key) == null, $"{at}: the {unit}'s door opens into the drawn home");
            var room = Layout(o);
            room.Floors[0].Rooms[0].Type = venue ? "Gaststube" : "Shop";
            HouseLayouts.SetCustom([room]);
            Check(DrawnDoors.Of(room, with1.Doors).Count == 2, $"{at}: the {unit} loses its door although a room is drawn for it");
            var into = InteriorGenerator.Generate(with1, b, dining: venue ? [inn] : null);
            Check(into.House == HouseLayouts.PlanHash(room) && into.EntranceOf(key) is { } way && InteriorGenerator.EntryRoom(into.GroundFloor.Rooms, way) is int ri
                && into.GroundFloor.Rooms[ri].Type.ToString() == room.Floors[0].Rooms[0].Type, $"{at}: the {unit}'s door does not open into the room drawn for it");
            HouseLayouts.SetCustom([]);
        }

        // withdrawn: the stored plan no longer matches, so the building is planned again, generated
        HouseLayouts.Set([]);
        Check(!l.Matches(b, l.Group), $"{at}: a stored plan outlives its withdrawn layout");
        var plain = InteriorGenerator.Generate(tile, 0, null, null);
        Check(plain != null && plain.House == null, $"{at}: a building without a layout is not generated as before");

        // a layout a good way off the box is refused, and the generated interior stays
        var skewed = Layout(o);
        skewed.YawDeg += 45;
        HouseLayouts.Set([skewed]);
        _warned.Clear();
        var kept = InteriorGenerator.Generate(tile, 0, null, null);
        Check(kept != null && kept.House == null, $"{at}: a layout 45 degrees off the box was used");
        Check(_warned.Any(w => w.Contains("not used")), $"{at}: a refused layout says nothing in the log");
        GD.Print($"[houselayout] {at}: {l.Floors.Sum(f => f.Rooms.Count)} rooms, {l.Furniture.Count} pieces, entry at {l.EntryX:F1}");
    }

    /// <summary>
    /// What <paramref name="path"/> holds, planned on its own buildings: an export file (the approved layouts, the public
    /// rules), one layout file or a folder of them (custom interiors, the custom rules).
    /// </summary>
    private void Files(string path, string chunks)
    {
        if (path.StartsWith("door:", StringComparison.Ordinal)) Doors(path[5..], chunks);
        else if (System.IO.Directory.Exists(path))
            Export(System.IO.Directory.GetFiles(path, "*.json").Order().Select(f => (f, true)).ToList(), chunks);
        else Export([(path, false)], chunks);
    }

    private void Export(List<(string File, bool Dir)> files, string chunks)
    {
        var all = new List<(HouseLayout Layout, bool Custom)>();
        foreach (var (file, dir) in files)
        {
            string text = System.IO.File.ReadAllText(file);
            bool export = !dir && System.Text.Json.JsonDocument.Parse(text).RootElement.TryGetProperty("layouts", out _);
            if (export) all.AddRange(HouseLayouts.Parse(text, m => Check(false, m)).Values.Select(l => (l, false)));
            else if (HouseLayouts.ParseCustom(text, 0, file, m => Check(false, m)) is { } l) all.Add((l, true));
            else Check(false, $"{file}: not a usable layout");
        }
        Check(all.Count > 0, $"no layout in {string.Join(", ", files.Select(f => f.File))}");
        foreach (var (h, custom) in all)
        {
            if (custom) { HouseLayouts.Set([]); HouseLayouts.SetCustom([h]); }
            else { HouseLayouts.SetCustom([]); HouseLayouts.Set([h]); }
            _warned.Clear();
            bool found = false;
            if (Find(h, chunks) is var (tile, i, id, roads))
            {
                found = true;
                var l = InteriorGenerator.Generate(tile, i, roads, null);
                string what = $"EGID {h.Egid} ({id}_{i})";
                Check(l != null && l.House == HouseLayouts.PlanHash(h), $"{what}: not planned from its layout: {string.Join("; ", _warned)}");
                if (l != null && l.House != null)
                {
                    var problems = InteriorValidator.Validate(l);
                    Check(problems.Count == 0, $"{what}: {string.Join("; ", problems.Take(4))}");
                    try { InteriorMeshBuilder.Build(l); }
                    catch (Exception ex) { Check(false, $"{what}: the mesh builder threw {ex.Message}"); }
                    Svg($"egid_{h.Egid}", l);
                    GD.Print($"[houselayout] {what}: {l.Floors.Count} floors, {l.Floors.Sum(f => f.Rooms.Count)} rooms, box {l.Width:F1} x {l.Depth:F1}, entry at {l.EntryX:F1}");
                    Report(l, h, tile, i, id, roads);
                }
            }
            Check(found, $"EGID {h.Egid}: no building carries it in {chunks}");
        }
    }

    /// <summary>The building with this EGID near a point (the tile it is in and the eight round it): its tile, index and streets.</summary>
    internal static (BuildingTile Tile, int Index, TileId Id, RoadTile? Roads)? Find(uint egid, double e, double n, string chunks)
    {
        var at = TileId.FromLv95(e, n);
        for (int dx = -1; dx <= 1; dx++)
        for (int dz = 1; dz >= -1; dz--)
        {
            var id = at.Neighbour(dx, dz);
            var path = System.IO.Path.Combine(chunks, BuildingFormat.FileName(id));
            if (!System.IO.File.Exists(path)) continue;
            BuildingTile tile;
            using (var st = System.IO.File.OpenRead(path)) tile = BuildingCodec.Decode(st);
            int i = tile.Buildings.FindIndex(b => b.Egid == egid);
            // the streets the game aims the door at
            if (i >= 0) return (tile, i, id, new Terrain.LocalChunkSource(chunks).LoadRoadsAsync(id).GetAwaiter().GetResult());
        }
        return null;
    }

    internal static (BuildingTile Tile, int Index, TileId Id, RoadTile? Roads)? Find(HouseLayout h, string chunks) => Find(h.Egid, h.E, h.N, chunks);

    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    /// <summary><c>--houselayoutcheck door:&lt;egid&gt;,&lt;e&gt;,&lt;n&gt;</c>: where the street doors of a building are, in the frame a layout of it is drawn in.</summary>
    private void Doors(string spec, string chunks)
    {
        var p = spec.Split(',');
        if (p.Length != 3 || !uint.TryParse(p[0], System.Globalization.NumberStyles.None, Inv, out uint egid)
            || !double.TryParse(p[1], System.Globalization.NumberStyles.Float, Inv, out double e) || !double.TryParse(p[2], System.Globalization.NumberStyles.Float, Inv, out double n))
        { Check(false, $"door:{spec}: want door:<egid>,<e>,<n>, plain numbers"); return; }
        if (Find(egid, e, n, chunks) is not var (tile, i, id, roads)) { Check(false, $"EGID {egid}: no building carries it in {chunks}"); return; }
        var o = BuildingOutline.Compute(tile.Buildings[i], id);
        // the frame as the lookup prints it (3 decimals), which is the one a layout carries
        double fe = Math.Round(o.CenterE, 3), fn = Math.Round(o.CenterN, 3), fy = Math.Round(o.YawDeg, 3);
        GD.Print(string.Format(Inv, "[houselayout] EGID {0} ({1}_{2}): frame e {3}, n {4}, yawDeg {5}; box {6:F1} x {7:F1} m, x along {6:F1}, z across {7:F1}", egid, id, i, fe, fn, fy, o.Length, o.Width));
        foreach (var line in DoorLines(BuildingFootprint.Compute(tile, i, roads, null), id, (e2, n2) => BuildingOutline.ToLocal(fe, fn, fy, e2, n2))) GD.Print("[houselayout] " + line);
    }

    /// <summary>Each street door of a footprint: its wall of the layout's frame, where along it, and its coordinates there.</summary>
    private static IEnumerable<string> DoorLines(Footprint? fp, TileId id, Func<double, double, (double X, double Z)> local)
    {
        if (fp == null) { yield return "no footprint: the game finds no door"; yield break; }
        int k = 0;
        foreach (var d in fp.Doors)
        {
            var (x, z, wall) = DoorInFrame(d, id, local);
            yield return string.Format(Inv, "street door {0}{1}: {2}, x = {3:F2}, z = {4:F2}, {5:F1} m wide", k, k == 0 ? " (main)" : "", wall, x, z, d.Width);
            k++;
        }
    }

    /// <summary>A door in the layout's frame: x, z and the wall it is in, by the way it faces.</summary>
    private static (double X, double Z, string Wall) DoorInFrame(DoorSpot d, TileId id, Func<double, double, (double X, double Z)> local)
    {
        var (pe, pn) = id.Global(d.Position.X, d.Position.Z);
        var (qe, qn) = id.Global(d.Position.X + d.Outward.X, d.Position.Z + d.Outward.Z);
        var (x, z) = local(pe, pn);
        var (ox, oz) = local(qe, qn);
        double dx = ox - x, dz = oz - z;
        string wall = Math.Abs(dx) > Math.Abs(dz) ? (dx > 0 ? $"on the wall x = {x.ToString("F2", Inv)} (high x side)" : $"on the wall x = {x.ToString("F2", Inv)} (low x side)")
                                                 : (dz > 0 ? $"on the wall z = {z.ToString("F2", Inv)} (high z side)" : $"on the wall z = {z.ToString("F2", Inv)} (low z side)");
        return (x, z, wall);
    }

    private static string Side(string wall) => wall.Contains("x = ") ? (wall.Contains("high") ? "x+" : "x-") : (wall.Contains("high") ? "z+" : "z-");

    /// <summary>
    /// What a drawn house came out as, for the one who drew it: where the street doors are in its frame and which room the
    /// entry landed in, then any room that should be furnished and is bare. WARNING lines, never a failure: they are
    /// for the author to read.
    /// </summary>
    private void Report(InteriorLayout l, HouseLayout h, BuildingTile tile, int index, TileId id, RoadTile? roads)
    {
        var fp = BuildingFootprint.Compute(tile, index, roads, null);
        foreach (var line in DoorLines(fp, id, h.ToLocal)) GD.Print("[houselayout] " + line);
        if (fp == null) return;
        // a point of the plan (x along the box, z across) in the layout's frame
        (double X, double Z) Drawn(double x, double z)
        {
            var c = fp.Center + fp.AxisU * (float)x + fp.AxisV * (float)z;
            var (e, n) = id.Global(c.X, c.Y);
            return h.ToLocal(e, n);
        }
        var ground = h.Floors.FirstOrDefault(f => f.Level == 0) ?? h.Floors.OrderBy(f => f.Level).First();
        // the drawn front doors: a door on one room's wall only is on an outer wall
        var outer = ground.Openings.Where(o => o.Kind == "door")
            .Select(o => (O: o, Rooms: Enumerable.Range(0, ground.Rooms.Count).Where(r => HouseLayout.OnEdge(ground.Rooms[r], o)).ToList()))
            .Where(x => x.Rooms.Count == 1).ToList();
        var real = fp.Doors.Select(d => DoorInFrame(d, id, h.ToLocal)).ToList();
        string Where(HouseOpening o) => $"({o.X0.ToString("F2", Inv)}, {o.Z0.ToString("F2", Inv)})-({o.X1.ToString("F2", Inv)}, {o.Z1.ToString("F2", Inv)})";
        foreach (var (o, rooms) in outer)
            GD.Print($"[houselayout] drawn front door {Where(o)} in the {ground.Rooms[rooms[0]].Type}");
        if (outer.Count == 0) GD.Print("[houselayout] WARNING: no front door is drawn on an outer wall of the ground floor");
        else if (!outer.Any(x => real.Any(r => Side(r.Wall) == OuterSide(x.O, ground.Rooms[x.Rooms[0]]))))
            GD.Print($"[houselayout] WARNING: the drawn front door is not on the real door's wall ({string.Join(", ", real.Select(r => r.Wall))}): the game puts the entry where it can");
        // where the entry went
        var plan = l.Floors[l.Below];
        var (lx, lz) = Drawn(l.EntryX, -l.Depth / 2 + 0.4);
        var landed = Enumerable.Range(0, ground.Rooms.Count).FirstOrDefault(r => ground.Rooms[r].Shape() is { } s
            && RoomShapes.Contains(s.Select(p => new Vector2((float)p.X, (float)p.Z)).ToArray(), new Vector2((float)lx, (float)lz)), -1);
        string into = landed >= 0 ? ground.Rooms[landed].Type : "no drawn room";
        GD.Print(string.Format(Inv, "[houselayout] entry at x = {0:F2}, z = {1:F2}, opens into the {2}", Drawn(l.EntryX, -l.Depth / 2).X, Drawn(l.EntryX, -l.Depth / 2).Z, into));
        if (outer.Count > 0 && !outer.Any(x => x.Rooms[0] == landed))
            GD.Print($"[houselayout] WARNING: the entry landed in the {into}, not in the {string.Join(" or ", outer.Select(x => ground.Rooms[x.Rooms[0]].Type).Distinct())} the front door is drawn in");
        // how the furnishing rules did in each room (information; a broken rule of a bed, desk, sofa or stove is a warning)
        if (HouseLayouts.RulesOf(l.House) > 0)
            for (int f = 0; f < l.Floors.Count; f++)
                for (int ri = 0; ri < l.Floors[f].Rooms.Count; ri++)
                {
                    var room = l.Floors[f].Rooms[ri];
                    if (InteriorGenerator.HKindOf(room.Type) == HKind.Other || room.Piece && l.Floors[f].Rooms.FindIndex(q => q.Piece && q.Type == room.Type) != ri) continue;
                    var hr = InteriorGenerator.HarmonyReport(l, f, ri);
                    GD.Print($"[houselayout] floor {f - l.Below}: " + hr.Line(room.Type.ToString()));
                    foreach (var b in hr.Broken.Where(x => x.Id is "walk.reach" or "decor.wall-clear")) Check(false, $"the {room.Type} on floor {f - l.Below}: {b.Id}: {b.Reason} {(b.Id == "decor.wall-clear" ? InteriorGenerator.HarmonyWhyWall(l, f, ri) : "")}");
                    foreach (var b in hr.BrokenMain) GD.Print($"[houselayout] WARNING: the {room.Type} on floor {f - l.Below} breaks {b.Id}: {b.Detail}");
                }
        // what the decor costs: triangles of the whole plan, without it, and per piece type (built once, not per frame)
        if (HouseLayouts.RulesOf(l.House) > 0)
        {
            int Tris(InteriorLayout x) => InteriorMeshBuilder.Build(x).Vertices.Length / 3;
            var all = l.Furniture.ToList();
            int total = Tris(l);
            l.Furniture.RemoveAll(p => DecorLook.Is(p.Type));
            int plain = Tris(l);
            l.Furniture.Clear();
            int bare = Tris(l);
            var each = new List<string>();
            foreach (var g in all.Where(p => DecorLook.Is(p.Type)).GroupBy(p => p.Type).OrderBy(g => (int)g.Key))
            {
                l.Furniture.Clear();
                l.Furniture.Add(g.First());
                each.Add($"{g.Key} {Tris(l) - bare} x{g.Count()}");
            }
            l.Furniture.Clear();
            l.Furniture.AddRange(all);
            GD.Print($"[houselayout] triangles: {total} with the decor, {plain} without ({total - plain} for {all.Count(p => DecorLook.Is(p.Type))} pieces); each piece: {string.Join(", ", each)}");
        }
        // rooms that came out bare
        foreach (var (f, r) in BareRooms(l))
        {
            var (cx, cz) = Drawn((r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2);
            GD.Print(string.Format(Inv, "[houselayout] WARNING: the {0} on floor {1} ({2:F1} x {3:F1} m, round x = {4:F1}, z = {5:F1}) is bare: no furniture fits", r.Type, f - l.Below, r.Width, r.Depth, cx, cz));
        }
    }

    /// <summary>Rooms of a type that is normally furnished, wide enough to hold something, with no furniture in them (a cut room counts once).</summary>
    private static List<(int Floor, RoomPlan Room)> BareRooms(InteriorLayout l)
    {
        var bare = new List<(int, RoomPlan)>();
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                if (!InteriorGenerator.Furnishes(r.Type) || Math.Min(r.Width, r.Depth) < 1.5f) continue;
                var same = r.Piece ? l.Floors[f].Rooms.Where(q => q.Piece && q.Type == r.Type) : [r];
                if (!l.Furniture.Any(p => p.Floor == f && same.Any(q => q.Holds(p.X, p.Z)))) bare.Add((f, r));
            }
        return bare;
    }

    /// <summary>The side of the layout's frame an outer door of a room is on: x- x+ z- z+.</summary>
    private static string OuterSide(HouseOpening o, HouseRoom room)
    {
        var s = room.Shape()!;
        double mx = (o.X0 + o.X1) / 2, mz = (o.Z0 + o.Z1) / 2, cx = s.Average(p => p.X), cz = s.Average(p => p.Z);
        return Math.Abs(o.X1 - o.X0) < Math.Abs(o.Z1 - o.Z0) ? (mx > cx ? "x+" : "x-") : (mz > cz ? "z+" : "z-");
    }

    private static void Svg(string name, InteriorLayout l)
    {
        System.IO.Directory.CreateDirectory(Out);
        System.IO.File.WriteAllText(System.IO.Path.Combine(Out, name + ".svg"), InteriorValidator.ToSvg(l));
    }

    /// <summary>
    /// One storey drawn as polygons: a living room and a kitchen split by an angled wall with a door in it. The game
    /// builds each as one room with its walls as drawn (#1197, cut into strips only to plan it), and the door finds
    /// the angled wall.
    /// </summary>
    private void Angled()
    {
        var id = new TileId(2594, 1120);
        var b = Box(500, 500, 12, 8, 3, 0);
        var tile = new BuildingTile { Id = id, Buildings = [b] };
        var o = BuildingOutline.Compute(b, id);
        var layout = new HouseLayout
        {
            Egid = 777, E = o.CenterE, N = o.CenterN, YawDeg = o.YawDeg,
            Floors =
            [
                new HouseFloor
                {
                    Level = 0,
                    Rooms =
                    [
                        new HouseRoom { Type = "Living", Points = [[-6, -4], [2, -4], [-1, 4], [-6, 4]] },
                        new HouseRoom { Type = "Kitchen", Points = [[2, -4], [6, -4], [6, 4], [-1, 4]] },
                    ],
                    Openings =
                    [
                        new HouseOpening { Kind = "door", X0 = 0.875, Z0 = -1, X1 = 0.5, Z1 = 0 },
                        new HouseOpening { Kind = "door", X0 = -5, Z0 = -4, X1 = -4, Z1 = -4 },
                        new HouseOpening { Kind = "window", X0 = 6, Z0 = -1, X1 = 6, Z1 = 0.5 },
                    ],
                },
            ],
        };
        var drawn = layout.Validate(o.LocalRings());
        Check(drawn.Count == 0, $"angled: the drawn layout breaks the web's rules: {string.Join("; ", drawn)}");
        HouseLayouts.Set([layout]);
        _warned.Clear();
        InteriorGenerator.OutlineFailure = null;
        var l = InteriorGenerator.Generate(tile, 0, null, null);
        if (l == null) { Check(false, "angled: no plan"); return; }
        Check(l.House == layout.Hash(), $"angled: planned without the drawn layout: {string.Join("; ", _warned)}");
        var rooms = l.Floors[0].Rooms;
        Check(rooms.Count == 2 && rooms.All(r => r.Shape != null && !r.Piece), $"angled: {rooms.Count} rooms ({rooms.Count(r => r.Shape != null)} shaped), want the two drawn, each one shaped room{(InteriorGenerator.OutlineFailure is { } why ? $": {why}" : "")}");
        Check(rooms.Count(r => r.Type == RoomType.Living) == 1 && rooms.Count(r => r.Type == RoomType.Kitchen) == 1, "angled: room types lost");
        Check(rooms.Sum(r => r.FloorArea) > 12 * 8 * 0.97, $"angled: the rooms cover {rooms.Sum(r => r.FloorArea):F1} of 96 m²");
        // the angled wall drawn as one straight wall: an edge of each room neither along x nor along z
        Check(rooms.All(r => r.Corners().Zip(r.Corners().Skip(1).Append(r.Corners()[0])).Any(e => Math.Abs(e.First.X - e.Second.X) > 0.5f && Math.Abs(e.First.Y - e.Second.Y) > 0.5f)),
            "angled: the angled wall is not one straight wall");
        Check(rooms.Any(r => r.Openings.Any(x => x.Kind == OpeningKind.Door && x.Edge != null && x.Other >= 0 && rooms[x.Other].Type != r.Type)),
            "angled: no door in the angled wall between the living room and the kitchen");
        Check(l.Furniture.Count(f => f.Type == FurnitureType.Sofa) <= 1, "angled: the living room furnished once per piece");
        Check(l.Furniture.Count > 0, "angled: nothing furnished (no piece big enough to hold the furniture)");
        var problems = InteriorValidator.Validate(l);
        Check(problems.Count == 0, $"angled: the game's validator: {string.Join("; ", problems.Take(4))}");
        try { InteriorMeshBuilder.Build(l); }
        catch (Exception ex) { Check(false, $"angled: the mesh builder threw {ex.GetType().Name}: {ex.Message}"); }
        Svg("angled", l);
        GD.Print($"[houselayout] angled: {rooms.Count} rooms, {l.Furniture.Count} pieces of furniture");
    }

    /// <summary>
    /// Custom interiors (#2486): the house with each extra room type as its living room plans, validates, furnishes and
    /// builds; a custom layout comes before an approved one for the same building, then a file in a folder is read, goes
    /// stale when it is edited or removed, and a bad one leaves the generated interior; a church or an IKEA keeps its plan.
    /// </summary>
    private void Custom()
    {
        var id = new TileId(2594, 1120);
        var b = Box(500, 500, 12, 8, 6, 0);
        var tile = new BuildingTile { Id = id, Buildings = [b] };
        var o = BuildingOutline.Compute(b, id);

        foreach (string type in HouseLayout.CustomRoomTypes)
        {
            var layout = Layout(o);
            layout.Floors[0].Rooms[0].Type = type;
            string at = $"custom {type}";
            Check(layout.Validate(o.LocalRings()).Count > 0, $"{at}: the public rules take it");
            var drawn = layout.Validate(o.LocalRings(), custom: true);
            Check(drawn.Count == 0, $"{at}: the custom rules refuse it: {string.Join("; ", drawn)}");
            HouseLayouts.Set([]);
            HouseLayouts.SetCustom([layout]);
            _warned.Clear();
            var l = InteriorGenerator.Generate(tile, 0, null, null);
            if (l == null) { Check(false, $"{at}: no plan"); continue; }
            Check(l.House == HouseLayouts.PlanHash(layout), $"{at}: planned without the custom layout: {string.Join("; ", _warned)}");
            Check(l.Floors[0].Rooms.Any(r => r.Type.ToString() == type), $"{at}: the room type was lost");
            var problems = InteriorValidator.Validate(l);
            Check(problems.Count == 0, $"{at}: the game's validator: {string.Join("; ", problems.Take(4))}");
            Check(l.Furniture.Any(f => f.Floor == l.Below && l.Floors[l.Below].Rooms.Any(r => r.Type.ToString() == type && r.Holds(f.X, f.Z))), $"{at}: the room is left bare");
            try { InteriorMeshBuilder.Build(l); }
            catch (Exception ex) { Check(false, $"{at}: the mesh builder threw {ex.GetType().Name}: {ex.Message}"); }
            Check(l.Matches(b, l.Group), $"{at}: the stored plan is stale at once");
            Svg("custom_" + type, l);
        }

        // the order: custom, then approved, then generated
        var custom = Layout(o);
        custom.Floors[0].Rooms[0].Type = "Shop";
        var approved = Layout(o);
        HouseLayouts.Set([approved]);
        HouseLayouts.SetCustom([custom]);
        var first = InteriorGenerator.Generate(tile, 0, null, null)!;
        Check(first.House == HouseLayouts.PlanHash(custom), "order: the approved layout beat the custom one");
        HouseLayouts.SetCustom([]);
        Check(!first.Matches(b, first.Group), "order: a plan from a removed custom layout is not stale");
        var second = InteriorGenerator.Generate(tile, 0, null, null)!;
        Check(second.House == approved.Hash(), "order: the approved layout is not used once the custom one is gone");
        HouseLayouts.Set([]);
        Check(InteriorGenerator.Generate(tile, 0, null, null)!.House == null, "order: neither layout, yet not generated");

        // a folder, as the game reads it: one file per EGID, opened by name, bad ones ignored
        string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "houselayoutcheck_" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(dir);
        try
        {
            HouseLayouts.CustomDir = dir;
            HouseLayouts.RecheckMs = 0;
            string file = System.IO.Path.Combine(dir, "777.json");
            System.IO.File.WriteAllText(file, "{ not json");
            _warned.Clear();
            Check(InteriorGenerator.Generate(tile, 0, null, null)!.House == null && _warned.Any(w => w.Contains("custom interior")), "folder: a bad file was used, or said nothing");
            System.IO.File.WriteAllText(file, custom.ToJson());
            var read = InteriorGenerator.Generate(tile, 0, null, null)!;
            Check(read.House == HouseLayouts.PlanHash(custom), "folder: the file was not read");
            Check(read.Matches(b, read.Group), "folder: the stored plan is stale at once");
            System.IO.File.Delete(file);
            Check(!read.Matches(b, read.Group), "folder: a plan outlives its removed file");

            // a church or an IKEA keeps its plan, and a plan made without the layout is then current
            System.IO.File.WriteAllText(file, custom.ToJson());
            _warned.Clear();
            var typed = InteriorGenerator.Generate(BuildingFootprint.Compute(tile, 0, null, null)!, tile.Buildings[0], false, BuildingType.Ikea);
            Check(typed.House == null && _warned.Any(w => w.Contains("keeps its own plan")), "typed: an IKEA took the custom layout, or said nothing");
            Check(HouseLayouts.HashFor(777) == "", "typed: the plan without the layout would be stale for ever");
        }
        finally
        {
            HouseLayouts.CustomDir = null;
            HouseLayouts.RecheckMs = 5000;
            System.IO.Directory.Delete(dir, true);
        }
        GD.Print($"[houselayout] custom: {HouseLayout.CustomRoomTypes.Length} extra room types planned");
    }

    /// <summary>The house's layout in its outline's frame: x along its 12 m, z across its 8 m.</summary>
    private static HouseLayout Layout(BuildingOutline o) => new()
    {
        Egid = 777, E = o.CenterE, N = o.CenterN, YawDeg = o.YawDeg, StoreyHeight = 2.8,
        Floors =
        [
            new HouseFloor
            {
                Level = 0,
                Rooms =
                [
                    HouseRoom.Rect(-6, -4, 0, 4, "Living"),
                    HouseRoom.Rect(0, -4, 2, 4, "Hall"),
                    HouseRoom.Rect(2, -4, 6, 4, "Kitchen"),
                ],
                Openings =
                [
                    new HouseOpening { Kind = "door", X0 = 0, Z0 = -2, X1 = 0, Z1 = -1.1 },
                    new HouseOpening { Kind = "arch", X0 = 2, Z0 = -3, X1 = 2, Z1 = -1.6 },
                    new HouseOpening { Kind = "door", X0 = 0.5, Z0 = -4, X1 = 1.5, Z1 = -4 },
                    new HouseOpening { Kind = "window", X0 = -4, Z0 = 4, X1 = -2.5, Z1 = 4 },
                    new HouseOpening { Kind = "window", X0 = 6, Z0 = -1, X1 = 6, Z1 = 0.2 },
                ],
                Stairs = [new HouseStair { X0 = 0.4, Z0 = 0.4, X1 = 1.6, Z1 = 3.9, Up = "+z" }],
            },
            new HouseFloor
            {
                Level = 1,
                Rooms =
                [
                    HouseRoom.Rect(-6, -4, 0, 4, "Bedroom"),
                    HouseRoom.Rect(0, -4, 2, 4, "Hall"),
                    HouseRoom.Rect(2, -4, 6, 0, "Bedroom"),
                    HouseRoom.Rect(2, 0, 6, 4, "Bathroom"),
                ],
                Openings =
                [
                    new HouseOpening { Kind = "door", X0 = 0, Z0 = -3, X1 = 0, Z1 = -2.1 },
                    new HouseOpening { Kind = "door", X0 = 2, Z0 = -3, X1 = 2, Z1 = -2.1 },
                    new HouseOpening { Kind = "door", X0 = 2, Z0 = 1, X1 = 2, Z1 = 1.8 },
                    new HouseOpening { Kind = "window", X0 = -4, Z0 = -4, X1 = -2.8, Z1 = -4 },
                ],
            },
        ],
    };

    /// <summary>A flat-roofed box house turned <paramref name="turnDeg"/> about its centre (tile-local X east, Z south).</summary>
    private static Building Box(float cx, float cz, float w, float d, float h, float turnDeg)
    {
        float c = MathF.Cos(Mathf.DegToRad(turnDeg)), s = MathF.Sin(Mathf.DegToRad(turnDeg));
        (float X, float Z) P(float u, float v) => (cx + u * c - v * s, cz + u * s + v * c);
        var corners = new[] { P(-w / 2, -d / 2), P(w / 2, -d / 2), P(w / 2, d / 2), P(-w / 2, d / 2) };
        var t = new List<float>();
        void Tri((float X, float Z) a, float ya, (float X, float Z) b, float yb, (float X, float Z) e, float ye) =>
            t.AddRange([a.X, ya, a.Z, b.X, yb, b.Z, e.X, ye, e.Z]);
        for (int i = 0; i < 4; i++)
        {
            var a = corners[i];
            var b = corners[(i + 1) % 4];
            Tri(a, 0, b, 0, b, h);
            Tri(a, 0, b, h, a, h);
        }
        Tri(corners[0], h, corners[1], h, corners[2], h);
        Tri(corners[0], h, corners[2], h, corners[3], h);
        return new Building { Kind = BuildingKind.House, Egid = 777, Floors = 2, MinY = 0, MaxY = h, Triangles = t.ToArray() };
    }
}
