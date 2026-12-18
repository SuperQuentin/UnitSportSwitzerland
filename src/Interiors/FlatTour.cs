using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// <c>godot --path . -- --flattour[,out.png] [--block "a deep block"]</c> (#557): the inside of a
/// synthetic apartment block (<see cref="FlatCheck"/>'s), planned, furnished and built by the real
/// code with no map and no server, and photographed where a visitor would look: the lobby from the
/// front door, a landing with the elevator, the cabin's panel, a flat's hall and living room, the
/// car park and the storage cellar. Without a shot path it cycles the views.
/// </summary>
public partial class FlatTour : Node3D
{
    private readonly string? _shot;
    private readonly string _block;
    private InteriorLayout _l = null!;
    private Camera3D _eye = null!;
    private readonly List<(string Name, Vector3 Eye, Vector3 At)> _views = new();
    private int _view = -1;
    private double _t;

    public FlatTour(string? shot, string? block)
    {
        _shot = shot;
        _block = block ?? "a deep block";
    }

    public static (bool Requested, string? Shot) ParseArgs() => CmdArgs.FlagWithShot("--flattour");

    public static string? BlockArg()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--block");
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public override void _Ready()
    {
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.72f, 0.78f, 0.86f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.85f, 0.85f, 0.85f),
            },
        });
        if (_block == "a garage block")
        {
            // an 80 x 18 m block whose key rolled an underground garage (#558): its ramp is the tour
            var (garageTile, roads) = FlatCheck.RampTile();
            int garage = BuildingFootprint.ComputeDoors(garageTile, roads, null).First(d => d.Link.Any).Index;
            _l = InteriorGenerator.Generate(garageTile, garage, roads, null)!;
        }
        else if (_block.StartsWith("shaped:", StringComparison.Ordinal))
        {
            // a generated shaped building (#1290): --block shaped:L, or shaped:bent:House to plan it as another kind
            var p = _block[7..].Split(':');
            var kind = p.Length > 1 ? Enum.Parse<Terrain.Format.BuildingKind>(p[1]) : (Terrain.Format.BuildingKind?)null;
            if (ShapedCheck.Pick(p[0], kind) is not var (tile, index)) { GD.PrintErr($"[flattour] no {p[0]} building near the spawn"); GetTree().Quit(1); return; }
            _l = InteriorGenerator.Generate(tile, index, null, null)!;
        }
        else if (_block.StartsWith("real:", StringComparison.Ordinal))
        {
            // a block of a real tile (#694): --block real:E_N_index --chunks <terrain_chunks>, planned with its streets as the game does
            var p = _block[5..].Split('_');
            var id = new Terrain.Format.TileId(int.Parse(p[0]), int.Parse(p[1]));
            var src = new Terrain.LocalChunkSource(CmdArgs.Value("--chunks") ?? "terrain_chunks");
            var realTile = src.LoadBuildingsAsync(id).GetAwaiter().GetResult()!;
            var realRoads = src.LoadRoadsAsync(id).GetAwaiter().GetResult();
            GarageRule.AlwaysRolls = true;
            _l = InteriorGenerator.Generate(realTile, int.Parse(p[2]), realRoads, null)!;
            GarageRule.AlwaysRolls = false;
        }
        else if (_block.StartsWith("layout:", StringComparison.Ordinal))
        {
            // a custom interior's file (#2486), planned on its real building under the custom rules: --block layout:<file> --chunks <terrain_chunks>
            string file = _block[7..];
            var h = Terrain.Format.HouseLayouts.ParseCustom(System.IO.File.ReadAllText(file), 0, file, m => GD.PrintErr("[flattour] " + m));
            if (h == null || HouseLayoutCheck.Find(h, CmdArgs.Value("--chunks") ?? "terrain_chunks") is not var (layoutTile, index, _, layoutRoads))
            { GD.PrintErr($"[flattour] {file}: not a layout, or its building is not in the tiles"); GetTree().Quit(1); return; }
            Terrain.Format.HouseLayouts.Set([]);
            Terrain.Format.HouseLayouts.SetCustom([h]);
            _l = InteriorGenerator.Generate(layoutTile, index, layoutRoads, null)!;
            if (_l?.House != HouseLayouts.PlanHash(h)) { GD.PrintErr($"[flattour] {file}: not planned from its layout (run --houselayoutcheck on it)"); GetTree().Quit(1); return; }
        }
        else
        {
            var tile = FlatCheck.Tile();
            int index = Math.Max(0, FlatCheck.IndexOf(_block));
            _l = InteriorGenerator.Generate(tile, index, null, null)!;
        }
        var material = Styles.StyleKit.Material(Styles.MaterialRole.Interior);
        AddChild(InteriorNode.Create(_l, InteriorMeshBuilder.Build(_l), material, Transform3D.Identity));
        _eye = new Camera3D { Name = "Eye", Fov = 75f, Near = 0.05f, Far = 400f };
        AddChild(_eye);
        Plan();
        GD.Print($"[flattour] {_block}: {_l.Floors.Count} floors, {_views.Count} views");
    }

    /// <summary>Where to stand and look, from the plan.</summary>
    private void Plan()
    {
        const float eyeH = 1.6f;
        int ground = _l.Below, upper = Math.Min(_l.Floors.Count - 1, _l.Below + 2);
        float hd = _l.Depth / 2;
        Vector3 At(int floor, float x, float z, float up = eyeH) => new(x, _l.FloorY(floor) + up, z);

        if (_block.StartsWith("layout:", StringComparison.Ordinal)) { LayoutViews(); return; }
        var main = _l.AllEntrances()[0];
        // the garage ramp (#558): from the doorway, from the top of the descent, half way down, from the
        // car park looking back up, and the aisle at its foot
        if (_l.Floors[Math.Max(0, ground - 1)].AllFlights().FirstOrDefault(f => f.Ramp) is { } ramp)
        {
            float cx = (ramp.X0 + ramp.X1) / 2, h = _l.StoreyHeight, len = RampProfile.Length(h);
            float dir = ramp.RunDir;
            // along the ramp's own run, whichever way it goes (square to the front wall or along the facade)
            Vector3 OnRamp(float t, float up)
            {
                var (px, pz) = ramp.Point(cx, ramp.ZTop + dir * t);
                return new(px, _l.FloorY(ground) - RampProfile.Drop(t, h) + up, pz);
            }
            Vector3 Past(float up, float across, float beyond)
            {
                var (px, pz) = ramp.Point(across, ramp.ZBottom + dir * beyond);
                return new(px, _l.FloorY(ground - 1) + up, pz);
            }
            var way = _l.AllEntrances().First(e => e.Vehicle);
            _views.Add(("ramp_door", At(ground, way.X, way.Z + 0.4f, 1.4f), OnRamp(Math.Min(9f, len - 1f), 0.2f)));
            _views.Add(("ramp_top", OnRamp(0.5f, 1.6f), OnRamp(8f, 0.2f)));
            _views.Add(("ramp_mid", OnRamp(5f, 1.5f), OnRamp(len, 0.5f)));
            _views.Add(("ramp_foot", Past(1.6f, cx, 3.5f), OnRamp(3f, 0.3f)));
            _views.Add(("ramp_aisle", Past(1.7f, ramp.X0 - 2f, 0.5f), Past(0.6f, cx + 8f, 2.5f)));
        }
        _views.Add(("lobby", At(ground, main.X + 0.3f, main.Z + 0.5f), At(ground, main.X + 1.2f, main.Z + 5f, 1.2f)));
        // rooms grown out to the building's outline (#1290): from the room's core toward the far
        // corner of what it grew, the most grown first, on the ground floor and the one above
        foreach (int fl in new[] { ground, Math.Min(_l.Floors.Count - 1, ground + 1) }.Distinct())
            foreach (var (r, k) in _l.Floors[fl].Rooms.Where(r => r.Shape != null)
                         .OrderByDescending(r => Math.Abs(r.FloorArea - r.Area)).Take(3).Select((r, k) => (r, k)))
            {
                var c = new Vector2((r.X0 + r.X1) / 2, (r.Z0 + r.Z1) / 2);
                var far = r.Corners().OrderByDescending(q => q.DistanceTo(c)).First();
                var from = c + (c - far).Normalized() * Math.Min(1.5f, Math.Min(r.Width, r.Depth) / 3);
                _views.Add(($"shaped_f{fl - ground}_{k}_{r.Type.ToString().ToLowerInvariant()}", At(fl, from.X, from.Y), At(fl, far.X, far.Y, 0.8f)));
            }
        // the stairwell (#571): up the stair from the front landing, from the half landing, and
        // down the well from the top floor
        if (_l.Floors[upper].Rooms.FirstOrDefault(r => r.Type == RoomType.Stairwell) is { } stair
            && _l.Floors[upper].Landings.FirstOrDefault() is { } half)
        {
            float laneA = stair.X0 + 0.55f, laneB = stair.X1 - 0.55f, h = _l.StoreyHeight;
            _views.Add(("stair_up", At(upper, laneB - 0.2f, stair.Z0 - 1.6f, 1.6f), At(upper, laneA, stair.Z1, 1.9f)));
            _views.Add(("stair_halflanding", At(upper, (half.X0 + half.X1) / 2, (half.Z0 + half.Z1) / 2, h / 2 + 1.6f),
                At(upper, laneA, stair.Z0, 0.2f)));
            int topFloor = _l.Floors.Count - 1;
            _views.Add(("stair_well", At(topFloor, laneA + 0.2f, stair.Z0 - 0.5f, 1.7f), At(topFloor, laneA + 0.6f, stair.Z1 - 1.5f, -2.5f * h)));
        }
        if (_l.Lifts.FirstOrDefault() is { } lift)
        {
            var (ox, oz) = lift.Outward;
            float cx = (lift.X0 + lift.X1) / 2, cz = (lift.Z0 + lift.Z1) / 2;
            var door = lift.WallPoint(0, 0, 0);
            _views.Add(("landing", At(upper, door.X + ox * 2.4f - 0.6f, door.Z + oz * 2.4f), At(upper, door.X, door.Z, 1.3f)));
            var panel = lift.PanelPoint(_l.FloorY(upper) + LiftPlan.ButtonHeight);
            _views.Add(("cabin", At(upper, cx - 0.2f, cz + 0.3f), panel));
        }
        var flat = _l.InnerDoors.FirstOrDefault(d => d.Floor == upper);
        if (flat != null)
        {
            var hall = _l.Floors[upper].Rooms[flat.Room];
            var (fx, fz) = flat.Side switch { Side.Front => (0f, 1f), Side.Back => (0f, -1f), Side.Left => (1f, 0f), _ => (-1f, 0f) };
            float dx = flat.Side is Side.Front or Side.Back ? flat.Center : flat.Side == Side.Left ? hall.X0 : hall.X1;
            float dz = flat.Side is Side.Front or Side.Back ? (flat.Side == Side.Front ? hall.Z0 : hall.Z1) : flat.Center;
            _views.Add(("hall", At(upper, dx + fx * 0.4f, dz + fz * 0.4f), At(upper, dx + fx * 5f, dz + fz * 5f, 1.3f)));
            var living = _l.Floors[upper].Rooms.FirstOrDefault(r => r.Unit == flat.Unit && r.Type == RoomType.Living);
            if (living != null) _views.Add(FromDoor("living", upper, living));
            // from the sofa, to its TV (#680)
            if (living != null
                && _l.Furniture.FirstOrDefault(p => p.Floor == upper && p.Type == FurnitureType.Sofa && p.X > living.X0 && p.X < living.X1 && p.Z > living.Z0 && p.Z < living.Z1) is { } sofa
                && _l.Furniture.FirstOrDefault(p => p.Floor == upper && p.Type == FurnitureType.Tv && p.X > living.X0 && p.X < living.X1 && p.Z > living.Z0 && p.Z < living.Z1) is { } tv)
                _views.Add(("sofa_tv", At(upper, sofa.X, sofa.Z, 1.1f), At(upper, tv.X, tv.Z, 0.9f)));
            var bed = _l.Floors[upper].Rooms.FirstOrDefault(r => r.Unit == flat.Unit && r.Type == RoomType.Bedroom);
            if (bed != null) _views.Add(FromDoor("bedroom", upper, bed));
            var bath = _l.Floors[upper].Rooms.FirstOrDefault(r => r.Unit == flat.Unit && r.Type == RoomType.Bathroom);
            if (bath != null) _views.Add(FromDoor("bathroom", upper, bath));
            var kitchen = _l.Floors[upper].Rooms.FirstOrDefault(r => r.Unit == flat.Unit && r.Type == RoomType.Kitchen);
            if (kitchen != null) _views.Add(FromDoor("kitchen", upper, kitchen));
        }
        if (_l.Below > 0)
        {
            var park = _l.Floors[0].Rooms.FirstOrDefault(r => r.Type == RoomType.CarPark);
            if (park != null) _views.Add(FromDoor("carpark", 0, park, 2.0f));
            foreach (var t in new[] { RoomType.Cellar, RoomType.Laundry, RoomType.Shelter, RoomType.TechRoom })
                if (_l.Floors[0].Rooms.FirstOrDefault(r => r.Type == t) is { } room)
                    _views.Add(FromDoor(t.ToString().ToLowerInvariant(), 0, room));
        }
        if (_l.GroundFloor.Rooms.FirstOrDefault(r => r.Type == RoomType.Shop) is { } shop)
            _views.Add(FromDoor("shop", ground, shop));
        _ = hd;
    }

    /// <summary>A custom layout (#2486): one view of each room of each floor, named by floor and type, from a step inside its first doorway to its middle.</summary>
    private void LayoutViews()
    {
        for (int f = 0; f < _l.Floors.Count; f++)
        {
            var seen = new Dictionary<RoomType, int>();
            foreach (var r in _l.Floors[f].Rooms)
            {
                // a room cut into pieces is one view, from its biggest piece
                if (r.Piece && _l.Floors[f].Rooms.Any(q => q.Piece && q.Type == r.Type && q.Area > r.Area)) continue;
                int k = seen[r.Type] = seen.GetValueOrDefault(r.Type) + 1;
                var (name, eye, at) = FromDoor($"floor{f - _l.Below}_{r.Type.ToString().ToLowerInvariant()}{(k > 1 ? k : "")}", f, r, toMiddle: true);
                var from = ClearEye(f, r, eye, at);
                _views.Add((name, from, new Vector3(at.X, from.Y - 0.5f, at.Z)));
            }
        }
    }

    /// <summary>
    /// Where the eye stands for a room's picture: the doorway's spot when nothing is near it, else the point of the room that is far
    /// from what it looks at and from every piece of furniture and wall (never against furniture, with the room in view).
    /// </summary>
    private Vector3 ClearEye(int f, RoomPlan r, Vector3 eye, Vector3 at)
    {
        var pieces = _l.Furniture.Where(p => p.Floor == f && p.Lift < 1.5f && p.H > 0.3f && p.Type is not (FurnitureType.Rug or FurnitureType.RoundRug or FurnitureType.RunnerRug)).ToList();
        float Clearance(float x, float z)
        {
            float best = 9f;
            foreach (var p in pieces)
            {
                bool odd = p.Turns % 2 == 1;
                float hx = (odd ? p.D : p.W) / 2, hz = (odd ? p.W : p.D) / 2;
                float dx = MathF.Max(MathF.Abs(x - p.X) - hx, 0), dz = MathF.Max(MathF.Abs(z - p.Z) - hz, 0);
                best = MathF.Min(best, MathF.Sqrt(dx * dx + dz * dz));
            }
            return best;
        }
        // the clear spot far from what it looks at; in a small room the clearance shrinks until there is one
        Vector3? best = null;
        foreach (float need in new[] { 1.0f, 0.8f, 0.6f, 0.45f })
        {
            bool Ok(float x, float z) => r.Holds(x, z) && Clearance(x, z) > need && MathF.Min(MathF.Min(x - r.X0, r.X1 - x), MathF.Min(z - r.Z0, r.Z1 - z)) > 0.4f;
            if (Ok(eye.X, eye.Z)) return eye;
            float bestScore = float.MinValue;
            for (float x = r.X0 + 0.4f; x <= r.X1 - 0.4f; x += 0.25f)
                for (float z = r.Z0 + 0.4f; z <= r.Z1 - 0.4f; z += 0.25f)
                {
                    if (!Ok(x, z)) continue;
                    float score = MathF.Min(new Vector2(x - at.X, z - at.Z).Length(), 4f) - 0.2f * new Vector2(x - eye.X, z - eye.Z).Length();
                    if (score > bestScore) { bestScore = score; best = new Vector3(x, eye.Y, z); }
                }
            if (best != null) break;
        }
        return best ?? eye;
    }

    /// <summary>Standing in a room's first doorway, looking at its far corner.</summary>
    private (string, Vector3, Vector3) FromDoor(string name, int floor, RoomPlan r, float up = 1.65f, bool toMiddle = false)
    {
        float y = _l.FloorY(floor);
        var o = r.Openings.FirstOrDefault(o => o.Kind is OpeningKind.Door or OpeningKind.Entry) ?? r.Openings.FirstOrDefault();
        if (o == null)
            return (name, new Vector3(r.X0 + 0.5f, y + up, r.Z0 + 0.5f), toMiddle ? new Vector3((r.X0 + r.X1) / 2, y + 0.8f, (r.Z0 + r.Z1) / 2) : new Vector3(r.X1, y + 0.6f, r.Z1));
        var (x, z, ix, iz) = o.Side switch
        {
            Side.Front => (o.Center, r.Z0, 0f, 1f),
            Side.Back => (o.Center, r.Z1, 0f, -1f),
            Side.Left => (r.X0, o.Center, 1f, 0f),
            _ => (r.X1, o.Center, -1f, 0f),
        };
        // a custom layout's rooms (#2486): a step inside, looking at the middle, so the door frame never fills the view
        if (toMiddle) return (name, new Vector3(x + ix * 0.6f, y + up, z + iz * 0.6f), new Vector3((r.X0 + r.X1) / 2, y + 0.8f, (r.Z0 + r.Z1) / 2));
        // the far corner from the doorway, across the room
        float fx = ix != 0 ? (ix > 0 ? r.X1 : r.X0) : (x - r.X0 > r.X1 - x ? r.X0 : r.X1);
        float fz = iz != 0 ? (iz > 0 ? r.Z1 : r.Z0) : (z - r.Z0 > r.Z1 - z ? r.Z0 : r.Z1);
        return (name, new Vector3(x + ix * 0.25f, y + up, z + iz * 0.25f), new Vector3(fx, y + 0.5f, fz));
    }

    public override void _Process(double delta)
    {
        _t += delta;
        int view = (int)(_t / 1.5);
        if (view >= _views.Count)
        {
            if (_shot != null) { GD.Print("[flattour] RESULT: ok"); GetTree().Quit(0); return; }
            _t = 0;
            view = 0;
        }
        if (view != _view)
        {
            _view = view;
            var (_, eye, at) = _views[view];
            _eye.GlobalTransform = Transform3D.Identity.Translated(eye).LookingAt(at, Vector3.Up);
        }
        // a second to settle, then the picture
        if (_shot != null && _t - view * 1.5 > 1.0 && !_saved.Contains(view))
        {
            _saved.Add(view);
            var path = _shot.Replace(".png", $"_{_views[view].Name}.png");
            if (GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok) GD.Print($"[flattour] wrote {path}");
        }
    }

    private readonly HashSet<int> _saved = new();
}
