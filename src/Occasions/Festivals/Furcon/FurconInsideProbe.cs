using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>godot --headless --path . -- --furconinside --systems ui</c> (#2342, phase 2): the convention's hotel and hostel planned in hand-made
/// boxes on their landmark points (no map, no server): the rooms the recipe asks for, their sizes, the seats of the dining hall, the stage
/// and its clear apron, the dealers' hall's stalls and tables, the lounges' fans, the dorms' bunks, the places <see cref="ConPlaces"/> reads,
/// then the validator and the mesh. Plans as SVG in <c>test_output/furconinside/</c>. The service half (heat, drinks, seats) is
/// <c>--furconcheck</c>'s.
/// </summary>
public partial class FurconInsideProbe : Node
{
    private bool _ok = true;

    public static bool ParseArgs() => CmdArgs.All.Contains("--furconinside");

    private void Check(bool condition, string what)
    {
        GD.Print($"[furconinside] {(condition ? "ok  " : "FAIL")} {what}");
        _ok &= condition;
    }

    /// <summary>A box, or with <see cref="Wings"/> an outline of several: each (x, z, width, depth, degrees) from the landmark's point.</summary>
    private sealed record Case(string Name, Landmark Row, float W, float D, float H, (float X, float Z, float W, float D, float Turn)[]? Wings = null);

    private static readonly Case[] Cases =
    [
        new("hotel", Landmarks.Con[0], 50, 32, 21),         // 1600 m2 on 6 storeys, the band's floor
        new("hotel-narrow", Landmarks.Con[0], 90, 20, 18),   // a long thin slab: a corridor of rooms
        new("hostel", Landmarks.Con[1], 32, 22, 12),         // 700 m2 on 4 storeys
        new("hostel-small", Landmarks.Con[1], 24, 18, 9),
        new("hotel-L", Landmarks.Con[0], 60, 50, 21, [(0, 0, 60, 16, 0), (-22, 25, 16, 34, 0)]),
        new("hotel-court", Landmarks.Con[0], 64, 56, 18, [(0, 0, 64, 14, 0), (-25, 21, 14, 28, 0), (25, 21, 14, 28, 0), (0, 42, 64, 14, 0)]),
        new("hotel-bent", Landmarks.Con[0], 75, 40, 18, [(0, 0, 45, 15, 0), (33, 11, 34, 15, 35)]),
        new("hostel-L", Landmarks.Con[1], 30, 34, 12, [(0, 0, 30, 10, 0), (-10, 17, 10, 24, 0)]),
        new("hostel-bent", Landmarks.Con[1], 45, 28, 12, [(0, 0, 28, 12, 0), (20, 7, 22, 11, 30)]),
    ];

    public override void _Ready()
    {
        FurconBots.Cap = 0;   // the convention's own checks run without the crowd (its bots have their own: --furconbots)
        if (CmdArgs.Has("--real")) { foreach (var row in Landmarks.Con) Real(row); }
        else foreach (var c in Cases) Plan(c);
        GD.Print($"[furconinside] RESULT: {(_ok ? "ok" : "FAILED")}");
        GetTree().Quit(_ok ? 0 : 1);
    }

    /// <summary>
    /// <c>--furconinside --real --chunks X:/... [--plans name]</c>: the real building of a row, read from its tile alone (no world): its outline, the
    /// wings and pieces peeled from it, its doors and storeys, then its plan, one SVG a floor with the outline in, under
    /// <c>test_output/furcon/interiors/</c> (<c>--plans</c>: the file names' prefix).
    /// </summary>
    private void Real(Landmark row)
    {
        var src = new UnitSport.Terrain.LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks");
        var id = row.Tile;
        if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } tile) { Check(false, $"{row.Name}: no tile {id} under --chunks"); return; }
        var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
        var terrain = src.LoadChunkAsync(id).GetAwaiter().GetResult();
        var map = BuildingTypes.For(tile);
        int index = Enumerable.Range(0, tile.Buildings.Count).FirstOrDefault(i => map.TypeOf(i) == row.Type, -1);
        if (index < 0 || BuildingFootprint.Compute(tile, index, roads, terrain) is not { } fp) { Check(false, $"{row.Name}: not found on its tile"); return; }
        var b = tile.Buildings[index];
        var (h, n) = InteriorGenerator.Storeys(b);
        float area = 0;
        foreach (bool g in PlanOutline.Grid(b, fp.Center, fp.AxisU, fp.Width, fp.Depth, PlanOutline.Cell)!) if (g) area += PlanOutline.Cell * PlanOutline.Cell;
        void Say(string s) => GD.Print($"[furconinside]      {row.Name}: {s}");
        Say(FormattableString.Invariant($"{fp.Key} {b.Kind}, box {fp.Width:F1} x {fp.Depth:F1} m, yaw {Mathf.RadToDeg(fp.Yaw):F1}, outline {area:F0} m2, {n} storeys of {h:F2} m, solid {b.MaxY - b.MinY:F1} m"));
        void Rects(string what, List<RectPlan>? rects)
        {
            float cover = rects?.Sum(r => (r.X1 - r.X0) * (r.Z1 - r.Z0)) ?? 0;
            Say(FormattableString.Invariant($"{what}: {rects?.Count ?? 0}, {cover:F0} m2 = {cover / area * 100:F0} % of the outline"));
            foreach (var r in rects ?? []) Say(FormattableString.Invariant($"  x {r.X0:F1}..{r.X1:F1} z {r.Z0:F1}..{r.Z1:F1}  ({r.X1 - r.X0:F1} x {r.Z1 - r.Z0:F1})"));
        }
        Rects("wings", PlanOutline.Wings(b, fp.Center, fp.AxisU, fp.Width, fp.Depth));
        Rects("pieces", PlanOutline.Pieces(b, fp.Center, fp.AxisU, fp.Width, fp.Depth));
        foreach (var d in fp.Doors)
        {
            var q = new Vector2(d.Position.X, d.Position.Z) - fp.Center;
            var o = new Vector2(d.Outward.X, d.Outward.Z);
            Say(FormattableString.Invariant($"door {d.Slot} at ({q.Dot(fp.AxisU):F1}, {q.Dot(fp.AxisV):F1}) out ({o.Dot(fp.AxisU):F2}, {o.Dot(fp.AxisV):F2}), {d.Width:F2} x {d.Height:F2} m, run {d.Run:F1} m, sill {d.Position.Y - b.FloorY:F2} m over the floor"));
        }
        if (InteriorGenerator.Generate(tile, index, roads, terrain) is not { } l) { Check(false, $"{row.Name}: an interior was planned"); return; }
        var problems = InteriorValidator.Validate(l);
        Check(problems.Count == 0, $"{row.Name}: the plan validates{(problems.Count == 0 ? "" : ": " + string.Join("; ", problems.Take(8)))}");
        Comfort(row.Name, l);
        if (row.Type == BuildingType.ConHotel)
            Check(ConPlaces.DiningSeats(l) >= 100 && ConPlaces.StageOf(l) != null && ConPlaces.DanceFloorOf(l) != null, $"{row.Name}: {ConPlaces.DiningSeats(l)} seats in the dining hall, a stage and a dance floor");
        foreach (var (fl, f) in l.Floors.Select((x, i) => (x, i)))
            Say(FormattableString.Invariant($"floor {f}: {fl.Rooms.Sum(r => r.FloorArea):F0} m2, ") + string.Join(", ", fl.Rooms.GroupBy(r => r.Type).Select(g => FormattableString.Invariant($"{g.Key} x{g.Count()} {g.Sum(r => r.FloorArea):F0} m2"))));
        Say("places: " + string.Join(" ", ConPlaces.Of(l).Select(s => s.Place)));
        var fine = PlanOutline.FineGrid(b, fp.Center, fp.AxisU, fp.Width, fp.Depth);
        string dir = ProjectSettings.GlobalizePath("res://test_output/furcon/interiors");
        Directory.CreateDirectory(dir);
        string name = (CmdArgs.Value("--plans") ?? "plan") + (row.Type == BuildingType.ConHotel ? "_hotel" : "_hostel");
        for (int f = 0; f < l.Floors.Count; f++)
            File.WriteAllText(Path.Combine(dir, $"{name}_{f}.svg"), InteriorValidator.ToSvg(l, fine == null ? null : PlanOutline.Rings(fine, fp.Width, fp.Depth), null, f));
    }

    /// <summary>A convention building planned in a box on its landmark's point (the probe's and <c>--furconcheck</c>'s synthetic plans).</summary>
    public static InteriorLayout? Synthetic(Landmark row, float w, float d, float h)
    {
        var id = row.Tile;
        var at = Landmarks.LocalPoint(id, row);
        var tile = new BuildingTile { Id = id, Buildings = new List<Building> { BowlingBox(at.X, at.Y, w, d, h) } };
        return InteriorGenerator.Generate(tile, 0, null, null);
    }

    /// <summary>One building of several boxes, some turned: an L, a courtyard, a bent block.</summary>
    private static Building Shaped(Vector2 at, Case c)
    {
        var tris = new List<float>();
        foreach (var w in c.Wings!)
        {
            var t = BowlingBox(0, 0, w.W, w.D, c.H).Triangles;
            float cos = MathF.Cos(Mathf.DegToRad(w.Turn)), sin = MathF.Sin(Mathf.DegToRad(w.Turn));
            for (int i = 0; i < t.Length; i += 3)
                tris.AddRange([at.X + w.X + t[i] * cos - t[i + 2] * sin, t[i + 1], at.Y + w.Z + t[i] * sin + t[i + 2] * cos]);
        }
        return new Building { Kind = BowlingBox(0, 0, 1, 1, 1).Kind, MinY = 0, MaxY = c.H, Triangles = tris.ToArray() };
    }

    /// <summary>
    /// What makes the place comfortable, read off the finished plan: a bedroom has one door and it is on a corridor, two in fursuits pass in the
    /// corridors, the public doors and on the stairs, and a dealers' desk has its seller's room behind it and people's before it.
    /// </summary>
    private void Comfort(string what, InteriorLayout l)
    {
        var wrong = new List<string>();
        for (int f = 0; f < l.Floors.Count; f++)
        {
            var rooms = l.Floors[f].Rooms;
            foreach (var r in rooms)
            {
                var ways = r.Openings.Where(o => o.Kind is OpeningKind.Door or OpeningKind.Arch or OpeningKind.Entry).ToList();
                if (r.Type is RoomType.Bedroom or RoomType.Dorm && !(ways.Count == 1 && ways[0].Other >= 0 && rooms[ways[0].Other].Type == RoomType.Corridor)) wrong.Add($"floor {f}: a {r.Type} with {ways.Count} ways, not one off a corridor");
                if (r.Type is RoomType.Bedroom or RoomType.Dorm or RoomType.ConDining or RoomType.ConBar or RoomType.FurLounge or RoomType.Conference && Math.Min(r.Width, r.Depth) < 4.49f) wrong.Add(FormattableString.Invariant($"floor {f}: a {r.Type} {r.Width:F2} x {r.Depth:F2} m"));
                if (r.Type is RoomType.Corridor && Math.Min(r.Width, r.Depth) < 2.39f) wrong.Add(FormattableString.Invariant($"floor {f}: a corridor {r.Width:F2} x {r.Depth:F2} m"));
                if (r.Type is RoomType.Lobby or RoomType.ConDining or RoomType.Ballroom or RoomType.ConBar or RoomType.DealersHall or RoomType.FurLounge or RoomType.Conference or RoomType.Corridor or RoomType.Stairwell)
                    foreach (var o in ways.Where(o => o.Other >= 0 && o.Width < 1.79f && rooms[o.Other].Type is RoomType.Corridor && r.Type != RoomType.Corridor)) wrong.Add(FormattableString.Invariant($"floor {f}: a {o.Width:F2} m way into the {r.Type}"));
                if (r.Type is RoomType.ConDining or RoomType.Conference or RoomType.Dorm && !l.Furniture.Any(p => p.Floor == f && r.Holds(p.X, p.Z))) wrong.Add($"floor {f}: an empty {r.Type}");
                if (r.Type != RoomType.DealersHall) continue;
                var here = l.Furniture.Where(p => p.Floor == f && r.Holds(p.X, p.Z)).ToList();
                foreach (var d in here.Where(p => p.Type is FurnitureType.ConDesk or FurnitureType.Table))
                {
                    var face = new Vector2(MathF.Sin(d.Turns * MathF.PI / 2), MathF.Cos(d.Turns * MathF.PI / 2));
                    foreach (float away in new[] { -0.95f, 1.4f, 1.9f })   // the seller; the customer, and one passing
                    {
                        var q = new Vector2(d.X, d.Z) + face * (away + Math.Sign(away) * d.D / 2);
                        if (!r.Holds(q.X, q.Y) || here.Any(p => p != d && Math.Abs(p.X - q.X) < (p.Turns % 2 == 0 ? p.W : p.D) / 2 && Math.Abs(p.Z - q.Y) < (p.Turns % 2 == 0 ? p.D : p.W) / 2)) wrong.Add(FormattableString.Invariant($"a den desk at {d.X:F1}, {d.Z:F1} has something {away:F1} m from it"));
                    }
                }
            }
            foreach (var fl in l.Floors[f].AllFlights().Where(fl => fl.X1 - fl.X0 < 1.83f)) wrong.Add(FormattableString.Invariant($"floor {f}: a flight {fl.X1 - fl.X0:F2} m wide"));
        }
        Check(wrong.Count == 0, $"{what}: one door a bedroom, room to pass, room at the desks{(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong.Take(6)))}");
    }

    private void Plan(Case c)
    {
        var id = c.Row.Tile;
        var at = Landmarks.LocalPoint(id, c.Row);
        var tile = new BuildingTile { Id = id, Buildings = new List<Building> { c.Wings == null ? BowlingBox(at.X, at.Y, c.W, c.D, c.H) : Shaped(at, c) } };
        string what = $"{c.Name} ({c.W}x{c.D} m, {c.H} m)";
        var map = BuildingTypes.For(tile);
        Check(map.TypeOf(0) == c.Row.Type, $"{what}: the box on {c.Row.Name}'s point is a {c.Row.Type} ({map.TypeOf(0)})");

        InteriorLayout? l;
        try { l = InteriorGenerator.Generate(tile, 0, null, null); }
        catch (Exception e) { Check(false, $"{what}: planning threw {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); return; }
        if (l == null) { Check(false, $"{what}: an interior was planned"); return; }

        Check(l.Type == c.Row.Type, $"{what}: the plan is a {l.Type}");
        Check(l.Group == $"{c.Row.Type}{InteriorGenerator.ConRules}" || l.Group != "", $"{what}: fingerprinted ({l.Group})");
        var problems = InteriorValidator.Validate(l);
        Check(problems.Count == 0, $"{what}: the plan validates{(problems.Count == 0 ? "" : ": " + string.Join("; ", problems.Take(8)))}");
        Write(c.Name, l);
        Comfort(what, l);
        if (problems.Count > 0)
            foreach (var fl in l.Floors[0].AllFlights())
                GD.Print($"[furconinside]      flight {fl.Area().X0:F2},{fl.Area().Z0:F2}..{fl.Area().X1:F2},{fl.Area().Z1:F2}; rooms " + string.Join(" | ", l.Floors[0].Rooms.Take(3).Select(r => $"{r.Type} {r.X0:F2},{r.Z0:F2}..{r.X1:F2},{r.Z1:F2}")) + $" building {l.Width:F1}x{l.Depth:F1}");

        var rooms = l.Floors.SelectMany((f, i) => f.Rooms.Select(r => (Floor: i, Room: r))).ToList();
        int Count(RoomType t) => rooms.Count(x => x.Room.Type == t);
        float Area(RoomType t) => rooms.Where(x => x.Room.Type == t).Sum(x => x.Room.Area);
        GD.Print($"[furconinside]      {what}: {l.Floors.Count} floors; " + string.Join(", ", rooms.GroupBy(x => x.Room.Type).Select(g => $"{g.Key} x{g.Count()} {g.Sum(x => x.Room.Area):F0} m2")));

        var spots = ConPlaces.Of(l);
        string[] PlaceIds() => spots.Select(s => s.Place).ToArray();
        GD.Print($"[furconinside]      places: {string.Join(" ", PlaceIds())}");
        Check(spots.Select(s => s.Place).Distinct().Count() == spots.Count, $"{what}: every place once");
        foreach (var s in spots)
            Check(l.Floors[s.Floor].Rooms.Any(r => r.Holds(s.X, s.Z)), $"{what}: {s.Place} is inside a room");

        if (c.Row.Type == BuildingType.ConHotel)
        {
            bool big = c.Name == "hotel";
            Check(Count(RoomType.Lobby) >= 1 || !big, $"{what}: a lobby");
            Check(l.Furniture.Any(f => f.Type == FurnitureType.ConDesk) || !big, $"{what}: the con desk");
            Check(Count(RoomType.ConDining) == 1 || !big, $"{what}: a dining hall ({Area(RoomType.ConDining):F0} m2)");
            if (big)
            {
                int seats = ConPlaces.DiningSeats(l);
                Check(seats >= 70, $"{what}: seats in the dining hall ({seats}; the real one is held to 100 by --real)");
                Check(Count(RoomType.Ballroom) == 1, $"{what}: a ballroom ({Area(RoomType.Ballroom):F0} m2)");
                var stage = l.Furniture.FirstOrDefault(f => f.Type == FurnitureType.Stage);
                Check(stage != null && stage.H >= 0.4f, $"{what}: a raised main stage ({stage?.W:F1}x{stage?.D:F1}x{stage?.H:F1})");
                Check(spots.Any(s => s.Place == FurconPlace.Stage), $"{what}: the stage's front is a place");
                Check(Count(RoomType.ConBar) == 1 && l.Furniture.Any(f => f.Type == FurnitureType.BarCounter), $"{what}: a bar with its counter");
                Check(l.Furniture.Count(f => f.Type == FurnitureType.BarStool) >= 3, $"{what}: bar stools");
                Check(Count(RoomType.FurLounge) >= 1, $"{what}: a lounge ({Count(RoomType.FurLounge)})");
                Check(Count(RoomType.DealersHall) == 1, $"{what}: a dealers' hall ({Area(RoomType.DealersHall):F0} m2)");
                Check(spots.Count(s => s.Place.StartsWith(FurconPlace.StallPrefix)) >= DenGoods.Stalls.Length, $"{what}: a desk for every dealer ({spots.Count(s => s.Place.StartsWith(FurconPlace.StallPrefix))})");
                Check(spots.Count(s => s.Place.StartsWith(FurconPlace.TablePrefix)) >= 4, $"{what}: player tables ({spots.Count(s => s.Place.StartsWith(FurconPlace.TablePrefix))})");
                foreach (string p in new[] { FurconPlace.HotelLobby, FurconPlace.Dining, FurconPlace.Ballroom, FurconPlace.LoungeHotel, FurconPlace.DealersHall, FurconPlace.Bar })
                    Check(spots.Any(s => s.Place == p), $"{what}: place {p}");
                Check(Count(RoomType.Bedroom) >= 8, $"{what}: guest rooms ({Count(RoomType.Bedroom)})");
            }
        }
        else
        {
            bool big = c.Name == "hostel";
            Check(Count(RoomType.Dorm) >= 2, $"{what}: dorm rooms ({Count(RoomType.Dorm)})");
            Check(Count(RoomType.ConDining) == 1 && Count(RoomType.Conference) == 1 || !big, $"{what}: a canteen ({Area(RoomType.ConDining):F0} m2) and a conference room ({Area(RoomType.Conference):F0} m2)");
            Check(Count(RoomType.FurLounge) >= 1 && spots.Any(s => s.Place == FurconPlace.HostelCommon), $"{what}: a common room that is a place");
            var bunkRooms = rooms.Where(x => x.Room.Type == RoomType.Dorm).Select(x => l.Furniture.Count(f => f.Floor == x.Floor && f.Type == FurnitureType.BunkBed && x.Room.Holds(f.X, f.Z))).ToList();
            Check(bunkRooms.All(b => b >= 1) || !big, $"{what}: every dorm has bunks ({string.Join(",", bunkRooms)})");
            Check(bunkRooms.Any(b => b >= 4) || !big, $"{what}: a big dorm ({bunkRooms.Max()} bunks)");
        }
        Check(ConPlaces.Fans(l).Count() >= 1, $"{what}: a standing fan in a lounge ({ConPlaces.Fans(l).Count()})");
        Check(l.Furniture.Any(f => f.Type == FurnitureType.HandDryer) || !c.Name.EndsWith("small"), $"{what}: a hand dryer");
        Check(l.Furniture.Any(f => f.Type is FurnitureType.Sofa or FurnitureType.Bench), $"{what}: somewhere to sit in a lounge");

        var mesh = InteriorMeshBuilder.Build(l);
        Check(mesh.Vertices.Length > 0 && mesh.Collision.Length > 0, $"{what}: meshes ({mesh.Vertices.Length} vertices) with collision");
        Check(mesh.Vertices.Length < 600_000, $"{what}: under 600k vertices");
    }

    private static void Write(string name, InteriorLayout l)
    {
        try
        {
            string dir = ProjectSettings.GlobalizePath("res://test_output/furconinside");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, $"{name}.svg"), InteriorValidator.ToSvg(l));
        }
        catch (Exception e) { GD.Print($"[furconinside] could not write the plan: {e.Message}"); }
    }

    private static Building BowlingBox(float cx, float cz, float w, float d, float h) => BowlingProbe.Box(cx, cz, w, d, h, BuildingKind.Commercial);
}
