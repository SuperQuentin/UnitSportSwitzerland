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
        foreach (var c in Cases) Plan(c);
        GD.Print($"[furconinside] RESULT: {(_ok ? "ok" : "FAILED")}");
        GetTree().Quit(_ok ? 0 : 1);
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
