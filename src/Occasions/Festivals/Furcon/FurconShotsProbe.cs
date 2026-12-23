using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Interiors;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconshots &lt;dir&gt;</c> (windowed, through <c>tools/probe.sh</c>, which never takes focus or the pointer): the convention's rooms as the player sees them, one PNG a view, from a
/// synthetic hotel (a box of 50 x 32 m on its landmark) and hostel (#2342, step 4): the dining hall with a figure seated at a table and the counter at its hatch, the conference room,
/// a dorm, a bedroom, a lounge, the lobby, the ballroom's lamps and rig, and a dealer's stall seen from the seller's side. In the style the run was given (<c>--style cartoon</c>).
/// <c>--real --chunks X:/...</c>: the same eyes in the plans of the real hotel and hostel, every public room, named <c>real_*</c>.
/// </summary>
public partial class FurconShotsProbe : Node3D
{
    public static bool ParseArgs() => CmdArgs.All.Contains("--furconshots");

    private Camera3D _camera = null!;
    private string _dir = "test_output/furcon/interiors";

    public override async void _Ready()
    {
        _dir = CmdArgs.Value("--furconshots") is { Length: > 0 } d && !d.StartsWith("--") ? d : _dir;
        DirAccess.MakeDirRecursiveAbsolute(_dir);
        FurconBots.Cap = 0;
        AddChild(new DirectionalLight3D { Rotation = new Vector3(Mathf.DegToRad(-50), Mathf.DegToRad(-30), 0), LightEnergy = 0.5f });
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.3f, 0.34f, 0.4f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.6f, 0.6f, 0.62f), AmbientLightEnergy = 0.7f,
            },
        });
        _camera = new Camera3D { Fov = 78, Near = 0.05f, Far = 200, Current = true };
        AddChild(_camera);
        try
        {
            if (CmdArgs.Has("--real")) foreach (var row in Interiors.Landmarks.Con) await Tour(row);
            else
            {
                await Hotel();
                await Hostel();
            }
            GD.Print("[furconshots] RESULT: ok");
        }
        catch (Exception e)
        {
            GD.Print("[furconshots] FAIL " + e);
            GD.Print("[furconshots] RESULT: FAILED");
        }
        GetTree().Quit();
    }

    private Node3D Show(InteriorLayout l)
    {
        var data = InteriorMeshBuilder.Build(l);
        var node = InteriorNode.Create(l, data, Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
        foreach (var leaf in node.GetChildren().OfType<DoorLeaf>()) leaf.Visible = false;
        AddChild(node);
        return node;
    }

    private async Task Shot(string name, Vector3 eye, Vector3 target)
    {
        _camera.Position = eye;
        _camera.LookAt(target, Vector3.Up);
        for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GetViewport().GetTexture().GetImage().SavePng($"{_dir}/{name}.png");
        GD.Print($"[furconshots] {name}");
    }

    /// <summary>The eye in a room's corner (inset 0.6 m) at <paramref name="eyeY"/> over its floor, looking at its middle at <paramref name="lookY"/>.</summary>
    private Task Corner(string name, InteriorLayout l, int f, RoomPlan r, int corner, float eyeY = 1.6f, float lookY = 0.9f)
    {
        // the free floor (nothing taller than a knee within 0.7 m of the eye, so never in a wardrobe or a counter) nearest the asked corner; the room's middle when there is none
        float fy = l.FloorY(f);
        float x = (r.X0 + r.X1) / 2, z = (r.Z0 + r.Z1) / 2;
        float wantX = corner % 2 == 0 ? r.X0 + 0.6f : r.X1 - 0.6f, wantZ = corner < 2 ? r.Z0 + 0.6f : r.Z1 - 0.6f;
        float best = float.MaxValue;
        var solids = l.Furniture.Where(p => p.Floor == f && p.H > 0.3f && r.Holds(p.X, p.Z)).ToList();
        for (float cx = r.X0 + 0.6f; cx <= r.X1 - 0.6f; cx += 0.2f)
            for (float cz = r.Z0 + 0.6f; cz <= r.Z1 - 0.6f; cz += 0.2f)
            {
                float score = (cx - wantX) * (cx - wantX) + (cz - wantZ) * (cz - wantZ);
                if (score >= best || !r.Holds(cx, cz)) continue;
                if (solids.Any(p => { float hx = (p.Turns % 2 == 0 ? p.W : p.D) / 2 + 0.7f, hz = (p.Turns % 2 == 0 ? p.D : p.W) / 2 + 0.7f; return Math.Abs(p.X - cx) < hx && Math.Abs(p.Z - cz) < hz; })) continue;
                best = score; x = cx; z = cz;
            }
        return Shot(name, new Vector3(x, fy + eyeY, z), new Vector3((r.X0 + r.X1) / 2, fy + lookY, (r.Z0 + r.Z1) / 2));
    }

    /// <summary>The real building of a row as someone going round it sees it: in at the main door, the corridor, the stairs, and every public room from two corners.</summary>
    private async Task Tour(Landmark row)
    {
        var l = FurconInsideProbe.RealPlan(row) ?? throw new Exception($"{row.Name}: no plan under --chunks");
        string n = row.Type == BuildingType.ConHotel ? "real_hotel_" : "real_hostel_";
        var node = Show(l);
        Vector3 At(float x, float y, float z, int f = 0) => new(x, l.FloorY(f) + y, z);
        var e = l.AllEntrances()[0];
        await Shot(n + "lobby_from_door", At(e.X + e.InX * 0.5f, 1.6f, e.Z + e.InZ * 0.5f), At(e.X + e.InX * 6, 1.25f, e.Z + e.InZ * 6));
        foreach (int f in new[] { 0, 1 })
        {
            var c = l.Floors[f].Rooms.Where(r => r.Type == RoomType.Corridor).OrderByDescending(r => Math.Max(r.Width, r.Depth)).First();
            bool alongX = c.Width > c.Depth;
            float mx = (c.X0 + c.X1) / 2, mz = (c.Z0 + c.Z1) / 2;
            await Shot(n + "corridor_" + f, alongX ? At(c.X0 + 0.8f, 1.6f, mz, f) : At(mx, 1.6f, c.Z0 + 0.8f, f), alongX ? At(c.X0 + 8, 1.3f, mz, f) : At(mx, 1.3f, c.Z0 + 8, f));
            // the stair from its doorway, on the ground floor and the next
            var s = l.Floors[f].Rooms.First(r => r.Type == RoomType.Stairwell);
            var way = s.Openings.First(o => o.Kind is OpeningKind.Door or OpeningKind.Arch);
            var (wx, wz) = InteriorGenerator.WallPoint(s, way.Side, way.Center);
            var to = new Vector3((s.X0 + s.X1) / 2 - wx, 0, (s.Z0 + s.Z1) / 2 - wz);
            var off = way.Side is Interiors.Side.Front or Interiors.Side.Back ? new Vector3(0, 0, Math.Sign(to.Z)) : new Vector3(Math.Sign(to.X), 0, 0);
            await Shot(n + "stairs_" + f, At(wx - off.X * 0.8f, 1.6f, wz - off.Z * 0.8f, f), At(wx + to.X, 1.5f, wz + to.Z, f));
        }
        foreach (var t in new[] { RoomType.Lobby, RoomType.DealersHall, RoomType.Ballroom, RoomType.ConDining, RoomType.GastroKitchen, RoomType.Conference, RoomType.ConBar, RoomType.FurLounge, RoomType.Dorm, RoomType.Bedroom, RoomType.WomensToilet })
        {
            if (!l.Floors.Any(x => x.Rooms.Any(r => r.Type == t))) continue;
            var (f, r) = Biggest(l, t);
            foreach (int corner in new[] { 0, 3 }) await Corner($"{n}{t.ToString().ToLowerInvariant()}_{(corner == 0 ? 'a' : 'b')}", l, f, r, corner, 1.6f, t == RoomType.Ballroom ? 1.6f : 1.0f);
        }
        if (l.Furniture.FirstOrDefault(p => p.Type == FurnitureType.ServingCounter && l.Floors[p.Floor].Rooms.Any(r => r.Type == RoomType.ConDining && r.Holds(p.X, p.Z))) is { } hatch)
        {
            var d = new Vector3(MathF.Sin(hatch.Turns * Mathf.Pi / 2), 0, MathF.Cos(hatch.Turns * Mathf.Pi / 2));
            await Shot(n + "hatch", At(hatch.X, 1.6f, hatch.Z, hatch.Floor) + d * 3f, At(hatch.X, 1.2f, hatch.Z, hatch.Floor));
        }
        // the exit signs (playtest of 18 Dec 2026, note 7): the ballroom's way out and the street door, from 4 m before each
        foreach (var t in new[] { RoomType.Ballroom, RoomType.Lobby })
            if (l.Furniture.FirstOrDefault(p => p.Type == FurnitureType.ExitSign && l.Floors[p.Floor].Rooms.Any(r => r.Type == t && r.Holds(p.X, p.Z))) is { } sign)
            {
                var d = new Vector3(MathF.Sin(sign.Turns * Mathf.Pi / 2), 0, MathF.Cos(sign.Turns * Mathf.Pi / 2));
                await Shot($"{n}exit_{t.ToString().ToLowerInvariant()}", At(sign.X, 1.6f, sign.Z, sign.Floor) + d * 4f, At(sign.X, 1.6f, sign.Z, sign.Floor));
            }
        if (ConPlaces.Of(l).Cast<ConSpot?>().FirstOrDefault(s => s!.Value.Place == FurconPlace.Stall(0)) is { } stall)
        {
            var front = ConPlaces.FrontOf(l, stall);
            var d = new Vector3(front.X - stall.X, 0, front.Z - stall.Z).Normalized();
            await Shot(n + "den_customer", At(front.X, 1.6f, front.Z, stall.Floor) + d * 0.9f, At(stall.X, 1.25f, stall.Z, stall.Floor));
            await Shot(n + "den_seller", At(stall.X, 1.65f, stall.Z, stall.Floor) - d * 1.0f + new Vector3(d.Z, 0, -d.X) * 0.8f, At(stall.X, 1.1f, stall.Z, stall.Floor) + d * 2f);
        }
        node.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static (int F, RoomPlan R) Biggest(InteriorLayout l, RoomType t) =>
        l.Floors.SelectMany((fl, f) => fl.Rooms.Where(r => r.Type == t).Select(r => (f, r))).OrderByDescending(x => x.r.Area).First();

    private async Task Hotel()
    {
        var l = FurconInsideProbe.Synthetic(Interiors.Landmarks.Con[0], 61.4f, 57.2f, 20.8f) ?? throw new Exception("no hotel");
        var node = Show(l);

        // the dining hall: a figure on the chair nearest the middle, the hall from two corners, the hatch counter from before it
        var (df, dining) = Biggest(l, RoomType.ConDining);
        float fy = l.FloorY(df);
        var chairs = l.Furniture.Where(p => p.Floor == df && p.Type == FurnitureType.ConChair && dining.Holds(p.X, p.Z)).ToList();
        float mx = (dining.X0 + dining.X1) / 2, mz = (dining.Z0 + dining.Z1) / 2;
        var chair = chairs.OrderBy(p => (p.X - mx) * (p.X - mx) + (p.Z - mz) * (p.Z - mz)).First();
        var seat = new SeatAnchor(0, new Vector3(0, 0.46f, 0), 0.12f, 0f);
        node.AddChild(new MeshInstance3D
        {
            Name = "SeatedGuest", Mesh = SeatedFigure.Build(HumanPalette.ForRider(3), seat), MaterialOverride = HumanMeshBuilder.FigureMaterial(),
            // the figure is built round its hip facing -Z: its node goes at the hip, on the seat, turned the chair's way round
            Transform = new Transform3D(new Basis(Vector3.Up, chair.Turns * Mathf.Pi / 2 + Mathf.Pi), new Vector3(chair.X, fy + 0.46f, chair.Z)),
        });
        var fwd = new Vector3(MathF.Sin(chair.Turns * Mathf.Pi / 2), 0, MathF.Cos(chair.Turns * Mathf.Pi / 2));
        // from behind and beside the guest, close: the hands on the lap, the knees under the table, the chairs round it
        var side = new Vector3(fwd.Z, 0, -fwd.X);
        await Shot("step4_dining_seated", new Vector3(chair.X, fy, chair.Z) - fwd * 1.3f + side * 1.1f + Vector3.Up * 1.45f, new Vector3(chair.X, fy + 0.75f, chair.Z) + fwd * 0.45f);
        await Shot("step4_dining_seated_side", new Vector3(chair.X, fy, chair.Z) + side * 2.0f + fwd * 0.3f + Vector3.Up * 1.1f, new Vector3(chair.X, fy + 0.7f, chair.Z) + fwd * 0.3f);
        await Corner("step4_dining_a", l, df, dining, 0);
        await Corner("step4_dining_b", l, df, dining, 3);
        var counter = l.Furniture.FirstOrDefault(p => p.Floor == df && p.Type == FurnitureType.ServingCounter && dining.Holds(p.X, p.Z));
        if (counter != null)
        {
            var cf = new Vector3(MathF.Sin(counter.Turns * Mathf.Pi / 2), 0, MathF.Cos(counter.Turns * Mathf.Pi / 2));
            await Shot("step4_dining_hatch", new Vector3(counter.X, fy + 1.6f, counter.Z) + cf * 3.5f, new Vector3(counter.X, fy + 1.1f, counter.Z));
        }

        var (kf, kitchen) = Biggest(l, RoomType.GastroKitchen);
        await Corner("step4_hotel_kitchen_a", l, kf, kitchen, 0, 1.7f, 0.9f);
        await Corner("step4_hotel_kitchen_b", l, kf, kitchen, 3, 1.7f, 0.9f);
        var (cf2, conf) = Biggest(l, RoomType.Conference);
        await Corner("step4_conference_a", l, cf2, conf, 0);
        await Corner("step4_conference_b", l, cf2, conf, 3);
        var (bf, bed) = Biggest(l, RoomType.Bedroom);
        await Corner("step4_bedroom_a", l, bf, bed, 0);
        await Corner("step4_bedroom_b", l, bf, bed, 3);
        var (lf, lounge) = Biggest(l, RoomType.FurLounge);
        await Corner("step4_lounge_a", l, lf, lounge, 0);
        await Corner("step4_lounge_b", l, lf, lounge, 3);
        var (of, lobby) = Biggest(l, RoomType.Lobby);
        await Corner("step4_lobby_a", l, of, lobby, 0);
        await Corner("step4_lobby_b", l, of, lobby, 3);
        // the till from 2.5 m, across its top (a dark slab at the counter's height: it is what shows black from a corner)
        var till = l.Furniture.FirstOrDefault(p => p.Floor == of && p.Type == FurnitureType.ShopCounter);
        if (till != null)
        {
            var tf = new Vector3(MathF.Sin(till.Turns * Mathf.Pi / 2), 0, MathF.Cos(till.Turns * Mathf.Pi / 2));
            await Shot("step4_shop_close", new Vector3(till.X, l.FloorY(of) + 1.6f, till.Z) + tf * 2.5f, new Vector3(till.X, l.FloorY(of) + 0.9f, till.Z));
        }

        // the ballroom: its lamps, and the stage's rig under the high ceiling
        var (gf, ball) = Biggest(l, RoomType.Ballroom);
        FurconInteriors.Planned(l);
        FurconStage.AddTo(node, l);
        await Corner("step4_ballroom_a", l, gf, ball, 0, 1.6f, 4.5f);
        await Corner("step4_ballroom_b", l, gf, ball, 3, 1.6f, 4.5f);
        float gy = l.FloorY(gf);
        if (ConPlaces.StageOf(l) is { } st)
        {
            var geo = st.Geo;
            var (sx, sz) = geo.ToPlan(0, geo.Depth / 2 + 5f);
            var (tx, tz) = geo.ToPlan(0, 0);
            await Shot("step4_ballroom_rig", new Vector3(sx, gy + 1.7f, sz), new Vector3(tx, gy + 4.8f, tz));
        }
        foreach (var lamp in RoomLights.LampsOf(l, gf, ball, out _, out _).Take(1))
            await Shot("step4_ballroom_lamp", new Vector3(lamp.X + 3.5f, gy + 1.7f, lamp.Z), lamp);

        // a dealer's stall from the seller's side
        FurconDenDress.AddTo(node, l);
        var (hf, hall) = Biggest(l, RoomType.DealersHall);
        float hy = l.FloorY(hf);
        // a stall with floor on its seller's side (the strip behind the desk, away from the customers): the side the guests come from is the one a hall's door is on
        var desks = l.Furniture.Where(p => p.Floor == hf && p.Type == FurnitureType.ConDesk && hall.Holds(p.X, p.Z)).ToList();
        GD.Print($"[furconshots] {desks.Count} stalls in the dealers' hall {hall.X0:F1},{hall.Z0:F1}..{hall.X1:F1},{hall.Z1:F1}");
        foreach (var d in desks) GD.Print($"[furconshots]   desk at {d.X:F1},{d.Z:F1} turns {d.Turns}");
        var desk = desks[0];
        var df2 = new Vector3(MathF.Sin(desk.Turns * Mathf.Pi / 2), 0, MathF.Cos(desk.Turns * Mathf.Pi / 2));
        var back = hall.Holds(desk.X - df2.X * 1.6f, desk.Z - df2.Z * 1.6f) ? -1f : 1f;
        await Shot("step4_stall_behind", new Vector3(desk.X, hy + 1.6f, desk.Z) + df2 * 1.6f * back + new Vector3(df2.Z, 0, -df2.X) * 0.3f, new Vector3(desk.X, hy + 1.3f, desk.Z));
        await Shot("step4_stall_front", new Vector3(desk.X, hy + 1.6f, desk.Z) - df2 * 1.6f * back, new Vector3(desk.X, hy + 1.2f, desk.Z));
        node.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Hostel()
    {
        var l = FurconInsideProbe.Synthetic(Interiors.Landmarks.Con[1], 33.5f, 42.8f, 12.5f) ?? throw new Exception("no hostel");
        Show(l);
        var (f, dorm) = Biggest(l, RoomType.Dorm);
        await Corner("step4_dorm_a", l, f, dorm, 0, 1.7f, 0.8f);
        await Corner("step4_dorm_b", l, f, dorm, 3, 1.7f, 0.8f);
        var (kf, kitchen) = Biggest(l, RoomType.GastroKitchen);
        await Corner("step4_hostel_kitchen_a", l, kf, kitchen, 0, 1.7f, 0.9f);
        await Corner("step4_hostel_kitchen_b", l, kf, kitchen, 3, 1.7f, 0.9f);
        var (df, dining) = Biggest(l, RoomType.ConDining);
        await Corner("step4_canteen_a", l, df, dining, 0);
        var (cf, conf) = Biggest(l, RoomType.Conference);
        await Corner("step4_hostel_conference", l, cf, conf, 3);
    }
}
