using UnitSport.Player;
using System.Threading.Tasks;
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

    public override async void _Ready()
    {
        FurconBots.Cap = 0;   // the convention's own checks run without the crowd (its bots have their own: --furconbots)
        if (CmdArgs.Has("--real")) { foreach (var row in Landmarks.Con) if (Real(row) is { } l) await Walkers(row.Name, l); }
        else { StandingHands(); FixtureRule(); StageThings("a ballroom of the real hotel's size", InteriorGenerator.BallroomAlone(22.5f, 11.1f, 6.72f)); foreach (var c in Cases) Plan(c); }
        GD.Print($"[furconinside] RESULT: {(_ok ? "ok" : "FAILED")}");
        GetTree().Quit(_ok ? 0 : 1);
    }

    /// <summary>
    /// <c>--furconinside --real --chunks X:/... [--plans name]</c>: the real building of a row, read from its tile alone (no world): its outline, the
    /// wings and pieces peeled from it, its doors and storeys, then its plan, one SVG a floor with the outline in, under
    /// <c>test_output/furcon/interiors/</c> (<c>--plans</c>: the file names' prefix).
    /// </summary>
    private InteriorLayout? Real(Landmark row)
    {
        var src = GameSource();
        var id = row.Tile;
        if (src.LoadBuildingsAsync(id).GetAwaiter().GetResult() is not { } tile) { Check(false, $"{row.Name}: no tile {id} under --chunks"); return null; }
        var roads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
        var terrain = src.LoadChunkAsync(id).GetAwaiter().GetResult();
        var map = BuildingTypes.For(tile);
        int index = Enumerable.Range(0, tile.Buildings.Count).FirstOrDefault(i => map.TypeOf(i) == row.Type, -1);
        if (index < 0 || BuildingFootprint.Compute(tile, index, roads, terrain) is not { } fp) { Check(false, $"{row.Name}: not found on its tile"); return null; }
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
            Say(FormattableString.Invariant($"door {d.Slot} at ({q.Dot(fp.AxisU):F1}, {q.Dot(fp.AxisV):F1}) out ({o.Dot(fp.AxisU):F2}, {o.Dot(fp.AxisV):F2}), {d.Width:F2} x {d.Height:F2} m, run {d.Run:F1} m, sill {d.Position.Y - b.FloorY:F2} m over the floor, {d.Steps} steps of {d.Rise:F2} m"));
            Check(d.Steps == 0 || d.Rise <= LodgingRules.RiserMax + 0.001f, $"{row.Name}: a body walks up the steps of street door {d.Slot}");
        }
        foreach (var d in BuildingFootprint.ComputeDoors(tile, roads, terrain).Where(d => d.Index == index && d.Venue > 0))
        {
            var v = Venues.At(d.Venue - 1);
            var music = VenueMusic.AtDoor(d, v, fp.Key);
            var (e, no) = id.Global(d.Position.X, d.Position.Z);
            Check(music == null, FormattableString.Invariant($"{row.Name}: street door {d.Slot} at E {e:F1} N {no:F1} is a {v.Type}'s in the data and has no radio over it"));
            music?.Free();
        }
        if (InteriorGenerator.Generate(tile, index, roads, terrain) is not { } l) { Check(false, $"{row.Name}: an interior was planned"); return null; }
        foreach (var d in fp.Doors)
        {
            var e = l.EntranceOf(new DoorKey(fp.Key, d.Slot).ToString());
            var into = e == null ? null : l.GroundFloor.Rooms.Where(r => r.Openings.Any(o => o.Kind == OpeningKind.Entry && InteriorGenerator.WallPoint(r, o.Side, o.Center) is var (x, z) && Math.Abs(x - e.X) < 0.05f && Math.Abs(z - e.Z) < 0.05f)).Select(r => r.Type.ToString()).FirstOrDefault();
            Say(FormattableString.Invariant($"door {d.Slot}: {(e == null ? "NOT SERVED (no doorway in the plan)" : $"into the {into}, {e.Width:F2} m wide at ({e.X:F1}, {e.Z:F1})")}"));
            Check(e != null && into != null, $"{row.Name}: street door {d.Slot} opens into the plan");
            Check(d.Width >= 1.79f && d.Height >= 2.29f, FormattableString.Invariant($"{row.Name}: street door {d.Slot} is {d.Width:F2} x {d.Height:F2} m"));
        }
        Floors(row.Name, l);
        var problems = InteriorValidator.Validate(l);
        Check(problems.Count == 0, $"{row.Name}: the plan validates{(problems.Count == 0 ? "" : ": " + string.Join("; ", problems.Take(8)))}");
        Comfort(row.Name, l);
        Furnished(row.Name, l);
        if (row.Type == BuildingType.ConHotel)
            // seats per m2 of the hall, no longer a flat 100 (#2342 step 4): 2.4 x 0.9 m tables with real chairs and 1.2 m aisles seat one in 2.6 m2 at best; the number is printed
            Check(ConPlaces.DiningSeats(l) >= 0.38f * l.Floors.SelectMany(fl => fl.Rooms).Where(r => r.Type == RoomType.ConDining).Sum(r => r.FloorArea) && ConPlaces.StageOf(l) != null && ConPlaces.DanceFloorOf(l) != null, $"{row.Name}: {ConPlaces.DiningSeats(l)} seats in the dining hall, a stage and a dance floor");
        foreach (var (fl, f) in l.Floors.Select((x, i) => (x, i)))
            Say(FormattableString.Invariant($"floor {f}: {fl.Rooms.Sum(r => r.FloorArea):F0} m2, ") + string.Join(", ", fl.Rooms.GroupBy(r => r.Type).Select(g => FormattableString.Invariant($"{g.Key} x{g.Count()} {g.Sum(r => r.FloorArea):F0} m2"))));
        var spots = ConPlaces.Of(l);
        Say("places: " + string.Join(" ", spots.Select(s => s.Place)));
        foreach (var s in spots) Check(_placed.Add(s.Place), $"{row.Name}: the place {s.Place} is in one building only");
        string[] want = row.Type == BuildingType.ConHotel ? FurconPlace.InHotel : FurconPlace.InHostel;
        Check(want.All(p => spots.Any(s => s.Place == p)) && spots.All(s => want.Contains(s.Place)), $"{row.Name}: every place of the building is in its plan ({string.Join(" ", want.Where(p => spots.All(s => s.Place != p)))})");
        Fronts(row.Name, l);
        var fine = PlanOutline.FineGrid(b, fp.Center, fp.AxisU, fp.Width, fp.Depth);
        string dir = ProjectSettings.GlobalizePath("res://test_output/furcon/interiors");
        Directory.CreateDirectory(dir);
        string name = (CmdArgs.Value("--plans") ?? "plan") + (row.Type == BuildingType.ConHotel ? "_hotel" : "_hostel");
        for (int f = 0; f < l.Floors.Count; f++)
            File.WriteAllText(Path.Combine(dir, $"{name}_{f}.svg"), InteriorValidator.ToSvg(l, fine == null ? null : PlanOutline.Rings(fine, fp.Width, fp.Depth), null, f));
        return l;
    }

    /// <summary>
    /// How far a body standing against a con table has its hands into the top (measured, not judged): the body stops its radius from the edge, and what of the figure at the top's height
    /// reaches past that, ahead and to each side; standing still, and through a walking step pressed against it.
    /// </summary>
    private static void StandingHands()
    {
        const float top = InteriorGenerator.ConTableH, under = top - 0.05f;
        float radius = Player.FootPlayer.BodyRadius;
        foreach (float speed in new[] { 0f, 1.4f })
        {
            float ahead = 0, aside = 0;
            for (int i = 0; i < (speed > 0 ? 16 : 1); i++)
            {
                var j = Avatar.HumanMeshBuilder.StrideJoints(speed, i * Mathf.Tau / 16);
                foreach (var w in new[] { (int)Avatar.HumanMeshBuilder.Joint.WristL, (int)Avatar.HumanMeshBuilder.Joint.WristR })
                    if (i == 0) GD.Print(FormattableString.Invariant($"[furconinside]      standing, speed {speed:F1}: wrist at {j[w].X:F2} aside, {-j[w].Z:F2} ahead, {j[w].Y:F2} up"));
                var s = new Avatar.MeshScratch();
                Avatar.HumanMeshBuilder.AppendJoints(s, Avatar.HumanPalette.ForRider(3), j, false);
                foreach (var v in s.Build().SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array())
                    if (v.Y > under && v.Y < top) { ahead = Math.Max(ahead, -v.Z); aside = Math.Max(aside, Math.Abs(v.X)); }
            }
            GD.Print(FormattableString.Invariant($"[furconinside]      standing, speed {speed:F1}, at the top's height ({under:F2}..{top:F2} m): {ahead:F2} m ahead, {aside:F2} m aside; the body stops {radius:F2} m off the edge, so {ahead - radius:F2} m into the top facing it, {aside - radius:F2} m side on"));
        }
    }

    /// <summary>The plan of the real building of a row, read from its tile under <c>--chunks</c> (pictures); null when it is not there.</summary>
    public static InteriorLayout? RealPlan(Landmark row)
    {
        var src = GameSource();
        if (src.LoadBuildingsAsync(row.Tile).GetAwaiter().GetResult() is not { } tile) return null;
        var map = BuildingTypes.For(tile);
        int index = Enumerable.Range(0, tile.Buildings.Count).FirstOrDefault(i => map.TypeOf(i) == row.Type, -1);
        return index < 0 ? null : InteriorGenerator.Generate(tile, index, src.LoadRoadsAsync(row.Tile).GetAwaiter().GetResult(), src.LoadChunkAsync(row.Tile).GetAwaiter().GetResult());
    }

    /// <summary>The tiles as the game reads them: every building's floor lifted to its street (#2271), which moves the sills, the steps and which doors fit. Read without it this check
    /// listed other street doors than the game made.</summary>
    private static UnitSport.Terrain.IChunkSource GameSource() =>
        new UnitSport.Terrain.CachingChunkSource(new UnitSport.Terrain.LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks"));

    private readonly HashSet<string> _placed = new(StringComparer.Ordinal);

    /// <summary>From the main door's sill the walkable surface (the bots', baked from the collision) leads into every room of every floor but the closets: stairs, doorways and furniture included.</summary>
    private void Floors(string what, InteriorLayout l)
    {
        var mesh = InteriorManager.Bake(InteriorMeshBuilder.Build(l).Collision);
        var map = NavigationServer3D.MapCreate();
        NavigationServer3D.MapSetCellSize(map, mesh.CellSize);
        NavigationServer3D.MapSetCellHeight(map, mesh.CellHeight);
        NavigationServer3D.MapSetActive(map, true);
        NavigationServer3D.MapSetUseAsyncIterations(map, false);   // ready at the forced update below, not a few frames on
        var region = NavigationServer3D.RegionCreate();
        NavigationServer3D.RegionSetUseAsyncIterations(region, false);
        NavigationServer3D.RegionSetMap(region, map);
        NavigationServer3D.RegionSetNavigationMesh(region, mesh);
        NavigationServer3D.MapForceUpdate(map);
        var e = l.Entrances[0];
        var from = new Vector3(e.X + e.InX, l.EntranceY(e), e.Z + e.InZ);
        var cut = new List<string>();
        int rooms = 0, capped = 0;
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                if (r.Type is RoomType.ToiletStall or RoomType.Storage) continue;
                rooms++;
                var to = new Vector3(float.NaN, 0, 0);
                for (float x = r.X0 + 0.4f; x < r.X1 && float.IsNaN(to.X); x += 0.4f)
                    for (float z = r.Z0 + 0.4f; z < r.Z1; z += 0.4f)
                        if (NavigationServer3D.MapGetClosestPoint(map, new Vector3(x, l.FloorY(f), z)) is var p && r.Holds(p.X, p.Z) && Math.Abs(p.Y - l.FloorY(f)) < 0.25f) { to = p; break; }
                var way = float.IsNaN(to.X) ? [] : InteriorManager.WayOn(map, from, to);
                if (way.Length == 0 || way[^1].DistanceTo(to) > 0.5f) cut.Add(FormattableString.Invariant($"floor {f} {r.Type} ({(way.Length == 0 ? "no floor" : $"ends at {way[^1]} for {to}")})"));
                else if (NavigationServer3D.MapGetPath(map, from, to, true) is var old && (old.Length == 0 || old[^1].DistanceTo(to) > 0.5f)) capped++;
            }
        // where bots are sent, for every place and 60 bots: the walkable point nearest to it is in the place's own room, not across a wall
        var off = new List<string>();
        int spots = 0;
        foreach (string place in ConPlaces.Of(l).Select(s => s.Place).Distinct())
            foreach (float spread in new[] { 0f, 0.4f, 3f, 5f })
                for (int n = 0; n < 60; n++)
                {
                    if (FurconBrain.PlanSpot(l, place, n, n % 7, spread) is not { } g) continue;
                    spots++;
                    var p = NavigationServer3D.MapGetClosestPoint(map, new Vector3(g.X, l.FloorY(g.Floor), g.Z));
                    int want = InteriorNav.RoomAt(l.Floors[g.Floor], new Vector2(g.X, g.Z)), got = InteriorNav.RoomAt(l.Floors[g.Floor], new Vector2(p.X, p.Z));
                    if (got != want) off.Add(FormattableString.Invariant($"{place} spread {spread}: ({g.X:F1}, {g.Z:F1}) leads to {(got < 0 ? "no room" : l.Floors[g.Floor].Rooms[got].Type)}"));
                }
        Check(off.Count == 0, $"{what}: {spots - off.Count} of {spots} spots bots are sent to are in their place's room{(off.Count == 0 ? "" : ": " + string.Join("; ", off.Take(8)))}");
        NavigationServer3D.FreeRid(region);
        NavigationServer3D.FreeRid(map);
        Check(cut.Count == 0, $"{what}: the walkable surface joins the main door to all {rooms} rooms ({mesh.GetPolygonCount()} polygons; {capped} of them past the engine's default search){(cut.Count == 0 ? "" : ": " + string.Join("; ", cut.Take(12)) + $" ({cut.Count})")}");
    }

    /// <summary>
    /// A body with the walker's size and settings on each way from the main door to a ground-floor room, as a bot walks it: straight from point to point, the next one
    /// from 0.35 m, easing to its pace. Corners of walls and furniture are brushed, never stuck at (#2342: bots stood still at a sofa for minutes, the way beside it free).
    /// </summary>
    private async Task Walkers(string what, InteriorLayout l)
    {
        const float pace = 1.9f, dt = 1f / 60;
        var data = InteriorMeshBuilder.Build(l).Collision;
        var house = new StaticBody3D();
        house.AddChild(new CollisionShape3D { Shape = new ConcavePolygonShape3D { Data = data, BackfaceCollision = true } });
        AddChild(house);
        // as deep and as turned as the game sets one: at the origin no step ever lost its floor
        var placed = new Transform3D(new Basis(Vector3.Up, Mathf.DegToRad(-162)), new Vector3(-250, -3000, -100));
        house.GlobalTransform = placed;
        var mesh = InteriorManager.Bake(data);
        var map = NavigationServer3D.MapCreate();
        NavigationServer3D.MapSetCellSize(map, mesh.CellSize);
        NavigationServer3D.MapSetCellHeight(map, mesh.CellHeight);
        NavigationServer3D.MapSetActive(map, true);
        NavigationServer3D.MapSetUseAsyncIterations(map, false);
        var region = NavigationServer3D.RegionCreate();
        NavigationServer3D.RegionSetUseAsyncIterations(region, false);
        NavigationServer3D.RegionSetMap(region, map);
        NavigationServer3D.RegionSetNavigationMesh(region, mesh);
        NavigationServer3D.MapForceUpdate(map);
        var walks = new List<(CharacterBody3D Body, Vector3[] Way, string Room)>();
        foreach (var e in l.AllEntrances())
        for (int f = 0; f < 1; f++)
            foreach (var r in l.Floors[f].Rooms)
                foreach (var (x, z) in new[] { (0.2f, 0.2f), (0.8f, 0.2f), (0.5f, 0.5f), (0.2f, 0.8f), (0.8f, 0.8f) })
                {
                    if (r.Type is RoomType.ToiletStall or RoomType.Storage) continue;
                    var from = new Vector3(e.X + e.InX, l.EntranceY(e), e.Z + e.InZ);
                    var to = NavigationServer3D.MapGetClosestPoint(map, new Vector3(Mathf.Lerp(r.X0, r.X1, x), l.FloorY(f), Mathf.Lerp(r.Z0, r.Z1, z)));
                    var way = InteriorManager.WayOn(map, from, to);
                    if (way.Length < 2) continue;
                    foreach (var w in new[] { way, way.Reverse().ToArray() })
                    {
                        var b = new CharacterBody3D { FloorMaxAngle = Mathf.DegToRad(66), FloorSnapLength = 0.5f, FloorBlockOnWall = true, SlideOnCeiling = true, CollisionLayer = 0,
                            WallMinSlideAngle = CmdArgs.Has("--wallstop") ? FootPlayer.OutdoorWallSlideAngle : 0f };   // --wallstop: as before #2342, to see them stand still
                        b.AddChild(new CollisionShape3D { Shape = new CapsuleShape3D { Radius = FootPlayer.BodyRadius, Height = 1.75f }, Position = new Vector3(0, 0.875f, 0) });
                        AddChild(b);
                        b.GlobalPosition = placed * (w[0] with { Y = w[0].Y + 0.02f });
                        walks.Add((b, w.Select(q => placed * q).ToArray(), $"{(w == way ? "to" : "from")} floor {f} {r.Type}"));
                    }
                }
        var wish = new Vector3[walks.Count];
        var leg = new int[walks.Count];
        var still = new int[walks.Count];
        var stuck = new List<string>();
        int there = 0, again = 0;
        var asked = new bool[walks.Count];
        for (int t = 0; t < 60 * 240 && there + stuck.Count < walks.Count; t++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            for (int i = 0; i < walks.Count; i++)
            {
                var (b, way, room) = walks[i];
                if (leg[i] >= way.Length || still[i] > 120) continue;
                // a bot thinks five times a second and keeps its wish between: it goes past a point a little
                if ((t + i) % 12 == 0)
                {
                    var to = (way[leg[i]] - b.GlobalPosition) with { Y = 0 };
                    if (to.Length() < 0.35f) { wish[i] = Vector3.Zero; if (++leg[i] >= way.Length) there++; still[i] = 0; continue; }
                    wish[i] = to.Normalized() * pace;
                }
                if (wish[i] == Vector3.Zero) still[i] = 0;
                var v = b.Velocity;
                var was = b.GlobalPosition;
                var d = wish[i];
                b.Velocity = new Vector3(Mathf.MoveToward(v.X, d.X, 12 * dt), b.IsOnFloor() ? 0 : v.Y - 9.8f * dt, Mathf.MoveToward(v.Z, d.Z, 12 * dt));
                b.MoveAndSlide();
                still[i] = b.GlobalPosition.DistanceTo(was) < 0.002f ? still[i] + 1 : 0;
                if (still[i] > 120 && !asked[i])
                {
                    // two seconds without headway: the way asked again from here, as BotVisit does
                    var rest = InteriorManager.WayOn(map, placed.AffineInverse() * b.GlobalPosition, placed.AffineInverse() * way[^1]);
                    walks[i] = (b, rest.Select(q => placed * q).ToArray(), room);
                    (asked[i], still[i], leg[i], wish[i]) = (true, 0, 0, Vector3.Zero);
                    again++;
                }
                if (still[i] > 120) stuck.Add(FormattableString.Invariant($"{room} at {placed.AffineInverse() * b.GlobalPosition:F2} for {placed.AffineInverse() * way[leg[i]]:F2}, wall {placed.Basis.Inverse() * (b.IsOnWall() ? b.GetWallNormal() : Vector3.Zero):F2}"));
            }
        }
        Check(stuck.Count == 0 && there == walks.Count, $"{what}: {there} of {walks.Count} walks by the bots' ways arrive ({again} asked the way again), {stuck.Count} stand still at a corner{(stuck.Count == 0 ? "" : ": " + string.Join("; ", stuck.Take(6)))}");
        foreach (var w in walks) w.Body.QueueFree();
        house.QueueFree();
        NavigationServer3D.FreeRid(region);
        NavigationServer3D.FreeRid(map);
    }

    /// <summary>The den's desks from both sides: the dealer in the seller's strip behind the desk, the customer's point on free floor before it, in the hall and in reach of the desk.</summary>
    private void Fronts(string what, InteriorLayout l)
    {
        var wrong = new List<string>();
        int n = 0;
        foreach (var s in ConPlaces.Of(l))
        {
            if (!s.Place.StartsWith(FurconPlace.StallPrefix) && !s.Place.StartsWith(FurconPlace.TablePrefix)) continue;
            n++;
            var hall = l.Floors[s.Floor].Rooms.First(r => r.Holds(s.X, s.Z));
            var desk = l.Furniture.First(p => p.Floor == s.Floor && p.X == s.X && p.Z == s.Z);
            var face = new Vector2(MathF.Sin(desk.Turns * MathF.PI / 2), MathF.Cos(desk.Turns * MathF.PI / 2));
            var front = ConPlaces.FrontOf(l, s);
            var dealer = new Vector2(s.X, s.Z) + face * FurconDenDress.DealerZ(desk.D);
            foreach (var (who, at, side) in new[] { ("customer", new Vector2(front.X, front.Z), 1f), ("dealer", dealer, -1f) })
            {
                float off = (at - new Vector2(s.X, s.Z)).Dot(face) * side;
                if (off < desk.D / 2 + 0.3f || off > DenRules.Reach || !hall.Holds(at.X, at.Y)) wrong.Add(FormattableString.Invariant($"{s.Place}: the {who} {off:F2} m from its middle"));
                if (l.Furniture.Any(p => p.Floor == s.Floor && p.H > 0.3f && Math.Abs(p.X - at.X) < (p.Turns % 2 == 0 ? p.W : p.D) / 2 + 0.3f && Math.Abs(p.Z - at.Y) < (p.Turns % 2 == 0 ? p.D : p.W) / 2 + 0.3f)) wrong.Add($"{s.Place}: the {who} stands in a piece");
            }
        }
        // the bar's spot is a metre before its front edge, whichever way it is turned (its W and D are its own): asked for all four, the real hotel has it turned 2
        if (ConPlaces.Of(l).Any(s => s.Place == "bar"))
        {
            var bar = l.Furniture.First(p => p.Type == FurnitureType.BarCounter && l.Floors[p.Floor].Rooms.First(r => r.Holds(p.X, p.Z)).Type == RoomType.ConBar);
            int turns = bar.Turns;
            var off = new float[4];
            for (int t = 0; t < 4; t++)
            {
                bar.Turns = t;
                var at = ConPlaces.Of(l).First(s => s.Place == "bar");
                off[t] = (new Vector2(at.X, at.Z) - new Vector2(bar.X, bar.Z)).Dot(new Vector2(MathF.Sin(t * MathF.PI / 2), MathF.Cos(t * MathF.PI / 2))) - bar.D / 2;
            }
            bar.Turns = turns;
            Check(off.All(o => Math.Abs(o - 1) < 0.05f), FormattableString.Invariant($"{what}: the bar ({bar.W:F1} x {bar.D:F1} m, turned {turns}) is ordered at 1 m from its front edge, turned any way ({off[0]:F2}, {off[1]:F2}, {off[2]:F2}, {off[3]:F2})"));
        }
        Check(wrong.Count == 0, $"{what}: at the den's {n} desks the dealer stands behind and the customer before{(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong.Take(6)))}");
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

    /// <summary>
    /// The furnishing of step 4, read off the finished plan: tables of 2.4 x 0.9 m at 0.75 m with chairs a hand off them every 0.6 m; a counter at each side of the kitchen's hatch with floor
    /// before it; the till (when the building is a shop) in the lobby and in no other room; a lamp hung from a ceiling that is there over every light; the dealers' backdrops out of
    /// the seller's strip; and that no seated hand or knee is in a tabletop. The fixture and bunk rules are <see cref="InteriorValidator.Fixtures"/>'s, run by the validator above.
    /// </summary>
    private void Furnished(string what, InteriorLayout l)
    {
        var wrong = new List<string>();
        GD.Print("[furconinside]      pieces: " + string.Join(" ", l.Furniture.GroupBy(p => p.Type).OrderByDescending(g => g.Count()).Take(14).Select(g => g.Key + "=" + g.Count())));
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                var here = l.Furniture.Where(p => p.Floor == f && r.Holds(p.X, p.Z)).ToList();
                if (r.Type is RoomType.ConDining or RoomType.Conference)
                {
                    var tables = here.Where(p => p.Type == FurnitureType.Table).ToList();
                    foreach (var t in tables)
                    {
                        if (t.W < InteriorGenerator.ConTableLen - 0.01f || t.D < InteriorGenerator.ConTableDep - 0.01f || Math.Abs(t.H - InteriorGenerator.ConTableH) > 0.011f) wrong.Add(FormattableString.Invariant($"floor {f} {r.Type}: a table {t.W:F2} x {t.D:F2} x {t.H:F2} m"));
                        var rect = new RectPlan(t.X - (t.Turns % 2 == 0 ? t.W : t.D) / 2, t.Z - (t.Turns % 2 == 0 ? t.D : t.W) / 2, t.X + (t.Turns % 2 == 0 ? t.W : t.D) / 2, t.Z + (t.Turns % 2 == 0 ? t.D : t.W) / 2);
                        int chairs = here.Count(c => c.Type == FurnitureType.ConChair && c.X > rect.X0 - 0.8f && c.X < rect.X1 + 0.8f && c.Z > rect.Z0 - 0.8f && c.Z < rect.Z1 + 0.8f);
                        if (chairs < (int)(Math.Max(t.W, t.D) / InteriorGenerator.ConSeatPitch)) wrong.Add($"floor {f} {r.Type}: a table with {chairs} chairs");
                    }
                    if (tables.Count == 0) wrong.Add($"floor {f}: a {r.Type} without a table");
                    if (r.Type == RoomType.ConDining && !here.Any(p => p.Type == FurnitureType.ServingCounter)) wrong.Add("the dining hall has no counter at the hatch");
                }
                if (r.Type == RoomType.GastroKitchen && f == l.Below && r.Openings.Any(o => o.Kind == OpeningKind.Window && o.Open) && !here.Any(p => p.Type == FurnitureType.ServingCounter)) wrong.Add("the kitchen has no counter at the hatch");
                if (r.Type is RoomType.Bedroom && r.Area >= 24 && here.Count < 6) wrong.Add(FormattableString.Invariant($"floor {f}: a {r.Area:F0} m2 bedroom with {here.Count} pieces"));
                if (r.Type == RoomType.FurLounge && !here.Any(p => p.Type == FurnitureType.CoffeeTable)) wrong.Add($"floor {f}: a lounge without a low table to sit round");
                // the dance floor takes most of the ballroom's free floor, the DJ booth stands at the stage's end (playtest of 18 Dec 2026)
                if (r.Type == RoomType.Ballroom && here.FirstOrDefault(p => p.Type == FurnitureType.Stage) is { } stage)
                {
                    var floorPiece = here.FirstOrDefault(p => p.Type == FurnitureType.DanceFloor);
                    // the free floor: the room less the stage and its 4 m apron (a metre wider than it)
                    float across = stage.W, deep = stage.D;
                    float free = r.FloorArea - (deep + 4f) * (across + 1f);
                    float share = floorPiece == null ? 0 : floorPiece.W * floorPiece.D / free;
                    GD.Print(FormattableString.Invariant($"[furconinside]      {what}: ballroom {r.Width:F1} x {r.Depth:F1} m, dance floor {floorPiece?.W ?? 0:F1} x {floorPiece?.D ?? 0:F1} m ({share:P0} of the {free:F0} m2 off the stage and its apron)"));
                    // how far out from the stage's wall a point is, along where the stage faces
                    float Ahead(float x, float z) => (x - stage.X) * MathF.Sin(stage.Turns * MathF.PI / 2) + (z - stage.Z) * MathF.Cos(stage.Turns * MathF.PI / 2);
                    if (share < 0.5f) wrong.Add(FormattableString.Invariant($"floor {f}: the dance floor is {share:P0} of the ballroom's free floor"));
                    if (here.FirstOrDefault(p => p.Type == FurnitureType.DjBooth) is { } booth && floorPiece != null
                        && Ahead(booth.X, booth.Z) > Ahead(floorPiece.X, floorPiece.Z))
                        wrong.Add($"floor {f}: the DJ booth stands farther from the stage than the dance floor's middle");
                    // the double doors swing in beside the dancers, never through one: nobody dances where a leaf goes
                    if (floorPiece != null)
                    {
                        const float by = FurconBotRules.DanceMargin - 0.35f;   // from the floor's edge to a dancer's shoulder
                        float hx = (floorPiece.Turns % 2 == 0 ? floorPiece.W : floorPiece.D) / 2 - by, hz = (floorPiece.Turns % 2 == 0 ? floorPiece.D : floorPiece.W) / 2 - by;
                        var danced = new RectPlan(floorPiece.X - hx, floorPiece.Z - hz, floorPiece.X + hx, floorPiece.Z + hz);
                        foreach (var door in l.InnerDoors.Where(d => d.Floor == f && l.Floors[f].Rooms[d.Room] == r))
                            if (InteriorGenerator.SwingOf(l, door).Overlaps(danced)) wrong.Add(FormattableString.Invariant($"floor {f}: a leaf of the ballroom's door at {door.Side} {door.Center:F1} swings through the dancers"));
                    }
                }
                if (r.Type != RoomType.Lobby && f == l.Below && here.Any(p => p.Type == FurnitureType.ShopCounter)) wrong.Add($"a till in the {r.Type}");
                // every light is a lamp on a ceiling: under the room's, clear of the holes in it
                var holes = f + Math.Max(1, r.Span) < l.Floors.Count ? l.Floors[f + Math.Max(1, r.Span)].Holes : [];
                if (r.Type != RoomType.ToiletStall)
                    foreach (var at in RoomLights.LampsOf(l, f, r, out _, out _))
                    {
                        float ceiling = l.FloorY(f) + l.ClearOf(r);
                        if (!r.Holds(at.X, at.Z) || Math.Abs(at.Y + 0.3f - ceiling) > 0.001f || holes.Any(h => at.X > h.X0 && at.X < h.X1 && at.Z > h.Z0 && at.Z < h.Z1)) wrong.Add(FormattableString.Invariant($"floor {f} {r.Type}: a lamp at {at.X:F1}, {at.Z:F1} with no ceiling over it"));
                    }
            }
        // exit signs (playtest of 18 Dec 2026, note 7): over every street door, and in every public room of the ground floor over its way out, above the doorway
        var ground = l.Floors[l.Below];
        var signs = l.Furniture.Where(p => p.Floor == l.Below && p.Type == FurnitureType.ExitSign).ToList();
        foreach (var r in ground.Rooms)
        {
            foreach (var o in r.Openings.Where(o => o.Kind == OpeningKind.Entry && o.Edge == null))
            {
                var (ex, ez) = InteriorGenerator.WallPoint(r, o.Side, o.Center);
                if (!signs.Any(s => MathF.Abs(s.X - ex) + MathF.Abs(s.Z - ez) < 0.3f && s.Lift >= o.Top)) wrong.Add(FormattableString.Invariant($"no exit sign over the street door at ({ex:F1}, {ez:F1})"));
            }
            bool publicRoom = r.Type is RoomType.Lobby or RoomType.Corridor or RoomType.Ballroom or RoomType.ConDining or RoomType.ConBar or RoomType.DealersHall or RoomType.FurLounge or RoomType.Conference;
            if (publicRoom && !signs.Any(s => r.Holds(s.X, s.Z))) wrong.Add($"the ground floor's {r.Type} has no exit sign");
        }
        GD.Print($"[furconinside]      {what}: {signs.Count} exit signs on the ground floor");

        // the dealers' backdrop (a board on posts at 0.4 m behind the desk's middle, 1.8 m wide) stands on the desk, not in the seller's 1.0 m strip behind it
        var board = FurconDenModels.Board().GetAabb();
        const float deskBack = -LodgeDen.DeskDepth / 2;
        if (board.Position.Z - 0.38f < deskBack - 0.001f || board.End.Z - 0.38f > 0.001f || board.End.X > LodgeDen.Desk / 2 + 0.11f) wrong.Add(FormattableString.Invariant($"a stall's backdrop reaches z {board.Position.Z - 0.38f:F2}, past the desk's back at {deskBack:F2}: into the seller's strip"));
        // seated, a hand rests on the thigh and a knee is bent over the front of the seat: neither is in a tabletop (0.05 m thick, its top at the table's height)
        var rig = Avatar.SeatedFigure.Joints(new Avatar.SeatAnchor(0, new Vector3(0, 0.46f, 0), 0.12f, 0f));
        foreach (var (name, j) in new[] { ("left wrist", Avatar.HumanMeshBuilder.Joint.WristL), ("right wrist", Avatar.HumanMeshBuilder.Joint.WristR), ("left knee", Avatar.HumanMeshBuilder.Joint.KneeL), ("right knee", Avatar.HumanMeshBuilder.Joint.KneeR) })
        {
            var q = rig[(int)j];
            float forward = Math.Abs(q.Z), y = 0.46f + q.Y;   // in front of the hip, over the floor
            float past = forward - InteriorGenerator.ChairStandoff;   // beyond the table's edge
            bool through = past > 0 && y + 0.04f > InteriorGenerator.ConTableH - 0.05f && y - 0.04f < InteriorGenerator.ConTableH;
            if (_seatedPrinted == 0) GD.Print(FormattableString.Invariant($"[furconinside]      seated {name}: {forward:F2} m ahead of the hip, {y:F2} m over the floor; the table's edge is {InteriorGenerator.ChairStandoff:F2} m ahead, its top at {InteriorGenerator.ConTableH:F2}"));
            if (through) wrong.Add(FormattableString.Invariant($"a seated {name} ({forward:F2} m ahead, {y:F2} m up) is in a tabletop"));
        }
        _seatedPrinted++;
        Essentials(what, l);
        StageThings(what, l);
        Check(wrong.Count == 0, $"{what}: furnished (tables, hatch, till, lamps, backdrops, seated hands){(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong.Distinct().Take(8)))}");
    }

    private int _seatedPrinted;

    /// <summary>
    /// What the stage adds to the ballroom stands in the ballroom, whichever way the stage faces (playtest of 22 Dec 2026, note 8: "I see no puppet", the real
    /// hotel's booth stood behind the back wall): the nodes themselves, as drawn. The booth is wholly over the deck, the light bar over the front half of it.
    /// </summary>
    private void StageThings(string what, InteriorLayout l)
    {
        if (ConPlaces.StageOf(l) is not { } st) return;
        var piece = l.Furniture.Last(p => p.Floor == st.Floor && p.Type == FurnitureType.Stage && st.Room.Holds(p.X, p.Z));
        var holder = new Node3D();
        AddChild(holder);
        var wrong = new List<string>();
        if (FurconStage.AddTo(holder, l) is { } stage)
        {
            // the deck and the room as boxes of the plan
            float hx = (piece.Turns % 2 == 0 ? piece.W : piece.D) / 2, hz = (piece.Turns % 2 == 0 ? piece.D : piece.W) / 2;
            var deck = new RectPlan(piece.X - hx, piece.Z - hz, piece.X + hx, piece.Z + hz);
            foreach (var mesh in stage.FindChildren("*", "MeshInstance3D", true, false).OfType<MeshInstance3D>())
            {
                string path = stage.GetPathTo(mesh).ToString();
                if (path.Contains("Beam")) continue;   // PartyRules' spots: their own check
                var box = holder.GlobalTransform.AffineInverse() * mesh.GlobalTransform * mesh.GetAabb();
                bool Inside(RectPlan r) => box.Position.X > r.X0 - 0.01f && box.End.X < r.X1 + 0.01f && box.Position.Z > r.Z0 - 0.01f && box.End.Z < r.Z1 + 0.01f;
                if (!Inside(new RectPlan(st.Room.X0, st.Room.Z0, st.Room.X1, st.Room.Z1)))
                    wrong.Add(FormattableString.Invariant($"{path} at {box.GetCenter().X:F1}, {box.GetCenter().Z:F1} is out of the room"));
                else if (path.Contains("PuppetBooth") && !Inside(deck)) wrong.Add($"{path} is off the deck");
                else if (path.Contains("LightBar") && Math.Max(box.Size.X, box.Size.Z) < Math.Min(piece.W, 7f) - 2f) wrong.Add(FormattableString.Invariant($"the light bar is {Math.Max(box.Size.X, box.Size.Z):F1} m long over a {piece.W:F1} m stage"));
            }
        }
        else wrong.Add("no stage node");
        holder.Free();
        Check(wrong.Count == 0, $"{what}: the puppet booth, the lights and the stand are in the ballroom, the booth on the deck (stage turned {piece.Turns}){(wrong.Count == 0 ? "" : ": " + string.Join("; ", wrong.Take(6)))}");
    }

    /// <summary>
    /// Every room of the convention has what makes it that room (#2342): a kitchen its cook line, a fridge, a sink, a work counter and the counter at the hatch; a dorm bunks and a wardrobe;
    /// a bedroom a bed and a wardrobe; the lobby the desk; the dining hall tables and its counter; a lounge somewhere to sit; a conference room a table and chairs. A piece the generator could not
    /// place is silent, so this reads the plan.
    /// </summary>
    private void Essentials(string what, InteriorLayout l)
    {
        var missing = new List<string>();
        for (int f = 0; f < l.Floors.Count; f++)
            foreach (var r in l.Floors[f].Rooms)
            {
                var have = l.Furniture.Where(p => p.Floor == f && r.Holds(p.X, p.Z)).Select(p => p.Type).ToHashSet();
                string[] need = r.Type switch
                {
                    RoomType.GastroKitchen => ["CookLine", "Fridge", "Sink", "Counter", .. (f == l.Below && r.Openings.Any(o => o.Kind == OpeningKind.Window && o.Open) ? new[] { "ServingCounter" } : [])],
                    RoomType.Dorm => ["BunkBed", "Wardrobe"],
                    RoomType.Bedroom => ["Bed", "Wardrobe"],
                    RoomType.Lobby => ["ConDesk"],
                    RoomType.ConDining => ["Table", "ConChair", "ServingCounter"],
                    RoomType.Conference => ["Table", "ConChair"],
                    _ => [],
                };
                foreach (var n in need)
                    if (!have.Contains(Enum.Parse<FurnitureType>(n)) && !(n == "Bed" && have.Contains(FurnitureType.SingleBed))) missing.Add($"floor {f} {r.Type} ({r.Area:F0} m2, {r.Width:F1} x {r.Depth:F1}): no {n}");
                if (r.Type == RoomType.Lobby && r.Area >= 20 && !have.Overlaps([FurnitureType.Sofa, FurnitureType.Armchair, FurnitureType.Bench])) missing.Add($"floor {f} lobby ({r.Area:F0} m2): nowhere to wait");
                if (r.Type == RoomType.FurLounge && !have.Overlaps([FurnitureType.Sofa, FurnitureType.Armchair, FurnitureType.Bench, FurnitureType.ConChair])) missing.Add($"floor {f} lounge: nothing to sit on");
            }
        Check(missing.Count == 0, $"{what}: every room has its essential pieces{(missing.Count == 0 ? "" : ": " + string.Join("; ", missing.Take(12)) + (missing.Count > 12 ? $" (+{missing.Count - 12})" : ""))}");
    }

    /// <summary>
    /// The fixture rule fails what it should and passes what it should (#2342, step 4): a wardrobe with its back to the room (and its front to a wall), a desk with another piece in
    /// front of it, a hatch counter away from a hatch, and bunks with no way in each fail; the same pieces the right way round, with room before them, and bunks with a way in pass.
    /// </summary>
    private void FixtureRule()
    {
        InteriorLayout Make(params FurniturePlan[] pieces)
        {
            var l = new InteriorLayout { StoreyHeight = 3f, Type = BuildingType.ConHotel };
            l.Floors.Add(new FloorPlan { Rooms = { new RoomPlan { Type = RoomType.Bedroom, X0 = 0, Z0 = 0, X1 = 6, Z1 = 6 } } });
            l.Furniture.AddRange(pieces);
            return l;
        }
        FurniturePlan P(FurnitureType t, float x, float z, int turns, float w, float d, float h) => new() { Type = t, X = x, Z = z, Turns = turns, W = w, D = d, H = h };
        var ward = P(FurnitureType.Wardrobe, 3, 6 - 0.08f - 0.3f, 0, 1.4f, 0.6f, 2.0f);   // faces +Z, back to the room, front to the Z1 wall
        Check(InteriorValidator.Fixtures(Make(ward)).Any(e => e.Contains("wall behind it")), "fixture rule: a wardrobe with its back to the room fails");
        var wardOk = P(FurnitureType.Wardrobe, 3, 6 - 0.08f - 0.3f, 2, 1.4f, 0.6f, 2.0f);
        Check(InteriorValidator.Fixtures(Make(wardOk)).Count == 0, "fixture rule: a wardrobe with its back to the wall and floor before it passes");
        var crate = P(FurnitureType.Crate, 3, 6 - 0.08f - 0.3f - 0.9f, 0, 0.8f, 0.8f, 0.8f);
        Check(InteriorValidator.Fixtures(Make(wardOk, crate)).Any(e => e.Contains("before it")), "fixture rule: a crate in the 0.7 m before a wardrobe fails");
        var bunkA = P(FurnitureType.BunkBed, 1.0f, 2.0f, 0, 0.9f, 2.0f, 1.7f);
        var bunkB = P(FurnitureType.BunkBed, 2.05f, 2.0f, 0, 0.9f, 2.0f, 1.7f);
        Check(InteriorValidator.Fixtures(Make(P(FurnitureType.BunkBed, 0.55f, 2.0f, 0, 0.9f, 2.0f, 1.7f), bunkB)).Any(e => e.Contains("way in")), "fixture rule: bunks 0.15 m apart against a wall fail");
        Check(InteriorValidator.Fixtures(Make(P(FurnitureType.BunkBed, 0.55f, 2.0f, 0, 0.9f, 2.0f, 1.7f), P(FurnitureType.BunkBed, 2.2f, 2.0f, 0, 0.9f, 2.0f, 1.7f))).Count == 0, "fixture rule: bunks with 0.8 m between them pass");
        _ = bunkA;
        var counter = P(FurnitureType.ServingCounter, 3, 6 - 0.08f - 0.3f, 2, 3.0f, 0.6f, 0.95f);
        Check(InteriorValidator.Fixtures(Make(counter)).Any(e => e.Contains("not at a hatch")), "fixture rule: a serving counter away from a hatch fails");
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
        Furnished(what, l);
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
                Check(seats >= 0.38f * Area(RoomType.ConDining), $"{what}: seats in the dining hall ({seats} in {Area(RoomType.ConDining):F0} m2: one in 2.6 m2 at the most, with 1.2 m aisles)");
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
                foreach (string p in new[] { FurconPlace.HotelLobby, FurconPlace.Dining, FurconPlace.Ballroom, FurconPlace.LoungeHotel, FurconPlace.DealersHall, FurconPlace.Bar, FurconPlace.Conference })
                    Check(spots.Any(s => s.Place == p), $"{what}: place {p}");
                Check(Count(RoomType.Bedroom) >= 8, $"{what}: guest rooms ({Count(RoomType.Bedroom)})");
            }
        }
        else
        {
            bool big = c.Name == "hostel";
            Check(Count(RoomType.Dorm) >= 2, $"{what}: dorm rooms ({Count(RoomType.Dorm)})");
            Check(Count(RoomType.ConDining) == 1 && Count(RoomType.Conference) == 1 || !big, $"{what}: a canteen ({Area(RoomType.ConDining):F0} m2) and a conference room ({Area(RoomType.Conference):F0} m2)");
            Check(spots.Any(s => s.Place == FurconPlace.HostelCanteen) == (Count(RoomType.ConDining) > 0) && spots.Any(s => s.Place == FurconPlace.HostelConference) == (Count(RoomType.Conference) > 0), $"{what}: the canteen and the conference room are places of the hostel");
            Check(spots.All(s => s.Place != FurconPlace.Dining), $"{what}: the canteen is not the hotel's dining place");
            Check(Count(RoomType.FurLounge) >= 1 && spots.Any(s => s.Place == FurconPlace.HostelCommon), $"{what}: a common room that is a place");
            var bunkRooms = rooms.Where(x => x.Room.Type == RoomType.Dorm).Select(x => l.Furniture.Count(f => f.Floor == x.Floor && f.Type == FurnitureType.BunkBed && x.Room.Holds(f.X, f.Z))).ToList();
            Check(bunkRooms.All(b => b >= 1) || !big, $"{what}: every dorm has bunks ({string.Join(",", bunkRooms)})");
            Check(bunkRooms.Any(b => b >= 4) || !big, $"{what}: a big dorm ({bunkRooms.Max()} bunks)");
        }
        Check(ConPlaces.Fans(l).Count() >= 1, $"{what}: a standing fan in a lounge ({ConPlaces.Fans(l).Count()})");
        Check(l.Furniture.Any(f => f.Type == FurnitureType.HandDryer) || !c.Name.EndsWith("small"), $"{what}: a hand dryer");
        Check(l.Furniture.Any(f => f.Type is FurnitureType.Sofa or FurnitureType.Bench), $"{what}: somewhere to sit in a lounge");

        Fronts(what, l);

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
