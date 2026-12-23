using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>One line of a player table as a client shows it.</summary>
public sealed record DenLine(int Table, int Id, ItemId Item, int Count, int Price);

/// <summary>The player tables as a peer shows them: who sits at each of the eight (0 = free), their names, every line, and the table this peer owns (-1 none).</summary>
public sealed record DenView(long[] Owners, string[] Names, DenLine[] Lines, int MyTable)
{
    public static readonly DenView Closed = new(new long[DenRules.Tables], Enumerable.Repeat("", DenRules.Tables).ToArray(), [], -1);

    public IEnumerable<DenLine> LinesOf(int table) => Lines.Where(l => l.Table == table);
}

/// <summary>
/// The dealers' den (#2342, phase 5, <c>docs/notes/occasions/festival-furcon.md</c> "Dealers and meets (phase 5)"): NPC stalls and player tables. The
/// authority (the dedicated server, offline the client) owns everything: <see cref="DenKeeper"/> (pure, tested) holds the eight tables and judges every
/// request in one synchronous step; this file feeds it the world (the den's hours from the programme, who is where from the interior plans, the festival
/// wallet and the <see cref="FurconBook"/> ledger of each peer's progress) and turns its answers into the item grants and the tells. <b>Batzen are the
/// server's</b> (a section of the progress, <see cref="FestivalInstance"/>); <b>a player's pack is the client's</b>, so the goods a seller puts on a table
/// are taken from their pack by their own client and held by the server (table and ledger) until sold or handed back, and a rejected listing is returned
/// by the seller's client, never granted by the server. Requests are one RPC (<c>AskDenRpc</c>, an op code), answers one (<c>TellDenResult</c>), the
/// tables one message a change (<c>TellDen</c>, nothing per frame).
/// </summary>
public partial class FurconService
{
    /// <summary>The ops of a den request.</summary>
    public const int DenClaim = 1, DenFree = 2, DenPut = 3, DenTake = 4, DenBuy = 5, DenBuyStall = 6, DenReprice = 7;

    private DenKeeper? _den;
    private readonly bool _denTrace = OS.GetCmdlineUserArgs().Contains("--furcondealersroom");
    private readonly Dictionary<string, List<ConSpot>> _spots = new(StringComparer.Ordinal);
    private readonly Dictionary<long, (double Window, int Count)> _denRate = [];
    private readonly HashSet<long> _denSeen = [], _denLoaded = [];
    private bool _denWasOpen;
    private int _denNonce;

    /// <summary>The number the next <see cref="AskDen"/> will carry (a caller that must remember what it sent notes it before asking: offline the answer comes back inside the call).</summary>
    public int NextDenNonce => _denNonce + 1;

    /// <summary>The player tables as this peer has them (the authority's own, or what it last told).</summary>
    public DenView Den { get; private set; } = DenView.Closed;

    /// <summary>The Batzen this peer last heard it holds (the festival wallet is the server's).</summary>
    public int DenBatzen { get; private set; }

    /// <summary>Whether the den is open as this peer knows it: a dealers' item runs on the programme.</summary>
    public bool DenOpen => DenRules.IsOpen(State.Now);

    /// <summary>Raised when <see cref="Den"/> or <see cref="DenBatzen"/> changes.</summary>
    public event Action? DenChanged;

    /// <summary>Raised when the server answered a request: the nonce, whether it worked, the words.</summary>
    public event Action<int, bool, string>? DenAnswered;

    /// <summary>Authority: purchases from tables and stalls, and the items handed (back) since start (checks).</summary>
    public int DenSold { get; private set; }

    public int DenStallSold { get; private set; }

    public int DenGranted { get; private set; }

    /// <summary>Messages received about the den (checks).</summary>
    public int DenMessages { get; private set; }

    /// <summary>Check only (<c>--furcondealersroom</c>): Batzen each peer is given the first time the den sees them, so a check has something to spend.</summary>
    public int TestBatzen { get; set; }

    /// <summary>Check only: puts Batzen in a peer's festival wallet without earning them (the real way in is <see cref="FestivalService.Award"/>, which is capped).</summary>
    public int CheckGrantBatzen(long peer, int n)
    {
        if (WalletOf(peer) is not { } w) { GD.Print($"[furcon] check Batzen: peer {peer} has no wallet yet"); return 0; }
        w.Batzen += n;
        GD.Print($"[furcon] check Batzen: peer {peer} +{n} ({w.Batzen})");
        _adventure.Touch(peer, FestivalBook.Section);
        return w.Batzen;
    }

    /// <summary>Authority: a peer's ledger of goods the den holds for them (checks).</summary>
    public FurconBook? LedgerOf(long peer) => _adventure.Progress(peer)?.Get(FurconBook.Section);

    /// <summary>Authority: the keeper (checks).</summary>
    public DenKeeper? Keeper => _den;

    private DenKeeper Keep => _den ??= new DenKeeper(new DenWorld(this));

    // ---- the world the keeper judges in ------------------------------------------------------------------

    private sealed class DenWorld(FurconService s) : IDenWorld
    {
        public bool Open => s.Running != null && s.DenOpen;

        public bool Active(long peer) => peer > 0 && s._adventure.Active(peer) && s._adventure.Progress(peer) != null;

        public bool Near(long peer, int table) => s.NearSpot(peer, FurconPlace.Table(table));

        public FestivalInstance? Wallet(long peer) => s.WalletOf(peer);

        public FurconBook? Book(long peer) => s._adventure.Progress(peer)?.Get(FurconBook.Section);
    }

    private FestivalInstance? WalletOf(long peer) =>
        Running is { } run && FestivalCatalog.Get(run.Id) is { } def && _adventure.Progress(peer) is { } p ? p.Get(FestivalBook.Section).Of(run.Instance, def.Id) : null;

    private List<ConSpot> SpotsOf(InteriorLayout l)
    {
        if (!_spots.TryGetValue(l.Key, out var list)) _spots[l.Key] = list = ConPlaces.Of(l);
        return list;
    }

    /// <summary>Whether a peer stands in the dealers' hall within <see cref="DenRules.Reach"/> of a table or stall spot (<paramref name="place"/>, <c>table-N</c> or <c>stall-N</c>).</summary>
    private bool NearSpot(long peer, string place)
    {
        if (FurconInteriors.Where(peer) is not { } at || at.Room.Type != RoomType.DealersHall) { if (_denTrace) GD.Print($"[furcon] den: peer {peer} is not in the dealers' hall ({FurconInteriors.Where(peer)?.Room.Type.ToString() ?? "nowhere"})"); return false; }
        foreach (var s in SpotsOf(at.Layout))
            if (s.Place == place && s.Floor == at.Floor)
                return new Vector2(s.X - at.Local.X, s.Z - at.Local.Z).LengthSquared() <= DenRules.Reach * DenRules.Reach;
        return false;
    }

    /// <summary>A peer's request rate: at most <see cref="DenRules.RequestsPerSecond"/> a second.</summary>
    private bool DenAllowed(long peer)
    {
        double now = GameClock.Now;
        var (window, count) = _denRate.GetValueOrDefault(peer);
        if (now - window >= 1) { _denRate[peer] = (now, 1); return true; }
        _denRate[peer] = (window, count + 1);
        return count + 1 <= DenRules.RequestsPerSecond;
    }

    // ---- the requests (authority) ------------------------------------------------------------------------

    /// <summary>
    /// Authority: one request of the den (<paramref name="op"/>: <see cref="DenClaim"/> a = table; <see cref="DenFree"/> a; <see cref="DenPut"/> a = table,
    /// b = item, c = count, d = price; <see cref="DenTake"/> a = table, b = line; <see cref="DenBuy"/> a = table, b = line, c = the price seen;
    /// <see cref="DenBuyStall"/> a = stall, b = item, c = the price seen; <see cref="DenReprice"/> a = table, b = line, c = price). Null when it worked, else
    /// the words a player reads. A refused <see cref="DenPut"/> grants nothing back: the seller's client returns the goods it took.
    /// </summary>
    public string? ServeDen(long peer, int op, int a, int b, int c, int d, out string ok)
    {
        ok = "";
        if (!Authority) return "Not here.";
        if (Running == null || !State.On) return "The convention is not on.";
        if (peer <= 0 || IsBotPeer(peer)) return "Only a visitor trades.";
        if (!DenAllowed(peer)) return "Slow down.";
        if (!_adventure.Active(peer) || _adventure.Progress(peer) is null) return "No adventuring now.";
        var keeper = Keep;
        string? why;
        long other = 0;
        switch (op)
        {
            case DenClaim:
                why = keeper.Claim(peer, NameFor(peer), a);
                if (why == null) ok = $"Table {a + 1} is yours: stand at it, hold an item and press the button to put it on.";
                break;
            case DenFree:
                why = keeper.Free(peer, a);
                if (why == null) ok = "You gave the table up; your goods are back in your pack.";
                break;
            case DenPut:
                why = keeper.Put(peer, a, Enum.IsDefined(typeof(ItemId), b) ? (ItemId)b : ItemId.None, c, d, out _);
                if (why == null) ok = $"On the table: {ItemDefs.Get((ItemId)b)?.Name} x{c} at {d} Batzen each.";
                break;
            case DenTake:
                why = keeper.Take(peer, a, b);
                if (why == null) ok = "Taken back.";
                break;
            case DenReprice:
                why = keeper.Reprice(peer, a, b, c);
                if (why == null) ok = $"The price is {c} Batzen now.";
                break;
            case DenBuy:
                other = DenIsTable(a) ? keeper.Tables[a].Owner : 0;
                why = keeper.Buy(peer, a, b, c, 1, out var sale);
                if (why == null)
                {
                    DenSold++;
                    GD.Print($"[furcon] den: peer {peer} bought {sale.Count} {sale.Item} from peer {sale.Seller} for {sale.Total} Batzen");
                    string name = ItemDefs.Get(sale.Item)?.Name ?? "goods";
                    ok = $"{name}: -{sale.Total} Batzen";
                    Say(sale.Seller, $"{NameFor(peer)} bought {name} from your table: +{sale.Total} Batzen.");
                }
                break;
            case DenBuyStall:
                why = BuyFromStall(peer, a, b, c, out ok);
                break;
            default:
                why = "Unknown request.";
                break;
        }
        DrainDen(why == null ? peer : 0, why == null ? other : 0);
        if (why == null) SendDen();
        return why;
    }

    private static bool DenIsTable(int table) => DenRules.IsTable(table);

    private string NameFor(long peer) => _adventure.NameOf?.Invoke(peer) is { Length: > 0 } n ? n : $"Guest {peer}";

    private string? BuyFromStall(long peer, int stall, int item, int seen, out string ok)
    {
        ok = "";
        if (!DenOpen) return "The dealers' den is closed.";
        if (!DenRules.IsTable(stall)) return "There is no such stall.";
        if (!NearSpot(peer, FurconPlace.Stall(stall))) return "Go to the stall first.";
        if (WalletOf(peer) is not { } wallet || Running is not { } run) return "No adventuring now.";
        var id = Enum.IsDefined(typeof(ItemId), item) ? (ItemId)item : ItemId.None;
        if (!DenRules.BuyFromStall(wallet, stall, id, seen, State.Halloween, out int paid, out string why)) return why;
        _adventure.Touch(peer, FestivalBook.Section);
        _adventure.Grant(peer, new UnitSport.Adventure.Item(id, 1), "furcon:dealer");
        DenStallSold++;
        string name = ItemDefs.Get(id)?.Name ?? "goods";
        GD.Print($"[furcon] den: peer {peer} bought a {name} from stall {stall + 1} for {paid} Batzen ({wallet.Batzen} left)");
        ok = $"{name}: -{paid} Batzen";
        return null;
    }

    /// <summary>Hands out what the keeper decided (the items go through the server's own grant) and saves what changed.</summary>
    private void DrainDen(long a, long b)
    {
        var keeper = Keep;
        foreach (var g in keeper.Out)
        {
            _adventure.Grant(g.Peer, new UnitSport.Adventure.Item(g.Item, g.Count), "furcon:" + g.Why);
            DenGranted += g.Count;
            _adventure.Touch(g.Peer, FurconBook.Section);
        }
        keeper.Out.Clear();
        foreach (long p in new[] { a, b })
        {
            if (p <= 0) continue;
            _adventure.Touch(p, FurconBook.Section);
            _adventure.Touch(p, FestivalBook.Section);
        }
    }

    /// <summary>Bots take no part in a trade (they hold no Batzen), but one may stand at a stall: true when it is open and the bot is at that stall.</summary>
    public bool ServeBrowse(long peer, int stall) => Authority && DenOpen && DenRules.IsTable(stall) && NearSpot(peer, FurconPlace.Stall(stall));

    // ---- the tick (authority) ----------------------------------------------------------------------------

    /// <summary>Authority: once a second: the den closing or an owner leaving clears the tables (goods go back to an owner who is here, else stay on their ledger), a player who just loaded is handed what the den held for them.</summary>
    private void DenStep()
    {
        if (!Authority) return;
        var keeper = Keep;
        bool changed = false;
        // a peer's progress is new here (a join, a reconnect, or the first look offline): what the den still holds for them goes back, unless it is on a live table of the same identity
        var present = new List<long>();
        foreach (long peer in _adventure.Peers.ToArray())
        {
            if (peer <= 0 || !_adventure.Active(peer) || _adventure.Progress(peer) is null) continue;
            if (_networked && !_denLoaded.Contains(peer)) continue;   // a joining peer's progress is provisional until its identity is loaded
            present.Add(peer);
            if (!_denSeen.Add(peer)) continue;
            if (TestBatzen > 0) CheckGrantBatzen(peer, TestBatzen);
            string? key = _adventure.KeyOf(peer);
            bool onLiveTable = keeper.Tables.Any(t => t.Claimed && t.Owner != peer && key != null && _adventure.KeyOf(t.Owner) == key);
            if (!onLiveTable) keeper.ReturnHeld(peer);
            DrainDen(0, 0);
            if (_networked) { SendDenTo(peer); SendMeetsTo(peer); }
            changed = true;
        }
        _denSeen.RemoveWhere(p => !present.Contains(p));
        _denLoaded.RemoveWhere(p => !_adventure.Active(p));
        bool open = Running != null && DenOpen;
        if (keeper.Sweep()) changed = true;
        if (keeper.Out.Count > 0) { DrainDen(0, 0); changed = true; }
        if (open != _denWasOpen) { _denWasOpen = open; changed = true; GD.Print($"[furcon] the dealers' den {(open ? "opens" : "closes")}"); }
        bool meets = _meets.Expire(GameClock.Now);
        if (Running == null) meets |= _meets.Clear();
        meets |= MeetsPeerCheck();
        if (meets) SendMeets();
        if (changed) SendDen();
    }

    // ---- the tells ---------------------------------------------------------------------------------------

    private DenView DenViewFor(long peer)
    {
        var keeper = Keep;
        var lines = new List<DenLine>();
        for (int t = 0; t < keeper.Tables.Length; t++)
            foreach (var l in keeper.Tables[t].Listings) lines.Add(new DenLine(t, l.Id, l.Item, l.Count, l.Price));
        return new DenView(keeper.Tables.Select(t => t.Owner).ToArray(), keeper.Tables.Select(t => t.OwnerName).ToArray(), lines.ToArray(), keeper.TableOf(peer));
    }

    private void SendDen()
    {
        if (!_networked)
        {
            ApplyDen(DenViewFor(AdventureService.LocalPeer), WalletOf(AdventureService.LocalPeer)?.Batzen ?? 0);
            return;
        }
        if (Multiplayer.MultiplayerPeer == null) return;
        foreach (long peer in _adventure.Peers) SendDenTo(peer);
    }

    private void SendDenTo(long peer)
    {
        if (!_networked || peer <= 0 || Multiplayer.MultiplayerPeer == null || !Multiplayer.GetPeers().Contains((int)peer)) return;
        var v = DenViewFor(peer);
        RpcId(peer, MethodName.TellDen, v.Owners, v.Names, v.Lines.Select(l => l.Table).ToArray(), v.Lines.Select(l => l.Id).ToArray(),
            v.Lines.Select(l => (int)l.Item).ToArray(), v.Lines.Select(l => l.Count).ToArray(), v.Lines.Select(l => l.Price).ToArray(), v.MyTable, WalletOf(peer)?.Batzen ?? 0);
        Sent++;
    }

    private void ApplyDen(DenView v, int batzen)
    {
        Den = v;
        DenBatzen = batzen;
        DenMessages++;
        DenChanged?.Invoke();
    }

    /// <summary>Server → client: the tables moved (a claim, a line, a sale, the den closing) or this peer loaded; with this peer's table and Batzen.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellDen(long[] owners, string[] names, int[] lineTable, int[] lineId, int[] lineItem, int[] lineCount, int[] linePrice, int myTable, int batzen)
    {
        int n = lineTable.Length;
        if (owners.Length != DenRules.Tables || names.Length != DenRules.Tables || n > DenRules.Tables * DenRules.MaxListings
            || lineId.Length != n || lineItem.Length != n || lineCount.Length != n || linePrice.Length != n || names.Any(s => s.Length > 40)) return;
        var lines = new DenLine[n];
        for (int i = 0; i < n; i++)
        {
            if (!DenRules.IsTable(lineTable[i]) || !Enum.IsDefined(typeof(ItemId), lineItem[i])) return;
            lines[i] = new DenLine(lineTable[i], lineId[i], (ItemId)lineItem[i], lineCount[i], linePrice[i]);
        }
        ApplyDen(new DenView(owners, names, lines, myTable), Math.Max(0, batzen));
    }

    /// <summary>Server → client: the answer to one request: the nonce it came with, whether it worked, the words, and the Batzen this peer holds now.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellDenResult(int nonce, bool ok, string text, int batzen)
    {
        if (text.Length > 200) return;
        DenBatzen = Math.Max(0, batzen);
        DenMessages++;
        DenAnswered?.Invoke(nonce, ok, text);
        DenChanged?.Invoke();
    }

    // ---- the owner's request -----------------------------------------------------------------------------

    /// <summary>
    /// Client: asks the den for <paramref name="op"/> (see <see cref="ServeDen"/>). Returns the request's number: the answer (<see cref="DenAnswered"/>)
    /// carries it, so a refused listing is told apart and its goods go back to the seller's pack.
    /// </summary>
    public int AskDen(int op, int a = 0, int b = 0, int c = 0, int d = 0)
    {
        int nonce = ++_denNonce;
        if (Authority)
        {
            string? why = ServeDen(AdventureService.LocalPeer, op, a, b, c, d, out string ok);
            DenReply(AdventureService.LocalPeer, nonce, why == null, why ?? ok);
        }
        else RpcId(1, MethodName.AskDenRpc, op, a, b, c, d, nonce);
        return nonce;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskDenRpc(int op, int a, int b, int c, int d, int nonce)
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        string? why = ServeDen(peer, op, a, b, c, d, out string ok);
        DenReply(peer, nonce, why == null, why ?? ok);
    }

    private void DenReply(long peer, int nonce, bool ok, string text)
    {
        int batzen = WalletOf(peer)?.Batzen ?? 0;
        if (_networked && peer > 0 && Multiplayer.MultiplayerPeer != null && Multiplayer.GetPeers().Contains((int)peer)) RpcId(peer, MethodName.TellDenResult, nonce, ok, text, batzen);
        else if (!_networked && peer == AdventureService.LocalPeer) TellDenResult(nonce, ok, text, batzen);
    }
}
