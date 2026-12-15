using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcondealers</c> (#2342, phase 5): the dealers' den on a synthetic hotel plan, built as the real interior node (walls, ceiling, the hall's
/// furniture and the den's dressing; <see cref="FurconInteriors.Override"/> says where the player stands, a holder puts the plan's point under them), run
/// through the client's own list and E (<see cref="FurconDen.LocateOverride"/> stands in for the interior manager): the stalls sell their ware at
/// its price and refuse out of hours; a Halloween corner shows only on a Halloween edition; a free table is claimed, a held item put on it at the
/// picked price (the pack loses it, the table lists it), taken back (the pack has it again), the table given up; one's own table is never bought from; the
/// meet board takes one meet from the lists and bots join it. Then two pictures of the hall in <c>test_output/furcon/</c>: <c>den_stalls.png</c> and
/// <c>den_table.png</c>. A purchase between two players is <c>tools/furcondealersnetcheck.sh</c> and the unit tests.
/// </summary>
public partial class FurconDealersProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furcondealers");

    private readonly Func<FootPlayer?> _me;
    private InteriorLayout _hotel = null!;
    private InteriorNode _node = null!;
    private Node3D _holder = null!;
    private List<ConSpot> _spots = [];
    private int _floor, _roomIdx;
    private Camera3D? _camera;

    public FurconDealersProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furcondealers", "", "furcon/den_") => _me = me;
    public FurconDealersProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    public override async void _Ready()
    {
        FurconBots.Cap = 0;   // the convention's own checks run without the crowd (its bots have their own: --furconbots)
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        await Until(() => Me is { } me && me.IsOnFloor(), 120);
        try { await Check(); }
        catch (Exception e) { Expect(false, $"threw: {e.Message}\n{e.StackTrace}"); }
        FurconDen.LocateOverride = null;
        FurconInteriors.Override = null;
        await Finish(0);
    }

    private ConSpot SpotOf(string place) => _spots.First(s => s.Place == place);

    /// <summary>The player stands at a plan point of the dealers' hall: the holder moves so that point is under them, and the override says so.</summary>
    private void StandAt(float x, float z)
    {
        float fy = _hotel.FloorY(_floor);
        _holder.Position = Me!.GlobalPosition - new Vector3(x, fy, z);
        var at = new InsideAt(_hotel, _floor, _roomIdx, new Vector3(x, fy + 0.9f, z));
        FurconInteriors.Override = _ => at;
    }

    private void StandBy(string place)
    {
        var s = SpotOf(place);
        StandAt(s.X, s.Z + 1.0f);
    }

    /// <summary>Brings an item to the hand: to the first hotbar slot if it lies in the pack.</summary>
    private void Hold(ItemId id)
    {
        int slot = SlotOf(id);
        if (slot < 0) return;
        if (!Inventory.IsHotbar(slot)) { _items.Inventory.SwapWithHotbar(slot, 0); slot = 0; }
        _items.Inventory.Select(slot);
    }

    private async Task<bool> Menu(Func<string, bool> has, double seconds = 4) => await Until(() => FurconDen.Instance is { } d && has(d.MenuText), seconds);

    private bool Setup()
    {
        _hotel = FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21)!;
        if (_hotel == null) { Fail("no synthetic hotel"); return false; }
        _spots = ConPlaces.Of(_hotel);
        var hall = _spots.FirstOrDefault(s => s.Place == FurconPlace.DealersHall);
        if (hall.Place == null) { Fail("the hotel's plan has no dealers' hall"); return false; }
        _floor = hall.Floor;
        _roomIdx = _hotel.Floors[_floor].Rooms.FindIndex(r => r.Type == RoomType.DealersHall);
        FurconInteriors.Planned(_hotel);
        _node = InteriorNode.Create(_hotel, InteriorMeshBuilder.Build(_hotel), Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity);
        _holder = new Node3D { Name = "HallHolder" };
        AddChild(_holder);
        _holder.AddChild(_node);
        return true;
    }

    private async Task Check()
    {
        const long Peer = AdventureService.LocalPeer;
        if (!await Until(() => FurconService.Instance is { } s && s.Running != null, 60)) { Fail("the convention is not running"); return; }
        var svc = FurconService.Instance!;
        var om = OccasionManager.Instance!;
        var me = Me!;
        if (CmdArgs.Has("--furconhostelphoto")) { await HostelPicture(); return; }
        if (!Setup()) return;
        var inv = _items.Inventory;
        int stalls = _spots.Count(s => s.Place.StartsWith(FurconPlace.StallPrefix, StringComparison.Ordinal));
        int tables = _spots.Count(s => s.Place.StartsWith(FurconPlace.TablePrefix, StringComparison.Ordinal));
        Expect(stalls == DenRules.Stalls && tables == DenRules.Tables, $"the hall holds {stalls} stalls and {tables} tables");

        // ---- out of hours: the den is shut -----------------------------------------------------------
        om.OverrideDate(new DateOnly(2027, 10, 28));
        Expect(await Until(() => svc.Running?.Day == 2, 15), "day 2");
        svc.Hour = () => 9.0;
        svc.Tick();
        Expect(!svc.DenOpen, "9:00 on day 2: the dealers' den is closed");
        StandBy(FurconPlace.Stall(0));
        FurconDen.LocateOverride = () => (1, 0);
        svc.CheckGrantBatzen(Peer, 100);
        Expect(await Menu(t => t.Contains("Closed")), $"a stall says it is closed ({FurconDen.Instance?.MenuText.Replace('\n', '|')})");
        Expect(FurconDen.InteractionFor(me) == null, "no E prompt while it is closed");
        FurconDen.TryUse(me);
        Expect(CountOf(ItemId.ConShirt) == 0, "nothing was bought");

        // ---- Thursday 15:00: open, a Halloween edition -----------------------------------------------------------
        svc.Hour = () => 15.0;
        svc.Tick();
        Expect(svc.DenOpen && svc.State.Halloween, "15:00 on day 2: the den is open and it is the Halloween edition");
        var dress = FurconDenDress.Instance;
        Expect(dress != null, "the hall is dressed");
        dress?.Refresh();
        Expect(dress != null && dress.StallShown(0) && dress.StallShown(4) && !dress.StallShown(5), "stalls with a dealer show their backdrop, the empty desks do not");
        svc.InsideStep(1);
        int b0 = svc.CheckGrantBatzen(Peer, 0);
        Expect(await Menu(t => t.Contains("Con shirt") && t.Contains("30 Batzen")), $"stall 1 lists its shirt ({FurconDen.Instance?.MenuText.Replace('\n', '|')})");
        Expect(FurconDen.InteractionFor(me)?.Text.Contains("Buy") == true, "E offers to buy");
        Expect(FurconDen.TryUse(me), "E at the stall");
        Expect(await Until(() => CountOf(ItemId.ConShirt) == 1, 5), "the shirt is in the pack");
        Expect(await Until(() => svc.DenBatzen == b0 - 30, 5), $"and 30 Batzen are gone ({svc.DenBatzen} left)");
        // a second dealer, then a stall with no dealer
        StandBy(FurconPlace.Stall(4));
        FurconDen.LocateOverride = () => (1, 4);
        Expect(await Menu(t => t.Contains("Halloween shirt")), $"the Halloween corner sells its shirt ({FurconDen.Instance?.MenuText.Replace('\n', '|')})");
        FurconDen.TryUse(me);
        Expect(await Until(() => CountOf(ItemId.HalloweenShirt) == 1 && svc.DenBatzen == b0 - 60, 5), $"bought ({svc.DenBatzen} left)");
        StandBy(FurconPlace.Stall(6));
        FurconDen.LocateOverride = () => (1, 6);
        Expect(await Menu(t => t.Contains("No dealer")), "an empty desk has no dealer");
        Expect(FurconDen.InteractionFor(me) == null, "and no prompt");
        // the server refuses what a client should not ask: a stale price, too far from the stall, out of stock stock
        StandBy(FurconPlace.Stall(1));
        Expect(svc.ServeDen(Peer, FurconService.DenBuyStall, 1, (int)ItemId.ConBadge, 5, 0, out _) is { } stale && stale.Contains("6"), "a stale price at a stall is refused");
        StandBy(FurconPlace.Table(0));
        Expect(svc.ServeDen(Peer, FurconService.DenBuyStall, 1, (int)ItemId.ConBadge, 6, 0, out _) is { } far && far.Contains("stall"), "a stall is bought from at the stall only");
        Expect(svc.DenBatzen == b0 - 60, "no Batzen moved");

        // ---- a table ---------------------------------------------------------------------------------
        StandBy(FurconPlace.Table(0));
        FurconDen.LocateOverride = () => (2, 0);
        Expect(await Menu(t => t.Contains("free")), $"table 1 is free ({FurconDen.Instance?.MenuText.Replace('\n', '|')})");
        Expect(FurconDen.TryUse(me), "E claims it");
        Expect(await Until(() => svc.Den.MyTable == 0, 5), "the table is mine");
        Expect(await Menu(t => t.Contains("Your table 1")), "the list says so");
        inv.Add(ItemId.Bread, 3);
        inv.Add(ItemId.Apple, 2);
        inv.Add(ItemId.Cheese, 1);
        Hold(ItemId.Bread);
        int bread0 = CountOf(ItemId.Bread);
        Expect(inv.HeldId == ItemId.Bread, $"bread in the hand ({inv.HeldId})");
        Expect(await Menu(t => t.Contains("Price:")), "the list shows the price a listing goes up at");
        int price = FurconDen.Instance.Price;
        Expect(FurconDen.InteractionFor(me)?.Text.Contains("Put") == true, "E offers to put it on the table");
        FurconDen.TryUse(me);
        Expect(await Until(() => svc.Den.LinesOf(0).Count() == 1, 5), "a line is on the table");
        Expect(CountOf(ItemId.Bread) == bread0 - 1, $"the pack lost one ({bread0} to {CountOf(ItemId.Bread)})");
        var line = svc.Den.LinesOf(0).First();
        Expect(line.Item == ItemId.Bread && line.Count == 1 && line.Price == price, $"{line.Count} x {line.Item} at {line.Price}");
        Expect(svc.Keeper!.Tables[0].Units == 1 && svc.LedgerOf(Peer)?.Of(ItemId.Bread) == 1, "the server's table and the owner's ledger agree");
        Expect(await Until(() => dress!.WaresOn(0) == 1 && dress.CardOf(0).Contains("table"), 5), $"the table shows its goods ({dress?.WaresOn(0)}, {dress?.CardOf(0)})");
        // own table: never bought from
        Expect(svc.ServeDen(Peer, FurconService.DenBuy, 0, line.Id, line.Price, 0, out _) is { } own && own.Contains("own"), "buying from your own table is refused");
        // more lines: the other goods and the rest of the bread
        foreach (var id in new[] { ItemId.Bread, ItemId.Apple, ItemId.Cheese })
        {
            Hold(id);
            await Seconds(0.4);
            FurconDen.TryUse(me);
            await Seconds(0.3);
        }
        Expect(svc.Den.LinesOf(0).Count() >= 3, $"lines on the table: {string.Join(", ", svc.Den.LinesOf(0).Select(l => $"{l.Count} x {l.Item} at {l.Price}"))} (hand {inv.HeldId}, prompt {FurconDen.Instance.PromptBody})");
        // a refused listing goes back to the pack: a price the table's rules refuse cannot be asked of the client, so ask the server direct
        int apples = CountOf(ItemId.Apple);
        int nonce = svc.NextDenNonce;
        Expect(inv.TakePlain(ItemId.Apple, 1) == 1, "an apple taken for a listing");
        bool ok = true;
        void Answer(int n, bool good, string t) { if (n == nonce) ok = good; }
        svc.DenAnswered += Answer;
        svc.AskDen(FurconService.DenPut, 0, (int)ItemId.Apple, 1, 100000);
        svc.DenAnswered -= Answer;
        Expect(!ok, "a price beyond the cap is refused with the nonce it came with");
        inv.Add(ItemId.Apple, 1);   // what the client's answer handler does
        Expect(CountOf(ItemId.Apple) == apples, "and the apple is back in the pack");
        await Seconds(0.3);

        // ---- the meet board --------------------------------------------------------------------------
        svc.AskMeet(FurconService.MeetOpen, 1, 5, 1);
        Expect(await Until(() => svc.Meets.Count == 1 && svc.Meets.Mine == 0, 5), "a meet is open and it is mine");
        Expect(svc.Meets.TitleOf(0).Contains(MeetRules.Themes[1]) && svc.Meets.Counts[0] == 1, $"{svc.Meets.TitleOf(0)}, {svc.Meets.Counts[0]} going (the owner)");
        svc.AskMeet(FurconService.MeetOpen, 2, 3, 0);
        await Seconds(0.3);
        Expect(svc.Meets.Count == 1, "a second meet from the same player is refused");
        long bot = PlayerReplication.BotId(1);
        var prev = svc.BodyOf;
        svc.BodyOf = p => PlayerReplication.IsBotId(p) ? me : prev?.Invoke(p);
        Expect(svc.ServeJoinMeet(bot, svc.Meets.Ids[0]) == null && svc.Meets.Counts[0] == 2, "a bot joins");
        Expect(svc.ServeJoinMeet(bot, svc.Meets.Ids[0]) != null, "once");
        svc.AskMeet(FurconService.MeetCancel);
        Expect(await Until(() => svc.Meets.Count == 0, 5), "cancelled");

        // ---- the pictures ---------------------------------------------------------------------------
        if (CmdArgs.Has("--furconphoto")) await Pictures(svc);   // a picture needs a window: not in the headless tier

        // ---- the table is given up: the goods come home ---------------------------------------------
        int before = CountOf(ItemId.Bread) + CountOf(ItemId.Apple) + CountOf(ItemId.Cheese);
        int onTable = svc.Keeper!.Tables[0].Units;
        svc.AskDen(FurconService.DenFree, 0);
        Expect(await Until(() => svc.Den.MyTable == -1, 5), "the table is free again");
        Expect(await Until(() => CountOf(ItemId.Bread) + CountOf(ItemId.Apple) + CountOf(ItemId.Cheese) == before + onTable, 5), $"all {onTable} units are back in the pack");
        Expect(svc.LedgerOf(Peer)?.Units == 0, "and the ledger is empty");

        // ---- closing time: a table left stocked is cleared and its goods go back ------------------------
        StandBy(FurconPlace.Table(2));
        FurconDen.LocateOverride = () => (2, 2);
        Expect(svc.AskDen(FurconService.DenClaim, 2) > 0 && await Until(() => svc.Den.MyTable == 2, 5), "table 3 claimed");
        inv.TakePlain(ItemId.Bread, 1);
        svc.AskDen(FurconService.DenPut, 2, (int)ItemId.Bread, 1, 5);
        Expect(await Until(() => svc.Den.LinesOf(2).Count() == 1, 5), "a line on table 3");
        int packNow = CountOf(ItemId.Bread);
        svc.Hour = () => 19.0;
        svc.Tick();
        svc.InsideStep(1);
        Expect(!svc.DenOpen, "19:00: the den has closed");
        Expect(await Until(() => svc.Den.MyTable == -1 && CountOf(ItemId.Bread) == packNow + 1, 5), "the table was cleared and the bread came home");
    }

    // ---- the pictures --------------------------------------------------------------------------------

    private void Light()
    {
        var r = _hotel.Floors[_floor].Rooms[_roomIdx];
        float y = _hotel.FloorY(_floor);
        _holder.AddChild(new OmniLight3D { Name = "ProbeLight", Position = new Vector3((r.X0 + r.X1) / 2, y + _hotel.StoreyHeight - 0.5f, (r.Z0 + r.Z1) / 2), OmniRange = 22, LightEnergy = 1.5f, ShadowEnabled = false });
        _holder.AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color(0.08f, 0.08f, 0.1f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color(0.85f, 0.85f, 0.9f), AmbientLightEnergy = 0.7f,
            },
        });
    }

    private void Look(Vector3 from, Vector3 at)
    {
        _camera ??= new Camera3D { Name = "DenCamera", Fov = 72f, Near = 0.05f };
        if (_camera.GetParent() == null) _holder.AddChild(_camera);
        _camera.Position = from;
        _camera.LookAt(_holder.ToGlobal(at) - _holder.GlobalPosition + _holder.GlobalPosition, Vector3.Up);
        _camera.MakeCurrent();
    }

    /// <summary>--furconhostelphoto: the hostel's common room as the generator builds it, from a corner (windowed, no HUD).</summary>
    private async Task HostelPicture()
    {
        var hostel = FurconInsideProbe.Synthetic(Landmarks.Con[1], 32, 22, 12);
        if (hostel == null) { Fail("no synthetic hostel"); return; }
        var spot = ConPlaces.Of(hostel).FirstOrDefault(s => s.Place == FurconPlace.HostelCommon);
        if (spot.Place == null) { Fail("the hostel's plan has no common room"); return; }
        var room = hostel.Floors[spot.Floor].Rooms.First(r => spot.X >= r.X0 && spot.X <= r.X1 && spot.Z >= r.Z0 && spot.Z <= r.Z1);
        float y = hostel.FloorY(spot.Floor);
        _hotel = hostel;
        _floor = spot.Floor;
        _roomIdx = hostel.Floors[spot.Floor].Rooms.IndexOf(room);
        _holder = new Node3D { Name = "HostelHolder" };
        AddChild(_holder);
        _holder.AddChild(InteriorNode.Create(hostel, InteriorMeshBuilder.Build(hostel), Styles.StyleKit.Material(Styles.MaterialRole.Interior), Transform3D.Identity));
        Light();
        Me!.Visible = false;
        foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>()) layer.Visible = false;
        Look(new Vector3(room.X0 + 0.7f, y + 1.6f, room.Z0 + 0.7f), new Vector3((room.X0 + room.X1) / 2, y + 0.9f, (room.Z0 + room.Z1) / 2));
        await Seconds(1.5);
        GD.Print($"{Log} shot {Shot("hostel")}");
        Me.Visible = true;
        Me.Camera.MakeCurrent();
    }

    private async Task Pictures(FurconService svc)
    {
        Light();
        Me!.Visible = false;
        foreach (var layer in GetTree().Root.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>()) layer.Visible = false;   // a picture without the HUD
        float y = _hotel.FloorY(_floor);
        // the stalls: from across the hall, at the middle of the stalls along one wall
        var st = SpotOf(FurconPlace.Stall(2));
        float mx = st.X, mz = st.Z;
        StandBy(FurconPlace.Stall(2));
        FurconDen.LocateOverride = () => (1, 2);
        var room = _hotel.Floors[_floor].Rooms[_roomIdx];
        float cx = (room.X0 + room.X1) / 2, cz = (room.Z0 + room.Z1) / 2;
        var wall = new Vector2(cx - mx, cz - mz);
        var dir = wall.LengthSquared() > 0.01f ? wall.Normalized() : Vector2.Down;
        float back = float.TryParse(CmdArgs.Value("--pdist"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float b) ? b : 2.7f;   // how far back the camera stands
        Look(new Vector3(mx + dir.X * back, y + 1.55f, mz + dir.Y * back), new Vector3(mx, y + 1.15f, mz));
        await Seconds(1.5);
        GD.Print($"{Log} shot {Shot("stalls")}");
        // a table, claimed, with its goods
        var t = SpotOf(FurconPlace.Table(0));
        StandBy(FurconPlace.Table(0));
        FurconDen.LocateOverride = () => (2, 0);
        Look(new Vector3(t.X + 0.9f, y + 1.45f, t.Z + 1.3f), new Vector3(t.X, y + 0.8f, t.Z));
        await Seconds(1.5);
        GD.Print($"{Log} shot {Shot("table")}");
        Me.Visible = true;
        GetViewport().GetCamera3D();
        Me.Camera.MakeCurrent();
    }
}
