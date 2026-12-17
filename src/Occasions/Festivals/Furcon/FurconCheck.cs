using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furconcheck --festival test --date 2027-10-28 --world fixture --chunks fixture:flat --systems ui,physics,occasions,adventure</c> (quick
/// tier, #2342): offline, this client plays the server's part. The convention runs on its day 2 (Thursday 28 October 2027, inside Halloween's
/// window) at the fixture's start (the check re-sites it there, as every festival); the programme's clock ticks from the sky hour (the check
/// holds its own: the walk at 10:45, the dealers at 14:30, nothing before breakfast, last night's party after midnight on day 3, the
/// Halloween lantern walk at 22:00 and the plain one once Halloween is stopped); the place registry answers the outdoor places round the
/// site and a registered room over its default; the HUD's now / next line shows on site; the arch and the eight flags stand on the ground;
/// the Journal's Festival tab lists today's programme and its travel button jumps to the square. Offline the programme reaches the HUD by the
/// same path a client's <c>TellProgramme</c> takes (<see cref="FurconService.State"/>); the wire itself is the net tier's (later phases).
/// Its progress lives in <c>test_output/furconcheck</c>.
/// </summary>
public partial class FurconCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furconcheck");

    private readonly Func<FootPlayer?> _me;

    public FurconCheck(ItemController items, Func<FootPlayer?> me) : base(items, "furconcheck", "", "furcon_") => _me = me;
    public FurconCheck() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        FurconBots.Cap = 0;   // the convention's own checks run without the crowd (its bots have their own: --furconbots)
        Bank.Scratch = true;
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null && Me is { } me && me.IsOnFloor(), 90))
        {
            Fail($"the convention is not running (service {FurconService.Instance != null}, festivals {FestivalService.Instance?.Running.Count}, body {Me?.Global})");
            return;
        }
        var svc = FurconService.Instance!;
        var run = svc.Running!;
        var om = OccasionManager.Instance!;

        // ---- the festival ------------------------------------------------------------------------------
        Expect(run.Instance == "furcon-2027" && run.Day == 2 && run.Length == 5, $"day 2 of 5 of furcon-2027 ({run.Instance} {run.Day}/{run.Length})");
        Expect(run.Title == FurconBrand.Name, $"its title is the brand's name ({run.Title})");
        Expect(run.Site is { Relocated: false }, $"held at its site, not relocated ({run.Site?.Text})");
        Expect(FestivalCatalog.Get(FurconBrand.Id) is { Relocates: false, Show: ClosingShow.None }, "it never relocates and has no closing show of its own");
        Expect(om.IsActive(FurconBrand.Id, OccasionFacets.Games) && om.IsActive(OccasionIds.Halloween), "the convention's games and Halloween both run");
        Expect(!om.IsActive(FurconBrand.Id, OccasionFacets.Atmosphere), "the sky is never the convention's (Halloween keeps its own)");
        var site = run.Site!;

        // ---- the programme's clock ---------------------------------------------------------------------
        int changes = svc.Changes;
        svc.Hour = () => 10.75;
        svc.Tick();
        Expect(svc.State is { Day: 2, Halloween: true } && svc.State.Headline?.Activity == FurconActivity.Walk,
            $"10:45 on day 2: the walk is on ({svc.State.Headline?.Title})");
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.LoungeHotel), "and the lounge beside it");
        Expect(svc.State.Next?.Activity == FurconActivity.Lunch && svc.State.Next.From == 12, $"lunch is next at 12:00 ({svc.State.Next?.Title})");
        Expect(svc.Changes > changes, "the programme ticked");
        svc.Hour = () => 14.5;
        svc.Tick();
        Expect(svc.State.Headline?.Activity == FurconActivity.Dealers && svc.State.Next?.Activity == FurconActivity.Pool,
            $"14:30: the dealers' den, the pool next ({svc.State.Headline?.Title}, {svc.State.Next?.Title})");
        int before = svc.Changes;
        svc.Tick();
        Expect(svc.Changes == before, "the same moment again is no change (nothing sent)");
        svc.Hour = () => 6.5;
        svc.Tick();
        Expect(svc.State.Headline == null && svc.State.Next?.Activity == FurconActivity.Breakfast, "06:30: nothing on, breakfast next");

        // ---- the place registry --------------------------------------------------------------------------
        Expect(svc.PlaceOf(FurconPlace.StationSquare) is { } sq && Math.Abs(sq.At.HorizontalDistanceTo(site.Pos) - 50.5) < 1.5,
            $"the station square stands 50 m east of the site ({svc.PlaceOf(FurconPlace.StationSquare)?.At.HorizontalDistanceTo(site.Pos):F1} m)");
        Expect(svc.PlaceOf(FurconPlace.Ballroom) is { Interior: null } b && b.At.HorizontalDistanceTo(site.Pos) < 1, "an unplaced room stands at the hotel's point");
        Expect(FurconPlace.All.All(p => svc.PlaceOf(p) != null), "every place has a spot");
        var room = site.Pos.Moved(3, -4);
        svc.RegisterPlace(FurconPlace.Ballroom, room, "test-interior");
        Expect(svc.PlaceOf(FurconPlace.Ballroom) is { Interior: "test-interior" } r && r.At.HorizontalDistanceTo(room) < 0.01, "a registered room replaces its default");
        svc.UnregisterPlace(FurconPlace.Ballroom);
        Expect(svc.PlaceOf(FurconPlace.Ballroom)?.Interior == null, "and is forgotten again");

        // ---- the HUD on site -------------------------------------------------------------------------------
        svc.Hour = () => 10.75;
        svc.Tick();
        Expect(await Until(() => FurconHud.Instance?.Text.Contains("now: Group fursuit walk") == true, 5),
            $"the HUD says what is on ({FurconHud.Instance?.Text.Replace('\n', '|')})");
        Expect(FurconHud.Instance?.Text.Contains("next 12:00: Lunch") == true, "and what is next");

        // ---- the props --------------------------------------------------------------------------------------
        Expect(await Until(() => FurconSite.Instance is { Built: true } s && s.OnGround == s.Pieces, 10),
            $"the arch and the flags stand on the ground ({FurconSite.Instance?.OnGround}/{FurconSite.Instance?.Pieces})");
        Expect(FurconSite.Instance?.Pieces == 2 + FurconPlaces.Flags, $"one arch, {FurconPlaces.Flags} flags and the terrace ({FurconSite.Instance?.Pieces})");
        Expect(FurconLogo.Texture.GetWidth() == FurconLogo.Size, "the logo is drawn once into its texture");

        // ---- the Journal ------------------------------------------------------------------------------------
        var page = new FestivalPage();
        AddChild(page);
        await Seconds(0.3);
        string lines = string.Join("\n", page.Lines);
        Expect(lines.Contains("-- Programme today") && lines.Contains("now · 10:30-12:00 · Group fursuit walk to the village · station square"),
            "the tab lists today's programme with the walk now");
        Expect(lines.Contains("next · 12:00-13:30 · Lunch"), "and lunch next");
        Expect(lines.Contains("Halloween edition"), "it says the Halloween edition runs");
        await Ways(svc, page);
        page.QueueFree();
        if (DisplayServer.GetName() != "headless")
        {
            AdventureLog.Open(FestivalPage.TabId);
            await Seconds(1.5);
            GD.Print($"[furconcheck] shot {Shot("journal")}");
            GameShell.Instance?.Back();
        }

        // ---- travel to the square --------------------------------------------------------------------------
        Expect(FurconJournal.TravelRefusal(run) == null, $"offline, travel is allowed ({FurconJournal.TravelRefusal(run)})");
        Me!.GlobalPosition += new Vector3(300, 5, 0);
        await Seconds(0.5);
        FurconJournal.Travel(run);
        var square = FurconPlaces.SquareOf(site.Pos);
        Expect(await Until(() => Me is { } me && me.Global.HorizontalDistanceTo(square) < 15 && me.IsOnFloor(), 20),
            $"the travel button jumps to the square ({Me?.Global.HorizontalDistanceTo(square):F1} m)");
        if (DisplayServer.GetName() != "headless")
        {
            await Seconds(2);
            GD.Print($"[furconcheck] shot {Shot("square")}");
        }

        // ---- after midnight, and the Halloween editions ----------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 29));
        Expect(await Until(() => svc.Running?.Day == 3, 15), "the next day: day 3");
        svc.Hour = () => 1.0;
        svc.Tick();
        Expect(svc.State.Headline?.Activity == FurconActivity.Party && svc.State.Day == 3, $"01:00 on day 3: last night's dance party still runs ({svc.State.Headline?.Title})");
        svc.Hour = () => 22.0;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Title == "Spooky lantern walk") && svc.State.Now.All(i => i.Title != "Night walk with torches"),
            "22:00 on day 3 with Halloween: the spooky lantern walk, not the plain one");
        om.RunCommand(["stop", OccasionIds.Halloween], isAdmin: true);
        Expect(await Until(() => !om.IsActive(OccasionIds.Halloween), 10), "Halloween stopped");
        svc.Tick();
        Expect(svc.State is { Halloween: false } && svc.State.Now.Any(i => i.Title == "Night walk with torches"), "without it, the night walk with torches");
        om.RunCommand(["auto"], isAdmin: true);

        // ---- the insides (phase 2) ------------------------------------------------------------------------------
        await Insides(svc, om);

        // ---- the end ------------------------------------------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 11, 2));
        Expect(await Until(() => svc.Running == null, 15), "after Sunday the convention is over");
        svc.Tick();
        Expect(!svc.State.On, "and the programme is off");
        Expect(await Until(() => FurconHud.Instance?.Text == "", 5) && await Until(() => FurconSite.Instance?.Built == false, 5), "the HUD line and the props are gone");
        AdventureService.Instance!.SaveAll();
        SaveQueue.Flush();
        await Finish(0);
    }

    /// <summary>
    /// "Find your way" (the owner's "unclear where to go"): the Journal's buttons track the place of the event on now and a picked one, the marker's
    /// foot stands on the place outdoors and on the sill of the building's main street door for a room, the beacon is high from far, the same
    /// button stops, another track takes over, and arriving ends it. The way inside a real plan is <c>--furcontrack</c>'s.
    /// </summary>
    private async Task Ways(FurconService svc, FestivalPage page)
    {
        var adv = AdventureService.Instance!;
        var track = FurconTrack.Instance!;
        var marker = Adventure.Navigation.TargetMarker.Instance!;
        var me = Me!;
        var site = svc.Site!;
        var start = me.GlobalPosition;
        me.GlobalPosition += new Vector3(0, 5, 450);
        await Seconds(0.5);
        Button B(string name) => (Button)page.FindChild(name, true, false);
        Vector3 World(GlobalPos p) => me.Origin!.ToWorld(p);
        static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

        B("TrackNow").EmitSignal(BaseButton.SignalName.Pressed);
        var square = svc.PlaceOf(FurconPlace.StationSquare)!.Value.At;
        Expect(adv.TrackedPlace?.Label == "Station square" && track.Place == FurconPlace.StationSquare && B("TrackNow").Text == "Stop tracking", $"the walk is on: its button tracks the station square ({adv.TrackedPlace})");
        Expect(await Until(() => Flat(marker.Foot, World(square)) < 0.1f, 5), $"the marker stands on the square ({marker.Foot} for {World(square)})");
        float ground = Adventure.Navigation.NavTarget.GroundUnder(square) is { } g ? me.Origin!.ToWorld(square.Lv95.E, square.Lv95.N, g).Y : float.NaN;
        Expect(Math.Abs(marker.Foot.Y - ground) < 0.5f && marker.Height > 30, $"on its ground, the beacon high from far (foot {marker.Foot.Y:F1}, ground {ground:F1}, {marker.Height:F0} m up)");
        B("TrackNow").EmitSignal(BaseButton.SignalName.Pressed);
        Expect(adv.TrackedPlace == null && track.Place == null && B("TrackNow").Text == "Track", "the same button stops it");

        // a room: the list, the hotel's point while its door is not drawn, then the main door's sill
        var pick = (OptionButton)page.FindChild("TrackPick", true, false);
        int bar = Array.IndexOf(FurconTrack.Offered, FurconPlace.Bar);
        Expect(pick.ItemCount == FurconTrack.Offered.Length && FurconPlace.All.Count(p => !p.StartsWith(FurconPlace.StallPrefix) && !p.StartsWith(FurconPlace.TablePrefix)) == pick.ItemCount, $"the list offers every place but the numbered stalls and tables ({pick.ItemCount})");
        pick.Select(bar);
        pick.EmitSignal(OptionButton.SignalName.ItemSelected, bar);
        B("TrackPlace").EmitSignal(BaseButton.SignalName.Pressed);
        Expect(await Until(() => adv.TrackedPlace?.Label == "Hotel bar · hotel" && Flat(marker.Foot, World(site.Pos)) < 0.1f, 5), $"the bar: the hotel's point while no door is drawn ({adv.TrackedPlace})");
        var tile = new Terrain.Format.TileId(1, 1);   // no tile of the fixture
        var sill = World(site.Pos) + new Vector3(14, 1.2f, -9);
        DoorSpot Door(int slot, Vector3 at, BuildingType type) => new(0, at, Vector3.Forward, 1.6f, 2.2f) { Slot = slot, Landmark = type };
        DoorIndex.SetTile(tile, Vector3.Zero, [Door(1, sill + new Vector3(20, 0, 0), BuildingType.ConHotel), Door(0, sill, BuildingType.ConHotel), Door(0, sill + new Vector3(5, 0, 5), BuildingType.ConHostel)]);
        Expect(await Until(() => adv.TrackedPlace?.Label == "Hotel bar · hotel door" && marker.Foot.DistanceTo(sill) < 0.1f, 5), $"its main street door once drawn, at the sill ({marker.Foot} for {sill})");
        me.GlobalPosition = sill + new Vector3(0, 1, 6);
        await Seconds(1.2);
        Expect(track.Place == FurconPlace.Bar && marker.Height < 3, $"at the door it stays (the room is not reached yet), low over it ({marker.Height:F1} m)");
        DoorIndex.ClearTile(tile);

        // something else tracked takes over for good
        adv.TrackPlace("Elsewhere", site.Pos.Moved(500, 0), 0);
        Expect(await Until(() => track.Place == null, 5) && adv.TrackedPlace?.Label == "Elsewhere", "another place tracked takes over, and stays");
        adv.UntrackPlace();

        // arrival
        track.Follow(FurconPlace.StationSquare);
        me.GlobalPosition = World(square) with { Y = start.Y + 1 };
        Expect(await Until(() => adv.TrackedPlace == null && track.Place == null, 5), "arriving at the square ends it");
        me.GlobalPosition = start + new Vector3(0, 0.5f, 0);
        await Until(() => me.IsOnFloor(), 10);
    }

    /// <summary>
    /// Phase 2: the plans of the hotel and hostel register their places; a peer put in their rooms (the interior manager has no built
    /// interior in this world, so <see cref="FurconInteriors.Override"/> says where it stands) is cooled by a fan, rests for the lounge's stamp,
    /// eats at the dining hall's table once a window and is served at the bar once every twenty minutes.
    /// </summary>
    private async Task Insides(FurconService svc, OccasionManager om)
    {
        const long Peer = AdventureService.LocalPeer;
        var hotel = FurconInsideProbe.Synthetic(Interiors.Landmarks.Con[0], 50, 32, 21);
        var hostel = FurconInsideProbe.Synthetic(Interiors.Landmarks.Con[1], 32, 22, 12);
        if (hotel == null || hostel == null || hotel.Type != BuildingType.ConHotel || hostel.Type != BuildingType.ConHostel)
        {
            Fail("the hotel and the hostel were planned");
            return;
        }
        hostel.Key = hotel.Key[..hotel.Key.LastIndexOf('_')] + "_1";   // both boxes are building 0 of their tile here; the real two are two buildings
        FurconInteriors.Planned(hotel);
        FurconInteriors.Planned(hostel);
        Expect(svc.PlaceOf(FurconPlace.Dining) is { } dn && dn.Interior == hotel.Key && dn.Radius > 5, $"the hotel's dining hall is a registered place ({svc.PlaceOf(FurconPlace.Dining)?.Interior} {svc.PlaceOf(FurconPlace.Dining)?.Radius:F1} m)");
        Expect(FurconPlace.StallIds.Concat(FurconPlace.TableIds).Append(FurconPlace.Stage).Append(FurconPlace.Bar).All(p => svc.PlaceOf(p) is { Interior: not null }),
            "so are the bar, the stage's front and the dealers' stalls and tables");
        Expect(svc.PlaceOf(FurconPlace.HostelCommon)?.Interior == hostel.Key, "and the hostel's common room");
        if (ConPlaces.Of(hostel).Any(s => s.Place == FurconPlace.HostelCanteen))
            Expect(svc.PlaceOf(FurconPlace.HostelCanteen) is { } ct && ct.Interior == hostel.Key && svc.InDining(ct.At) && svc.PlaceOf(FurconPlace.Dining)?.Interior == hotel.Key,
                "the hostel's canteen is a place of its own, its tables restaurant tables, beside the hotel's dining hall");
        else Fail("the hostel's plan holds a canteen");
        var ballroom = svc.PlaceOf(FurconPlace.Ballroom)!.Value.At;
        Expect(svc.PlaceOf(FurconPlace.Dining)!.Value.At.HorizontalDistanceTo(ballroom) is > 3 and < 60, "the rooms stand apart inside the hotel's footprint");
        var dining = svc.PlaceOf(FurconPlace.Dining)!.Value;
        Expect(svc.InDining(dining.At) && !svc.InDining(dining.At.Moved(90, 0)), "a table of the dining hall is a restaurant table for the fondue, a point 90 m off is not");

        var me = Me!;
        string suitBefore = GameSettings.Current.FursuitCode ?? "";
        GameSettings.Current.FursuitCode = Avatar.Fursuits.Presets[0].Suit.Encode();   // the world publishes the settings' suit to the body every 0.25 s
        me.FursuitCode = GameSettings.Current.FursuitCode;
        double hour = 12.5;
        svc.Hour = () => hour;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.LoungeHotel) && MealRules.Window(svc.State.Now)?.Activity == FurconActivity.Lunch, "12:30 on day 2: the lounge is open and lunch is served");
        Expect(!svc.PotTableAt(dining.At), "at lunch a dining table takes no fondue pot");
        hour = 19;
        svc.Tick();
        Expect(!svc.PotTableAt(dining.At), "at an ordinary dinner no pot either");
        om.OverrideDate(new DateOnly(2027, 10, 28));
        Expect(await Until(() => svc.Running?.Day == 2, 15), "back to day 2");
        svc.Tick();
        Expect(svc.PotTableAt(dining.At) && !svc.PotTableAt(dining.At.Moved(90, 0)), "on the fondue evening a dining table takes one, and a point 90 m off never");
        om.OverrideDate(new DateOnly(2027, 10, 29));
        Expect(await Until(() => svc.Running?.Day == 3, 15), "and day 3 again");
        hour = 12.5;
        svc.Tick();

        // ---- the suit's heat: the sun warms it, a fan cools it ---------------------------------------------------
        FurconInteriors.Override = null;
        svc.SetHeat(Peer, 0);
        me.PoseKind = FootPlayer.PoseStride;
        svc.InsideStep(1);
        for (int i = 0; i < 6; i++) svc.InsideStep(120);   // twelve minutes in the midday sun, on site
        Expect(svc.HeatOf(Peer) >= 0.95f && svc.MyTenths == 10, $"twelve minutes in the sun: hot ({svc.HeatOf(Peer):F2}, told {svc.MyTenths})");
        Expect(await Until(() => FurconInside.Instance?.HeatText.Contains("hot") == true, 5), $"the heat line says so ({FurconInside.Instance?.HeatText})");
        int told = svc.HeatMessages;
        svc.InsideStep(1);
        Expect(svc.HeatMessages == told, "a second at the same tenth tells nothing");

        var fan = ConPlaces.Fans(hotel).First(f => hotel.Floors[f.Floor].Rooms.Any(r => r.Type == Interiors.RoomType.FurLounge && r.Holds(f.X, f.Z)));
        int loungeIdx = hotel.Floors[fan.Floor].Rooms.FindIndex(r => r.Type == Interiors.RoomType.FurLounge && r.Holds(fan.X, fan.Z));
        InsideAt Put(InteriorLayout l, int floor, int room, float x, float z) => new(l, floor, room, new Vector3(x, l.FloorY(floor) + 0.9f, z));
        var rm = hotel.Floors[fan.Floor].Rooms[loungeIdx];
        FurconInteriors.Override = _ => Put(hotel, fan.Floor, loungeIdx, fan.X + 1f, fan.Z);
        me.PoseKind = FootPlayer.PoseStride;
        svc.InsideStep(30);
        Expect(svc.HeatOf(Peer) > 0.2f, $"standing by the fan for half a minute cools it only a little ({svc.HeatOf(Peer):F2})");
        me.PoseKind = FootPlayer.PoseSit;
        float seatedBefore = svc.HeatOf(Peer);
        svc.InsideStep(30);
        Expect(svc.HeatOf(Peer) < seatedBefore - 0.5f, $"seated in the lounge by the fan it falls fast ({seatedBefore:F2} -> {svc.HeatOf(Peer):F2})");
        for (int i = 0; i < 3; i++) svc.InsideStep(10);
        Expect(SuitHeatRules.IsCool(svc.MyTenths) && svc.MyTenths == SuitHeatRules.Tenths(svc.HeatOf(Peer)), $"cool, and the owner was told ({svc.MyTenths})");
        Expect(await Until(() => FurconInside.Instance?.Sparkling == true && FurconInside.Instance.HeatText.Contains("cool"), 5), "the cool suit sparkles and the line says cool");

        // ---- the lounge's stamp, once a window -------------------------------------------------------------------
        for (int i = 0; i < 4; i++) svc.InsideStep(10);
        int stamps = svc.LoungeStamps, batzen = FestivalService.Instance!.BatzenOf(Peer, FurconBrand.Id);
        Expect(stamps == 1, $"resting cool in the lounge gave the stamp ({stamps})");
        for (int i = 0; i < 5; i++) svc.InsideStep(10);
        Expect(svc.LoungeStamps == stamps, "and not a second one in the same window");
        Expect(batzen >= 5, $"the stamp paid Batzen ({batzen})");
        // a warm suit rests without it: a fresh window needs a cool one
        hour = 11;
        svc.Tick();
        svc.SetHeat(Peer, 0.6f);
        FurconInteriors.Override = _ => Put(hostel, 0, hostel.Floors[0].Rooms.FindIndex(r => r.Type == Interiors.RoomType.FurLounge), 0, 0);
        svc.InsideStep(1);

        // ---- the dining hall: one meal a window -------------------------------------------------------------------
        hour = 12.5;
        svc.Tick();
        int dIdx = hotel.Floors[hotel.Below].Rooms.FindIndex(r => r.Type == Interiors.RoomType.ConDining);
        var dr = hotel.Floors[hotel.Below].Rooms[dIdx];
        FurconInteriors.Override = _ => Put(hotel, hotel.Below, dIdx, (dr.X0 + dr.X1) / 2, (dr.Z0 + dr.Z1) / 2);
        me.PoseKind = FootPlayer.PoseStride;
        svc.InsideStep(10);
        Expect(svc.Meals == 0, "standing in the dining hall is not a meal");
        me.PoseKind = FootPlayer.PoseSit;
        svc.InsideStep(3);
        Expect(svc.Meals == 0, "nor is three seconds");
        svc.InsideStep(5);
        Expect(svc.Meals == 1, $"sitting at a table in the lunch window serves lunch ({svc.Meals})");
        Expect(me.StaminaMeter.BuffLeft(StaminaBuff.Fed) > 100, $"and the fed buff ({me.StaminaMeter.BuffLeft(StaminaBuff.Fed):F0} s)");
        Expect(svc.Eat(Peer) == "You have had this one.", "a second lunch the same window is refused");
        svc.InsideStep(20);
        Expect(svc.Meals == 1, "and sitting on serves nothing more");
        hour = 6.0;
        svc.Tick();
        svc.InsideStep(10);
        Expect(svc.Meals == 1 && svc.Eat(Peer) == "No meal is served now.", "no meal outside a window");

        // ---- the bar ----------------------------------------------------------------------------------------------
        int barIdx = hotel.Floors[hotel.Below].Rooms.FindIndex(r => r.Type == Interiors.RoomType.ConBar);
        var bar = hotel.Furniture.First(f => f.Type == FurnitureType.BarCounter && hotel.Floors[f.Floor].Rooms[barIdx].Holds(f.X, f.Z));
        var (fx, fz) = (MathF.Sin(bar.Turns * MathF.PI / 2), MathF.Cos(bar.Turns * MathF.PI / 2));
        float depth = bar.Turns % 2 == 0 ? bar.D : bar.W;
        FurconInteriors.Override = _ => Put(hotel, hotel.Below, barIdx, bar.X + fx * (depth / 2 + 0.8f), bar.Z + fz * (depth / 2 + 0.8f));
        om.OverrideDate(new DateOnly(2027, 10, 29));
        Expect(await Until(() => svc.Running?.Day == 3, 15), "day 3: Friday");
        hour = 12;
        svc.Tick();
        Expect(svc.ServeDrink(Peer, 0) is { } shut && shut.StartsWith("The bar is closed"), "the bar is shut at noon");
        hour = 22.5;
        svc.Tick();
        Expect(svc.State.Now.Any(i => i.Activity == FurconActivity.Bar), "22:30 on Friday: the bar is open");
        Expect(svc.ServeDrink(Peer, 0) == null && svc.Drinks == 1, $"the first free drink, an alcohol-free one, is served ({svc.Drinks})");
        string again = svc.ServeDrink(Peer, 3) ?? "";
        Expect(again.Length > 0 && svc.Drinks == 1, $"a cocktail straight after is refused ({again})");
        Expect(svc.DrinkWait(Peer) > 1100, $"it says how long to wait ({svc.DrinkWait(Peer):F0} s)");
        FurconInteriors.Override = _ => Put(hotel, hotel.Below, loungeIdx = hotel.Floors[hotel.Below].Rooms.FindIndex(r => r.Type == Interiors.RoomType.FurLounge), 0, 0);
        Expect(svc.ServeDrink(Peer, 1) != null, "away from the counter nothing is served");

        // ---- the con desk: registration -----------------------------------------------------------------------------
        var toasts = new List<string>();
        var toastBefore = svc.Toast;
        svc.Toast = t => { toasts.Add(t); toastBefore?.Invoke(t); };
        int Badges() => Enumerable.Range(0, Items.Inventory.Size).Where(i => _items.Inventory[i].Id == Items.ItemId.ConBadge).Sum(i => _items.Inventory[i].Count);
        Expect(svc.ServeRegister(Peer) == "Come to the con desk." && !svc.MyBadge, "away from a con desk nobody is registered");
        var stall = hotel.Furniture.First(f => f.Type == FurnitureType.ConDesk && hotel.Floors[f.Floor].Rooms.Any(r => r.Type == Interiors.RoomType.DealersHall && r.Holds(f.X, f.Z)));
        FurconInteriors.Override = _ => Before(hotel, stall);
        Expect(svc.ServeRegister(Peer) == "Come to the con desk.", "a dealer's stall, the same piece, is no con desk");
        int badges = Badges();
        foreach (var (l, name) in new[] { (hotel, "hotel"), (hostel, "hostel") })
        {
            var desk = l.Furniture.FirstOrDefault(f => f.Type == FurnitureType.ConDesk && l.Floors[f.Floor].Rooms.Any(r => r.Type == Interiors.RoomType.Lobby && r.Holds(f.X, f.Z)));
            Expect(desk != null, $"the {name}'s lobby has a con desk");
            if (desk == null) continue;
            FurconInteriors.Override = _ => Before(l, desk);
            toasts.Clear();
            string? no = svc.ServeRegister(Peer);
            string said = toasts.LastOrDefault() ?? "(nothing)";
            Expect(no == null && said.StartsWith(l == hotel ? "Welcome to" : "You are registered already"), $"the {name}'s desk {(l == hotel ? "registers" : "knows a registered visitor")} ({no ?? said})");
        }
        Expect(svc.Registrations == 1 && Badges() == badges + 1 && svc.MyBadge, $"one registration, one badge ({svc.Registrations}, {Badges() - badges})");
        svc.Toast = toastBefore;

        InsideAt Before(InteriorLayout l, FurniturePlan f)
        {
            var at = new Vector3(f.X, 0, f.Z) + new Basis(Vector3.Up, f.Turns * Mathf.Pi / 2) * new Vector3(0, 0, f.D / 2 + 0.7f);
            return Put(l, f.Floor, l.Floors[f.Floor].Rooms.FindIndex(r => r.Holds(f.X, f.Z)), at.X, at.Z);
        }

        FurconInteriors.Override = null;
        FurconInteriors.Clear();
        Expect(svc.PlaceOf(FurconPlace.Dining)?.Interior == null, "the places are forgotten with the interiors");
        GameSettings.Current.FursuitCode = suitBefore;
        me.FursuitCode = suitBefore;
    }
}
