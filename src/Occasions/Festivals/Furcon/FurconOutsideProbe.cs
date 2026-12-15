using System.Globalization;
using System.Text;
using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconoutside</c> (#2342, phase 3): the outdoors of the convention. <c>--furconsurvey</c> prints the ground and the solids round the
/// hostel on the real tiles (how the terrace's place was chosen); the check itself is added below it.
/// </summary>
public partial class FurconOutsideProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furconoutside") || CmdArgs.Has("--furconsurvey");

    private readonly Func<FootPlayer?> _me;

    public FurconOutsideProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furconoutside", "", "furconoutside_") => _me = me;
    public FurconOutsideProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        await Until(() => Me is { } me && me.IsOnFloor(), 120);
        if (CmdArgs.Has("--furconsurvey"))
        {
            if (CmdArgs.Has("--sdump")) await Dump();
            else await Survey();
            await Finish(0);
            return;
        }
        if (CmdArgs.Has("--furconphoto")) await Photo();
        else await Check();
        await Finish(0);
    }

    // ---- the check ---------------------------------------------------------------------------------

    private void Teleport(Vector3 world)
    {
        Me!.GlobalPosition = world;
        Me.Velocity = Vector3.Zero;
    }

    private int Count(Items.ItemId id)
    {
        int n = 0;
        for (int i = 0; i < Inventory.Size; i++) if (_items.Inventory[i].Id == id) n += _items.Inventory[i].Count;
        return n;
    }

    private int Hold(Items.ItemId id)
    {
        var inv = _items.Inventory;
        int slot = Inventory.HotbarSize - 1;
        for (int i = 0; i < Inventory.Size; i++)
        {
            if (inv[i].IsEmpty || inv[i].Id != id || i == slot) continue;
            var other = inv[slot];
            inv.Put(slot, inv[i]);
            inv.Put(i, other);
            break;
        }
        inv.Select(slot);
        return slot;
    }

    /// <summary>--furconphoto: stands on the terrace by the pool (a picture on the real tiles), the fire lit; windowed.</summary>
    private async Task Photo()
    {
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && FurconSite.Instance is { Built: true }, 120)) { Fail("no convention"); return; }
        FurconService.Instance!.Hour = () => 21.5;
        FurconTerrace.LitOverride = true;
        FurconTerrace? t = null;
        if (!await Until(() => (t = FurconSite.Instance!.GetNodeOrNull<FurconTerrace>(FurconTerrace.NodeName)) is { Settled: true }, 60)) { Fail("no terrace"); return; }
        await Seconds(3);
        var me = Me!;
        var gr = GetParent<ClientWorld>().GroundForChecks!;
        foreach (var (qx, qy) in new[] { (0.0, 0.0), (-8.0, -3.0), (8.0, 4.0), (4.0, 0.0), (2.0, -11.5) })
        {
            var w = t!.ToGlobal(FurconTerrace.P(qx, qy, 0));
            GD.Print($"{Log} ground at local ({qx},{qy}): {(gr.TryGetHeight(w, out float gh) ? gh.ToString("F2") : "none")}, terrace y {t.GlobalPosition.Y:F2}, top {t.Top:F2}");
        }
        double lx = CmdDouble("--px", -3), ly = CmdDouble("--py", -5);
        me.GlobalPosition = t!.ToGlobal(FurconTerrace.P(lx, ly, t.Top + 0.5));
        me.Velocity = Vector3.Zero;
        me.LookYaw = (float)CmdDouble("--pyaw", 0);
        me.LookPitch = (float)CmdDouble("--ppitch", -0.15);
        await Seconds(4);
        GD.Print($"{Log} shot {Shot(CmdArgs.Value("--pname") ?? "terrace")}");
    }

    private async Task Check()
    {
        const long Peer = Adventure.AdventureService.LocalPeer;
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && FurconSite.Instance is { Built: true }, 60))
        {
            Fail($"the convention is not running (service {FurconService.Instance != null}, site {FurconSite.Instance?.Built})");
            return;
        }
        var svc = FurconService.Instance!;
        var site = svc.Site!;
        var me = Me!;
        var origin = me.Origin!;
        string suitBefore = GameSettings.Current.FursuitCode ?? "";
        GameSettings.Current.FursuitCode = Avatar.Fursuits.Presets[0].Suit.Encode();
        me.FursuitCode = GameSettings.Current.FursuitCode;
        double hour = 15.5;
        svc.Hour = () => hour;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.Pool), "15:30 on day 2: the pool is open");

        // ---- the terrace stands -----------------------------------------------------------------------------
        FurconTerrace? terrace = null;
        Expect(await Until(() => (terrace = FurconSite.Instance!.GetNodeOrNull<FurconTerrace>(FurconTerrace.NodeName)) is { Settled: true }, 15), "the terrace stands and has read its ground");
        terrace = FurconSite.Instance!.GetNode<FurconTerrace>(FurconTerrace.NodeName);
        Expect(terrace.Top > 0.1f, $"its deck is lifted over the ground ({terrace.Top:F2} m)");
        Expect(svc.PlaceOf(FurconPlace.Pool) is { } pp && pp.At.HorizontalDistanceTo(site.Pos.Moved(TerraceLayout.ToOffset(TerraceLayout.PoolX, 0).East, TerraceLayout.ToOffset(TerraceLayout.PoolX, 0).North)) < 3, $"the pool place is the tub's ({svc.PlaceOf(FurconPlace.Pool)?.At.HorizontalDistanceTo(site.Pos):F1} m from the site)");

        // ---- the pool's water is water --------------------------------------------------------------------------
        var floor = terrace.Basin.GlobalPosition;
        var mid = floor + Vector3.Up * 0.8f;
        Expect(World.WaterField.TryLevelAt(mid, out float level) && Math.Abs(level - (floor.Y + (float)TerraceLayout.WaterDepth)) < 0.05f, $"the water has a level over the tub's floor ({level - floor.Y:F2} m)");
        Expect(World.WaterField.IsWarm(mid), "and it is warm");
        Expect(!World.WaterField.TryLevelAt(floor + new Vector3(8, 0.8f, 0), out _), "no water beside the tub");
        Expect(!World.WaterField.TryLevelAt(floor + Vector3.Up * 6f, out _), "or high over it");

        // ---- a swimmer, soaked -----------------------------------------------------------------------------------
        Teleport(floor + Vector3.Up * 1.0f);
        Expect(await Until(() => me.PoseKind == FootPlayer.PoseSwim, 8), $"a body in the tub swims ({me.PoseKind})");
        Expect(!svc.SoakedOf(Peer) && !me.Soaked, "dry before the swim");
        svc.InsideStep(1);
        svc.InsideStep(1);
        svc.InsideStep(1);
        Expect(svc.SoakedOf(Peer) && me.Soaked, $"three seconds in the pool: soaked ({svc.WetOf(Peer):F2})");
        await Seconds(0.3);
        Expect(me.SoakDrawn, "and the fur is drawn wet");
        int changes = svc.SoakChanges;
        svc.InsideStep(1);
        Expect(svc.SoakChanges == changes, "staying in changes nothing more");

        // out on the deck, away from the lamp: it dries slowly
        var far = terrace.ToGlobal(FurconTerrace.P(-8, -3, terrace.Top + 0.2));
        Teleport(far);
        await Until(() => me.IsOnFloor() && me.PoseKind != FootPlayer.PoseSwim, 5);
        svc.InsideStep(1);
        for (int i = 0; i < 6; i++) svc.InsideStep(5);
        Expect(svc.SoakedOf(Peer) && me.Soaked, $"half a minute out in the air: still soaked ({svc.WetOf(Peer):F2})");
        // by the heat lamp it dries fast
        var lamp = terrace.ToGlobal(FurconTerrace.P(TerraceLayout.LampX + 1.5, TerraceLayout.LampY, terrace.Top + 0.2));
        Teleport(lamp);
        await Until(() => me.IsOnFloor(), 5);
        for (int i = 0; i < 3; i++) svc.InsideStep(5);
        Expect(!svc.SoakedOf(Peer) && !me.Soaked, $"fifteen seconds by the lamp: dry ({svc.WetOf(Peer):F2})");
        await Seconds(0.3);
        Expect(!me.SoakDrawn, "and the fur is drawn dry again");

        // ---- the campfire ------------------------------------------------------------------------------------------
        hour = 21.5;
        om_Date(new DateOnly(2027, 10, 27));   // day 1: the campfire's evening
        Expect(await Until(() => svc.Running?.Day == 1, 15), "day 1");
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.Campfire), "21:30: the campfire is on");
        Expect(await Until(() => terrace!.FireLit, 5), "the ring's fire burns");
        Expect(Interiors.ChairSeats.TerraceSeats().Count() >= 4, $"the logs are seats ({Interiors.ChairSeats.TerraceSeats().Count()})");
        hour = 12;
        svc.Tick();
        Expect(await Until(() => !terrace!.FireLit, 5), "at noon it is ashes");

        // ---- the walk -------------------------------------------------------------------------------------------------
        om_Date(new DateOnly(2027, 10, 28));
        Expect(await Until(() => svc.Running?.Day == 2, 15), "day 2");
        hour = 10.75;
        svc.Tick();
        svc.InsideStep(1);
        Expect(svc.Walk is { Open: true, Night: false, Members: 0 }, $"10:45: the walk is open and waits ({svc.Walk})");
        Expect(await Until(() => FurconWalkLead.Instance is { Standing: true }, 5), "its lead's flag stands");
        var start = WalkRoute.Start;
        double hoverAbove = 0.3;
        Vector3 At((double East, double North) p) => origin.ToWorld(site.Pos.Moved(p.East, p.North)) + Vector3.Up * 1.0f;
        Teleport(At((start.East + 60, start.North)));
        string? far2 = svc.ServeJoinWalk(Peer);
        Expect(far2 != null && svc.Walkers == 0, $"60 m from the lead: refused ({far2})");
        Teleport(At((start.East + 4, start.North)));
        await Until(() => me.IsOnFloor(), 5);
        Expect(await Until(() => FurconWalkLead.InteractionFor(me) is { } i && i.Text.Contains("group walk"), 5), $"E at the flag offers to join ({FurconWalkLead.InteractionFor(me)?.Text})");
        Expect(FurconWalkLead.TryInteract(me) && svc.Walkers == 1, "E joins");
        Expect(svc.Walk is { Members: 1, Mine: true }, "and the client's view says so");
        Expect(FurconWalkLead.InteractionFor(me) == null, "no second offer");
        Expect(Adventure.Rewards.PhotoSpots.Resolve("ph:furcon-viewpoint", Adventure.Places.PoiCatalogueHost.Current) != null && Adventure.Rewards.PhotoSpots.Curated.Length == 30, "the stops are photo spots and the album's 30 are still 30");

        var run = svc.WalkRunNow!;
        int stops = 0, photos = 0, lastPhoto = -1;
        string? secondPhoto = null;
        double t = 0;
        for (int step = 0; step < 4000 && !run.Done; step++, t++)
        {
            // the member walks with the lead, a few metres behind it
            var (e, n) = run.Path.At(Math.Max(0, run.Along - 3));
            Teleport(origin.ToWorld(site.Pos.Moved(e, n)) + Vector3.Up * 1.0f);
            if (step % 4 == 0) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            svc.InsideStep(1);
            if (run.AtStop >= 0 && run.AtStop != lastPhoto)
            {
                string? why = svc.ServeGroupPhoto(Peer, 0, 0, 60);
                if (why != null) Fail($"the group photo at stop {run.AtStop}: {why}");
                secondPhoto = svc.ServeGroupPhoto(Peer, 0, 0, 60);
                photos++;
                stops++;
                lastPhoto = run.AtStop;
            }
        }
        Expect(run.Done && stops == 2, $"the walk completed, with {stops} photo stops ({run.Along:F0} of {run.Path.Length:F0} m in {t:F0} s; waiting {run.Waiting}, at {run.AtStop}, walkers {svc.Walkers})");
        Expect(secondPhoto != null, $"a second group photo at one stop is refused ({secondPhoto})");
        Expect(svc.WalkStamps == 1 && svc.GroupPhotos == 2, $"the stamp was given ({svc.WalkStamps}), the photos taken ({svc.GroupPhotos})");
        Expect(Svc_Batzen(Peer) >= WalkRules.StampBatzen, $"and it paid ({Svc_Batzen(Peer)} Batzen)");
        Expect(svc.Walk is { Open: false }, "the walk closes after it ends");
        Teleport(origin.ToWorld(site.Pos.Moved(start.East, start.North)) + Vector3.Up * 1.0f);

        // ---- the night walk and its light ------------------------------------------------------------------------------
        om_Date(new DateOnly(2027, 10, 29));
        Expect(await Until(() => svc.Running?.Day == 3, 15), "day 3");
        hour = 22.0;
        svc.Tick();
        svc.InsideStep(1);
        Expect(svc.Walk is { Open: true, Night: true } && svc.State.Halloween, $"22:00: the night walk, Halloween's edition ({svc.State.Headline?.Title})");
        Teleport(At((start.East + 3, start.North)));
        await Until(() => me.IsOnFloor(), 5);
        Expect(svc.ServeJoinWalk(Peer) == null, "joined the night walk");
        Expect(await Until(() => Count(Items.ItemId.Torch) == 1 && Count(Items.ItemId.Lampion) == 1, 5), "a torch and a lantern came with it");
        Hold(Items.ItemId.Torch);
        await Seconds(0.4);
        var torch = me.GetNodeOrNull<Items.HeldItemVisual>("HeldItem")?.GetNodeOrNull<OmniLight3D>(Items.HeldItemVisual.TorchLightName);
        Expect(torch is { Visible: true }, "the torch in the hand is a light");
        Expect(torch is { ShadowEnabled: false }, "with no shadow of its own (a walk of many is no shadow storm)");
        if (DisplayServer.GetName() != "headless")
        {
            hour = 22.5;
            await Seconds(1.0);
            GD.Print($"{Log} shot {Shot("nightwalk")}");
        }
        GameSettings.Current.FursuitCode = suitBefore;
        me.FursuitCode = suitBefore;
    }

    private void om_Date(DateOnly d) => OccasionManager.Instance!.OverrideDate(d);

    private int Svc_Batzen(long peer) => FestivalService.Instance!.BatzenOf(peer, FurconBrand.Id);

    // ---- the survey --------------------------------------------------------------------------------

    private async Task Survey()
    {
        var ground = GetParent<ClientWorld>().GroundForChecks!;
        var origin = ground.Origin!;
        var centre = GlobalPos.FromLv95(CmdDouble("--sx", 2658744.3), CmdDouble("--sy", 1176092.0), 0);
        int half = (int)CmdDouble("--shalf", 90), step = (int)CmdDouble("--sstep", 3);
        double hunit = CmdDouble("--sunit", 1);
        var tiles = new Dictionary<TileId, BuildingTile?>();
        async Task<BuildingTile?> Tile(TileId t)
        {
            if (!tiles.TryGetValue(t, out var bt)) tiles[t] = bt = await ground.Content!.LoadBuildingsAsync(t);
            return bt;
        }
        var rows = new List<string>();
        var heights = new List<string>();
        double hmin = double.MaxValue;
        var hgrid = new double?[2 * half / step + 1, 2 * half / step + 1];
        for (int j = 0, dn = half; dn >= -half; dn -= step, j++)
        {
            var b = new StringBuilder();
            for (int i = 0, de = -half; de <= half; de += step, i++)
            {
                var p = centre.Moved(de, dn);
                var l = p.Lv95;
                var tile = TileId.FromLv95(l.E, l.N);
                char c = '.';
                if (await Tile(tile) is { } bt)
                {
                    var (x, z) = tile.Local(l.E, l.N);
                    foreach (var bld in bt.Buildings)
                    {
                        if (!bld.Covers((float)x, (float)z)) continue;
                        c = bld.Egid == 1397537 ? 'H' : bld.Egid == 1397536 ? 'T' : 'b';
                        break;
                    }
                }
                b.Append(c);
                if (ground.TryGetHeight(origin.ToWorld(p), out float h)) { hgrid[j, i] = h; hmin = Math.Min(hmin, h); }
            }
            rows.Add(b.ToString());
        }
        double href = hgrid[half / step, half / step] ?? hmin;
        GD.Print($"[furconsurvey] centre {centre.Lv95.E:F0} {centre.Lv95.N:F0}, {step} m cells, north up, east right; H hostel, T hotel, b other");
        for (int j = 0; j < rows.Count; j++)
        {
            var h = new StringBuilder();
            for (int i = 0; i < rows[j].Length; i++)
                h.Append(hgrid[j, i] is { } v ? "0123456789abcdefghijklmnopqrstuvwxyz"[Math.Clamp((int)Math.Round((v - href) / hunit) + 18, 0, 35)] : '?');
            GD.Print($"[furconsurvey] {rows[j]}  {h}");
        }
        GD.Print($"[furconsurvey] the middle's ground {href:F1} m is digit i (18), one digit {hunit} m; lowest {hmin:F1}");
        // the hostel's solid: its oriented box
        var hostelTile = TileId.FromLv95(centre.Lv95.E, centre.Lv95.N);
        if (await Tile(hostelTile) is { } ht)
            foreach (var bld in ht.Buildings)
                if (bld.Egid is 1397537 or 1397536)
                {
                    var o = BuildingOutline.Compute(bld, hostelTile);
                    GD.Print(string.Create(CultureInfo.InvariantCulture,
                        $"[furconsurvey] egid {bld.Egid}: centre {o.CenterE:F1} / {o.CenterN:F1}, yaw {o.YawDeg:F1} deg, length {o.Length:F1}, width {o.Width:F1}, floors {bld.Floors}, ground {bld.MinY:F1}..{bld.MaxY:F1}"));
                }
    }

    /// <summary>Writes the ground and the solids round the site as CSV (1 cell a <c>--sstep</c> m, metres east and north of the hotel's point) for planning the outdoors off line.</summary>
    private async Task Dump()
    {
        var ground = GetParent<ClientWorld>().GroundForChecks!;
        var origin = ground.Origin!;
        var hotel = GlobalPos.FromLv95(2658804.5, 1176024.4, 0);
        double e0 = CmdDouble("--se0", -140), e1 = CmdDouble("--se1", 420), n0 = CmdDouble("--sn0", -200), n1 = CmdDouble("--sn1", 250), step = CmdDouble("--sstep", 3);
        var tiles = new Dictionary<TileId, List<(Building B, float X0, float X1, float Z0, float Z1)>>();
        async Task<List<(Building B, float X0, float X1, float Z0, float Z1)>> Tile(TileId t)
        {
            if (tiles.TryGetValue(t, out var l)) return l;
            l = new();
            if (await ground.Content!.LoadBuildingsAsync(t) is { } bt)
                foreach (var b in bt.Buildings)
                {
                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                    for (int i = 0; i + 8 < b.Triangles.Length; i += 3)
                    {
                        x0 = Math.Min(x0, b.Triangles[i]); x1 = Math.Max(x1, b.Triangles[i]);
                        z0 = Math.Min(z0, b.Triangles[i + 2]); z1 = Math.Max(z1, b.Triangles[i + 2]);
                    }
                    l.Add((b, x0, x1, z0, z1));
                }
            return tiles[t] = l;
        }
        var sb = new StringBuilder("e,n,h,b\n");
        int cells = 0;
        for (double n = n0; n <= n1; n += step)
            for (double e = e0; e <= e1; e += step)
            {
                var p = hotel.Moved(e, n);
                var l = p.Lv95;
                var tile = TileId.FromLv95(l.E, l.N);
                int code = 0;
                var (x, z) = tile.Local(l.E, l.N);
                foreach (var (b, x0, x1, z0, z1) in await Tile(tile))
                {
                    if (x < x0 || x > x1 || z < z0 || z > z1 || !b.Covers((float)x, (float)z)) continue;
                    code = b.Egid == 1397537 ? 1 : b.Egid == 1397536 ? 2 : 3;
                    break;
                }
                string h = ground.TryGetHeight(origin.ToWorld(p), out float hh) ? hh.ToString("F2", CultureInfo.InvariantCulture) : "";
                sb.Append(string.Create(CultureInfo.InvariantCulture, $"{e:F0},{n:F0},{h},{code}\n"));
                cells++;
            }
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("res://test_output/furcon/survey_cells.csv"), sb.ToString());
        GD.Print($"[furconsurvey] {cells} cells written; ground at the hotel {(ground.TryGetHeight(origin.ToWorld(hotel), out float hg) ? hg : float.NaN):F2}");

        var roads = new StringBuilder("class,width,pts\n");
        foreach (var tile in new[] { new TileId(2658, 1176), new TileId(2658, 1175), new TileId(2659, 1176), new TileId(2659, 1175), new TileId(2657, 1176) })
            if (await ground.Content!.LoadRoadsAsync(tile) is { } rt)
                foreach (var seg in rt.Segments)
                {
                    var pts = new List<string>();
                    bool near = false;
                    for (int i = 0; i < seg.PointCount; i++)
                    {
                        var (le, ln) = seg.Lv95(tile, i);
                        var (east, north, _) = hotel.OffsetTo(GlobalPos.FromLv95(le, ln, 0));
                        if (east > e0 && east < e1 && north > n0 && north < n1) near = true;
                        pts.Add(string.Create(CultureInfo.InvariantCulture, $"{east:F1}:{north:F1}"));
                    }
                    if (near) roads.Append(string.Create(CultureInfo.InvariantCulture, $"{seg.Class},{seg.Width:F1},{string.Join(' ', pts)}\n"));
                }
        System.IO.File.WriteAllText(ProjectSettings.GlobalizePath("res://test_output/furcon/survey_roads.csv"), roads.ToString());
        GD.Print("[furconsurvey] roads written");
    }

    private static double CmdDouble(string flag, double fallback) =>
        CmdArgs.Value(flag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : fallback;
}
