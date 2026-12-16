using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>godot --headless --path . -- --furconinside --systems ui</c> (#2342, phase 2): the convention's hotel and hostel planned in hand-made
/// boxes on their landmark points (no map, no server): the rooms the recipe asks for, their sizes, the seats of the dining hall, the stage
/// and its clear apron, the dealers' hall's sixteen spots, the lounges' fans, the dorms' bunks, the places <see cref="ConPlaces"/> reads,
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

    private sealed record Case(string Name, Landmark Row, float W, float D, float H);

    private static readonly Case[] Cases =
    [
        new("hotel", Landmarks.Con[0], 50, 32, 21),         // 1600 m2 on 6 storeys, the band's floor
        new("hotel-narrow", Landmarks.Con[0], 90, 20, 18),   // a long thin slab: a corridor of rooms
        new("hostel", Landmarks.Con[1], 32, 22, 12),         // 700 m2 on 4 storeys
        new("hostel-small", Landmarks.Con[1], 24, 18, 9),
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

    private void Plan(Case c)
    {
        var id = c.Row.Tile;
        var at = Landmarks.LocalPoint(id, c.Row);
        var tile = new BuildingTile { Id = id, Buildings = new List<Building> { BowlingBox(at.X, at.Y, c.W, c.D, c.H) } };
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
                Check(seats >= 100, $"{what}: about 120 seats in the dining hall ({seats})");
                Check(Count(RoomType.Ballroom) == 1, $"{what}: a ballroom ({Area(RoomType.Ballroom):F0} m2)");
                var stage = l.Furniture.FirstOrDefault(f => f.Type == FurnitureType.Stage);
                Check(stage != null && stage.H >= 0.4f, $"{what}: a raised main stage ({stage?.W:F1}x{stage?.D:F1}x{stage?.H:F1})");
                Check(spots.Any(s => s.Place == FurconPlace.Stage), $"{what}: the stage's front is a place");
                Check(Count(RoomType.ConBar) == 1 && l.Furniture.Any(f => f.Type == FurnitureType.BarCounter), $"{what}: a bar with its counter");
                Check(l.Furniture.Count(f => f.Type == FurnitureType.BarStool) >= 3, $"{what}: bar stools");
                Check(Count(RoomType.FurLounge) >= 1, $"{what}: a lounge ({Count(RoomType.FurLounge)})");
                Check(Count(RoomType.DealersHall) == 1, $"{what}: a dealers' hall ({Area(RoomType.DealersHall):F0} m2)");
                Check(spots.Count(s => s.Place.StartsWith(FurconPlace.StallPrefix)) == FurconPlace.Stalls, $"{what}: eight stall spots ({spots.Count(s => s.Place.StartsWith(FurconPlace.StallPrefix))})");
                Check(spots.Count(s => s.Place.StartsWith(FurconPlace.TablePrefix)) == FurconPlace.Tables, $"{what}: eight player table spots ({spots.Count(s => s.Place.StartsWith(FurconPlace.TablePrefix))})");
                foreach (string p in new[] { FurconPlace.HotelLobby, FurconPlace.Dining, FurconPlace.Ballroom, FurconPlace.LoungeHotel, FurconPlace.DealersHall, FurconPlace.Bar })
                    Check(spots.Any(s => s.Place == p), $"{what}: place {p}");
                Check(Count(RoomType.Bedroom) >= 8, $"{what}: guest rooms ({Count(RoomType.Bedroom)})");
            }
        }
        else
        {
            bool big = c.Name == "hostel";
            Check(Count(RoomType.Dorm) >= 2, $"{what}: dorm rooms ({Count(RoomType.Dorm)})");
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
