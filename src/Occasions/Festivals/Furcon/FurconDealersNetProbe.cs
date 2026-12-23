using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcondealersnet A|B</c> with <c>--connect</c> (driven by <c>tools/furcondealersnetcheck.sh</c>, #2342 phase 5): a server on the flat fixture with
/// <c>--furcondealersroom</c> (<see cref="InstallRoom"/>: the dedicated server has no interior manager, so a synthetic hotel's dealers' hall stands round the
/// world's origin: a peer at world (x, z) is at table 1's plan point plus (x, z), and outside the hall it is nowhere; every peer starts with
/// <see cref="FurconService.TestBatzen"/> Batzen). <b>A sells, B buys</b>: A claims table 1 and lists bread; B sees the line; B's buy at a stale price is refused
/// and nothing moves; A reprices; B buys at the new price, both wallets and both packs agree on both peers; a second buy takes the last one; a third finds
/// the line gone; A cannot buy from A; B buys a shirt at a stall; the meet board: A opens, B sees and joins, A sees B going.
/// </summary>
public partial class FurconDealersNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furcondealersnet");

    private const int StartBatzen = 100;

    private InteriorLayout _hotel = null!;
    private List<ConSpot> _spots = [];

    public FurconDealersNetProbe(ItemController items) : base(items, "furcondealersnet", "FD") { }
    public FurconDealersNetProbe() : this(null!) { }

    private static (InteriorLayout Hotel, List<ConSpot> Spots, int Floor, int Room)? Plan()
    {
        var hotel = FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21);
        if (hotel == null) return null;
        var spots = ConPlaces.Of(hotel);
        var hall = spots.FirstOrDefault(s => s.Place == FurconPlace.DealersHall);
        if (hall.Place == null) return null;
        return (hotel, spots, hall.Floor, hotel.Floors[hall.Floor].Rooms.FindIndex(r => r.Type == RoomType.DealersHall));
    }

    /// <summary>Server (<c>--furcondealersroom</c>): every peer stands in the hall at its world offset from table 1, or nowhere outside the hall.</summary>
    public static void InstallRoom(FurconService svc)
    {
        if (Plan() is not { } p) { GD.PushWarning("[furcondealers] no synthetic dealers' hall"); return; }
        var (hotel, spots, floor, room) = p;
        var t1 = spots.First(s => s.Place == FurconPlace.Table(0));
        var r = hotel.Floors[floor].Rooms[room];
        FurconInteriors.Override = peer =>
        {
            if (svc.BodyOf?.Invoke(peer) is not { } b || !GodotObject.IsInstanceValid(b)) return null;
            float x = b.GlobalPosition.X + t1.X, z = b.GlobalPosition.Z + t1.Z;
            return r.Holds(x, z) ? new InsideAt(hotel, floor, room, new Vector3(x, hotel.FloorY(floor) + 0.9f, z)) : null;
        };
        svc.TestBatzen = StartBatzen;
        GD.Print($"[furcondealers] the server's dealers' hall stands round the origin (table 1 at plan {t1.X:F1}, {t1.Z:F1})");
    }

    private void StandAtWorld(float x, float z)
    {
        float ground = Me!.GlobalPosition.Y;
        Me.GlobalPosition = new Vector3(x, ground + 0.3f, z);
        Me.Velocity = Vector3.Zero;
    }

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        try
        {
            if (Plan() is not { } p) { Fail("no synthetic dealers' hall"); return; }
            _hotel = p.Hotel;
            _spots = p.Spots;
            if (_role == "A") await Seller();
            else await Buyer();
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        await Finish(1.5);
    }

    private ConSpot SpotOf(string place) => _spots.First(s => s.Place == place);

    private (float X, float Z) WorldOf(string place)
    {
        var t1 = SpotOf(FurconPlace.Table(0));
        var s = SpotOf(place);
        return (s.X - t1.X, s.Z - t1.Z);
    }

    private async Task Seller()
    {
        var svc = FurconService.Instance!;
        var inv = _items.Inventory;
        Expect(await Until(() => svc.DenOpen && svc.State.On, 90), "the dealers' den is open (day 2, 15:00)");
        Expect(await Until(() => svc.DenBatzen == StartBatzen, 40), $"the server gave the check Batzen ({svc.DenBatzen})");
        StandAtWorld(-0.8f, 0);
        inv.Add(ItemId.Bread, 5);
        // answered once B is heard: chat is not told again to one who joins later, and B may join after this one is ready
        Expect(await Heard("B", "ready", 120), "both are in the hall");
        Say("ready");
        // claim table 1; B is told
        svc.AskDen(FurconService.DenClaim, 0);
        Expect(await Until(() => svc.Den.MyTable == 0, 20), "table 1 claimed");
        // list 2 bread at 10: the pack gives them first, as the client does
        int nonce = svc.NextDenNonce;
        Expect(inv.TakePlain(ItemId.Bread, 2) == 2, "two bread taken for the listing");
        svc.AskDen(FurconService.DenPut, 0, (int)ItemId.Bread, 2, 10);
        Expect(await Until(() => svc.Den.LinesOf(0).Any(l => l.Count == 2 && l.Price == 10), 20), "the line is on the table");
        _ = nonce;
        Say("listed");
        // a second player cannot take the table; the owner cannot buy from it
        int id = svc.Den.LinesOf(0).First().Id;
        var own = new TaskCompletionSource<(bool, string)>();
        void Answer(int n, bool ok, string t) => own.TrySetResult((ok, t));
        svc.DenAnswered += Answer;
        svc.AskDen(FurconService.DenBuy, 0, id, 10);
        var (ownOk, ownText) = await own.Task.WaitAsync(TimeSpan.FromSeconds(20));
        svc.DenAnswered -= Answer;
        Expect(!ownOk && ownText.Contains("own"), $"A cannot buy from A ({ownText})");
        // B tries a stale price, then A reprices to 12
        Expect(await Heard("B", "stale refused", 60), "B's stale-price buy was refused");
        svc.AskDen(FurconService.DenReprice, 0, id, 12);
        Expect(await Until(() => svc.Den.LinesOf(0).Any(l => l.Price == 12), 20), "the price is 12");
        Say("repriced");
        // B buys one at 12: A gets 12
        Expect(await Until(() => svc.DenBatzen == StartBatzen + 12, 60), $"A was paid 12 ({svc.DenBatzen})");
        Expect(await Until(() => svc.Den.LinesOf(0).Any(l => l.Count == 1), 20), "one bread left on the table");
        Say("sold one");
        Expect(await Until(() => svc.DenBatzen == StartBatzen + 24 && !svc.Den.LinesOf(0).Any(), 60), $"the last one sold ({svc.DenBatzen}, {svc.Den.LinesOf(0).Count()} lines)");
        Expect(CountOf(ItemId.Bread) == 3, $"A holds the three it kept ({CountOf(ItemId.Bread)})");
        Say($"wallet {svc.DenBatzen}");
        // the meet board
        Expect(await Heard("B", "stall bought", 60), "B bought from a stall");
        svc.AskMeet(FurconService.MeetOpen, 0, 5, 0);
        Expect(await Until(() => svc.Meets.Count == 1 && svc.Meets.Mine == 0, 20), "A's meet is on the board");
        Say("meet open");
        Expect(await Until(() => svc.Meets.Count >= 1 && svc.Meets.Counts[0] == 2, 60), "B joined it: two going");
        Say("meet seen");
        Expect(await Heard("B", "meet done", 60), "B is done with the board");
        svc.AskDen(FurconService.DenFree, 0);
        Expect(await Until(() => svc.Den.MyTable == -1, 20), "table given up");
    }

    private async Task Buyer()
    {
        var svc = FurconService.Instance!;
        Expect(await Until(() => svc.DenOpen && svc.State.On, 90), "the dealers' den is open (day 2, 15:00)");
        Expect(await Until(() => svc.DenBatzen == StartBatzen, 40), $"the server gave the check Batzen ({svc.DenBatzen})");
        StandAtWorld(0.8f, 0);
        Say("ready");
        Expect(await Heard("A", "ready", 120), "both are in the hall");
        Expect(await Heard("A", "listed", 60), "A listed bread");
        Expect(await Until(() => svc.Den.Owners[0] != 0 && svc.Den.LinesOf(0).Any(), 20), "the table and its line are seen here");
        var line = svc.Den.LinesOf(0).First();
        Expect(line.Item == ItemId.Bread && line.Count == 2 && line.Price == 10 && svc.Den.Names[0].Length > 0, $"{svc.Den.Names[0]}'s table: {line.Count} x {line.Item} at {line.Price}");
        // a price that is not the table's: refused, nothing moves
        var stale = await Ask(svc, FurconService.DenBuy, 0, line.Id, 9);
        Expect(!stale.Ok, $"a buy at a price that is not the table's is refused ({stale.Text})");
        Expect(svc.DenBatzen == StartBatzen && CountOf(ItemId.Bread) == 0, "no Batzen and no bread moved");
        Say("stale refused");
        Expect(await Heard("A", "repriced", 60), "A repriced");
        Expect(await Until(() => svc.Den.LinesOf(0).Any(l => l.Price == 12), 20), "the new price is seen here");
        // the price seen before the change is stale now
        var old = await Ask(svc, FurconService.DenBuy, 0, line.Id, 10);
        Expect(!old.Ok && old.Text.Contains("12"), $"the old price is refused and the new one named ({old.Text})");
        var ok1 = await Ask(svc, FurconService.DenBuy, 0, line.Id, 12);
        Expect(ok1.Ok, $"the buy at 12 works ({ok1.Text})");
        Expect(await Until(() => svc.DenBatzen == StartBatzen - 12 && CountOf(ItemId.Bread) == 1, 20), $"12 Batzen gone, a bread in the pack ({svc.DenBatzen}, {CountOf(ItemId.Bread)})");
        Expect(await Heard("A", "sold one", 60), "A saw its sale");
        var ok2 = await Ask(svc, FurconService.DenBuy, 0, line.Id, 12);
        Expect(ok2.Ok, $"the second buy takes the last one ({ok2.Text})");
        var third = await Ask(svc, FurconService.DenBuy, 0, line.Id, 12);
        Expect(!third.Ok, $"a third buy finds nothing ({third.Text})");
        Expect(await Until(() => svc.DenBatzen == StartBatzen - 24 && CountOf(ItemId.Bread) == 2, 20), $"the wallet and pack: {svc.DenBatzen}, {CountOf(ItemId.Bread)} bread");
        Expect(await Heard("A", $"wallet {StartBatzen + 24}", 60), "A's wallet is 124: no Batzen were made or lost");
        // a stall: a shirt for 30, at the stall only
        var far = await Ask(svc, FurconService.DenBuyStall, 0, (int)ItemId.ConShirt, 30);
        Expect(!far.Ok, $"a shirt is not bought from the table ({far.Text})");
        var (sx, sz) = WorldOf(FurconPlace.Stall(0));
        var sp = SpotOf(FurconPlace.Stall(0));
        var room = _hotel.Floors[sp.Floor].Rooms.First(r => r.Type == RoomType.DealersHall);
        // a metre towards the hall's middle: the stall stands against a wall
        float dx = (room.X0 + room.X1) / 2 - sp.X, dz = (room.Z0 + room.Z1) / 2 - sp.Z, len = Mathf.Max(0.01f, Mathf.Sqrt(dx * dx + dz * dz));
        StandAtWorld(sx + dx / len, sz + dz / len);
        await Seconds(2.0);
        var shirt = await Ask(svc, FurconService.DenBuyStall, 0, (int)ItemId.ConShirt, 30);
        Expect(shirt.Ok, $"the shirt is bought at the stall ({shirt.Text})");
        Expect(await Until(() => svc.DenBatzen == StartBatzen - 24 - 30 && CountOf(ItemId.ConShirt) == 1, 20), $"{svc.DenBatzen} Batzen left, a shirt in the pack");
        Say("stall bought");
        // the meet board
        Expect(await Heard("A", "meet open", 60), "A opened a meet");
        Expect(await Until(() => svc.Meets.Count == 1, 20), "the meet is on this board too");
        Expect(svc.Meets.Mine == -1 && svc.Meets.TitleOf(0).Contains(MeetRules.Themes[0]), $"it is not mine: {svc.Meets.TitleOf(0)}");
        svc.AskMeet(FurconService.MeetJoin, svc.Meets.Ids[0]);
        Expect(await Until(() => svc.Meets.Count == 1 && svc.Meets.Joined(0) && svc.Meets.Counts[0] == 2, 20), "joined");
        svc.AskMeet(FurconService.MeetJoin, svc.Meets.Ids[0]);
        await Seconds(1);
        Expect(svc.Meets.Counts[0] == 2, "joining twice counts once");
        Expect(await Heard("A", "meet seen", 60), "A saw B join");
        Say("meet done");
    }

    private async Task<(bool Ok, string Text)> Ask(FurconService svc, int op, int a, int b, int c)
    {
        var done = new TaskCompletionSource<(bool, string)>();
        int nonce = svc.NextDenNonce;
        void Answer(int n, bool ok, string t) { if (n == nonce) done.TrySetResult((ok, t)); }
        svc.DenAnswered += Answer;
        svc.AskDen(op, a, b, c);
        try { return await done.Task.WaitAsync(TimeSpan.FromSeconds(20)); }
        catch (TimeoutException) { return (false, "no answer"); }
        finally { svc.DenAnswered -= Answer; }
    }
}
