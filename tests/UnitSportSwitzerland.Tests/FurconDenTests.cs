using System.Text.Json.Nodes;
using UnitSport.Items;
using UnitSport.Occasions.Festivals;
using UnitSport.Occasions.Festivals.Furcon;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The furry convention's dealers' den and meet board (#2342, phase 5): the NPC stalls' goods and prices, and the player tables' rules, which move Batzen
/// and goods and so must never create or lose either (a conservation property over thousands of random requests), the stale price, the double buy,
/// the overflow, the den closing, an owner leaving, a restart; and the meet board's caps and fixed lists. Pure rules; the wire, the room and the
/// pictures are <c>--furcondealers</c> and <c>tools/furcondealersnetcheck.sh</c>.
/// </summary>
public class FurconDenTests
{
    private sealed class World : IDenWorld
    {
        public bool Open { get; set; } = true;
        public HashSet<long> ActivePeers { get; } = [];
        public HashSet<(long, int)> Away { get; } = [];
        public Dictionary<long, FestivalInstance> Wallets { get; } = [];
        public Dictionary<long, FurconBook> Books { get; } = [];

        public bool Active(long peer) => ActivePeers.Contains(peer);
        public bool Near(long peer, int table) => !Away.Contains((peer, table));
        public FestivalInstance? Wallet(long peer) => Active(peer) ? Wallets.GetValueOrDefault(peer) : null;
        public FurconBook? Book(long peer) => Active(peer) ? Books.GetValueOrDefault(peer) : null;

        public long Join(long peer, int batzen = 100)
        {
            ActivePeers.Add(peer);
            Wallets.TryAdd(peer, new FestivalInstance { Festival = "furcon", Batzen = batzen });
            Books.TryAdd(peer, new FurconBook());
            return peer;
        }

        public int Batzen => Wallets.Values.Sum(w => w.Batzen);
    }

    private static (World W, DenKeeper K) Den(params long[] peers)
    {
        var w = new World();
        foreach (long p in peers) w.Join(p);
        return (w, new DenKeeper(w));
    }

    // ---- the NPC stalls ----------------------------------------------------------------------------------

    [Fact]
    public void The_halloween_shirt_is_sold_only_in_the_halloween_edition_and_a_stall_without_a_dealer_sells_nothing()
    {
        Assert.Contains(DenGoods.Sold(4, halloween: true), w => w.Item == ItemId.HalloweenShirt);
        Assert.Empty(DenGoods.Sold(4, halloween: false));
        Assert.Contains(DenGoods.Sold(0, halloween: false), w => w.Item == ItemId.ConShirt);
        Assert.Empty(DenGoods.Sold(7, halloween: true));
        Assert.Empty(DenGoods.Sold(-1, halloween: true));
        Assert.All(DenGoods.Stalls.SelectMany(s => s.Wares), w => Assert.InRange(w.Price, DenRules.MinPrice, DenRules.MaxPrice));
    }

    [Fact]
    public void A_stall_takes_exactly_the_price_and_changes_nothing_when_it_refuses()
    {
        var wallet = new FestivalInstance { Batzen = 100 };
        Assert.True(DenRules.BuyFromStall(wallet, 0, ItemId.ConShirt, 30, false, out int paid, out _));
        Assert.Equal(30, paid);
        Assert.Equal(70, wallet.Batzen);
        Assert.False(DenRules.BuyFromStall(wallet, 0, ItemId.ConShirt, 29, false, out _, out string stale));   // the price seen is not the price
        Assert.Contains("30", stale);
        Assert.False(DenRules.BuyFromStall(wallet, 0, ItemId.ConBadge, 6, false, out _, out _));   // not that dealer's ware
        Assert.False(DenRules.BuyFromStall(wallet, 4, ItemId.HalloweenShirt, 30, false, out _, out _));   // out of season
        Assert.False(DenRules.BuyFromStall(wallet, 6, ItemId.ConShirt, 30, false, out _, out _));   // no dealer
        Assert.False(DenRules.BuyFromStall(wallet, 0, ItemId.ConShirt, -30, true, out _, out _));
        Assert.Equal(70, wallet.Batzen);
        wallet.Batzen = 29;
        Assert.False(DenRules.BuyFromStall(wallet, 0, ItemId.ConShirt, 30, false, out _, out string poor));
        Assert.Contains("29", poor);
        Assert.Equal(29, wallet.Batzen);
    }

    [Fact]
    public void The_den_is_open_in_a_dealers_item_only()
    {
        var items = FurconProgramme.Items;
        Assert.True(DenRules.IsOpen(items.Where(i => i.Activity == FurconActivity.Dealers)));
        Assert.False(DenRules.IsOpen(items.Where(i => i.Activity != FurconActivity.Dealers)));
        Assert.False(DenRules.IsOpen([]));
    }

    // ---- claiming and listing -----------------------------------------------------------------------------

    [Fact]
    public void A_table_is_claimed_by_one_visitor_who_is_near_and_each_has_one()
    {
        var (w, k) = Den(1, 2);
        Assert.Null(k.Claim(1, "Mira", 3));
        Assert.Equal(3, k.TableOf(1));
        Assert.NotNull(k.Claim(2, "Nico", 3));   // taken
        Assert.NotNull(k.Claim(1, "Mira", 4));   // one each
        w.Away.Add((2, 5));
        Assert.NotNull(k.Claim(2, "Nico", 5));   // not at it
        Assert.NotNull(k.Claim(2, "Nico", 8));   // no such table
        Assert.NotNull(k.Claim(2, "Nico", -1));
        Assert.NotNull(k.Claim(-4, "Bot", 6));   // a bot never runs a table
        Assert.NotNull(k.Claim(9, "Nobody", 6));   // not adventuring
        w.Open = false;
        Assert.NotNull(k.Claim(2, "Nico", 6));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-500)]
    [InlineData(501)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void A_price_outside_the_range_never_goes_on_a_table(int price)
    {
        var (w, k) = Den(1);
        k.Claim(1, "Mira", 0);
        Assert.NotNull(k.Put(1, 0, ItemId.Bread, 1, price, out _));
        Assert.Empty(k.Tables[0].Listings);
        Assert.Equal(0, w.Books[1].Units);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void A_count_outside_the_range_never_goes_on_a_table(int count)
    {
        var (w, k) = Den(1);
        k.Claim(1, "Mira", 0);
        Assert.NotNull(k.Put(1, 0, ItemId.Bread, count, 5, out _));
        Assert.Equal(0, w.Books[1].Units);
    }

    [Fact]
    public void Only_sellable_things_go_on_a_table_and_only_on_your_own_table_while_you_stand_at_it()
    {
        var (w, k) = Den(1, 2);
        k.Claim(1, "Mira", 0);
        Assert.NotNull(k.Put(1, 0, ItemId.Francs, 1, 5, out _));
        Assert.NotNull(k.Put(1, 0, ItemId.None, 1, 5, out _));
        Assert.NotNull(k.Put(1, 0, (ItemId)999999, 1, 5, out _));
        Assert.NotNull(k.Put(2, 0, ItemId.Bread, 1, 5, out _));   // not their table
        Assert.NotNull(k.Put(1, 1, ItemId.Bread, 1, 5, out _));   // not theirs
        w.Away.Add((1, 0));
        Assert.NotNull(k.Put(1, 0, ItemId.Bread, 1, 5, out _));
        w.Away.Clear();
        w.Open = false;
        Assert.NotNull(k.Put(1, 0, ItemId.Bread, 1, 5, out _));
        Assert.Equal(0, w.Books[1].Units);
    }

    [Fact]
    public void A_table_holds_six_lines_and_the_same_item_at_the_same_price_adds_to_one_line_up_to_twenty()
    {
        var (w, k) = Den(1);
        k.Claim(1, "Mira", 0);
        Assert.Null(k.Put(1, 0, ItemId.Bread, 15, 3, out int a));
        Assert.Null(k.Put(1, 0, ItemId.Bread, 5, 3, out int b));
        Assert.Equal(a, b);   // merged: 20
        Assert.Null(k.Put(1, 0, ItemId.Bread, 1, 3, out int c));
        Assert.NotEqual(a, c);   // the first is full
        for (int i = 0; i < 4; i++) Assert.Null(k.Put(1, 0, ItemId.Apple, 1, 1 + i, out _));
        Assert.Equal(6, k.Tables[0].Listings.Count);
        Assert.NotNull(k.Put(1, 0, ItemId.Cheese, 1, 9, out _));
        Assert.Equal(k.Tables[0].Units, w.Books[1].Units);
    }

    // ---- buying ------------------------------------------------------------------------------------------

    private static (World W, DenKeeper K, int Line) Stocked(int count = 3, int price = 10)
    {
        var (w, k) = Den(1, 2, 3);
        k.Claim(1, "Mira", 2);
        k.Put(1, 2, ItemId.Bread, count, price, out int line);
        return (w, k, line);
    }

    [Fact]
    public void A_purchase_moves_the_batzen_and_the_goods_once_and_creates_nothing()
    {
        var (w, k, line) = Stocked();
        int before = w.Batzen;
        Assert.Null(k.Buy(2, 2, line, 10, 1, out var sale));
        Assert.Equal(new DenSale(2, 1, ItemId.Bread, 1, 10), sale);
        Assert.Equal(90, w.Wallets[2].Batzen);
        Assert.Equal(110, w.Wallets[1].Batzen);
        Assert.Equal(before, w.Batzen);
        Assert.Equal(2, k.Tables[2].Units);
        Assert.Equal(2, w.Books[1].Units);   // the ledger follows the table
        var grant = Assert.Single(k.Out);
        Assert.Equal(new DenGrant(2, ItemId.Bread, 1, "bought"), grant);
    }

    [Fact]
    public void The_price_the_buyer_saw_must_be_the_price_now()
    {
        var (w, k, line) = Stocked();
        Assert.Null(k.Reprice(1, 2, line, 25));
        Assert.Contains("25", k.Buy(2, 2, line, 10, 1, out _));   // saw 10, it is 25
        Assert.Equal(100, w.Wallets[2].Batzen);
        Assert.Empty(k.Out);
        Assert.Null(k.Buy(2, 2, line, 25, 1, out _));
        Assert.Equal(75, w.Wallets[2].Batzen);
        // a line taken back and put again is another line: the old id is gone
        k.Out.Clear();
        Assert.Null(k.Take(1, 2, line));
        k.Put(1, 2, ItemId.Bread, 1, 10, out int again);
        Assert.NotEqual(line, again);
        Assert.NotNull(k.Buy(3, 2, line, 10, 1, out _));
    }

    [Fact]
    public void Two_buyers_for_the_last_one_leave_one_sale()
    {
        var (w, k, line) = Stocked(count: 1);
        Assert.Null(k.Buy(2, 2, line, 10, 1, out _));
        Assert.NotNull(k.Buy(3, 2, line, 10, 1, out _));   // gone
        Assert.Equal(100, w.Wallets[3].Batzen);
        Assert.Equal(110, w.Wallets[1].Batzen);
        Assert.Empty(k.Tables[2].Listings);
        Assert.Equal(0, w.Books[1].Units);
        Assert.Single(k.Sales);
    }

    [Fact]
    public void A_double_buy_of_one_unit_by_the_same_buyer_is_one_sale()
    {
        var (w, k, line) = Stocked(count: 1);
        Assert.Null(k.Buy(2, 2, line, 10, 1, out _));
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));
        Assert.Equal(90, w.Wallets[2].Batzen);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(21)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void A_silly_quantity_buys_nothing(int qty)
    {
        var (w, k, line) = Stocked();
        Assert.NotNull(k.Buy(2, 2, line, 10, qty, out _));
        Assert.Equal(100, w.Wallets[2].Batzen);
        Assert.Equal(3, k.Tables[2].Units);
    }

    [Fact]
    public void A_buyer_cannot_buy_from_themselves_without_batzen_or_beyond_the_stock_and_the_den_must_be_open()
    {
        var (w, k, line) = Stocked();
        Assert.NotNull(k.Buy(1, 2, line, 10, 1, out _));   // your own table
        w.Wallets[2].Batzen = 9;
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));   // too poor
        Assert.Equal(9, w.Wallets[2].Batzen);
        w.Wallets[2].Batzen = 1000;
        Assert.NotNull(k.Buy(2, 2, line, 10, 4, out _));   // only 3 there
        w.Away.Add((2, 2));
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));   // not at the table
        w.Away.Clear();
        w.Open = false;
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));   // closed
        w.Open = true;
        w.ActivePeers.Remove(1);
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));   // the seller disconnected
        Assert.NotNull(k.Buy(2, 5, 1, 10, 1, out _));   // no one at that table
        Assert.NotNull(k.Buy(2, 99, 1, 10, 1, out _));
        Assert.NotNull(k.Buy(0, 2, line, 10, 1, out _));
        Assert.Equal(1000, w.Wallets[2].Batzen);
        Assert.Empty(k.Sales);
    }

    [Fact]
    public void A_seller_who_cannot_hold_the_money_never_gets_it_and_the_buyer_keeps_theirs()
    {
        var (w, k, line) = Stocked();
        w.Wallets[1].Batzen = int.MaxValue - 5;
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));
        Assert.Equal(int.MaxValue - 5, w.Wallets[1].Batzen);
        Assert.Equal(100, w.Wallets[2].Batzen);
        w.Wallets[1].Batzen = int.MaxValue - 10;   // exactly fits
        Assert.Null(k.Buy(2, 2, line, 10, 1, out _));
        Assert.Equal(int.MaxValue, w.Wallets[1].Batzen);
    }

    [Fact]
    public void The_biggest_purchase_does_not_overflow()
    {
        var (w, k) = Den(1, 2);
        w.Wallets[2].Batzen = int.MaxValue;
        k.Claim(1, "Mira", 0);
        k.Put(1, 0, ItemId.Bread, 20, DenRules.MaxPrice, out int line);
        Assert.Null(k.Buy(2, 0, line, DenRules.MaxPrice, 20, out var sale));
        Assert.Equal(10000, sale.Total);
        Assert.Equal(int.MaxValue - 10000, w.Wallets[2].Batzen);
    }

    // ---- taking back, closing, leaving, restarting --------------------------------------------------------

    [Fact]
    public void Taking_a_line_back_or_giving_the_table_up_returns_every_unit_to_the_owner()
    {
        var (w, k) = Den(1);
        k.Claim(1, "Mira", 0);
        k.Put(1, 0, ItemId.Bread, 4, 5, out int a);
        k.Put(1, 0, ItemId.Apple, 2, 5, out _);
        Assert.Null(k.Take(1, 0, a));
        Assert.Equal(new DenGrant(1, ItemId.Bread, 4, "table"), Assert.Single(k.Out));
        k.Out.Clear();
        Assert.Null(k.Free(1, 0));
        Assert.Equal(new DenGrant(1, ItemId.Apple, 2, "table"), Assert.Single(k.Out));
        Assert.Equal(0, w.Books[1].Units);
        Assert.False(k.Tables[0].Claimed);
        Assert.NotNull(k.Take(1, 0, a));   // gone
    }

    [Fact]
    public void The_den_closing_gives_goods_back_to_an_owner_who_is_here_and_keeps_them_for_one_who_left()
    {
        var (w, k) = Den(1, 2);
        k.Claim(1, "Mira", 0);
        k.Claim(2, "Nico", 1);
        k.Put(1, 0, ItemId.Bread, 3, 5, out _);
        k.Put(2, 1, ItemId.Apple, 2, 5, out _);
        w.Open = false;
        w.ActivePeers.Remove(2);   // Nico's connection dropped as it closed
        Assert.True(k.Sweep());
        Assert.False(k.Tables[0].Claimed);
        Assert.False(k.Tables[1].Claimed);
        Assert.Equal(new DenGrant(1, ItemId.Bread, 3, "den closed"), Assert.Single(k.Out));
        Assert.Equal(0, w.Books[1].Units);
        Assert.Equal(2, w.Books[2].Units);   // kept on the ledger for Nico's next visit
        // Nico is back: the den hands over what it held, once
        k.Out.Clear();
        w.ActivePeers.Add(2);
        k.ReturnHeld(2);
        Assert.Equal(new DenGrant(2, ItemId.Apple, 2, "table"), Assert.Single(k.Out));
        k.Out.Clear();
        k.ReturnHeld(2);
        Assert.Empty(k.Out);
        Assert.Equal(0, w.Books[2].Units);
    }

    [Fact]
    public void An_owner_who_disconnects_clears_their_table_and_nobody_can_buy_from_the_gap()
    {
        var (w, k, line) = Stocked();
        w.ActivePeers.Remove(1);
        Assert.NotNull(k.Buy(2, 2, line, 10, 1, out _));
        Assert.True(k.Sweep());
        Assert.False(k.Tables[2].Claimed);
        Assert.Empty(k.Out);
        Assert.Equal(3, w.Books[1].Units);   // still owed
    }

    [Fact]
    public void After_a_restart_the_tables_are_empty_and_the_ledger_is_what_comes_back()
    {
        var (w, k, line) = Stocked();
        k.Buy(2, 2, line, 10, 1, out _);
        k.Out.Clear();
        var restarted = new DenKeeper(w);   // the same progress, a new server
        Assert.All(restarted.Tables, t => Assert.False(t.Claimed));
        restarted.ReturnHeld(1);
        Assert.Equal(new DenGrant(1, ItemId.Bread, 2, "table"), Assert.Single(restarted.Out));
        Assert.Equal(0, w.Books[1].Units);
    }

    [Fact]
    public void The_same_player_back_under_another_peer_does_not_double_the_goods()
    {
        var (w, k) = Den(1);
        k.Claim(1, "Mira", 0);
        k.Put(1, 0, ItemId.Bread, 3, 5, out _);
        // peer 7 is the same player; the old table is forgotten without a grant, then the ledger returns once
        w.Books[7] = w.Books[1];
        w.Join(7);
        Assert.True(k.Drop(1));
        k.ReturnHeld(7);
        Assert.Equal(3, k.Out.Sum(g => g.Count));
        Assert.Equal(0, w.Books[1].Units);
    }

    [Fact]
    public void A_listing_that_is_refused_puts_nothing_in_the_ledger()
    {
        // the seller's client takes the goods from its own pack before asking; a refusal returns them there (the server never grants for one)
        var (w, k) = Den(1);
        Assert.NotNull(k.Put(1, 0, ItemId.Bread, 1, 5, out _));   // no table yet
        Assert.Equal(0, w.Books[1].Units);
        Assert.Empty(k.Out);
    }

    // ---- the conservation property ------------------------------------------------------------------------

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Whatever_is_asked_Batzen_and_goods_are_neither_created_nor_lost(int seed)
    {
        var rng = new Random(seed);
        const int players = 5;
        var w = new World();
        for (long p = 1; p <= players; p++) w.Join(p, 200);
        var k = new DenKeeper(w);
        var items = new[] { ItemId.Bread, ItemId.Apple, ItemId.Cheese };
        // what each player carries (their client's pack): the harness plays the clients
        var pack = new Dictionary<(long, ItemId), int>();
        foreach (long p in w.ActivePeers) foreach (var i in items) pack[(p, i)] = 30;
        long batzenAtStart = w.Batzen;
        long goodsAtStart = pack.Values.Sum();

        void Drain()
        {
            foreach (var g in k.Out) pack[(g.Peer, g.Item)] = pack.GetValueOrDefault((g.Peer, g.Item)) + g.Count;
            k.Out.Clear();
        }

        for (int step = 0; step < 6000; step++)
        {
            long who = rng.Next(1, players + 1);
            int table = rng.Next(-1, DenRules.Tables + 1);
            var item = items[rng.Next(items.Length)];
            int[] silly = [0, -1, int.MaxValue, int.MinValue, 1000];
            switch (rng.Next(14))
            {
                case 0: k.Claim(who, "p" + who, table); break;
                case 1:
                case 2:
                case 3:
                {
                    // the client takes the stack from its pack, then asks; a refusal puts it back
                    int count = rng.Next(5) == 0 ? silly[rng.Next(silly.Length)] : rng.Next(1, 8);
                    int price = rng.Next(5) == 0 ? silly[rng.Next(silly.Length)] : rng.Next(1, 120);
                    int has = pack.GetValueOrDefault((who, item));
                    bool took = count >= 1 && count <= has;
                    if (!took && count is >= 1 and <= DenRules.MaxPerListing) break;   // a client never asks for goods it does not hold
                    if (took) pack[(who, item)] = has - count;
                    string? why = k.Put(who, table, item, count, price, out _);
                    if (why != null && took) pack[(who, item)] += count;
                    else if (why == null) Assert.True(took, "a listing was accepted for goods the client did not take");
                    break;
                }
                case 4:
                case 5:
                case 6:
                case 7:
                case 8:
                {
                    var t = DenRules.IsTable(table) ? k.Tables[table] : null;
                    int line = t != null && t.Listings.Count > 0 && rng.Next(4) > 0 ? t.Listings[rng.Next(t.Listings.Count)].Id : rng.Next(-2, 40);
                    int seen = t?.Listings.FirstOrDefault(l => l.Id == line)?.Price ?? rng.Next(1, 120);
                    if (rng.Next(6) == 0) seen += rng.Next(-3, 4);
                    k.Buy(who, table, line, seen, rng.Next(6) == 0 ? silly[rng.Next(silly.Length)] : rng.Next(1, 4), out _);
                    break;
                }
                case 9:
                {
                    var t = DenRules.IsTable(table) ? k.Tables[table] : null;
                    if (t != null && t.Listings.Count > 0) k.Take(who, table, t.Listings[rng.Next(t.Listings.Count)].Id);
                    break;
                }
                case 10:
                {
                    var t = DenRules.IsTable(table) ? k.Tables[table] : null;
                    if (t != null && t.Listings.Count > 0) k.Reprice(who, table, t.Listings[rng.Next(t.Listings.Count)].Id, rng.Next(0, 130));
                    break;
                }
                case 11: k.Free(who, table); break;
                case 12:
                    // a player drops out, or comes back, or the den opens and closes
                    if (w.ActivePeers.Contains(who) && rng.Next(3) == 0) w.ActivePeers.Remove(who);
                    else if (w.ActivePeers.Add(who)) k.ReturnHeld(who);
                    w.Open = rng.Next(5) != 0;
                    k.Sweep();
                    break;
                default:
                    if (rng.Next(40) == 0) { k = new DenKeeper(w); foreach (long p in w.ActivePeers) k.ReturnHeld(p); }   // the server restarted
                    break;
            }
            Drain();

            // the invariants: Batzen only move; every unit is in a pack or on the ledger; the ledger of an active owner is their table
            Assert.Equal(batzenAtStart, w.Batzen);
            long ledger = w.Books.Values.Sum(b => (long)b.Units);
            Assert.Equal(goodsAtStart, pack.Values.Sum() + ledger);
            Assert.All(pack.Values, n => Assert.True(n >= 0));
            Assert.All(w.Wallets.Values, x => Assert.True(x.Batzen >= 0));
            foreach (var t in k.Tables.Where(t => t.Claimed))
                Assert.Equal(t.Units, w.Books[t.Owner].Units);
            foreach (var t in k.Tables)
            {
                Assert.True(t.Listings.Count <= DenRules.MaxListings);
                Assert.All(t.Listings, l => { Assert.InRange(l.Count, 1, DenRules.MaxPerListing); Assert.InRange(l.Price, DenRules.MinPrice, DenRules.MaxPrice); });
            }
            Assert.Equal(k.Tables.Count(t => t.Claimed), k.Tables.Where(t => t.Claimed).Select(t => t.Owner).Distinct().Count());   // one table each
        }
        Assert.True(k.Sales.Count + w.Wallets.Count > 0);
    }

    // ---- the book and the stamp of the ledger ---------------------------------------------------------------

    [Fact]
    public void The_ledger_never_goes_below_zero_and_round_trips_through_json()
    {
        var book = new FurconBook();
        book.Add(ItemId.Bread, 3);
        book.Add(ItemId.Bread, 2);
        Assert.False(book.Remove(ItemId.Bread, 6));
        Assert.False(book.Remove(ItemId.Apple, 1));
        Assert.False(book.Remove(ItemId.Bread, 0));
        Assert.False(book.Remove(ItemId.Bread, -1));
        Assert.Equal(5, book.Of(ItemId.Bread));
        var node = FurconBook.Section.Encode(book)!;
        var again = (FurconBook)FurconBook.Section.Decode(JsonNode.Parse(node.ToJsonString()), 1);
        Assert.Equal(5, again.Of(ItemId.Bread));
        Assert.True(again.Remove(ItemId.Bread, 5));
        Assert.Empty(again.Held);
    }

    [Fact]
    public void The_price_ladder_walks_up_and_wraps()
    {
        Assert.Equal(2, DenRules.NextPrice(1));
        Assert.Equal(10, DenRules.NextPrice(8));
        Assert.Equal(DenRules.PriceLadder[0], DenRules.NextPrice(DenRules.PriceLadder[^1]));
        Assert.All(DenRules.PriceLadder, p => Assert.Null(DenRules.PriceProblem(p)));
    }

    // ---- the meet board -----------------------------------------------------------------------------------

    [Fact]
    public void A_meet_comes_only_from_the_fixed_lists()
    {
        var b = new MeetBoard();
        Assert.NotNull(b.Open(1, "Mira", -1, 0, 0, 10, 0, out _));
        Assert.NotNull(b.Open(1, "Mira", MeetRules.Themes.Length, 0, 0, 10, 0, out _));
        Assert.NotNull(b.Open(1, "Mira", 0, MeetRules.Places.Length, 0, 10, 0, out _));
        Assert.NotNull(b.Open(1, "Mira", 0, 0, 4, 10, 0, out _));
        Assert.NotNull(b.Open(0, "Nobody", 0, 0, 0, 10, 0, out _));
        Assert.NotNull(b.Open(-3, "Bot", 0, 0, 0, 10, 0, out _));   // bots never propose
        Assert.Empty(b.All);
        Assert.Null(b.Open(1, "Mira", 2, 3, 2, 22.7, 0, out var m));
        Assert.Equal(0d, m!.StartHour);   // 22 + 2 = 24 wraps to midnight
        Assert.All(MeetRules.Places, p => Assert.Contains(p, FurconPlace.All));
        Assert.All(MeetRules.Themes, t => Assert.InRange(t.Length, 3, 40));
    }

    [Fact]
    public void One_meet_a_player_six_on_the_board_and_they_lapse()
    {
        var b = new MeetBoard();
        Assert.Null(b.Open(1, "A", 0, 0, 0, 10, 100, out var first));
        Assert.NotNull(b.Open(1, "A", 1, 1, 0, 10, 100, out _));   // one each
        for (long p = 2; p <= 6; p++) Assert.Null(b.Open(p, "P" + p, 0, 0, 0, 10, 100, out _));
        Assert.Equal(MeetRules.MaxOpen, b.All.Count);
        Assert.NotNull(b.Open(7, "G", 0, 0, 0, 10, 100, out _));   // the board is full
        Assert.False(b.Expire(100 + MeetRules.LifetimeSeconds - 1));
        Assert.Null(b.Cancel(1));
        Assert.Null(b.Open(7, "G", 0, 0, 0, 10, 100, out _));   // room again
        Assert.NotNull(b.Cancel(1));   // already cancelled
        Assert.True(b.Expire(100 + MeetRules.LifetimeSeconds));
        Assert.Empty(b.All);
        Assert.NotNull(first);
    }

    [Fact]
    public void Joining_a_meet_is_once_not_your_own_and_not_beyond_eight()
    {
        var b = new MeetBoard();
        b.Open(1, "A", 0, 0, 0, 10, 0, out var m);
        int id = m!.Id;
        Assert.NotNull(b.Join(1, id));
        Assert.Null(b.Join(2, id));
        Assert.NotNull(b.Join(2, id));
        Assert.Null(b.Join(-5, id));   // a bot may join
        for (long p = 3; p <= 7; p++) Assert.Null(b.Join(p, id));
        Assert.Equal(MeetRules.MaxJoined, m.Attending);
        Assert.NotNull(b.Join(8, id));   // full
        Assert.NotNull(b.Join(8, 99));   // no such meet
        Assert.Null(b.Leave(2, id));
        Assert.NotNull(b.Leave(2, id));
        Assert.Null(b.Join(8, id));
    }

    [Fact]
    public void A_meet_goes_with_its_owner_and_a_guest_leaves_with_their_connection()
    {
        var b = new MeetBoard();
        b.Open(1, "A", 0, 0, 0, 10, 0, out var m);
        b.Join(2, m!.Id);
        Assert.True(b.PeerLeft(2));
        Assert.Empty(m.Joined);
        Assert.True(b.PeerLeft(1));
        Assert.Empty(b.All);
        Assert.False(b.PeerLeft(1));
    }
}
